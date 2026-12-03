# -*- coding: utf-8 -*-
r"""绿 P0 三探针（2026-12-01，docs/AI训练_实施规划_2026-12.md §3）。

目的：在新绿套（小精灵19/沃土19/归根11/阿格洛斯11，11-30 定稿）上用三个数钉死
"绿失败在哪一段"，不改训练、不升布局、不重训。产物 = probe_green.json（逐局读数）
+ 控制台摘要；判读按规划 §3.2 矩阵。

三探针：
  A 可达率 —— 模型绿局（采样口径，与 behavior_probe/eval 同式 categorical）里
     「手里有归根且付得起 6」的决策点局占比。操作化 = 该决策点合法动作表存在
     type=PlayCard(1) 且 source 槽内容身份==归根 的行（LAE 只在 CanAffordCast
     通过时五回根施放行，见 LegalActionEnumerator.EnumeratePlayCard——行在列
     ⇔ 付得起；HasPlayableTargets 等其余闸同含）。脚本臂参照从 BC 录制流统计
     （SimpleAI 调用点口径，略窄于模型停靠点，读数时注意）。
  B 强制状态 —— 脚本局（opponent=script，C# ScriptBcRecorder 拦截录制 bc_*.bin）
     取绿方 T4/T5 相位决策点观测喂模型，读归根行 / GreenCycle(14) 行的 softmax
     概率（agent 内部 a_mask 屏蔽非法行 ⇒ 概率质量只在合法前缀）。rstate 全零
     =逐步独立口径（distill_student 同式）。相位分桶按记录头 OwnTurn（ot）=
     本方行动刻度（先手=全局回合，后手=全局回合-1；T4 启动段=ot3、T5 循环=ot4）。
  C key 烧毁 —— 模型局选中 type=PlayLand(1) 且 source 槽身份∈{归根,阿格洛斯}
     的次数；打出前手牌该身份槽计数==1 记「烧掉最后一张」。（对方手牌=隐藏卡
     无身份列，zone==2 ∧ 身份匹配天然只数我方手牌。）

身份自举：绿套四 key 卡的 14 列内容身份（cards_[.., 15:29]）不进任何 manifest，
从 BC 流自举——记录头 cardId（该步 SimpleAI 动作的卡，ASCII）∈ key 集 且
chosen>=0 时，取行 [2] source 槽的身份向量；多局众数校验全等。

用法（在训练副本 tide_rl 目录跑，Unity batchmode 一进程多局复用、与训练互斥；
主仓编辑器开着 Library 锁 → 探针统一跑副本工程，--project-path 指副本根）：

  python probe_green.py --run logs/tide_ppo_simpleai__42__1795970732 \
      [--script-games 30] [--model-games 34] [--seed 20261201] \
      [--skip-script|--skip-model|--skip-b] [--bc-dir <已有bc目录>] \
      [--unity-path ...] [--project-path ...] [--out <path>] [--quiet]

输出：<run>/probe_green.json + 控制台摘要。退出码 0=产出（判读写 json 的
conclusion 字段，是否进 P1/P2 由人按 §3.2 拍板）。
"""
import argparse
import json
import os
import time
from pathlib import Path

import numpy as np
import jax
import flax.serialization

from tide_agent import create_tide_agent, merge_params_by_shape
from tide_features import (
    init_rstate, sample_input, ACTION_F_TYPE, ACTION_F_SOURCE, ACTION_F_VALID,
    ACTION_F_MODE, MAX_CARDS, N_CARD_FEATURES, MAX_ACTIONS, N_ACTION_FEATURES,
    N_GLOBAL_FEATURES, N_RNN_CHANNELS, CARD_ID_SLOTS, CARD_F_ZONE, ZONE_KIND_HAND,
    H_ACTIONS_SHAPE,
)
from tide_env import TideEnv
from chain_features import GENEL_CARD_ID
from distill_student import parse_bc_bin

from train_tide_complete import Args, THEME_KEYS
from eval_checkpoint import resolve_run_dir, pick_ckpt, args_from_run, chain_dims_of
from eval_matrix import pair_seed_offset
from behavior_probe import behavior_of

# ---- 绿套 key 卡（Assets/Data/TutorialData/绿·慢速.json + TutorialCards.json，2026-12-01 定稿）----
KEY_CARDS = {
    "genel": "C_D1A00009",   # 归根（6 绿全取；M2 里程碑=施放它）
    "agros": "C_B0EF3C08",   # 系命者·阿格洛斯（15=灰10+红2+绿3；M3=真正入场）
    "wotu": "C_A92F5E99",    # 沃土（6 费 +2 地牌上限）
    "sprite": "C_F245F2F9",  # 小精灵（2/2，专一恒触发）
}
ID_TO_KEY = {v: k for k, v in KEY_CARDS.items()}
TYPE_PLAYCARD = 0
TYPE_PLAYLAND = 1
TYPE_GREENCYCLE = 14
DECKS = ("red", "green", "blue")


# ============================================================ 身份自举 ============================================================

def boot_identity(bc_dir: Path):
    """BC 流 → {key: 14 列身份向量}。chosen 行 source 槽即打出前手牌槽（obs 为决策点前置状态）。

    返回 (ident, evidence)；ident 值为 np.float32(14,)。同一卡多次采样必须全等，
    不全等即报错（布局/数据漂移信号）。"""
    votes = {k: {} for k in KEY_CARDS}
    for f in sorted(bc_dir.glob("bc_*.bin")):
        try:
            for rec in parse_bc_bin(f):
                cid = rec["card_id"]
                if cid not in ID_TO_KEY or rec["chosen"] < 0:
                    continue
                src = int(rec["actions"][rec["chosen"]][ACTION_F_SOURCE])
                if src < 0 or src >= MAX_CARDS:
                    continue
                vec = rec["cards"][src][CARD_ID_SLOTS].tobytes()
                votes[ID_TO_KEY[cid]][vec] = votes[ID_TO_KEY[cid]].get(vec, 0) + 1
        except Exception as ex:  # 单文件坏不阻塞自举（其余文件投票）
            print(f"[boot] 跳过 {f.name}: {ex}")
    ident, evidence = {}, {}
    for key, poll in votes.items():
        if not poll:
            continue
        best, n = max(poll.items(), key=lambda kv: kv[1])
        if len(poll) > 1:
            raise RuntimeError(f"[boot] {key} 身份不一致（{len(poll)} 种 {sum(poll.values())} 票）——布局/数据漂移？")
        ident[key] = np.frombuffer(best, dtype=np.float32).copy()
        evidence[key] = n
    missing = [k for k in ("genel", "agros") if k not in ident]
    if missing:
        raise RuntimeError(f"[boot] 自举缺 key 卡 {missing}（BC 流里没有其成功动作；先跑脚本臂）")
    return ident, evidence


def slot_identity(cards: np.ndarray, slot: int) -> np.ndarray:
    return cards[slot][CARD_ID_SLOTS]


def hand_key_count(cards: np.ndarray, ident_vec: np.ndarray) -> int:
    """obs 手牌区（zone==2）里身份==ident_vec 的槽数。对方手牌=隐藏卡无身份列，不会误配。"""
    zone = cards[:, CARD_F_ZONE]
    match = np.all(cards[:, CARD_ID_SLOTS] == ident_vec[None, :], axis=1)
    return int(np.sum(match & (zone == ZONE_KIND_HAND)))


def genel_rows_of(actions: np.ndarray, cards: np.ndarray, genel_ident, valid_rows=None):
    """合法前缀内 type=PlayCard 且 source 槽身份==归根 的行下标。"""
    n = valid_rows if valid_rows is not None else int(np.sum(actions[:, ACTION_F_VALID] > 0.5))
    idx = []
    for i in range(n):
        r = actions[i]
        if int(r[ACTION_F_TYPE]) != TYPE_PLAYCARD:
            continue
        src = int(r[ACTION_F_SOURCE])
        if src < 0 or src >= MAX_CARDS:
            continue
        if np.array_equal(slot_identity(cards, src), genel_ident):
            idx.append(i)
    return idx


def greencycle_rows_of(actions: np.ndarray, valid_rows=None):
    n = valid_rows if valid_rows is not None else int(np.sum(actions[:, ACTION_F_VALID] > 0.5))
    return [i for i in range(n) if int(actions[i][ACTION_F_TYPE]) == TYPE_GREENCYCLE]


# ============================================================ 模型臂（A + C） ============================================================

def run_model_game(jit_apply, params, env, args, ident, opp, seat, seed, rng, quiet=True):
    """模型绿局（采样口径，镜像 behavior_probe.run_model_game）：逐决策点扫描 A/C 事件。"""
    obs, info = env.reset(options={"opponent": "simpleai", "theme": opp,
                                   "modelTheme": "green", "modelSeat": seat, "seed": seed})
    if str(info.get("modelTheme", "")) != "green":
        raise RuntimeError(f"[probe] modelTheme 回显 {info.get('modelTheme')!r} ≠ green")
    rstate = init_rstate(args.rnn_type)
    genel_ident, agros_ident = ident["genel"], ident["agros"]
    events = []          # C：key 烧毁 / 归根施放事件
    reach_steps = []     # A：可达决策点（归根行在列）的步序（0 基）
    steps = 0
    done = False
    while not done and steps < args.max_episode_steps:
        actions = obs["actions_"]
        cards = obs["cards_"]
        g_rows = genel_rows_of(actions, cards, genel_ident)
        if g_rows:
            reach_steps.append(steps)
        obs_batch = jax.tree.map(lambda x: x[None, ...] if x is not None else None, obs)
        rstate, logits, _ = jit_apply(params, rstate, obs_batch)
        rng, sub = jax.random.split(rng)
        a = int(jax.random.categorical(sub, logits[0]))
        row = actions[a]
        t = int(row[ACTION_F_TYPE])
        src = int(row[ACTION_F_SOURCE])
        if t == TYPE_PLAYLAND and 0 <= src < MAX_CARDS:
            for key, iv in (("genel", genel_ident), ("agros", agros_ident)):
                if np.array_equal(slot_identity(cards, src), iv):
                    events.append({"step": steps, "kind": f"{key}_as_land",
                                   "remaining": hand_key_count(cards, iv)})
                    break
        elif t == TYPE_PLAYCARD and 0 <= src < MAX_CARDS and \
                np.array_equal(slot_identity(cards, src), genel_ident):
            events.append({"step": steps, "kind": "genel_cast"})
        obs, _r, done, truncated, info = env.step(a)
        steps += 1
        done = done or truncated
    winner = str(info.get("winner", "") or "")
    model_seat = int(info.get("modelSeat", -1))
    rec = {"opp": opp, "seat": f"P{seat + 1}", "seed": seed,
           "turns": int(info.get("turn", 0) or 0), "steps": steps,
           "winner": winner,
           "model_win": bool(winner) and model_seat in (0, 1) and int(winner) == model_seat,
           "reach_steps": reach_steps,
           "n_reach_points": len(reach_steps),
           "first_reach_step": reach_steps[0] if reach_steps else None,
           "events": events, **behavior_of(info)}
    if not quiet:
        burn = sum(1 for e in events if e["kind"].endswith("_as_land"))
        print(f"  [game] green|{opp}/P{seat + 1} seed={seed} "
              f"{'WIN' if rec['model_win'] else 'LOSS'} steps={steps} "
              f"reach={len(reach_steps)} burns={burn} mRec={rec['mRec']} mAgros={rec['mAgros']}")
    return rec


# ============================================================ 脚本臂 + B 前向 ============================================================

def run_script_arm(env, games_per_cell, seed):
    """脚本局（opponent=script，reset 即整局）：终局行为计数 + BC 录制（TIDE_PROBE_BC_DIR）。"""
    per_game = []
    for opp in DECKS:
        off = pair_seed_offset(("green",), DECKS, "green", opp)
        for seat in (0, 1):
            for ep in range(games_per_cell):
                sd = seed + off + seat * 500 + ep
                obs, info = env.reset(options={"opponent": "script", "theme": opp,
                                               "modelTheme": "green", "modelSeat": seat,
                                               "seed": sd + 1})
                winner = str(info.get("winner", "") or "")
                ms = int(info.get("modelSeat", -1))
                per_game.append({"opp": opp, "seat": f"P{seat + 1}", "seed": sd,
                                 "green_seat": ms,
                                 "turns": int(info.get("turn", 0) or 0),
                                 "winner": winner,
                                 "model_win": bool(winner) and ms in (0, 1) and int(winner) == ms,
                                 **behavior_of(info)})
    return per_game


def bc_green_records(bc_dir: Path, ident):
    """BC 流 → 逐局 {meta, records}，只留绿方记录；记录附归根行/GreenCycle 行下标与可达标记。

    绿方座位判定：meta 无 greenSeat 字段，用 p1Genel/p2Genel（BeginGame 按卡名「归根」
    数双方卡组张数；非绿卡组=0）。绿镜像局双方 Genel>0 → 双方记录都收（都是绿方）。"""
    genel_ident = ident["genel"]
    games = []
    for f in sorted(bc_dir.glob("bc_*.bin")):
        meta = {}
        try:
            # ScriptBcRecorder 的 meta 带 UTF-8 BOM（C# StringBuilder 写出），必须 utf-8-sig
            meta = json.loads((f.parent / (f.stem + ".meta.json")).read_text(encoding="utf-8-sig"))
        except Exception:
            pass
        g1 = int(meta.get("p1Genel", 0) or 0)
        g2 = int(meta.get("p2Genel", 0) or 0)
        green_seats = {s for s, g in ((0, g1), (1, g2)) if g > 0}
        recs = []
        try:
            for rec in parse_bc_bin(f):
                if rec["seat"] not in green_seats:
                    continue
                g_rows = genel_rows_of(rec["actions"], rec["cards"], genel_ident,
                                       valid_rows=rec["n_actions"])
                gc_rows = greencycle_rows_of(rec["actions"], valid_rows=rec["n_actions"])
                recs.append({"ot": rec["ot"], "turn": rec["turn"], "type": rec["type"],
                             "mode": rec["mode"], "card_id": rec["card_id"],
                             "chosen": rec["chosen"], "genel_rows": g_rows, "gc_rows": gc_rows,
                             "_rec": rec})
        except Exception as ex:
            print(f"[bc] 跳过 {f.name}: {ex}")
            continue
        games.append({"file": f.name, "meta": meta, "green_seats": sorted(green_seats),
                      "records": recs})
    return games


def probe_b(jit_apply, params, rnn_type, chain, bc_games, ident):
    """B：绿方 T4/T5 相位观测喂模型（rstate 全零独立口径），读归根行/GreenCycle 行概率。

    bc global 只有 C# 的 100 维；chain 维（训练口径 g[100..104]）补零——BC 流不含
    chainBits，此为已知口径限制（链 5 维只作辅助上下文，探针读数量级不受定性影响）。"""
    dummy = sample_input(global_extra=chain)
    dummy = jax.tree.map(lambda x: x[None, ...] if x is not None else None, dummy)
    rstate0 = init_rstate(rnn_type)
    genel_ident = ident["genel"]
    buckets = {}
    all_rows = []
    for g in bc_games:
        for r in g["records"]:
            rec = r["_rec"]
            actions = np.zeros((MAX_ACTIONS, N_ACTION_FEATURES), dtype=np.float32)
            actions[:rec["n_actions"]] = rec["actions"]
            glob = np.zeros(N_GLOBAL_FEATURES + chain, dtype=np.float32)
            glob[:N_GLOBAL_FEATURES] = rec["global"]
            h = np.zeros(H_ACTIONS_SHAPE, dtype=np.float32)
            obs = {"cards_": rec["cards"][None, ...], "global_": glob[None, ...],
                   "actions_": actions[None, ...], "h_actions_": h[None, ...]}
            _rs, logits, _ = jit_apply(params, rstate0, obs)
            probs = np.asarray(jax.nn.softmax(logits[0])[:rec["n_actions"]])
            p_genel = float(probs[r["genel_rows"]].sum()) if r["genel_rows"] else 0.0
            p_gc = float(probs[r["gc_rows"]].sum()) if r["gc_rows"] else 0.0
            top1 = int(np.argmax(probs))
            genel_best_rank = None
            if r["genel_rows"]:
                order = np.argsort(-probs)
                rank_map = {int(i): k for k, i in enumerate(order)}
                genel_best_rank = min(rank_map.get(i, 999) for i in r["genel_rows"])
            row = {"ot": min(r["ot"], 6), "ot_raw": r["ot"], "turn": r["turn"],
                   "has_genel": bool(r["genel_rows"]), "has_gc": bool(r["gc_rows"]),
                   "p_genel": p_genel, "p_gc": p_gc, "top1_type": int(rec["actions"][top1][ACTION_F_TYPE]),
                   "genel_rank": genel_best_rank,
                   "script_chose_genel": r["card_id"] == GENEL_CARD_ID}
            all_rows.append(row)
            b = buckets.setdefault(row["ot"], {"n": 0, "n_has_genel": 0, "p_genel_sum": 0.0,
                                               "p_genel_list": [], "p_gc_sum": 0.0,
                                               "n_has_gc": 0, "script_chose_genel": 0})
            b["n"] += 1
            if row["has_genel"]:
                b["n_has_genel"] += 1
                b["p_genel_sum"] += p_genel
                b["p_genel_list"].append(p_genel)
            if row["has_gc"]:
                b["n_has_gc"] += 1
                b["p_gc_sum"] += p_gc
            if row["script_chose_genel"]:
                b["script_chose_genel"] += 1
    summary = {}
    for ot, b in sorted(buckets.items()):
        lst = b["p_genel_list"]
        summary[str(ot)] = {
            "n": b["n"],
            "has_genel_frac": round(b["n_has_genel"] / b["n"], 4) if b["n"] else None,
            "p_genel_mean": round(b["p_genel_sum"] / b["n_has_genel"], 4) if b["n_has_genel"] else None,
            "p_genel_median": round(float(np.median(lst)), 4) if lst else None,
            "p_gc_mean": round(b["p_gc_sum"] / b["n_has_gc"], 4) if b["n_has_gc"] else None,
            "script_chose_genel_frac": round(b["script_chose_genel"] / b["n_has_genel"], 4) if b["n_has_genel"] else None,
        }
    # B 主读数：ot∈{3,4,5}（T4 启动段/T5 循环）且归根行在列的决策点
    core = [r for r in all_rows if r["ot"] in (3, 4, 5) and r["has_genel"]]
    core_stat = {
        "n": len(core),
        "p_genel_mean": round(float(np.mean([r["p_genel"] for r in core])), 4) if core else None,
        "p_genel_median": round(float(np.median([r["p_genel"] for r in core])), 4) if core else None,
        "p_genel_lt_5pct": round(float(np.mean([r["p_genel"] < 0.05 for r in core])), 4) if core else None,
        "p_genel_lt_1pct": round(float(np.mean([r["p_genel"] < 0.01 for r in core])), 4) if core else None,
        "genel_rank_median": (round(float(np.median([r["genel_rank"] for r in core])), 1)
                              if core and all(r["genel_rank"] is not None for r in core) else None),
        "script_chose_genel_frac": round(float(np.mean([r["script_chose_genel"] for r in core])), 4) if core else None,
    }
    gc_core = [r for r in all_rows if r["ot"] in (3, 4, 5) and r["has_gc"]]
    core_stat["p_gc_mean"] = round(float(np.mean([r["p_gc"] for r in gc_core])), 4) if gc_core else None
    core_stat["n_has_gc"] = len(gc_core)
    return {"buckets_by_ot": summary, "core_ot345": core_stat, "n_records": len(all_rows)}


# ============================================================ 汇总与判读 ============================================================

def summarize_model(per_game):
    n = len(per_game)
    reach = [g for g in per_game if g["n_reach_points"] > 0]
    m2 = [g for g in per_game if g["mRec"] > 0]
    m3 = [g for g in per_game if g["mAgros"] > 0]
    genel_land = sum(1 for g in per_game for e in g["events"] if e["kind"] == "genel_as_land")
    agros_land = sum(1 for g in per_game for e in g["events"] if e["kind"] == "agros_as_land")
    genel_last_ev = sum(1 for g in per_game for e in g["events"]
                        if e["kind"] == "genel_as_land" and e["remaining"] <= 1)
    agros_last_ev = sum(1 for g in per_game for e in g["events"]
                        if e["kind"] == "agros_as_land" and e["remaining"] <= 1)
    genel_last_games = sum(1 for g in per_game
                           if any(e["kind"] == "genel_as_land" and e["remaining"] <= 1
                                  for e in g["events"]))
    agros_last_games = sum(1 for g in per_game
                           if any(e["kind"] == "agros_as_land" and e["remaining"] <= 1
                                  for e in g["events"]))
    games_genel_burned = sum(1 for g in per_game
                             if any(e["kind"] == "genel_as_land" for e in g["events"]))
    games_agros_burned = sum(1 for g in per_game
                             if any(e["kind"] == "agros_as_land" for e in g["events"]))
    by_cell = {}
    for g in per_game:
        c = by_cell.setdefault(f"{g['opp']}/P{g['seat'][-1]}", {"n": 0, "reach": 0, "m2": 0, "win": 0})
        c["n"] += 1
        c["reach"] += 1 if g["n_reach_points"] > 0 else 0
        c["m2"] += 1 if g["mRec"] > 0 else 0
        c["win"] += 1 if g["model_win"] else 0
    return {
        "games": n,
        "A_reach_rate": round(len(reach) / n, 4) if n else None,
        "M2_genel_cast_rate": round(len(m2) / n, 4) if n else None,
        "M3_agros_rate": round(len(m3) / n, 4) if n else None,
        "win_rate": round(sum(1 for g in per_game if g["model_win"]) / n, 4) if n else None,
        "reach_points_per_game_median": (round(float(np.median([g["n_reach_points"] for g in per_game])), 1)
                                         if n else None),
        "C_genel_as_land_total": genel_land,
        "C_agros_as_land_total": agros_land,
        "C_genel_last_copy_events": genel_last_ev,
        "C_agros_last_copy_events": agros_last_ev,
        "C_genel_last_copy_games": genel_last_games,
        "C_agros_last_copy_games": agros_last_games,
        "C_games_genel_burned": games_genel_burned,
        "C_games_agros_burned": games_agros_burned,
        "by_cell": {k: {kk: vv for kk, vv in v.items()} for k, v in by_cell.items()},
    }


def summarize_script(per_game, bc_games):
    n = len(per_game)
    reach_games = 0
    for g in bc_games:
        if any(r["genel_rows"] for r in g["records"]):
            reach_games += 1
    m2 = sum(1 for g in per_game if g["mRec"] > 0)
    return {
        "games": n,
        "A_reach_rate_script": round(reach_games / len(bc_games), 4) if bc_games else None,
        "M2_genel_cast_rate": round(m2 / n, 4) if n else None,
        "M3_agros_rate": round(sum(1 for g in per_game if g["mAgros"] > 0) / n, 4) if n else None,
        "win_rate": round(sum(1 for g in per_game if g["model_win"]) / n, 4) if n else None,
        "note": "脚本可达率口径=SimpleAI 调用点（BC 拦截面），略窄于模型停靠点；旧读数 71% 为旧绿套",
    }


def conclude(model_sum, script_sum, b_core):
    """规划 §3.2 判读矩阵（自动建议，最终进哪段由人拍板）。"""
    if not model_sum or model_sum.get("A_reach_rate") is None:
        return {"A": None, "hint": "缺模型臂读数（--skip-model 或 0 局）"}
    a = model_sum["A_reach_rate"]
    if a < 0.40:
        return {"A": a, "verdict": "前进段坏了 → P1（绿座位塑形）",
                "rule": "A<40% ⇒ 模型到不了『有归根且付得起』的状态"}
    b = None
    if b_core and b_core.get("n"):
        b = b_core["p_genel_median"]
    c_burn = (model_sum["C_genel_as_land_total"] + model_sum["C_agros_as_land_total"]) > 0 \
        and (model_sum["C_genel_last_copy_games"] + model_sum["C_agros_last_copy_games"]) > 0
    if a >= 0.60:
        if b is not None and b < 0.05:
            v = "到了不打 → P2 承诺（相位/计划显式化）" if not c_burn else \
                "到了不打 + key 烧毁并存 → P2 承诺 + keep-set"
            return {"A": a, "B_median": b, "C_burn": c_burn, "verdict": v}
        if c_burn:
            return {"A": a, "B_median": b, "C_burn": True,
                    "verdict": "key 约束坏了 → P2 keep-set"}
        return {"A": a, "B_median": b, "C_burn": False,
                "verdict": "兑现段坏了 → P2 option 粒度"}
    return {"A": a, "B_median": b, "C_burn": c_burn,
            "verdict": "A 在 40%~60% 灰区 → 结合 B/C 与分格读数人工判读"}


# ============================================================ main ============================================================

def main():
    ap = argparse.ArgumentParser(description="绿 P0 三探针（规划 §3；只读诊断，不改训练）")
    ap.add_argument("--run", required=True, help="run 名（相对 logs/）或 run 目录")
    ap.add_argument("--split", default="last", choices=["best", "last"])
    ap.add_argument("--script-games", type=int, default=30, help="脚本臂每格局数（3对手×2座位）")
    ap.add_argument("--model-games", type=int, default=34, help="模型臂每格局数（3对手×2座位）")
    ap.add_argument("--seed", type=int, default=20261201)
    ap.add_argument("--skip-script", action="store_true")
    ap.add_argument("--skip-model", action="store_true")
    ap.add_argument("--skip-b", action="store_true")
    ap.add_argument("--bc-dir", default="", help="复用已有 BC 目录（跳过脚本臂时的 B/自举数据源）")
    ap.add_argument("--out", default="", help="输出 json（默认 <run>/probe_green.json）")
    ap.add_argument("--quiet", action="store_true")
    ap.add_argument("--unity-path", default="")
    ap.add_argument("--project-path", default="")
    ap.add_argument("--startup-timeout", type=float, default=600.0)
    ap.add_argument("--step-timeout", type=float, default=120.0)
    cli = ap.parse_args()

    run_dir = resolve_run_dir(cli.run)
    ckpt, meta = pick_ckpt(run_dir, cli.split)
    args, _ = args_from_run(run_dir)
    if cli.unity_path:
        args.unity_path = cli.unity_path
    if cli.project_path:
        args.project_path = cli.project_path

    out_path = Path(cli.out) if cli.out else run_dir / "probe_green.json"
    bc_root = Path(cli.bc_dir) if cli.bc_dir else run_dir / "probe_bc"
    bc_dir = bc_root  # ScriptBcRecorder 直接写文件进该目录

    # ===== 建网络 + 载权重（behavior_probe 同口径）=====
    agent = create_tide_agent(channels=args.channels, rnn_channels=args.rnn_channels,
                              rnn_type=args.rnn_type)
    chain = chain_dims_of(run_dir)
    dummy_obs = sample_input(global_extra=chain)
    dummy_obs = jax.tree.map(lambda x: x[None, ...] if x is not None else None, dummy_obs)
    params = agent.init(jax.random.PRNGKey(args.seed), init_rstate(args.rnn_type), dummy_obs)
    with open(ckpt, "rb") as f:
        old_params = flax.serialization.from_bytes(None, f.read())
        params, merge_report = merge_params_by_shape(params, old_params)
        _fm = sorted({p.rsplit("/", 1)[0] for p in merge_report["fresh"]})
        print(f"[merge] 继承 {merge_report['n_loaded_params']}/{merge_report['n_total_params']}"
              f"；fresh {merge_report['n_new_params']}（模块: {', '.join(_fm) or '—'}）", flush=True)
    jit_apply = jax.jit(agent.apply)
    print(f"[ckpt] {ckpt}（split={meta.get('_split')} step={meta.get('step')}）", flush=True)

    result = {"meta": {
        "plan": "docs/AI训练_实施规划_2026-12.md §3 P0",
        "ckpt": str(ckpt), "step": meta.get("step"), "run": run_dir.name,
        "seed": cli.seed, "script_games_per_cell": cli.script_games,
        "model_games_per_cell": cli.model_games, "chain_dims": chain,
        "ts": time.strftime("%Y-%m-%d %H:%M:%S"),
    }}
    env = None

    # ===== 脚本臂（BC 录制 + 终局行为）=====
    script_sum, bc_games = None, []
    script_games = []
    if not cli.skip_script:
        os.environ["TIDE_PROBE_BC_DIR"] = str(bc_dir.resolve())
        # 目录须为空（gameId 顺序=局顺序对齐；残留=串号风险，宁可响亮失败）
        if bc_dir.exists() and any(bc_dir.iterdir()):
            raise SystemExit(f"[!] BC 目录非空：{bc_dir}（防串号先清或 --bc-dir 指新目录）")
        print(f"[script-bc] TIDE_PROBE_BC_DIR={bc_dir}（须在 TideEnv 拉起 Unity 前进环境）", flush=True)
        env = TideEnv(unity_path=args.unity_path, project_path=args.project_path,
                      max_steps=args.max_episode_steps, reward_lambda=args.reward_lambda,
                      opponent="script", model_theme="green", chain_dims=chain,
                      startup_timeout=cli.startup_timeout, step_timeout=cli.step_timeout)
        t0 = time.time()
        print(f"\n脚本臂：green × 3 对手 × 2 座位 × {cli.script_games} 局（BC 录制）", flush=True)
        script_games = run_script_arm(env, cli.script_games, cli.seed)
        result["script_elapsed_s"] = round(time.time() - t0, 1)
        print(f"[script] {len(script_games)} 局完成（{result['script_elapsed_s']}s）", flush=True)

    # ===== 身份自举（依赖 BC 流；--skip-script 时须 --bc-dir 给已有目录）=====
    has_bc = bc_dir.exists() and any(bc_dir.glob("bc_*.bin"))
    if not has_bc and not (cli.skip_b and cli.skip_model):
        raise SystemExit(f"[!] BC 目录无数据：{bc_dir}（先跑脚本臂或 --bc-dir 指已有目录）")
    ident = evidence = None
    if has_bc:
        ident, evidence = boot_identity(bc_dir)
        print(f"[boot] 身份自举票数：{evidence}", flush=True)
        result["meta"]["identity_votes"] = evidence
        bc_games = bc_green_records(bc_dir, ident)
        script_sum = summarize_script(script_games, bc_games)
        result["script_arm"] = script_sum
        result["script_per_game"] = script_games
        print(f"[script/A] 可达率(脚本,BC口径)={script_sum['A_reach_rate_script']}"
              f" M2={script_sum['M2_genel_cast_rate']}", flush=True)

    # ===== B 前向 =====
    if not cli.skip_b and ident is not None and bc_games:
        t0 = time.time()
        b_out = probe_b(jit_apply, params, args.rnn_type, chain, bc_games, ident)
        b_out["elapsed_s"] = round(time.time() - t0, 1)
        b_out["caliber"] = ("rstate 全零独立口径（distill 同式）；bc global=N_GLOBAL_FEATURES"
                            "（v25=110；v24=108、v23 前旧流 100 维不兼容，须 v25 后重采），chain 维补零；"
                            "ot=本方行动刻度（先手=全局回合/后手=全局-1）")
        result["probe_b"] = b_out
        print(f"[B] {b_out['n_records']} 条绿方记录 · core(ot3-5)="
              f"{json.dumps(b_out['core_ot345'], ensure_ascii=False)}", flush=True)

    # ===== 模型臂（A + C）=====
    model_sum = None
    if not cli.skip_model:
        if ident is None:
            raise SystemExit("[!] 模型臂需要身份表（BC 自举）——先跑脚本臂")
        if env is None:
            env = TideEnv(unity_path=args.unity_path, project_path=args.project_path,
                          max_steps=args.max_episode_steps, reward_lambda=args.reward_lambda,
                          opponent="simpleai", model_theme="green", chain_dims=chain,
                          startup_timeout=cli.startup_timeout, step_timeout=cli.step_timeout)
        per_game = []
        t0 = time.time()
        total = len(DECKS) * 2 * cli.model_games
        print(f"\n模型臂：green × 3 对手 × 2 座位 × {cli.model_games} 局 = {total} 局（采样）", flush=True)
        rng = jax.random.PRNGKey(cli.seed)
        done_n = 0
        for opp in DECKS:
            off = pair_seed_offset(("green",), DECKS, "green", opp)
            for seat in (0, 1):
                for ep in range(cli.model_games):
                    sd = cli.seed + off + seat * 500 + ep
                    rng, sub = jax.random.split(rng)
                    per_game.append(run_model_game(jit_apply, params, env, args, ident,
                                                   opp, seat, sd, sub, quiet=cli.quiet))
                    done_n += 1
                    if done_n % 20 == 0:
                        print(f"  ... {done_n}/{total} 局（{round(time.time() - t0, 0):.0f}s）", flush=True)
        model_sum = summarize_model(per_game)
        model_sum["elapsed_s"] = round(time.time() - t0, 1)
        result["model_arm"] = model_sum
        result["model_per_game"] = per_game
        print(f"\n[A/C] {json.dumps(model_sum, ensure_ascii=False)[:600]}", flush=True)

    # ===== 判读 =====
    result["conclusion"] = conclude(model_sum, script_sum,
                                    result.get("probe_b", {}).get("core_ot345"))
    result["conclusion"]["matrix"] = ("A<40%→P1；A≥60%∧B低→P2承诺；A≥60%∧B高∧C高→P2 keep-set；"
                                      "A≥60%∧B高∧C低→P2 option 粒度（§3.2）")
    out_path.write_text(json.dumps(result, ensure_ascii=False, indent=1, default=str),
                        encoding="utf-8")
    print(f"\n[done] {out_path}\n[conclusion] {json.dumps(result['conclusion'], ensure_ascii=False)}",
          flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

"""G1 闸位 BC 预热（2026-12-02，docs/AI训练_实施规划_2026-12.md §5A.2）。

只学 option 入口：读 ScriptBcRecorder 的 **闸位样本**（C# `TryGateLabel`：绿座位自有回合
T1/T3/T5 首个带 option 行的动作，记 type=14、mode=1/2/3、chosen=该 option 行），
对策略头做闸位 CE 微调，产出 params.msgpack 供 `train_tide_complete.py --init-params` 热启动。

口径（E03 窄口径，不做逐行克隆）：
- 只用闸位样本（每局 3–6 条），不碰逐行动作；
- 初始权重 = 现有 run 的 checkpoint（默认全量，缺省随机初始化）；
- 训练后报告闸位 top-1（chosen 行是否 argmax）与「合法前缀 argmax」率。

用法（训练副本 tide_rl 目录，脚本臂 BC 流目录由 probe_green 的 --bc-dir 或 TIDE_PROBE_BC_DIR 产出）：
  python bc_gate_pretrain.py --bc-dir logs/<run>/probe_bc --init logs/<run>/last \
      --out logs/<run>/g1_bc --epochs 30 --lr 3e-4
"""
import argparse
import json
import time
from pathlib import Path

import flax.serialization
import jax
import jax.numpy as jnp
import numpy as np
import optax

from distill_student import parse_bc_bin
from tide_agent import create_tide_agent, merge_params_by_shape
from tide_features import (
    MAX_CARDS, MAX_ACTIONS, N_CARD_FEATURES, N_GLOBAL_FEATURES, N_ACTION_FEATURES,
    H_ACTIONS_SHAPE, init_rstate, sample_input,
)

GATE_TYPE = 14          # TideActionType.GreenCycle
GATE_MODES = (1, 2, 3)  # OpenT2 / OpenT4 / Payoff


def load_gate_samples(bc_dirs, chain_dims=0):
    cards, globs, actions, masks, targets, modes = [], [], [], [], [], []
    n_files = n_records = 0
    for d in bc_dirs:
        for f in sorted(Path(d).glob("bc_*.bin")):
            n_files += 1
            try:
                for rec in parse_bc_bin(f):
                    n_records += 1
                    if rec["type"] != GATE_TYPE or rec["mode"] not in GATE_MODES:
                        continue
                    chosen = rec["chosen"]
                    n = rec["n_actions"]
                    if chosen < 0 or chosen >= n:
                        continue
                    a = np.zeros((MAX_ACTIONS, N_ACTION_FEATURES), dtype=np.float32)
                    a[:n] = rec["actions"]
                    m = np.zeros((MAX_ACTIONS,), dtype=np.float32)
                    m[:n] = 1.0
                    g = np.zeros((N_GLOBAL_FEATURES + chain_dims,), dtype=np.float32)
                    g[:N_GLOBAL_FEATURES] = rec["global"]
                    cards.append(rec["cards"])
                    globs.append(g)
                    actions.append(a)
                    masks.append(m)
                    targets.append(chosen)
                    modes.append(rec["mode"])
            except Exception as ex:
                print(f"[skip] {f.name}: {ex}")
    if not cards:
        raise SystemExit(f"[!] 没有闸位样本（{n_files} 个 bin / {n_records} 条记录）")
    return (np.stack(cards), np.stack(globs), np.stack(actions), np.stack(masks),
            np.array(targets, dtype=np.int32), np.array(modes, dtype=np.int32), n_files, n_records)


def build_obs(cards, globs, actions):
    return {
        "cards_": jnp.asarray(cards),
        "global_": jnp.asarray(globs),
        "actions_": jnp.asarray(actions),
        "h_actions_": jnp.zeros((cards.shape[0],) + H_ACTIONS_SHAPE, dtype=jnp.float32),
    }


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--bc-dir", nargs="+", required=True, help="BC 流目录（含 bc_*.bin）")
    ap.add_argument("--init", default="", help="初始参数：run 目录（取其 params.msgpack）或 .msgpack")
    ap.add_argument("--out", required=True, help="输出目录（params.msgpack + meta.json）")
    ap.add_argument("--epochs", type=int, default=30)
    ap.add_argument("--batch", type=int, default=128)
    ap.add_argument("--lr", type=float, default=3e-4)
    ap.add_argument("--channels", type=int, default=128)
    ap.add_argument("--rnn-channels", type=int, default=512)
    ap.add_argument("--rnn-type", default="gru")
    ap.add_argument("--chain-dims", type=int, default=0)
    ap.add_argument("--holdout", type=float, default=0.2,
                    help="留出比例（默认 0.2；<n 条时至少留 1 条）——离线门必须在留出集上报数")
    ap.add_argument("--seed", type=int, default=42)
    args = ap.parse_args()

    cards, globs, actions, masks, targets, modes, n_files, n_records = \
        load_gate_samples(args.bc_dir, args.chain_dims)
    n = cards.shape[0]
    print(f"[data] bins={n_files} records={n_records} gate_samples={n} "
          f"modes={ {int(m): int((modes == m).sum()) for m in GATE_MODES} }", flush=True)

    rng = np.random.default_rng(args.seed)
    perm = rng.permutation(n)
    n_hold = max(1, int(round(n * args.holdout))) if n > 5 else 0
    hold_idx = perm[:n_hold]
    train_idx = perm[n_hold:]
    tr = (cards[train_idx], globs[train_idx], actions[train_idx], masks[train_idx], targets[train_idx])
    ho = (cards[hold_idx], globs[hold_idx], actions[hold_idx], masks[hold_idx], targets[hold_idx]) if n_hold else None
    print(f"[split] train={len(train_idx)} holdout={n_hold}", flush=True)

    agent = create_tide_agent(channels=args.channels, rnn_channels=args.rnn_channels,
                              rnn_type=args.rnn_type)
    dummy = jax.tree.map(lambda x: x[None, ...] if x is not None else None,
                         sample_input(global_extra=args.chain_dims))
    params = agent.init(jax.random.PRNGKey(args.seed), init_rstate(args.rnn_type), dummy)
    if args.init:
        p = Path(args.init)
        if p.is_dir():
            p = p / "params.msgpack"
        with open(p, "rb") as f:
            old = flax.serialization.from_bytes(None, f.read())
        params, rep = merge_params_by_shape(params, old)
        print(f"[init] 继承 {rep['n_loaded_params']}/{rep['n_total_params']} 参数，fresh {rep['n_new_params']}",
              flush=True)

    opt = optax.adam(args.lr)
    opt_state = opt.init(params)
    rstate0 = init_rstate(args.rnn_type)

    def loss_fn(params, obs, mask, target):
        _rs, logits, _ = agent.apply(params, rstate0, obs)
        logits = jnp.where(mask > 0.5, logits, -1e9)
        logp = jax.nn.log_softmax(logits, axis=-1)
        return -jnp.mean(jnp.take_along_axis(logp, target[:, None], axis=-1))

    @jax.jit
    def train_step(params, opt_state, obs, mask, target):
        loss, grads = jax.value_and_grad(loss_fn)(params, obs, mask, target)
        updates, opt_state = opt.update(grads, opt_state, params)
        params = optax.apply_updates(params, updates)
        return params, opt_state, loss

    tr_cards, tr_globs, tr_actions, tr_masks, tr_targets = tr

    def top1_of(parts):
        c, g, a, m, t = parts
        _rs, logits, _ = agent.apply(params, rstate0, build_obs(c, g, a))
        masked = np.where(m > 0.5, np.asarray(logits), -1e9)
        return float((masked.argmax(axis=1) == t).mean()), len(t)

    for ep in range(args.epochs):
        order = rng.permutation(len(tr_cards))
        losses = []
        for i in range(0, len(tr_cards), args.batch):
            idx = order[i:i + args.batch]
            params, opt_state, loss = train_step(
                params, opt_state, build_obs(tr_cards[idx], tr_globs[idx], tr_actions[idx]),
                jnp.asarray(tr_masks[idx]), jnp.asarray(tr_targets[idx]))
            losses.append(float(loss))
        if (ep + 1) % 10 == 0 or ep == 0:
            print(f"[epoch {ep + 1}/{args.epochs}] loss={np.mean(losses):.4f}", flush=True)

    # 闸位 top-1（离线门）：训练集 + 留出集分别报
    t1_tr, n_tr = top1_of(tr)
    print(f"[gate] top1_train={t1_tr:.3f}（n={n_tr}）", flush=True)
    t1_ho = None
    if ho is not None:
        t1_ho, n_ho = top1_of(ho)
        print(f"[gate] top1_holdout={t1_ho:.3f}（n={n_ho}）", flush=True)

    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    with open(out / "params.msgpack", "wb") as f:
        f.write(flax.serialization.to_bytes(params))
    meta = {
        "kind": "g1_gate_bc", "ts": time.strftime("%Y-%m-%d %H:%M:%S"),
        "bc_dirs": [str(d) for d in args.bc_dir], "init": args.init,
        "samples": int(n), "train": int(len(tr_cards)), "holdout": int(n_hold),
        "epochs": args.epochs, "lr": args.lr,
        "top1_train": t1_tr, "top1_holdout": t1_ho,
        "chain_dims": args.chain_dims, "seed": args.seed,
    }
    with open(out / "meta.json", "w", encoding="utf-8") as f:
        json.dump(meta, f, ensure_ascii=False, indent=2)
    print(f"[done] {out / 'params.msgpack'}", flush=True)


if __name__ == "__main__":
    main()

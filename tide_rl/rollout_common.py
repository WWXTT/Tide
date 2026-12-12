"""
共享 rollout 工具（quick_train_tcp / train_tide_complete 共用）。

核心约定：对局跨更新窗口延续。
之前的问题：每次 rollout 开头 env.reset() 把进行中的对局丢掉——128 步窗口远短于
一局对局（数百步），step_count 又随 reset 清零，500 步超时永不触发 → done 永远
观察不到 → episode 统计恒 0。修复后 (obs, rstate) 由调用方跨更新携带，只在
episode 结束时 reset。
"""

import numpy as np
import jax
from collections import namedtuple

from tide_features import (init_rstate, MAX_CARDS, N_ID_SLOTS,
                           CARD_SLOT_VALID, CARD_SLOT_CONTROLLER, CARD_ID_SLOTS,
                           CARD_SLOT_ZONE_KIND, CARD_SLOT_UNMET_MASK, CARD_SLOT_FIXABLE,
                           ZONE_KIND_HAND, MAX_ACTIONS, ACTION_F_KEY_BURN, N_NAME_POOL)
# 辅助头标签的归一化除数与模型输出共用一个常量（AUX_REMAIN_STEPS_DIV）——两侧各写一份就会漂
from tide_agent import AUX_REMAIN_STEPS_DIV

# 完结对局统计（2026-11-02 训练管线加固扩容，原 3 元组 (ret, len, timeout)）：
#   ret         整局回报（双座 actor-centric 原始累计——自对弈下混两座次，仅作监控量）
#   len         步数
#   timeout     是否 Python 侧超时判负
#   shaping_ret 非终局奖励小计（λ·ΔΦ 塑形 + 无进展扣分；λ=0 时恒 0。
#               终局步奖励 = ret − shaping_ret，两分量拆分供「塑形在回报中的占比」统计）
#   winner      Unity 报的胜者座次（"0"=P1 / "1"=P2 / ""=平局或超时截断）
#   model_seat  vs 脚本口径的模型座次（自对弈 -1）——W/L/D 统计的视角映射用
#   theme       本局模型侧卡组主题 key（red/green/blue；v19 2026-11-20 绿套补盲：
#               绿专项统计「绿局平均局长」的归属键；取自 env.carry_ep_theme——
#               reset 响应 info.modelTheme / tide_env_tcp._last_model_theme 同源）
#   pool        v25 2026-12-04：本局模型卡组来源（theme/random30/doped:red/…）——训练分布
#               （--model-pool）的分源胜率读数；取自 env.carry_ep_pool / _last_model_pool
EpisodeStats = namedtuple("EpisodeStats", "ret len timeout shaping_ret winner model_seat theme behavior pool")
# behavior（2026-11-23 B4 用户口径）：本局模型侧行为计数，取自终局 info：
#   {"sac": 牺牲次数, "rec": 归根次数, "chain": 是否走通「先牺牲→后归根」, "agros": 14 费大哥落地次数,
#    "agros_turn": 首次落地全局回合号(0=从未)}。老协议无这些字段时为空 dict（下游按 0 处理）。


def _behavior_of(info):
    """2026-11-23 B4：终局 info → 本局模型行为计数（老协议无字段 → 空 dict，下游按 0 处理）。
    追加（同日晚）：绿成长 grow/land_t1/land_t3、红法术线 blood/bomb/combo。
    链进度 chain_bits/chain_done（decider 座位闩位；chain_done=aux 第三标签「本局是否
    到达目标态」的标签源）。老协议无字段时按缺省 0——零破坏。"""
    if not isinstance(info, dict) or ("mSac" not in info and "mAgros" not in info):
        return {}
    return {"sac": int(info.get("mSac", 0)), "rec": int(info.get("mRec", 0)),
            "chain": int(info.get("mChain", 0)), "agros": int(info.get("mAgros", 0)),
            "agros_turn": int(info.get("mAgrosTurn", 0)),
            # G2-a（2026-12-02）：本局前缀是否在 payoff 前置态交棒 / 上限兜底（互斥）
            "prefixed": int(info.get("mPrefixed", 0)),
            "prefix_timeout": int(info.get("mPrefixTimeout", 0)),
            # G2-b（2026-12-03）：交棒前「归根前段」Setup 失败（1=失败；仅 prefixMode=1 会产生）
            "prefix_setup_fail": int(info.get("mPrefixSetupFail", 0)),
            # 分步编码 M1（2026-12-05）：本局模型点中 M1 option 且执行成功（0/1）/ M1 端态成功（0/1）。
            # 训练 stats 的 M1 识别率/达成率数据源（分母=green_games）；m1_un_* = 无引导局口径，
            # m1_guide = 本步所在局引导档（0=无引导，用来分无导局分母）。
            "m1_pick": int(info.get("m1Pick", 0)),
            "m1_done": int(info.get("m1Done", 0)),
            "m1_un_pick": int(info.get("m1UnPick", 0)),
            "m1_un_done": int(info.get("m1UnDone", 0)),
            "m1_guide": int(info.get("m1Guide", 0)),
            # 分步编码 M1 奖惩（2026-12-07）：pick/done 只记「点了且成功」；miss=窗口开着却没点
            # （本局放弃 M1），abort=点了但执行器中止（Rejected）。各 0/1；m1_un_* = 无导局口径。
            # 训练 stats 的 m1_miss_games / m1_abort_games 数据源（分母=green_games）。
            "m1_miss": int(info.get("m1Miss", 0)),
            "m1_abort": int(info.get("m1Abort", 0)),
            "m1_un_miss": int(info.get("m1UnMiss", 0)),
            "m1_un_abort": int(info.get("m1UnAbort", 0)),
            # M1 判别闸（2026-12-07）：本局答开/答不开/问时 key 齐否（各 0/1）。
            # 训练 stats 由这三列组合出判别混淆矩阵：key 齐答不开 / key 不齐答开 = 误判。
            "m1_judge_yes": int(info.get("m1JudgeYes", 0)),
            "m1_judge_no": int(info.get("m1JudgeNo", 0)),
            "m1_key_ready": int(info.get("m1KeyReady", 0)),
            # M2 判别闸（2026-12-07）：答开/答不开/label（CanStart(ModeOpenT4)）各 0/1
            "m2_judge_yes": int(info.get("m2JudgeYes", 0)),
            "m2_judge_no": int(info.get("m2JudgeNo", 0)),
            "m2_key_ready": int(info.get("m2KeyReady", 0)),
            # P1 路线宏教师（2026-12-07）：route_active=路线 key 一次判（1=RouteActive）；
            # route_m1/route_m2=本局 M1/M2 宏执行成功（各 0/1）。分母=route_active_games（P1 验收口径）。
            "route_active": int(info.get("routeActive", 0)),
            "route_m1": int(info.get("routeM1", 0)),
            "route_m2": int(info.get("routeM2", 0)),
            # P2 单步教师（2026-12-07）：本局路线内模型决策步数/教师行命中数（终局 info 的
            # 每局累计计数器；命中率=teacher_rows 命中/teacher_rows，P2 冒烟验收口径）。
            "teacher_rows": int(info.get("teacherSteps", 0)),
            "teacher_hits": int(info.get("teacherHits", 0)),
            "grow": int(info.get("mGrow", 0)),
            "land_t1": int(info.get("mLandT1", -1)), "land_t3": int(info.get("mLandT3", -1)),
            "blood": int(info.get("mBlood", 0)), "bomb": int(info.get("mBomb", 0)),
            "combo": int(info.get("mCombo", 0)),
            # 2026-11-23 考察项：攻击目标分类（safe=打已横置且无警戒→不吃反击）
            "atk_safe": int(info.get("mAtkSafe", 0)),
            "atk_risky": int(info.get("mAtkRisky", 0)),
            "atk_face": int(info.get("mAtkFace", 0)),
            "atk_any": int(info.get("mAtkAny", 0)),
            # 链进度闩位（decider 座位；终局步=全量；只作读数/aux 标签，无奖励）
            "chain_bits": int(info.get("chainBits", 0)),
            "chain_done": 1 if info.get("chainDone") else 0,
            # 动作预测 S4（v23 2026-11-29 晚）：本局 mask 事件奖励累计（info.mMaskSum；λ=0 时恒 0）
            "mask_rew": float(info.get("mMaskSum", 0.0)),
            # K1（2026-11-29）：本局时限奖励累计（info.mHeroBonus；λ_hero=0 时恒 0）
            "hero_rew": float(info.get("mHeroBonus", 0.0)),
            }


def _keep_labels_of(info):
    """v24 P2（2026-12-01）：step/reset 响应 info.keepLabels → (MAX_CARDS,) float32 或 None。

    C# TideHeadlessDriver.BuildKeepLabels 按**该停靠点 decider** 的手牌槽写 1=keep/0=dump/
    -1=非手牌槽（非绿循环卡组=空表）。对齐口径与 seats 相同：info 来自上一步响应，描述的
    正是本步 obs 的决策方。老协议（无键/空表）→ None（该步 keep loss 不计）。"""
    raw = (info or {}).get("keepLabels")
    if not isinstance(raw, (list, tuple)) or len(raw) != MAX_CARDS:
        return None
    return np.asarray(raw, dtype=np.float32)


def _teacher_row_of(info):
    """单步教师（P2 2026-12-07 建；2026-12-10 起标签源换成 M3 段）：step/reset 响应 info.teacherRow → int（-1=无教师）。

    C# TideHeadlessDriver.BuildResult 经 GreenStepTeacher.TryNextM3 给「M3 setup 链下一步」的
    动作表行下标（开关 TIDE_M3_TEACHER=1：刻度 ≥5、模型座主阶段停靠；垫地 → 沃土 → 垫地 → 献 → 归根 →
    回铺 → 阿格洛斯 / 小精灵）。12-07 的 M1/M2 段（TryNextRow）自 P1 final 起无调用方。
    与 keepLabels 同口径：info 描述**下一个** obs 的决策点；reset 响应带第一个 obs 的标签。
    老协议无键 → -1（该步 CE 不计）。"""
    raw = (info or {}).get("teacherRow", -1)
    try:
        return int(raw)
    except (TypeError, ValueError):
        return -1


# ============================== 信念批次（2026-12-04）信念头标签 / 预言 argmax ==============================

def _belief_of(info):
    """step/reset 响应 info.belief → dict 或 None（老协议无键 → None，该步信念 loss 不计）。

    字段：oppHand/oppDeck=对手隐藏手牌/牌库卡名桶列表；playSeat/playType=本步最后一张手牌
    出牌的座次/类别（-1=无）；prophecyType/prophecyGroup=当前动作表逐行预言行元数据。"""
    raw = (info or {}).get("belief")
    if not isinstance(raw, dict):
        return None
    return raw


def _belief_name_row(indices):
    """桶下标列表 → (N_NAME_POOL,) float32 multi-label 目标；None/越界忽略。"""
    row = np.zeros((N_NAME_POOL,), dtype=np.float32)
    if isinstance(indices, (list, tuple)):
        for idx in indices:
            try:
                i = int(idx)
            except (TypeError, ValueError):
                continue
            if 0 <= i < N_NAME_POOL:
                row[i] = 1.0
    return row


def belief_labels(per_step_belief, per_step_play, seats, dones):
    """信念批次 信念头标签构造（只进 loss）。

    Args:
        per_step_belief: 每步决策时的 info.belief（dict/None）——对手当前隐藏手牌/牌库（名字 multi-label）
        per_step_play: 每步**动作执行后**的 (playSeat, playType)（来自该步响应 info.belief；
                       -1=该步无手牌出牌）
        seats: 每步行动方座次（info.toPlay）或 None
        dones: 每步是否 episode 结束

    Returns:
        hand_target/deck_target (T, N_NAME_POOL) float32；name_valid (T,) float32；
        type_target (T,) int32；type_valid (T,) float32。
        - hand/deck：决策时隐藏内容直接作 multi-label（标签只在训练期可见，不进观测）。
        - type：对每一步 i，向前找**同局内第一条对手手牌出牌**的类别（1..3 → 0..2）；
          找不到（窗口内未发生/已终局）→ valid=0。
    """
    T = len(per_step_belief)
    hand_target = np.zeros((T, N_NAME_POOL), dtype=np.float32)
    deck_target = np.zeros((T, N_NAME_POOL), dtype=np.float32)
    name_valid = np.zeros((T,), dtype=np.float32)
    type_target = np.zeros((T,), dtype=np.int32)
    type_valid = np.zeros((T,), dtype=np.float32)
    for i, b in enumerate(per_step_belief):
        if not isinstance(b, dict):
            continue
        name_valid[i] = 1.0
        hand_target[i] = _belief_name_row(b.get("oppHand"))
        deck_target[i] = _belief_name_row(b.get("oppDeck"))

    if seats is None or T == 0 or any(s is None for s in seats):
        return hand_target, deck_target, name_valid, type_target, type_valid
    seats = np.asarray(seats)
    dones = np.asarray(dones, dtype=bool)
    play_seat = np.array([p[0] if p else -1 for p in per_step_play], dtype=np.int32)
    play_type = np.array([p[1] if p else -1 for p in per_step_play], dtype=np.int32)
    for i in range(T):
        opp = 1 - int(seats[i])
        for k in range(i, T):
            if k > i and dones[k - 1]:
                break  # 本局已终局/换局——不拿下一局的首张出牌当标签
            if play_seat[k] == opp and play_type[k] in (1, 2, 3):
                type_target[i] = play_type[k] - 1
                type_valid[i] = 1.0
                break
    return hand_target, deck_target, name_valid, type_target, type_valid


def key_mask_schedule(global_step, expand, until, release):
    """v24 P2（2026-12-01，用户拍板三段退火）：绿 key 铺地行禁令的 (sev_threshold, release_frac)。

    - step < expand（默认 50k）   → (1.5, 0)   只禁「烧手里最后一张归根/阿格洛斯」（[8]==2）
    - expand ≤ step < until（100k）→ (0.5, 0)   扩到整个 keep 集（[8]≥1）
    - until ≤ step < until+release（50k）→ (0.5, t)  线性放开：被禁行按比例 t 随机解禁
    - 之后 / until≤0（关）        → (None, 0)  全开，key 保护靠策略自己学
    评估/探针/greedy 永不走本表（只在训练 rollout 采样+更新两侧同口径使用）。"""
    if until <= 0:
        return None, 0.0
    if global_step < expand:
        return 1.5, 0.0
    if global_step < until:
        return 0.5, 0.0
    t = (global_step - until) / max(release, 1)
    if t >= 1.0:
        return None, 0.0
    return 0.5, float(t)


def _key_row_ban(obs, sev_threshold, release_frac, rng):
    """v24 P2：本步 obs 的 key 铺地行禁矩阵（bool (MAX_ACTIONS,)）。
    sev = actions_[:, ACTION_F_KEY_BURN]（-1=非逐张铺地行/0=非 key/1=keep 集/2=最后一张）；
    ban = sev >= sev_threshold；release_frac>0 时被禁行按该概率随机解禁（线性放开的
    随机口径——宏观解禁比例无偏；宏观行恒不 banned：macro 行 [8]=-1、EndTurn 同）。"""
    acts = np.asarray(obs["actions_"], dtype=np.float32)
    ban = acts[:, ACTION_F_KEY_BURN] >= sev_threshold
    if release_frac > 0.0 and ban.any():
        rng, rel_key = jax.random.split(rng)
        unban = np.asarray(jax.random.bernoulli(rel_key, release_frac, shape=ban.shape))
        ban = ban & ~unban
    return ban, rng


def _hand_slots(cards):
    """己方手牌槽下标：valid ∧ controller=0（我）∧ zoneKind=手牌（v23 观测列，见 tide_features）。"""
    c = np.asarray(cards, dtype=np.float32)
    keep = ((c[:, CARD_SLOT_VALID] > 0.5)
            & (c[:, CARD_SLOT_CONTROLLER] < 0.5)
            & (np.rint(c[:, CARD_SLOT_ZONE_KIND]) == ZONE_KIND_HAND))
    return np.nonzero(keep)[0]


def mask_aux_labels(obs_list, seats, dones):
    """动作预测 S3 标签（2026-11-29，docs/动作预测_实施计划.md §3.1）：

    「该手牌在**同一条座次的下一个决策点**是否可用」= BCE 目标；只对手牌槽有效。
    对齐方式=身份列 [15..29) 逐位相等（同内容卡可互换——副本张数不影响语义）；
    该卡已离手（打掉/弃掉/进牌库）或窗口内找不到下一步 → 该槽 valid=0（不计 loss）。
    座次缺失（旧协议 seats=None）→ 全零（训练侧 mask 全 0，loss=0，零破坏）。

    Args:
        obs_list: 每步 obs dict（至少含 "cards"）
        seats: 每步行动方座次（info.toPlay）或 None
        dones: 每步是否 episode 结束

    Returns:
        (target, valid, fixable) 各 (T, MAX_CARDS) float32：
          target=1[下一步该卡可用]；valid=1 该槽参与 loss；fixable=1[t 时该卡 fixable=1]
          （fixable 只用于读数「fixable_to_usable」转化率，不是训练目标）
    """
    n = len(obs_list)
    target = np.zeros((n, MAX_CARDS), dtype=np.float32)
    valid = np.zeros((n, MAX_CARDS), dtype=np.float32)
    fixable = np.zeros((n, MAX_CARDS), dtype=np.float32)
    if seats is None or n == 0:
        return target, valid, fixable
    seats = np.asarray(seats)
    dones = np.asarray(dones, dtype=bool)
    # obs 字典的键是 "cards_"（tide_features.sample_input / tide_env 口径）；兼容直接传 "cards"
    key = "cards_" if "cards_" in obs_list[0] else "cards"
    cards = [np.asarray(o[key], dtype=np.float32) for o in obs_list]

    for i in range(n):
        hand_i = _hand_slots(cards[i])
        if hand_i.size == 0:
            continue
        # 同一条局内、同座次的下一条决策点（跨 episode 边界不算——那是另一局的手牌）
        j = -1
        for k in range(i + 1, n):
            if dones[k - 1]:
                break
            if seats[k] == seats[i]:
                j = k
                break
        if j < 0:
            continue
        hand_j = _hand_slots(cards[j])
        if hand_j.size == 0:
            continue
        id_j = cards[j][hand_j][:, CARD_ID_SLOTS]
        for s in hand_i:
            ident = cards[i][s, CARD_ID_SLOTS]
            hit = np.nonzero((id_j == ident).all(axis=1))[0]
            if hit.size == 0:
                continue  # 该卡已离手/不在手牌 → 本步不计
            t = hand_j[hit[0]]
            target[i, s] = 1.0 if cards[j][t, CARD_SLOT_UNMET_MASK] == 0.0 else 0.0
            valid[i, s] = 1.0
            fixable[i, s] = 1.0 if cards[i][s, CARD_SLOT_FIXABLE] > 0.5 else 0.0
    return target, valid, fixable


def rollout_single_env(agent_apply, params, env, obs, rstate, num_steps, rng, rnn_type="gru",
                       pending=(0.0, 0, 0.0), log_every_steps=0, seat=None,
                       prune_loop_steps=True, identity_dropout=0.0, key_mask=None,
                       cur_info=None):
    """从 (obs, rstate) 续跑 num_steps；episode 结束自动 reset 并重置 rstate。

    Args:
        obs / rstate: 上一窗口末尾的观测与 RNN 状态（首次由调用方 env.reset() 获得）
        pending: (return, length, shaping_ret) 上一窗口末尾未完结 episode 的累计
                 （本窗口接着累计；第三项 2026-11-02 加，跨窗口塑形分量不丢）
        log_every_steps: >0 时每 N 步打印一次窗口内进度（心跳）
        seat: 传入 obs 的行动方座次（info.toPlay，0/1）——自对弈 GAE 座次修正用；
              None（旧协议/调用方未传）则整窗不记录座次，退回单代理口径
        prune_loop_steps: L3-A 循环空转步剪枝（2026-11-18 循环治理 §5.4）——回合内
              出现 info.loopPruned 时，该回合在本窗口内的全部步 learner 置 0
              （回合级回溯：空转步不进 PPO 批次，与「对手步剔除」同一条通道；
              GAE 仍在全序列上算，只在入批时过滤行）。--no-prune 回退旧口径。
        identity_dropout: 身份通路训练期 dropout 概率 p（二期 S1-2，2026-11-26）。>0 时
              每个学习者步先抽乘子 keep = Bernoulli(1-p)/(1-p)，形状 (1, MAX_CARDS,
              N_ID_SLOTS)（逐身份槽独立；期望保持），记入 data["id_keep"]，并以
              agent_apply(params, rstate, obs_batch, id_keep=keep) 前向——更新期必须把
              **同一个**乘子传回模型（train_tide_complete.ppo_update），采样 logprob 与首个
              epoch 重算才同口径（ratio 精确为 1）。对手步的学习者链前向与价值 bootstrap
              不带 dropout（eval 口径）。=0（默认）逐字走旧调用形态
              agent_apply(params, rstate, obs_batch) 且不产 id_keep（quick_train_tcp 等旧调用方零差）。
        key_mask: v24 P2（2026-12-01）绿 key 铺地行退火禁令 (sev_threshold, release_frac)
              或 None=关——学习者步采样前把 actions_[:, 8] >= sev_threshold 的行 logits 压
              -1e9（与合法性 mask 同常数），并记入 data["key_row_ban"]（更新期 logprob 重算
              同口径传入 ppo_update——采样/更新两侧必须同一份禁矩阵，否则 ratio 有偏）。
              由 train 侧按 global_step 经 key_mask_schedule 算好逐窗口传入；评估/greedy
              永不传（真策略口径）。
        cur_info: 上一步/reset 响应的 info（描述本窗口首个 obs）；用于取首步 keep/信念标签与
              预言行元数据。None = 空表（首步信念标签不计）

    对手池快照对手（2026-11-02 C 期）：env 带 opponent_params/learner_seat 属性
    （OpponentPoolEnv，checkpoints/fsp 来源）时，非学习者座次的决策由快照参数驱动——
    - 学习者链 RNN 恒由**当前参数**逐步前向（含对手步），values/logits 口径与纯
      selfplay 单链完全同构 → 座次修正 GAE 的全序列 critic 递推不缺值；
    - 对手链 RNN 只在对手步由快照参数前向（对手自己的递归上下文），仅供其选动作；
    - 对手步 logprob/value 记 0、learner 记 False——PPO 批次经 data["learner"]
      过滤后只含学习者步（对手行为的 ratio 无意义，必须剔除）。
    对手链跨窗口暂存在 env.carry_rstate_opp（对局跨窗口延续不丢上下文）。

    Returns:
        data: dict{obs, rstates, actions, logprobs, rewards, dones, values,
                   seats(可None), next_seat(可None), learner,
                   aux_labels, aux_mask, id_keep(可None)}
              rstates = 每步前向实际使用的 incoming rstate（更新期重算 logprob 用，
              与采样口径一致——不能在更新期用重置态重算，否则 ratio 错位）
              seats = 每步行动方座次；next_seat = 窗口末携带 obs 的行动方座次
              （bootstrap 符号用）；中途 toPlay 缺失则两者置 None
              learner = 每步是否学习者决策（无快照对手时恒 True）
              model_theme (T,) 字符串 = 每步所在局的模型侧卡组主题 key（red/green/blue；""=未知，
              旧调用方宿主无 carry_ep_theme 时）——2026-12-11 红自锚按它挑「执锚定卡组的学习者步」；
              不参与任何标签/损失口径
              aux_labels (num_steps, 3) float32 = 辅助头标签 [剩余步数/512, timeout,
              本局到达链目标态]——二期 S1-4 + S3-3（2026-11-26），
              aux_mask (num_steps,) float32 = 1 表示该步标签有效——二期 S1-4
              （2026-11-26）：标签只在**所属局完结时**才知道，按局回填到该局在本窗口内的
              全部步。跨窗口续跑的局，前段步在更早的窗口（当时已入批、无法追溯），只有
              本窗口内的步拿得到标签；窗口末仍未完结的局 aux_mask=0（aux loss 不计）
              id_keep (num_steps, MAX_CARDS, N_ID_SLOTS) float32 = 身份通路 dropout 乘子
              （identity_dropout>0 时才有；对手步占位为全 1——该步本就不入学习者批次）
              mask_target/mask_valid/mask_fixable (num_steps, MAX_CARDS) float32 = 动作预测 S3
              标签（v23 2026-11-29）：手牌「同座次下一条决策点是否可用」/ 该槽是否计 loss /
              该卡 t 时 fixable（只作读数）；座次缺失时全零。见 mask_aux_labels。
              keep_target/keep_valid (num_steps, MAX_CARDS) float32 = keep-set 头标签（v24 P2
              2026-12-01）：info.keepLabels（C# GreenPlan.BuildKeepSet，与 obs 同一停靠点
              decider 对齐）→ target=1[keep]/valid=label>=0；缺失（老协议/局首步）全零不计。
              key_row_ban (num_steps, MAX_ACTIONS) bool = v24 P2 key 铺地行禁矩阵
              （key_mask=None 时全 False；对手步占位 False——本就不入学习者批次）。
              belief_hand_target/belief_deck_target (num_steps, N_NAME_POOL) float32、
              belief_name_valid (num_steps,) float32、belief_type_target (num_steps,) int32、
              belief_type_valid (num_steps,) float32 = 信念批次（2026-12-04）信念头标签；
              老协议无 info.belief 时 valid 全 0（loss=0）。
              next_info: 窗口末 info（描述携带 obs 的决策点；下窗口的 cur_info）
        next_obs, next_rstate: 窗口末尾状态（交给下一窗口续跑）
        rng
        episodes: 本窗口内完结 episode 的 [EpisodeStats, ...]（含跨窗口累计）
        pending: (return, length, shaping_ret) 窗口末仍未完结的累计
    """
    obs_list = []
    rstates_list = []
    actions_list = []
    logprobs_list = []
    rewards_list = []
    dones_list = []
    values_list = []
    learner_list = []
    # 每步所在局的模型侧卡组主题（2026-12-11 红自锚：train 侧按「执某套的学习者步」挑锚行）。
    # 取 env.carry_ep_theme——与 EpisodeStats.theme 同源（调用方首局登记、局末 reset 后刷新）；
    # 非 setattr 宿主/旧调用方缺该属性 → ""（锚行自然为空）。
    theme_list = []
    seats_list = [] if seat is not None else None
    episodes = []
    ep_ret, ep_len, ep_shaping = pending
    # v24 P2：keep 标签（与 obs 同停靠点对齐——见 _keep_labels_of）与 key 行禁矩阵
    keep_list = []          # 每步 (MAX_CARDS,) float32 或 None（老协议/局首步）
    cur_keep = None         # 上一步响应 info 的 keepLabels = 本步 obs 决策方的标签
    key_ban_list = []       # 每步 (MAX_ACTIONS,) bool（学习者步=key_mask 产物，否则全 False）
    key_mask_sev, key_mask_release = key_mask if key_mask is not None else (None, 0.0)
    # P2 单步教师（2026-12-07）：每步的 CE 标签 = 上一步/reset 响应 info.teacherRow（-1=无）；
    # 与 cur_keep 同机制（cur_info 由调用方跨窗口携带）。
    teacher_list = []       # 每步 int（-1=该步无教师行，CE 不计）
    # 信念批次（2026-12-04）：信念头标签——cur_belief=本步决策时 info.belief（对手隐藏手牌/牌库），
    # per_step_play=本步响应 info.belief 的 (playSeat, playType)（Python 前向扫描出「下一张
    # 对手出牌」类别）。cur_info 由调用方跨窗口携带（reset 响应），缺省空表。
    belief_rows = []
    play_rows = []
    cur_belief = _belief_of(cur_info)
    # P2 单步教师：本步 obs 的教师行标签（cur_info 的 teacherRow；首步=reset 响应携带）
    cur_teacher = _teacher_row_of(cur_info)
    cur_info = cur_info or {}
    # 对手链跨窗口续跑（env 是 OpponentPoolEnv 且本局有快照对手时非 None）
    rstate_opp = getattr(env, "carry_rstate_opp", None)

    # ---- 辅助头标签（二期 S1-4；S3-3 2026-11-26 扩第三维）：局完结时回填，见 docstring ----
    # [0]=剩余步数/512（线性）、[1]=timeout（0/1）、[2]=本局是否到达链目标态（0/1——
    # info.chainDone，decider 座位 bit3；随机卡组/未达=0。旧 checkpoint 的 aux 头 2 维
    # ≠3 维，经 merge_params_by_shape 热启动时该头自动落 fresh 初始化）
    aux_labels = np.zeros((num_steps, 3), dtype=np.float32)
    aux_mask = np.zeros((num_steps,), dtype=np.float32)
    # 2026-12-07 判别闸辅助 BCE 标签（备用；train 侧 gate_aux_coef=0 时不计）：
    # 两列=[M1 可开, M2 可开]；只在「闸被问」的那一步有效（gate_mask=1）。
    # 标签取该步动作后 info 的 m1KeyReady / m2KeyReady（描述的是动作**前**的决策态，与 obs[step] 对齐）。
    gate_label = np.zeros((num_steps, 2), dtype=np.float32)
    gate_mask = np.zeros((num_steps, 2), dtype=np.float32)
    id_keep_list = []
    ep_win_start = 0        # 当前局在本窗口的首步下标（跨窗口续跑的局 = 0）
    ep_len_at_start = ep_len  # 当前局在窗口首步之前已累计的步数（跨窗口前段；新局 = 0）

    # ---- L3-A 循环空转步剪枝状态（2026-11-18 循环治理 §5.4）----
    # 回合边界用 info.turn 跳变检测：cur_turn = 本步行动时的回合号（上一步响应的
    # info.turn；窗口首步未知为 None——首步边界不判，仅窗口边界 ≤1 回合段的归段误差，
    # 剪枝口径可接受）。turn_start = 当前回合在本窗口的首步下标；turn_loop_pruned =
    # 该回合内出现过 info.loopPruned（L1 cycle/stall 或 L2 budget 收口）——回合结束
    # （turn 跳变 / done / 窗口尾）时把 [turn_start, end) 的 learner 全部置 0（回合级
    # 回溯：含触发步之前的空转步）。旧协议（无 loopPruned 键）恒 False，零行为差。
    cur_turn = None
    turn_start = 0
    turn_loop_pruned = False
    loop_events = 0      # L1 收口次数（loopReason= cycle/stall）
    loop_budget = 0      # L2 收口次数（loopReason= budget）
    loop_pruned_steps = 0  # 本窗口被置 learner=0 的步数
    max_turn_actions = 0   # 单回合步数峰值（info.turnActions）

    for step in range(num_steps):
        # 转为 batch（h_actions_ 为 None 的树节点保持 None）
        obs_batch = jax.tree.map(lambda x: x[None, ...] if x is not None else None, obs)

        # 对手池归属：本局有快照对手且行动方不是学习者 → 对手步
        opp_params = getattr(env, "opponent_params", None)
        opp_active = opp_params is not None
        if opp_active and seat is None:
            # 座次是快照对手归类的唯一依据，缺失=协议回归——静默降级会把对手步
            # 混进学习者批次（错误 logprob 污染 PPO），必须响亮失败
            raise RuntimeError(
                "对手池快照对手在局但 info.toPlay 座次缺失——无法归属决策点，拒绝继续 rollout")
        opp_step = opp_active and seat != env.learner_seat

        # 身份通路 dropout 乘子（二期 S1-2）：只在学习者步抽；对手步不带（eval 口径）
        keep = None
        if not opp_step and identity_dropout > 0.0:
            rng, drop_key = jax.random.split(rng)
            keep = jax.random.bernoulli(
                drop_key, 1.0 - identity_dropout, shape=(1, MAX_CARDS, N_ID_SLOTS)
            ) / (1.0 - identity_dropout)

        # 学习者链前向（记录 incoming rstate 供更新期同口径重算；对手步也走——
        # critic 值保证 GAE 全序列递推不缺位，链动态与纯 selfplay 单链同构）
        rstates_list.append(rstate)
        if keep is None:
            rstate, logits, value = agent_apply(params, rstate, obs_batch)
        else:
            rstate, logits, value = agent_apply(params, rstate, obs_batch, id_keep=keep)
        id_keep_list.append(None if keep is None else np.asarray(keep[0], dtype=np.float32))
        logits = logits[0]
        value = value[0]
        values_list.append(float(value))

        if opp_step:
            # 对手链前向（快照参数，仅供选动作）+ 其分布采样（FSP「平均行为」=
            # 按旧策略的随机性打，不做贪心）。窗口中途接管的快照对手局对手链冷启动。
            if rstate_opp is None:
                rstate_opp = init_rstate(rnn_type)
            rstate_opp, opp_logits, _ = agent_apply(opp_params, rstate_opp, obs_batch)
            rng, subkey = jax.random.split(rng)
            action = jax.random.categorical(subkey, opp_logits[0])
            action_np = int(action)
            logprobs_list.append(0.0)   # 对手步不进 PPO 批次（占位对齐，过滤后剔除）
            learner_list.append(False)
            key_ban_list.append(np.zeros(MAX_ACTIONS, dtype=bool))  # v24：占位（不入学习者批次）
        else:
            # v24 P2：key 铺地行退火禁令——采样前压 -1e9（与模型内合法性 mask 同常数）；
            # 禁矩阵入批（更新期 logprob 重算同口径，见 ppo_update 的 b_key_row_ban）。
            row_ban = None
            if key_mask_sev is not None:
                row_ban, rng = _key_row_ban(obs, key_mask_sev, key_mask_release, rng)
                if row_ban.any():
                    # jax→numpy 是只读视图，须拷贝后再压 -1e9；下游 categorical/log_softmax 吃 numpy
                    logits = np.array(logits, dtype=np.float32, copy=True)
                    logits[row_ban] = -1e9
            # 采样动作（logits 已在模型内屏蔽非法动作：-1e9）
            rng, subkey = jax.random.split(rng)
            action = jax.random.categorical(subkey, logits)
            action_np = int(action)
            # 预言类别已由 C# ProphecyTypeMemory 在 LAE 侧定稿（2026-12-04 二次定案）——
            # 这里不再按 belief_type 改选，采样到哪行就执行哪行。
            logprob = jax.nn.log_softmax(logits)[action_np]
            logprobs_list.append(float(logprob))
            learner_list.append(True)
            key_ban_list.append(row_ban if row_ban is not None
                                else np.zeros(MAX_ACTIONS, dtype=bool))

        # 记录
        obs_list.append(obs)
        actions_list.append(action_np)
        theme_list.append(str(getattr(env, "carry_ep_theme", "") or ""))
        if seats_list is not None:
            seats_list.append(seat)
        keep_list.append(cur_keep)
        # P2 单步教师：本步 obs 的教师行（CE 标签；-1=无教师）
        teacher_list.append(cur_teacher)
        # 信念批次：本步决策时的信念标签（对手隐藏手牌/牌库）+ 本步响应的出牌事件
        belief_rows.append(cur_belief)

        # 执行
        next_obs, reward, done, truncated, info = env.step(action_np)
        # 2026-12-07 判别闸辅助标签：info 的 m1JudgeYes/No 是**本局累计**——只在计数
        # 从 cur_info（上一步，闸前=0）跃迁的那一步取标签；否则闸后每一步都会被误标成闸步。
        m1_prev = int(cur_info.get("m1JudgeYes", 0) or 0) + int(cur_info.get("m1JudgeNo", 0) or 0)
        m1_cur = int(info.get("m1JudgeYes", 0) or 0) + int(info.get("m1JudgeNo", 0) or 0)
        if m1_cur > m1_prev:
            gate_label[step, 0] = float(info.get("m1KeyReady", 0) or 0)
            gate_mask[step, 0] = 1.0
        m2_prev = int(cur_info.get("m2JudgeYes", 0) or 0) + int(cur_info.get("m2JudgeNo", 0) or 0)
        m2_cur = int(info.get("m2JudgeYes", 0) or 0) + int(info.get("m2JudgeNo", 0) or 0)
        if m2_cur > m2_prev:
            gate_label[step, 1] = float(info.get("m2KeyReady", 0) or 0)
            gate_mask[step, 1] = 1.0
        # 信念批次：本步动作执行后的最后一张手牌出牌（belief_type 标签前向扫描用）；info.belief
        # 同时描述下一停靠点的隐藏手牌/牌库（与 next_obs 对齐，故下一步的 cur_belief 取它）。
        b_after = _belief_of(info)
        play_rows.append((int(b_after.get("playSeat", -1)), int(b_after.get("playType", -1)))
                         if b_after else (-1, -1))
        cur_belief = b_after
        cur_info = info or {}
        # v24 P2：本响应 info.keepLabels 描述「下一停靠点 decider」的手牌 keep 标签——
        # 与下一步的 obs 逐位对齐（seats 同机制）；done 后由 reset 响应覆写。
        cur_keep = _keep_labels_of(info)
        # P2 单步教师：本响应 info.teacherRow = 下一停靠点的教师行（与 next_obs 对齐；
        # done 后由 reset 响应覆写）
        cur_teacher = _teacher_row_of(info)

        rewards_list.append(reward)
        dones_list.append(done or truncated)
        ep_ret += reward
        ep_len += 1
        if not (done or truncated):
            ep_shaping += reward  # 非终局步奖励 = 塑形（λ=0 时恒 0）

        # ---- L3-A：收口步外显消费 + 回合级回溯剪枝（§5.4）----
        info_turn = info.get("turn")
        info_turn = info_turn if isinstance(info_turn, int) else None
        ta = info.get("turnActions")
        if isinstance(ta, int) and ta > max_turn_actions:
            max_turn_actions = ta
        if info.get("loopPruned", False):
            turn_loop_pruned = True
            if str(info.get("loopReason", "") or "") == "budget":
                loop_budget += 1
            else:
                loop_events += 1
        # 回合结束 = done（含 truncated）或本步后回合号跳变（对手回合整段自动打完也命中）
        turn_ended = bool(done or truncated) or (
            cur_turn is not None and info_turn is not None and info_turn != cur_turn)
        if turn_ended:
            if turn_loop_pruned and prune_loop_steps:
                for i in range(turn_start, step + 1):
                    if i < len(learner_list) and learner_list[i]:
                        learner_list[i] = False
                        loop_pruned_steps += 1
            turn_loop_pruned = False
            turn_start = step + 1

        obs = next_obs
        if done or truncated:
            ep_timeout = bool(info.get("timeout", False))
            episodes.append(EpisodeStats(
                ep_ret, ep_len, ep_timeout,
                ep_shaping, str(info.get("winner", "") or ""), int(info.get("modelSeat", -1)),
                getattr(env, "carry_ep_theme", ""), _behavior_of(info),
                getattr(env, "carry_ep_pool", "")))
            # ---- 辅助头标签回填（二期 S1-4）：该局在本窗口内的步 [ep_win_start, step] ----
            # 局内第 i 步（0 基）的剩余步数（含本步）= 该局总步数 ep_len − i；timeout 标签整局同值。
            # ep_len 此刻已含本步；跨窗口前段局的局内序号从 ep_len_at_start 起算。
            lo, hi = ep_win_start, step + 1
            idx_in_ep = np.arange(ep_len_at_start, ep_len_at_start + (hi - lo))
            aux_labels[lo:hi, 0] = (ep_len - idx_in_ep) / AUX_REMAIN_STEPS_DIV
            aux_labels[lo:hi, 1] = 1.0 if ep_timeout else 0.0
            aux_labels[lo:hi, 2] = 1.0 if info.get("chainDone") else 0.0  # S3-3 第三标签
            aux_mask[lo:hi] = 1.0
            ep_win_start, ep_len_at_start = step + 1, 0
            ep_ret, ep_len, ep_shaping = 0.0, 0, 0.0
            obs, info = env.reset()
            cur_keep = _keep_labels_of(info)  # v24 P2：新局首步的 keep 标签（reset 响应同源）
            cur_teacher = _teacher_row_of(info)  # P2 单步教师：新局首步的教师行（reset 响应同源）
            cur_belief = _belief_of(info)     # 信念批次：新局首步的隐藏手牌/牌库标签
            cur_info = info or {}
            rstate = init_rstate(rnn_type)
            # v19 绿套补盲：新局模型侧卡组主题随 reset 更新（tide_env_tcp._last_model_theme
            # = 本局实际下发的 key；"all" 口径每局随机抽一套——绿局长归属按此键统计）
            # v25 2026-12-04：同批登记模型卡组来源（theme/random30/doped:*）——分源胜率读数
            try:
                env.carry_ep_theme = str(getattr(env, "_last_model_theme", "") or "")
                env.carry_ep_pool = str(getattr(env, "_last_model_pool", "") or "")
            except AttributeError:
                pass  # 非 setattr 宿主（理论不可达，防御）
            # 新局对手来源已由壳采样（opponent_params 刷新）：有快照对手才重开对手链
            rstate_opp = init_rstate(rnn_type) if getattr(env, "opponent_params", None) is not None else None

        # 下一步行动时的回合号（done 后 info 已是 reset 响应——新局首步由此定）
        if not (done or truncated):
            cur_turn = info_turn
        else:
            cur_turn = None

        # 行动方座次推进：step/reset 响应的 info.toPlay 即下一决策点行动方
        # （done 后 info 来自 reset 响应）。中途缺失 → 整窗退回单代理口径。
        if seats_list is not None:
            to_play = info.get("toPlay")
            seat = int(to_play) if isinstance(to_play, int) and to_play >= 0 else None
            if seat is None:
                seats_list = None

        if log_every_steps and (step + 1) % log_every_steps == 0:
            print(f"  [rollout] step {step + 1}/{num_steps} episodes={len(episodes)}", flush=True)

    # 对手链暂存到壳上（对局跨更新窗口延续时下窗口续用；纯 selfplay 恒 None）
    try:
        env.carry_rstate_opp = rstate_opp
    except AttributeError:
        pass  # 非 setattr 宿主（理论不可达，防御）

    # 窗口尾兜底（L3-A）：回合仍开着但已触发过收口——本窗口内该回合已走步同样剪除
    #（触发已确证该回合空转；该回合在上窗口的前段步当时已消费、无法回溯，口径可接受）
    if turn_loop_pruned and prune_loop_steps:
        for i in range(turn_start, num_steps):
            if i < len(learner_list) and learner_list[i]:
                learner_list[i] = False
                loop_pruned_steps += 1

    # 身份 dropout 乘子整窗堆叠（二期 S1-2）；对手步占位全 1（该步本就不入学习者批次）
    id_keep_arr = None
    if identity_dropout > 0.0:
        id_keep_arr = np.stack([
            k if k is not None else np.ones((MAX_CARDS, N_ID_SLOTS), dtype=np.float32)
            for k in id_keep_list
        ])  # (num_steps, MAX_CARDS, N_ID_SLOTS)

    # ---- 动作预测 S3 标签（v23 2026-11-29）：同座次下一条决策点「该手牌是否可用」----
    # 需整窗 obs + 座次（seats）；窗口末没有下一条决策点的步 valid=0（不计 loss），
    # 口径见 mask_aux_labels。
    mask_target, mask_valid, mask_fixable = mask_aux_labels(obs_list, seats_list, dones_list)

    # ---- keep-set 头标签（v24 P2 2026-12-01）：info.keepLabels 直读（C# GreenPlan.BuildKeepSet
    #      单源），与 obs 同停靠点对齐；None 步（老协议/局首步）全零不计。----
    keep_target = np.zeros((num_steps, MAX_CARDS), dtype=np.float32)
    keep_valid = np.zeros((num_steps, MAX_CARDS), dtype=np.float32)
    for i, kl in enumerate(keep_list):
        if kl is None:
            continue
        keep_valid[i] = (kl >= 0.0).astype(np.float32)   # -1=非手牌槽/缺标签 → 不计 loss
        keep_target[i] = np.where(kl >= 0.0, np.clip(kl, 0.0, 1.0), 0.0)

    # ---- 信念批次 信念头标签（2026-12-04）：手牌/牌库卡名 multi-label + 下一张对手出牌类别 ----
    belief_hand_target, belief_deck_target, belief_name_valid, belief_type_target, belief_type_valid = \
        belief_labels(belief_rows, play_rows, seats_list, dones_list)

    # ---- v24 P2：key 行禁矩阵整窗堆叠（对手步占位 False）----
    key_row_ban = np.stack(key_ban_list) if key_ban_list else np.zeros(
        (num_steps, MAX_ACTIONS), dtype=bool)

    # ---- P2 单步教师（2026-12-07）：每步 CE 标签（-1=无教师行，loss 不计）----
    teacher_row = np.asarray(teacher_list, dtype=np.int32) if teacher_list else np.zeros(
        (num_steps,), dtype=np.int32)

    data = {
        "obs": obs_list,
        "rstates": rstates_list,
        "actions": np.array(actions_list, dtype=np.int32),
        "logprobs": np.array(logprobs_list, dtype=np.float32),
        "rewards": np.array(rewards_list, dtype=np.float32),
        "dones": np.array(dones_list, dtype=np.bool_),
        "values": np.array(values_list, dtype=np.float32),
        "seats": np.array(seats_list, dtype=np.int32) if seats_list is not None else None,
        "next_seat": seat if seats_list is not None else None,
        "learner": np.array(learner_list, dtype=np.bool_),
        # 每步所在局的模型侧卡组主题 key（red/green/blue；""=未知）——(T,) 字符串数组，与 learner 同序
        "model_theme": np.asarray(theme_list) if theme_list else np.zeros(0, dtype="<U1"),
        # 辅助头标签 + 身份 dropout 乘子（二期 S1-4/S1-2；口径见 docstring）
        "aux_labels": aux_labels,
        "aux_mask": aux_mask,
        "id_keep": id_keep_arr,
        # 动作预测 S3（v23 2026-11-29）：每手牌「同座次下一步是否可用」BCE 标签 + 有效性 +
        # t 时 fixable（后者只作读数）。座次缺失时全零（loss=0）。
        "mask_target": mask_target,
        "mask_valid": mask_valid,
        "mask_fixable": mask_fixable,
        # keep-set 头标签（v24 P2 2026-12-01）：info.keepLabels（C# BuildKeepSet）直读，
        # 与 obs 同停靠点 decider 对齐；缺失步 valid=0 不计 loss。
        "keep_target": keep_target,
        "keep_valid": keep_valid,
        # 信念批次（2026-12-04）信念头标签（只进 loss）：手牌/牌库卡名多标签 + 下一张对手出牌类别
        "belief_hand_target": belief_hand_target,
        "belief_deck_target": belief_deck_target,
        "belief_name_valid": belief_name_valid,
        "belief_type_target": belief_type_target,
        "belief_type_valid": belief_type_valid,
        # v24 P2：key 铺地行退火禁矩阵（采样时已压 -1e9；更新期同口径传入 ppo_update）
        "key_row_ban": key_row_ban,
        # 单步教师（P2 2026-12-07 建 / M3 段 2026-12-10）：每步教师行下标（(T,) int32；-1=无——该步 CE 不计；
        # 标签源 C# GreenStepTeacher.TryNextM3，经 info.teacherRow 下发；教师行不是逐张 key 铺地行，
        # 不在 key_row_ban 里）
        "teacher_row": teacher_row,
        # 2026-12-07 判别闸辅助 BCE 标签（备用）：两列 [M1 可开, M2 可开] + 掩码
        "gate_label": gate_label,
        "gate_mask": gate_mask,
        # 信念批次：窗口末的 info（描述携带 obs 的决策点；下窗口 rollout 用它取 keep/信念首步标签）
        "next_info": cur_info,
        # L3-A 循环治理指标（§5.4/§5.6，train 侧聚合进 stats.jsonl）：
        #   events/budget = 收口次数（loopReason 分桶）/ pruned = 被剪步数 / steps = 窗口步数
        #   max_turn_actions = 单回合步数峰值（info.turnActions 的 max，健康值 ≤60）
        "loop_stats": {
            "events": loop_events,
            "budget": loop_budget,
            "pruned": loop_pruned_steps,
            "steps": num_steps,
            "max_turn_actions": max_turn_actions,
        },
    }
    return data, obs, rstate, rng, episodes, (ep_ret, ep_len, ep_shaping)


def bootstrap_next_value(agent_apply, params, obs, rstate):
    """对窗口末尾的当前观测做价值 bootstrap（GAE 的 next_value）。

    注意用「携带的 rstate + 当前 obs」——用新初始化 rstate 或窗口内最后一个
    pre-action obs 都是口径漂移（done 尾步的 bootstrap 会被 GAE 的 non_terminal 权重清零）。
    """
    obs_batch = jax.tree.map(lambda x: x[None, ...] if x is not None else None, obs)
    _, _, value = agent_apply(params, rstate, obs_batch)
    return float(value[0])


def compute_advantages_simple(values, rewards, dones, next_value, gamma, gae_lambda,
                              seats=None, next_seat=None, use_upgo=False):
    """简化版 GAE（单环境序列）。

    seats 给出每步行动方座次（info.toPlay）时启用零和自对弈修正（2026-09-22）：
    自对弈双方决策在同一条轨迹交替，obs / reward / critic 输出全是「当前行动方」视角。
    零和势能 Φ_opp(s) ≡ −Φ_me(s) ⟹ 对手行动步的价值/奖励相对本方反号——旧口径把
    两个座次的流当单代理回溯，advantage 系统性有偏。符号变换法修正：
      sign[0]=+1，行动方换人处翻号（episode 边界重置 +1）；
      r̂=sign·r、V̂=sign·V、bootstrap 按 next_seat 是否换手定号，跑标准 GAE 得 Â；
      换回原空间 A=sign·Â、R=sign·(Â+V̂)=A+V——等价于对每个行动方计算
      「己方交替折扣回报」（对手步的奖励在本方回报里带负号）的 GAE。
    终局 ±1 是 actor-centric（胜者行动步 +1 / 败者行动步 −1），与该约定自洽。
    seats=None 走旧单代理口径（simpleai 训练 / quick 实验兼容；simpleai 模式下
    所有决策点都是模型座次，符号永不翻转，两条路径数值一致）。

    v2 响应窗口（2026-09-30 C 期）：自对弈下决策点可在对方回合出现（守卫/响应出牌/
    响应期自愿触发），toPlay 序列变为 回合方↔响应方 交错。本修正只依赖「逐步座次 +
    换人翻号」，与决策点归属哪个回合无关——Main 多动作（同座次连续步）不翻号、
    响应交错（换人）翻号，数学上仍是零和势能的符号变换，**无需为此改算法**。
    前提：Unity 侧 info.toPlay 必须报真实决策座次（契约第 3 节），reward 归属
    该座次（driver 现行 actor-centric 口径）。

    use_upgo（2026-09-29，仅座次修正口径生效）：UPGO「跟随赢家」优势项
    （ygo-agent truncated_gae_sep 默认开）——在符号修正空间反向递推
      U_t = r̂_t + γ·non_terminal·max(V̂_{t+1}, U_{t+1})
    （对手应手点取 max：对手若走最优，本步的实际延续价值不低于其估计），
    A += U_t − V̂_t。critic 目标 R 保持纯 GAE 回报不变（ygo 同口径：
    targets 先于 upgo 项算出）。
    """
    if seats is None:
        advantages = []
        gae = 0.0
        for t in reversed(range(len(rewards))):
            if t == len(rewards) - 1:
                next_val = next_value
            else:
                next_val = values[t + 1]

            non_terminal = 1.0 - float(dones[t])
            delta = rewards[t] + gamma * next_val * non_terminal - values[t]
            gae = delta + gamma * gae_lambda * non_terminal * gae
            advantages.insert(0, gae)

        advantages = np.array(advantages, dtype=np.float32)
        returns = advantages + values
        return advantages, returns

    n = len(rewards)
    values = np.asarray(values, dtype=np.float32)
    rewards = np.asarray(rewards, dtype=np.float32)

    # 符号序列：新 episode 从 +1 起步，行动方换人翻号（同座次连续动作不翻——
    # 一个回合内多个决策步属同一行动方）
    sign = np.ones(n, dtype=np.float32)
    for t in range(1, n):
        if dones[t - 1]:
            sign[t] = 1.0
        elif seats[t] != seats[t - 1]:
            sign[t] = -sign[t - 1]
        else:
            sign[t] = sign[t - 1]

    # bootstrap 符号：窗口末携带 obs 的行动方（next_seat）相对最后一步是否换手
    flip = next_seat is not None and next_seat >= 0 and next_seat != seats[n - 1]
    nv_hat = (-sign[n - 1] if flip else sign[n - 1]) * next_value

    r_hat = sign * rewards
    v_hat = sign * values

    adv_hat = []
    gae = 0.0
    for t in reversed(range(n)):
        next_val = nv_hat if t == n - 1 else v_hat[t + 1]
        non_terminal = 1.0 - float(dones[t])
        delta = r_hat[t] + gamma * next_val * non_terminal - v_hat[t]
        gae = delta + gamma * gae_lambda * non_terminal * gae
        adv_hat.insert(0, gae)

    adv_hat = np.array(adv_hat, dtype=np.float32)
    advantages = sign * adv_hat
    returns = advantages + values

    # UPGO 项（符号修正空间反向递推，见 docstring；critic 目标 returns 不动）
    if use_upgo:
        upgo_delta = np.empty(n, dtype=np.float32)
        u = nv_hat  # 窗口末 bootstrap（已按换手定号）
        for t in reversed(range(n)):
            next_val = nv_hat if t == n - 1 else v_hat[t + 1]
            non_terminal = 1.0 - float(dones[t])
            u = r_hat[t] + gamma * non_terminal * max(next_val, u)
            upgo_delta[t] = u - v_hat[t]
        advantages = advantages + sign * upgo_delta

    return advantages, returns

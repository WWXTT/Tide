"""链进度特征（Python 侧派生，2026-11-28「密度 + 链进度」合并实验用）。

为什么需要（用户口径 2026-11-28）：
- 观测里只有 `g[30]` = 势能 Φ/30（FieldValueReward.ComputePotential，盘面价值慢变量），
  相邻步 |ΔΦ| 中位 0.033 —— 它教不了「现在是不是该开链」；
- 真正的链进度（池地≥3 / 施放归根 / 重铺 / 阿格洛斯落地）只在 `TideHeadlessDriver._chainBits`
  里算，**只经 info 暴露、只当 aux 标签**，从未进观测。

本模块把其中两项（可无歧义复原的）派生为附加 global 维，训练与评测共用同一函数：

  d0 = 己方元素池张数 / POOL_NORM           （zoneKind==1 且 controller==0 的行数）
  d1 = 己方元素池里的「归根」张数 / GENEL_NORM（= 已施放次数；归根打出后落元素池，实测单调）
  d2 = 开链闩位                            （d0≥3 且 d1≥1 → 1）
  d3 = 兑现缺口（2026-11-29 加）：离「打出系命者 阿格洛斯」还差多少 → clamp(shortfall/14, 0, 1)
       （需要 global 块：g[58..61]=己方四色可用元素/10、g[62]=Any/10、g[63]=总量/20；
        cost = 9 灰 + 2 红 + 3 绿 = 14；shortfall = max(0, 14-总量, 2-红, 3-绿)）

口径核对（2026-11-28 实测，来自采集 shard）：
- 决策步 chosen 行的 source 槽 `cards[source][1]` 恒为 0 → **controller 0 = 决策者（己方）**，
  1 = 对手；因此「己方」按 ctrl==0 取，不依赖座位号（shard 未存 seat）。
- 元素池 zoneKind==1 的己方行数随回合增长，与 C# 侧 `pool=` 读数同源。
- 「归根」身份块（[15..28] 十四维）实测恒为 GENEL_IDENT 那个稀疏键（1986 次施放全同键），
  可直接按等值匹配，不需要名字表。
- 第 4 个里程碑「重铺」没有权威定义，本模块不派生（保持 3 维）。

不改变 C# 观测、不改 LAYOUT_VERSION：训练直接用既有 shard；评测侧必须由
`tide_env_tcp` 收到 obs 后用**同一函数**补算，否则输入维度/语义不一致。
"""
import numpy as np

POOL_ZONE = 1          # TideObservation ZoneKindSlot：1=元素池
SELF_CTRL = 0          # controller 特征 [1] 的「己方」取值（实测恒 0）
ZONE_KIND_SLOT = 151
CTRL_SLOT = 1
VALID_SLOT = 0
IDENT_COLS = list(range(15, 29))   # 原子哈希 [15..26] + 结构 [27] + 组合 [28]

N_CHAIN_DIMS = 5
POOL_NORM = 14.0       # 与 g[32..33] 地牌上限 /14 同量级
GENEL_NORM = 11.0      # 绿「归根」牌库张数（ScriptBcRecorder p1Genel 实测 11）

GENEL_CARD_ID = "C_D1A00009"
# 「归根」/「系命者 阿格洛斯」的内容身份键（从施放步的 source 槽实测导出）
# 2026-11-29 重导：换 era（卡表解冻 + probe 新一代代码）后 AGROS 键漂移——
# 旧 (13303,0,…,2683,3524) 在新 era shard 里 0 命中，导致 agros_landed 恒 0（静默失效）。
# 现键从 `...1795930000` 的 89 个阿格洛斯施放步重导（distinct=1）。
# **卡表/代码再变时必须重导**（脚本：对 chosen_card_id=该卡 ∧ type=PlayCard 的步取 source 槽 identity）。
GENEL_IDENT = (15134.0, 11307.0, 0.0, 0.0, 0.0, 0.0, 0.0,
               0.0, 0.0, 0.0, 0.0, 0.0, 14873.0, 5262.0)
AGROS_IDENT = (0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0,
               0.0, 0.0, 0.0, 141.0, 0.0, 16276.0, 3524.0)
BATTLE_ZONE = 0        # 战场
GRAVE_ZONE = 3         # 墓地（落地后阵亡也会走到这里）


def _self_rows(cards_block) -> np.ndarray:
    cards_block = np.asarray(cards_block, dtype=np.float32)
    return cards_block[:, :, VALID_SLOT] > 0.5, \
        np.rint(cards_block[:, :, CTRL_SLOT]) == SELF_CTRL, \
        np.rint(cards_block[:, :, ZONE_KIND_SLOT])


def pool_count(cards_block) -> np.ndarray:
    """(n, MAX_CARDS, N_CARD_FEATURES) → (n,) 己方元素池张数（未归一化）。"""
    valid, self_, zone = _self_rows(cards_block)
    return (valid & self_ & (zone == POOL_ZONE)).sum(axis=1).astype(np.float32)


def genel_casts(cards_block) -> np.ndarray:
    """(n,) 己方元素池里的「归根」张数（= 已施放次数，未归一化）。"""
    cards_block = np.asarray(cards_block, dtype=np.float32)
    valid, self_, zone = _self_rows(cards_block)
    ident = np.all(np.isclose(cards_block[:, :, IDENT_COLS],
                              np.asarray(GENEL_IDENT, dtype=np.float32)), axis=2)
    return (valid & self_ & (zone == POOL_ZONE) & ident).sum(axis=1).astype(np.float32)


def agros_landed(cards_block) -> np.ndarray:
    """(n,) 己方「系命者 阿格洛斯」是否已落地（战场或墓地出现该卡 = 落过地）。

    绿线的第三段里程碑；墓地也算，因为落地后阵亡会进墓地（离场不清零口径足够）。"""
    cards_block = np.asarray(cards_block, dtype=np.float32)
    valid, self_, zone = _self_rows(cards_block)
    ident = np.all(np.isclose(cards_block[:, :, IDENT_COLS],
                              np.asarray(AGROS_IDENT, dtype=np.float32)), axis=2)
    on_board = ident & ((zone == BATTLE_ZONE) | (zone == GRAVE_ZONE))
    return (valid & self_ & on_board).sum(axis=1).astype(np.float32)


def progress(cards_block) -> np.ndarray:
    """(n,) 链进度 0..1 = 完成里程碑数 / 3（池地≥3、已施放归根、阿格洛斯落地）。

    用途：BC 的**价值目标**（2026-11-28 用户定：先用链进度当价值，真实胜负留到
    预组训练成功、自对弈泛化阶段——未命中局是「软柿子」，胜负标签没有技术信息）。
    训练标签用 y = clip(progress_end − progress_t, 0, 1)（剩余进度），见 cmd_train。"""
    pool = pool_count(cards_block)
    casts = genel_casts(cards_block)
    agros = agros_landed(cards_block)
    m = ((pool >= 3).astype(np.float32) + (casts >= 1).astype(np.float32)
         + (agros >= 1).astype(np.float32))
    return (m / 3.0).astype(np.float32)


def chain_dims(cards_block, global_block=None) -> np.ndarray:
    """(n, MAX_CARDS, N_CARD_FEATURES) [+ (n, N_GLOBAL)] → (n, k) 归一化链进度特征。

    global_block 为 None 时只出 3 维（旧口径，兼容既有 shard/评测）；
    给了则出 4 维（+ d3 兑现缺口）。训练与评测必须同参，否则维数/语义不一致。"""
    pool = pool_count(cards_block)
    casts = genel_casts(cards_block)
    latch = ((pool >= 3) & (casts >= 1)).astype(np.float32)
    dims = [np.minimum(pool, POOL_NORM) / POOL_NORM,
            np.minimum(casts, GENEL_NORM) / GENEL_NORM,
            latch]
    if global_block is not None:
        dims.append(agros_gap(cards_block, global_block))
        dims.append(composite_gap(cards_block, global_block))
    return np.stack(dims, axis=1).astype(np.float32)


# ---- d3 兑现缺口（2026-11-29）----
# 观测 v19 的剩余可用元素块：g[58..61]=己方灰/红/蓝/绿（/10，钱包+未横置地牌）、
# g[62]=己方 Any（/10）、g[63]=己方总量（/20）。
# 成本**不硬编码**：读阿格洛斯自身卡行特征 [5]（声明费用和，引擎已按推导口径算好）。
# 2026-11-29 实测教训：卡表 costList=[9,2,0,3] 不能直接当账单（脚本用 11 绿+3 彩打出过），
# 硬编码颜色约束会算出「永远差 0.14」的假缺口——一律以卡行费用为准。
G_AVAIL_START = 58
G_AVAIL_ANY = 62
G_AVAIL_TOTAL = 63
CARD_F_COST = 5


def avail_elements(global_block) -> np.ndarray:
    """(n, N_GLOBAL) → (n, 5) 己方剩余可用元素（灰/红/蓝/绿/Any，未归一化）。"""
    g = np.asarray(global_block, dtype=np.float32)
    col = g[:, G_AVAIL_START:G_AVAIL_START + 4] * 10.0
    any_ = g[:, G_AVAIL_ANY] * 10.0
    return np.concatenate([col, any_[:, None]], axis=1)


def agros_cost(cards_block) -> np.ndarray:
    """(n, MAX_CARDS, F) → (n,) 己方阿格洛斯卡行上的费用（任一在己方区域的副本取最大；0=没有）。"""
    cards_block = np.asarray(cards_block, dtype=np.float32)
    valid, self_, _zone = _self_rows(cards_block)
    ident = np.all(np.isclose(cards_block[:, :, IDENT_COLS],
                              np.asarray(AGROS_IDENT, dtype=np.float32)), axis=2)
    m = valid & self_ & ident
    cost = np.where(m, cards_block[:, :, CARD_F_COST], 0.0)
    return cost.max(axis=1).astype(np.float32)


def agros_gap(cards_block, global_block) -> np.ndarray:
    """(n,) 兑现缺口 0..1：离「打出阿格洛斯」还差多少（按卡行费用与当前可用总量算）。

    gap = clamp((cost − 可用总量) / cost, 0, 1)；成本取卡行 [5]（引擎推导口径），不硬编码颜色。
    没有阿格洛斯卡行 → 1.0（不可兑现）。"""
    cost = agros_cost(cards_block)
    total = np.asarray(global_block, dtype=np.float32)[:, G_AVAIL_TOTAL] * 20.0
    gap = np.where(cost > 0, np.clip((cost - total) / np.maximum(cost, 1.0), 0.0, 1.0), 1.0)
    return gap.astype(np.float32)


# ---- d4 开链缺口（2026-11-29 用户定：只补「费用和代价」两类缺口）----
# 开链动作 = 英雄技能「牺牲」（约 2 费 = 代价）+ 归根（8 费）= 总价 10。
# 归根费用读卡行 [5]（引擎推导口径）；牺牲的技能费取卡表 `教学·2` 的 costList=2
#（TutorialCards.json；卡表变则同步改本常量——它是*特征*用的参考价，不是计费权威）。
SAC_SKILL_COST = 2.0


def composite_gap(cards_block, global_block) -> np.ndarray:
    """(n,) 开链缺口 0..1：离「献 1 张 + 归根」这个复合动作还差多少费用。

    gap = clamp((归根费用 + 牺牲技能费 − 可用总量) / 总价, 0, 1)；无归根本 → 1.0。"""
    cards_block = np.asarray(cards_block, dtype=np.float32)
    valid, self_, _zone = _self_rows(cards_block)
    ident = np.all(np.isclose(cards_block[:, :, IDENT_COLS],
                              np.asarray(GENEL_IDENT, dtype=np.float32)), axis=2)
    need = np.where(valid & self_ & ident, cards_block[:, :, CARD_F_COST], 0.0) \
        .max(axis=1).astype(np.float32)
    total = np.asarray(global_block, dtype=np.float32)[:, G_AVAIL_TOTAL] * 20.0
    price = need + SAC_SKILL_COST
    gap = np.where(need > 0, np.clip((price - total) / np.maximum(price, 1.0), 0.0, 1.0), 1.0)
    return gap.astype(np.float32)


def append_chain_dims(global_block, dims) -> np.ndarray:
    """(n, N_GLOBAL) + (n, k) → (n, N_GLOBAL+k)。"""
    global_block = np.asarray(global_block, dtype=np.float32)
    dims = np.asarray(dims, dtype=np.float32)
    return np.concatenate([global_block, dims], axis=1)

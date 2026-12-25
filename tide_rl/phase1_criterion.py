"""一期判据单源（A2，2026-11-24 回到一期训练目标·docs/回到一期训练目标.md「验收口径」节）。

**纯标准库**（math/statistics only）——供训练循环、eval_checkpoint、certify_phase1 共用，
不允许 numpy/jax 依赖（单测与认证工具要在无训练环境跑）。

口径（2026-11-24 DSH 修订·用户定案「全格压制」）：
  - 18 格 = 模型执色(3) × 对手主题(3) × 座位(2)；Δ = 模型胜率 − 同格脚本基线；
  - **认证达标** = 17 常规格每格 Δ ≥ 0（点估计先看；某格 95% 区间跨 0 → **先加测该格**
    （+200 局）再判，不直接算输）+ 17 格中位数 ≥ +15pp；
  - **饱和格**（基线 +15pp > 100%，2026-11-29 重测后仍只有绿镜先手 0.900——表值 90/100，见
    SCRIPT_MATRIX_BASELINES）：不退步判——模型胜率 ≥ 基线 −5pp；
  - **best 选点** = 17 格 Δ 的**最小 Wilson 下界**（不是最小点估计：每格 24 局时 σ_Δ≈14pp，
    取最小点估计=在噪声格里挑最幸运的那个）；
  - **训练内候选门**（每格 24 局，432 局/次）：常规格 Δ ≥ −5pp——只用于选点与预警，
    **不作达标依据**；「连中 3 次即停」在 σ_Δ≈14pp 下几乎不触发（0.64^17≈5e-4）；
  - **训练内早停门**（2026-11-22 用户拍板稳健版，原值迁入）：覆盖齐 18 格且 Δ 中位数 ≥ +5pp
    且 Δ≥−5pp 格数 ≥ 16/18——容忍 ≤2 格恶化，对 24 局/格 ±12pp 单格噪声鲁棒；
  - 噪声账：认证每格 200 局时胜率 1σ≈3.5pp、σ_Δ≈5pp、95% 区间≈±10pp；真实 Δ=+15pp 的格
    几乎必过（z=3），真实 +10pp 每格 2.3% 概率测负（17 格全过≈67%）。**基线侧自 2026-11-29 起
    每格 100 局**（用户定案：只作脚本策略没崩的参考，够用）——Δ 区间按 BASE_N=100 合成，比
    200 局口径略宽（σ_base≈5pp vs 3.5pp）。

基线表/BASELINE_ERA 自 train_tide_complete.py 迁入（2026-11-24 A2）。**2026-11-29 重测回填**：
环境升 v23（动作预测 S2：卡特征 158→160）+ 同日对局规则变更，旧值不可比；按 100 局/格重采，
并升 BASELINE_ERA（旧 era 的 best 拒载）。
**2026-12-09 重测回填（环境 e1）**：IsAlive 进手牌复位（归根回收的牌不再带 IsAlive=false）+ 12-04 之后的全部
环境改动，旧表整体不可比（红镜座位极性翻转）；按 100 局/格在 Tide_train 重采并升 BASELINE_ERA。
"""
import math
import statistics

# ==================== 基线表（每轮重测回填；现行 = 2026-12-09 环境 e1） ====================

# ⚠ 2026-12-23 规则变更（Tide_无效设计检查 D2）：后手开局补偿由「10 层临时护甲（对手回合末整清）」改回
#   「+5 永久护甲」（GameCore.SecondPlayerArmorBonus），且 RedAggroStrategy 的「先手 T1 不进攻」闸
#   （WantCombat 覆写）已删除——下方 6 格/18 格基线均为 **D2 之前**（2026-12-09，环境 e1）读数，
#   带红的格与所有后手座位格会漂移，**须按同口径重采后回填**（重采前本表只作「脚本没崩」参考，不作 Δ 判据）。

# 6 格口径（模型执三套预组 × 先/后手）——由 18 格矩阵**等权平均**得到（C7-d ② 还原互证口径）。
# 现行值 2026-12-09 回填（每格 = 三对 × 100 局 = 300 局合计；seed 20261209；环境 e1 = IsAlive 进手牌复位 + 12-04 之后
# 全部修复；Tide_train 重采，1800 局 / 830 秒）。与上一版（2026-12-04 晚，seed 20263973）对比：红 52.7/61.7 → 66.3/57.0、绿 59.3/29.0 → 56.0/35.7、蓝 54.0/36.0 → 51.7/33.7
# （红镜座位极性翻转是最大变化，来源未查）。
PRESET_SEAT_BASELINES = {("red", 0): 0.663, ("green", 0): 0.560, ("blue", 0): 0.517,
                         ("red", 1): 0.570, ("green", 1): 0.357, ("blue", 1): 0.337}
# 兼容旧名（外部脚本/旧文档引用）
RED_CELL_BASELINES = PRESET_SEAT_BASELINES

# 18 格矩阵脚本基线（**2026-12-09 重测·环境 e1：IsAlive 进手牌复位 + 12-04 之后全部修复之后**）：
# headless 执行器「脚本执该预组 × 该座位 × 对脚本主题」胜率，9 对 × 200 局 = **每格 100 局**
# （seed 20261209，协议 eval_matrix v2 同构）。产物：
# `Tide_train/tide_rl/logs/script_baseline_20261209.json`（Tide_train_p2 同一份）。副本同步主工程 + 退役过时验证器之后
# 在 Tide_train 复采一遍（19:10，同 seed）：18 格胜场逐格相同（仅耗时字段不同），本表不变。
# 带绿的格受 IsAlive 修复影响（归根回收的牌进手牌复位）；不带的格里红镜座位极性也翻转
# （先手 26% → 65%）——红镜这条有现成记录：`RedAggroStrategy.WantCombat` 先手首回合不进攻（2026-12-04 定案，
# 类注实测 TideSim 红镜先手 24.5%→69.0%），未单独复验（用户定本轮不视为错误）。
# 用途（用户 2026-11-29 定）：只作「脚本策略没崩 + 模型成绩参考」——100 局/格（σ≈5pp）够用，
# 不再追求 200 局/格的认证精度；Δ 判据的基线侧方差按 BASE_N=100 合成。
# **采样口径（2026-12-04 用户定案）**：与本表同批重采 AI训练说明 §0.1 的 TideSim 18 格（同 seed 基）；
# 今后两张表一并采样、一并升版，避免两套标尺错位。
# **TideSim 侧 2026-12-09 已同批重采**（主工程 TideSim，seed 基 20263973，6 阵对各 200 局 = 1200 局，0 错误 / 0 未完）。
# 行 = 本方卡组，列 = 对手卡组（依次 红 / 绿 / 蓝），每格 = 先手胜率 / 后手胜率（跨预组每格 100 局、镜像每格 200 局）：
#   红  0.69/0.31 · 0.63/0.51 · 0.82/0.67
#   绿  0.49/0.37 · 0.79/0.21 · 0.42/0.34
#   蓝  0.33/0.18 · 0.66/0.58 · 0.65/0.35
# 与 12-04 基线（seed 基同为 20263973）逐局对账：1063 局胜负相同、137 局翻转（红镜 91、蓝×绿 37、红×绿 7、绿镜 2）。
# 红镜 = 「先手首回合不进攻」那条（本次先手 138/200 = 69.0%，与类注读数吻合）；蓝×绿未查（12-04 基线早于 IsAlive
# 修复，带绿的格本来就会动；用户 2026-12-09 定：本轮不视为错误）。TideSim 这 1200 局在 headless（Tide_train_p2）
# 同种子/同座位/同卡组重放：胜者与回合数 1200 局全同。**AI训练说明 §0.1 的 TideSim 表仍是 12-04 读数**（文档维护权 = 用户 + DSH，
# 本轮未改）——上表是现行读数。
SCRIPT_MATRIX_BASELINES = {
    ("blue", "red", 0): 0.38,   # 38/100, CI95 29.1-47.8
    ("blue", "red", 1): 0.21,   # 21/100, CI95 14.2-30.0
    ("blue", "green", 0): 0.58, # 58/100, CI95 48.2-67.2
    ("blue", "green", 1): 0.51, # 51/100, CI95 41.3-60.6
    ("blue", "blue", 0): 0.59,  # 59/100, CI95 49.2-68.1
    ("blue", "blue", 1): 0.29,  # 29/100, CI95 21.0-38.5
    ("green", "red", 0): 0.41,  # 41/100, CI95 31.9-50.8
    ("green", "red", 1): 0.41,  # 41/100, CI95 31.9-50.8
    ("green", "green", 0): 0.85, # 85/100, CI95 76.7-90.7
    ("green", "green", 1): 0.24, # 24/100, CI95 16.7-33.2
    ("green", "blue", 0): 0.42, # 42/100, CI95 32.8-51.8
    ("green", "blue", 1): 0.42, # 42/100, CI95 32.8-51.8
    ("red", "red", 0): 0.65,    # 65/100, CI95 55.2-73.6
    ("red", "red", 1): 0.42,    # 42/100, CI95 32.8-51.8
    ("red", "green", 0): 0.60,  # 60/100, CI95 50.2-69.1
    ("red", "green", 1): 0.61,  # 61/100, CI95 51.2-70.0
    ("red", "blue", 0): 0.74,   # 74/100, CI95 64.6-81.6
    ("red", "blue", 1): 0.68,   # 68/100, CI95 58.3-76.3
}


# 基线纪元：基线表与判据绑定执行器代码版本——D2a（正牌技能透传）之前的 best 检查点全部作废。
# save_model("best") 盖 era 戳；eval_checkpoint.pick_ckpt 拒载旧 era 的 best。
# **v25rules-20261204-script-100**：2026-12-04 重测（环境 v25 观测/动作布局〔战场 9→10〕+
# 后手补偿改 10 层临时护甲 + 光环与场地解耦 + 12-02 数据改动）——旧 era（v23rules-20261129-script-100）
# 的基线值在旧环境/旧规则下采的，Δ 已不可比；旧 era 的 run 一律拒证（certify 硬闸②）。
# **v25rules-20261204c-script-100**：2026-12-04 晚重测（绿 key「池/墓算存在」+ 后手 T4 收尾 10 地 之后；
# seed 20263973，两张表同批）。上一版 v25rules-20261204b 的 Δ 仍属同一环境但脚本口径已变 → best 作废重选。
# **v26rules-20261209e1-script-100**：2026-12-09 重测（环境 e1 = v26 观测布局 + IsAlive 进手牌复位 +
# 12-04 之后全部修复；seed 20261209）。上一版 v25rules-20261204c 的表整体不可比（红镜座位极性翻转）
# → 旧 era 的 best 作废、旧 era 的 run 拒证（certify 硬闸②）。
BASELINE_ERA = "v26rules-20261209e1-script-100"

# ==================== 口径常量 ====================

MARGIN_TARGET = 0.05      # 认证：17 常规格 Δ 中位数 ≥ +5pp（2026-12-04 用户定案，原 +15pp）
SATURATION_LOCK = 0.95    # 饱和锁 95%（2026-12-04 用户定案：不要求 100%）：
#   基线 + MARGIN_TARGET ≥ 95% 的格按饱和处理（只判不退步 ≥ base−SATURATED_TOL）
SATURATED_TOL = 0.05      # 饱和格不退步容差：模型 ≥ 基线 −5pp
CANDIDATE_GATE = -0.05    # 训练内候选门：常规格 Δ ≥ −5pp（预警/选点，不作达标）
CI_Z = 1.96               # 95% 区间
CERT_N_PER_CELL = 200     # 认证每格局数（σ_Δ≈5pp、95% 区间≈±10pp 的前提）
BASE_N = 100              # 基线侧每格局数（2026-12-04 重测口径：每格 100 局；Δ 区间合成用）
# 训练内早停门（2026-11-22 稳健版，原值迁入——与认证门分离）
TRAIN_GATE_MEDIAN = 0.05  # 覆盖齐 18 格且 Δ 中位数 ≥ +5pp
TRAIN_GATE_ROBUST = 16    # Δ ≥ −5pp 的格数 ≥ 16/18
TRAIN_GATE_TOL = -0.05

SATURATED_CELLS = tuple(k for k, v in SCRIPT_MATRIX_BASELINES.items()
                        if v + MARGIN_TARGET >= SATURATION_LOCK)  # 20261209e1 表内最高为绿镜先手 0.85（+0.05 < 0.95）→ 空元组
# （上一版有红|绿先手 0.900 一档；绿修后该格 0.570，饱和档自然清空——判据代码按空表运行）


# ==================== 统计原语 ====================

def wilson_interval(w, n, z=CI_Z):
    """Wilson 评分区间（胜率 w/n 的 95% 置信）；n<=0 返回 (0,1) 全开（不参与硬判）。"""
    if n is None or n <= 0:
        return 0.0, 1.0
    p = w / n
    denom = 1 + z * z / n
    center = (p + z * z / (2 * n)) / denom
    half = z * math.sqrt(p * (1 - p) / n + z * z / (4 * n * n)) / denom
    return center - half, center + half


def wilson_lower(w, n, z=CI_Z):
    lo, _ = wilson_interval(w, n, z)
    return lo


def is_saturated(base):
    """饱和格判定（2026-12-04 用户定案：锁 95%，不要求 100%）：
    基线 +5pp ≥ 95% → 饱和（不退步口径，不参与中位数）。"""
    return base is not None and base + MARGIN_TARGET >= SATURATION_LOCK


def delta_ci(w, n, base, base_n=BASE_N):
    """Δ = p_model − p_base 的点估计与近似 95% 区间（正态合成两侧独立 σ；基线侧按
    base_n 局计——判 Δ 跨 0 用，比 Wilson-on-model 单侧更保守一点点，量级一致）。"""
    if n is None or n <= 0 or base is None:
        return None, None, None
    p = w / n
    delta = p - base
    var = p * (1 - p) / n + base * (1 - base) / base_n
    half = CI_Z * math.sqrt(var)
    return delta, delta - half, delta + half


# ==================== 判定 / 选点 ====================

def _iter_cells(cells):
    """cells: {(model_preset, opp_theme, seat): (wins, n)} → [(key, w, n, base)]（基线齐的格）。"""
    out = []
    for key, (w, n) in (cells or {}).items():
        base = SCRIPT_MATRIX_BASELINES.get(key)
        if base is None or not n:
            continue
        out.append((key, w, n, base))
    return out


def judge(cells):
    """认证判定（每格 CERT_N_PER_CELL=200 局口径；certify_phase1 消费）。

    返回 dict：
      per_cell: [{key, base, wr, delta, ci_lo, ci_hi, verdict}]，verdict ∈
        pass / fail / needs_more（95% 区间跨 0——先加测 +200 局再判）/
        saturated_pass / saturated_fail / no_base；
      median_delta：17 常规格 Δ 中位数（覆盖不足时为 None）；
      pass_：bool（点级判定：17 格全 Δ≥0（或 needs_more 视为待定不算输）且中位数达标
        且饱和格不退步）——**needs_more 的最终裁决在加测后重跑 judge**；
      needs_more / covered / expected。
    """
    per, regular = [], []
    for key, w, n, base in _iter_cells(cells):
        wr = w / n
        rec = {"key": key, "base": base, "wr": wr, "n": n}
        if is_saturated(base):
            ok = wr >= base - SATURATED_TOL
            rec.update(delta=wr - base, verdict="saturated_pass" if ok else "saturated_fail")
        else:
            d, lo, hi = delta_ci(w, n, base)
            rec.update(delta=d, ci_lo=lo, ci_hi=hi)
            if d >= 0:
                rec["verdict"] = "pass"
            elif lo <= 0 <= hi:
                rec["verdict"] = "needs_more"  # 区间跨 0：先加测再判，不直接算输
            else:
                rec["verdict"] = "fail"
            regular.append(d)
        per.append(rec)
    median_delta = statistics.median(regular) if len(regular) == len(SCRIPT_MATRIX_BASELINES) - len(SATURATED_CELLS) and regular else None
    needs_more = [r["key"] for r in per if r.get("verdict") == "needs_more"]
    # 只对常规格要求 Δ≥0（饱和行走不退步判，不进本条——否则 saturated_pass 恒拖垮全过）
    all_regular_ok = all(r.get("verdict") in ("pass", "needs_more")
                         for r in per if not is_saturated(r["base"]))
    saturated_ok = all(r.get("verdict") != "saturated_fail" for r in per)
    pass_ = (median_delta is not None and median_delta >= MARGIN_TARGET
             and all_regular_ok and saturated_ok and not needs_more)
    return {"per_cell": per, "median_delta": median_delta, "pass": pass_,
            "needs_more": needs_more, "covered": len(per), "expected": len(SCRIPT_MATRIX_BASELINES)}


def select_value(cells):
    """best 选点值（P1 2026-11-25 改版）= 17 常规格 Δ 的**中位数**（副判 robust 格数
    Δ≥TRAIN_GATE_TOL 在 training_gate——早停门口径，不进选点值）。返回
    (median_delta, worst_key)；常规格未满 17（覆盖不齐）或空表 → (None, None)，
    调用方回落旧链（总胜率）。

    旧口径（A2 2026-11-24 ~ P1 前）= 常规格 Δ 的最小 Wilson 下界——结构性零格
    （green|red/P1 长期 0 胜 → wilson_lower(0,n)=0 → 选点值恒 = −base）把 best
    钉死，冻结在 step 49,920（F1，试点 run 复现）。中位数 = 17 格第 9 小值，
    单格（含结构性零格）不拖动——P1 定案「结构性零格不拖死 best」。
    judge()/training_gate() 不动（P1：不改 judge，不重算历史 best）。"""
    ds, worst = [], None
    expected = len(SCRIPT_MATRIX_BASELINES) - len(SATURATED_CELLS)
    for key, w, n, base in _iter_cells(cells):
        if is_saturated(base):
            continue
        d = w / n - base
        ds.append(d)
        if worst is None or d < worst[1]:
            worst = (key, d)
    if len(ds) != expected:
        return None, None
    return statistics.median(ds), worst


def candidate_gate(cells):
    """训练内候选门（每格 24 局）：常规格 Δ ≥ −5pp——只用于选点与预警，不作达标依据。
    返回 {below: [key...]（Δ<−5pp 的格）, worst: (key, delta) or None}。"""
    below, worst = [], None
    for key, w, n, base in _iter_cells(cells):
        if is_saturated(base):
            continue
        d = w / n - base
        if worst is None or d < worst[1]:
            worst = (key, d)
        if d < CANDIDATE_GATE:
            below.append(key)
    return {"below": below, "worst": worst}


def training_gate(cells):
    """训练内早停门（2026-11-22 用户拍板稳健版，原值自训练循环迁入）：覆盖齐 18 格且
    Δ 中位数 ≥ +5pp 且 Δ ≥ −5pp 格数 ≥ 16/18。返回 {pass, reason, median_delta, robust_cells}。"""
    ds = []
    for key, w, n, base in _iter_cells(cells):
        if not is_saturated(base):
            ds.append(w / n - base)
    full_cover = len(_iter_cells(cells)) == len(SCRIPT_MATRIX_BASELINES) and len(ds) == len(SCRIPT_MATRIX_BASELINES) - len(SATURATED_CELLS)
    if not full_cover:
        return {"pass": False, "reason": "cover-incomplete",
                "median_delta": None, "robust_cells": None}
    med = statistics.median(ds)
    robust = sum(1 for d in ds if d >= TRAIN_GATE_TOL)
    ok = med >= TRAIN_GATE_MEDIAN and robust >= TRAIN_GATE_ROBUST
    return {"pass": ok, "reason": ("median>=+5pp & >=%d/18 cells>=-5pp" % TRAIN_GATE_ROBUST) if ok else "gate-not-met",
            "median_delta": med, "robust_cells": robust}


# ==================== 兼容门槛（旧调用方） ====================

def matrix_cell_threshold(model_preset, opp_theme, seat):
    """18 格 legacy margin 门槛（基线 +15pp）——A2（2026-11-24）起 selector 不再消费
    本门槛（P1 2026-11-25 起改用 select_value 的 17 格中位 Δ），本函数仅供旧报表/
    对账口径保留。未覆盖格返回 None。"""
    base = SCRIPT_MATRIX_BASELINES.get((model_preset, opp_theme, seat))
    return None if base is None else base + MARGIN_TARGET


def cell_threshold(preset_key, seat):
    """6 格行门槛（A2 2026-11-24 同步）：**= 同格脚本基线**（Δ ≥ 0 语义——认证口径「每格
    Δ≥0」的 6 格报表版）。旧「基线 +15pp」随「每格 +15pp」口径废弃（2026-11-24 DSH 修订：
    高基线格结构性不可达）。未知格返回 None（不参与判定）。"""
    base = PRESET_SEAT_BASELINES.get((preset_key, seat))
    return base

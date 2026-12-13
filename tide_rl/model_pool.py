"""训练分布：模型侧卡组池（v25 2026-12-04「身份通路去背卡」的训练侧开关）。

为什么要有这一层：三预组整组训练时，策略可以靠记住"这一局我拿的是红/绿/蓝那 30 张"
过关；换一套牌就崩。本模块把「模型这一局拿什么牌」从固定预组改成可采样的分布：

    theme   旧行为：由 --model-theme 决定（单套 / all=每局三预组随机 / 空=随机 30）
    random  每局纯随机 30 张（训练池，卡组内每种至多 1 张）
    mixed   每局在 {随机 30, 掺卡红, 掺卡绿, 掺卡蓝} 四源均匀抽一
            （掺卡 = 主题整组每种 −1 + 训练池随机补足，正牌技能卡保留）

只产出 reset 协议字段（modelTheme/modelDoped），不改观测/动作布局、不动卡表；与
--model-theme / --model-doped 互斥（train_tide_complete 启动时校验）。评估不经过本模块：
evaluate_greedy 每次显式下发 modelTheme，仍然用三预组量极限强度。

**启用时机（2026-12-04 口径修正）**：这是"预组外泛化"的延后项，默认 theme（旧行为）。
前置 = 三预组达到 §1.2（红/蓝 ≥ 脚本 +15pp、绿 parity）；三预组没合格之前不要开——
否则预组没学会就换牌，读数不可归因。代码保留为预备项，不是当前训练口径。
（2026-12-13：§1.2 指 `docs/AI训练_实施规划_2026-12.md`；原「§5A.5 G4 出口」是一期版计划的，已随它作废，全文在提交 `84f17de5`。）

纯标准库实现：训练侧可单测，不把 jax/numpy 拖进分布采样。
"""

import random

# 预组 key（与 opponent_pool / C# TideHeadlessServer 同源；本模块是唯一来源，
# opponent_pool 从这里导入，避免三处各写一份字符串）
THEME_KEYS = ("red", "green", "blue")

MODEL_POOL_MODES = ("theme", "random", "mixed")

# mixed 里「纯随机 30」的占比：其余 3/4 均匀分给三套掺卡。25% 纯随机 + 75% 掺卡
# （掺卡本身已含约 5/30 随机卡）≈ 37% 随机卡位——足以拆掉"背整组"的捷径，又不至于
# 把三预组的极限强度打崩（代价口径：略降，不是换一套牌重学）。
MIXED_RANDOM_PROB = 0.25


def sample_model_pool(mode, rng=None):
    """采一局模型侧卡组来源。

    Args:
        mode: "theme" / "random" / "mixed"（见模块 docstring）。
        rng: 带 `random()` / `choice()` 的对象（默认标准库 random；单测传 random.Random
             以获得可复现序列）。

    Returns:
        (payload, source)：
          payload 只含 reset 协议字段——{} / {"modelDoped": "red"} / {"modelTheme": "red"}；
          source  统计标签——"theme" / "random30" / "doped:red" / "doped:green" /
                  "doped:blue"（训练 stats 的 modelPool 字段按它累计）。
    """
    if mode == "theme":
        return {}, "theme"
    if mode == "random":
        return {}, "random30"
    if mode != "mixed":
        raise ValueError(f"未知 model_pool={mode!r}（可选 {MODEL_POOL_MODES}）")

    r = rng or random
    if r.random() < MIXED_RANDOM_PROB:
        return {}, "random30"
    key = r.choice(THEME_KEYS)
    return {"modelDoped": key}, f"doped:{key}"

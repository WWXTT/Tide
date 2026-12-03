"""model_pool 单元测试（v25 2026-12-04「身份通路去背卡」训练分布）。

纯标准库，不连 Unity / 不 import jax——`python test_model_pool.py` 即跑。
覆盖：模式校验、四源占比、reset 协议字段形状、THEME_KEYS 单一来源。
"""

import random

from model_pool import (
    MODEL_POOL_MODES,
    MIXED_RANDOM_PROB,
    THEME_KEYS,
    sample_model_pool,
)


def test_modes():
    assert MODEL_POOL_MODES == ("theme", "random", "mixed")
    payload, source = sample_model_pool("theme")
    assert payload == {} and source == "theme"
    payload, source = sample_model_pool("random")
    assert payload == {} and source == "random30"
    try:
        sample_model_pool("bogus")
    except ValueError:
        pass
    else:
        raise AssertionError("未知模式应抛 ValueError")
    print(f"[1] 模式 OK: {MODEL_POOL_MODES}；theme/random 不发卡组键，非法值响亮失败")


def test_mixed_distribution():
    rng = random.Random(20261204)
    n = 4000
    counts = {}
    payloads = []
    for _ in range(n):
        payload, source = sample_model_pool("mixed", rng)
        counts[source] = counts.get(source, 0) + 1
        payloads.append(payload)
    # 四源：random30 + doped:red/green/blue；比例 25% / 25% / 25% / 25%
    assert set(counts) == {"random30", "doped:red", "doped:green", "doped:blue"}, counts
    for source, cnt in counts.items():
        frac = cnt / n
        expected = MIXED_RANDOM_PROB if source == "random30" else (1.0 - MIXED_RANDOM_PROB) / 3
        assert abs(frac - expected) < 0.03, (source, frac, expected)
    # payload 只允许 modelDoped（random30 = 空）
    for payload in payloads:
        assert set(payload) <= {"modelDoped"}, payload
        if "modelDoped" in payload:
            assert payload["modelDoped"] in THEME_KEYS
    print(f"[2] mixed 四源 OK（n={n}）：" +
          " ".join(f"{k}={v / n:.1%}" for k, v in sorted(counts.items())) +
          f"；random 占比目标 {MIXED_RANDOM_PROB:.0%}")


def test_theme_keys_single_source():
    # opponent_pool 从 model_pool 再导出 THEME_KEYS（单一来源）；两边必须一致。
    # 该导入会拉 flax（本机训练环境已装），失败则跳过——不阻塞纯分布单测。
    try:
        from opponent_pool import THEME_KEYS as OPP_THEME_KEYS
    except ImportError as exc:  # pragma: no cover
        print(f"[3] THEME_KEYS 单一来源 SKIPPED：{exc}")
        return
    assert tuple(OPP_THEME_KEYS) == tuple(THEME_KEYS)
    print(f"[3] THEME_KEYS 单一来源 OK: {THEME_KEYS}")


if __name__ == "__main__":
    test_modes()
    test_mixed_distribution()
    test_theme_keys_single_source()
    print("\n全部通过 ✔")

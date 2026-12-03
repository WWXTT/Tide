"""TideEnvTcp.reset 的模型卡组池接线测试（v25 2026-12-04，不连 Unity）。

用假 socket 截获 reset payload，验证：
  - theme 旧行为（含 model_theme="all" 的三预组随机）
  - random / mixed 的训练分布四源
  - 评估显式 modelTheme 直通、不经过卡组池、不污染分源计数
  - 非法 model_pool 构造即失败

依赖 numpy + gymnasium（tide_env_tcp 自身依赖）；不 import jax。
"""

import numpy as np

from tide_env_tcp import TideEnvTcp, EXPECTED_DIMS
from tide_features import (
    LAYOUT_VERSION,
    MAX_ACTIONS,
    MAX_CARDS,
    N_CARD_FEATURES,
    N_GLOBAL_FEATURES,
    sample_input,
)


def _obs_payload():
    si = sample_input()
    return {
        "cards": si["cards_"].reshape(-1).tolist(),
        "globals": si["global_"].tolist(),
        "actions": si["actions_"].reshape(-1).tolist(),
        "nActions": MAX_ACTIONS,
    }


class FakeEnv(TideEnvTcp):
    """不连 Unity：_send_json 记录 payload，_read_json 按 payload 回显 info。"""

    def __init__(self, **kwargs):
        super().__init__(**kwargs)
        self.sent = []

    def _connect(self):
        self.sock = object()  # 让 reset/step 认为已连接

    def close(self):
        self.sock = None
        self.reader = None
        self.writer = None

    def _send_json(self, obj):
        self.sent.append(dict(obj))

    def _read_json(self):
        assert self.sent, "reset 还没发 payload"
        p = self.sent[-1]
        # 模仿 C#：自对弈不吃 modelTheme；modelDoped 优先时清空 _modelTheme
        theme_echo = p.get("modelTheme", "")
        if p.get("opponent") == "selfplay" or "modelDoped" in p:
            theme_echo = ""
        info = {
            "layoutVersion": LAYOUT_VERSION,
            "dims": dict(EXPECTED_DIMS),
            "picksMode": p.get("picksMode", "macro"),
            "modelTheme": theme_echo,
            "modelDoped": p.get("modelDoped", ""),
            "modelSeat": int(p["modelSeat"]) if "modelSeat" in p else -1,
            "seed": int(p.get("seed", 0)),
        }
        return {"obs": _obs_payload(), "done": False, "reward": 0.0, "info": info}


def test_theme_old_behavior():
    env = FakeEnv(model_pool="theme", model_theme="all")
    obs, info = env.reset()
    p = env.sent[-1]
    assert "modelDoped" not in p
    assert p["modelTheme"] in ("red", "green", "blue"), p
    assert env._last_model_pool == "theme"
    assert env.model_pool_counts == {}
    assert obs["cards_"].shape == (MAX_CARDS, N_CARD_FEATURES)
    assert obs["global_"].shape == (N_GLOBAL_FEATURES,)
    print(f"[1] theme 旧行为 OK: modelTheme={p['modelTheme']}（all 展开为具体 key）")


def test_random_mode():
    env = FakeEnv(model_pool="random", opponent="simpleai")
    env.reset()
    p = env.sent[-1]
    assert "modelTheme" not in p and "modelDoped" not in p
    assert env._last_model_pool == "random30"
    assert env.model_pool_counts == {"random30": 1}
    print("[2] random OK: 不发 modelTheme/modelDoped（C# 走训练池随机 30），来源计数 random30")


def test_mixed_distribution():
    env = FakeEnv(model_pool="mixed", opponent="simpleai")
    n = 400
    sources = {}
    for _ in range(n):
        env.reset()
        p = env.sent[-1]
        assert ("modelTheme" in p) == False, p
        if "modelDoped" in p:
            assert p["modelDoped"] in ("red", "green", "blue")
            src = f"doped:{p['modelDoped']}"
        else:
            src = "random30"
        sources[src] = sources.get(src, 0) + 1
        assert env._last_model_pool == src
    assert set(sources) == {"random30", "doped:red", "doped:green", "doped:blue"}, sources
    for src, c in sources.items():
        assert abs(c / n - 0.25) < 0.08, (src, c / n)
    assert env.model_pool_counts == sources
    print(f"[3] mixed OK（n={n}）：" + " ".join(f"{k}={v}次" for k, v in sorted(sources.items())))


def test_explicit_eval_override():
    env = FakeEnv(model_pool="mixed", opponent="simpleai")
    env.reset(options={"modelTheme": "green"})
    p = env.sent[-1]
    assert p["modelTheme"] == "green" and "modelDoped" not in p, p
    assert env._last_model_pool == "explicit"
    assert env.model_pool_counts == {}, "评估显式卡组不得计入训练分布读数"
    print("[4] 评估显式 modelTheme OK: 直通 green，不经过卡组池、不污染计数")


def test_theme_vs_doped_precedence():
    # 旧口径允许同时带 modelTheme + modelDoped（C# 掺卡优先、清空 _modelTheme）——
    # 回显断言只查实际生效的 modelDoped，不能把这种情况误判成失败。
    env = FakeEnv(model_pool="theme", opponent="simpleai",
                  model_theme="all", model_doped="red")
    env.reset()
    p = env.sent[-1]
    assert p["modelDoped"] == "red" and p["modelTheme"] in ("red", "green", "blue")
    assert env._last_model_doped == "red"
    print("[5] 掺卡优先 OK: modelTheme+modelDoped 同发不回显误判，实际生效 doped")


def test_bad_mode():
    try:
        FakeEnv(model_pool="bogus")
    except ValueError as exc:
        print(f"[6] 非法 model_pool OK: {exc}")
    else:
        raise AssertionError("非法 model_pool 应在构造时失败")


if __name__ == "__main__":
    test_theme_old_behavior()
    test_random_mode()
    test_mixed_distribution()
    test_explicit_eval_override()
    test_theme_vs_doped_precedence()
    test_bad_mode()
    print("\n全部通过 ✔")

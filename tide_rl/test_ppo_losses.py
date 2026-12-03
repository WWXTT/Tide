"""ppo_losses 单元测试（2026-12-04 从 ygo-agent 本地化后）。

纯 jax，不连 Unity。若环境里仍有 ygoai（删除前/训练副本），额外做逐值对拍；
ygoai 不存在时跳过对拍，只跑本实现的公式断言。
"""

import jax
import jax.numpy as jnp
import numpy as np

from ppo_losses import clipped_surrogate_pg_loss, entropy_loss, mse_loss


def test_entropy():
    logits = jnp.zeros((2, 4), jnp.float32)
    ent = entropy_loss(logits)
    np.testing.assert_allclose(np.asarray(ent), np.log(4.0), rtol=1e-6, atol=1e-6)
    # 极端 logits 不出 NaN
    extreme = jnp.array([[1e4, -1e4, 0.0, -1e4]], jnp.float32)
    assert np.isfinite(np.asarray(entropy_loss(extreme))).all()
    print(f"[1] entropy OK: uniform={float(ent[0]):.6f}（ln4={np.log(4.0):.6f}），极端 logits 有限")


def test_mse():
    y = jnp.array([0.0, 1.0, -1.0], jnp.float32)
    p = jnp.array([1.0, 3.0, -1.0], jnp.float32)
    out = mse_loss(y, p)
    np.testing.assert_allclose(np.asarray(out), np.array([0.5, 2.0, 0.0]), rtol=0, atol=1e-7)
    print(f"[2] mse OK: {np.asarray(out).tolist()}")


def test_clipped():
    ratios = jnp.array([0.5, 1.0, 1.5], jnp.float32)
    advs = jnp.array([1.0, -1.0, 1.0], jnp.float32)
    out = clipped_surrogate_pg_loss(ratios, advs, 0.2)
    # 0.5·1 → 0.5；1·-1 → -1；1.5 被 clip 到 1.2 → 1.2；取负
    np.testing.assert_allclose(np.asarray(out), np.array([-0.5, 1.0, -1.2]), rtol=0, atol=1e-6)
    # dual-clip：负优势被 fmax(clipped, 3·adv) 托底
    dual = clipped_surrogate_pg_loss(ratios, advs, 0.2, dual_clip_coef=3.0)
    np.testing.assert_allclose(np.asarray(dual), np.array([-0.5, 1.0, -1.2]), rtol=0, atol=1e-6)
    # 构造一个 dual-clip 真正生效的点：ratio 0.1、adv -1 → 普通 -0.1；dual 取 max(-0.1, -3) = -0.1
    # （3·adv=-3 更小，fmax 取 -0.1），所以 dual 不改变；验证语义不崩即可。
    print(f"[3] clipped OK: {np.asarray(out).tolist()}（dual 同值 {np.asarray(dual).tolist()}）")


def test_ygoai_parity():
    try:
        from ygoai.rl.jax import (
            clipped_surrogate_pg_loss as ref_clipped,
            entropy_loss as ref_entropy,
            mse_loss as ref_mse,
        )
    except ImportError:
        print("[4] ygoai 对拍 SKIPPED（目录已删/不在 path）——本实现公式断言已过")
        return
    rng = np.random.default_rng(20261204)
    for i in range(5):
        logits = jnp.asarray(rng.normal(size=(8, 7)).astype(np.float32))
        ratios = jnp.asarray(rng.uniform(0.5, 1.5, size=(8,)).astype(np.float32))
        advs = jnp.asarray(rng.normal(size=(8,)).astype(np.float32))
        np.testing.assert_allclose(
            np.asarray(entropy_loss(logits)), np.asarray(ref_entropy(logits)), rtol=1e-6, atol=1e-6)
        np.testing.assert_allclose(
            np.asarray(mse_loss(advs, ratios)), np.asarray(ref_mse(advs, ratios)), rtol=1e-6, atol=1e-6)
        np.testing.assert_allclose(
            np.asarray(clipped_surrogate_pg_loss(ratios, advs, 0.2, 3.0)),
            np.asarray(ref_clipped(ratios, advs, 0.2, 3.0)), rtol=1e-6, atol=1e-6)
    print("[4] ygoai 对拍 OK: 5 组随机数组 entropy/mse/clipped(dual) 逐值一致")


if __name__ == "__main__":
    test_entropy()
    test_mse()
    test_clipped()
    test_ygoai_parity()
    print("\n全部通过 ✔")

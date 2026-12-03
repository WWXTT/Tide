"""PPO 损失函数（2026-12-04 从 ygo-agent 本地化）。

背景：Tide 训练早期直接从 `ygo-agent-main/ygoai/rl/jax` 取三个损失函数；主工程没有
`ygo-agent-main`，只有训练副本有，`make_train_copy.ps1` 每次刷新还得特意保住它。
2026-12-04 用户决定删除该目录——本模块把实际用到的三个函数搬进 `tide_rl`，训练不再
依赖外部仓库；ygo-agent 只保留谱系/署名（`设计文稿.md` 的第三方表）。

函数与 ygo-agent（`ygoai/rl/jax/__init__.py`）逐式一致：
  - entropy_loss：Softmax 熵（probs==0 的位置用 where 屏蔽，避免 0·log 0 = NaN）；
  - mse_loss：0.5·(y_true − y_pred)²；
  - clipped_surrogate_pg_loss：PPO clip + JueWu dual-clip。

来源：ygo-agent, MIT License, Copyright (c) 2024 Hastur。
以下 MIT 许可全文随本文件保留（MIT 要求副本/实质性部分附带版权与许可声明）：

  MIT License

  Copyright (c) 2024 Hastur

  Permission is hereby granted, free of charge, to any person obtaining a copy
  of this software and associated documentation files (the "Software"), to deal
  in the Software without restriction, including without limitation the rights
  to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
  copies of the Software, and to permit persons to whom the Software is
  furnished to do so, subject to the following conditions:

  The above copyright notice and this permission notice shall be included in all
  copies or substantial portions of the Software.

  THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
  IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
  FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
  AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
  LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
  OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
  SOFTWARE.
"""

import jax
import jax.numpy as jnp


def entropy_loss(logits):
    """Softmax 策略熵（逐样本），与 ygoai `distrax.Softmax(logits).entropy()` 同式。

    Args:
        logits: (..., n_actions) 未归一化 logits。

    Returns:
        (...,) 熵（nats）。probs==0 的位置屏蔽，避免 0·(-inf)=NaN。
    """
    log_probs = jax.nn.log_softmax(logits, axis=-1)
    probs = jnp.exp(log_probs)
    return -jnp.sum(jnp.where(probs > 0, probs * log_probs, 0.0), axis=-1)


def mse_loss(y_true, y_pred):
    """逐样本 0.5·(y_true − y_pred)²（ygo-agent 口径）。"""
    return 0.5 * ((y_true - y_pred) ** 2)


def clipped_surrogate_pg_loss(ratios, advantages, clip_coef, dual_clip_coef=None):
    """PPO clipped surrogate loss + JueWu dual-clip（逐样本，未取均值）。

    Args:
        ratios: (...,) 新旧策略概率比。
        advantages: (...,) 优势（内部 stop_gradient）。
        clip_coef: PPO clip 系数（如 0.2）。
        dual_clip_coef: dual-clip 下界系数（如 3.0）；None = 只用普通 PPO clip。

    Returns:
        (...,) 逐样本策略损失（取负号，供最小化）。
    """
    # dual clip from JueWu (Mastering Complex Control in MOBA Games with Deep RL)
    advs = jax.lax.stop_gradient(advantages)
    clipped_ratios = jnp.clip(ratios, 1 - clip_coef, 1 + clip_coef)
    clipped_obj = jnp.fmin(ratios * advs, clipped_ratios * advs)
    if dual_clip_coef is not None:
        clipped_obj = jnp.where(
            advs >= 0, clipped_obj,
            jnp.fmax(clipped_obj, dual_clip_coef * advs),
        )
    return -clipped_obj

# -*- coding: utf-8 -*-
"""自锚离线单测（2026-12-11 红单锚；2026-12-12 扩红/蓝双卡组；2026-12-13 加绿族）——纯 jax 合成批，不连 Unity。

合成批工具（synth_obs / _FakeEnv 等）从 test_encoder_shapes.py 借用；本文件自成一套
（那套 14 段里 test_layout / test_ppo_update 仍是旧口径，已与现行布局/签名对不上，另案处理）。
文件名沿用红锚时期的历史名；[8] 起是扩蓝时补的双卡组口径，[11] 是加绿族时补的三族口径。

覆盖：
  [1] 默认关 = 零行为差：同一批数据、同一份初始参数下，新代码（锚关闭）与加自锚之前的实现
      （.ztmp/anchor_preedit/train_tide_complete.py 改前快照；缺文件则跳过并说明）各走一步 PPO，
      loss、诊断前 17 项、更新后全部参数逐位相同。
  [2] 参照 = 当前策略 → 锚行上 KL 恰为 0、argmax 一致率 1、锚行数对得上；此时开锚与不开锚的
      一步更新一致（弹簧在原点不出力）。
  [3] 弹簧方向：扰动后的学习者对上参照 → KL>0；把其余损失项全关、优势置零，只留锚项——
      ppo_update 给出的参数更新必须是 KL 的下降方向（方向导数 <0，不依赖步长）；小步 SGD 与
      训练口径优化器各走若干步后 KL 下降。
  [4] 掩码口径：loss 侧 KL 只在锚行上平均（= 独立手算的逐行 KL 在掩码上的均值）；全零掩码 → 0
      且无 NaN。
  [5] rollout 记录 model_theme（每步所在局的模型卡组主题，局末 reset 后随 env 刷新），train 侧
      挑行表达式按主题取锚行；宿主无 carry_ep_theme → 全 ""。
  [6] 参照载入校验：关→None；开而无路径→拒；路径不存在→拒；结构不符→拒；同结构→逐叶相等。
  [7] 总 loss = 各分项按系数线性相加（含锚项）。
  [8] 扩双卡组零差：只开红锚时，新代码与扩蓝之前的单锚实现（.ztmp/anchor_preedit2/ 改前快照；
      缺文件则跳过并说明）同批同步，loss、诊断 20 项、更新后全部参数逐位相同。
  [9] 双锚：红、蓝锚行互不重叠且各自只在自己的锚行上平均；总 loss 线性；诊断元组 17+3K、
      下标对齐；加蓝锚不改红锚那三项；只开蓝锚时元组只剩蓝的 3 项。
  [10] 训练侧入批 anchor_batch（掩码与入批行对齐、关闭的族不占位、更新前读数）+ 参数校验
      validate_anchor_args（两族同卡组拒 / 缺参照拒 / 模型侧卡组不含锚定卡组拒）+ stats 字段。
  [11] 三族（绿）：族顺序 red、blue、green 固定，关着的族不占位；诊断 17+3K、下标对齐；各锚只在
      自己的锚行上平均、loss 线性；按所在局卡组分掩码（红 / 绿 / 蓝互不重叠）；stats 绿七键同形；
      校验：不同族同卡组拒、关着的族不参与查重。
  [12] 红蓝双锚零差：红、蓝同开（各 coef 20）时，加绿族之后与之前（.ztmp/anchor_preedit3/ 改前快照；
      缺文件则跳过并说明）同批同步，loss、诊断 23 项、更新后全部参数逐位相同；入批读数与 stats 的
      红蓝 14 键逐值相同。

运行（tide_rl 目录下）：python test_red_anchor.py
"""

import importlib.util
import tempfile
from pathlib import Path

import flax
import jax
import jax.numpy as jnp
import numpy as np
import optax
from flax.training.train_state import TrainState

import train_tide_complete as ttc
from rollout_common import rollout_single_env, compute_advantages_simple
from tide_agent import create_tide_agent
from tide_features import MAX_ACTIONS, MAX_CARDS, N_NAME_POOL, init_rstate
from test_encoder_shapes import _FakeEnv, flat, synth_obs, to_batch

# 改前快照：主仓 <工程根>/.ztmp/anchor_preedit/（加自锚之前）；训练副本里没有 → [1] 跳过
_PREEDIT = Path(__file__).resolve().parent.parent / ".ztmp" / "anchor_preedit" / "train_tide_complete.py"
# 扩双卡组之前的单红锚实现（2026-12-12 改前快照）→ [8] 逐位对拍；训练副本里没有 → [8] 跳过
_PREEDIT2 = Path(__file__).resolve().parent.parent / ".ztmp" / "anchor_preedit2" / "train_tide_complete.py"
# 加绿族之前的红蓝双锚实现（2026-12-13 改前快照）→ [12] 逐位对拍；训练副本里没有 → [12] 跳过
_PREEDIT3 = Path(__file__).resolve().parent.parent / ".ztmp" / "anchor_preedit3" / "train_tide_complete.py"


def make_batch(seed_env=17, seed_key=3, n=16, ep_lens=(8,), id_drop=0.5):
    """合成 rollout 批 + 归一化优势（与旧 test_ppo_update 同口径）。"""
    agent = create_tide_agent()
    params = agent.init(jax.random.PRNGKey(0), init_rstate(),
                        to_batch(synth_obs(np.random.default_rng(15))))
    data, *_ = rollout_single_env(
        jax.jit(agent.apply), params, _FakeEnv(np.random.default_rng(seed_env), ep_lens=ep_lens),
        synth_obs(np.random.default_rng(16)), init_rstate(), n,
        jax.random.PRNGKey(seed_key), identity_dropout=id_drop)
    adv, ret = compute_advantages_simple(
        data["values"], data["rewards"], data["dones"], 0.0, ttc.Args().gamma, ttc.Args().gae_lambda)
    adv = (adv - adv.mean()) / (adv.std() + 1e-8)
    return agent, params, data, adv, ret


def perturb_actor(params, rng, std):
    """只给 Actor 上下文 MLP 第二层（TideActor_0/Dense_1/kernel）加高斯噪声——动策略，不动编码器/GRU。"""
    def one(path, x):
        # 新版 flax 的路径键是 DictKey 对象：键名取 .key（旧版/普通 dict 键原样）
        name = "/".join(str(getattr(k, "key", k)) for k in path)
        if name.endswith("TideActor_0/Dense_1/kernel"):
            return jnp.asarray(x) + std * rng.normal(size=x.shape).astype(np.asarray(x).dtype)
        return jnp.asarray(x)
    out = jax.tree_util.tree_map_with_path(one, params)
    moved = [k for k, (a, b) in enumerate(zip(jax.tree.leaves(params), jax.tree.leaves(out)))
             if not bool((jnp.asarray(a) == jnp.asarray(b)).all())]
    assert len(moved) == 1, f"应恰好扰动 1 个叶子，实际 {len(moved)}（路径键格式变了？）"
    return out


def batch_args(ttc_mod, data, adv, ret, anchors=()):
    """按 ppo_update 的位置参数顺序拼批（标签类全零 = 各辅助头分母护栏 → 不计）。

    anchors = [(锚行掩码 (N,), 参照 log-prob (N, MAX_ACTIONS)), ...]，顺序 = 模块的 ANCHOR_FAMILIES 中启用者。
    按模块年代适配三种签名：加自锚之前（无锚参）/ 单红锚（末尾两个数组）/ 现（两个元组）——
    靠模块属性辨认：现有 ANCHOR_FAMILIES；单红锚期有 red_anchor_mask；再往前两者皆无。"""
    n = len(data["actions"])
    z_c = jnp.zeros((n, MAX_CARDS), jnp.float32)
    z_a = jnp.zeros((n, MAX_ACTIONS), jnp.bool_)
    z_n = jnp.zeros((n, N_NAME_POOL), jnp.float32)
    z_1 = jnp.zeros((n,), jnp.float32)
    base = [
        ttc_mod.stack_obs(data["obs"]), ttc_mod.stack_rstates(data["rstates"]),
        jnp.asarray(data["actions"]), jnp.asarray(data["logprobs"]),
        jnp.asarray(adv), jnp.asarray(ret),
        jnp.asarray(data["aux_labels"]), jnp.asarray(data["aux_mask"]),
        z_c, z_c, jnp.asarray(data["id_keep"]),
        z_c, z_c, z_a,
        jnp.zeros((n,), np.int32), z_1, z_n, z_n, z_1,
        jnp.zeros((n, 2), np.float32), jnp.zeros((n, 2), np.float32),
        jnp.full((n,), -1, np.int32),
    ]
    if hasattr(ttc_mod, "ANCHOR_FAMILIES"):                   # 现：两个元组（关闭 = 两个空元组）
        return base + [tuple(jnp.asarray(m, np.float32) for m, _ in anchors),
                       tuple(r for _, r in anchors)]
    if hasattr(ttc_mod, "red_anchor_mask"):                   # 单红锚期：末尾两个数组
        assert len(anchors) <= 1, "单红锚实现只容得下一个锚"
        if not anchors:
            return base + [jnp.zeros(n, np.float32), jnp.zeros((n, MAX_ACTIONS), np.float32)]
        return base + [jnp.asarray(anchors[0][0], np.float32), anchors[0][1]]
    assert not anchors                                        # 加自锚之前：无锚参
    return base


def only_anchor_args(coef, **extra):
    """Args 副本：除（红）锚项外所有损失系数归零（优势另由调用方置零 → 只剩锚项出力）。"""
    a = ttc.Args()
    for k in ("vf_coef", "ent_coef", "aux_coef", "mask_aux_coef", "keep_aux_coef",
              "belief_aux_coef", "gate_aux_coef", "teacher_bc_coef"):
        setattr(a, k, 0.0)
    a.red_anchor_coef = coef
    a.red_anchor_params = "x"            # 占位：make_ppo_update 不读路径（载入在 train 侧）
    for k, v in extra.items():
        setattr(a, k, v)
    return a


def row_kl(ref_lp, cur_lp):
    """逐行前向 KL(π_ref‖π_cur)，参照非法行不计（与 loss 里的式子同口径的 numpy 版）。"""
    ref_lp, cur_lp = np.asarray(ref_lp), np.asarray(cur_lp)
    return np.where(ref_lp > -1e8, np.exp(ref_lp) * (ref_lp - cur_lp), 0.0).sum(axis=-1)


def test_off_is_zero_diff():
    agent, params, data, adv, ret = make_batch()
    if not _PREEDIT.exists():
        print(f"[1] 零差对拍 SKIPPED：找不到改前快照 {_PREEDIT}（在训练副本里跑属正常）")
        return
    spec = importlib.util.spec_from_file_location("ttc_preedit", _PREEDIT)
    old = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(old)
    upd_old = old.make_ppo_update(old.Args())
    upd_new = ttc.make_ppo_update(ttc.Args())          # 两族锚系数都是 0（默认关）
    assert ttc.Args().red_anchor_coef == 0.0 and ttc.Args().red_anchor_params == ""
    assert ttc.Args().blue_anchor_coef == 0.0 and ttc.Args().blue_anchor_params == ""
    assert ttc.anchor_coefs_of(ttc.Args()) == ()
    ts = TrainState.create(apply_fn=agent.apply, params=params, tx=optax.adam(1e-3))
    ts_old, loss_old, diag_old = upd_old(ts, *batch_args(old, data, adv, ret))
    # 新实现关闭时两个空元组入批；诊断只剩前 17 项（没有锚就没有锚的三项）
    ts_new, loss_new, diag_new = upd_new(ts, *batch_args(ttc, data, adv, ret))
    assert len(diag_old) == 17 and len(diag_new) == 17, (len(diag_old), len(diag_new))
    assert loss_old == loss_new, (float(loss_old), float(loss_new))
    assert all(float(a) == float(b) for a, b in zip(diag_old, diag_new)), "诊断 17 项应逐位相同"
    g_old, g_new = flat(ts_old.params), flat(ts_new.params)
    assert g_old.keys() == g_new.keys()
    diff = max(float(jnp.max(jnp.abs(g_old[k] - g_new[k]))) for k in g_old)
    assert diff == 0.0, f"锚关闭时新旧实现一步更新后参数应逐位相同，最大差 {diff:.3e}"
    print(f"[1] 默认关零差 OK: 与改前快照同批同步 → loss {float(loss_new):.6f} 相同、"
          f"诊断 17 项逐位相同、{len(g_old)} 叶参数最大差 {diff:.1e}")


def make_anchor_kl(agent, b_rs, b_obs, idk, ref_lp, mask):
    """独立的锚 KL 手写版（与 loss 内实现互证；求方向导数用）。"""
    def fn(th):
        _, logits, _ = agent.apply(th, b_rs, b_obs, id_keep=idk)
        lp = jax.nn.log_softmax(logits, axis=-1)
        kl_rows = jnp.where(ref_lp > -1e8, jnp.exp(ref_lp) * (ref_lp - lp), 0.0).sum(axis=-1)
        return (kl_rows * jnp.asarray(mask)).sum() / jnp.maximum(jnp.asarray(mask).sum(), 1.0)
    return fn


def train_like_tx(lr=1e-3):
    """训练口径优化器：全局范数截断 0.5 + Adam(eps=1e-5)（train() 同式）。eps 很关键——
    默认 1e-8 会把纯数值噪声的锚梯度（其它损失没梯度的叶子）归一成 ~lr 的步长。"""
    return optax.chain(optax.clip_by_global_norm(0.5), optax.adam(lr, eps=1e-5))


def test_anchor_at_reference():
    agent, params, data, adv, ret = make_batch()
    n = len(data["actions"])
    b_obs, b_rs = ttc.stack_obs(data["obs"]), ttc.stack_rstates(data["rstates"])
    idk, ban = jnp.asarray(data["id_keep"]), jnp.zeros((n, MAX_ACTIONS), jnp.bool_)
    ref_lp = ttc.make_ref_logp(agent)(params, b_rs, b_obs, idk, ban)
    mask = np.zeros(n, np.float32)
    mask[::2] = 1.0                                          # 偶数步为锚行
    upd_on = ttc.make_ppo_update(only_anchor_args(5.0, vf_coef=0.5, ent_coef=0.05, aux_coef=0.1))
    upd_off = ttc.make_ppo_update(ttc.Args())
    ts = TrainState.create(apply_fn=agent.apply, params=params, tx=train_like_tx())
    ts_on, loss_on, d_on = upd_on(ts, *batch_args(ttc, data, adv, ret, [(mask, ref_lp)]))
    ts_off, loss_off, _ = upd_off(ts, *batch_args(ttc, data, adv, ret))
    kl, hit, cnt = float(d_on[17]), float(d_on[18]), float(d_on[19])
    assert abs(kl) < 1e-6, f"参照=当前时锚行 KL 应≈0，得到 {kl:.3e}"
    assert hit == 1.0, f"参照=当前时 argmax 一致率应为 1，得到 {hit}"
    assert cnt == float(mask.sum()), (cnt, mask.sum())
    assert abs(float(loss_on) - float(loss_off)) < 1e-6, (float(loss_on), float(loss_off))
    # 锚项单独的梯度范数（参照=当前）：只剩两套前向程序间的浮点噪声
    g_norm = float(jnp.linalg.norm(jnp.concatenate(
        [jnp.ravel(x) for x in jax.tree.leaves(jax.grad(make_anchor_kl(
            agent, b_rs, b_obs, idk, ref_lp, mask))(params))])))
    assert g_norm < 1e-4, f"弹簧在原点：锚项梯度范数应≈0，得到 {g_norm:.3e}"
    g_on, g_off = flat(ts_on.params), flat(ts_off.params)
    diff = max(float(jnp.max(jnp.abs(g_on[k] - g_off[k]))) for k in g_on)
    assert diff < 1e-5, f"弹簧在原点不出力：开/关锚一步更新应一致，最大差 {diff:.3e}"
    print(f"[2] 参照=当前 OK: 锚行 {int(cnt)} 行 KL {kl:.2e} / 一致率 {hit:.0%} | 锚项梯度范数 "
          f"{g_norm:.1e} | 开锚(coef 5)与关锚一步更新参数最大差 {diff:.1e}（训练口径 Adam eps=1e-5）")


def test_spring_pulls_back():
    agent, params, data, adv, ret = make_batch()
    n = len(data["actions"])
    student = perturb_actor(params, np.random.default_rng(7), 0.1)
    b_obs, b_rs = ttc.stack_obs(data["obs"]), ttc.stack_rstates(data["rstates"])
    idk, ban = jnp.asarray(data["id_keep"]), jnp.zeros((n, MAX_ACTIONS), jnp.bool_)
    ref_lp = ttc.make_ref_logp(agent)(params, b_rs, b_obs, idk, ban)   # 参照 = 未扰动的初始策略
    mask = np.ones(n, np.float32)
    coef = 20.0
    args = only_anchor_args(coef)                 # 其余损失项全关；优势置零 → 总梯度 = coef·∇KL
    upd = ttc.make_ppo_update(args)
    zero = np.zeros(n, np.float32)
    one = [(mask, ref_lp)]

    def new_ts(tx):
        return TrainState.create(apply_fn=agent.apply, params=student, tx=tx)

    # (a) 下降方向（不依赖步长的判据）：ppo_update 在「只有锚项出力」时给出的参数更新 Δ，
    #     必须是 KL 的下降方向——方向导数 ∇KL·Δ < 0。步长取小，再看 30 步包络下降
    #     （定长截断步在窄谷底会逐步微幅擦边，故不断言严格单调）。
    ts_sgd = new_ts(optax.chain(optax.clip_by_global_norm(0.5), optax.sgd(0.002)))
    kl_fn = make_anchor_kl(agent, b_rs, b_obs, idk, ref_lp, mask)
    g0 = jax.grad(kl_fn)(student)
    ts1, _, d = upd(ts_sgd, *batch_args(ttc, data, zero, zero, one))
    slope = sum(float(jnp.vdot(jnp.ravel(x), jnp.ravel(jnp.asarray(b) - jnp.asarray(a))))
                for x, a, b in zip(jax.tree.leaves(g0), jax.tree.leaves(student),
                                   jax.tree.leaves(ts1.params)))
    assert slope < 0.0, f"锚项更新应是 KL 的下降方向，方向导数 {slope:.3e}"
    kls = [float(d[17])]
    for _ in range(30):
        ts1, _, d = upd(ts1, *batch_args(ttc, data, zero, zero, one))
        kls.append(float(d[17]))
    assert kls[0] > 1e-3, f"扰动后锚行 KL 应明显为正，得到 {kls[0]:.3e}"
    assert kls[-1] < 0.7 * kls[0], kls
    # (b) 训练口径优化器（全局范数截断 0.5 + Adam eps=1e-5）：20 步后 KL 总体下降、一致率不降
    ts_adam = new_ts(train_like_tx())
    hits = []
    for _ in range(20):
        ts_adam, _, d = upd(ts_adam, *batch_args(ttc, data, zero, zero, one))
        hits.append(float(d[18]))
    cur = ttc.make_ref_logp(agent)(ts_adam.params, b_rs, b_obs, idk, ban)
    kl_end = float(row_kl(ref_lp, cur).mean())
    cur0 = ttc.make_ref_logp(agent)(student, b_rs, b_obs, idk, ban)
    hit0 = float((jnp.argmax(cur0, axis=-1) == jnp.argmax(ref_lp, axis=-1)).mean())
    assert kl_end < kls[0], (kls[0], kl_end)
    assert hits[-1] >= hit0, (hit0, hits[-1])
    print(f"[3] 弹簧方向 OK: 扰动后 KL {kls[0]:.4f} / 一致率 {hit0:.0%} | 锚项更新是 KL 的下降方向"
          f"（方向导数 {slope:.2e}），小步 SGD 30 步降到 {kls[-1]:.4f} | 训练口径 Adam 20 步后 "
          f"KL {kl_end:.4f} / 一致率 {hits[-1]:.0%}")


def test_mask_scope():
    agent, params, data, adv, ret = make_batch()
    n = len(data["actions"])
    student = perturb_actor(params, np.random.default_rng(11), 0.3)
    b_obs, b_rs = ttc.stack_obs(data["obs"]), ttc.stack_rstates(data["rstates"])
    idk, ban = jnp.asarray(data["id_keep"]), jnp.zeros((n, MAX_ACTIONS), jnp.bool_)
    ref_logp = ttc.make_ref_logp(agent)
    ref_lp = ref_logp(params, b_rs, b_obs, idk, ban)
    cur_lp = ref_logp(student, b_rs, b_obs, idk, ban)
    upd = ttc.make_ppo_update(only_anchor_args(1.0))
    ts = TrainState.create(apply_fn=agent.apply, params=student, tx=optax.adam(0.0))
    zero = np.zeros(n, np.float32)
    rows = row_kl(ref_lp, cur_lp)
    assert (rows > 0).all(), "合成批每行都应有正 KL（学习者被扰动）"
    for name, m in (("奇数步", np.array([i % 2 for i in range(n)], np.float32)),
                    ("全零", np.zeros(n, np.float32)),
                    ("全一", np.ones(n, np.float32))):
        _, _, d = upd(ts, *batch_args(ttc, data, zero, zero, [(m, ref_lp)]))
        got = float(d[17])
        want = float((rows * m).sum() / max(m.sum(), 1.0))
        assert np.isfinite(got) and abs(got - want) < 1e-5, (name, got, want)
        assert float(d[19]) == float(m.sum()), (name, float(d[19]))
        print(f"[4] 掩码口径 {name} OK: loss 侧 KL {got:.6f} = 手算掩码均值 {want:.6f}（锚行 {int(m.sum())}/{n}）")
    print("[4] 掩码口径 OK: KL 只在锚行上平均；全零掩码 → 0 且无 NaN")


PRUNED_AT = {2, 5, 6}                                   # 这些步报 loopPruned → learner=False


class _ThemedEnv(_FakeEnv):
    """对齐真环境的假环境：reset 更新 _last_model_theme（第 k 局 = ("red","green","blue")[k % 3]）；
    每步换一个回合号 + 指定步报 loopPruned → 那一步被剪枝（learner=False，不入批）。"""

    def reset(self, options=None):
        self._last_model_theme = ("red", "green", "blue")[self.ep % 3]
        return super().reset(options)

    def step(self, action):
        obs, reward, done, truncated, info = super().step(action)
        k = getattr(self, "_k", 0)
        self._k = k + 1
        return obs, reward, done, truncated, dict(info, turn=100 + k, loopPruned=(k in PRUNED_AT))


def themed_rollout(identity_dropout=0.5):
    """三局各执一套的合成 rollout（默认开身份 dropout = 训练口径，data["id_keep"] 非 None；
    传 0 可得 dropout 关、id_keep=None 的宿主口径）。"""
    agent = create_tide_agent()
    params = agent.init(jax.random.PRNGKey(0), init_rstate(),
                        to_batch(synth_obs(np.random.default_rng(21))))
    env = _ThemedEnv(np.random.default_rng(23), ep_lens=(3, 4))
    env.carry_ep_theme = "red"
    data, *_ = rollout_single_env(jax.jit(agent.apply), params, env, synth_obs(np.random.default_rng(22)),
                                  init_rstate(), 10, jax.random.PRNGKey(5),
                                  identity_dropout=identity_dropout)
    return agent, params, data


def test_rollout_theme():
    agent, params, data = themed_rollout()
    th = [str(x) for x in data["model_theme"]]
    assert len(th) == 10 and th == ["red"] * 3 + ["green"] * 4 + ["blue"] * 3, th
    learner = [bool(x) for x in data["learner"]]
    assert learner == [i not in PRUNED_AT for i in range(10)], learner
    # 锚行掩码：学习者行序（长度 = 入批行数），逐行 = 该行所在局的卡组是否为锚定卡组
    mask = ttc.anchor_mask([data], "red")
    want = [t == "red" for t, l in zip(th, learner) if l]     # 期望 = 学习者行上的「是否执红」
    assert [bool(x) for x in mask] == want, (mask, want)
    n_rows = len(data["actions"][data["learner"]])
    assert mask.shape == (n_rows,) == (7,), (mask.shape, n_rows)
    b_cards = ttc.stack_obs([o for o, m in zip(data["obs"], data["learner"]) if m])["cards_"]
    assert b_cards.shape[0] == mask.shape[0], "掩码长度必须与入批的 obs 行数一致"
    assert mask.sum() == 2, mask                                      # 第 3 个红步被剪枝
    # 多窗口拼接（train 侧 rollout_data 是多个窗口的列表）
    assert np.concatenate([mask, ttc.anchor_mask([data], "green")]).shape == (14,)
    assert ttc.anchor_mask([data], "green").sum() == 4 - 2       # 绿局 4 步里 2 步（5、6）被剪枝
    data0, *_ = rollout_single_env(jax.jit(agent.apply), params, _FakeEnv(np.random.default_rng(24)),
                                   synth_obs(np.random.default_rng(25)), init_rstate(), 5,
                                   jax.random.PRNGKey(6))
    assert all(str(x) == "" for x in data0["model_theme"])
    m0 = ttc.anchor_mask([data0], "red")
    assert m0.shape == (5,) and not m0.any()
    print(f"[5] rollout 主题 OK: 逐局 {th[:3]}…{th[3:7]}…{th[7:]} | 剪枝步 {sorted(PRUNED_AT)} 不入批："
          f"锚行掩码 {int(mask.sum())}/{int(mask.shape[0])}（= 入批行数，与 obs 对齐）| "
          f"无 carry_ep_theme 的宿主 → 全空串、锚行 0")


def test_load_validation():
    a = ttc.Args()
    a.red_anchor_params = "不存在的路径"
    like = {"w": jnp.ones((3, 4), jnp.float32), "b": jnp.zeros((4,), jnp.float32)}
    assert ttc.load_red_anchor_params(a, like) is None, "coef=0 应恒 None（不看路径）"
    assert ttc.load_blue_anchor_params(a, like) is None, "蓝族同式：coef=0 应恒 None"
    a.red_anchor_coef = 1.0
    a.red_anchor_params = ""
    try:
        ttc.load_red_anchor_params(a, like)
        raise AssertionError("coef>0 而无路径应拒")
    except SystemExit as exc:
        assert "red_anchor_params" in str(exc)
    a.red_anchor_params = "不存在的路径"
    try:
        ttc.load_red_anchor_params(a, like)
        raise AssertionError("路径不存在应拒")
    except SystemExit:
        pass
    with tempfile.TemporaryDirectory() as td:
        p_ok = Path(td) / "ok"
        p_ok.mkdir()
        (p_ok / "params.msgpack").write_bytes(flax.serialization.to_bytes(like))
        a.red_anchor_params = str(p_ok)
        got = ttc.load_red_anchor_params(a, like)            # 目录形式
        assert jax.tree_util.tree_all(jax.tree.map(lambda x, y: bool((x == y).all()), got, like))
        p_bad = Path(td) / "bad.msgpack"
        p_bad.write_bytes(flax.serialization.to_bytes(
            {"w": jnp.ones((3, 5), jnp.float32), "b": jnp.zeros((4,), np.float32)}))
        a.red_anchor_params = str(p_bad)
        try:
            ttc.load_red_anchor_params(a, like)
            raise AssertionError("形状不符应拒")
        except SystemExit as exc:
            assert "结构不一致" in str(exc)
        # 蓝族走同一份载入：同结构 → 逐叶相等；结构不符 → 同样拒
        b = ttc.Args()
        b.blue_anchor_coef, b.blue_anchor_params = 1.0, str(p_ok)
        got_b = ttc.load_blue_anchor_params(b, like)
        assert jax.tree_util.tree_all(jax.tree.map(lambda x, y: bool((x == y).all()), got_b, like))
        b.blue_anchor_params = str(p_bad)
        try:
            ttc.load_blue_anchor_params(b, like)
            raise AssertionError("蓝族形状不符应拒")
        except SystemExit as exc:
            assert "blue_anchor_params" in str(exc) and "结构不一致" in str(exc)
        a.red_anchor_coef = 0.0
        assert ttc.load_red_anchor_params(a, like) is None
    print("[6] 参照载入校验 OK: 关→None / 开而无路径→拒 / 路径不存在→拒 / 形状不符→拒 / 同结构→逐叶相等"
          "（红、蓝两族同式）")


def test_loss_linear():
    agent, params, data, adv, ret = make_batch()
    n = len(data["actions"])
    student = perturb_actor(params, np.random.default_rng(13), 0.3)
    b_obs, b_rs = ttc.stack_obs(data["obs"]), ttc.stack_rstates(data["rstates"])
    ref_lp = ttc.make_ref_logp(agent)(params, b_rs, b_obs, jnp.asarray(data["id_keep"]),
                                      jnp.zeros((n, MAX_ACTIONS), jnp.bool_))
    a = ttc.Args()
    a.red_anchor_coef, a.red_anchor_params = 3.0, "x"
    ts = TrainState.create(apply_fn=agent.apply, params=student, tx=optax.adam(1e-3))
    _, loss, d = ttc.make_ppo_update(a)(ts, *batch_args(
        ttc, data, adv, ret, [(np.ones(n, np.float32), ref_lp)]))
    want = (float(d[0]) + a.vf_coef * float(d[1]) - a.ent_coef * float(d[2])
            + a.aux_coef * float(d[5]) + a.mask_aux_coef * float(d[6])
            + a.keep_aux_coef * float(d[7]) + a.belief_aux_coef * float(d[8])
            + a.gate_aux_coef * float(d[10]) + a.teacher_bc_coef * float(d[12])
            + a.red_anchor_coef * float(d[17]))
    assert abs(float(loss) - want) < 1e-5, (float(loss), want)
    assert float(d[17]) > 0.0
    print(f"[7] loss 线性 OK: {float(loss):.6f} = Σ 系数·分项（锚项 +{a.red_anchor_coef}×{float(d[17]):.6f}）")


def test_single_red_matches_premark():
    """[8] 只开红锚（coef 20，与实验口径同）：扩双卡组之后 vs 之前的单锚实现，一步 PPO 逐位相同。"""
    if not _PREEDIT2.exists():
        print(f"[8] 单红锚零差对拍 SKIPPED：找不到改前快照 {_PREEDIT2}（在训练副本里跑属正常）")
        return
    agent, params, data, adv, ret = make_batch()
    n = len(data["actions"])
    student = perturb_actor(params, np.random.default_rng(17), 0.3)
    b_obs, b_rs = ttc.stack_obs(data["obs"]), ttc.stack_rstates(data["rstates"])
    idk, ban = jnp.asarray(data["id_keep"]), jnp.zeros((n, MAX_ACTIONS), jnp.bool_)
    ref_lp = ttc.make_ref_logp(agent)(params, b_rs, b_obs, idk, ban)
    mask = np.array([i % 3 == 0 for i in range(n)], np.float32)      # 锚行是批的子集（对齐真实批）
    spec = importlib.util.spec_from_file_location("ttc_premark", _PREEDIT2)
    old = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(old)
    a_old = old.Args()
    a_old.red_anchor_coef, a_old.red_anchor_params = 20.0, "x"
    a_new = ttc.Args()
    a_new.red_anchor_coef, a_new.red_anchor_params = 20.0, "x"
    assert ttc.anchor_coefs_of(a_new) == (20.0,)
    ts = TrainState.create(apply_fn=agent.apply, params=student, tx=train_like_tx())
    upd_old = old.make_ppo_update(a_old)
    upd_new = ttc.make_ppo_update(a_new)
    ts_o, loss_o, d_o = upd_old(ts, *batch_args(old, data, adv, ret, [(mask, ref_lp)]))
    ts_n, loss_n, d_n = upd_new(ts, *batch_args(ttc, data, adv, ret, [(mask, ref_lp)]))
    assert len(d_o) == 20 and len(d_n) == 20, (len(d_o), len(d_n))
    assert loss_o == loss_n, (float(loss_o), float(loss_n))
    assert all(float(x) == float(y) for x, y in zip(d_o, d_n)), [
        (i, float(x), float(y)) for i, (x, y) in enumerate(zip(d_o, d_n)) if float(x) != float(y)]
    g_o, g_n = flat(ts_o.params), flat(ts_n.params)
    diff = max(float(jnp.max(jnp.abs(g_o[k] - g_n[k]))) for k in g_o)
    assert diff == 0.0, f"单红锚新旧实现一步更新后参数应逐位相同，最大差 {diff:.3e}"
    print(f"[8] 单红锚零差 OK: 与扩蓝前快照同批同步 → loss {float(loss_n):.6f} 相同、诊断 20 项逐位相同"
          f"（锚行 KL {float(d_n[17]):.6f} / 一致率 {float(d_n[18]):.1%} / 锚行 {int(float(d_n[19]))}）、"
          f"{len(g_o)} 叶参数最大差 {diff:.1e}")


def test_dual_matches_pregreen():
    """[12] 红蓝双锚同开（各 coef 20，与两段式实验口径同）：加绿族之后 vs 之前，一步 PPO 逐位相同。"""
    if not _PREEDIT3.exists():
        print(f"[12] 红蓝双锚零差对拍 SKIPPED：找不到改前快照 {_PREEDIT3}（在训练副本里跑属正常）")
        return
    agent, params, data, adv, ret = make_batch()
    n = len(data["actions"])
    student = perturb_actor(params, np.random.default_rng(17), 0.3)
    b_obs, b_rs = ttc.stack_obs(data["obs"]), ttc.stack_rstates(data["rstates"])
    idk, ban = jnp.asarray(data["id_keep"]), jnp.zeros((n, MAX_ACTIONS), jnp.bool_)
    ref_logp = ttc.make_ref_logp(agent)
    ref_lp = ref_logp(params, b_rs, b_obs, idk, ban)
    ref_bp = ref_logp(perturb_actor(params, np.random.default_rng(23), 0.2), b_rs, b_obs, idk, ban)
    m_r = np.array([i % 3 == 0 for i in range(n)], np.float32)       # 锚行是批的子集（对齐真实批）
    m_b = np.array([i % 3 == 1 for i in range(n)], np.float32)
    spec = importlib.util.spec_from_file_location("ttc_pregreen", _PREEDIT3)
    old = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(old)
    a_old = old.Args()
    a_old.red_anchor_coef, a_old.red_anchor_params = 20.0, "x"
    a_old.blue_anchor_coef, a_old.blue_anchor_params = 20.0, "y"
    a_new = ttc.Args()
    a_new.red_anchor_coef, a_new.red_anchor_params = 20.0, "x"
    a_new.blue_anchor_coef, a_new.blue_anchor_params = 20.0, "y"
    assert old.ANCHOR_FAMILIES == ("red", "blue") and ttc.ANCHOR_FAMILIES == ("red", "blue", "green")
    assert ttc.anchor_coefs_of(a_new) == (20.0, 20.0)
    ts = TrainState.create(apply_fn=agent.apply, params=student, tx=train_like_tx())
    both = [(m_r, ref_lp), (m_b, ref_bp)]
    ts_o, loss_o, d_o = old.make_ppo_update(a_old)(ts, *batch_args(old, data, adv, ret, both))
    ts_n, loss_n, d_n = ttc.make_ppo_update(a_new)(ts, *batch_args(ttc, data, adv, ret, both))
    assert len(d_o) == 23 and len(d_n) == 23, (len(d_o), len(d_n))
    assert loss_o == loss_n, (float(loss_o), float(loss_n))
    assert all(float(x) == float(y) for x, y in zip(d_o, d_n)), [
        (i, float(x), float(y)) for i, (x, y) in enumerate(zip(d_o, d_n)) if float(x) != float(y)]
    g_o, g_n = flat(ts_o.params), flat(ts_n.params)
    diff = max(float(jnp.max(jnp.abs(g_o[k] - g_n[k]))) for k in g_o)
    assert diff == 0.0, f"红蓝双锚新旧实现一步更新后参数应逐位相同，最大差 {diff:.3e}"
    # 训练侧读数（anchor_batch + stats 七键）：红蓝两族的 14 键逐值相同，新代码多出绿的 7 键（全 0）
    pre_o = old.anchor_batch({"red": params, "blue": params}, a_old, [data], ref_logp, params, b_rs, b_obs, idk, ban)
    pre_n = ttc.anchor_batch({"red": params, "blue": params}, a_new, [data], ref_logp, params, b_rs, b_obs, idk, ban)
    assert pre_o[2]["red"] == pre_n[2]["red"] and pre_o[2]["blue"] == pre_n[2]["blue"]
    assert len(pre_o[0]) == len(pre_n[0]) == 2 and pre_n[2]["green"] == {"rows": 0, "kl_pre": 0.0, "hit_pre": 0.0}
    st_o = old.anchor_stat_default(a_old, {"red": params, "blue": params})
    st_n = ttc.anchor_stat_default(a_new, {"red": params, "blue": params})
    for fam in ("red", "blue"):
        assert old.anchor_stats_fields(st_o, fam) == ttc.anchor_stats_fields(st_n, fam), fam
    assert ttc.anchor_stats_fields(st_n, "green")["green_anchor_kl"] == 0.0
    print(f"[12] 红蓝双锚零差 OK: 与加绿前快照同批同步 → loss {float(loss_n):.6f} 相同、诊断 23 项逐位相同、"
          f"{len(g_o)} 叶参数最大差 {diff:.1e}；入批读数与 stats 红蓝 14 键逐值相同，绿 7 键全 0")


def test_dual_anchor():
    agent, params, data, adv, ret = make_batch()
    n = len(data["actions"])
    student = perturb_actor(params, np.random.default_rng(19), 0.3)
    b_obs, b_rs = ttc.stack_obs(data["obs"]), ttc.stack_rstates(data["rstates"])
    idk, ban = jnp.asarray(data["id_keep"]), jnp.zeros((n, MAX_ACTIONS), jnp.bool_)
    ref_logp = ttc.make_ref_logp(agent)
    ref_r = ref_logp(params, b_rs, b_obs, idk, ban)                        # 红参照 = 初始策略
    ref_b = ref_logp(perturb_actor(params, np.random.default_rng(23), 0.2), b_rs, b_obs, idk, ban)
    m_r = np.array([i % 2 == 0 for i in range(n)], np.float32)              # 偶数步 = 红局的行
    m_b = 1.0 - m_r                                                        # 奇数步 = 蓝局的行
    a = ttc.Args()
    a.red_anchor_coef, a.red_anchor_params = 20.0, "x"
    a.blue_anchor_coef, a.blue_anchor_params = 7.0, "y"
    assert ttc.anchor_coefs_of(a) == (20.0, 7.0)
    ts = TrainState.create(apply_fn=agent.apply, params=student, tx=optax.adam(0.0))
    both = [(m_r, ref_r), (m_b, ref_b)]
    _, loss, d = ttc.make_ppo_update(a)(ts, *batch_args(ttc, data, adv, ret, both))
    assert len(d) == 23, len(d)
    cur = ref_logp(student, b_rs, b_obs, idk, ban)
    rows_r, rows_b = row_kl(ref_r, cur), row_kl(ref_b, cur)
    kl_r, hit_r, cnt_r = (float(x) for x in d[17:20])
    kl_b, hit_b, cnt_b = (float(x) for x in d[20:23])
    want_r, want_b = (rows_r * m_r).sum() / m_r.sum(), (rows_b * m_b).sum() / m_b.sum()
    assert abs(kl_r - want_r) < 1e-5 and abs(kl_b - want_b) < 1e-5, (kl_r, want_r, kl_b, want_b)
    assert cnt_r == float(m_r.sum()) and cnt_b == float(m_b.sum())
    assert not (m_r * m_b).any() and float(m_r.sum() + m_b.sum()) == n, "两锚的锚行应不重叠且铺满"
    # 各锚只在**自己的**锚行上平均：若误在整批上平均，读数会掉到约一半
    whole_r = rows_r.mean()
    assert abs(kl_r - whole_r) > 1e-3, "锚行是批的一半，整批均值不应与锚行均值重合（测试失去判别力）"
    # 线性：总 loss = 各分项 + 20·KL_红 + 7·KL_蓝
    want = (float(d[0]) + a.vf_coef * float(d[1]) - a.ent_coef * float(d[2])
            + a.aux_coef * float(d[5]) + a.mask_aux_coef * float(d[6])
            + a.keep_aux_coef * float(d[7]) + a.belief_aux_coef * float(d[8])
            + a.gate_aux_coef * float(d[10]) + a.teacher_bc_coef * float(d[12])
            + 20.0 * kl_r + 7.0 * kl_b)
    assert abs(float(loss) - want) < 1e-4, (float(loss), want)
    # 加蓝锚不改变红锚那三项（诊断只依赖当前参数与各自的掩码/参照）
    a1 = ttc.Args()
    a1.red_anchor_coef, a1.red_anchor_params = 20.0, "x"
    _, loss1, d1 = ttc.make_ppo_update(a1)(ts, *batch_args(ttc, data, adv, ret, [(m_r, ref_r)]))
    assert len(d1) == 20 and [float(x) for x in d1[17:20]] == [kl_r, hit_r, cnt_r]
    assert abs(float(loss1) - (want - 7.0 * kl_b)) < 1e-4, "去掉蓝锚后 loss 应恰好多出 −7·KL_蓝"
    # 只开蓝锚：元组只有蓝的 3 项，系数只乘蓝的
    a2 = ttc.Args()
    a2.blue_anchor_coef, a2.blue_anchor_params = 7.0, "y"
    assert ttc.anchor_coefs_of(a2) == (7.0,)
    _, loss2, d2 = ttc.make_ppo_update(a2)(ts, *batch_args(ttc, data, adv, ret, [(m_b, ref_b)]))
    assert len(d2) == 20 and abs(float(d2[17]) - kl_b) < 1e-6
    assert abs(float(loss2) - (want - 20.0 * kl_r)) < 1e-4
    print(f"[9] 双锚 OK: 红锚行 {int(cnt_r)}/{n} KL {kl_r:.6f}（整批均值 {whole_r:.6f}，不同）| "
          f"蓝锚行 {int(cnt_b)}/{n} KL {kl_b:.6f} | 诊断 {len(d)} 项 = 17+3×2 | loss {float(loss):.6f} "
          f"= Σ分项 + 20×{kl_r:.4f} + 7×{kl_b:.4f} | 加蓝锚不改红锚三项")


def test_anchor_batch_and_validation():
    agent, params, data = themed_rollout()
    student = perturb_actor(params, np.random.default_rng(29), 0.1)
    learner = np.asarray([bool(x) for x in data["learner"]])
    n = int(learner.sum())
    assert len(data["actions"]) == 10 and len(data["id_keep"]) == 10, "id_keep 是逐步的（10 步）"
    b_obs = ttc.stack_obs([o for o, m in zip(data["obs"], learner) if m])
    b_rs = ttc.stack_rstates([r for r, m in zip(data["rstates"], learner) if m])
    idk, ban = jnp.asarray(data["id_keep"][learner]), jnp.zeros((n, MAX_ACTIONS), jnp.bool_)   # 同过滤 → 7 行
    assert idk.shape[0] == n == 7
    ref_logp = ttc.make_ref_logp(agent)
    args = ttc.Args()
    args.red_anchor_coef, args.blue_anchor_coef = 20.0, 20.0
    # 学习者行（剪枝步 {2,5,6} 不入批）所在局：红 红 | 绿 绿 | 蓝 蓝 蓝 —— 红参照 = 当前策略，蓝参照 = 扰动策略
    masks, refs, pre = ttc.anchor_batch(
        {"red": params, "blue": student}, args, [data], ref_logp, params, b_rs, b_obs, idk, ban)
    want_r = [t == "red" for t, l in zip([str(x) for x in data["model_theme"]], learner) if l]
    want_b = [t == "blue" for t, l in zip([str(x) for x in data["model_theme"]], learner) if l]
    assert want_r == [1, 1, 0, 0, 0, 0, 0] and want_b == [0, 0, 0, 0, 1, 1, 1]
    assert [bool(x) for x in np.asarray(masks[0])] == want_r
    assert [bool(x) for x in np.asarray(masks[1])] == want_b
    assert not (np.asarray(masks[0]) * np.asarray(masks[1])).any(), "红、蓝锚行不应重叠"
    assert b_obs["cards_"].shape[0] == n == len(masks[0]), "掩码长度必须与入批的 obs 行数一致"
    assert len(refs) == 2 and refs[0].shape == (n, MAX_ACTIONS) == refs[1].shape
    assert pre["red"]["rows"] == 2 and pre["blue"]["rows"] == 3
    assert pre["red"]["kl_pre"] == 0.0 and pre["red"]["hit_pre"] == 1.0, "红参照=当前 → 弹簧在原点"
    assert pre["blue"]["kl_pre"] > 0.0 and 0.0 <= pre["blue"]["hit_pre"] <= 1.0
    # 只开蓝：元组只有蓝那一份，红的读数归零
    m1, r1, pre1 = ttc.anchor_batch(
        {"red": None, "blue": student}, args, [data], ref_logp, params, b_rs, b_obs, idk, ban)
    assert len(m1) == 1 and len(r1) == 1 and pre1["red"] == {"rows": 0, "kl_pre": 0.0, "hit_pre": 0.0}
    assert [bool(x) for x in np.asarray(m1[0])] == want_b and pre1["blue"] == pre["blue"]
    # 全关：两个空元组（ppo_update 不收锚参）
    m0, r0, pre0 = ttc.anchor_batch(
        {"red": None, "blue": None}, args, [data], ref_logp, params, b_rs, b_obs, idk, ban)
    assert m0 == () and r0 == () and all(v == {"rows": 0, "kl_pre": 0.0, "hit_pre": 0.0}
                                         for v in pre0.values())
    # 身份 dropout 关的宿主（id_keep=None）：入批照常（各自过滤后的批），红参照=当前仍恒为 0
    _, _, data_no = themed_rollout(identity_dropout=0.0)
    assert data_no["id_keep"] is None
    l_no = np.asarray([bool(x) for x in data_no["learner"]])
    n_no = int(l_no.sum())
    m_no, _, pre_no = ttc.anchor_batch(
        {"red": params, "blue": student}, args, [data_no], ref_logp, params,
        ttc.stack_rstates([r for r, m in zip(data_no["rstates"], l_no) if m]),
        ttc.stack_obs([o for o, m in zip(data_no["obs"], l_no) if m]),
        None, jnp.zeros((n_no, MAX_ACTIONS), jnp.bool_))
    assert len(m_no) == 2 and all(len(x) == n_no for x in m_no)
    assert pre_no["red"]["rows"] == 2 and pre_no["red"]["kl_pre"] == 0.0 and pre_no["red"]["hit_pre"] == 1.0
    # stats 字段：关闭的族全 0、theme 空串；七键同形
    st = ttc.anchor_stat_default(args, {"red": params, "blue": None})
    keys = ("kl_pre", "hit_pre", "kl", "hit_rate", "rows", "coef", "theme")
    fr = ttc.anchor_stats_fields(st, "red")
    fb = ttc.anchor_stats_fields(st, "blue")
    assert set(fr) == {f"red_anchor_{k}" for k in keys} and set(fb) == {f"blue_anchor_{k}" for k in keys}
    assert fr["red_anchor_theme"] == "red" and fr["red_anchor_coef"] == 20.0 and fr["red_anchor_rows"] == 0
    assert fb["blue_anchor_theme"] == "" and fb["blue_anchor_coef"] == 20.0 and fb["blue_anchor_kl"] == 0.0
    # 参数校验
    v = ttc.Args()
    v.model_theme, v.red_anchor_coef, v.red_anchor_params = "all", 20.0, "x"
    v.blue_anchor_coef, v.blue_anchor_params = 20.0, "y"
    ttc.validate_anchor_args(v)                                       # 红、蓝各锚各的：放行
    v.model_theme = "red,blue"
    ttc.validate_anchor_args(v)
    bad = v.blue_anchor_theme
    v.blue_anchor_theme = "red"
    try:
        ttc.validate_anchor_args(v)
        raise AssertionError("两族锚同一卡组应拒")
    except SystemExit as exc:
        assert "同时被 red_anchor 与 blue_anchor 锚定" in str(exc)
    v.blue_anchor_theme = bad
    v.model_theme = "red,green"
    try:
        ttc.validate_anchor_args(v)
        raise AssertionError("模型侧卡组不含蓝应拒")
    except SystemExit as exc:
        assert "不含锚定卡组 'blue'" in str(exc) and "--blue-anchor-theme" in str(exc)
    w = ttc.Args()
    w.blue_anchor_coef = 1.0
    try:
        ttc.validate_anchor_args(w)
        raise AssertionError("蓝锚缺参照应拒")
    except SystemExit as exc:
        assert "blue_anchor_coef>0 须同时给 --blue-anchor-params" in str(exc)
    w = ttc.Args()
    w.red_anchor_coef = -1.0
    try:
        ttc.validate_anchor_args(w)
        raise AssertionError("负系数应拒")
    except SystemExit as exc:
        assert "red_anchor_coef 须 ≥0" in str(exc)
    print(f"[10] 入批与校验 OK: 学习者 {n} 行 = 红 {pre['red']['rows']} + 绿 2 + 蓝 {pre['blue']['rows']}，"
          f"红蓝锚行不重叠 | 红参照=当前：KL {pre['red']['kl_pre']:.1e} / 一致率 {pre['red']['hit_pre']:.0%}；"
          f"蓝参照=扰动：KL {pre['blue']['kl_pre']:.4f} / 一致率 {pre['blue']['hit_pre']:.0%} | "
          f"只开蓝 / 全关的元组长度 {len(m1)} / {len(m0)} | stats 七键同形 | 校验 4 类拒绝全中")


def test_triple_anchor():
    """[11] 三族（2026-12-13 加绿）：族顺序 red、blue、green 固定，与开了哪些族无关——关着的族不占位，
    ppo_update 的锚项循环按 anchor_coefs_of 的顺序取用，诊断元组 = 17 + 3K。"""
    # — loss 侧：三锚同开（合成掩码按行号三等分；参照三份互不相同的策略）—
    agent, params, data, adv, ret = make_batch()
    n = len(data["actions"])
    student = perturb_actor(params, np.random.default_rng(31), 0.3)
    b_obs, b_rs = ttc.stack_obs(data["obs"]), ttc.stack_rstates(data["rstates"])
    idk, ban = jnp.asarray(data["id_keep"]), jnp.zeros((n, MAX_ACTIONS), jnp.bool_)
    ref_logp = ttc.make_ref_logp(agent)
    refs = [ref_logp(params, b_rs, b_obs, idk, ban),                                     # 红
            ref_logp(perturb_actor(params, np.random.default_rng(23), 0.2), b_rs, b_obs, idk, ban),   # 蓝
            ref_logp(perturb_actor(params, np.random.default_rng(37), 0.15), b_rs, b_obs, idk, ban)]  # 绿
    idx = np.arange(n)
    ms = [np.float32(idx % 3 == k) for k in range(3)]
    assert sum(int(m.sum()) for m in ms) == n
    a = ttc.Args()
    a.red_anchor_coef, a.red_anchor_params = 20.0, "x"
    a.blue_anchor_coef, a.blue_anchor_params = 7.0, "y"
    a.green_anchor_coef, a.green_anchor_params = 3.0, "z"
    assert ttc.anchor_coefs_of(a) == (20.0, 7.0, 3.0), "顺序须为 ANCHOR_FAMILIES：red、blue、green"
    ts = TrainState.create(apply_fn=agent.apply, params=student, tx=optax.adam(0.0))
    _, loss, d = ttc.make_ppo_update(a)(ts, *batch_args(ttc, data, adv, ret, list(zip(ms, refs))))
    assert len(d) == 26, len(d)
    cur = ref_logp(student, b_rs, b_obs, idk, ban)
    rows = [row_kl(r, cur) for r in refs]
    kls, hits, cnts = [], [], []
    for k in range(3):
        kl_k, hit_k, cnt_k = (float(x) for x in d[17 + 3 * k: 20 + 3 * k])
        want_k = (rows[k] * ms[k]).sum() / ms[k].sum()
        assert abs(kl_k - want_k) < 1e-5, (k, kl_k, want_k)        # 各锚只在自己的锚行上平均
        assert cnt_k == float(ms[k].sum())
        kls.append(kl_k), hits.append(hit_k), cnts.append(cnt_k)
    want = (float(d[0]) + a.vf_coef * float(d[1]) - a.ent_coef * float(d[2])
            + a.aux_coef * float(d[5]) + a.mask_aux_coef * float(d[6])
            + a.keep_aux_coef * float(d[7]) + a.belief_aux_coef * float(d[8])
            + a.gate_aux_coef * float(d[10]) + a.teacher_bc_coef * float(d[12])
            + 20.0 * kls[0] + 7.0 * kls[1] + 3.0 * kls[2])
    assert abs(float(loss) - want) < 1e-4, (float(loss), want)
    # 蓝关着：元组里只剩红、绿两份且顺序仍是 red、green（蓝不占位）；三项读数与三锚同开时逐位相同
    a2 = ttc.Args()
    a2.red_anchor_coef, a2.red_anchor_params = 20.0, "x"
    a2.green_anchor_coef, a2.green_anchor_params = 3.0, "z"
    assert ttc.anchor_coefs_of(a2) == (20.0, 3.0)
    _, loss2, d2 = ttc.make_ppo_update(a2)(ts, *batch_args(ttc, data, adv, ret, [(ms[0], refs[0]), (ms[2], refs[2])]))
    assert len(d2) == 23, len(d2)
    assert [float(x) for x in d2[17:20]] == [kls[0], hits[0], cnts[0]]
    assert [float(x) for x in d2[20:23]] == [kls[2], hits[2], cnts[2]]
    assert abs(float(loss2) - (want - 7.0 * kls[1])) < 1e-4, "去掉蓝锚后 loss 应恰好多出 −7·KL_蓝"
    # 只开绿：元组只有绿的 3 项
    a3 = ttc.Args()
    a3.green_anchor_coef, a3.green_anchor_params = 3.0, "z"
    assert ttc.anchor_coefs_of(a3) == (3.0,)
    _, loss3, d3 = ttc.make_ppo_update(a3)(ts, *batch_args(ttc, data, adv, ret, [(ms[2], refs[2])]))
    assert len(d3) == 20 and abs(float(d3[17]) - kls[2]) < 1e-6
    assert abs(float(loss3) - (want - 20.0 * kls[0] - 7.0 * kls[1])) < 1e-4

    # — 训练侧入批：锚行按所在局的模型卡组分（学习者 7 行 = 红 2 / 绿 2 / 蓝 3），红、绿参照 = 当前策略 —
    agent_t, params_t, data_t = themed_rollout()
    learner = np.asarray([bool(x) for x in data_t["learner"]])
    n_t = int(learner.sum())
    b_obs_t = ttc.stack_obs([o for o, m in zip(data_t["obs"], learner) if m])
    b_rs_t = ttc.stack_rstates([r for r, m in zip(data_t["rstates"], learner) if m])
    idk_t = jnp.asarray(data_t["id_keep"][learner])
    ban_t = jnp.zeros((n_t, MAX_ACTIONS), jnp.bool_)
    rl = ttc.make_ref_logp(agent_t)
    args = ttc.Args()
    args.red_anchor_coef = args.blue_anchor_coef = args.green_anchor_coef = 20.0
    masks, mrefs, pre = ttc.anchor_batch(
        {"red": params_t, "blue": perturb_actor(params_t, np.random.default_rng(41), 0.1), "green": params_t},
        args, [data_t], rl, params_t, b_rs_t, b_obs_t, idk_t, ban_t)
    got = [[bool(x) for x in np.asarray(m)] for m in masks]
    assert got == [[1, 1, 0, 0, 0, 0, 0], [0, 0, 0, 0, 1, 1, 1], [0, 0, 1, 1, 0, 0, 0]], got    # 顺序 red、blue、green
    assert len(mrefs) == 3 and all(r.shape == (n_t, MAX_ACTIONS) for r in mrefs)
    assert pre["green"]["rows"] == 2 and pre["green"]["kl_pre"] == 0.0 and pre["green"]["hit_pre"] == 1.0, \
        "绿参照=当前 → 弹簧在原点"
    assert pre["blue"]["kl_pre"] > 0.0
    # stats：绿七键同形；默认全关时三族全 0、顺序 red、blue、green
    keys = ("kl_pre", "hit_pre", "kl", "hit_rate", "rows", "coef", "theme")
    st = ttc.anchor_stat_default(ttc.Args(), {})
    fg = ttc.anchor_stats_fields(st, "green")
    assert list(st) == ["red", "blue", "green"]
    assert set(fg) == {f"green_anchor_{k}" for k in keys}
    assert fg["green_anchor_theme"] == "" and fg["green_anchor_coef"] == 0.0 and fg["green_anchor_rows"] == 0
    assert ttc.load_green_anchor_params(ttc.Args(), {}) is None, "绿族同式：coef=0 应恒 None"
    # 校验：三族各锚各的放行；绿锚到蓝的卡组 → 拒（查重不分先后）；关着的族不参与查重
    v = ttc.Args()
    v.model_theme = "all"
    for fam in ("red", "blue", "green"):
        setattr(v, f"{fam}_anchor_coef", 20.0)
        setattr(v, f"{fam}_anchor_params", fam)
    ttc.validate_anchor_args(v)
    v.green_anchor_theme = "blue"
    try:
        ttc.validate_anchor_args(v)
        raise AssertionError("三族里两族锚同一卡组应拒")
    except SystemExit as exc:
        assert "同时被 blue_anchor 与 green_anchor 锚定" in str(exc)
    v.green_anchor_coef = 0.0
    ttc.validate_anchor_args(v)                                       # 绿关着 → 卡组重复不算
    print(f"[11] 三族 OK: 顺序 red、blue、green | 诊断 {len(d)} 项 = 17+3×3 | "
          f"KL {kls[0]:.4f} / {kls[1]:.4f} / {kls[2]:.4f} 各在自己的锚行上平均 | "
          f"loss = Σ分项 + 20×红 + 7×蓝 + 3×绿 | 蓝关 → 23 项、红绿读数逐位不变；只开绿 → 20 项 | "
          f"入批锚行 红 {pre['red']['rows']} / 蓝 {pre['blue']['rows']} / 绿 {pre['green']['rows']} 不重叠且铺满 | "
          f"绿参照=当前：KL {pre['green']['kl_pre']:.1e} | 校验：绿锚到蓝的卡组拒")


if __name__ == "__main__":
    test_off_is_zero_diff()
    test_anchor_at_reference()
    test_spring_pulls_back()
    test_mask_scope()
    test_rollout_theme()
    test_load_validation()
    test_loss_linear()
    test_single_red_matches_premark()
    test_dual_matches_pregreen()
    test_dual_anchor()
    test_anchor_batch_and_validation()
    test_triple_anchor()
    print("\n自锚单测（红 + 蓝 + 绿）全部通过 ✔")

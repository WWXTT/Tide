"""
Tide 完整 PPO 训练脚本（TCP batchmode 桥接；旧 stdio 口径 2026-10 起弃用）。

目标：主题自对弈训练（默认 opponent="selfplay"——双方同一策略驱动，obs/reward 按
「当前行动方」视角轮换；卡组口径 2026-09-21 主题卡组迁移：一侧随机用三套主题卡组
之一整组，另一侧 Cards.json 全池随机抽 30 张，随机换座）。
奖励（塑形口径沿革）：λ 经 reset 协议下发（默认 0.005）。势能口径现为 **含手牌**
（2026-11-23 v2 定案 includeHand:true；手牌每张固定 3 费、地牌每块 2 费——A4 2026-11-24
定案值，详见 FieldValueReward 权重表）；更早 2026-09-22 曾「剔除手牌」，该口径已废弃；
λ=0.05 旧口径塑形累计淹没终局 ±1 学成拖局的教训由 λ=0.005 承担抑制；
自对弈 GAE 按 info.toPlay 行动方座次做零和符号修正（对手步价值/奖励反号）。
评估双口径（自对弈模式每次评估都跑两组）：
- 自对弈先手座次胜率：P1 恒先手，偏离 50% 的幅度 = 先后手失衡度量（非棋力）；
- vs 脚本主题卡组模型胜率（模型 Cards 随机 30 vs SimpleAI+AutoMatch 主题整组，座次随机、
  按 info.modelSeat 判）——真实棋力指标，另按 info.theme（red/green/blue）分主题统计；
  best 保存与早停按选择口径（P1 2026-11-25 起=17 格矩阵 Δ 中位数，见下方选择口径注释）。
opponent="simpleai" 可切回「打脚本主题」训练（评估只剩单一口径）。

对手池（2026-11-02 C 期，--opponent-pool，默认 current=旧行为不变）：只改「和谁打」，
不动 obs/奖励/网络/卡表/布局。current=同策略自对弈；themes=三预组整组轮换（协议层
opponent=simpleai+theme，Unity 零改）；checkpoints=历史快照池当对手（对手座次由旧参数
驱动，对手步经 learner 掩码剔除出 PPO 批次）；mixed=按 --pool-weights 加权混合
（默认 0.5/0.25/0.25）。--fsp=FSP 口径（快照池均匀随机旧策略、排除最新）。采样点=
每次 reset()，info.opponentSource 标注。评估扩三主题（--eval-theme，默认空=三主题
各 50 局，分主题胜率必印，早停/best 按选择口径：P1（2026-11-25）起默认 17 格矩阵
Δ 中位数，矩阵无数据回落 6 格/总胜率）。
评估模型侧卡组由 --eval-model-theme 决定（2026-11-21 起**与 --model-theme 解耦**；默认
"all"=三预组都要评一遍 → 6 格标尺全填，绿 bootcamp 这类单主题训练也出 6 格；这类 run 的
红/蓝格 = 未训练 floor，只作参照、不作验收）。
策略：
1. 使用本地 `ppo_losses`（源自 ygo-agent，MIT）的 PPO 损失（jit + 整批前向，rollout 记录 rstate 保证更新期口径一致）
2. 对局跨更新窗口延续（rollout_common），episode 统计真实完结
3. 训练统计每个 update 落盘 stats.jsonl（loss/ep_ret/ep_len/sps，可 tail 实时跟踪）
4. YOLO 风格模型保存：best/（评估刷新纪录时覆盖）+ last/（周期覆盖，退出时也存）

二期 S1 表示层（2026-11-26，docs/二期训练架构_实施计划.md §3；纯 tide_rl/ 改动，不换环境、
LAYOUT_VERSION 保持 21）在本脚本里的三处接线：
- 辅助头（S1-4）：loss += aux_coef·MSE(aux, [剩余步数/512, timeout])，标签由 rollout_common 按局回填；
  不进 reward、不改最优策略。stats.jsonl 增 aux_loss / aux_labeled_frac。
- 动作预测辅助头（S3，v23 2026-11-29）：loss += mask_aux_coef·masked BCE(mask_logits, 手牌下一步是否可用)，
  标签由 rollout_common.mask_aux_labels 按「同座次下一条决策点 + 身份列对齐」构造；不进 reward、
  不改最优策略。stats.jsonl 增 mask_aux_loss / mask_pos_rate / mask_valid_rows / fixable_to_usable。
- 信念头（信念批次 2026-12-04，docs/AI训练_实施规划 §5C）：loss += belief_aux_coef·
  [3 类 CE(下一张对手出牌类别) + 手牌/牌库卡名桶 multi-label BCE]；标签由 C# info.belief
  免费下发（只进 loss，不进 reward/观测）；② 预言取 belief_type argmax（rollout/eval 侧）。
  stats.jsonl 增 belief_aux_loss / belief_type_acc / belief_type_rows / belief_name_rows。
- 身份通路 dropout（S1-2）：rollout 逐步抽掩码并记录，更新期用**同一个**掩码重算
  （ratio 首个 epoch 精确为 1）；--identity-dropout 0 可关（TIDE_TRAIN_OVERRIDE 同样可改）。
- --init-params（S1-5）：由严格结构匹配改为形状匹配合并，启动时打印 loaded/fresh 清单。
三路权重 α（S1-2）每个 update 读出一次写进 stats.jsonl 的 alpha 字段。

GAE λ 可配置化（S3-5，2026-11-26）：--gae-lambda 显式覆盖（优先级 CLI > TIDE_TRAIN_OVERRIDE >
默认），默认 **0.98**（用户定：直接 0.98，不再跑 0.95/0.98 两臂；0.95 仅作回退/历史对照）；须
0<λ<1。启动横幅 / config.json / stats.jsonl（gae_lambda 字段，每行）三口同值——有效窗口
1/(1-γλ)=50 步 ≥ 绿链「首献→施放归根」折叠后 22，判读见计划 §5。

红自锚（2026-12-11，--red-anchor-params / --red-anchor-coef / --red-anchor-theme，默认关）：
loss += red_anchor_coef·KL(π_ref‖π_θ)，只在「模型执锚定卡组的学习者步」上计；参照 = 冻结的
RL 策略自身（如红 50k best），用 rollout 的真实 incoming rstate / 身份 dropout 乘子 / key 行禁
矩阵每 update 算一次。动机：混训里把红锚到**脚本**（离线 BC）会把 RL 红策略拉回脚本
（红镜像 64.6%→20.8%），而红专项的优势恰是「偏离脚本」的选择。stats.jsonl 增
red_anchor_kl_pre / red_anchor_hit_pre（更新前漂移）/ red_anchor_kl / red_anchor_hit_rate /
red_anchor_rows / red_anchor_coef / red_anchor_theme。

蓝自锚（2026-12-12，--blue-anchor-params / --blue-anchor-coef / --blue-anchor-theme，默认关）：
与红同一套机制，红、蓝可同时开（各一份参照、各一个系数，锚行按所在局的模型卡组分开，互不重叠）。
红、蓝两族参数同式（校验 validate_anchor_args、载入 _load_anchor_ref、入批 anchor_batch、
loss 里的锚项循环），stats.jsonl 的 blue_anchor_* 七键与 red_anchor_* 同形。蓝的参照来源与红不同：
红锚到 RL 策略自身，蓝没有 RL 专项，参照 = 从脚本策略造出来的一份策略：脚本蓝局 → 行为克隆
（.ztmp/blue_bc_collect.py → bc_deck_pretrain.py）→ 蓝专精 PPO（run_n0_s2_e2_bluebc_rl25k.cmd）的 best。
纯 BC 那份不够格当参照（配对实战蓝整行 30.7%，脚本蓝自己 45.8%；BC → RL 后 42.8%）。混训仍从 N0
起跑时蓝离参照很远，蓝锚先在 on-policy 状态上把蓝拉到参照、再按住——blue_anchor_kl_pre 由大到小可见。
两个锚都经共享主干起作用：蓝锚的拉力会把红带离原点，红锚只拉回一部分（run n0_s4_e2_redblueanchor25k
seed 47/48：只开红锚时红更新前 KL 均值 0.0025，红蓝同开 0.0157 / 0.0206；红配对整行 44.8% / 60.2%）。
按系数 20 从 N0 起跑，蓝、红都保住了，但绿的 M3 两跑都掉到无锚水平（闸内 0/200、8/200）——不建议直接采用。
实测与读数见 docs/自锚_混训.md（原《蓝自锚_混训_20261212》，2026-12-13 合并，旧文全文在提交 `84f17de5`）。

绿自锚（2026-12-13，--green-anchor-params / --green-anchor-coef / --green-anchor-theme，默认关）：
同机制第三族，用途 = 拉蓝的同时按住绿（两段式实测「先拉蓝再教绿」只把绿教回首跑的四分之一到一半，
见上文档 §9）：从绿最好的权重起步，红、绿都锚在起点自身，只让蓝向参照移动。实测（run
n0_s6_e2_ganchor25k seed 47，系数 20）：红 60.3%、蓝 38.5%（参照 42.8%）、绿闸内 96/200（双锚拉蓝时 0–8/200，
起点 135）——绿不塌，但也没完全按住；原样续跑后蓝到 42.5% 而红掉到 48.3%，多跑是在三套之间挪、不是收敛。
这份 25.6k 的权重按用户 12-13 定案导出为一期结果（上文档 §10、§11）。
族清单 = ANCHOR_FAMILIES
（red、blue、green），掩码 / 参照 / 读数固定按此顺序；stats.jsonl 的 green_anchor_* 七键同形。
ppo_update 的诊断元组 = 前 17 项 + 每个启用的锚 3 项（KL / argmax 一致率 / 锚行数）；单红锚时仍是
20 元组。

运行（推荐临时工程隔离训练，见 make_train_copy.ps1 / start_training_traincopy.ps1）：
  python tide_rl/train_tide_complete.py
  （Unity.exe 自动发现：UNITY_PATH 环境变量 → Hub 扫描匹配工程版本；
    进程常驻跨局复用；启动前只清「孤儿」残留——有别的活训练实例时报错退出、不杀）

重要约束：TCP 桥接一个 Unity 进程一次只跑一场对局 → num_envs 必须为 1。
"""

import os
import time
import json
import statistics
from pathlib import Path
from dataclasses import dataclass
from collections import deque

import numpy as np
import jax
import jax.numpy as jnp
import flax
import optax
from flax.training.train_state import TrainState

# PPO 损失（2026-12-04 本地化：源自 ygo-agent，MIT；训练不再依赖 ygo-agent-main）
from ppo_losses import clipped_surrogate_pg_loss, mse_loss, entropy_loss

from tide_env import TideEnv
from tide_agent import create_tide_agent, TideRNNAgent, merge_params_by_shape
from tide_encoder import pathway_weights
from tide_features import (
    init_rstate, sample_input,
    ACTION_F_TYPE, ACTION_F_TARGET_KIND, ACTION_TYPES, NEW_ACTION_TYPES,
    ACTION_F_NTARGETS, ACTION_F_COST,
    GLOBAL_F_DECISION_CONTEXT, LAYOUT_VERSION, N_NAME_POOL,
)
from rollout_common import (
    rollout_single_env,
    bootstrap_next_value,
    compute_advantages_simple,
    key_mask_schedule,  # v24 P2（2026-12-01）：key 铺地行三段退火表
)
from opponent_pool import (
    CheckpointPool, OpponentSampler, OpponentPoolEnv,
    POOL_MODES, DEFAULT_MIXED_WEIGHTS, THEME_KEYS,
)
from model_pool import MODEL_POOL_MODES

# ---- 判据单源（A2 2026-11-24 回到一期训练目标）：基线表/纪元/判定/选点全部迁至
# phase1_criterion.py（纯标准库，训练/评估/认证三方共用）；本文件 import 转发旧名，
# eval_checkpoint 等调用方不受影响。口径详见该文件头注（认证=每格 Δ≥0+中位数≥+15pp+
# 饱和格不退步；best 选点=17 格 Δ 中位数〔P1 2026-11-25，旧 Wilson 下界被结构性
# 零格钉死见 F1〕；训练内候选门 Δ≥−5pp 只作预警）。----
from phase1_criterion import (  # noqa: F401 —— 再导出旧名（外部脚本引用不变）
    PRESET_SEAT_BASELINES, RED_CELL_BASELINES, SCRIPT_MATRIX_BASELINES, BASELINE_ERA,
    matrix_cell_threshold, cell_threshold, judge, select_value, candidate_gate, training_gate,
)


def parse_eval_themes(spec: str):
    """eval_theme 字符串 → 主题列表。""→三主题全量（red/green/blue 各跑 eval_episodes 局）；
    "red"→单主题；"red,green"→逗号列表。非法主题名在此响亮失败（打到 Unity 才回落随机就晚了）。"""
    themes = [t.strip() for t in (spec or "").split(",") if t.strip()]
    if not themes:
        return list(THEME_KEYS)
    bad = [t for t in themes if t not in THEME_KEYS]
    if bad:
        raise SystemExit(f"[!] eval_theme 含非法主题 {bad}（可选 {list(THEME_KEYS)}，逗号分隔；空=三主题）")
    return themes


def eval_model_themes(args):
    """评估局模型侧卡组列表（2026-11-21 起与训练口径解耦）。

    - `args.eval_model_theme == "all"`（默认）→ ("red","green","blue")：三预组都评一遍，
      6 格标尺（模型执该套 × 该座位）才会填满；绿 bootcamp（--model-theme green）也用这个，
      此时红/蓝两套是未训练策略，红/蓝格只是 floor 参照，不作验收。
    - 空串 → 回落 args.model_theme（旧行为：单主题训练只评该套，只填两格）。
    - 单个主题名 → 只评该套（调试用）。

    回落顺序：eval_model_theme → model_theme → None（None = 模型侧 Cards 随机 30，旧口径）。
    """
    emt = (getattr(args, "eval_model_theme", "") or "").strip()
    if emt == "all":
        return ("red", "green", "blue")
    return ((emt or getattr(args, "model_theme", "") or "") or None,)


def action_usage_stats(rollout_data):
    """v2 动作类型使用统计（「学会了没有」的可观测信号，进 stats.jsonl）。

    rollout 记录的 obs 是**行动前**观测（actions_ 为 C# 原始特征、未过编码器归一化），
    故可按下标直读所选动作行的 type/targetKind，global_[47] 即该步决策上下文。
    v19 绿套补盲（2026-11-20；**A6 2026-11-24 口径更新**）：同趟追加绿专项信号——
      sacrifice_rows = 牺牲拾取行（type=HeroSkill 且 [10]==-1——A6 起牺牲/蛰伏=可变数量计划，
      拾取步行 [10]=-1、每行恰 1 个牺牲目标；提交行 [10]=0 不计。旧「[10]nTargets>0」
      随 prefix-k 组合行退役废弃）；
      any_gain      = 牺牲目标数合计（=拾取行数——SacrificeHandler 逐目标 +1 Any 的代理量；
                      蛰伏地牌层兑现不走动作行，此值为下界）；
      big_plays     = 大哥出牌行（PlayCard/RespondPlay 且 [5]actionCost>=12——绿 T5 阿格洛斯
                      推导费 14，与沃土 6/归根 8 清晰分档）。
    返回 (type_counts, new_type_frac, targeted_frac, response_step_frac, green_stats dict)。
    """
    type_counts = {}
    n = new_type = targeted = response_steps = 0
    sacrifice_rows = any_gain = big_plays = 0
    for data in rollout_data:
        obs_list = data["obs"]
        actions = data["actions"]
        # 对手池（2026-11-02 C 期）：快照对手座次的动作不计入「学会了没有」——那是旧策略的行为
        learner = data.get("learner")
        pairs = zip(obs_list, actions) if learner is None else (
            (o, a) for o, a, m in zip(obs_list, actions, learner) if m)
        for obs, act in pairs:
            n += 1
            row = obs["actions_"][act]
            t = int(row[ACTION_F_TYPE])
            name = ACTION_TYPES.get(t, f"type{t}")
            type_counts[name] = type_counts.get(name, 0) + 1
            if t in NEW_ACTION_TYPES:
                new_type += 1
            if int(row[ACTION_F_TARGET_KIND]) == 1:
                targeted += 1
            if int(obs["global_"][GLOBAL_F_DECISION_CONTEXT]) == 1:
                response_steps += 1
            # 绿专项（A6 2026-11-24）：牺牲拾取行 = HeroSkill 且 [10]==-1（可变数量计划拾取步，
            # 每行恰 1 个牺牲目标；提交行 [10]=0 不计）；any_gain 代理量=拾取行数
            if t == 5 and int(row[ACTION_F_NTARGETS]) == -1:
                sacrifice_rows += 1
                any_gain += 1
            # 绿专项：大哥出牌（阿格洛斯 14 费档——actionCost>=12 与中费曲线分档）
            if t in (0, 8) and float(row[ACTION_F_COST]) >= 12.0:
                big_plays += 1
    green = {
        "sacrifice_rows": sacrifice_rows,
        "sacrifice_frac": sacrifice_rows / n if n else 0.0,
        "any_gain": any_gain,
        "big_plays": big_plays,
        "big_play_frac": big_plays / n if n else 0.0,
    }
    if n == 0:
        return {}, 0.0, 0.0, 0.0, green
    return type_counts, new_type / n, targeted / n, response_steps / n, green


def stack_obs(obs_list):
    """N 个 obs dict → 整批 (N, ...)；None 叶子（h_actions_）保持 None。"""
    batched = {}
    for k, first in obs_list[0].items():
        batched[k] = None if first is None else np.stack([np.asarray(o[k]) for o in obs_list])
    return batched


def stack_rstates(rstates):
    """N 个 (1, D) rstate → (N, D)；LSTM 元素组按叶堆叠。"""
    return jax.tree.map(lambda *leaves: np.stack(leaves).reshape(len(leaves), -1), *rstates)


def _seat_of(info):
    """reset/step 响应 info 里的行动方座次（info.toPlay，0/1）；缺失/非法返回 None。"""
    to_play = (info or {}).get("toPlay")
    return int(to_play) if isinstance(to_play, int) and to_play >= 0 else None


def make_ppo_update(args, red_bc=None):
    """PPO 更新步工厂（jit + 整批前向，N 个样本一次算，替代旧版逐样本 eager 前向——那是单
    update 数分钟的瓶颈）。rollout 已记录每步 incoming rstate，更新期用同一 rstate 重算
    logprob/value，与采样口径一致（ratio 初始为 1）。提成模块级（二期 S1）是为了不连 Unity
    也能用合成批单测这条更新链路。

    返回 ppo_update(ts, b_obs, b_rstates, b_actions, b_old_logprobs, b_advantages, b_returns,
                    b_aux_labels, b_aux_mask, b_mask_target, b_mask_valid, b_id_keep,
                    b_keep_target, b_keep_valid, b_key_row_ban,
                    b_belief_type_target, b_belief_type_valid,
                    b_belief_hand_target, b_belief_deck_target, b_belief_name_valid,
                    b_gate_label, b_gate_mask, b_teacher_row,
                    b_anchor, b_ref_logp)
                   → (ts, loss, 诊断 17+3K 元组，K = 启用中的自锚数)
      b_aux_labels (N,3) / b_aux_mask (N,)：辅助头标签与有效性（rollout_common 按局回填；
      三维=[剩余步数/512, timeout, 到达链目标态]——S3-3 2026-11-26 扩第三维，旧 2 维
      checkpoint 热启动时 aux 头经 merge_params_by_shape 落 fresh）
      b_mask_target / b_mask_valid (N, MAX_CARDS)：动作预测 S3 标签（2026-11-29）——每手牌
      「同座次下一条决策点是否可用」与有效性（rollout_common.mask_aux_labels 构造；离手/无下一步=0）
      b_id_keep (N, MAX_CARDS, N_ID_SLOTS) 或 None：该批样本采样时用的身份 dropout 乘子
      ——必须与 rollout 记录的同一个（ratio 首个 epoch 精确为 1），None = 关闭 dropout
      b_keep_target / b_keep_valid (N, MAX_CARDS)：keep-set 头标签（v24 P2 2026-12-01）——
      info.keepLabels（C# GreenPlan.BuildKeepSet 单源，与 obs 同停靠点对齐）；缺失步全零不计
      b_key_row_ban (N, MAX_ACTIONS) bool：key 铺地行退火禁矩阵（v24 P2）——采样时已把
      被禁行 logits 压 -1e9，更新期 logprob 重算必须同口径（否则 ratio 有偏）；全 False=关
      b_belief_type_target/valid (N,)：对手下一张出牌类别（0..2）与有效性（信念批次 2026-12-04）
      b_belief_hand_target/b_belief_deck_target (N, N_NAME_POOL)：对手隐藏手牌/牌库卡名桶 multi-label
      b_belief_name_valid (N,)：名字标签有效性（老协议/窗口末=0，不计 loss）
      b_teacher_row (N,) int32：单步教师 CE 标签（P2 2026-12-07 建；2026-12-10 标签源换成 M3 段）——info.teacherRow
      （C# GreenStepTeacher.TryNextM3 的 M3 setup 链下一步行下标；-1=无教师，该步 CE 不计）
      red_bc（2026-12-11，红族离线 BC 辅助）：预载的脚本红局分片 dict（cards/global/actions/
      mask/target/h_actions），非 None 时每个更新额外算一个 BC 批的策略头 CE，与绿 M3 教师 CE
      同 loss 一起生效；红/绿/蓝混训靠它保住红族的通用场面处理。
      b_anchor tuple[K] of (N,) float32 / b_ref_logp tuple[K] of (N, MAX_ACTIONS) float32：自锚
        （2026-12-11 红单锚；2026-12-12 扩成按启用顺序各一份，红、蓝可同开；2026-12-13 加绿族）。第 k 份对应
        anchor_coefs_of(args) 的第 k 个锚（顺序 ANCHOR_FAMILIES = red、blue、green，coef>0 才在列）：
        b_anchor[k]=1 的行是「模型执该锚锚定卡组（args.<族>_anchor_theme，默认同族）的学习者步」；
        b_ref_logp[k] = 该锚的冻结参照策略（args.<族>_anchor_params）在**同一份 incoming rstate、
        身份 dropout 乘子、key 行禁矩阵**上的对数概率（调用方每 update 用 make_ref_logp 算一次——
        参照冻结，epoch 间不变；不进梯度）。各锚在自己的锚行上计前向 KL(π_ref ‖ π_θ) 并按自己的
        锚行数平均，乘各自的系数进 loss。红锚把红策略拉回**它自己的 RL 最优**——动机：脚本 BC
        是把红策略往脚本拉（混训 run 实测红镜像 64.6%→20.8%，红专项的中后期偏离脚本选择被抹掉），
        而红专项的优势恰恰来自那些偏离，所以红锚的对象是 RL 策略自身，不是脚本。蓝没有 RL 专项，
        蓝锚的参照是从脚本蓝造的策略（脚本蓝局 → 行为克隆 → 蓝专精 RL；蓝整行原本无参照可依）。
        绿族（2026-12-13）的用途是「拉蓝的同时按住绿」：参照 = 一份绿够好的混训权重，与红锚同指起点
        （动机见 ANCHOR_FAMILIES 注释）。
        参照的非法行（log-prob≈−1e9）不计（两侧合法集同源）。K=0（所有族系数都 ≤0）时整项不进
        loss（loss 表达式与加自锚之前逐字相同）；只开红锚时循环体与加蓝锚之前的单锚实现同式。
      诊断元组 = (pg_loss, v_loss, entropy, approx_kl, clipfrac, aux_loss, mask_loss,
                keep_loss, belief_loss, belief_type_acc, gate_loss, gate_acc,
                teacher_loss, teacher_hit, teacher_rows, red_bc_loss, red_bc_hit,
                锚0 KL, 锚0 一致率, 锚0 行数, …, 锚K-1 KL, 锚K-1 一致率, 锚K-1 行数)
      各锚三项 = 锚行上的 KL / argmax 与参照的一致率 / 锚行数（与 train 侧 anchor_batch 同序）。
    """

    # 自锚是否进 loss：Python 级静态开关——所有族都关时 loss_fn 里根本不出现该项，
    # 编译出的计算与加自锚之前逐字相同（默认口径零行为差）。启用的锚按 ANCHOR_FAMILIES 固定顺序各一份系数。
    anchor_coefs = anchor_coefs_of(args)

    @jax.jit
    def ppo_update(ts, b_obs, b_rstates, b_actions, b_old_logprobs, b_advantages, b_returns,
                   b_aux_labels, b_aux_mask, b_mask_target, b_mask_valid, b_id_keep,
                   b_keep_target, b_keep_valid, b_key_row_ban,
                   b_belief_type_target, b_belief_type_valid,
                   b_belief_hand_target, b_belief_deck_target, b_belief_name_valid,
                   b_gate_label, b_gate_mask, b_teacher_row, b_anchor, b_ref_logp):
        def loss_fn(params):
            (_, logits, values, aux_pred, mask_logits, keep_logits,
             belief_type_logits, belief_hand_logits, belief_deck_logits,
             gate_logits) = ts.apply_fn(
                params, b_rstates, b_obs, id_keep=b_id_keep,
                method=TideRNNAgent.forward_with_mask)
            # v24 P2：key 铺地行退火禁令——与采样侧同一份禁矩阵（rollout 记录入批），
            # 压 -1e9 后再 softmax，保证 ratio 口径一致。
            logits = jnp.where(b_key_row_ban, -1e9, logits)
            logp_all = jax.nn.log_softmax(logits)
            logp_a = logp_all[jnp.arange(b_actions.shape[0]), b_actions]
            logratio = logp_a - b_old_logprobs
            ratios = jnp.exp(logratio)
            pg_loss = clipped_surrogate_pg_loss(ratios, b_advantages, args.clip_coef,
                                                dual_clip_coef=args.dual_clip_coef).mean()
            # 价值损失单样本封顶（ygo 口径的 cap，非 PPO value-clip）
            v_loss = jnp.minimum(mse_loss(b_returns, values), args.vloss_clip).mean()
            entropy = entropy_loss(logits).mean()
            # 辅助头损失（二期 S1-4）：两项输出的 MSE 之和，只在标签有效的样本上平均——
            # 标签要等所属局完结才有，窗口末未完结局的步 aux_mask=0（不计）；全无效时为 0
            # （分母护栏，梯度也是 0，不出 NaN）
            aux_sq_err = (aux_pred - b_aux_labels) ** 2                    # (N, 3)
            aux_loss = (aux_sq_err.sum(axis=-1) * b_aux_mask).sum() / jnp.maximum(b_aux_mask.sum(), 1.0)
            # 动作预测辅助头（v23 2026-11-29）：每卡槽「下一步是否可用」的 masked BCE。
            # 手写 BCE-with-logits（max(x,0) − x·y + log1p(exp(−|x|))）避免额外依赖；
            # 无效槽（非手牌/已离手/窗口末无下一步）不计，全无效时分母护栏 → 0、梯度 0。
            mask_bce = (jnp.maximum(mask_logits, 0.0) - mask_logits * b_mask_target
                        + jnp.log1p(jnp.exp(-jnp.abs(mask_logits))))
            mask_loss = (mask_bce * b_mask_valid).sum() / jnp.maximum(b_mask_valid.sum(), 1.0)
            # keep-set 辅助头（v24 P2 2026-12-01）：每手牌槽「是否属 keep 集」的 masked BCE
            #（标签源 C# GreenPlan.BuildKeepSet，经 info.keepLabels；-1=无效位）。与 mask 头
            # 同式同护栏；只进 loss（keep_aux_coef），不进 reward、不改最优策略。
            keep_bce = (jnp.maximum(keep_logits, 0.0) - keep_logits * b_keep_target
                        + jnp.log1p(jnp.exp(-jnp.abs(keep_logits))))
            keep_loss = (keep_bce * b_keep_valid).sum() / jnp.maximum(b_keep_valid.sum(), 1.0)
            # 信念头（信念批次 2026-12-04 隐藏信息闭环）：只进 loss，不进 reward/观测。
            # type=3 类 CE（对手下一张打出的类别）；hand/deck=卡名桶 multi-label BCE。
            # 各按有效样本归一；全无效（老协议/窗口）→ 0、梯度 0。
            type_logp = jax.nn.log_softmax(belief_type_logits)
            type_ce = -jnp.take_along_axis(
                type_logp, b_belief_type_target[:, None], axis=1)[:, 0]
            type_loss = ((type_ce * b_belief_type_valid).sum()
                         / jnp.maximum(b_belief_type_valid.sum(), 1.0))
            hand_bce = (jnp.maximum(belief_hand_logits, 0.0)
                        - belief_hand_logits * b_belief_hand_target
                        + jnp.log1p(jnp.exp(-jnp.abs(belief_hand_logits))))
            deck_bce = (jnp.maximum(belief_deck_logits, 0.0)
                        - belief_deck_logits * b_belief_deck_target
                        + jnp.log1p(jnp.exp(-jnp.abs(belief_deck_logits))))
            name_bce = (hand_bce + deck_bce) / (2.0 * jnp.asarray(b_belief_hand_target.shape[1], jnp.float32))
            name_loss = ((name_bce.sum(axis=-1) * b_belief_name_valid).sum()
                         / jnp.maximum(b_belief_name_valid.sum(), 1.0))
            belief_loss = type_loss + name_loss
            belief_type_acc = (((jnp.argmax(belief_type_logits, axis=-1)
                                == b_belief_type_target).astype(jnp.float32)
                               * b_belief_type_valid).sum()
                              / jnp.maximum(b_belief_type_valid.sum(), 1.0))
            # 判别闸辅助 BCE（2026-12-07，备用）：两列 [M1 可开, M2 可开]，只在闸步（gate_mask=1）
            # 计 loss；pos_weight 按类给（args.gate_pos_weight_m1/m2），压类别不平衡。
            gate_bce = (jnp.maximum(gate_logits, 0.0) - gate_logits * b_gate_label
                        + jnp.log1p(jnp.exp(-jnp.abs(gate_logits))))
            gate_pw = jnp.asarray([args.gate_pos_weight_m1, args.gate_pos_weight_m2],
                                  dtype=jnp.float32)[None, :]
            gate_w = 1.0 + (gate_pw - 1.0) * b_gate_label
            gate_loss = ((gate_bce * gate_w * b_gate_mask).sum()
                         / jnp.maximum(b_gate_mask.sum(), 1.0))
            gate_correct = (((gate_logits > 0.0) == (b_gate_label > 0.5))
                            .astype(jnp.float32) * b_gate_mask)
            gate_acc = gate_correct.sum() / jnp.maximum(b_gate_mask.sum(), 1.0)
            # 单步教师 CE（P2 2026-12-07 建，计划 §3.2；2026-12-10 标签源 = M3 setup 链下一步）：
            # teacherRow≥0 的步对动作 logits 的多类 CE；-1 的步 mask=0 不计（分母护栏 → 0、梯度 0）。
            # logits 已 key-row-ban（教师行不是逐张 key 铺地行，不在 ban 里——ban 只烧 key 铺地行）。
            t_mask = (b_teacher_row >= 0).astype(jnp.float32)
            t_idx = jnp.maximum(b_teacher_row, 0)
            teacher_ce = -logp_all[jnp.arange(b_actions.shape[0]), t_idx]
            teacher_loss = (teacher_ce * t_mask).sum() / jnp.maximum(t_mask.sum(), 1.0)
            # 诊断（不进梯度）：教师行 argmax 命中率（CE 降但命中率不升 → 查行标签/教师线）
            teacher_hit = (((jnp.argmax(logits, axis=-1) == t_idx).astype(jnp.float32)
                            * t_mask).sum() / jnp.maximum(t_mask.sum(), 1.0))
            # 2026-12-11 红族离线 BC 辅助：脚本红局 (obs, chosen_row) 分片预载成 red_bc，
            # 每个更新对这批算策略头 CE（h_actions 用零，与离线 BC 训练口径一致；id_keep 不传）。
            # 与上面的绿 M3 教师 CE 同 loss 一起生效——红/绿/蓝混训不拆辅助教学。
            if red_bc is not None:
                bc_obs = {"cards_": red_bc["cards"], "global_": red_bc["global"],
                          "actions_": red_bc["actions"], "h_actions_": red_bc["h_actions"]}
                (_, bc_logits, *_) = ts.apply_fn(
                    params, init_rstate(args.rnn_type), bc_obs,
                    method=TideRNNAgent.forward_with_mask)
                bc_logits = jnp.where(red_bc["mask"] > 0.5, bc_logits, -1e9)
                bc_logp = jax.nn.log_softmax(bc_logits, axis=-1)
                bc_ce = -jnp.take_along_axis(
                    bc_logp, red_bc["target"][:, None], axis=-1)[:, 0]
                red_bc_loss = bc_ce.mean()
                red_bc_hit = (jnp.argmax(bc_logits, axis=-1) == red_bc["target"]).mean()
            else:
                red_bc_loss = jnp.asarray(0.0, dtype=jnp.float32)
                red_bc_hit = jnp.asarray(0.0, dtype=jnp.float32)
            loss = (pg_loss + args.vf_coef * v_loss - args.ent_coef * entropy
                    + args.aux_coef * aux_loss + args.mask_aux_coef * mask_loss
                    + args.keep_aux_coef * keep_loss
                    + args.belief_aux_coef * belief_loss
                    + args.gate_aux_coef * gate_loss
                    + args.teacher_bc_coef * teacher_loss
                    + (args.red_bc_coef * red_bc_loss if red_bc is not None else 0.0))
            # 自锚（2026-12-11 红单锚；2026-12-12 扩成红、蓝各一份）：锚行上的前向 KL(π_ref ‖ π_θ)。
            # 对 logits 的梯度 = π_θ − π_ref，策略与参照重合时恰为 0——是「偏离了才往回拉」的弹簧，
            # 不像 CE-to-argmax 那样一味把参照 argmax 的概率推向 1（那会改掉参照自身的犹豫度）。
            # 参照的非法行不计。各锚只在自己的锚行上平均、乘自己的系数；循环按 Python 级展开
            # （anchor_coefs 是工厂期定下的元组），K=0 时本段为空。
            anchor_diag = []
            for _k in range(len(anchor_coefs)):
                a_mask, a_ref = b_anchor[_k], b_ref_logp[_k]
                a_legal = a_ref > -1e8
                a_kl_rows = jnp.where(
                    a_legal, jnp.exp(a_ref) * (a_ref - logp_all), 0.0
                ).sum(axis=-1)                                              # (N,)
                a_cnt = a_mask.sum()
                a_kl = (a_kl_rows * a_mask).sum() / jnp.maximum(a_cnt, 1.0)
                # 诊断（不进梯度）：锚行上当前 argmax 与参照 argmax 的一致率
                a_hit = (((jnp.argmax(logits, axis=-1)
                           == jnp.argmax(a_ref, axis=-1)).astype(jnp.float32)
                          * a_mask).sum() / jnp.maximum(a_cnt, 1.0))
                loss = loss + anchor_coefs[_k] * a_kl
                anchor_diag += [a_kl, a_hit, a_cnt]
            # 诊断量（不进梯度）：k3 KL 估计（恒非负）与 clip 触发率——epoch≥2 才有意义
            approx_kl = ((ratios - 1.0) - logratio).mean()
            clipfrac = (jnp.abs(ratios - 1.0) > args.clip_coef).mean()
            return loss, (pg_loss, v_loss, entropy, approx_kl, clipfrac, aux_loss, mask_loss,
                          keep_loss, belief_loss, belief_type_acc, gate_loss, gate_acc,
                          teacher_loss, teacher_hit, t_mask.sum(),
                          red_bc_loss, red_bc_hit, *anchor_diag)

        (loss, diag), grads = jax.value_and_grad(loss_fn, has_aux=True)(ts.params)
        ts = ts.apply_gradients(grads=grads)
        return ts, loss, diag

    return ppo_update


def load_red_bc_samples(args):
    """2026-12-11：预载脚本红局 BC 分片 → red_bc dict（供 make_ppo_update 的离线 CE）。
    过滤 chosen 合法步；随机取 red_bc_samples 条；h_actions 零（与离线 BC 训练口径一致）。"""
    if not args.red_bc_dir or args.red_bc_coef <= 0.0:
        return None
    from distill_student import parse_bc_bin
    from tide_features import MAX_ACTIONS, N_ACTION_FEATURES, H_ACTIONS_SHAPE
    recs = []
    for f in sorted(Path(args.red_bc_dir).glob("bc_*.bin")):
        for rec in parse_bc_bin(f):
            n = int(rec["n_actions"])
            ch = int(rec["chosen"])
            if ch < 0 or ch >= n or n <= 0:
                continue
            recs.append(rec)
    if not recs:
        print(f"[red-bc] 目录 {args.red_bc_dir} 没有可用样本（red_bc_coef={args.red_bc_coef}）", flush=True)
        return None
    rng = np.random.default_rng(args.seed)
    if len(recs) > args.red_bc_samples:
        idx = rng.choice(len(recs), size=args.red_bc_samples, replace=False)
        recs = [recs[i] for i in sorted(idx)]
    cards = np.stack([r["cards"] for r in recs]).astype(np.float32)
    globs = np.stack([r["global"] for r in recs]).astype(np.float32)
    acts = np.zeros((len(recs), MAX_ACTIONS, N_ACTION_FEATURES), dtype=np.float32)
    masks = np.zeros((len(recs), MAX_ACTIONS), dtype=np.float32)
    targets = np.zeros((len(recs),), dtype=np.int32)
    for i, r in enumerate(recs):
        n = int(r["n_actions"])
        acts[i, :n] = r["actions"]
        masks[i, :n] = 1.0
        targets[i] = int(r["chosen"])
    h = np.zeros((len(recs),) + H_ACTIONS_SHAPE, dtype=np.float32)
    print(f"[red-bc] 预载 {len(recs)} 条（from {args.red_bc_dir}，coef={args.red_bc_coef}）", flush=True)
    return {
        "cards": jnp.asarray(cards), "global": jnp.asarray(globs),
        "actions": jnp.asarray(acts), "mask": jnp.asarray(masks),
        "target": jnp.asarray(targets), "h_actions": jnp.asarray(h),
    }


# 自锚卡组族（2026-12-11 红；2026-12-12 加蓝；2026-12-13 加绿）：每族一组参数 <族>_anchor_params / _coef / _theme，
# 掩码、参照与读数固定按此顺序出。系数 >0 才启用。绿族（2026-12-13）的用途 = 拉蓝的同时按住绿：两段式实测
# 「先拉蓝再教绿」只能把绿教回首跑的四分之一到一半（docs/自锚_混训.md §8 两段式；原《蓝自锚_混训_20261212》§9，2026-12-13 合并），所以改成从绿最好的
# 权重起步、红和绿都锚在起点、只拉蓝。绿没有「自身的 RL 最优」可锚时，参照 = 一份绿够好的混训权重。
ANCHOR_FAMILIES = ("red", "blue", "green")


def anchor_coefs_of(args):
    """启用中的自锚系数 → tuple（固定顺序 ANCHOR_FAMILIES；coef>0 才在列）。make_ppo_update 据此在工厂期
    定下锚项循环的长度（Python 级静态值），入批的 b_anchor / b_ref_logp（anchor_batch）与此同序同长。"""
    coefs = [float(getattr(args, f"{fam}_anchor_coef", 0.0) or 0.0) for fam in ANCHOR_FAMILIES]
    return tuple(c for c in coefs if c > 0.0)


def validate_anchor_args(args):
    """自锚参数校验（2026-12-11 红单锚；2026-12-12 两族同式；2026-12-13 加绿族）：命令行合并之后、起跑之前调用。

    每族：系数须 ≥0（0=关）；>0 须给参照路径（存在性与逐叶结构在 _load_anchor_ref 里再校验）；
    锚定卡组须为合法主题，且模型侧卡组要含它（否则没有锚行，锚恒空转——整个 run 白跑错口径，
    在此响亮失败）。不同的族不可锚同一卡组：锚行重叠 = 同一批行重复计 KL，系数含义失效。"""
    mt_spec = str(getattr(args, "model_theme", "") or "")
    model_themes = [t.strip() for t in mt_spec.split(",") if t.strip()]
    seen = {}
    for fam in ANCHOR_FAMILIES:
        coef = float(getattr(args, f"{fam}_anchor_coef", 0.0) or 0.0)
        theme = str(getattr(args, f"{fam}_anchor_theme", fam))
        if coef < 0.0:
            raise SystemExit(f"[!] {fam}_anchor_coef 须 ≥0，得到 {coef}")
        if coef > 0.0 and not getattr(args, f"{fam}_anchor_params", ""):
            raise SystemExit(f"[!] {fam}_anchor_coef>0 须同时给 --{fam}-anchor-params（冻结参照策略）")
        if theme not in THEME_KEYS:
            raise SystemExit(f"[!] {fam}_anchor_theme 须为 {list(THEME_KEYS)}，得到 {theme!r}")
        if coef > 0.0 and mt_spec and mt_spec != "all" and theme not in model_themes:
            raise SystemExit(f"[!] 模型侧卡组 model_theme={mt_spec!r} 不含锚定卡组 "
                             f"{theme!r}——锚恒为空；改 --{fam}-anchor-theme 或 --model-theme")
        if coef > 0.0:
            if theme in seen:
                raise SystemExit(f"[!] 卡组 {theme!r} 同时被 {seen[theme]}_anchor 与 {fam}_anchor 锚定"
                                 "——锚行重叠；同一卡组只留一个锚")
            seen[theme] = fam


def anchor_mask(rollout_data, theme):
    """自锚锚行掩码（2026-12-11 红单锚；2026-12-12 按卡组通用）→ (学习者行数,) bool，与其它批元素
    **同序同过滤**。

    每个窗口的 data["model_theme"]（逐步所在局的模型卡组）先按 data["learner"] 过滤再比较主题——
    窗口内非学习者/被剪枝的步不入批，掩码长度必须等于学习者行数（b_obs/b_actions 的行数），
    否则与批错位（2026-12-11 首次起跑即在此崩：未过滤得 (512,) 对 (444,)）。"""
    return np.concatenate([
        np.asarray(d["model_theme"])[d["learner"]] == theme for d in rollout_data
    ])


def _load_anchor_ref(args, family, like_params):
    """自锚（2026-12-11 红；2026-12-12 扩蓝）：载入某一族的冻结参照策略参数
    （args.<族>_anchor_params = run 目录或 params.msgpack）。

    参照必须与当前网络**逐叶同结构同形状**——自锚是在同一份 (obs, rstate, 身份 dropout 乘子) 上
    比较两份策略的输出分布；任何叶子形状不符（改 channels/rnn_channels、增删头）都会让「锚」
    锚到一棵部分重新初始化的树上，读数无意义，故此处响亮失败（**不做**形状匹配合并）。
    系数 ≤0 → None（=关）；系数 >0 但没给路径 / 路径不存在同样响亮失败。"""
    label = f"{family}_anchor"
    coef = float(getattr(args, f"{label}_coef", 0.0) or 0.0)
    if coef <= 0.0:
        return None
    spec = getattr(args, f"{label}_params")
    if not spec:
        raise SystemExit(f"[!] {label}_coef>0 须同时给 {label}_params"
                         "（冻结参照策略的 params.msgpack 或所在目录）")
    p = Path(spec)
    if p.is_dir():
        p = p / "params.msgpack"
    if not p.exists():
        raise SystemExit(f"[!] {label}_params 不存在：{p}")
    with open(p, "rb") as f:
        ref = flax.serialization.from_bytes(None, f.read())
    ref_leaves, ref_treedef = jax.tree.flatten(ref)
    like_leaves, like_treedef = jax.tree.flatten(like_params)
    same = (ref_treedef == like_treedef and len(ref_leaves) == len(like_leaves)
            and all(a.shape == b.shape and a.dtype == b.dtype
                    for a, b in zip(ref_leaves, like_leaves)))
    if not same:
        raise SystemExit(
            f"[!] {label}_params 与当前网络结构不一致（参照 {len(ref_leaves)} 叶 / 当前 "
            f"{len(like_leaves)} 叶；treedef 相同={ref_treedef == like_treedef}）——自锚要求"
            f"逐叶同形状，拒绝起跑：{p}")
    print(f"[{family}-anchor] 参照策略 {p}（{sum(int(x.size) for x in ref_leaves):,} 参数，逐叶同结构同形状）"
          f" | 锚定卡组 {getattr(args, f'{label}_theme')} | coef {coef}", flush=True)
    return ref


def load_red_anchor_params(args, like_params):
    """红自锚参照（2026-12-11）：见 _load_anchor_ref（family="red"）。"""
    return _load_anchor_ref(args, "red", like_params)


def load_blue_anchor_params(args, like_params):
    """蓝自锚参照（2026-12-12）：见 _load_anchor_ref（family="blue"）。"""
    return _load_anchor_ref(args, "blue", like_params)


def load_green_anchor_params(args, like_params):
    """绿自锚参照（2026-12-13）：见 _load_anchor_ref（family="green"）。"""
    return _load_anchor_ref(args, "green", like_params)


def make_ref_logp(agent):
    """自锚（2026-12-11 红；2026-12-12 扩蓝）：一份策略在整批上的对数概率（jit；只取 logits，不进梯度）。

    口径与采样/更新两侧一致：同一份 incoming rstate、同一份身份 dropout 乘子（id_keep；None=关）、
    模型内合法性 mask 之后再压同一份 key 行禁矩阵（-1e9）。两个用途：
    - 传**参照参数**：参照冻结 → 每 update 只算一次，结果作为常量入批（4 个 epoch 内不变）；
    - 传**当前参数**：得到「本窗口采样时该卡组策略离参照多远」的更新前读数（train 侧
      <族>_anchor_kl_pre / <族>_anchor_hit_pre）。"""
    @jax.jit
    def ref_logp(policy_params, b_rstates, b_obs, b_id_keep, b_key_row_ban):
        _, policy_logits, _ = agent.apply(policy_params, b_rstates, b_obs, id_keep=b_id_keep)
        return jax.nn.log_softmax(jnp.where(b_key_row_ban, -1e9, policy_logits), axis=-1)

    return ref_logp


def anchor_batch(anchor_refs, args, rollout_data, ref_logp, cur_params,
                 b_rstates, b_obs, b_id_keep, b_key_row_ban):
    """训练侧自锚入批（2026-12-11 红单锚；2026-12-12 扩双卡组；2026-12-13 加绿族）→ (b_anchor, b_ref_logp, pre)。

    anchor_refs = {族: 参照参数树 或 None}（train 启动时每族各载一份，_load_anchor_ref；关闭=None）。
    只为**启用中的族**出一份掩码/参照，顺序同 anchor_coefs_of(args)（ANCHOR_FAMILIES 顺序），ppo_update 的
    锚项循环按同序取用：
      b_anchor   tuple[K] of (N,) float32：锚行掩码（anchor_mask：模型执该族锚定卡组的学习者步）
      b_ref_logp tuple[K] of (N, MAX_ACTIONS) float32：该族参照在整批上的对数概率——每 update 算一次，
                 用的是同一份 incoming rstate / 身份 dropout 乘子 / key 行禁矩阵（参照冻结，epoch 间不变）
      pre        {族: dict(rows, kl_pre, hit_pre)}：更新前漂移读数 = 本窗口采样时该卡组策略离参照
                 多远（当前策略的 log-prob 各族共用、只前向一次；关闭的族 rows=0、读数 0）
    掩码与其它批元素同序同过滤（anchor_mask）；无锚启用时返回两个空元组（ppo_update 不收锚参）。"""
    pre = {fam: {"rows": 0, "kl_pre": 0.0, "hit_pre": 0.0} for fam in ANCHOR_FAMILIES}
    masks, refs, cur_logp = [], [], None
    for fam in ANCHOR_FAMILIES:
        ref = anchor_refs.get(fam)
        if ref is None:
            continue
        m_np = anchor_mask(rollout_data, getattr(args, f"{fam}_anchor_theme"))
        m = jnp.array(m_np, dtype=jnp.float32)
        ref_lp = ref_logp(ref, b_rstates, b_obs, b_id_keep, b_key_row_ban)
        if cur_logp is None:
            cur_logp = ref_logp(cur_params, b_rstates, b_obs, b_id_keep, b_key_row_ban)
        rows = int(m_np.sum())
        kl_rows = jnp.where(
            ref_lp > -1e8, jnp.exp(ref_lp) * (ref_lp - cur_logp), 0.0).sum(axis=-1)
        pre[fam] = {
            "rows": rows,
            "kl_pre": float((kl_rows * m).sum() / max(rows, 1)),
            "hit_pre": float(((jnp.argmax(cur_logp, axis=-1) == jnp.argmax(ref_lp, axis=-1))
                              .astype(jnp.float32) * m).sum() / max(rows, 1)),
        }
        masks.append(m)
        refs.append(ref_lp)
    return tuple(masks), tuple(refs), pre


def anchor_stat_default(args, anchor_refs):
    """每个 update 的自锚读数初值：关闭的族全程保持这份全 0（theme 空串、on=False）；
    启用的族在 ppo_update 之后由 anchor_batch 的更新前读数与 loss 侧读数覆盖。"""
    st = {}
    for fam in ANCHOR_FAMILIES:
        on = anchor_refs.get(fam) is not None
        st[fam] = {"on": on, "coef": float(getattr(args, f"{fam}_anchor_coef", 0.0) or 0.0),
                   "theme": (str(getattr(args, f"{fam}_anchor_theme", fam)) if on else ""),
                   "rows": 0, "kl_pre": 0.0, "hit_pre": 0.0, "kl": 0.0, "hit": 0.0}
    return st


def anchor_stats_fields(st, family):
    """stats.jsonl 的 <族>_anchor_* 七键（2026-12-11 红口径原样；2026-12-12 蓝同形）：
    更新前的漂移读数 kl_pre / hit_pre 与「第 4 次 ppo_update 调用前」的 loss 侧读数 kl / hit_rate
    （口径同 [T]/[R]：已走 3 步梯度）；锚行数 / 系数 / 锚定卡组。关闭的族全 0（对照跑可直接对账）。"""
    s = st[family]
    return {
        f"{family}_anchor_kl_pre": round(float(s["kl_pre"]), 5),
        f"{family}_anchor_hit_pre": round(float(s["hit_pre"]), 4),
        f"{family}_anchor_kl": float(s["kl"]),
        f"{family}_anchor_hit_rate": round(float(s["hit"]), 4),
        f"{family}_anchor_rows": int(s["rows"]),
        f"{family}_anchor_coef": s["coef"],
        f"{family}_anchor_theme": s["theme"],
    }


@dataclass
class Args:
    """训练超参。"""
    # v2c（2026-09-30 C 期动作空间）：效果时机+目标选择+响应窗口进动作空间，
    # 旧 checkpoint/fixture/onnx 全作废（动作编码器输入 6→8、global 36→49）。
    exp_name: str = "tide_ppo_selfplay_v2c"
    seed: int = 42
    learning_rate: float = 2.5e-4
    anneal_lr: bool = True  # 学习率线性衰减

    # TCP 桥接一个 Unity 进程一场对局 → 恒为 1（评估复用同一 env）
    num_envs: int = 1
    num_steps: int = 256  # 每次 rollout 步数（对局跨窗口延续）
    # 2026-09-29 起 4 epoch 复用同批样本：此前恒 1，ratio 恒为 1、clip 永不触发，
    # PPO 实际退化为单步归一化优势策略梯度。epoch1 ratio=1，epoch≥2 clip 生效。
    # num_envs=1 无环境轴可切 minibatch，全批 256 样本直接多轮（梯度步很小，够用）。
    update_epochs: int = 4

    # 2026-09-29 对齐 ygo-agent 口径：零和回合制 + 终局 ±1 + 势能塑形（γ=1 下严格
    # 策略不变），γ=1.0 不再对未来终局奖励打折（旧 0.99 无依据地压低长线回报）。
    gamma: float = 1.0
    # GAE λ（S3-5，2026-11-26 用户定）：默认 **0.98** 进主路径——有效信用窗口 1/(1-γλ) 20→50 步，
    # 绿链「首献→施放归根」折叠后跨度 22 ⇒ 0.95 的 20 步结构上覆盖不到（判读分母=22，旧「~10 步」
    # 作废）。用户 2026-11-26 决定「直接 0.98，不再纠结两臂」：旧默认 0.95 仅作 --gae-lambda 回退/
    # 历史对照，不再跑 A/B。λ 只延长信用窗口、不改变「归根是否还在手里」（C11）——漏斗不动不得
    # 据此判 λ 无效。优先级 CLI > TIDE_TRAIN_OVERRIDE > 默认；须 0<λ<1；config/stats/横幅三口同值。
    gae_lambda: float = 0.98
    # PPO 截断系数 ε（ratio ∈ [1−ε, 1+ε]）。2026-12-04 晚验证期可选 0.4（默认为 0.2）：
    # 放宽后「被截掉的样本」重新有梯度 → 单次 update 的有效步长变大；代价是步长方差↑。
    # 判据：approx_kl 稳在 0.01~0.03（>0.05 视为过大）/ clipfrac 下降但 entropy 不塌。
    clip_coef: float = 0.2
    dual_clip_coef: float = 3.0  # JueWu dual-clip（负优势下 ratio 下限）——ygo 默认开
    vloss_clip: float = 1.0      # 价值损失单样本封顶 min(0.5·SE, clip)——ygo 口径，防离群回报拉飞 critic
    ent_coef: float = 0.05  # 熵系数（0.01 时点积 actor 熵 7 个 update 内塌零，已加温度修复后仍提到 0.05 保险）
    vf_coef: float = 0.5
    max_grad_norm: float = 0.5
    use_upgo: bool = True  # UPGO 优势项（ygo 默认开；自对弈座次修正口径下生效，不稳可关掉消融）
    # 二期 S1-4（2026-11-26）：辅助头损失权重——aux = [剩余步数/512, timeout 概率] 的 MSE，
    # 只做辅助任务（不进 reward、不改最优策略）；0 = 关闭辅助头
    aux_coef: float = 0.1
    # 动作预测 S3（v23 2026-11-29，docs/动作预测_实施计划.md §3.1）：mask 辅助头损失权重——
    # 每手牌「同一座次下一步是否可用」的 masked BCE，只做辅助任务（不进 reward、不改最优策略）；
    # 0 = 关闭该项（与 aux_coef 独立配置，便于单变量回滚）
    mask_aux_coef: float = 0.1
    # keep-set 辅助头（v24 P2 2026-12-01，docs/AI训练_P2_改代码单_2026-12.md §2.4）：每手牌
    # 「是否属当前段 keep 集」的 masked BCE——标签源 C# GreenPlan.BuildKeepSet（脚本判据单源，
    # 经 info.keepLabels 下发，免费）；只进 loss，不进 reward、不改最优策略；0 = 关闭
    keep_aux_coef: float = 0.1
    # 信念头（信念批次 2026-12-04 隐藏信息闭环，docs/AI训练_实施规划 §5C）：aux=对手下一张类别 CE +
    # 对手手牌/牌库卡名 multi-label BCE，只做辅助任务（不进 reward、不改最优策略）；0 = 关闭
    belief_aux_coef: float = 0.1
    # 判别闸辅助 BCE 头（2026-12-07，备用）：两列 [M1 可开, M2 可开] 的 masked BCE；
    # 标签由 info.m1KeyReady / m2KeyReady 在闸步下发；pos_weight 按类给（M1 多数类、M2 少数类）；
    # 只进 loss、不进 reward/观测。默认 0 = 关（旧行为零差），做对照跑时再开。
    gate_aux_coef: float = 0.0
    gate_pos_weight_m1: float = 1.0
    gate_pos_weight_m2: float = 1.0
    # 单步教师 CE（P2 2026-12-07，docs/绿预组策略执行.md §4.2；原《绿预组_P2_单步教师_20261207》§3.2，2026-12-13 并入，旧文全文在提交 `84f17de5`；2026-12-10 标签源换成 M3 段）：
    # teacherRow≥0 的步对动作 logits 的多类 CE（教师行=M3 setup 链下一步，C# 开关 TIDE_M3_TEACHER=1）；
    # 只进 loss、不改 reward/观测；0 = 关（零差）。
    # 教师行不在 key-row-ban 里（ban 只烧逐张 key 铺地行；教师的铺地行是 macro 色行、[8]=-1），CE 不受影响。
    teacher_bc_coef: float = 0.0
    # key 铺地行退火三段表（v24 P2，用户拍板 2026-12-01；rollout_common.key_mask_schedule）：
    # step < expand（默认 50k）只禁「烧手里最后一张归根/阿格洛斯」（[8]==2）；expand..until
    # （100k）扩到整个 keep 集（[8]≥1）；until..until+release（50k）按比例随机解禁线性放开；
    # 之后全开（key 保护靠策略自己学）。评估/探针永不 mask。until<=0 = 整项关闭。
    key_mask_expand: int = 50_000
    key_mask_until: int = 100_000
    key_mask_release: int = 50_000
    # 二期 S1-2（2026-11-26）：身份通路训练期 dropout 概率 p——逐身份槽以 p 置 0（保留者 ×1/(1-p)），
    # 逼网络依赖类型/参数通路；评估/导出恒关闭。掩码采样与更新期复用同一个，见 rollout_common。
    # v25（2026-12-04「身份通路去背卡」）：默认 0.1 → 0.5——0.1 时九成身份槽可见，精确内容哈希
    # 基本完整，"背下这张牌"比"理解原子组合"省力；0.5 时整行哈希多数步不完整，模型只能更多
    # 依赖类型/参数/原子集合通路，逼泛化。代价=三预组极限强度略降、需要更多局数
    # （用户 2026-12-04 定案，可最先做）。
    identity_dropout: float = 0.5
    # 二期 S2a（2026-11-26，v22）：目标拾取行模式——macro=多步计划只产选项提交行（默认；
    # 选中后 OpenAndAutoComplete 按共享序一次选满提交）/ step=A6 逐步行（现状口径）/
    # both=并存（仅诊断，摊薄 logits 不进训练）。经 reset 协议 picksMode 下发、回显断言
    picks_mode: str = "macro"

    total_timesteps: int = 2_000_000
    eval_interval: int = 50_000  # 每 5 万步评估
    eval_episodes: int = 288  # 每次评估局数（P1 2026-11-25 50→288：三模型主题 per_combo
    # =288//3=96 → 每格 96 局 σ_Δ≈7pp（旧 48 局/格 σ≈10pp）——「训练内评估每格 ≥96 局」
    # 口径；沿革 2026-09-22 20→50。单模型主题 per_combo=288 → 每格 288 局更稳但时长×2
    # （绿/红/蓝专精 run 的 TIDE_TRAIN_OVERRIDE 已显式钉 48，不受本默认影响；P3 用本默认）。
    # 2026-12-10：评估动作口径（0=采样，旧口径；1=argmax=部署口径）。只影响评估，不影响训练采样。
    eval_argmax: int = 0
    # 2026-12-11：红族离线 BC 辅助（与绿 M3 教师 CE 同一个 loss，一起生效）。红/绿/蓝混训时
    # 用脚本红局的 (obs, chosen_row) 分片做策略头 CE 正则，避免红族像纯红训那样把绿能力冲掉、
    # 也避免绿 M3 课程把红族冲掉；red_bc_dir = ScriptBcRecorder 分片目录（bc_*.bin），
    # red_bc_coef>0 才启用，red_bc_samples = 预载样本数（默认 1024，控显存/耗时）。
    red_bc_dir: str = ""
    red_bc_coef: float = 0.0
    red_bc_samples: int = 1024
    # 自锚（2026-12-11 红；2026-12-12 加蓝；2026-12-13 加绿）：把「模型执锚定卡组的学习者步」的策略锚到一份
    # **冻结的参照策略**（<族>_anchor_params，须与当前网络逐叶同形状；红现用于红 50k best 或起点自身，蓝用于
    # 「脚本蓝 → 行为克隆 → 蓝专精 RL」的 best——纯 BC 的 blue_bc_model 配对实战不够，见模块说明；绿现用于
    # 起点自身 = 「只开红锚那跑」的权重）。loss 项 = <族>_anchor_coef · KL(π_ref ‖ π_θ)，在 rollout 记录的
    # 真实 incoming rstate / 身份 dropout 乘子上算（见 make_ppo_update 的 b_anchor 注释）。
    # 系数 >0 才启用（默认 0=关，旧行为零差）；<族>_anchor_theme = 被锚的模型卡组主题（默认同族）。
    # 三族可同时开（各一份参照、锚行按所在局的模型卡组分开）；不可锚同一卡组。族清单 = ANCHOR_FAMILIES。
    red_anchor_params: str = ""
    red_anchor_coef: float = 0.0
    red_anchor_theme: str = "red"
    blue_anchor_params: str = ""
    blue_anchor_coef: float = 0.0
    blue_anchor_theme: str = "blue"
    green_anchor_params: str = ""
    green_anchor_coef: float = 0.0
    green_anchor_theme: str = "green"
    # 每 2 万步保存（2026-11-18 循环治理 §6：run 1794909970 一次崩溃丢 88k 步 ≈2.6h——
    # 10 万间隔过大；2 万=崩溃损失上限 ~35min，保存开销占比可忽略）
    save_interval: int = 20_000
    log_interval: int = 2_560  # 每 2560 步打印（对齐 update 粒度）

    # Tide 特定
    # v2 1000→2000：响应窗口决策点使每局步数变长（停靠仅在候选>0 时发生，增长有界）
    max_episode_steps: int = 2000  # 单局步数上限（超时判负）
    # 塑形 λ（2026-09-22 起经 reset 协议真正下发到 Unity）。旧口径 λ=0.05 且势能含手牌：
    # 双方各自整局塑形累计 ≈ +3.1 淹没终局 ±1，自对弈收敛到拖局（局长 90→267、
    # 对脚本胜率 0.35→0.1）——λ 现降 10 倍。势能口径 2026-11-23 v2 起改回**含手牌**
    #（includeHand:true；手牌每张固定 3 费/地牌每块 2 费，A4 2026-11-24），「剔除手牌」旧口径已废弃。
    reward_lambda: float = 0.005
    # 动作预测 S4（v23 2026-11-29 晚用户口径，docs/动作预测_实施计划.md §4）：mask 事件奖励 λ——
    # ① 手牌卡本局首次「不可用→可用」 +w；② 从手牌打出/施放 +w（放地不算）；留着不加不减。
    # **有意改策略**（压囤牌、推 tempo），不是势能、不声称 telescoping；0 = 关闭（回滚点）。
    # 初值 0.002；经 reset 协议 maskShapingLambda 下发。
    mask_shaping_lambda: float = 0.002
    # P0（2026-11-29）：链进度势能系数（S3-3 恢复）——绿 T5 阿格洛斯判定跑用 **0.1**；
    # 历史初值 0.02 只占回报 ~2%。0=关（闩位计数照常）。经 reset 协议 chainLambda 下发。
    chain_reward_lambda: float = 0.0
    # K1：时限奖励系数——阿格洛斯真正落地按**全局回合刻度**付款：
    # ≤5（T5 = 先手全局第 5 回合 / 后手全局第 6 回合）全款 / 6 半价 / ≥7 零
    #（款=λ×卡价）。默认 0=关；绿 T5 判定跑用 0.05（≈0.5~0.7 回报，量级 ≲ 终局 ±1）。
    # 经 reset 协议 heroDeadlineLambda 下发。
    hero_deadline_lambda: float = 0.0
    # G2-a（2026-12-02 §5A.3 ①）：绿座位脚本前缀重放上限（0=关）。>0 时经 reset 协议
    # greenPrefix 下发：模型座=绿时，Unity 侧先让脚本打到「Payoff 可完成态」（CanStart 同源）
    # 再交棒模型，最多该值个模型回合；评估/探针恒不带（部署口径=自然起局）。
    green_prefix: int = 0
    # G2-b（2026-12-03）：前缀交棒档——0=整段 Payoff 交模型选（G2-a 口径）；
    # 1=交棒前先跑 Payoff·Setup 的「归根前」段（沃土/精灵/献/精灵减费），模型自己打
    # 归根→重铺→阿格洛斯；2=T4 起手交棒（G2-c）；3=T5 定点交棒（G2-T5）；
    # 4=M1–M3 全代打（2026-12-10）：脚本整线打到阿格洛斯落地后的下一个自己回合才交棒
    # （判据单源 GreenPlan.RouteProxyDrives，与游戏内 RouteProxyAiDriver 同一条；对全部对手主题生效；
    # green_prefix 须 ≥7 才轮不到兜底上限）。仅在 green_prefix>0 时随 reset 下发（缺省 0=旧行为零差）。
    green_prefix_mode: int = 0
    # 混合课程（2026-12-03）：前缀局占比——1.0=每局都带（旧行为）；<1 时每局 reset 掷一次，
    # 未命中按自然起局。用途：纯前缀训练会让入口/前期行为退化（20k 实测 M2 53.9→41.2%），
    # 用比例混入自然局把入口信号留住。
    green_prefix_prob: float = 1.0
    # G2-T5（2026-12-04）：key 掩码过滤（0=不过滤）——训练循环 reset 后检查 info.mGreenKeys，
    # 不满足掩码就换种子重开（配合 green_prefix_mode=3：1=归根在手 / 4=阿格洛斯在池或墓）。
    green_require_keys: int = 0
    # 2026-12-04 深夜（用户口径：先后手是两套操作）：后手（P2）单独一套前置条件位掩码，
    # 0 = 后手不设闸。位定义在 --green-require-keys 的帮助里（含 128/256 先手线、
    # 512/1024 后手线），先手读 green_require_keys、后手读本项。
    green_require_keys_p2: int = 0
    # P0 引导（2026-12-04 §16）：前 N 步训练里绿 T5 窗口收表（早期课程）。
    # 0=关（旧行为零差）；到 N 步自动退火回全表。档位：1=沃土首步 / 2=沃土+铺地+献+归根四段 /
    # 3=只教 M1/M2 / 4=M3 完整档（2026-12-10：按 M3 单步教师的「下一步」收表，四段 + 尾段；
    # 教师无步就不收表——与 --teacher-bc-coef 的标签源同一个状态机 GreenStepTeacher.TryNextM3）/
    # 5=M2+M3 完整档（2026-12-10：刻度 3 按 TryNextRow 的 M2 段收表、刻度 ≥5 按 TryNextM3）。
    green_guide_steps: int = 0
    green_guide_mode: int = 1
    green_guide_prob: float = 1.0
    # 2026-12-06：引导局占比**线性退火**终点（-1=不退化，保持 green_guide_prob）。
    # 动机：固定 0.7 被引导架着（无导 0/96）、固定 0.3 又学不会（M2b）；退火 = 早期正样本 +
    # 后期无导压力。按 global_step / green_guide_steps 线性插值，逐 rollout 写到内层 env。
    green_guide_prob_end: float = -1.0
    # 对手位口径（A1 2026-11-24 回到一期训练目标起 CLI --opponent 显式指定、优先于 TIDE_TRAIN_OVERRIDE）：
    # selfplay = 主题自对弈（**非一期验收口径**，诊断/掺卡实验用）；simpleai = 模型 vs 脚本主题卡组
    #（座次随机=先后手各半，**一期只认这个**——preflight/certify 硬闸断言）。默认仍 selfplay 保持
    # 旧行为不变，但启动横幅会点名警示；run 名/config 判据块随口径落盘（漂移第一眼可见）。
    opponent: str = "selfplay"
    # 训练对手主题（2026-12-02 G2-a 判定）：""=三主题随机（旧行为）；red/green/blue=每局钉死
    # 该主题（经 reset 协议 theme 下发，仅 vs 脚本口径生效）——绿×红课程跑用 "red"。
    opponent_theme: str = ""
    # 模型侧卡组主题（2026-10-30 起红·快攻镜像训练口径；2026-11-17 一期课程扩为三套）：
    # vs 脚本口径下模型侧固定该主题整组（red/green/blue）；**"all"=每局从三预组随机抽一套**
    # （一期目标：AI 执三套都比脚本强）；空 = Cards 随机 30（旧行为）。
    # CLI --model-theme，评估 options 同步下发。
    model_theme: str = ""
    # 掺卡口径主题（2026-11-17 阶段二，AI训练说明 §0.1）：命中主题一侧卡组 = 整组每种 −1 张 +
    # 训练池随机补足（红 30→25+5）；vs 脚本=模型侧、自对弈=一侧（另一侧主题整组/随机 30 各半）；
    # 优先级高于 model_theme；空 = 旧行为零差。CLI --model-doped，info.modelDoped 回显断言。
    model_doped: str = ""
    # 训练分布·模型侧卡组池（v25 2026-12-04；**延后项，默认关闭**）：theme=旧行为（由 model_theme/
    # model_doped 决定）/ random=每局训练池随机 30 / mixed=每局在 {随机30, 掺卡红, 掺卡绿,
    # 掺卡蓝} 四源均匀抽一。只改 reset 下发的模型卡组，不动观测/动作布局与卡表；评估每次显式
    # 下发 modelTheme（三预组），不受本项影响。与 model_theme/model_doped 互斥（启动校验）。
    # **启用前置=三预组达到 §1.2（红/蓝 ≥ 脚本+15pp、绿 parity）；未达线不要开**——
    # 预组没学会就换牌，读数不可归因。CLI --model-pool。
    # （2026-12-13：§1.2 指 docs/AI训练_实施规划_2026-12.md；原「G4」出口随一期版计划作废，全文在提交 84f17de5。）
    model_pool: str = "theme"
    # 评估基准主题（2026-11-02 C 期起三主题口径）：空串 = red/green/blue 三主题各跑
    # eval_episodes 局、输出分主题胜率（早停/best 仍按总胜率）；"red" 单主题；
    # "red,green" 逗号列表。CLI --eval-theme。旧默认 "red"（2026-09-22 临时只评红，
    # 绿/蓝脚本重设计完成后已切回三主题）。
    eval_theme: str = ""
    # 评估局模型侧卡组（2026-11-21，AI训练说明 §3.4）：**与训练口径解耦**——
    # "all"（默认）=三预组都评一遍，6 格标尺（模型执该套 × 该座位）才填得满；
    # 绿 bootcamp（--model-theme green）也走这个，此时红/蓝格=未训练 floor，只作参照、
    # 不作验收。空串=回落 model_theme（旧行为，单主题训练只出两格）；单主题名=只评该套。
    # CLI --eval-model-theme；解析在 eval_model_themes()。
    eval_model_theme: str = "all"
    # 热启动（2026-11-20，环境修正批次）：从既有 params.msgpack 载入权重继续训练
    # （不恢复优化器状态——Adam 从零累计）。CLI --init-params，接受 run 目录（取其 params.msgpack）
    # 或直接给 .msgpack 文件。用途：后手护甲规则补入（AI训练说明 §4.6）后保留权重续训。
    # 二期 S1-5（2026-11-26）起为**形状匹配合并**（merge_params_by_shape）：同名同形状的叶子继承
    # 旧权重，其余保留本次初始化——网络加新模块后旧 run 仍可部分热启。
    init_params: str = ""

    # 对手池（2026-11-02 C 期）：只改「和谁打」，不动 obs/奖励/网络/卡表/布局。
    # current=旧行为（selfplay 同策略）；themes=三预组整组轮换（SimpleAI+AutoMatch
    # 配套策略脚本）；checkpoints=历史快照池当对手（对手座次由旧参数驱动）；
    # mixed=三来源按 pool_weights 加权混合。采样点=每次 reset()，info.opponentSource 标注。
    opponent_pool: str = "current"
    pool_weights: tuple = DEFAULT_MIXED_WEIGHTS  # mixed 权重（current,themes,checkpoints）
    checkpoint_pool_size: int = 8    # 快照池容量（环形保留最近 N 份；每个评估点入池一次）
    checkpoint_weighting: str = "uniform"  # 快照采样权重：uniform / recency（越新越易抽中）
    fsp: bool = False                # fictitious self-play：对手=快照池均匀随机旧策略（排除最新）
    # L3-A 循环空转步剪枝（2026-11-18 循环治理 §5.4）：Unity 侧 L1/L2 收口的回合，
    # 其决策步不进 PPO 批次（learner 掩码置 0，与对手步剔除同通道；GAE 仍在全序列算）。
    # CLI --no-prune 关闭（回滚开关——环境异常误报时可退回旧行为）。
    prune_loop_steps: bool = True
    channels: int = 128
    rnn_channels: int = 512
    rnn_type: str = "gru"

    # 路径（None = 自动发现：UNITY_PATH → Hub 扫描匹配 ProjectVersion.txt）
    unity_path: str = None
    project_path: str = None

    # 早停
    target_win_rate: float = 0.75
    patience: int = 5  # 连续 5 次评估都达标即停止

    # 看门狗
    startup_timeout: float = 300.0  # Unity batchmode 启动+首个响应
    step_timeout: float = 120.0


def evaluate_greedy(agent_apply, params, env, args, num_episodes=20, opponent=None, theme=None,
                    model_theme=None, seat=None, seed_base=None):
    """策略评估（复用训练 env——TCP 桥接一进程一局，不能另开）。函数名保留 greedy
    历史（外部多处引用不变）；P1（2026-11-25）起**动作=采样**（jax.random.categorical，
    与训练 rollout 同式）——采样为主口径，argmax 仅离线对照（U5/E2 验收：到达率类读数
    argmax 系统性高于采样、两口径不可互换；胜率口径 |Δ|≤10pp）。采样 rng 每局由局种子
    派生（seed_base+ep，与评估协议 v2 配对种子同源）→ 同局种子跨评估点重播同一批
    采样噪声，配对性保持。

    opponent=None 时用 args.opponent（训练口径）；自对弈训练中途可传 "simpleai"
    切换评估对手（reset 协议按次传 opponent，无需另开 env）。
    theme 可钉死 vs 脚本口径的对手主题（args.eval_theme，2026-09-22 临时只评红）。
    model_theme 可按次覆盖模型侧卡组主题（缺省回落 args.model_theme——红·快攻镜像
    口径评估与训练同卡组；仅 vs 脚本口径下发，自对弈 reset 不带该字段）。
    seat/seed_base（评估协议 v2，2026-11-22 配对终版）：seat=0/1 钉模型座次（仅 vs 脚本
    口径——自对弈 modelSeat=-1 无座可钉；座位 24/24 均分由调用方拆两半实现）；
    seed_base 钉每局种子，第 ep 局 = seed_base+ep——同 (seed_base, ep, seat) 跨检查点
    = 同一批对局（真配对：SimpleAI 无随机源、技能卡挑选确定性、引擎双随机流同种子
    重播，对局差异只来自模型决策）。缺省 None = 旧行为掷币+环境流。

    对手位口径（2026-09-21 主题卡组迁移）：
    - simpleai：模型（Cards.json 随机 30）vs 脚本主题卡组（SimpleAI+AutoMatch 主题整组），
      座次随机，按 info.modelSeat 判模型胜负——真实棋力指标；info.theme（red/green/blue）
      另做分主题统计（对手是哪套主题）；
    - selfplay：双方同一策略按座次报告——P1 恒先手，即「先手座次胜率」（衡量先手优势）。

    返回 (win_rate, wins, losses, draws, avg_length, theme_stats, cell_stats)；
    theme_stats = {theme_key: [wins, losses, draws, games, len_sum]}（仅 simpleai 口径有值，
    selfplay 空 dict；len_sum=该主题累计决策步，B2 2026-11-22——theme 行 avg_len 真值落盘用）；
    cell_stats = {(theme_key, model_seat): [wins, games, len_sum]}（2026-11-17 6 格口径：vs 脚本且
    info.modelSeat=0/1 时逐格累计——P1/P2 × 对手主题；selfplay 空 dict；len_sum 同上）。
    """
    vs_script = (opponent or args.opponent) == "simpleai"
    label = "vs 脚本主题卡组（模型胜率）" if vs_script else "self-play（先手座次胜率）"

    print(f"\n{'='*60}")
    print(f"Evaluating {num_episodes} episodes (sampled, {label}"
          + (f", theme={theme}" if theme else "") + ")")
    print(f"{'='*60}")

    wins = losses = draws = 0
    # 2026-12-04 晚：评估不套训练课程闸——green_require_keys 是**训练采样**用的交棒局面质量闸，
    # 评估按配对种子 pin 局（seed_base+ep），若也走过滤会把种子换掉、破坏配对重播且偏向
    # 「好局面」。评估期临时置 0，函数尾恢复（训练 rollout 不受影响）。
    _saved_require_keys = int(getattr(env, "green_require_keys", 0) or 0)
    _saved_require_keys_p2 = int(getattr(env, "green_require_keys_p2", 0) or 0)
    if _saved_require_keys or _saved_require_keys_p2:
        try:
            env.green_require_keys = 0
            env.green_require_keys_p2 = 0
        except AttributeError:
            pass
    episode_lengths = []
    theme_stats = {}  # theme key -> [wins, losses, draws, games, len_sum]（vs 脚本口径）
    cell_stats = {}   # (theme key, model_seat) -> [wins, games, len_sum]（6 格口径，vs 脚本）

    for ep in range(num_episodes):
        # 按次传对手位（2026-09-11 修复：此前裸调用 env.reset()，options 缺省回落
        # self.opponent=selfplay——自对弈训练期间"vs SimpleAI"评估实际在跑自对弈，
        # modelSeat=-1 落进 winner=="0" 分支，统计的是 P1 座次胜率而非模型棋力，
        # best/早停全程选在幻影指标上）；theme 钉死对手主题（临时只评红）；
        # modelTheme 钉死模型侧卡组主题（红·快攻镜像口径，与训练同卡组）
        options = {"opponent": opponent or args.opponent}
        if theme:
            options["theme"] = theme
        eff_model_theme = model_theme or args.model_theme
        if vs_script and eff_model_theme:
            options["modelTheme"] = eff_model_theme
        # 阶段二掺卡口径（2026-11-17）：评估随训练口径下发（vs 脚本位才有模型侧卡组概念）
        if vs_script and getattr(args, "model_doped", ""):
            options["modelDoped"] = args.model_doped
        # 评估协议 v2（2026-11-22 配对终版）：seat 钉座次 / seed_base 逐局钉种子
        # （env 层收到响应后断言 info 回显一致——对端 Unity 过旧时报清晰错误）
        if vs_script and seat is not None:
            options["modelSeat"] = int(seat)
        if seed_base is not None:
            options["seed"] = int(seed_base) + ep
        obs, info = env.reset(options=options)
        rstate = init_rstate(args.rnn_type)
        # P1（2026-11-25）：评估采样 rng 按局种子派生（0xE0A1 基 + ep 折叠；seed_base
        # 存在时并入）——跨评估点同局种子=同 rng 流，配对重播语义与协议 v2 一致
        rng = jax.random.fold_in(jax.random.PRNGKey(0xE0A1),
                                 ((seed_base or 0) + ep) & 0xFFFFFFFF)
        done = False
        step_count = 0

        while not done and step_count < args.max_episode_steps:
            obs_batch = jax.tree.map(lambda x: x[None, ...] if x is not None else None, obs)
            # 诊断开关（2026-11-28）：脚本 BC 训练时 rstate 恒零（recorder 无递归上下文），
            # 评估若带真实 rstate 是训练/推理错配——置 TIDE_BC_STATELESS=1 用零态评估，
            # 验证「模型是否只是被 h≠0 打崩」。仅诊断，不改默认口径。
            if os.environ.get("TIDE_BC_STATELESS") == "1":
                rstate = init_rstate(args.rnn_type)
            rstate, logits, _ = agent_apply(params, rstate, obs_batch)
            # P1（2026-11-25）：采样主口径（argmax 旧口径废弃——到达率读数系统性偏高，
            # 见 e2_sample_vs_greedy.json）；logits 已屏蔽非法动作，categorical 直接用。
            # 预言类别已由 C# ProphecyTypeMemory 在 LAE 侧定稿（2026-12-04 二次定案），
            # 这里不再按 belief_type 改选。
            rng, sub = jax.random.split(rng)
            # 2026-12-10：eval_argmax=1 → 部署口径 argmax（与 behavior_probe 的 argmax 臂同口径）；
            # 默认 0 = 旧采样口径（P1 2026-11-25 定的训练内评估口径），行为零差。
            if int(getattr(args, "eval_argmax", 0) or 0):
                action = int(np.argmax(logits[0]))
            else:
                action = int(jax.random.categorical(sub, logits[0]))
            obs, reward, done, truncated, info = env.step(action)
            step_count += 1
            done = done or truncated

        episode_lengths.append(step_count)

        # 协议 info.winner 为字符串："0"=P1（先手）、"1"=P2；超时/平局为空
        # vs 脚本主题（info.modelSeat=0/1）按模型座次判；自对弈（-1）按先手座次判
        winner = str(info.get("winner", ""))
        model_seat = int(info.get("modelSeat", -1))
        model_win = False
        if info.get("timeout"):
            draws += 1
            result = "TIMEOUT"
        elif winner and model_seat >= 0:
            if int(winner) == model_seat:
                wins += 1
                model_win = True
                result = "WIN(model)"
            else:
                losses += 1
                result = "LOSS(theme)"
        elif winner == "0":
            wins += 1
            model_win = True
            result = "WIN(P1)"
        elif winner == "1":
            losses += 1
            result = "LOSS(P2)"
        else:
            draws += 1
            result = "DRAW"

        # 分主题统计（vs 脚本口径：info.theme = 对手主题 key red/green/blue）。
        # 注意不能重名遮蔽入参 theme——曾因此从第 2 局起把上一局主题写进 reset 请求
        # （单主题评估自洽无症状，多主题恢复时会静默钉死单一主题）。
        ep_theme = str(info.get("theme", "") or "")
        if vs_script and ep_theme:
            tally = theme_stats.setdefault(ep_theme, [0, 0, 0, 0, 0])
            tally[3] += 1
            tally[4] += step_count  # B2：theme 行 avg_len 真值（决策步）
            if model_win:
                tally[0] += 1
            elif result.startswith("LOSS"):
                tally[1] += 1
            else:
                tally[2] += 1

        # 6 格累计（2026-11-17 一期课程）：vs 脚本口径按 (模型执的预组, 模型座次) 拆格——
        # 模型卡组=本局实际下发的 modelTheme（"all" 时每局随机；info.modelTheme 回显命中 key）。
        # 超时/平局计入 games 不计 wins（胜率被压低与主题口径一致）。
        ep_model_theme = str(info.get("modelTheme", "") or eff_model_theme or "")
        if vs_script and ep_model_theme in ("red", "green", "blue") and model_seat in (0, 1):
            cell = cell_stats.setdefault((ep_model_theme, model_seat), [0, 0, 0])
            cell[1] += 1
            cell[2] += step_count  # B2：cell 行 avg_len 真值（决策步）
            if model_win:
                cell[0] += 1

        print(f"  Episode {ep+1}/{num_episodes}: {result}"
              + (f" [theme={ep_theme}]" if vs_script and ep_theme else "")
              + f" (length={step_count})")

    win_rate = wins / num_episodes
    avg_length = float(np.mean(episode_lengths))

    print(f"\n{'='*60}")
    print(f"Evaluation Results ({label})" + (f" [theme={theme}]" if theme else "") + ":")
    print(f"  Win Rate: {win_rate*100:.1f}% ({wins}/{num_episodes})")
    print(f"  Losses: {losses}, Draws/Timeouts: {draws}")
    if theme_stats:
        per_theme = ", ".join(
            f"{key} {t[0]}/{t[3]} ({t[0]/t[3]*100:.0f}%)"
            for key, t in sorted(theme_stats.items()) if t[3] > 0
        )
        print(f"  Per-theme: {per_theme}")
    if cell_stats:
        per_cell = ", ".join(
            f"{k[0]}/P{k[1]+1} {v[0]}/{v[1]}"
            for k, v in sorted(cell_stats.items()) if v[1] > 0
        )
        print(f"  Per-cell(6格): {per_cell}")
    print(f"  Avg Episode Length: {avg_length:.1f}")
    print(f"{'='*60}\n")

    if _saved_require_keys or _saved_require_keys_p2:   # 评估结束恢复训练课程闸（见函数头注释）
        try:
            env.green_require_keys = _saved_require_keys
            env.green_require_keys_p2 = _saved_require_keys_p2
        except AttributeError:
            pass

    return win_rate, wins, losses, draws, avg_length, theme_stats, cell_stats


def evaluate_greedy_multi(agent_apply, params, env, args, num_episodes, opponent=None, themes=None,
                          model_themes=None):
    """三主题（或多主题）评估聚合器（2026-11-02 C 期）：每个主题各跑 num_episodes 局
    （贪心），输出分主题胜率 + 总胜率。早停/best 选点消费**总胜率**，但分主题必印
    ——否则看不出对某主题的退化被总胜率掩盖。

    2026-11-17 一期课程：模型侧要执**三套预组**（red/green/blue）分别评测——
    model_themes 缺省时走 eval_model_themes(args)（2026-11-21：由 args.eval_model_theme
    决定，默认 "all"=三套，**不再**跟随 args.model_theme——否则绿 bootcamp 只评出两格）。
    多模型主题时每组合局数 = max(10, num_episodes // len(model_themes))。
    **注意**：多模型主题 × 多对手主题时总对局数 = per_combo × 对手主题数 × 模型卡组数
    （3×3×16=144 局），不是 num_episodes——调用方报局数一律用 wins+losses+draws 实计。

    返回 (总胜率, wins, losses, draws, avg_length, theme_stats, cell_stats, matrix_stats)；
    theme_stats = {对手主题: [wins, losses, draws, games, len_sum]}；
    cell_stats = {(模型执的预组, model_seat): [wins, games, len_sum]}（6 格口径）；
    matrix_stats = {(模型执的预组, 对手主题): [wins, games, P1胜, P1局, P2胜, P2局, len_sum]}
    （2026-11-21 矩阵口径：联合维度在 6 格/主题两切片里被聚合丢弃——停训后矩阵评估
    实证聚合 plateau 可能掩盖对局级大变动〔红镜像 0→54%〕；B4 2026-11-22 起选点改按
    18 格矩阵 margin（见 selector 注释），本口径不再只是观察；len_sum=B2 矩阵行 avg_len
    真值落盘用，单位=决策步）。
    """
    themes = themes or list(THEME_KEYS)
    if model_themes is None:
        model_themes = eval_model_themes(args)
    per_combo = num_episodes
    if len(model_themes) > 1:
        # C3（2026-11-22 红绿0胜归因计划）：每 (模型卡组×对手主题) 组合局数下限 48——
        # 旧口径 18 格每格（=对×座位）≈24 局被 ±17pp 单格噪声抖动；P1（2026-11-25）
        # 默认 eval_episodes=288 下 per_combo=96 → 每格 96 局（3×3×96=864 局/次评估），
        # 「每格 ≥96 局」σ_Δ≈7pp；override 钉 48 的专精 run 维持 48 局/格。
        per_combo = max(48, num_episodes // len(model_themes))
    total_games = wins = losses = draws = 0
    all_lengths = []
    theme_stats = {}
    cell_stats = {}
    matrix_stats = {}

    for mt in model_themes:
        for theme in themes:
            _, w, l, d, avg_len, ts, cells = evaluate_greedy(
                agent_apply, params, env, args, num_episodes=per_combo,
                opponent=opponent, theme=theme, model_theme=mt,
            )
            wins += w
            losses += l
            draws += d
            total_games += per_combo
            all_lengths.append(avg_len * per_combo)
            for key, t in ts.items():  # 单主题调用内即本 theme；聚合防漏
                agg = theme_stats.setdefault(key, [0, 0, 0, 0, 0])
                for i in range(5):
                    agg[i] += t[i]
            for key, c in cells.items():
                agg = cell_stats.setdefault(key, [0, 0, 0])
                agg[0] += c[0]
                agg[1] += c[1]
                agg[2] += c[2]  # B2：len_sum 聚合
            # 矩阵口径（2026-11-21）：固定 (模型卡组, 对手主题) 对的分座位胜负——
            # 本调用 cells 键恒为 (mt, 0)/(mt, 1)，原样保留即 18 格联合维度
            p1 = list(cells.get((mt, 0), [0, 0, 0]))
            p2 = list(cells.get((mt, 1), [0, 0, 0]))
            matrix_stats[(mt, theme)] = [w, per_combo, p1[0], p1[1], p2[0], p2[1],
                                         avg_len * per_combo]  # 末位=B2 矩阵行 len_sum

    win_rate = wins / total_games
    avg_length = float(np.sum(all_lengths) / total_games)
    per_theme = " | ".join(
        f"{key} {t[0]}/{t[3]} ({t[0]/t[3]*100:.1f}%)"
        for key, t in sorted(theme_stats.items()) if t[3] > 0
    )
    print(f"{'='*60}")
    print(f"Multi-theme Evaluation（模型卡组 {model_themes}；每组合 {per_combo} 局）:")
    print(f"  Per-theme Win Rate: {per_theme}")
    print(f"  TOTAL Win Rate: {win_rate*100:.1f}% ({wins}/{total_games}) "
          f"(losses {losses}, draws/timeouts {draws})")
    print(f"  Avg Episode Length: {avg_length:.1f}")
    # 6 格口径块（2026-11-17 一期课程；A2 2026-11-24 起 Δ 口径：门槛=同格脚本基线=Δ≥0，
    # 旧「基线+15pp」随「每格 +15pp」口径废弃——单源 phase1_criterion.cell_threshold）
    if cell_stats:
        print("  6 格口径（模型执该预组 × 该座位；Δ 口径：门槛=同格脚本基线（Δ≥0，A2 2026-11-24），见 phase1_criterion）:")
        for (tk, seat), c in sorted(cell_stats.items()):
            if c[1] == 0:
                continue
            thr = cell_threshold(tk, seat)
            wr = c[0] / c[1]
            mark = "--"
            if thr is not None:
                mark = "达标" if wr >= thr else "未达"
                print(f"    [{mark}] {tk}/P{seat+1}: {wr*100:.0f}% ({c[0]}/{c[1]})"
                      + (f" ≥ {thr*100:.0f}%" if thr is not None else ""))
    # 矩阵口径块（2026-11-21）：模型执色 × 对手主题，逐行打印对局级胜率——
    # 聚合 TOTAL 平不代表结构稳定（例：红镜像 +50pp 与绿 -10pp 互相抵消）
    if matrix_stats:
        print("  矩阵口径（模型执色 × 对手主题）:")
        for mt in model_themes:
            parts = []
            for opp in themes:
                m = matrix_stats.get((mt, opp))
                parts.append(f"vs{opp} {m[0]}/{m[1]}" if m else f"vs{opp} —")
            print(f"    执{mt}: " + " | ".join(parts))
    print(f"{'='*60}\n", flush=True)
    return win_rate, wins, losses, draws, avg_length, theme_stats, cell_stats, matrix_stats


def train(args: Args):
    """训练主循环。"""
    run_name = f"{args.exp_name}__{args.seed}__{int(time.time())}"
    log_dir = Path(f"logs/{run_name}")
    log_dir.mkdir(parents=True, exist_ok=True)

    print(f"\n{'='*80}")
    print(f"Run: {run_name}")
    # A1（2026-11-24 回到一期训练目标）口径横幅：run 名即口径；selfplay 未掺卡点名「非一期验收口径」
    print(f"口径横幅: opponent={args.opponent}"
          + ("（一期验收口径）" if args.opponent == "simpleai" else "（自对弈——非一期验收口径）"))
    if args.opponent == "selfplay":
        print(f"主题自对弈 PPO（主题整组 vs Cards 随机 30；评估双口径：先手座次胜率 + vs 脚本主题卡组模型胜率，best/早停按后者）")
        if not args.model_doped:
            print(f"[口径警示] 自对弈口径——非一期验收口径（一期只认 --opponent simpleai；诊断用）")
    else:
        print(f"PPO vs 脚本主题卡组（模型 Cards 随机 30，座次随机=先后手各半；评估口径：模型胜率，按 info.modelSeat 判）")
    # 对手池摘要（2026-11-02 C 期）：current=旧行为零差异；非默认时列出权重/口径
    if args.opponent_pool == "current" and not args.fsp:
        print(f"对手池: current（默认，等价旧 selfplay——同策略自对弈）")
    else:
        weights_desc = (f"，权重 current/themes/checkpoints = "
                        + "/".join(f"{w:.2f}" for w in args.pool_weights)) if args.opponent_pool == "mixed" else ""
        print(f"对手池: {args.opponent_pool}{weights_desc}（每次 reset 采样，info.opponentSource 标注）")
    if args.fsp:
        print(f"FSP: true（对手=快照池均匀随机旧策略，排除最新一份；日志标注 fsp=true）")
    print(f"快照池: 容量 {args.checkpoint_pool_size}（每个评估点入池一次），采样权重 {args.checkpoint_weighting}")
    print(f"{'='*80}\n")

    # 保存配置（A1 2026-11-24 回到一期训练目标：附判据块——opponent/criterion_era/layout_version
    # 三字段随 run 落盘；认证时三者与 run 目录名/代码常量一致才认。era 由 phase1_criterion.
    # BASELINE_ERA 单源供值——B2 基线重测后同批换新纪元，旧 run 的 config 即刻失配可辨）
    cfg = dict(vars(args))
    cfg["criterion_era"] = BASELINE_ERA
    cfg["layout_version"] = LAYOUT_VERSION
    with open(log_dir / "config.json", "w") as f:
        json.dump(cfg, f, indent=2)

    # 创建 env（进程惰性启动：首次 reset 才拉起 Unity batchmode）
    assert args.num_envs == 1, "TCP 桥接一个 Unity 进程一场对局，num_envs 必须为 1"
    env = TideEnv(
        unity_path=args.unity_path,
        project_path=args.project_path,
        max_steps=args.max_episode_steps,
        reward_lambda=args.reward_lambda,
        mask_shaping_lambda=args.mask_shaping_lambda,
        chain_reward_lambda=args.chain_reward_lambda,
        hero_deadline_lambda=args.hero_deadline_lambda,
        green_prefix=args.green_prefix,
        green_prefix_mode=args.green_prefix_mode,
        green_prefix_prob=args.green_prefix_prob,
        opponent_theme=args.opponent_theme,
        opponent=args.opponent,
        model_theme=args.model_theme,
        model_doped=args.model_doped,
        model_pool=args.model_pool,
        picks_mode=args.picks_mode,
        startup_timeout=args.startup_timeout,
        step_timeout=args.step_timeout,
    )
    # G2-T5（2026-12-04）：key 过滤开关（0=不过滤；非 0 时 rollout_common 在 reset 后按
    # info.mGreenKeys 换种子重开——配 green_prefix_mode=3 的 T5 定点交棒）
    env.green_require_keys = int(getattr(args, "green_require_keys", 0) or 0)
    # 2026-12-04 深夜：后手单独一套闸（0=后手不设闸）——先手/后手是两套操作
    env.green_require_keys_p2 = int(getattr(args, "green_require_keys_p2", 0) or 0)
    # 2026-12-05：引导局占比（1.0=每局都引导）；<1 时部分局无引导，给策略梯度学 Setup。
    env.green_guide_prob = float(getattr(args, "green_guide_prob", 1.0) or 1.0)
    # 对手池壳（2026-11-02 C 期）：reset 无 options 时由池采样对手来源并标注
    # info.opponentSource；评估等显式 options 直通不受影响。current 模式零行为差。
    ckpt_pool = CheckpointPool(max_size=args.checkpoint_pool_size)
    sampler = OpponentSampler(
        args.opponent_pool, np.random.default_rng(args.seed + 1), ckpt_pool,
        weights=tuple(args.pool_weights), fsp=args.fsp,
        ckpt_weighting=args.checkpoint_weighting,
    )
    pool_env = OpponentPoolEnv(env, sampler)
    envs = [pool_env]
    print("Environment created（Unity 进程将在首个 reset 拉起）.\n")

    # 创建模型
    rng = jax.random.PRNGKey(args.seed)
    rng, init_rng = jax.random.split(rng)

    agent = create_tide_agent(
        channels=args.channels,
        rnn_channels=args.rnn_channels,
        rnn_type=args.rnn_type,
    )

    dummy_rstate = init_rstate(args.rnn_type)
    dummy_obs = sample_input()
    dummy_obs = jax.tree.map(lambda x: x[None, ...], dummy_obs)
    params = agent.init(init_rng, dummy_rstate, dummy_obs)

    # 热启动（2026-11-20）：载入既有权重继续训练——环境修正（后手护甲，AI训练说明 §4.6）后
    # 不丢已学策略。优化器状态不落盘，Adam 从零累计；lr 退火按本次 total_timesteps 重新计。
    if args.init_params:
        _init_path = Path(args.init_params)
        if _init_path.is_dir():
            _init_path = _init_path / "params.msgpack"
        if not _init_path.exists():
            raise SystemExit(f"[!] --init-params 找不到参数文件：{_init_path}")
        with open(_init_path, "rb") as f:
            _old_params = flax.serialization.from_bytes(None, f.read())
        print(f"[init] 热启动（形状匹配合并，二期 S1-5）：{_init_path}（优化器状态从零开始）", flush=True)
        # 同名同形状的叶子继承旧权重、其余保留本次初始化；loaded/fresh 清单在此打印，
        # 模块级摘要回写 config.json（config 先于建模落盘，这里补 init_merge 字段留痕）
        params, _merge_report = merge_params_by_shape(params, _old_params)

        def _modules(paths):
            return sorted({p.rsplit("/", 1)[0] for p in paths})

        cfg["init_merge"] = {
            "source": str(_init_path),
            "n_total_params": _merge_report["n_total_params"],
            "n_loaded_params": _merge_report["n_loaded_params"],
            "n_new_params": _merge_report["n_new_params"],
            "loaded_modules": _modules(_merge_report["loaded"]),
            "fresh_modules": _modules(_merge_report["fresh"]),
            "reshaped": _merge_report["reshaped"],
            "dropped": _merge_report["dropped"],
        }
        with open(log_dir / "config.json", "w") as f:
            json.dump(cfg, f, indent=2)

    # 快照池种子：初始（随机）策略入池——checkpoints/fsp 从第 0 步起就有历史对手可打；
    # 结构模板绑定当前参数树（网络结构冻结，树形不会漂移）
    sampler.bind(params)
    ckpt_pool.add("init", params)

    # 优化器
    if args.anneal_lr:
        num_updates = args.total_timesteps // (args.num_envs * args.num_steps)
        # 2026-11-20 修复（原写法 transition_steps=num_updates 是 bug）：optax 的 count 是
        # **优化器步数**，而每个 update 在 PPO 段连调 update_epochs 次 apply_gradients（下方
        # `for _ in range(args.update_epochs)`）——原参数让 lr 在 total_timesteps/update_epochs
        # 处就归零，恰好是总步数 25%：300k run → u294/step 75,264；2M run → u1954/step 500,224。
        # 此后 Adam 步长 ×0，策略冻结但训练循环照跑：归零后 pg_loss≈1e-8、approx_kl≈1e-10、
        # clipfrac=0（三个 run 同症状，评估胜率三个点一条直线）。
        # transition_steps 必须按优化器步数计（num_updates × update_epochs），退火才覆盖整程。
        lr_schedule = optax.linear_schedule(
            init_value=args.learning_rate,
            end_value=0.0,
            transition_steps=num_updates * args.update_epochs,
        )
        optimizer = optax.chain(
            optax.clip_by_global_norm(args.max_grad_norm),
            optax.adam(learning_rate=lr_schedule, eps=1e-5),  # ygo 口径 eps（默认 1e-8 易受小梯度噪声干扰）
        )
    else:
        optimizer = optax.chain(
            optax.clip_by_global_norm(args.max_grad_norm),
            optax.adam(learning_rate=args.learning_rate, eps=1e-5),
        )

    train_state = TrainState.create(
        apply_fn=agent.apply,
        params=params,
        tx=optimizer,
    )

    def save_model(dir_name, meta):
        """YOLO 风格模型落盘：固定目录覆盖保存（best/ = 评估最优，last/ = 最新）。
        2026-12-10：**先序列化、写临时文件、再原子替换**。旧写法先以 "wb" 打开旧存档再序列化——
        当日凌晨放开臂 run 在 PPO 更新 OOM 后走退出存档，序列化再次 OOM，把 12 秒前刚存好的
        last/params.msgpack 清成 0 字节（1 小时训练无可恢复存档）。现在序列化失败不碰旧存档；
        替换撞上外部读句柄（快照看门狗 Copy-Item）时重试，仍不行才退回直接覆盖。"""
        save_path = log_dir / dir_name
        save_path.mkdir(exist_ok=True)
        payload = flax.serialization.to_bytes(train_state.params)  # 先序列化：失败时旧存档原样保留
        tmp_path = save_path / "params.msgpack.tmp"
        with open(tmp_path, "wb") as f:
            f.write(payload)
        try:
            for _attempt in range(20):
                try:
                    tmp_path.replace(save_path / "params.msgpack")
                    break
                except PermissionError:
                    time.sleep(0.5)   # Windows：目标正被别的进程读着，等它放手
            else:
                with open(save_path / "params.msgpack", "wb") as f:  # 兜底：直接覆盖（旧写法）
                    f.write(payload)
                tmp_path.unlink(missing_ok=True)
        except BaseException:
            tmp_path.unlink(missing_ok=True)
            raise
        meta = {"time": time.strftime("%Y-%m-%d %H:%M:%S"), **meta}
        with open(save_path / "meta.json", "w", encoding="utf-8") as f:
            json.dump(meta, f, ensure_ascii=False, indent=2)

    # rollout / bootstrap / 评估共用的 jit 前向（整批编译一次，后续调用微秒级）。
    # 二期 S1：同一个 jit_apply 也承载带身份 dropout 乘子的调用形态
    # （agent_apply(params, rstate, obs_batch, id_keep=keep)，仅 rollout 的学习者步用）
    jit_apply = jax.jit(agent.apply)

    # PPO 更新步（jit + 整批前向）：定义在模块级 make_ppo_update——不连 Unity 也能单测更新链路。
    # rollout 记录每步 incoming rstate，更新期用同一 rstate（及同一身份 dropout 乘子）重算
    # logprob/value，与采样口径一致（ratio 首个 epoch 精确为 1）。
    red_bc = load_red_bc_samples(args)
    ppo_update = make_ppo_update(args, red_bc)
    # 自锚（2026-12-11 红；2026-12-12 扩蓝）：每个启用中的族一份冻结参照（逐叶同结构同形状校验；
    # 关闭→None）+ 同口径对数概率前向（每 update 一次：各参照一次、当前策略一次——后者是更新前的
    # 漂移读数，各锚共用）
    anchor_refs = {fam: _load_anchor_ref(args, fam, train_state.params) for fam in ANCHOR_FAMILIES}
    ref_logp = (make_ref_logp(agent)
                if any(v is not None for v in anchor_refs.values()) else None)
    # 启用中的族（顺序同 anchor_coefs_of）；ppo_update 诊断元组里每族占 3 项，按下标对回族名
    anchor_fams_on = [fam for fam in ANCHOR_FAMILIES if anchor_refs[fam] is not None]

    # eval.jsonl 追加行（2026-11-02 训练管线加固）：每次评估每个口径一行——
    # win_rate 均为该口径自身数值；best 选点只消费 vs SimpleAI（vs_script）口径，
    # 自对弈先手座次胜率（selfplay_first_seat）只记录不参与选点；
    # extra（2026-11-17）：附加字段并进行内（6 格行的 threshold/pass 用）
    # 口径族：vs_script（对手主题聚合）/ vs_script_cell（6 格=执色×座位）/
    # vs_script_matrix（2026-11-21 矩阵=执色×对手主题，extra.p1/p2 分座位）。
    # avg_len（B2，2026-11-22）：全口径真值落盘（该行平均决策步）——此前 theme/cell/matrix
    # 行恒 0.0，最有诊断价值的信号（红镜像 74 步→26 步=「打法变了」）只在控制台；单位=决策步。
    def write_eval_row(metric, theme, wr, wins, losses, draws, avg_len, episodes, update_no,
                       extra=None):
        row = {
            "step": global_step, "update": update_no, "metric": metric, "theme": theme,
            "win_rate": wr, "wins": wins, "losses": losses, "draws": draws,
            "avg_len": round(float(avg_len), 1), "episodes": episodes,
        }
        if extra:
            row.update(extra)
        with open(log_dir / "eval.jsonl", "a", encoding="utf-8") as f:
            f.write(json.dumps(row, ensure_ascii=False) + "\n")

    # 训练循环
    num_updates = args.total_timesteps // (args.num_envs * args.num_steps)
    global_step = 0
    num_updates_reached = 0  # finally 里 exit-save 记录用
    log_every_updates = max(1, args.log_interval // (args.num_envs * args.num_steps))
    # 触发粒度按 update 数对齐：global_step 只取 num_steps 的倍数（256），
    # 直接 % 50000/% 100000 永远不命中（LCM=800000），eval/save 会一直不触发
    eval_every_updates = max(1, round(args.eval_interval / (args.num_envs * args.num_steps)))
    save_every_updates = max(1, round(args.save_interval / (args.num_envs * args.num_steps)))

    episode_returns = deque(maxlen=100)
    episode_lengths = deque(maxlen=100)
    green_episode_lengths = deque(maxlen=100)  # v19 绿套补盲：绿局（模型侧卡组=green）局长
    episode_timeouts = 0
    # 塑形在回报中的占比（2026-11-02）：每完结局 |非终局奖励| / (|非终局| + |终局|)，
    # 近 100 局均值——λ·ΔΦ 分量逼近/超过终局 ±1 时该值 → 0.5+，是「塑形淹没终局」
    # 的直接监控量（2026-09-11 事故局 λ=0.02 时 ep_ret 冲到 +161 即此症）
    episode_shaping_shares = deque(maxlen=100)
    # v25 2026-12-04（--model-pool）：模型卡组来源 -> [wins, decisive_games] 累计。
    # 与 episode_returns 同生命周期（整个 run），stats.jsonl 每行给快照——分源读数
    # 不替代 6 格评估，只回答"训练分布有没有按预期进来、随机池是不是明显更弱"。
    model_pool_wins = {}

    # best 选点初值：**必须比任何合法选择值都小**。选择值在 6 格口径下 = min(格胜率 − 门槛)，
    # 只要有任一格没过门槛就是负数（2026-11-20 实测 −0.28 ~ −0.59）；初值写 0.0 会让
    # `select_rate > best_win_rate` 恒不成立 → best 永不落盘（2026-11-17 起 4 个 run 全无 best/）。
    # 旧口径（镜像/总胜率，恒 ≥0）不受影响：−inf 只是让首个评估点无条件存一次。
    best_win_rate = -float("inf")
    patience_counter = 0
    loss = 0.0

    print(f"Starting training for {num_updates} updates ({args.total_timesteps:,} timesteps)...")
    print(f"统计落盘: {log_dir / 'stats.jsonl'}（每个 update 一行，可 Get-Content -Wait 实时跟踪）")
    print(f"评估落盘: {log_dir / 'eval.jsonl'}（每次评估每口径一行；best 只按 vs_script 口径选点）")
    print(f"模型保存: {log_dir / 'best'}（评估刷新纪录时覆盖） / {log_dir / 'last'}（每 {args.save_interval:,} 步覆盖，退出时也存）")
    print(f"首个 update 会触发 jit 编译（约 0.5~2 分钟），之后每个 update 应在秒级\n")

    start_time = time.time()

    try:
        # 初始观测（对局从这里开始，跨更新窗口延续）；carries[4] = 行动方座次
        carries = []
        for e in envs:
            obs, info = e.reset()
            # v19 绿套补盲：首局主题登记（rollout 内 reset 后由 rollout_single_env 维护）
            # v25 2026-12-04：同批登记模型卡组来源（--model-pool 分源胜率读数）
            try:
                e.carry_ep_theme = str(getattr(e, "_last_model_theme", "") or "")
                e.carry_ep_pool = str(getattr(e, "_last_model_pool", "") or "")
            except AttributeError:
                pass
            carries.append([obs, init_rstate(args.rnn_type), 0.0, 0, 0.0, _seat_of(info), info])

        for update in range(1, num_updates + 1):
            update_start = time.time()
            num_updates_reached = update

            # 本 update 窗口内完结对局的 W/L/D（视角口径与 evaluate_greedy 一致：
            # vs 脚本训练按模型座次判、自对弈训练按先手座次判）
            win_window = loss_window = draw_window = 0
            # 动作预测 S4（v23 2026-11-29 晚）：本窗口 mask 事件奖励读数——Σ 逐局 mMaskSum
            # 与占比分母（|塑形|+|终局|，与 shaping_share 同口径）
            mask_reward_sum = 0.0
            mask_reward_abs = 0.0
            hero_reward_sum = 0.0
            hero_reward_abs = 0.0
            reward_abs_total = 0.0
            # 2026-11-23 B4 行为仪表（用户口径）：本窗口模型侧「牺牲 + 回收」与 14 费大哥落地。
            # 数据源=终局 info 的 mSac/mRec/mChain/mAgros/mAgrosTurn（driver TrackModelBehavior，
            # Apply 成功才计）——与 action_usage_stats 的「选中了哪行」口径互补。
            behav_win = {"games": 0, "green_games": 0, "sac": 0, "rec": 0, "chain_games": 0,
                         "agros": 0, "agros_games": 0, "agros_t5_games": 0,
                "agros_turn_min": 0,
                # G2-a（2026-12-02）：前缀交棒读数——payoff 前置态交棒局 / 上限兜底局 /
                # 交棒局里阿格洛斯落地局（拆「前缀搭没搭出状态」与「模型兑现没有」两个因子）
                "prefixed_games": 0, "prefix_timeout_games": 0, "prefixed_agros": 0,
                # G2-b（2026-12-03）：交棒前「归根前段」Setup 失败局（诊断：段没跑完=局面偏差）
                "prefix_setup_fail_games": 0,
                # 分步编码 M1（2026-12-05）：M1 识别局（点中 option 且执行成功）/
                # M1 达成局（ExecuteM1Perfect 端态校验通过）——分母=green_games。
                # 无导列（greenGuide=0）单独统计：验收看「模型自己识别」，不被引导架着走。
                "m1_pick_games": 0, "m1_done_games": 0,
                "m1_unguided_games": 0, "m1_unguided_pick_games": 0,
                "m1_unguided_done_games": 0,
                # 分步编码 M1 奖惩（2026-12-07）：漏判局（窗口开着没点，本局放弃 M1）/
                # 中止局（点了但执行器 Rejected）。与 pick/done 互补：绿色局里每个 M1 窗口
                # 恰落进 pick / miss / abort 之一。分母=green_games。
                "m1_miss_games": 0, "m1_abort_games": 0,
                "m1_unguided_miss_games": 0, "m1_unguided_abort_games": 0,
                # M1 判别闸（2026-12-07）：问过几局 / 答开 / 答不开 / 标签（问时 key 齐）/
                # 双向误判。只在 TIDE_M1_JUDGE_GATE=1 的跑里非零。
                "m1_judge_games": 0, "m1_judge_yes_games": 0, "m1_judge_no_games": 0,
                "m1_judge_key_ready_games": 0,
                "m1_judge_wrong_yes_games": 0, "m1_judge_wrong_no_games": 0,
                # M2 判别闸（2026-12-07，用户口径 M1/M2 都打开）：同 M1 口径；
                # label = CanStart(ModeOpenT4)（不是执行成功）。
                "m2_judge_games": 0, "m2_judge_yes_games": 0, "m2_judge_no_games": 0,
                "m2_judge_key_ready_games": 0,
                "m2_judge_wrong_yes_games": 0, "m2_judge_wrong_no_games": 0,
                # P1 路线宏教师（2026-12-07）：路线 key 一次判为真的局（routeActive）及
                # 其中 M1/M2 宏执行成功局（routeM1/routeM2）。宏=驱动代跑，不是模型动作。
                "route_active_games": 0, "route_m1_games": 0, "route_m2_games": 0,
                # P2 单步教师（2026-12-07）：路线局的路线内步数合计/教师行命中合计
                #（命中率=hits/rows，P2 冒烟验收 ≥0.95，计划 §4.1）。
                "teacher_rows": 0, "teacher_hits": 0}

            # ==================== Rollout ====================
            rollout_data = []

            for env_id, e in enumerate(envs):
                obs, rstate, pend_ret, pend_len, pend_shaping, seat, carry_info = carries[env_id]
                # v24 P2：key 铺地行退火（三段表）——按窗口起始 global_step 算本窗口档位；
                # 评估/探针不走这里（evaluate_greedy 为采样口径、不套 key mask；P1 2026-11-25 起评估动作
                # = categorical 采样，旧注「直接 argmax」已过时）
                km_sev, km_release = key_mask_schedule(
                    global_step, args.key_mask_expand, args.key_mask_until, args.key_mask_release)
                cur_key_mask = None if km_sev is None else (km_sev, km_release)
                # P0 引导（2026-12-04 §16）：早期课程——前 green_guide_steps 步内，T5 窗口
                # 第一动作只露「沃土」行（随机初策略在双闸下只能空过，20k 实测 1/36 胜）。
                # 到步数自动退火到 0（回全表，由策略自己决定）；0=关（旧行为零差）。
                # 注意：envs 里是 OpponentPoolEnv 壳（__getattr__ 只读转发、写入落壳上）——
                # 必须写到内层 env，否则 _reset_once 读到的还是 0（2026-12-04 踩过）。
                getattr(e, "env", e).green_guide = (
                    args.green_guide_mode
                    if (args.green_guide_steps > 0 and global_step < args.green_guide_steps)
                    else 0)
                # 2026-12-06：引导局占比线性退火（start=green_guide_prob → end=green_guide_prob_end，
                # 按 global_step/green_guide_steps）。-1=不退化（旧行为零差）。
                # 写到内层 env（OpponentPoolEnv 壳写入会丢，同 green_guide 的坑）。
                _p0 = float(args.green_guide_prob)
                _p1 = float(getattr(args, "green_guide_prob_end", -1.0) or -1.0)
                if _p1 < 0.0:
                    _p1 = _p0
                _frac = (min(1.0, global_step / float(args.green_guide_steps))
                         if args.green_guide_steps > 0 else 0.0)
                getattr(e, "env", e).green_guide_prob = _p0 + (_p1 - _p0) * _frac
                data, obs, rstate, rng, episodes, pending = rollout_single_env(
                    jit_apply, train_state.params, e, obs, rstate,
                    args.num_steps, rng, args.rnn_type,
                    pending=(pend_ret, pend_len, pend_shaping),
                    log_every_steps=64,
                    seat=seat,
                    prune_loop_steps=args.prune_loop_steps,
                    identity_dropout=args.identity_dropout,
                    key_mask=cur_key_mask,
                    cur_info=carry_info,
                )
                rollout_data.append(data)
                carries[env_id] = [obs, rstate, pending[0], pending[1], pending[2],
                                   data["next_seat"], data.get("next_info")]

                for ep in episodes:
                    episode_returns.append(ep.ret)
                    episode_lengths.append(ep.len)
                    if getattr(ep, "theme", "") == "green":
                        green_episode_lengths.append(ep.len)  # v19 绿专项：绿局平均局长
                    episode_timeouts += 1 if ep.timeout else 0
                    if ep.winner == "":
                        draw_window += 1
                    else:
                        model_won = (ep.winner == str(ep.model_seat)
                                     if ep.model_seat in (0, 1) else ep.winner == "0")
                        win_window += 1 if model_won else 0
                        loss_window += 0 if model_won else 1
                        # v25 2026-12-04：模型卡组池分源战绩（只计分出胜负的局）——
                        # random30/doped:* 与 theme 分列，验证训练分布确实按预期采样，
                        # 以及"三预组极限强度只是略降"（theme 分源胜率不塌）
                        _pool_tag = getattr(ep, "pool", "") or "theme"
                        _prec = model_pool_wins.setdefault(_pool_tag, [0, 0])
                        _prec[1] += 1
                        _prec[0] += 1 if model_won else 0
                    # 塑形占比分量拆分：终局步奖励 = ret − shaping_ret（±1 / 超时 -1 / 平 0）
                    shaping_abs = abs(ep.shaping_ret)
                    terminal_abs = abs(ep.ret - ep.shaping_ret)
                    episode_shaping_shares.append(shaping_abs / max(shaping_abs + terminal_abs, 1e-8))
                    # 动作预测 S4：mask 事件奖励累计（info.mMaskSum）+ 占比分母
                    _b0 = getattr(ep, "behavior", None) or {}
                    _mrw = float(_b0.get("mask_rew", 0.0))
                    mask_reward_sum += _mrw
                    mask_reward_abs += abs(_mrw)
                    _hrw = float(_b0.get("hero_rew", 0.0))
                    hero_reward_sum += _hrw
                    hero_reward_abs += abs(_hrw)
                    reward_abs_total += shaping_abs + terminal_abs

                    # 2026-11-23 B4：本局行为计数（老协议无 behavior → 空 dict，按 0 计）
                    b = getattr(ep, "behavior", None) or {}
                    if b:
                        behav_win["games"] += 1
                        behav_win["sac"] += int(b.get("sac", 0))
                        behav_win["rec"] += int(b.get("rec", 0))
                        if int(b.get("chain", 0)) > 0:
                            behav_win["chain_games"] += 1
                        n_agros = int(b.get("agros", 0))
                        t_agros = int(b.get("agros_turn", 0))
                        # G2-a：前缀交棒局 / 兜底局 / 交棒局里的落地局（两因子拆分）
                        if int(b.get("prefixed", 0)) > 0:
                            behav_win["prefixed_games"] += 1
                            if n_agros > 0:
                                behav_win["prefixed_agros"] += 1
                        if int(b.get("prefix_timeout", 0)) > 0:
                            behav_win["prefix_timeout_games"] += 1
                        if int(b.get("prefix_setup_fail", 0)) > 0:
                            behav_win["prefix_setup_fail_games"] += 1
                        # 分步编码 M1（2026-12-05）：识别局 / 达成局（每局 0/1）
                        if int(b.get("m1_pick", 0)) > 0:
                            behav_win["m1_pick_games"] += 1
                        if int(b.get("m1_done", 0)) > 0:
                            behav_win["m1_done_games"] += 1
                        # 分步编码 M1 奖惩（2026-12-07）：漏判局 / 中止局（每局 0/1）
                        if int(b.get("m1_miss", 0)) > 0:
                            behav_win["m1_miss_games"] += 1
                        if int(b.get("m1_abort", 0)) > 0:
                            behav_win["m1_abort_games"] += 1
                        # M1 判别闸（2026-12-07）：问过 / 答开 / 答不开 / 标签 / 双向误判
                        # 误判口径：key 不齐答开 = wrong_yes；key 齐答不开 = wrong_no。
                        _jy = int(b.get("m1_judge_yes", 0))
                        _jn = int(b.get("m1_judge_no", 0))
                        _jkr = int(b.get("m1_key_ready", 0))
                        if _jy or _jn:
                            behav_win["m1_judge_games"] += 1
                            if _jy:
                                behav_win["m1_judge_yes_games"] += 1
                            if _jn:
                                behav_win["m1_judge_no_games"] += 1
                            if _jkr:
                                behav_win["m1_judge_key_ready_games"] += 1
                            if _jy and not _jkr:
                                behav_win["m1_judge_wrong_yes_games"] += 1
                            if _jn and _jkr:
                                behav_win["m1_judge_wrong_no_games"] += 1
                        # M2 判别闸（2026-12-07）：同 M1 口径，label = CanStart(ModeOpenT4)
                        _m2y = int(b.get("m2_judge_yes", 0))
                        _m2n = int(b.get("m2_judge_no", 0))
                        _m2r = int(b.get("m2_key_ready", 0))
                        if _m2y or _m2n:
                            behav_win["m2_judge_games"] += 1
                            if _m2y:
                                behav_win["m2_judge_yes_games"] += 1
                            if _m2n:
                                behav_win["m2_judge_no_games"] += 1
                            if _m2r:
                                behav_win["m2_judge_key_ready_games"] += 1
                            if _m2y and not _m2r:
                                behav_win["m2_judge_wrong_yes_games"] += 1
                            if _m2n and _m2r:
                                behav_win["m2_judge_wrong_no_games"] += 1
                        # P1 路线宏教师（2026-12-07）：一次判为真的局 + M1/M2 宏执行成功局（各 0/1）
                        if int(b.get("route_active", 0)) > 0:
                            behav_win["route_active_games"] += 1
                            if int(b.get("route_m1", 0)) > 0:
                                behav_win["route_m1_games"] += 1
                            if int(b.get("route_m2", 0)) > 0:
                                behav_win["route_m2_games"] += 1
                            # P2 单步教师（2026-12-07）：路线局的路线内步数/教师行命中（每局累计）
                            behav_win["teacher_rows"] += int(b.get("teacher_rows", 0))
                            behav_win["teacher_hits"] += int(b.get("teacher_hits", 0))
                        # 无导局（greenGuide=0）分列：分母=该局 m1Guide==0 的绿色局
                        if getattr(ep, "theme", "") == "green" and int(b.get("m1_guide", 0)) == 0:
                            behav_win["m1_unguided_games"] += 1
                            if int(b.get("m1_un_pick", 0)) > 0:
                                behav_win["m1_unguided_pick_games"] += 1
                            if int(b.get("m1_un_done", 0)) > 0:
                                behav_win["m1_unguided_done_games"] += 1
                            if int(b.get("m1_un_miss", 0)) > 0:
                                behav_win["m1_unguided_miss_games"] += 1
                            if int(b.get("m1_un_abort", 0)) > 0:
                                behav_win["m1_unguided_abort_games"] += 1
                        if getattr(ep, "theme", "") == "green":
                            behav_win["green_games"] += 1
                        if n_agros > 0:
                            behav_win["agros"] += n_agros
                            behav_win["agros_games"] += 1
                            # T5 = 全局回合刻度 ≤5：先手 = 全局回合号（全局第 5 回合），
                            # 后手 = 全局回合号 - 1（全局第 6 回合）。
                            _ms = int(getattr(ep, "model_seat", -1))
                            t_scale = t_agros if _ms != 1 else t_agros - 1
                            if 0 < t_scale <= 5:
                                behav_win["agros_t5_games"] += 1
                            if behav_win["agros_turn_min"] == 0 or 0 < t_agros < behav_win["agros_turn_min"]:
                                behav_win["agros_turn_min"] = t_agros
                        # 2026-11-23 追加：绿成长（沃土打出 / T1·T3 地数）+ 红法术线
                        _th = getattr(ep, "theme", "")
                        if _th == "green":
                            behav_win["grow"] = behav_win.get("grow", 0) + int(b.get("grow", 0))
                            for k in ("land_t1", "land_t3"):
                                v = int(b.get(k, -1) or -1)
                                if v >= 0:
                                    behav_win.setdefault(k + "_sum", 0)
                                    behav_win.setdefault(k + "_n", 0)
                                    behav_win[k + "_sum"] += v
                                    behav_win[k + "_n"] += 1
                        elif _th == "red":
                            behav_win["blood"] = behav_win.get("blood", 0) + int(b.get("blood", 0))
                            behav_win["bomb"] = behav_win.get("bomb", 0) + int(b.get("bomb", 0))
                            if int(b.get("combo", 0)) > 0:
                                behav_win["combo_games"] = behav_win.get("combo_games", 0) + 1
                        # 2026-11-23 考察项（全主题）：攻击目标分类——safe=打已横置且无警戒（不吃反击）
                        behav_win["atk_safe"] = behav_win.get("atk_safe", 0) + int(b.get("atk_safe", 0))
                        behav_win["atk_risky"] = behav_win.get("atk_risky", 0) + int(b.get("atk_risky", 0))
                        behav_win["atk_face"] = behav_win.get("atk_face", 0) + int(b.get("atk_face", 0))
                        behav_win["atk_any"] = behav_win.get("atk_any", 0) + int(b.get("atk_any", 0))
                        # 链里程碑闩位分布（只读仪表；链奖励已随 S3-3 于 2026-11-28 删除）
                        _bits = int(b.get("chain_bits", 0) or 0)
                        behav_win["phi_games"] = behav_win.get("phi_games", 0) + 1
                        for _i in range(4):
                            if _bits & (1 << _i):
                                _k = "phi_bit" + str(_i)
                                behav_win[_k] = behav_win.get(_k, 0) + 1
                        if b.get("chain_done"):
                            behav_win["phi_done"] = behav_win.get("phi_done", 0) + 1

            global_step += args.num_envs * args.num_steps

            # ==================== GAE（逐环境，简化单序列；seats 非空时做自对弈座次修正） ====================
            all_advantages = []
            all_returns = []

            for env_id, data in enumerate(rollout_data):
                next_value = bootstrap_next_value(
                    jit_apply, train_state.params,
                    carries[env_id][0], carries[env_id][1],
                )
                advantages, returns = compute_advantages_simple(
                    data["values"], data["rewards"], data["dones"],
                    next_value, args.gamma, args.gae_lambda,
                    seats=data.get("seats"), next_seat=data.get("next_seat"),
                    use_upgo=args.use_upgo,
                )
                all_advantages.append(advantages)
                all_returns.append(returns)

            # 学习者掩码过滤（2026-11-02 C 期）：checkpoints/fsp 来源的对局里，对手座次
            # 的步由快照参数决策——其 logprob 相对当前策略无意义（ratio 错），必须从
            # PPO 批次剔除；GAE 仍在全序列上算（对手步的 critic 值照记，座次修正递推
            # 完整），只在入批时过滤行。无快照对手时掩码恒 True，零行为差。
            b_actions = np.concatenate([data["actions"][data["learner"]] for data in rollout_data])
            if b_actions.shape[0] == 0:
                # 极端窗口：全是对手步（快照对手局横跨整窗且轮到对手连打）——没有
                # 学习者样本可更新，跳过本窗口 PPO（梯度无定义），其余统计照记
                print(f"[!] update {update}: 本窗口无学习者决策步，跳过 PPO 更新", flush=True)
                loss = float("nan")
                pg_loss = v_loss = entropy = approx_kl = clipfrac = aux_loss = mask_loss = keep_loss = 0.0
                explained_var = 0.0
                aux_labeled_frac = 0.0
                # 自锚（2026-12-11）：本窗口没有学习者步 → 无锚行，读数全 0（anchor_stat 取初值，
                # 汇总处在 PPO Update 之后）
                anchor_pre = {}
                mask_valid_rows = 0
                mask_pos_rate = 0.0
                fixable_to_usable = 0.0
                keep_valid_rows = 0
                keep_pos_rate = 0.0
                key_mask_banned_frac = 0.0
                gate_loss = gate_acc = 0.0
                gate_m1_pos_rate = gate_m2_pos_rate = 0.0
                gate_labeled_rows = 0
                skip_update = True
            else:
                skip_update = False
                b_obs = stack_obs(
                    [o for data in rollout_data for o, m in zip(data["obs"], data["learner"]) if m])
                b_rstates = stack_rstates(
                    [r for data in rollout_data for r, m in zip(data["rstates"], data["learner"]) if m])
            b_old_logprobs = np.concatenate([data["logprobs"][data["learner"]] for data in rollout_data])
            b_advantages = np.concatenate(
                [a[data["learner"]] for a, data in zip(all_advantages, rollout_data)])
            b_returns = np.concatenate(
                [r[data["learner"]] for r, data in zip(all_returns, rollout_data)])

            # 归一化 advantages
            if not skip_update:
                b_advantages = (b_advantages - b_advantages.mean()) / (b_advantages.std() + 1e-8)

            # explained_var（2026-11-02 补）：rollout 期 critic 估值 vs GAE 回报目标——
            # 1.0=完美拟合 / 0=不比均值好 / <0=比均值还差（critic 学崩的直接信号）
            b_values = np.concatenate([d["values"][d["learner"]] for d in rollout_data])
            if not skip_update:
                var_returns = float(np.var(b_returns))
                explained_var = (1.0 - float(np.var(b_returns - b_values)) / var_returns
                                 if var_returns > 1e-8 else 0.0)
                b_actions = jnp.array(b_actions, dtype=jnp.int32)
                b_old_logprobs = jnp.array(b_old_logprobs, dtype=jnp.float32)
                b_advantages = jnp.array(b_advantages, dtype=jnp.float32)
                b_returns = jnp.array(b_returns, dtype=jnp.float32)
                # 辅助头标签 + 身份 dropout 乘子（二期 S1-4/S1-2）：与学习者批次同序同过滤。
                # 乘子必须是 rollout 采样时用的那一份（data["id_keep"]），不得在此重新采样
                b_aux_labels = jnp.array(np.concatenate(
                    [d["aux_labels"][d["learner"]] for d in rollout_data]), dtype=jnp.float32)
                b_aux_mask = jnp.array(np.concatenate(
                    [d["aux_mask"][d["learner"]] for d in rollout_data]), dtype=jnp.float32)
                # 动作预测 S3（v23 2026-11-29）：mask 标签与有效性同序同过滤；fixable 只算读数
                b_mask_target_np = np.concatenate(
                    [d["mask_target"][d["learner"]] for d in rollout_data])
                b_mask_valid_np = np.concatenate(
                    [d["mask_valid"][d["learner"]] for d in rollout_data])
                b_mask_fixable_np = np.concatenate(
                    [d["mask_fixable"][d["learner"]] for d in rollout_data])
                b_mask_target = jnp.array(b_mask_target_np, dtype=jnp.float32)
                b_mask_valid = jnp.array(b_mask_valid_np, dtype=jnp.float32)
                mask_valid_rows = int(b_mask_valid_np.sum())
                mask_pos_rate = float((b_mask_target_np * b_mask_valid_np).sum()
                                      / max(mask_valid_rows, 1))
                fix_rows = float((b_mask_fixable_np * b_mask_valid_np).sum())
                fixable_to_usable = float((b_mask_target_np * b_mask_fixable_np
                                           * b_mask_valid_np).sum() / max(fix_rows, 1e-8))
                # keep-set 头标签（v24 P2）：与学习者批次同序同过滤；读数 keep_label_rate
                b_keep_target_np = np.concatenate(
                    [d["keep_target"][d["learner"]] for d in rollout_data])
                b_keep_valid_np = np.concatenate(
                    [d["keep_valid"][d["learner"]] for d in rollout_data])
                b_keep_target = jnp.array(b_keep_target_np, dtype=jnp.float32)
                b_keep_valid = jnp.array(b_keep_valid_np, dtype=jnp.float32)
                keep_valid_rows = int(b_keep_valid_np.sum())
                keep_pos_rate = float((b_keep_target_np * b_keep_valid_np).sum()
                                      / max(keep_valid_rows, 1))
                # v24 P2：key 行禁矩阵（采样与更新同口径；读数 key_mask_banned_frac）
                b_key_row_ban_np = np.concatenate(
                    [d["key_row_ban"][d["learner"]] for d in rollout_data])
                b_key_row_ban = jnp.array(b_key_row_ban_np)
                key_mask_banned_frac = float(b_key_row_ban_np.mean())
                # 信念批次（2026-12-04）信念头标签：与学习者批次同序同过滤（只进 loss）
                b_belief_type_target_np = np.concatenate(
                    [d["belief_type_target"][d["learner"]] for d in rollout_data])
                b_belief_type_valid_np = np.concatenate(
                    [d["belief_type_valid"][d["learner"]] for d in rollout_data])
                b_belief_hand_target_np = np.concatenate(
                    [d["belief_hand_target"][d["learner"]] for d in rollout_data])
                b_belief_deck_target_np = np.concatenate(
                    [d["belief_deck_target"][d["learner"]] for d in rollout_data])
                b_belief_name_valid_np = np.concatenate(
                    [d["belief_name_valid"][d["learner"]] for d in rollout_data])
                b_belief_type_target = jnp.array(b_belief_type_target_np, dtype=jnp.int32)
                b_belief_type_valid = jnp.array(b_belief_type_valid_np, dtype=jnp.float32)
                b_belief_hand_target = jnp.array(b_belief_hand_target_np, dtype=jnp.float32)
                b_belief_deck_target = jnp.array(b_belief_deck_target_np, dtype=jnp.float32)
                b_belief_name_valid = jnp.array(b_belief_name_valid_np, dtype=jnp.float32)
                # 2026-12-07 判别闸辅助 BCE 标签（备用；coef=0 时不计）：与学习者批次同序同过滤
                b_gate_label_np = np.concatenate(
                    [d["gate_label"][d["learner"]] for d in rollout_data])
                b_gate_mask_np = np.concatenate(
                    [d["gate_mask"][d["learner"]] for d in rollout_data])
                b_gate_label = jnp.array(b_gate_label_np, dtype=jnp.float32)
                b_gate_mask = jnp.array(b_gate_mask_np, dtype=jnp.float32)
                gate_labeled_rows = int(b_gate_mask_np.sum())
                gate_m1_pos_rate = float(
                    (b_gate_label_np[:, 0] * b_gate_mask_np[:, 0]).sum()
                    / max(float(b_gate_mask_np[:, 0].sum()), 1.0))
                gate_m2_pos_rate = float(
                    (b_gate_label_np[:, 1] * b_gate_mask_np[:, 1]).sum()
                    / max(float(b_gate_mask_np[:, 1].sum()), 1.0))
                belief_type_valid_rows = int(b_belief_type_valid_np.sum())
                belief_name_valid_rows = int(b_belief_name_valid_np.sum())
                # P2 单步教师 CE 标签（2026-12-07）：与学习者批次同序同过滤（-1=无教师行）
                b_teacher_row_np = np.concatenate(
                    [d["teacher_row"][d["learner"]] for d in rollout_data]).astype(np.int32)
                b_teacher_row = jnp.array(b_teacher_row_np, dtype=jnp.int32)
                teacher_rows = int((b_teacher_row_np >= 0).sum())
                b_id_keep = None
                if all(d["id_keep"] is not None for d in rollout_data):
                    b_id_keep = jnp.array(np.concatenate(
                        [d["id_keep"][d["learner"]] for d in rollout_data]), dtype=jnp.float32)
                aux_labeled_frac = float(np.asarray(b_aux_mask).mean())
                # 自锚（2026-12-11 红单锚；2026-12-12 扩红/蓝各一份）：锚行 = 模型执该锚锚定卡组的学习者步——
                # 与其它批元素同序同过滤（data["model_theme"][data["learner"]]：窗口内非学习者/被剪枝的步
                # 不入批，掩码长度必须等于学习者行数，否则与 b_obs 错位）。每个启用的锚一份参照 log-prob，
                # 每 update 算一次——同一份 incoming rstate / 身份 dropout 乘子 / key 行禁矩阵（参照冻结，
                # epoch 间不变）。再算一次**当前策略**的同口径 log-prob（各锚共用），得到更新前的漂移读数
                # <族>_anchor_kl_pre / <族>_anchor_hit_pre（= 采样时该卡组策略离参照多远；
                # 与 [A] 行的「第 4 次调用前」值不同口径）。
                # 关闭的锚不占位：所有族都关时两个元组为空，loss 不含锚项，jitted 计算与加自锚之前逐字相同。
                b_anchor, b_ref_logp, anchor_pre = anchor_batch(
                    anchor_refs, args, rollout_data, ref_logp, train_state.params,
                    b_rstates, b_obs, b_id_keep, b_key_row_ban)

            # ==================== PPO Update（jit 整批，update 1 编译一次后亚秒级） ====================
            # 多 epoch 复用同批：epoch1 ratio=1（params 未动，等价纯 PG），epoch≥2 偏离
            # 采样口径、clip 窗口接管——单 epoch 时代 clip 恒不触发（2026-09-29 修正）。
            # 诊断元组 = 前 17 项 + 每个启用的自锚 3 项（KL / argmax 一致率 / 锚行数），下标对齐 anchor_fams_on。
            anchor_diag = []
            if not skip_update:
                for _ in range(args.update_epochs):
                    train_state, loss, (pg_loss, v_loss, entropy, approx_kl, clipfrac, aux_loss,
                                        mask_loss, keep_loss, belief_loss,
                                        belief_type_acc, gate_loss, gate_acc,
                                        teacher_loss, teacher_hit, teacher_row_cnt,
                                        red_bc_loss, red_bc_hit, *anchor_diag) = ppo_update(
                        train_state, b_obs, b_rstates, b_actions,
                        b_old_logprobs, b_advantages, b_returns,
                        b_aux_labels, b_aux_mask, b_mask_target, b_mask_valid, b_id_keep,
                        b_keep_target, b_keep_valid, b_key_row_ban,
                        b_belief_type_target, b_belief_type_valid,
                        b_belief_hand_target, b_belief_deck_target, b_belief_name_valid,
                        b_gate_label, b_gate_mask, b_teacher_row,
                        b_anchor, b_ref_logp,
                    )

            # 自锚读数汇总（2026-12-11 红口径原样；2026-12-12 扩蓝）：关闭的族保持全 0；
            # 启用的族 = anchor_batch 的更新前读数 + loss 侧读数（口径同 [T]/[R]：第 4 次调用前，已走 3 步梯度）
            anchor_stat = anchor_stat_default(args, anchor_refs)
            if not skip_update:      # 跳过更新的窗口没有 ppo_update 诊断、也没有 anchor_batch 读数 → 保持全 0
                assert len(anchor_diag) == 3 * len(anchor_fams_on), (len(anchor_diag), anchor_fams_on)
                for _i, _fam in enumerate(anchor_fams_on):
                    _kl, _hit, _cnt = anchor_diag[3 * _i: 3 * _i + 3]
                    anchor_stat[_fam].update(anchor_pre[_fam], kl=float(_kl), hit=float(_hit))

            update_time = time.time() - update_start

            # ==================== v2 动作类型使用统计（C期能力「学会了没有」的信号） ====================
            type_counts, new_type_frac, targeted_frac, resp_step_frac, green_stats = action_usage_stats(rollout_data)

            # ==================== L3-A 循环治理指标（2026-11-18 方案 §5.6，健康值见下） ====================
            # loop_events（L1 收口，健康 0）/ loop_budget（L2 收口，健康 0）/
            # pruned_steps（剪枝步占比，健康 <1%）/ max_turn_actions（回合步数峰值，健康 ≤60）
            loop_events = sum(d["loop_stats"]["events"] for d in rollout_data)
            loop_budget = sum(d["loop_stats"]["budget"] for d in rollout_data)
            loop_pruned_total = sum(d["loop_stats"]["pruned"] for d in rollout_data)
            loop_steps_total = sum(d["loop_stats"]["steps"] for d in rollout_data)
            pruned_frac = loop_pruned_total / max(loop_steps_total, 1)
            max_turn_actions = max((d["loop_stats"]["max_turn_actions"] for d in rollout_data),
                                   default=0)

            # ==================== 统计落盘（每个 update 一行，stats.jsonl 可 tail） ====================
            mean_return = float(np.mean(episode_returns)) if episode_returns else 0.0
            mean_length = float(np.mean(episode_lengths)) if episode_lengths else 0.0
            elapsed = time.time() - start_time
            sps = global_step / max(elapsed, 1e-8)
            # 自锚七键按 ANCHOR_FAMILIES 顺序展开（关闭的族全 0）：族清单只有这一处事实源，加族不改下面的大字典
            anchor_fields = {}
            for _fam in ANCHOR_FAMILIES:
                anchor_fields.update(anchor_stats_fields(anchor_stat, _fam))

            stats = {
                "update": update,
                "step": global_step,
                "loss": float(loss),
                "pg_loss": float(pg_loss),
                "vf_loss": float(v_loss),
                "entropy": float(entropy),
                "approx_kl": float(approx_kl),
                "clipfrac": float(clipfrac),
                "explained_var": round(explained_var, 4),
                # 二期 S1（2026-11-26）：辅助头损失 / 标签覆盖率（批内拿到标签的样本占比——
                # 局比窗口长时偏低属正常）/ 身份 dropout 概率 / 三路权重 α=3·softmax(α)
                # （[身份, 类型, 参数]，和为 3；初值 [1,1,1]——「模型多信哪条通路」直接读这一项）
                "aux_loss": float(aux_loss),
                "aux_labeled_frac": round(aux_labeled_frac, 4),
                # 动作预测 S3（v23 2026-11-29）：mask 辅助头读数——loss / 正样本率 /
                # 计 loss 的卡槽行数 / fixable→下一步可用转化率（读数，不进奖励）
                "mask_aux_loss": float(mask_loss),
                "mask_pos_rate": round(mask_pos_rate, 4),
                "mask_valid_rows": mask_valid_rows,
                "fixable_to_usable": round(fixable_to_usable, 4),
                "mask_aux_coef": args.mask_aux_coef,
                # keep-set 头（v24 P2 2026-12-01）：loss / 正样本率（keep 槽占比——相位分布的
                # 只读仪表）/ 计 loss 行数；key 铺地行退火——被禁行占比（三段表档位直接可读）
                "keep_aux_loss": float(keep_loss),
                "keep_label_rate": round(keep_pos_rate, 4),
                "keep_valid_rows": keep_valid_rows,
                "keep_aux_coef": args.keep_aux_coef,
                # 信念批次（2026-12-04）信念头：loss / 类别准确率 / 有效标签行数 / 系数
                # （type 类别准确率=离线命中率的在线近似；卡名 top-k 命中率离线验收另行统计）
                "belief_aux_loss": float(belief_loss),
                "belief_type_acc": round(float(belief_type_acc), 4),
                "belief_type_rows": belief_type_valid_rows,
                "belief_name_rows": belief_name_valid_rows,
                "belief_aux_coef": args.belief_aux_coef,
                # 2026-12-07 判别闸辅助 BCE（备用）：loss / 判对率 / 标签正样本率（M1/M2）/
                # 有效标签行数 / 系数（coef=0 时全 0，对照跑可直接对账）
                "gate_aux_loss": float(gate_loss),
                "gate_acc": round(float(gate_acc), 4),
                "gate_m1_pos_rate": round(gate_m1_pos_rate, 4),
                "gate_m2_pos_rate": round(gate_m2_pos_rate, 4),
                "gate_labeled_rows": gate_labeled_rows,
                "gate_aux_coef": args.gate_aux_coef,
                "gate_pos_weight_m1": args.gate_pos_weight_m1,
                "gate_pos_weight_m2": args.gate_pos_weight_m2,
                # P2 单步教师 CE（2026-12-07）：loss / 教师行 argmax 命中率（CE 降但命中率不升
                # → 查行标签/教师线，计划 §5）/ 计 CE 行数 / 系数（coef=0 时全 0，对照跑可直接对账）
                "teacher_bc_loss": float(teacher_loss),
                "teacher_hit_rate": round(float(teacher_hit), 4),
                "teacher_rows": teacher_rows,
                "teacher_bc_coef": args.teacher_bc_coef,
                # 2026-12-11 红族离线 BC 辅助：CE / BC argmax 命中率 / 预载条数 / 系数
                "red_bc_loss": float(red_bc_loss),
                "red_bc_hit_rate": round(float(red_bc_hit), 4),
                "red_bc_samples": (int(red_bc["target"].shape[0]) if red_bc is not None else 0),
                "red_bc_coef": args.red_bc_coef,
                # 自锚（2026-12-11 红口径原样；2026-12-12 扩蓝；2026-12-13 扩绿，<族>_anchor_* 七键同形）：更新前的
                # 漂移读数（采样时锚行上 KL(π_ref‖π_当前) / argmax 一致率）与「第 4 次 ppo_update 调用前」的 loss 侧
                # 读数（口径同 [T]/[R]：已走 3 步梯度）；锚行数 / 系数 / 锚定卡组。关闭的族全 0
                # （对照跑可直接对账）。
                **anchor_fields,
                "key_mask_banned_frac": round(key_mask_banned_frac, 4),
                "identity_dropout": args.identity_dropout,
                "alpha": [round(w, 4) for w in pathway_weights(train_state.params)],
                # 塑形配置与占比（2026-11-02 补）：λ=0 基线跑出的行 share 恒 0 可直接对账
                "shaping_lambda": args.reward_lambda,
                # 动作预测 S4（v23 2026-11-29 晚）：mask 事件奖励——λ / 本窗累计 / 占比（|mask| / 全部奖励
                # 绝对值之和）。λ=0 时三项为 0/0.0（回滚对照行可直接对账）；只读读数，不进判据。
                "mask_shaping_lambda": args.mask_shaping_lambda,
                "mask_reward_sum": round(mask_reward_sum, 6),
                "mask_reward_share": round(mask_reward_abs / max(reward_abs_total, 1e-8), 4),
                # K1（2026-11-29）：时限奖励——λ / 本窗累计 / 占比
                "hero_deadline_lambda": args.hero_deadline_lambda,
                "hero_reward_sum": round(hero_reward_sum, 6),
                "hero_reward_share": round(hero_reward_abs / max(reward_abs_total, 1e-8), 4),
                # G2-a（2026-12-02）：绿座位前缀重放上限（0=关；只影响 reset，不入 reward）
                "green_prefix": args.green_prefix,
                # G2-b（2026-12-03）：前缀交棒档（0=G2-a 整段 Payoff / 1=归根前交棒）
                "green_prefix_mode": args.green_prefix_mode,
                # 混合课程（2026-12-03）：前缀局占比（1.0=每局都带）
                "green_prefix_prob": args.green_prefix_prob,
                # P0 引导（2026-12-04 §16）：本窗口实际下发的引导档（0=已退火/未启用；
                # 1=前 green_guide_steps 步内 T5 窗口只露沃土首步）——按窗口起始 global_step 判定
                "green_guide": int(args.green_guide_mode
                                   if (args.green_guide_steps > 0 and global_step < args.green_guide_steps)
                                   else 0),
                "green_guide_steps": args.green_guide_steps,
                # 2026-12-05：引导局占比（1.0=每局都引导；<1 混合课程，给策略梯度）
                "green_guide_prob": args.green_guide_prob,
                # 2026-12-06：引导局占比退火终点（-1=不退化）
                "green_guide_prob_end": args.green_guide_prob_end,
                "green_require_keys": int(getattr(args, "green_require_keys", 0) or 0),
                "green_require_keys_p2": int(getattr(args, "green_require_keys_p2", 0) or 0),
                # GAE λ（S3-5 2026-11-26）：每行都带——默认 0.98 / 回退 0.95 口径行级留痕，
                # 与 config.json / 启动横幅三口同值
                "gae_lambda": args.gae_lambda,
                # PPO 截断系数（2026-12-04 晚验证期对照：0.2 基线 vs 0.4）——config/横幅同值
                "clip_coef": args.clip_coef,
                "dual_clip_coef": args.dual_clip_coef,
                "shaping_share": round(float(np.mean(episode_shaping_shares)), 4)
                                 if episode_shaping_shares else 0.0,
                "ep_ret": mean_return,
                "ep_len": mean_length,
                "episodes": len(episode_returns),
                "timeouts": episode_timeouts,
                # 本 update 窗口完结对局 W/L/D（vs 脚本训练=模型视角 / 自对弈训练=先手座次视角）
                "wins": win_window,
                "losses": loss_window,
                "draws": draw_window,
                "sps": sps,
                "update_time": update_time,
                "elapsed": elapsed,
                # v2：动作类型分布 + 新能力使用率（new_type=HeroSkill/VoluntaryTrigger/Pass/
                # Respond*/Guard；targeted=所选动作带卡目标；resp=响应窗口决策步占比）
                "act_type": type_counts,
                "new_type_frac": round(new_type_frac, 4),
                "targeted_frac": round(targeted_frac, 4),
                "resp_step_frac": round(resp_step_frac, 4),
                # 对手池（2026-11-02 C 期）：累计 reset 来源分布（label 粒度，含主题 key /
                # 快照 label），与 info.opponentSource 同口径——日志/stats 双通道可对账
                "oppPool": dict(pool_env.source_counts),
                "fsp": bool(args.fsp),
                # v25 2026-12-04（--model-pool）：训练分布模式 + 模型卡组来源累计 reset 次数 +
                # 分源战绩（source -> [wins, decisive_games]）。评估显式下发 modelTheme 的局
                # 不进 env.model_pool_counts，避免每次 6 格评估污染训练分布读数。
                "model_pool": args.model_pool,
                "modelPool": {
                    "sources": dict(getattr(env, "model_pool_counts", {}) or {}),
                    "win": {k: list(v) for k, v in model_pool_wins.items()},
                },
                # L3-A 循环治理（2026-11-18 方案 §5.6）：L1/L2 收口次数 + 剪枝占比 +
                # 回合步数峰值——全 0/低位=环境健康；loop_events 突然飙高=新卡引入新循环，
                # 停训检查（方案 §9.2）
                "loop_events": loop_events,
                "loop_budget": loop_budget,
                "pruned_steps": round(pruned_frac, 4),
                "max_turn_actions": max_turn_actions,
                # v19 绿套补盲（2026-11-20，绿套学习与观测补盲计划 §3）：绿专项统计点——
                # 牺牲行使用率/Any 获取代理量/大哥出牌率/绿局平均局长（近 100 绿局滚动）。
                # 「不再为 0」= 绿的关键线（牺牲→Any→T5 大哥）开始被采样；bootcamp（1a）期
                # 模型恒绿，ep_len 即绿局长；混回三套（1b）后按 theme 键归属。
                "green": {
                    **green_stats,
                    "sacrifice_frac": round(green_stats["sacrifice_frac"], 4),
                    "big_play_frac": round(green_stats["big_play_frac"], 4),
                    "ep_len": round(float(np.mean(green_episode_lengths)), 1)
                              if green_episode_lengths else None,
                    "episodes": len(green_episode_lengths),
                },
                # 2026-11-23 B4（用户口径）：「模型是否学会牺牲+回收 / 能否 T5 落地 14 费大哥」。
                # 口径=Apply 成功才计（driver TrackModelBehavior），不是"选中了某行"。
                # chain_games / green_games = 走通回收链的绿局占比；
                # agros_t5_games = T5 档（全局回合刻度 ≤5：先手全局第 5 回合 / 后手全局第 6 回合）。
                "model_behavior": behav_win,
            }
            with open(log_dir / "stats.jsonl", "a", encoding="utf-8") as f:
                f.write(json.dumps(stats, ensure_ascii=False) + "\n")

            # ==================== 控制台日志 ====================
            if update % log_every_updates == 0 or update == 1:
                print(f"Update {update:5d}/{num_updates} | Step {global_step:8d} | "
                      f"Loss {float(loss):7.3f} | PG {float(pg_loss):7.3f} | "
                      f"VF {float(v_loss):7.3f} | Ent {float(entropy):6.3f} | "
                      f"EpRet {mean_return:7.2f} | EpLen {mean_length:5.1f} | "
                      f"Eps {len(episode_returns)} (超时 {episode_timeouts}) | "
                      f"SPS {sps:5.0f} | Time {update_time:.2f}s | "
                      f"新类型 {new_type_frac:.0%} 带目标 {targeted_frac:.0%} 响应步 {resp_step_frac:.0%} | "
                      f"绿[牺牲 {green_stats['sacrifice_frac']:.1%}·Any {green_stats['any_gain']}·"
                      f"大哥 {green_stats['big_play_frac']:.1%}] | "
                      f"M1 {behav_win['m1_done_games']}/{behav_win['green_games']}"
                      f"（无导 {behav_win['m1_unguided_done_games']}/{behav_win['m1_unguided_games']}）"
                      f"·漏{behav_win['m1_miss_games']}中止{behav_win['m1_abort_games']}"
                      f"·判{behav_win['m1_judge_games']}误"
                      f"{behav_win['m1_judge_wrong_yes_games'] + behav_win['m1_judge_wrong_no_games']}"
                      f"·M2判{behav_win['m2_judge_games']}误"
                      f"{behav_win['m2_judge_wrong_yes_games'] + behav_win['m2_judge_wrong_no_games']} | "
                      f"路线[A {behav_win['route_active_games']}"
                      f"/M1 {behav_win['route_m1_games']}"
                      f"/M2 {behav_win['route_m2_games']}"
                      f"·师行{behav_win['teacher_rows']}"
                      f"/命中{behav_win['teacher_hits']}] | "
                      f"循环 L1 {loop_events} L2 {loop_budget} 剪 {pruned_frac:.1%} 峰值 {max_turn_actions}", flush=True)
                # 二期 S1 行：辅助头损失 + 三路权重 α（3·softmax，[身份/类型/参数]，和为 3）
                _a = pathway_weights(train_state.params)
                print(f"  [S1] aux_loss {float(aux_loss):.4f}（标签覆盖 {aux_labeled_frac:.0%}）| "
                      f"α 身份/类型/参数 {_a[0]:.2f}/{_a[1]:.2f}/{_a[2]:.2f} | "
                      f"身份 dropout p={args.identity_dropout}", flush=True)
                print(f"  [S3] mask_aux_loss {float(mask_loss):.4f} | 正样本率 {mask_pos_rate:.1%} | "
                      f"计 loss 行 {mask_valid_rows} | fixable→可用 {fixable_to_usable:.1%} | "
                      f"coef {args.mask_aux_coef}", flush=True)
                if args.gate_aux_coef > 0.0:
                    print(f"  [G] gate_aux_loss {float(gate_loss):.4f} | 判对率 {float(gate_acc):.1%} | "
                          f"正样本率 M1 {gate_m1_pos_rate:.1%} / M2 {gate_m2_pos_rate:.1%} | "
                          f"计 loss 行 {gate_labeled_rows} | coef {args.gate_aux_coef} "
                          f"(pos_weight {args.gate_pos_weight_m1:g}/{args.gate_pos_weight_m2:g})", flush=True)
                # P2 单步教师（2026-12-07）：CE / 教师行 argmax 命中率 / 计 CE 行数（仅 P2 跑显示）
                if args.teacher_bc_coef > 0.0:
                    print(f"  [T] teacher_bc_loss {float(teacher_loss):.4f} | 行命中率 {float(teacher_hit):.1%} | "
                          f"计 CE 行 {teacher_rows} | coef {args.teacher_bc_coef}", flush=True)
                # 2026-12-11 红族离线 BC 辅助（与绿 M3 教师 CE 同 loss 一起生效）
                if args.red_bc_coef > 0.0 and red_bc is not None:
                    print(f"  [R] red_bc_loss {float(red_bc_loss):.4f} | BC 命中率 {float(red_bc_hit):.1%} | "
                          f"样本 {int(red_bc['target'].shape[0])} | coef {args.red_bc_coef}", flush=True)
                # 自锚（2026-12-11 红；2026-12-12 扩蓝）：每个启用的锚一行 [A]——更新前漂移读数（本窗口
                # 采样时）+ loss 侧读数（口径同 [R]/[T]）。红那行与扩蓝之前逐字相同。
                for _fam in anchor_fams_on:
                    _s = anchor_stat[_fam]
                    print(f"  [A] {_fam}_anchor 更新前 KL {_s['kl_pre']:.4f} / argmax 一致 "
                          f"{_s['hit_pre']:.1%} | loss 侧 KL {_s['kl']:.4f} / "
                          f"{_s['hit']:.1%} | 锚行 {_s['rows']} | coef {_s['coef']}"
                          f" | 卡组 {_s['theme']}", flush=True)
                # 对手池轮换证据（2026-11-02 C 期）：累计来源分布单独成行——分主题/分快照
                # 可直接对账（与 stats.jsonl 的 oppPool 字段、info.opponentSource 同口径）
                if args.opponent_pool != "current" or args.fsp:
                    dist = " ".join(f"{k}×{v}" for k, v in sorted(pool_env.source_counts.items()))
                    print(f"  [对手池] opponentSource 累计: {dist}"
                          + (" | fsp=true" if args.fsp else ""), flush=True)
                # v25 2026-12-04（--model-pool）：训练分布来源累计 + 分源战绩，和控制台同屏可读；
                # 与 stats.jsonl 的 modelPool 字段同源（random30/doped:* 不复用 6 格评估读数）
                if args.model_pool != "theme":
                    dist = " ".join(f"{k}×{v}" for k, v in sorted(env.model_pool_counts.items()))
                    rec = " ".join(f"{k} {w}/{g}" for k, (w, g) in sorted(model_pool_wins.items()))
                    print(f"  [模型卡组池] 来源累计: {dist} | 分源胜/局: {rec}", flush=True)

            # ==================== 评估（复用训练 env；进行中的对局被打断） ====================
            if update % eval_every_updates == 0:
                # 快照池入池（2026-11-02 C 期）：每个评估点把当前策略参数快照进对手池
                # （环形保留最近 checkpoint_pool_size 份）——checkpoints/fsp 的历史对手来源
                ckpt_pool.add(f"step{global_step}", train_state.params)
                sp_win_rate = None
                if args.opponent == "selfplay":
                    # 口径 1：自对弈先手座次胜率（先后手失衡度量，非棋力——只记录不选点）
                    sp_win_rate, sp_wins, sp_losses, sp_draws, sp_avg_len, _, _ = evaluate_greedy(
                        jit_apply, train_state.params, env, args,
                        args.eval_episodes, opponent="selfplay",
                        )
                    write_eval_row("selfplay_first_seat", "", sp_win_rate, sp_wins, sp_losses,
                                   sp_draws, sp_avg_len, args.eval_episodes, update)
                # 口径 2（自对弈训练时）/ 唯一口径（simpleai 训练时）：vs 脚本主题卡组模型胜率
                # ——三主题口径（2026-11-02 C 期）：每主题各 eval_episodes 局，分主题胜率
                # 必印（防单主题退化被总胜率掩盖）；best 保存与早停按选择口径（下方 B4 块）
                # 评估模型侧卡组（2026-11-21）：默认 all=三预组都评 → 6 格标尺（模型执该套 ×
                # 该座位）全填；与 args.model_theme（训练口径）解耦，绿 bootcamp 也出 6 格，
                # 此时红/蓝格=未训练 floor，只作参照、不作验收
                eval_themes = parse_eval_themes(args.eval_theme)
                model_themes = eval_model_themes(args)
                eval_opponent = "simpleai" if args.opponent == "selfplay" else None
                if len(eval_themes) == 1 and len(model_themes) == 1:
                    win_rate, wins, losses_, draws, avg_length, theme_stats, cell_stats = evaluate_greedy(
                        jit_apply, train_state.params, env, args, args.eval_episodes,
                        opponent=eval_opponent, theme=eval_themes[0],
                        model_theme=model_themes[0],
                        )
                    # 单对分支：手工构造与 multi 同构的矩阵（键=唯一 (模型卡组, 对手主题) 对；
                    # 末位 len_sum 与 multi 同构，B2 矩阵行 avg_len 用）
                    _n = wins + losses_ + draws
                    _p1 = list(cell_stats.get((model_themes[0], 0), [0, 0, 0]))
                    _p2 = list(cell_stats.get((model_themes[0], 1), [0, 0, 0]))
                    matrix_stats = {(model_themes[0], eval_themes[0]):
                                    [wins, _n, _p1[0], _p1[1], _p2[0], _p2[1],
                                     avg_length * _n]}
                else:
                    win_rate, wins, losses_, draws, avg_length, theme_stats, cell_stats, matrix_stats = evaluate_greedy_multi(
                        jit_apply, train_state.params, env, args, args.eval_episodes,
                        opponent=eval_opponent, themes=eval_themes, model_themes=model_themes,
                        )
                for theme_key, t in sorted(theme_stats.items()):
                    if t[3] > 0:
                        write_eval_row("vs_script", theme_key, t[0] / t[3], t[0], t[1], t[2],
                                       t[4] / t[3], t[3], update)
                # 6 格行（2026-11-17 两阶段课程）：metric=vs_script_cell，theme=<key>/P1|P2，
                # 附门槛 threshold 与是否达标 pass——缺格不写（eval-theme 只评部分主题时按实有格计）
                cells_ok = None
                if cell_stats:
                    filled = {k: v for k, v in cell_stats.items() if v[1] > 0}
                    for (tk, seat), c in sorted(filled.items()):
                        thr = cell_threshold(tk, seat)
                        wr = c[0] / c[1]
                        write_eval_row("vs_script_cell", f"{tk}/P{seat+1}", wr, c[0], c[1] - c[0],
                                       0, c[2] / c[1], c[1], update,
                                       extra={"threshold": thr, "pass": None if thr is None else wr >= thr})
                # 矩阵行（2026-11-21）：metric=vs_script_matrix，theme=<模型色>|<对手色>，
                # extra 带 P1/P2 分座位 [胜, 局]——绿对红等单点对局训练内直接可追
                #（16 局/对，±12pp 噪声，看趋势不看点；粗测用 eval_matrix.py 200 局/对带 CI95）
                # avg_len：B2（2026-11-22）起写真值（该对平均决策步），不再恒 0.0
                for (mt_k, opp_k), m in sorted(matrix_stats.items()):
                    if m[1] > 0:
                        write_eval_row("vs_script_matrix", f"{mt_k}|{opp_k}", m[0] / m[1], m[0],
                                       m[1] - m[0], 0, m[6] / m[1], m[1], update,
                                       extra={"p1": [m[2], m[3]], "p2": [m[4], m[5]]})
                    cells_ok = (len(filled) == len(RED_CELL_BASELINES)
                                and all(c[0] / c[1] >= cell_threshold(*k) for k, c in filled.items()))
                # 实计局数：多模型卡组时 args.eval_episodes 只是每个 (模型卡组×对手主题)
                # 组合的基数，真实局数 = per_combo × 对手主题数 × 模型卡组数（旧写法
                # eval_episodes×主题数 在 3 模型卡组下会少报 2/3，6 格 n 与之一并不符）
                total_eval_eps = wins + losses_ + draws
                write_eval_row("vs_script", "ALL", win_rate, wins, losses_, draws,
                               avg_length, total_eval_eps, update)
                # 评估结果单独一行落盘（stats 写在 eval 前，混行 jsonl 不影响 tail）
                with open(log_dir / "stats.jsonl", "a", encoding="utf-8") as f:
                    f.write(json.dumps({
                        "update": update, "step": global_step, "eval": True,
                        "win_rate": win_rate,  # = vs SimpleAI 总胜率（选点口径）；自对弈口径见 sp_win_rate
                        "wins": wins, "losses": losses_, "draws": draws,
                        "win_rate_vs_theme": win_rate,
                        "theme_win_rates": {k: (t[0] / t[3]) for k, t in theme_stats.items() if t[3] > 0},
                        "cell_win_rates": {f"{k[0]}/P{k[1]+1}": (v[0] / v[1])
                                           for k, v in (cell_stats or {}).items() if v[1] > 0},
                        "cells_pass": cells_ok,  # 6 格全实有且全达标才 True；None=无格数据
                        "sp_win_rate": sp_win_rate,
                        "avg_length": avg_length,
                    }, ensure_ascii=False) + "\n")

                # 评估抢占了进行中的对局 → 所有 env 强制重开
                # 2026-12-05 修：carries 是 7 元组（第 7 位 info 供 rollout 的 cur_info 用），
                # 这里旧代码只写了 6 位 → 50k 评估后下一次 rollout 解包 7 失败（ValueError）。
                for env_id, e in enumerate(envs):
                    obs, info = e.reset()
                    carries[env_id] = [obs, init_rstate(args.rnn_type), 0.0, 0, 0.0,
                                       _seat_of(info), info]

                # 选择口径（判据单源 phase1_criterion；沿革见该文件头注）：
                # **17 格矩阵 Δ 的中位数**（P1 2026-11-25 best 选点——旧「最小 Wilson 下界」
                # 被 green|red/P1 结构性零胜格钉死致 best 冻结〔F1〕；更早「最小 margin=
                # 点估计差」在 24 局/格 σ_Δ≈14pp 下等于在噪声格里挑最幸运的〔A2 2026-11-24〕）；
                # 早停门 = training_gate（2026-11-22 稳健版原值迁入：覆盖齐 18 格且 Δ 中位数
                # ≥+5pp 且 Δ≥−5pp 格数 ≥16/18）；候选门 Δ≥−5pp 只作预警（extra.candidate_below）。
                # 认证口径（每格 Δ≥0+中位数≥+15pp+饱和格不退步）不在训练内跑——停训后
                # certify_phase1 按 200 局/格走 judge()。
                # best 选点（P1 2026-11-25）= select_value 的 17 常规格 Δ 中位数——旧口径
                # 最小 Wilson 下界被结构性零格（green|red/P1 恒 0 胜）钉死致 best 冻结（F1）；
                # 中位数单格不拖动（judge/training_gate/历史 best 均不动）。
                # 矩阵/基线无数据时回落旧链：6 格 Δ → 镜像 → 总胜率（行为同 2026-11-17 版）。
                # 选择值+门控分量（extra.cells/worst/delta_median/robust_cells）落 eval.jsonl。
                select_rate = win_rate
                select_label = "三主题总胜率"
                select_extra = None
                target_hit = select_rate >= args.target_win_rate
                matrix_cells = {}
                for (mt_k, opp_k), m in matrix_stats.items():
                    for seat, w_i, n_i in ((0, m[2], m[3]), (1, m[4], m[5])):
                        if n_i > 0 and (mt_k, opp_k, seat) in SCRIPT_MATRIX_BASELINES:
                            matrix_cells[(mt_k, opp_k, seat)] = (w_i, n_i)
                if matrix_cells:
                    # select_value 的返回契约是 (median_delta, worst)，
                    # 其中 worst = ((模型卡组, 对手主题, 座位), Δ)——**不是**一个三元格键。
                    # 2026-11-27 修复：旧代码按 worst_key[0]/[1]/[2] 取格键，18 格齐备的
                    # 首次全三主题评估一落地就 IndexError（red 50k eval 现场复现，
                    # 三个教师 run 均会撞上；单主题评估因覆盖不齐走 None 分支未暴露）。
                    sel_val, worst = select_value(matrix_cells)
                    gate = training_gate(matrix_cells)
                    cand = candidate_gate(matrix_cells)
                    select_rate = sel_val if sel_val is not None else win_rate
                    select_label = "17格中位Δ(P1)"
                    target_hit = gate["pass"]
                    select_extra = {"cells": len(matrix_cells),
                                    "worst": (f"{worst[0][0]}|{worst[0][1]}/P{worst[0][2]+1}"
                                              if worst else None),
                                    "worst_delta": (round(worst[1], 4) if worst else None),
                                    "delta_median": (round(gate["median_delta"], 4)
                                                     if gate["median_delta"] is not None else None),
                                    "robust_cells": gate["robust_cells"],
                                    "candidate_below": [f"{k[0]}|{k[1]}/P{k[2]+1}" for k in cand["below"]],
                                    "gate": gate["reason"]}
                    med_txt = (f"{gate['median_delta']*100:+.1f}pp" if gate["median_delta"] is not None else "—")
                    print(f"  门控（训练内稳健口径·不作达标依据）: Δ中位数 {med_txt}、"
                          f"Δ≥−5pp 格数 {gate['robust_cells']}/{len(matrix_cells)}"
                          f"；候选门预警 {len(cand['below'])} 格")
                elif cell_stats:
                    # 6 格回落：门槛=同格脚本基线（A2 同步，Δ≥0 语义；旧 +15pp 口径废弃）
                    margins = [c[0] / c[1] - cell_threshold(*k)
                               for k, c in cell_stats.items()
                               if c[1] > 0 and cell_threshold(*k) is not None]
                    if margins:
                        select_rate = min(margins)
                        select_label = "6格最小Δ"
                    target_hit = cells_ok is True  # 六格全实有且全达标才算命中
                elif args.model_theme in theme_stats and theme_stats[args.model_theme][3] > 0:
                    t = theme_stats[args.model_theme]
                    select_rate = t[0] / t[3]
                    select_label = f"镜像({args.model_theme})胜率"
                    target_hit = select_rate >= args.target_win_rate
                write_eval_row("selector", select_label, select_rate, 0, 0, 0, 0.0, 0, update,
                               extra=select_extra)
                print(f"  选点口径: {select_label} = {select_rate*100:.1f}%"
                      f"（target {'命中' if target_hit else '未达'} {args.patience} 连击早停）")

                if select_rate > best_win_rate:
                    best_win_rate = select_rate
                    save_model("best", {
                        "step": global_step, "update": update,
                        "win_rate": select_rate, "select_label": select_label,
                        "wins": wins, "draws": draws,
                        "avg_length": avg_length,
                        "baseline_era": BASELINE_ERA,  # 判据/基线纪元戳（旧 era 的 best 作废）
                    })
                    print(f"✓ New best model saved → {log_dir / 'best'} ({select_label}={select_rate*100:.1f}%)\n", flush=True)

                # 早停检查（命中口径见上方 select 计算；阶段二=六格全达标，阶段一=镜像 ≥75%）
                if target_hit:
                    patience_counter += 1
                    print(f"✓ Target reached! ({patience_counter}/{args.patience})\n")
                    if patience_counter >= args.patience:
                        print(f"{'='*80}")
                        print(f"Training complete! {select_label} = {select_rate:.3f} 达标 ×{args.patience}")
                        print(f"{'='*80}\n")
                        break
                else:
                    patience_counter = 0

            # ==================== 保存 last（固定目录覆盖，不再堆积 checkpoint_N） ====================
            if update % save_every_updates == 0:
                save_model("last", {"step": global_step, "update": update,
                                    "episodes": len(episode_returns)})
                print(f"✓ Last model saved → {log_dir / 'last'} (step {global_step})\n", flush=True)

    except KeyboardInterrupt:
        print("\n[!] 用户中断（Ctrl+C）——正在关闭 Unity 进程...")
        raise
    finally:
        # 任何退出路径都收口：留存最新权重、杀 Unity 进程、清 pidfile（否则下次运行卡工程锁）
        if global_step > 0:
            save_model("last", {"step": global_step, "update": num_updates_reached,
                                "episodes": len(episode_returns), "note": "exit-save"})
        for e in envs:
            e.close()
        print("[✓] Environments closed.", flush=True)

    # 最终评估（三主题口径：每主题 50 局；单主题口径保持 100 局）
    # 评估模型侧卡组同训练内口径（2026-11-21）：eval_model_themes(args)，默认三套都评
    eval_themes = parse_eval_themes(args.eval_theme)
    model_themes = eval_model_themes(args)
    final_eps = 50 if len(eval_themes) > 1 else 100
    print(f"\n{'='*80}")
    print(f"Final Evaluation ({final_eps} episodes/theme × {len(eval_themes)} themes"
          f" × {len(model_themes)} model decks):")
    print(f"{'='*80}")
    # 训练 env 已关闭 → 临时再开一个（进程会重新拉起）
    eval_env = TideEnv(
        unity_path=args.unity_path,
        project_path=args.project_path,
        max_steps=args.max_episode_steps,
        opponent=args.opponent,
        model_theme=args.model_theme,
        startup_timeout=args.startup_timeout,
        step_timeout=args.step_timeout,
    )
    try:
        if args.opponent == "selfplay":
            sp_wr, sp_w, sp_l, sp_d, sp_len, _, _ = evaluate_greedy(
                jit_apply, train_state.params, eval_env, args,
                num_episodes=20, opponent="selfplay",
            )
            write_eval_row("final_selfplay_first_seat", "", sp_wr, sp_w, sp_l, sp_d,
                           sp_len, 20, num_updates_reached)
        eval_opponent = "simpleai" if args.opponent == "selfplay" else None
        if len(eval_themes) == 1 and len(model_themes) == 1:
            # 单主题分支：evaluate_greedy 返回 7 元组（无 matrix_stats）——本分支原本正确，
            # 勿随 multi 分支的 8 元组修复改动（2026-11-24 A2 曾误改后回退）。
            final_win_rate, wins, losses_, draws, avg_length, _theme_stats, _cells = evaluate_greedy(
                jit_apply, train_state.params, eval_env, args, num_episodes=final_eps,
                opponent=eval_opponent, theme=eval_themes[0],
                model_theme=model_themes[0],
            )
        else:
            # A2（2026-11-24）修复收尾解包 bug：evaluate_greedy_multi 返回 8 元组（含
            # matrix_stats），旧按 7 元组解包——任何跑完的 run 都在收尾评估处抛 ValueError。
            (final_win_rate, wins, losses_, draws, avg_length,
             _theme_stats, _cells, _matrix) = evaluate_greedy_multi(
                jit_apply, train_state.params, eval_env, args, num_episodes=final_eps,
                opponent=eval_opponent, themes=eval_themes, model_themes=model_themes,
            )
        # 实计局数（多模型卡组时 final_eps 只是每组合基数；旧写法会少报局数）
        write_eval_row("final_vs_script", "ALL", final_win_rate, wins, losses_, draws,
                       avg_length, wins + losses_ + draws, num_updates_reached)
        for (tk, seat), c in sorted((_cells or {}).items()):
            if c[1] > 0:
                thr = cell_threshold(tk, seat)
                write_eval_row("final_vs_script_cell", f"{tk}/P{seat+1}", c[0] / c[1], c[0],
                               c[1] - c[0], 0, 0.0, c[1], num_updates_reached,
                               extra={"threshold": thr, "pass": None if thr is None else c[0] / c[1] >= thr})
    finally:
        eval_env.close()

    elapsed_total = time.time() - start_time
    skill_label = "vs 脚本主题卡组棋力口径" if args.opponent == "selfplay" else args.opponent
    print(f"\n{'='*80}")
    print(f"Training finished!")
    print(f"  Total time: {elapsed_total/3600:.2f} hours")
    # best_win_rate 初值 = −inf（2026-11-20）：本次 run 没跑到任何评估点时不能打印 −inf%
    best_txt = "无评估点，未存 best" if best_win_rate == -float("inf") else f"{best_win_rate*100:.1f}%"
    print(f"  Best win rate ({skill_label}): {best_txt}")
    print(f"  Final win rate ({skill_label}): {final_win_rate*100:.1f}%")
    print(f"{'='*80}\n")


if __name__ == "__main__":
    args = Args()

    # CLI（2026-10-30 新增 --model-theme：红·快攻镜像训练口径；2026-11-02 新增
    # --shaping-lambda：λ=0 基线开关 + C 期对手池/评估三主题四参数；
    # 其余超参仍走 TIDE_TRAIN_OVERRIDE 环境变量 JSON，见下）
    import argparse
    parser = argparse.ArgumentParser(description="Tide PPO 训练（桥接 Unity batchmode）")
    parser.add_argument("--model-theme", default="",
                        help="vs 脚本口径下模型侧卡组：red/green/blue 固定该主题整组；"
                             "all=每局三预组随机（2026-11-17 一期课程：AI 执三套都比脚本强）；"
                             "空=Cards 随机 30")
    parser.add_argument("--model-doped", default="",
                        help="掺卡口径（2026-11-17 阶段二）：命中主题一侧 = 整组每种 −1 + 训练池随机补足"
                             "（红 30→25+5）；优先级高于 --model-theme；空=旧行为")
    parser.add_argument("--model-pool", default=None, choices=MODEL_POOL_MODES,
                        help="训练分布·模型侧卡组池（v25 2026-12-04，**延后项**；默认 theme=旧行为）："
                             "random=每局训练池随机 30；mixed=每局 25%% 纯随机 30 + 75%% 掺卡"
                             "（红/绿/蓝各 25%%）。**启用前置=三预组达到 §1.2（红/蓝 ≥ 脚本+15pp、"
                             "绿 parity）；未达线不要开**。与 --model-theme/--model-doped/--green-prefix "
                             "互斥；只对 --opponent simpleai；评估仍用三预组（--eval-model-theme all）")
    parser.add_argument("--shaping-lambda", type=float, default=None,
                        help="塑形 λ 显式覆盖（默认不变）：0 = 关闭塑形——非终局奖励恒 0，"
                             "只留终局 ±1（λ=0 基线消融。旧口径 λ=0 发不下去、Unity 缺省回落 "
                             "0.005，塑形关不掉；现经 shapingSet=1 显式协议下发，含 0）")
    parser.add_argument("--gae-lambda", type=float, default=None,
                        help="GAE λ 显式覆盖（S3-5 2026-11-26：默认已改 0.98，"
                             "不再跑 0.95/0.98 两臂——本旗标仅作回退/历史对照手段，如 0.95）。"
                             "0.98=信用窗口 1/(1-γλ)≈50 步 > 折叠后跨度 22；优先于 TIDE_TRAIN_OVERRIDE 的同名字段；须 0<λ<1")
    parser.add_argument("--clip-coef", type=float, default=None,
                        help="PPO 截断系数 ε（2026-12-04 晚验证期：默认 0.2，可试 0.4——"
                             "放宽后 ratio∈[1−ε,1+ε] 被截掉的样本重新有梯度，单次 update 有效步长变大；"
                             "代价是方差↑。看 approx_kl（>0.05 视为过大）与 entropy 是否塌）。须 0<ε<1")
    parser.add_argument("--opponent-pool", default=None, choices=POOL_MODES,
                        help="对手池（2026-11-02 C 期，只改「和谁打」不动 obs/奖励/网络/卡表）："
                             "current=旧行为同策略自对弈（默认）；themes=三预组整组轮换"
                             "（SimpleAI+AutoMatch 配套策略脚本）；checkpoints=历史快照池当对手；"
                             "mixed=按 --pool-weights 加权混合。采样点=每次 reset，"
                             "info.opponentSource 标注来源")
    parser.add_argument("--pool-weights", default=None,
                        help="mixed 模式权重，逗号三项 current,themes,checkpoints（默认 0.5,0.25,0.25）")
    parser.add_argument("--fsp", action="store_true",
                        help="fictitious self-play：对手=快照池均匀随机旧策略（排除最新一份），"
                             "等价 --opponent-pool checkpoints 的 FSP 口径；日志标注 fsp=true")
    parser.add_argument("--eval-theme", default=None,
                        help="评估基准主题：空串=三主题各 50 局输出分主题胜率（默认）；"
                             "red=单主题；red,green=逗号列表。早停/best 按选择口径（P1 2026-11-25=17格矩阵Δ中位数）")
    parser.add_argument("--eval-model-theme", default=None,
                        help="评估局模型侧卡组（2026-11-21 与训练口径解耦）：all=三预组都评"
                             "（默认，6 格标尺全填，绿 bootcamp 也出 6 格）；"
                             "空串=回落 --model-theme（旧行为）；red/green/blue=只评该套")
    parser.add_argument("--no-prune", action="store_true",
                        help="关闭 L3-A 循环空转步剪枝（循环治理 §5.4 回滚开关："
                             "收口回合的步重新进 PPO 批次——环境异常误报时退回旧行为用）")
    parser.add_argument("--init-params", default="",
                        help="热启动参数：run 目录（取其 params.msgpack）或 .msgpack 路径；"
                             "只载权重、不载优化器状态（2026-11-20 §4.6 环境修正后续训用）。"
                             "二期 S1-5（2026-11-26）起为形状匹配合并：同名同形状的叶子继承旧权重、"
                             "其余保留本次初始化，启动时打印 loaded/fresh 清单")
    parser.add_argument("--identity-dropout", type=float, default=None,
                        help="身份通路训练期 dropout 概率 p（二期 S1-2；v25 2026-12-04 去背卡默认 "
                             "0.5，旧默认 0.1）；0 = 关闭（身份 Embed 恒等进入，消融用）。"
                             "优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--picks-mode", default=None, choices=("macro", "step", "both"),
                        help="目标拾取行模式（二期 S2a v22，默认 macro）：macro=多步计划只产选项"
                             "提交行（一次完成）；step=A6 逐步行（现状）；both=并存（仅诊断）。"
                             "优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--mask-aux-coef", type=float, default=None,
                        help="动作预测 S3 辅助头权重（v23 2026-11-29，默认 0.1）：每手牌"
                             "「同座次下一步是否可用」的 masked BCE，只进 loss；0 = 关闭。"
                             "优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--keep-aux-coef", type=float, default=None,
                        help="keep-set 辅助头权重（v24 P2 2026-12-01，默认 0.1）：每手牌"
                             "「是否属当前段 keep 集」的 masked BCE（标签源 C# GreenPlan.BuildKeepSet），"
                             "只进 loss；0 = 关闭。优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--belief-aux-coef", type=float, default=None,
                        help="信念头权重（信念批次 2026-12-04，默认 0.1）：对手下一张类别 CE + 对手"
                             "隐藏手牌/牌库卡名 multi-label BCE，只进 loss、不进 reward/观测；"
                             "0 = 关闭。优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--gate-aux-coef", type=float, default=None,
                        help="判别闸辅助 BCE 头权重（2026-12-07，默认 0=关）：两列 [M1 可开, M2 可开]"
                             "的 masked BCE（标签 info.m1KeyReady/m2KeyReady），只进 loss、不进 reward；"
                             "做对照跑时再开。优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--gate-pos-weight-m1", type=float, default=None,
                        help="判别闸 M1 列的正类权重（默认 1.0）；M1 可开率 ~79%%（多数类），"
                             "调低正类权重可压「全答开」的常数解")
    parser.add_argument("--gate-pos-weight-m2", type=float, default=None,
                        help="判别闸 M2 列的正类权重（默认 1.0）；M2 可开率 ~26%%（少数类），"
                             "调高正类权重可压「全答不开」的常数解")
    parser.add_argument("--teacher-bc-coef", type=float, default=None,
                        help="单步教师 CE 权重（P2 2026-12-07 建，默认 0=关）：teacherRow≥0 的步对"
                             "动作 logits 的多类 CE（教师行=M3 setup 链下一步，标签源 C# GreenStepTeacher.TryNextM3，"
                             "开关 TIDE_M3_TEACHER=1，经 info.teacherRow 下发），只进 loss、不进 reward；"
                             "P2（M1/M2）跑过 0.2；2026-12-10 M3 两段课程跑 0.1。"
                             "优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--red-anchor-params", default=None,
                        help="红自锚的冻结参照策略（2026-12-11；run 目录或 params.msgpack，须与当前"
                             "网络逐叶同形状——不符直接拒跑）。锚=在模型执 --red-anchor-theme 卡组的"
                             "学习者步上把策略拉回该参照（RL 策略自身，不是脚本）；与 --red-anchor-coef 配合，"
                             "默认关。优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--red-anchor-coef", type=float, default=None,
                        help="红自锚权重（默认 0=关）：锚行上前向 KL(π_ref‖π_θ)·coef 进 loss"
                             "（带 rollout 的真实 incoming rstate 与身份 dropout 乘子）。>0 须同时给"
                             " --red-anchor-params。优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--red-anchor-theme", default=None,
                        help="红自锚锚定的模型卡组主题（默认 red；可选 red/green/blue）。"
                             "优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--blue-anchor-params", default=None,
                        help="蓝自锚的冻结参照策略（2026-12-12；run 目录或 params.msgpack，须与当前"
                             "网络逐叶同形状——不符直接拒跑）。机制同 --red-anchor-*；参照来源不同：蓝没有"
                             " RL 专项，用「脚本蓝局 → 行为克隆 → 蓝专精 RL」得到的策略。可与红锚同时开，"
                             "不同族不可锚同一卡组。优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--blue-anchor-coef", type=float, default=None,
                        help="蓝自锚权重（默认 0=关）：模型执 --blue-anchor-theme 卡组的学习者步上"
                             "前向 KL(π_ref‖π_θ)·coef 进 loss（带 rollout 的真实 incoming rstate 与身份"
                             " dropout 乘子）。>0 须同时给 --blue-anchor-params。"
                             "优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--blue-anchor-theme", default=None,
                        help="蓝自锚锚定的模型卡组主题（默认 blue；可选 red/green/blue）。"
                             "优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--green-anchor-params", default=None,
                        help="绿自锚的冻结参照策略（2026-12-13；run 目录或 params.msgpack，须与当前"
                             "网络逐叶同形状——不符直接拒跑）。机制同 --red-anchor-*；用途 = 拉蓝的同时按住绿"
                             "（参照 = 一份绿够好的混训权重，通常与红锚同指起点）。可与红、蓝锚同时开，"
                             "三族不可锚同一卡组。优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--green-anchor-coef", type=float, default=None,
                        help="绿自锚权重（默认 0=关）：模型执 --green-anchor-theme 卡组的学习者步上"
                             "前向 KL(π_ref‖π_θ)·coef 进 loss（带 rollout 的真实 incoming rstate 与身份"
                             " dropout 乘子）。>0 须同时给 --green-anchor-params。"
                             "优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--green-anchor-theme", default=None,
                        help="绿自锚锚定的模型卡组主题（默认 green；可选 red/green/blue）。"
                             "优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--key-mask-expand", type=int, default=None,
                        help="key 铺地行退火·窄禁段长（v24 P2，默认 50000）：step<该值只禁"
                             "「烧手里最后一张归根/阿格洛斯」（动作特征 [8]==2）。0=与 until 对齐语义见 until")
    parser.add_argument("--key-mask-until", type=int, default=None,
                        help="key 铺地行退火·全禁终点（v24 P2，默认 100000）：expand..until 禁整个"
                             " keep 集（[8]>=1），until..until+release 线性放开；<=0 = 整项关闭")
    parser.add_argument("--key-mask-release", type=int, default=None,
                        help="key 铺地行退火·放开窗长（v24 P2，默认 50000）：被禁行按比例随机解禁")
    parser.add_argument("--hero-deadline-lambda", type=float, default=None,
                        help="K1 时限奖励 λ（默认 0=关）：阿格洛斯真正落地时按全局回合刻度付款，"
                             "≤5 全款（T5：先手全局5/后手全局6）/ 6 半价 / ≥7 零（款=λ×卡价）；绿 T5 判定跑用 0.05。"
                             "优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--green-prefix", type=int, default=None,
                        help="G2-a 绿座位脚本前缀重放（默认 0=关；规划 §5A.3 ①）：>0 时模型座=绿的局，"
                             "脚本先打到「Payoff 可完成态」再交棒模型，上限=该值个模型回合；"
                             "评估/探针不带（部署口径=自然起局）。")
    parser.add_argument("--green-prefix-mode", type=int, default=None, choices=(0, 1, 2, 3, 4),
                        help="G2 前缀交棒档（默认 0；须配合 --green-prefix>0）：0=整段 Payoff 交模型选"
                             "（G2-a 口径）；1=交棒前先跑「归根前」Setup（沃土/精灵/献/精灵减费），"
                             "模型自己打 归根→重铺→阿格洛斯（G2-b）；2=T4 相位起手交棒（G2-c）；"
                             "3=T5 定点交棒（先手全局 T5 / 后手 T6，key 掩码走 info.mGreenKeys，"
                             "Python 侧按掩码换种子重采——2026-12-04 绿×红倒序课程第一档）；"
                             "4=M1–M3 全代打（2026-12-10：脚本整线打到阿格洛斯落地后的下一个自己回合"
                             "才交棒，对全部对手主题生效，--green-prefix 须 ≥7；与游戏内 "
                             "RouteProxyAiDriver 同一条判据 GreenPlan.RouteProxyDrives）。")
    parser.add_argument("--green-prefix-prob", type=float, default=None,
                        help="混合课程（2026-12-03，默认 1.0=每局都带前缀）：<1 时每局 reset 掷一次，"
                             "未命中按自然起局——纯前缀训练会让入口退化（20k 实测 M2 53.9→41.2%%）。")
    parser.add_argument("--green-guide-steps", type=int, default=None,
                        help="P0 引导（2026-12-04 §16，默认 0=关）：前 N 步训练里，绿 T5 窗口第一动作"
                             "只露「沃土」行（+EndTurn）——随机初策略在「不打沃土不许献 + 沃土不可当土地烧」"
                             "双闸下只能空过（20k 实测 1/36 胜）。到 N 步自动退火回全表（回滚=0 或不传）。")
    parser.add_argument("--green-guide-mode", type=int, default=None, choices=(0, 1, 2, 3, 4, 5),
                        help="P0 引导档（默认 1，仅 --green-guide-steps>0 时生效）："
                             "1=T5 沃土首步 / 2=沃土 + 铺到 11（第二段；沃土打完池还 <11 时只露铺地行） / "
                             "3=只教 M1/M2（T5 的献/归根/铺地/沃土不引导，M3 交模型自己学；"
                             "刻度 3 的补归根保留） / "
                             "4=M3 完整档（2026-12-10：刻度 ≥5 按 M3 单步教师的下一步收表——沃土/铺地/献/归根"
                             "四段 + 尾段阿格洛斯或小精灵；教师给不出步就不收表、绝不造空表） / "
                             "5=M2+M3 完整档（2026-12-10：刻度 3 按 M2 教师收表、刻度 ≥5 按 M3 教师） / 0=关。")
    parser.add_argument("--green-guide-prob", type=float, default=None,
                        help="引导局占比（2026-12-05，默认 1.0=每局都引导）：<1 时每局 reset 掷一次，"
                             "未命中本局 greenGuide=0（混合课程）。单行引导下被引导步 logprob≈0、没有策略梯度，"
                             "纯引导会把 Setup 学会；<1 让一部分局无引导探索，策略才学得会沃土/牺牲/归根。须在 (0,1]。")
    parser.add_argument("--green-guide-prob-end", type=float, default=None,
                        help="引导局占比退火终点（2026-12-06，默认 None=不退化）：按 global_step/"
                             "--green-guide-steps 把 --green-guide-prob 线性降到该值；须在 (0,1]。")
    parser.add_argument("--lr", type=float, default=None,
                        help="学习率显式覆盖（默认 2.5e-4；P8 2026-12-04：热启动续训用 5e-5 防策略被冲掉）。"
                             "优先于 TIDE_TRAIN_OVERRIDE 的同名字段；须 >0")
    parser.add_argument("--no-anneal-lr", action="store_true",
                        help="关闭学习率线性衰减（P8 2026-12-04：热启动续训用——fresh Adam + 衰减表会让"
                             "中后段学习率趋 0，续训 20k 时策略几乎不动）")
    parser.add_argument("--green-require-keys", type=int, default=None,
                        help="G2-T5 key 掩码过滤（2026-12-04，默认 0=不过滤）：配 --green-prefix-mode 2/3，"
                             "交棒时 info.mGreenKeys 不满足掩码就换种子重开。位：1=归根在手 / 2=阿格洛斯在手 / "
                             "4=阿格洛斯在池或墓 / 8=小精灵在手 / 16=沃土在手 / 32=池地 ≥6 / 64=大哥在手/池/墓任一（交棒局面质量闸，"
                             "2026-12-04 晚加——池 3~5 的局沃土付不出，引导无从谈起）/ "
                             "128=先手 T1 线完成 / 256=先手 T3 线完成（地 ≥7） / 512=后手 T2 线完成 / 1024=后手 T4 线完成（地 ≥10）。"
                             "2026-12-05：4096=M2 交接质量闸（OpenT4 宏可启动：沃土+归根在手、献后付得起、本回合未打沃土）。"
                             "2026-12-05 起 128/256/512/1024 是**持久段完成位**（跨回合保留；旧实现读的标志从未赋值且每回合被清 → 四位恒 0）。"
                             "推荐：M3 先手 465（1+16+64+128+256）、后手 1601（1+64+512+1024）；M2 先手 4224（128+4096）、后手 4608（512+4096）。"
                             "后者用 --green-require-keys-p2。")
    # 2026-12-05 修：本参数原先在 parse_args() 之后才 add_argument → CLI 传它直接
    # “unrecognized arguments”，后手闸实际只能用 TIDE_TRAIN_OVERRIDE 注入。现与先手闸同批注册。
    parser.add_argument("--green-require-keys-p2", type=int, default=None,
                        help="后手（P2）专用的 key 掩码（2026-12-04 深夜，用户口径：先后手两套操作）；0=后手不设闸。"
                             "位同上；后手推荐 1601（1 归根在手 + 64 大哥任一 + 512 后手 T2 完成 + 1024 后手 T4 完成(地≥10)）。")
    parser.add_argument("--opponent-theme", default=None, choices=("red", "green", "blue"),
                        help="训练对手主题（默认随机；G2-a 判定跑钉 red）：经 reset 协议 theme 每局下发，"
                             "仅 vs 脚本口径生效。")
    parser.add_argument("--chain-reward-lambda", type=float, default=None,
                        help="链进度势能 λ（P0 2026-11-29 恢复 S3-3，默认 0=关）：绿 T5 判定跑用 0.1；"
                             "r += λ·Δ(里程碑闩位加权)，per 座次只增不减。"
                             "优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--mask-shaping-lambda", type=float, default=None,
                        help="动作预测 S4 mask 事件奖励 λ（v23 2026-11-29 晚，默认 0.002）："
                             "解锁 +w / 打出 +w（各按卡内容全价），留着不加不减；0 = 关闭（回滚对照）。"
                             "优先于 TIDE_TRAIN_OVERRIDE 的同名字段")
    parser.add_argument("--opponent", default=None, choices=("selfplay", "simpleai", "script"),
                        help="对手位口径（A1 2026-11-24 回到一期训练目标）：一期验收只认 simpleai"
                             "（script=simpleai 别名，进协议前归一）；优先于 TIDE_TRAIN_OVERRIDE——"
                             "11-23 起 17 个 run 全带 --model-theme all 却唯独缺这个参数，人眼看 "
                             "config 看不出漂移，只能显式指定+落判据块+硬闸断言")
    cli = parser.parse_args()
    args.model_theme = cli.model_theme
    args.model_doped = cli.model_doped
    if cli.model_pool is not None:
        args.model_pool = cli.model_pool
    if cli.init_params:
        args.init_params = cli.init_params
    if cli.no_prune:
        args.prune_loop_steps = False

    # 对手池/评估 CLI 解析（在 TIDE_TRAIN_OVERRIDE 之后应用：命令行显式指定优先）
    if cli.opponent_pool is not None:
        args.opponent_pool = cli.opponent_pool
    if cli.pool_weights is not None:
        try:
            args.pool_weights = tuple(float(x) for x in cli.pool_weights.split(","))
        except ValueError:
            raise SystemExit(f"[!] --pool-weights 须为逗号分隔三项数字，得到 {cli.pool_weights!r}")
    if cli.eval_theme is not None:
        args.eval_theme = cli.eval_theme
    if cli.eval_model_theme is not None:
        args.eval_model_theme = cli.eval_model_theme
        # 非法值在启动时就响亮失败（否则一路跑到 Unity 侧才回落成随机卡组）
        emt = args.eval_model_theme.strip()
        if emt not in ("", "all") and emt not in THEME_KEYS:
            raise SystemExit(f"[!] --eval-model-theme 只能是 all / 空串 / {list(THEME_KEYS)}，"
                             f"得到 {cli.eval_model_theme!r}")
    if cli.fsp:
        args.fsp = True
    if args.opponent_pool not in POOL_MODES:
        raise SystemExit(f"[!] 未知 opponent-pool: {args.opponent_pool}（可选 {POOL_MODES}）")
    w = tuple(args.pool_weights)
    if len(w) != 3 or abs(sum(w) - 1.0) > 1e-6 or min(w) < 0:
        raise SystemExit(f"[!] pool_weights 须为三项非负且和为 1（current,themes,checkpoints），得到 {w}")

    # 从环境变量读取（如果有）
    args.unity_path = os.environ.get("UNITY_PATH") or args.unity_path
    args.project_path = os.environ.get("TIDE_PROJECT_PATH") or args.project_path

    # 超参覆盖（JSON dict 合并进 Args，键须与 dataclass 字段同名）——
    # verify 短跑 / 超参实验不再临时手改数据类（此前 verify_small 即手改产物）：
    #   $env:TIDE_TRAIN_OVERRIDE='{"exp_name":"verify_reward_fix","total_timesteps":300000}'
    overrides = json.loads(os.environ.get("TIDE_TRAIN_OVERRIDE") or "{}")
    for k, v in overrides.items():
        if not hasattr(args, k):
            raise SystemExit(f"[!] TIDE_TRAIN_OVERRIDE 含未知字段: {k}")
        setattr(args, k, v)

    # --shaping-lambda 在 overrides 之后应用：命令行显式指定优先于环境变量 JSON
    if cli.shaping_lambda is not None:
        args.reward_lambda = cli.shaping_lambda

    # --gae-lambda（S3-5 2026-11-26）同理：命令行显式指定优先于 TIDE_TRAIN_OVERRIDE
    #（优先级 CLI > env > 默认；0.95 回退/历史对照走本参数）；须 0<λ<1——λ≤0 退化为无
    # advantage 平滑、λ≥1 非标准 GAE，越界在此响亮失败（否则错误口径静默跑完整个 run）
    if cli.gae_lambda is not None:
        args.gae_lambda = cli.gae_lambda
    if not 0.0 < args.gae_lambda < 1.0:
        raise SystemExit(f"[!] gae_lambda 须在 (0, 1) 内，得到 {args.gae_lambda}")

    # --clip-coef（2026-12-04 晚验证期）：命令行优先；须 0<ε<1（ε≥1 等于不截断，
    # 4 epoch 复用同批样本时会退化成大步长 SGD）
    if getattr(cli, "clip_coef", None) is not None:
        args.clip_coef = cli.clip_coef
    if not 0.0 < args.clip_coef < 1.0:
        raise SystemExit(f"[!] clip_coef 须在 (0, 1) 内，得到 {args.clip_coef}")

    # --identity-dropout 同理（二期 S1-2）：命令行显式指定优先于 TIDE_TRAIN_OVERRIDE；
    # p 须在 [0, 1)——p=1 会让乘子的 1/(1-p) 除零，p<0 无意义，统一在这里响亮失败
    if cli.identity_dropout is not None:
        args.identity_dropout = cli.identity_dropout
    if not 0.0 <= args.identity_dropout < 1.0:
        raise SystemExit(f"[!] identity_dropout 须在 [0, 1) 内，得到 {args.identity_dropout}")

    # --picks-mode（二期 S2a，v22）：命令行显式指定优先于 TIDE_TRAIN_OVERRIDE；非法值在此
    # 响亮失败（打到 Unity 才回落 = 整个 run 白跑错口径）
    if cli.picks_mode is not None:
        args.picks_mode = cli.picks_mode
    if args.picks_mode not in ("macro", "step", "both"):
        raise SystemExit(f"[!] picks_mode 须为 macro/step/both，得到 {args.picks_mode!r}")

    # --mask-aux-coef（动作预测 S3，v23 2026-11-29）：命令行优先；须 ≥0（0 = 关闭该辅助任务）
    if cli.mask_aux_coef is not None:
        args.mask_aux_coef = cli.mask_aux_coef
    if args.mask_aux_coef < 0.0:
        raise SystemExit(f"[!] mask_aux_coef 须 ≥0，得到 {args.mask_aux_coef}")

    # v24 P2（2026-12-01）：keep-set 头权重 + key 铺地行退火三段表——命令行优先；
    # expand 须 ≤ until（窄禁段不长于全禁终点）；until<=0 = 整项关闭（回滚口径）
    if cli.keep_aux_coef is not None:
        args.keep_aux_coef = cli.keep_aux_coef
    if args.keep_aux_coef < 0.0:
        raise SystemExit(f"[!] keep_aux_coef 须 ≥0，得到 {args.keep_aux_coef}")
    # --belief-aux-coef（信念批次 2026-12-04）：命令行优先；须 ≥0（0 = 关闭信念头）
    if cli.belief_aux_coef is not None:
        args.belief_aux_coef = cli.belief_aux_coef
    if args.belief_aux_coef < 0.0:
        raise SystemExit(f"[!] belief_aux_coef 须 ≥0，得到 {args.belief_aux_coef}")
    # 判别闸辅助 BCE 头（2026-12-07，备用）：命令行优先；coef/pos_weight 须 ≥0
    if cli.gate_aux_coef is not None:
        args.gate_aux_coef = cli.gate_aux_coef
    if args.gate_aux_coef < 0.0:
        raise SystemExit(f"[!] gate_aux_coef 须 ≥0，得到 {args.gate_aux_coef}")
    if cli.gate_pos_weight_m1 is not None:
        args.gate_pos_weight_m1 = cli.gate_pos_weight_m1
    if args.gate_pos_weight_m1 < 0.0:
        raise SystemExit(f"[!] gate_pos_weight_m1 须 ≥0，得到 {args.gate_pos_weight_m1}")
    if cli.gate_pos_weight_m2 is not None:
        args.gate_pos_weight_m2 = cli.gate_pos_weight_m2
    if args.gate_pos_weight_m2 < 0.0:
        raise SystemExit(f"[!] gate_pos_weight_m2 须 ≥0，得到 {args.gate_pos_weight_m2}")
    # P2 单步教师 CE（2026-12-07）：命令行优先；须 ≥0（0 = 关闭，旧行为零差）
    if cli.teacher_bc_coef is not None:
        args.teacher_bc_coef = cli.teacher_bc_coef
    if args.teacher_bc_coef < 0.0:
        raise SystemExit(f"[!] teacher_bc_coef 须 ≥0，得到 {args.teacher_bc_coef}")
    # 自锚（2026-12-11 红；2026-12-12 扩蓝；2026-12-13 扩绿，各族同式）：命令行优先；随后统一校验（coef 须 ≥0、
    # 0=关，>0 须给参照；锚定卡组须为合法主题且模型侧卡组要含它——否则没有锚行，锚恒空转，整个 run 白跑
    # 错口径；不同族不可锚同一卡组）
    for _fam in ANCHOR_FAMILIES:
        if getattr(cli, f"{_fam}_anchor_coef") is not None:
            setattr(args, f"{_fam}_anchor_coef", getattr(cli, f"{_fam}_anchor_coef"))
        if getattr(cli, f"{_fam}_anchor_params") is not None:
            setattr(args, f"{_fam}_anchor_params", getattr(cli, f"{_fam}_anchor_params"))
        if getattr(cli, f"{_fam}_anchor_theme") is not None:
            setattr(args, f"{_fam}_anchor_theme", getattr(cli, f"{_fam}_anchor_theme"))
    validate_anchor_args(args)
    if cli.key_mask_expand is not None:
        args.key_mask_expand = cli.key_mask_expand
    if cli.key_mask_until is not None:
        args.key_mask_until = cli.key_mask_until
    if cli.key_mask_release is not None:
        args.key_mask_release = cli.key_mask_release
    if args.key_mask_until > 0:
        if args.key_mask_expand < 0 or args.key_mask_release < 0:
            raise SystemExit("[!] key_mask_expand/release 须 ≥0")
        if args.key_mask_expand > args.key_mask_until:
            raise SystemExit(f"[!] key_mask_expand({args.key_mask_expand}) 须 ≤ "
                             f"key_mask_until({args.key_mask_until})——窄禁段不长于全禁终点")

    # --mask-shaping-lambda（动作预测 S4，v23 2026-11-29）：命令行优先；须 ≥0（0 = 关闭回滚点）
    if cli.mask_shaping_lambda is not None:
        args.mask_shaping_lambda = cli.mask_shaping_lambda
    if args.mask_shaping_lambda < 0.0:
        raise SystemExit(f"[!] mask_shaping_lambda 须 ≥0，得到 {args.mask_shaping_lambda}")

    # --hero-deadline-lambda（K1）：命令行优先；须 ≥0
    if cli.hero_deadline_lambda is not None:
        args.hero_deadline_lambda = cli.hero_deadline_lambda
    if args.hero_deadline_lambda < 0.0:
        raise SystemExit(f"[!] hero_deadline_lambda 须 ≥0，得到 {args.hero_deadline_lambda}")

    # --green-prefix（G2-a）：命令行优先；须 ≥0
    if cli.green_prefix is not None:
        args.green_prefix = cli.green_prefix
    if args.green_prefix < 0:
        raise SystemExit(f"[!] green_prefix 须 ≥0，得到 {args.green_prefix}")

    # --green-prefix-mode（G2-b 2026-12-03）：命令行优先；0/1/2/3/4
    # （0=G2-a / 1=归根前交棒 / 2=T4 起手 / 3=T5 定点交棒 / 4=M1–M3 全代打（2026-12-10））；
    # prefix=0 时 mode 无意义——显式给了 >0 却漏了 prefix 属口径错误，响亮失败而不是静默跑成 G2-a
    if cli.green_prefix_mode is not None:
        args.green_prefix_mode = cli.green_prefix_mode
    if args.green_prefix_mode not in (0, 1, 2, 3, 4):
        raise SystemExit(f"[!] green_prefix_mode 须为 0/1/2/3/4，得到 {args.green_prefix_mode}")
    # --green-require-keys（G2-T5 2026-12-04）：key 掩码过滤，0=不过滤
    if getattr(cli, "green_require_keys", None) is not None:
        args.green_require_keys = cli.green_require_keys
    if getattr(cli, "green_require_keys_p2", None) is not None:
        args.green_require_keys_p2 = cli.green_require_keys_p2
    # 位上限 8191（2026-12-05）：M2 交接质量闸 4096（OpenT4 可启动）超出旧 2047 上限。
    if not 0 <= int(args.green_require_keys_p2) <= 8191:
        raise SystemExit(f"[!] green_require_keys_p2 须 0..8191，得到 {args.green_require_keys_p2}")
    if not 0 <= int(args.green_require_keys) <= 8191:
        raise SystemExit(f"[!] green_require_keys 须 0..8191，得到 {args.green_require_keys}")
    if args.green_prefix_mode > 0 and args.green_prefix <= 0:
        raise SystemExit("[!] green_prefix_mode>0 需要 green_prefix>0（否则前缀重放根本不开）")

    # --green-guide-steps / --green-guide-mode（P0 引导 2026-12-04 §16）：命令行优先；
    # steps 须 ≥0（0=关）；mode ∈ {0,1,2,3,4}（4=M3 完整档，2026-12-10）；steps>0 且 mode=0 等于关（允许，作回退对照）
    if getattr(cli, "green_guide_steps", None) is not None:
        args.green_guide_steps = cli.green_guide_steps
    if getattr(cli, "green_guide_mode", None) is not None:
        args.green_guide_mode = cli.green_guide_mode
    if getattr(cli, "green_guide_prob", None) is not None:
        args.green_guide_prob = cli.green_guide_prob
    if getattr(cli, "green_guide_prob_end", None) is not None:
        args.green_guide_prob_end = cli.green_guide_prob_end
    if args.green_guide_prob_end is None:
        args.green_guide_prob_end = -1.0
    if args.green_guide_steps < 0:
        raise SystemExit(f"[!] green_guide_steps 须 ≥0，得到 {args.green_guide_steps}")
    if args.green_guide_mode not in (0, 1, 2, 3, 4, 5):
        raise SystemExit(f"[!] green_guide_mode 须为 0/1/2/3/4，得到 {args.green_guide_mode}")
    if not 0.0 < float(args.green_guide_prob) <= 1.0:
        raise SystemExit(f"[!] green_guide_prob 须在 (0,1]，得到 {args.green_guide_prob}")
    if float(args.green_guide_prob_end) >= 0.0 and not 0.0 < float(args.green_guide_prob_end) <= 1.0:
        raise SystemExit(f"[!] green_guide_prob_end 须在 (0,1] 或留空，得到 {args.green_guide_prob_end}")

    # --lr / --no-anneal-lr（P8 热启动稳定，2026-12-04 §16）：命令行优先于 TIDE_TRAIN_OVERRIDE；
    # 热启动 = 已收敛策略 + fresh Adam，2.5e-4 + 线性衰减会大步更新把策略冲掉
    # （实测 KL 0.025~0.033 / clip 0.19~0.33、胜率 43%→11%），续训用 5e-5 且不 anneal。
    if getattr(cli, "lr", None) is not None:
        args.learning_rate = cli.lr
    if getattr(cli, "no_anneal_lr", False):
        args.anneal_lr = False
    if args.learning_rate <= 0.0:
        raise SystemExit(f"[!] lr 须 >0，得到 {args.learning_rate}")

    # --green-prefix-prob（混合课程 2026-12-03）：命令行优先；须在 (0,1]（0=永不带前缀，
    # 等价关掉课程但留着 prefix 参数——直接失败更好，避免「以为在训练课程其实全是自然局」）
    if cli.green_prefix_prob is not None:
        args.green_prefix_prob = cli.green_prefix_prob
    if not 0.0 < args.green_prefix_prob <= 1.0:
        raise SystemExit(f"[!] green_prefix_prob 须在 (0,1]，得到 {args.green_prefix_prob}")

    # --opponent-theme（G2-a 判定）：命令行优先；空=随机
    if cli.opponent_theme:
        args.opponent_theme = cli.opponent_theme

    # --chain-reward-lambda（P0）：命令行优先；须 ≥0
    if cli.chain_reward_lambda is not None:
        args.chain_reward_lambda = cli.chain_reward_lambda
    if args.chain_reward_lambda < 0.0:
        raise SystemExit(f"[!] chain_reward_lambda 须 ≥0，得到 {args.chain_reward_lambda}")

    # A1（2026-11-24 回到一期训练目标）：口径显式化——命令行 --opponent 优先于 TIDE_TRAIN_OVERRIDE
    #（口径不是超参：环境变量 JSON 只许改超参，不许无感换口径）。script=simpleai 别名，进协议前归一。
    if cli.opponent is not None:
        if cli.opponent == "script":
            print(f"[口径] --opponent script → simpleai（别名归一，config/协议按归一值落盘）")
            args.opponent = "simpleai"
        else:
            args.opponent = cli.opponent

    # --model-pool（v25 2026-12-04「身份通路去背卡」）：口径不是超参——只接受 simpleai
    # （selfplay 没有"模型侧卡组"归属，分源统计无从谈起），且与固定预组/掺卡/绿前缀互斥；
    # 评估必须能显式钉三预组，否则 evaluate_greedy 不传 modelTheme 会回落训练池，
    # 把"三预组极限强度"量成"随机池强度"。
    if args.model_pool not in MODEL_POOL_MODES:
        raise SystemExit(f"[!] 未知 model_pool: {args.model_pool}（可选 {MODEL_POOL_MODES}）")
    if args.model_pool != "theme":
        if args.model_theme or args.model_doped:
            raise SystemExit(
                f"[!] --model-pool {args.model_pool} 与 --model-theme/--model-doped 互斥："
                f"卡组池本身就是模型侧卡组的分布，不能再钉单套（得到 model_theme="
                f"{args.model_theme!r}, model_doped={args.model_doped!r}）")
        if args.opponent != "simpleai":
            raise SystemExit(
                f"[!] --model-pool {args.model_pool} 只对 --opponent simpleai 有效"
                f"（selfplay 没有模型侧卡组归属；得到 opponent={args.opponent!r}）")
        if args.eval_model_theme.strip() == "":
            raise SystemExit(
                "[!] --model-pool 下 --eval-model-theme 不能为空串（空串=回落训练卡组，"
                "评估会量成随机池而不是三预组极限强度）；保持默认 all 或显式 red/green/blue")
        if args.green_prefix > 0:
            raise SystemExit(
                "[!] --model-pool 与 --green-prefix 互斥：绿座位前缀重放只在模型座=绿预组"
                "（theme 口径）触发，随机/掺卡局没有绿主题，前缀会静默不生效")

    # 默认 run 名带口径（A1）：未被 TIDE_TRAIN_OVERRIDE 覆盖时由写死的 tide_ppo_selfplay_v2c
    # 改为 tide_ppo_<opponent>——run 名即口径，自对弈/vs脚本 一眼可分。
    if args.exp_name == "tide_ppo_selfplay_v2c":
        args.exp_name = f"tide_ppo_{args.opponent}"

    print(f"\nConfiguration:")
    print(f"  Unity: {args.unity_path or 'auto-detect（UNITY_PATH → Hub 扫描匹配工程版本）'}")
    print(f"  Project: {args.project_path or 'auto-detect'}")
    print(f"  Max episode steps: {args.max_episode_steps}")
    print(f"  Total timesteps: {args.total_timesteps:,}")
    # S3-5（2026-11-26）：GAE λ 启动即打印——默认 0.98 / 回退 0.95 口径从日志第一眼可分，
    # 与 config.json / stats.jsonl 的 gae_lambda 字段三口对账
    print(f"  GAE λ: {args.gae_lambda}（信用窗口 1/(1-γ·λ)≈{1.0 / (1.0 - args.gamma * args.gae_lambda):.0f} 步；"
          f"CLI --gae-lambda 可改（0.95 回退），优先级 CLI > TIDE_TRAIN_OVERRIDE > 默认）")
    # 2026-12-04 晚验证期：PPO 截断系数——0.2 基线 / 0.4（放宽）对照，config.json 与 stats 同名字段对账
    print(f"  PPO clip: {args.clip_coef}（dual {args.dual_clip_coef}；ratio∈[{1-args.clip_coef:.2f},"
          f"{1+args.clip_coef:.2f}] 外截断——0.4 = 放宽版，看 approx_kl 是否 >0.05）")
    print(f"  Opponent: {args.opponent}")
    # G2（2026-12-02/03）：前缀重放与交棒档——config.json/stats.jsonl 同名字段三口对账
    print(f"  Green prefix: {args.green_prefix}"
          + (f"（交棒档 {args.green_prefix_mode}：0=整段 Payoff / 1=归根前 / 2=T4 起手"
             f" / 3=T5 定点 / 4=M1–M3 全代打；前缀局占比 {args.green_prefix_prob:.2f}）"
             if args.green_prefix > 0 else "（关=自然起局）"))
    # P0 引导 / P8 学习率（2026-12-04 §16）：启动横幅与 config.json / stats.jsonl 同名字段对账
    _guide_desc = {1: "T5 窗口只露沃土首步", 2: "T5 沃土 + 铺到 11",
                   3: "只教 M1/M2（T5/M3 不引导）",
                   4: "M3 完整档（刻度 ≥5 按 M3 教师下一步收表：四段 + 尾段）",
                   5: "M2+M3 完整档（刻度 3 按 M2 教师、刻度 ≥5 按 M3 教师收表）"}.get(args.green_guide_mode, "")
    print(f"  Green guide: {args.green_guide_mode if args.green_guide_steps > 0 else 0}"
          + (f"（前 {args.green_guide_steps} 步 {_guide_desc}，之后自动退火"
             f"；引导局占比 {args.green_guide_prob:.2f}"
             + (f"→{args.green_guide_prob_end:.2f}（线性退火）" if args.green_guide_prob_end >= 0 else "")
             + "）"
             if args.green_guide_steps > 0 else "（关）"))
    print(f"  LR: {args.learning_rate:g}（{'线性衰减' if args.anneal_lr else '不衰减（热启动口径）'}）")
    if args.opponent == "simpleai":
        print(f"  [口径] 一期验收口径（对手=脚本；preflight_phase1/certify_phase1 只认 simpleai）")
    elif args.opponent == "selfplay":
        print(f"  [口径] 自对弈口径——非一期验收口径（一期只认 --opponent simpleai）"
              + ("；掺卡诊断用" if args.model_doped else ""))
    print(f"  Opponent pool: {args.opponent_pool}"
          + (f"（mixed 权重 current/themes/checkpoints = " + "/".join(f"{x:.2f}" for x in args.pool_weights) + ")"
             if args.opponent_pool == "mixed" else ""))
    if args.fsp:
        print(f"  FSP: true（对手=快照池均匀随机旧策略，排除最新；info.fsp 标注）")
    print(f"  Model theme: {args.model_theme or 'Cards 随机 30（不固定）'}"
          + ("（all=每局三预组随机，一期课程）" if args.model_theme == "all"
             else "（模型侧=该主题整组）" if args.model_theme else "")
          + ("；训练时被 --model-pool 覆盖" if args.model_pool != "theme" else ""))
    # v25 2026-12-04（--model-pool）：训练分布/身份 dropout 从启动横幅第一眼可见，
    # config.json / stats.jsonl 同名字段对账；评估口径不受影响（仍三预组）。
    print(f"  Model pool: {args.model_pool}"
          + ("（旧行为：由 --model-theme/--model-doped 决定）" if args.model_pool == "theme"
             else "（random=每局随机 30；mixed=随机30/掺卡红/掺卡绿/掺卡蓝 四源均匀；"
                  "评估仍用三预组）"))
    if args.model_pool != "theme":
        print(f"  [!] --model-pool 是预组外泛化项，前置=三预组达到 §1.2（红/蓝 ≥ 脚本+15pp、"
              f"绿 parity）；未达线不要开——当前应先训三预组，再换牌。")
    print(f"  Identity dropout: {args.identity_dropout}"
          + ("（v25 去背卡默认 0.5；0 = 关，评估/导出恒关）" if args.identity_dropout > 0
             else "（关）"))
    # 自锚（2026-12-11 红；2026-12-12 扩蓝）：启动横幅与 config.json / stats.jsonl 同名字段对账
    for _fam in ANCHOR_FAMILIES:
        if getattr(args, f"{_fam}_anchor_coef") > 0.0:
            print(f"  {_fam.capitalize()} anchor: {getattr(args, f'{_fam}_anchor_theme')} 卡组的学习者步"
                  f" → 冻结参照 {getattr(args, f'{_fam}_anchor_params')}"
                  f" | KL(π_ref‖π_θ)·{getattr(args, f'{_fam}_anchor_coef'):g}"
                  f"（带真实 rstate/身份 dropout 乘子；stats: {_fam}_anchor_kl_pre/hit_pre）")
    print(f"  Eval themes: {', '.join(parse_eval_themes(args.eval_theme))}"
          f"（每主题 {args.eval_episodes} 局；6 格=模型执三套 × 先/后手；早停/best 选择口径"
          f"= 17 格矩阵 Δ 中位数〔P1 2026-11-25〕，矩阵无数据回落 6 格 margin）")
    # 评估模型侧卡组与实计局数（2026-11-21）：多卡组时 eval_episodes 只是每组合基数，
    # 真实每次评估局数 = 每组合局数 × 对手主题数 × 模型卡组数（C3 后三套×三主题×48=432 局）
    _emt = eval_model_themes(args)
    _emt_num = len(_emt)
    _per_combo = max(48, args.eval_episodes // _emt_num) if _emt_num > 1 else args.eval_episodes
    print(f"  Eval model decks: {', '.join(str(m) for m in _emt)}"
          f"（每组合 {_per_combo} 局 → 每次评估约 "
          f"{_per_combo * len(parse_eval_themes(args.eval_theme)) * _emt_num} 局）"
          + ("；单主题训练时红/蓝格=未训练 floor，只作参照" if args.model_theme and args.model_theme != "all" else ""))
    if args.reward_lambda > 0:
        print(f"  Reward lambda: {args.reward_lambda} → shaping=on（λ·ΔΦ 势能塑形，经 reset 协议显式下发）")
    else:
        print(f"  Reward lambda: {args.reward_lambda} → shaping=off（λ=0 基线：非终局奖励恒 0，纯终局 ±1）")
    if overrides:
        print(f"  Overrides: {overrides}")
    print(f"  Eval: vs 脚本主题卡组模型胜率（早停目标 {args.target_win_rate*100:.0f}%，分主题 red/green/blue 统计）"
          + ("；自对弈另报先手座次胜率" if args.opponent == "selfplay" else "") + "\n")

    train(args)


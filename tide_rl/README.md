# Tide RL —— Phase 3 Python 侧（路线 1：简单 MLP/GRU）

> **⚠ 本 README 是 v0 时代旧稿，仅「容量口径」「导出 ONNX / 部署约束」两节按现行契约重写过
> （2026-11-29），其余章节（1–7 节、文件结构总览、与 ygo-agent 差异表）仍是 2026-09 存档，
> 勿按它改代码。** 现行权威 = [docs/AI训练说明.md](../docs/AI训练说明.md) §4（契约 **v24 / 卡槽 191 /
> 卡特征 160 / global 108 / 动作 26 维 / MaxActions 512**——v24 2026-12-01 P2：globals 100→108
>（+8 绿计划量 g[100..107]）、动作 [8] 改义 key 烧牌严重度、[20]pickMode 扩 3=铺地 macro、
> GreenCycle 扩 modeIndex 0..3；AI训练说明 §4 的 v24 条目待 DSH 落笔，改面清单=
> [docs/AI训练_P2_改代码单_2026-12.md](../docs/AI训练_P2_改代码单_2026-12.md)）+ §1（网络），架构来源见
> [docs/二期训练架构_实施计划.md](../docs/二期训练架构_实施计划.md)（已收口）；卡身份池 16384 / EffectType 池 4096
> （P-1 稳定派生下标，manifest 已退役）、TCP 桥接（`tide_env.py` 头注）、训练副本
> `C:\UnityProject\Tide_train`（`start_training_traincopy.ps1`）、入口参数与六格评估口径。

## 文件清单

Phase 3 Python 侧代码已完成，位于 `tide_rl/` 目录：

```
tide_rl/
├── tide_features.py     # 维度常量与辅助函数
├── tide_encoder.py      # 简单 Dense 编码器（3 个）
├── tide_env.py          # Gymnasium 环境（stdio 桥接）
├── tide_agent.py        # 简化 RNN Actor-Critic
├── train_tide.py        # 最小 PPO 训练脚本
└── __init__.py          # 模块初始化
```

---

## 1. `tide_features.py` — 维度常量

对应 ygo-agent 的 `features.py`，定义 Tide 特征维度：

- `N_CARD_FEATURES = 65`（2026-09-10 目标域模型 71→65）（不是 YGO 的 41；含内容身份三通路：精确哈希/EffectType/参数块）
- `N_GLOBAL_FEATURES = 36`（2026-09-14 起 32→36，末尾 4 维黑白每回合获得余量）（不是 YGO 的 23）
- `N_ACTION_FEATURES = 6` （不是 YGO 的 12）
- `MAX_CARDS = 80`
- `MAX_ACTIONS = 128`（覆盖 10v10 以内的攻击全叉积；超出截断，见 tide_features.py 注释）

辅助函数：
- `sample_input()` — 生成样本输入（模型初始化用）
- `init_rstate()` — 初始化 RNN 状态
- `pad_or_truncate_actions()` — 动作列表 pad 到固定长度

---

## 2. `tide_encoder.py` — 简单编码器

**关键设计（路线 1）**：不做 YGO 式的 embedding lookup / spec gather，直接 Dense 投影扁平特征。

### 三个编码器：

1. **`TideCardEncoder`**
   - 输入：`(batch, 80, 20)` 卡牌特征
   - 输出：`(batch, 80, channels)` 编码后特征
   - 实现：直接 `Dense(channels)` 投影 20 维 → channels

2. **`TideGlobalEncoder`**
   - 输入：`(batch, 32)` 全局特征
   - 输出：`(batch, channels)` 编码后特征
   - 实现：直接 `Dense(channels)` 投影

3. **`TideActionEncoder`**
   - 输入：`(batch, max_actions, 6)` 动作特征
   - 输出：`(batch, max_actions, channels)` 编码后特征
   - 实现：直接 `Dense(channels)` 投影

### `TideEncoder` — 总编码器

输入 `obs_dict` → 三路编码 → 输出编码特征 + 掩码：

```python
{
    "cards": (batch, 80, channels),
    "global": (batch, channels),
    "actions": (batch, max_actions, channels),
    "c_mask": (batch, 80),      # True=空槽需屏蔽
    "a_mask": (batch, max_actions)  # True=非法动作需屏蔽
}
```

---

## 3. `tide_env.py` — Gymnasium 环境

通过 stdio 与 Unity batchmode 桥接的 Gymnasium 环境。

### 协议

**Reset**（卡组与先后手由 Unity 侧随机化，2026-09-21 主题卡组口径）:
```json
发送: {"op":"reset"}                          → 自对弈：主题整组（三套随机其一）vs Cards.json 随机 30，随机换座
发送: {"op":"reset","opponent":"simpleai"}    → 模型（Cards.json 随机 30）vs 脚本主题卡组（SimpleAI+AutoMatch）
发送: {"op":"reset","shapingLambda":0.005}    → 按局覆盖塑形 λ（2026-09-22；缺省/0 用 Unity 默认 0.005）
接收: {"obs":{...},"info":{...,"theme":"red|green|blue"}}   # theme=对手主题（vs 模式），供分主题统计
```

**Step**:
```json
发送: {"op":"step","action":N}
接收: {"obs":{...},"done":false,"info":{...,"toPlay":0|1}}   # toPlay=下一决策点行动方座次（自对弈 GAE 座次修正用）
```

### 奖励计算（Unity 权威，2026-09-22 定案）

reward 归属「刚行动的一方」（actor-centric）：终局 ±1 主导；非终局 λ·ΔΦ 势能塑形。

**2026-09-22 修复（背景：旧口径 λ=0.05 硬编码 + 势能含手牌，双方各自整局塑形累计 ≈ +3.1
淹没终局 ±1，自对弈收敛到拖局刷塑形——局长 90→267、对脚本胜率 0.35→0.1）：**
- **λ 0.05 → 0.005**，且经 reset 协议 `shapingLambda` 下发（Python `reward_lambda` 从死参数变真参数）；
- **势能剔除手牌**（`ComputePotential(includeHand:false)`）——含手牌时「每回合摸牌」是白拿的正奖励流；
  观测 g[28]/g[29] 仍走含手牌口径，不受影响；
- **`NoProgressPenalty` 符号修复**——引擎拒绝动作此前误得 +0.05（可刷的奖励泉），现为 -0.05 扣分；
- **自对弈 GAE 座次修正**（`rollout_common.compute_advantages_simple` 的 seats 参数）：双方决策交替的
  轨迹按 info.toPlay 做零和符号变换（对手步价值/奖励反号），退化为单代理口径时与旧行为逐位一致。

**验证**（`verify_reward_fix`，30 万步）：终局主导生效——ep_ret 有界 0.5~1.0（终局座次偏斜），
ep_len 稳定 57~82 不再膨胀，vs 脚本主题卡组 100 局终评 **85%**（绿 100%/蓝 83%/红 73%）；
旧口径 200 万步仅 10%。健康自检：新口径下混合流 ep_ret 数学上限 ≈ +1（双方塑形对消 +
终局只发一个 ±1），持续超 1 即存在新的正奖励漏洞。

**评估基准临时只认红（2026-09-22 定案）**：重建卡组+引擎修复后发现脚本阵营失衡——零训练
随机策略 vs 脚本即 68%（绿 25/25、蓝 11/20、红 5/15），总胜率口径被白送分污染。
reset 协议新增 `theme` 字段可钉死对手主题；训练 `Args.eval_theme` 默认 `"red"`，
best/早停/终评全部只对红·快攻计。绿/蓝等卡组与出牌策略重设计完成、并通过随机基线
校准（随机胜率应≈0）后改回空串恢复三主题。

```python
env = TideEnv(reward_lambda=0.005, ...)   # λ 由此下发
```

### 启动 Unity

```python
env = TideEnv(
    unity_path=r"C:\...\Unity.exe",  # 或从环境变量 UNITY_PATH 读取
    project_path=r"E:\UnityProject\Tide",
    reward_lambda=0.005,
)
```

Unity 命令行：
```bash
Unity.exe -batchmode -nographics \
  -projectPath E:\UnityProject\Tide \
  -executeMethod CardCore.Editor.TideHeadless.TideHeadlessServer.Main \
  -logFile -
```

---

## 4. `tide_agent.py` — 简化 Actor-Critic

路线 1 简化架构（不用 Transformer/FiLM）：

```
Encoder → Cards池化 → GRU → 增强Global特征 → Actor/Critic
```

### `TideActor`

- 输入：编码后特征（cards/global/actions + 掩码）
- 输出：`(batch, max_actions)` logits
- 实现：
  1. Cards 池化（mean，屏蔽空槽）
  2. 全局上下文 = global + cards_pooled
  3. MLP 提取上下文特征
  4. 逐动作打分：actions 与 context 点积
  5. 屏蔽非法动作（-inf）

### `TideCritic`

- 输入：编码后特征
- 输出：`(batch,)` 标量价值
- 实现：global + cards_pooled → MLP → 标量

### `TideRNNAgent`

- 完整模型（对应 ygo-agent 的 `RNNAgent`）
- RNN 类型：`gru` 或 `lstm`（默认 GRU）
- 调用：`new_rstate, logits, value = agent(rstate, obs_dict)`

---

## 5. `train_tide.py` — 最小 PPO 训练

仿 cleanba.py 精简版（单机串行 env）：

### 超参（`Args`）

```python
learning_rate: 2.5e-4
num_envs: 1                 # 一进程一局（TCP 桥硬约束，assert 1）
num_steps: 256              # 每次 rollout 步数
gamma: 1.0                  # 2026-09-29 起零和回合制口径（原 0.99）
gae_lambda: 0.95
clip_coef: 0.2
ent_coef: 0.05
vf_coef: 0.5
total_timesteps: 2_000_000
reward_lambda: 0.005        # 2026-09-22 起 0.05→0.005（防拖后期塑形淹没终局）
update_epochs: 4            # 2026-09-29 起多 epoch（此前 1=纯策略梯度，clip 恒不生效）
```

### 训练循环

```
for update in 1..num_updates:
    # 1. Rollout（串行收集）
    for env_id, env in envs:
        obs, actions, rewards, dones, values = rollout(env, num_steps)

    # 2. Compute GAE（复用 ygo-agent）
    advantages, returns = compute_gae(rewards, dones, values, gamma, gae_lambda)

    # 3. PPO update（复用 ygo-agent）
    loss = ppo_loss(logits, actions, advantages, returns, values, old_logprobs)
    train_state = train_state.apply_gradients(grads=grad(loss))

    # 4. 日志 / 评估 / 保存
```

### 依赖 ygo-agent PPO 损失

```python
from ygoai.rl.jax import compute_gae, ppo_loss
```

需要把 `ygo-agent-main` 加入 Python path：
```python
sys.path.insert(0, "E:/UnityProject/Tide/ygo-agent-main")
```

---

## 环境变量设置

### Windows (PowerShell)

```powershell
$env:UNITY_PATH = "C:\Program Files\Unity\Hub\Editor\2022.3.44f1c1\Editor\Unity.exe"
$env:PYTHONPATH = "E:\UnityProject\Tide\ygo-agent-main;$env:PYTHONPATH"
```

### Linux / Mac (Bash)

```bash
export UNITY_PATH="/path/to/Unity"
export PYTHONPATH="/path/to/ygo-agent-main:$PYTHONPATH"
```

---

## 安装依赖

```bash
python -m pip install -r tide_rl/requirements-train.txt
```

版本已钉死（jax 0.4.35 / flax 0.8.5 / optax 0.2.5 / gymnasium 1.3.0 / numpy 2.2.6），
**双机统一基线（2026-09-29 定）**：两台机器都用 Python 3.12 + 此文件，不要裸 `pip install jax...`。

**注意**：JAX CPU 版足够（GPU 版需 CUDA，但训练规模不大时 CPU 即可）

---

## 运行训练

**推荐：临时工程隔离训练（不干扰主开发）**，见下节。

直接跑（会占用主工程、拉起主工程 batchmode）：
```bash
cd E:\UnityProject\Tide
python tide_rl/train_tide_complete.py
```

---

## 临时工程隔离训练（2026-09-21）

训练在**临时复制工程** `E:\UnityProject\Tide_train` 上跑：batchmode 进程、Unity 日志、
卡身份 manifest、模型 checkpoint 全部落在临时工程内，主工程（可开着编辑器继续开发）完全不被触碰。

```powershell
cd E:\UnityProject\Tide\tide_rl
powershell -ExecutionPolicy Bypass -File make_train_copy.ps1            # 建临时工程（一次性）
powershell -ExecutionPolicy Bypass -File start_training_traincopy.ps1   # 在临时工程上训练
powershell -ExecutionPolicy Bypass -File sync_model_to_main.ps1         # 训练产物回拷主工程
```

- **复制/刷新**（`make_train_copy.ps1 [-Refresh]`）：排除 `.git/Library/Temp/Logs/obj/...`
  与训练产物（`tide_rl\logs`、`tide_rl\exports`、`card_identity_manifest.json`）。Library
  不复制，首个 batchmode 启动会重新导入一次（几分钟）。
- **改了卡/效果表后**：先在主工程跑 `Tools/构建三色主题卡组` 重建引用链（效果 ID 变会牵动
  卡 ID 与卡组引用），再 `-Refresh` 刷新快照。`-Refresh` 会作废依赖旧代码的在跑训练
  （脚本检测到训练进程会警告）。
- **回拷**（`sync_model_to_main.ps1`）：最新 run 的 best/last + exports 产物（+ manifest
  存档件，P-1 后它已不参与训练/导出，**身份下标不靠它对齐**）；随后在主工程 tide_rl 用
  `.venv-export` 跑 `export_onnx.py` 完成部署导出。

### 容量口径（P-1 稳定下标；2026-11-29 按 v22 重写）

- **池尺寸 = 两张 embedding 权重表的行数**：卡身份 16384（C# `TideCardIndex.Capacity` ↔ Python
  `N_CARD_POOL`）、EffectType 4096（`CardIdentityService.MaxTypeIndex`+1 ↔ `N_EFFECT_TYPES`）。
  这两张表本身就是**权重**——改池尺寸 = 改权重形状 = 旧 checkpoint / ONNX 全部作废
  （`OnnxTidePolicy.ValidateModelLayout` 拒载）。所以「容量」不是「免重训开关」。
- **身份下标是纯函数派生，不是追加分配**（P-1，2026-11-19 落地）：`index = 1 + SplitMix64(hash)
  % (pool-1)`，hash 0 → 0（无该成分/token）。单源在 `CardIdentityService.SplitMix64/StableIndex`，
  Python 侧 `tide_features.splitmix64` 同式对拍（`Tools/验证/稳定下标（P-1）`，并入规范总校验 F 段）。
  占行的仍是「原子实例级身份」（原子类型 + 参数 + 目标域组合 / 结构骨架 / 关键词组合），**不是卡**
  ——白板卡不占行、同原子跨卡共享行；两个身份撞到同一行就共用该行（百类规模期望碰撞 ~2 次，不崩）。
- **`card_identity_manifest.json` 已退役**（仅存档，不参与训练、导出、部署）：跨进程/双机同号
  由派生式保证，不再有「manifest 追加式、部署前先 sync 回主工程、双端分叉」这套问题。
- **改单个原子效果 = 新哈希落新行，旧行不换血**：`造成4伤`→`造成5伤` 这类参数改动得到一个新行号；
  旧行号永不重排，已训行不串台，也**不需要**重写任何清单。代价是**新行是冷 embedding**——训练期
  没有梯度访问过它，导出的是初始化值，该效果在模型眼里等同于「新卡」。缓解：类型下标行是参数
  无关的（4伤/5伤同一行，已训）+ 参数块（value / costTotal 等浮点通路）仍提供迁移信号，所以数值
  微调损失有限；换目标域、换结算方式、换原子类型则冷得多。恢复水平走**短程热启动续训**
  （`--init-params` 按形状匹配合并、Adam 从零），不必从头重跑。
- **仍需重训的三类**：① 维度 / 池尺寸变；② 维度不变但语义改义（复用死维、改某维含义——加载闸
  查不出来，模型能加载但观测语义错，最危险）；③ 动作行集变（环境变，旧策略分布偏移，须续训 +
  重评）。判定表见 [docs/AI训练说明.md §5](../docs/AI训练说明.md)。

---

## 导出 ONNX 到 Unity（Sentis 部署链路）

训练 checkpoint → 单步推理 ONNX → Unity Sentis（包 `com.unity.ai.inference`，命名空间
`Unity.InferenceEngine`）本地推理。**导出全程用隔离 venv `.venv-export`，不碰训练环境。**

### 一次性准备（2026-09-23 双机环境修复，本机 Windows 10）

**双机开发注意：venv 不跨机器迁移。** 家里机（Python 3.12）与本机共用仓库；
**2026-09-29 起本机裸 `python`/`pip` 已统一为 3.12**（系统 PATH 前置了 Python312，
遮蔽原先误写在系统 PATH 里的 Python310 与 emsdk 3.13 条目；3.10 及其旧训练栈保留未动、
仅被遮蔽，`py -3.10` 仍可达）。`.venv-export` 在任一台重建时仍必须显式 `py -3.12`
（jax 0.11.1 要求 ≥3.12）。本机另有三个坑：

1. **venv 实体放短路径 `E:\vexp`，`tide_rl\.venv-export` 是指向它的 junction**——pip 装
   orbax 时其 wheel 内测试夹具路径长达 238 字符，工程内深路径直接撞 MAX_PATH。
2. **orbax-checkpoint 0.11.36**（flax 0.12.9 解析出的版本）wheel 需先剥掉
   `orbax/checkpoint/experimental/v1/_src/testing/compatibility/checkpoints/` 下的纯测试
   夹具并同步修剪 RECORD 行再 `pip install --no-deps`，否则 pip 报 ENOENT/206。
   （剥离脚本思路：重写 zip 剔除该前缀条目 + 过滤 RECORD 对应行，文件名保持与 dist-info 一致。）
3. **本机 System32 的 MSVCP140.dll 是 14.31（2021），太旧**——jaxlib 0.11.1 的
   `jax_common.dll` 静态初始化直接 0xC0000005 崩溃（DLL load failed / 初始化例程失败）。
   免管理员解法：把 VS 18 自带的 14.5x 版 `msvcp140*.dll + vcruntime140*.dll` 旁加载到
   **基础解释器目录** `...\Python312\`（venv shim 实际重启的是基础 python.exe，其应用目录
   优先于 System32；原 vcruntime140.dll 已备份为 .bak）。正式修复是管理员更新
   VC++ 2015-2022 redist：`Invoke-WebRequest https://aka.ms/vs/17/release/vc_redist.x64.exe`
   后 `vc_redist.x64.exe /install /quiet /norestart`。

```powershell
py -3.12 -m venv E:\vexp                       # 短路径实体
E:\vexp\Scripts\python.exe -m pip install --upgrade pip
# orbax-checkpoint==0.11.36 先按上述第 2 条剥离后 --no-deps 安装，再装其余：
E:\vexp\Scripts\python.exe -m pip install "jax[cpu]==0.11.1" "flax==0.12.9" "jax2onnx==0.16.1" onnxruntime onnx
powershell -NoProfile -Command "New-Item -ItemType Junction -Path 'E:\UnityProject\Tide\tide_rl\.venv-export' -Target 'E:\vexp'"
# 第 3 条 CRT 旁加载（或管理员更新 redist）
```

### 导出（训练中随时可跑，默认取最新 selfplay run 的 best）

```bash
cd tide_rl
.venv-export/Scripts/python.exe export_onnx.py                # best checkpoint
.venv-export/Scripts/python.exe export_onnx.py --ckpt logs/<run>/last/params.msgpack
```

产出（`--no-unity-copy` 关闭时自动复制到 `Assets/Art/AIModels/`——Sentis 运行时无 ONNX 文件
解析器，编辑器 ScriptedImporter 把 .onnx 转 ModelAsset，随 YooAsset 热更包下发；旧
`Assets/Resources/` 位置只是三级回落的末位兜底）：
- `tide_policy.onnx` —— 推理图（batch 已脱皮：rstate 512 / cards 191×158 / global 100 /
  actions 512×26 → rstate_next / logits(非法已掩 -1e9) / value），布局与池尺寸写进 model
  metadata（`tide.layout_version=22` 等，**P-1 后无 manifest 指纹**）；opset 23，全标准算子；
  单文件自包含 ~17MB（2026-11-29 实测 16.8MB；导出脚本会把权重嵌回并自动清理 jax2onnx
  中间产物 `.onnx.data`）
- `tide_policy_fixture.json` —— 数值对拍样例（JAX 参考输出 + 同份 layout/dims 头）

脚本内置两道验证：onnxruntime vs JAX 逐输出对拍（容差 5e-3，实测 ~2e-6）+ 非法动作
掩码抽检。已知坑：jax2onnx 0.16.1 的 JitPlugin 与 jax 0.11.1 的 `Var` 内部签名不兼容，
`export_onnx.py` 头部已带猴子补丁（新 jax 自动退位）；给 `to_onnx` 传的函数不能自带
`@jax.jit`。

### Unity 侧验证（编辑器菜单）

- `Tools/AI/模型fixture自检` —— Sentis 后端 vs JAX 参考输出（`OnnxFixtureSelfCheck`，读部署目录
  fixture；max|Δ| 远超容差=编辑器加载的是陈旧/错导入模型 → Reimport；容差内但实战异常=喂入
  /rstate 链路问题）
- `Tools/AI/模型vs脚本主题批量对局` —— 口径镜像训练评估（模型 Cards.json 随机 30 /
  脚本主题整组 SimpleAI+AutoMatch、随机座次、轮遍三主题分主题统计），胜率可与
  训练日志 eval win_rate_vs_theme 直接对照

### Unity 侧代码

| 文件 | 角色 |
|---|---|
| `Assets/Scripts/HotUpdate/AI/NeuralAI/OnnxTidePolicy.cs` | Sentis 推理器（rstate 管理 + argmax + `ValidateModelLayout` 维度/池尺寸闸） |
| `Assets/Scripts/HotUpdate/AI/NeuralAI/NeuralAI.cs` | 整回合驱动器（SimpleAI 同形，`TakeTurn(BattleController)` 可直接替换 `BattleController` 里的 SimpleAI） |
| `Assets/Scripts/HotUpdate/AI/NeuralAI/NeuralAiDriver.cs` | 热更侧驱动：三级加载（YooAsset → AssetDatabase → Resources）+ 拒载响亮回落 SimpleAI |
| `Assets/Editor/验证/AI对战/OnnxFixtureSelfCheck.cs`、`OnnxBatchBattle.cs` | 上面两个验证菜单（另有 `NeuralDeployGuard` 做部署对账） |

活体对局接入走 `BattleDecisionLoop` 逐步驱动（与训练同一份驱动，见
[docs/逐步驱动共享_重构计划.md](../docs/逐步驱动共享_重构计划.md)）；`NeuralAI` 整回合入口保留，
供批量对局/回放路径使用。

### 部署约束（P-1 后：加载闸 = 维度 + 池尺寸自证，无 manifest 对账）

- **加载闸**（`OnnxTidePolicy.ValidateModelLayout`）：
  - 4 个输入 shape 逐值相等：`rstate` 512 / `cards` 191×160 / `global` 108 / `actions` 512×26
    （v24 2026-12-01 P2：global 100→108、cards v23 起 158→160）；
  - 图常量里必须有两张 embedding 表：卡身份 **16384** 行、EffectType **4096** 行（P-1 前的
    1024/256 池模型直接判「作废重导出」）。
  不符即抛 `InvalidOperationException`，`NeuralAiDriver` 响亮回落 SimpleAI。
- **导出侧同代自证**（`export_onnx.py`）：ONNX metadata 写 `tide.layout_version=24` /
  `nCard=160` / `nGlobal=108` / `nAction=26` / `maxActions=512` / `rnnChannels=512` /
  `tide.card_pool_size=16384` / `tide.type_pool_size=4096`，fixture 头同值；导出末尾用
  onnxruntime **实读图输入 shape** 与本侧常量对账（metadata 忘写也拦得住）+ JAX/ORT 数值对拍。
- **必须重导出（通常还要重训或热启动合并）**：观测/动作维度、池尺寸、网络结构任一变化 →
  权重形状变 → 旧 checkpoint 与旧 ONNX 同时作废。
- **改卡/原子内容（不动维度与池尺寸）**：旧 ONNX 不必重导出也能加载、不会报错（身份下标在游戏
  侧算，查的还是同一张 16384 行表）；但新身份行是**冷行**（见「容量口径」），效果等同新卡——
  要恢复水平就续训，训完再导出新权重。
- **自对弈权重是「当前回合玩家」视角**：部署只喂神经座自己的决策点（与逐步驱动统一口径一致，
  见 [docs/AI训练说明.md §4.7](../docs/AI训练说明.md)）。
- **现状（2026-11-29 实测；v24 2026-12-01 复述）**：`Assets/Art/AIModels/tide_policy.onnx` 是
  2026-11-27 导出的 **v20 过渡件**（fixture 头 `layout_version 20 / nCard 157 / nGlobal 88 /
  nAction 20`），按 v24 契约必被拒载——真模型重训 + 重导出前，难度 2 的模型 AI 不可用。

---

## 已知 TODO（train_tide.py 占位符）

当前 `train_tide.py` 是**骨架**，以下部分是占位符（需完整实现）：

1. **Rollout 合并 → Batch**
   - 当前是逐 env 串行收集，需合并成 batch

2. **GAE 计算**
   - 调用 `ygoai.rl.jax.compute_gae`

3. **PPO Loss + Update**
   - 调用 `ygoai.rl.jax.ppo_loss`
   - 计算梯度并更新参数

4. **评估 vs SimpleAI**
   - 定期跑 N 局 vs SimpleAI，统计胜率

5. **模型保存/加载**
   - 保存 params 到 checkpoint

**推荐优先级**：先完成 1-3（训练循环闭环），再做 4-5（评估/保存）。

---

## Phase 3 下一步

### ✅ 已完成
- 维度常量与辅助函数 ✅
- 三个简单 Dense 编码器 ✅
- Gymnasium 环境（stdio 桥接）✅
- 简化 RNN Actor-Critic ✅
- 训练脚本骨架 ✅

### 🔧 待完成（补全训练循环）
1. 实现完整 rollout → batch 合并
2. 调用 ygo-agent 的 `compute_gae`
3. 调用 ygo-agent 的 `ppo_loss` + 梯度更新
4. 评估 vs SimpleAI（胜率统计）
5. 模型保存/加载

### 🎯 验证目标
- Loss 下降（PPO loss, value loss, entropy）
- vs SimpleAI 胜率 >50%
- 对局长度稳定（不过早投降、不无限循环）
- 不出现囤积资源不用的行为

---

## 与 ygo-agent 差异对比

| 项 | ygo-agent | Tide (路线 1) |
|---|---|---|
| **特征维度** | cards 41, global 23, actions 12 | cards 65, global 36, actions 6 |
| **编码器** | YGO 专属（code_id embedding, attribute/race 分桶） | 简单 Dense 投影（不做 embedding lookup） |
| **模型骨干** | Transformer + RNN + FiLM | GRU + MLP（简化） |
| **规则引擎** | C++ (ygopro-core) + pybind11 | Unity C# + batchmode stdio |
| **PPO 损失** | 复用 ygoai.rl.jax | 复用 ygoai.rl.jax |
| **训练规模** | 多机 + envpool（并行） | 单机 + 串行 env（简化） |

---

## 文件结构总览

```
E:\UnityProject\Tide\
├── Assets/Scripts/AI/NeuralEnv/
│   ├── TideObservation.cs           # ✅ Phase 1（80×20 + 32）
│   ├── LegalActionEnumerator.cs     # ✅ Phase 1（动作枚举 + 6 槽）
│   ├── FieldValueReward.cs          # ✅ Phase 1（v2 全资源动态势能）
│   ├── TideHeadlessDriver.cs        # ✅ Phase 2（reset/step 驱动器）
│   └── TideHeadlessServer.cs        # ✅ Phase 2（batchmode stdio 入口）
├── tide_rl/
│   ├── tide_features.py             # ✅ Phase 3（维度常量）
│   ├── tide_encoder.py              # ✅ Phase 3（简单编码器）
│   ├── tide_env.py                  # ✅ Phase 3（Gymnasium 环境）
│   ├── tide_agent.py                # ✅ Phase 3（RNN Actor-Critic）
│   ├── train_tide.py                # 🔧 Phase 3（训练脚本骨架）
│   └── __init__.py
├── ygo-agent-main/                  # 复用 PPO 损失
└── FIELD_VALUE_REWARD_V2.md         # 文档
```

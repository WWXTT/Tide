# Tide

**双人卡牌对战游戏（TCG）。技术上真正的看点不是「用 Unity 做了个卡牌」，而是三件共用同一份规则源码的产物：可判定的规则引擎、跑在无 Unity 环境的权威服务器、以及同源的自对弈训练环境。**

| 项 | 值 |
|---|---|
| 玩法 | 双人 1v1 · 六边形 7×7 战场 · 30 生命 · 四色元素（灰/红/蓝/绿）+ 任意 · 卡组 30–60 张 · 手牌上限 7 |
| 内容 | 247 张卡 / 229 条效果 / **154 行原子效果表**，效果由原子自由组装，费用由公式推导 |
| 规则引擎 | `CardCore` 196 文件 ≈ **6.0 万行 C#**，同一批源码同时编进 Unity 与 .NET 10 |
| 客户端 | Unity 6000.5.10f1 · HybridCLR 热更 · UniTask · YooAsset · MemoryPack |
| 服务器 | `TideServer` 34 文件 ≈ **1.1 万行**，纯 .NET 10，零 Unity 依赖，一局一进程 |
| 训练 | `TideSim` 批量自对弈（35 文件 ≈ 0.97 万行）+ `tide_rl`（PPO/GAE、ONNX 推理） |
| 门禁 | **45 个编辑器验证器**（2.5 万行 / 61 个菜单入口）+ 服务端分段端到端套件 + 安卓真机冒烟 |

> 数字口径：2026-12-01，当前工作区。

---

## 1. 这个项目是什么

**三条设计内核**（决定了整个代码结构，不是玩法描述）：

1. 一切效果由**原子效果**组装——没有「一张卡一段专属代码」。
2. 费用由**原子基准推导**——不手填价格，改平衡只改配置。
3. 正向与负向效果**同一套价格标尺**，AI 的奖励塑形也复用这套标尺（否则 AI 会「按塑形而不是按牌理」打）。

**三份产物，一份规则**：

| 产物 | 目录 | 形态 | 用途 |
|---|---|---|---|
| Unity 客户端 | `Assets/` | 编辑器 / IL2CPP 包 | 玩家对战、教学、演出、回放 |
| 权威服务器 | `TideServer/` | .NET 10 控制台 | 大厅匹配、每局一进程裁决、战报行流 |
| 训练与批量模拟 | `TideSim/`、`tide_rl/` | 无头 .NET / Python | 自对弈统计、PPO 训练、ONNX 导出 |

三者的关系不是「客户端 + 一个同步过来的服务端」——`TideServer.csproj` 与 `TideSim.csproj` 用 `<Compile Include="..\Assets\Scripts\HotUpdate\CardCore\**\*.cs" />` **直接编同一批文件**，改规则两端同时生效，没有第二份真相源。

---

## 2. 六个工程亮点

### ① 一份源码，两个宿主

引擎与 Unity 完全解耦：`TideLog / TideJson / TidePaths / TideMath / TideDelay` 全部自实现，`CardCore` 不引 `UnityEngine`。收益很实在——训练与批量模拟不需要开编辑器；服务器可以跑在无显卡环境；编辑器 Play 卡住不影响训练进程。

**看点**：这不是「加了个 headless 模式」，而是**双目标编译**（Unity 程序集 + net10.0 可执行文件），靠的是彻底的依赖倒置。

### ② 内容与计价全数据化：价格写在表里，公式用来对账

原子表 154 行分 5 张（一般效果 / 关键词 / 指示物 / 光环 / 系统）。其中 **121 个计价行显式写 4 位费用数组**（余 33 行为零价载体行：引擎主干 / 门槛，不写费用）：

- `ManaList` = `[灰, 红, 蓝, 绿]` 四位份额，颜色 = 首个非零位。**可读、可 diff**，review 时价与色一眼可见（2026-11-29 全量回迁到此写法）；
- 档位公式 `P = Base + Slope × d`（Base=3、Slope=2，八档，配置在 `ValueSystemConfig.AtomTier`）**降级为对账工具**：验证器用它反推「这一行本该多少价、什么色」，再和表里的显式值比对——价差告警、色差零容忍；
- 整卡计价三层：**L1 原子锚价 → L2 卡层 3 点底盘 → L3 整卡组装**。

**看点**：定价规则被写成了**可执行的对账器**，而不是散在数据里的死数字。数据是唯一入口（改平衡只改表），公式负责发现「这行的价不像它该有的价」；两边一旦分叉，验证器点名，不靠人记。

### ③ 效果系统 = 原子组合 + 四个扩展点（对扩展开放）

- 卡的每个效果 = 至多 2 个并列槽（主干原子 + 可选分支载荷 + Then 奖励）；
- 组合域 = 成员原子目标域的**交集**，交集为空在构筑期就被拦；
- 规则类机制一律走扩展点，**引擎热点不点名具体系统**：`ReplacementEngine`（事件改写）、`RuleHooks`（出牌许可 / 手牌上限 / 回合开始拦截）、`DeathRules`（死亡唯一决策点）、`LayerEngine`（属性计算唯一路径）。

**看点**：新增一种机制 = 新增一个类 + 登记 + 一行配置，不改热点代码。这是能讲清楚「为什么加第 30 个关键词不用改 30 处」的那种设计。

### ④ 确定性：不是「设了 seed」，是「可对拍」

- 两条独立随机流（`GameRng` + 洗牌流），开局同时重播；
- `GameRng.Capture() / Restore()` 给回放与训练 reset 做状态快照；
- 验收口径是**字节级**：同种子两局 → 事件流逐值相等、终局快照字节相等；换种子必须发散（防「对拍假绿」）。

**看点**：卡牌游戏最难写测试的地方是「不可复现的连锁」。这里把它变成了可断言的对象。

### ⑤ 人类、AI、网络对手共用同一套合法动作

`LegalActionEnumerator` 产出的动作空间是**单源**：人类点 UI、脚本 AI 决策、网络代选、训练采样，走的都是同一套 `CanAfford` / 目标合法性 / 响应窗判定。AI 不能作弊是结构性的，不是靠约定。

服务器侧对应的是**权威模型**：客户端只发 intent，服务器裁决并回落；快照按座位做隐藏信息过滤；协议带版本闸与内容签名（`ContentSig`），两端同 ID 不同内容在开局前就拒。

### ⑥ 门禁文化：验证器 + 诊断式装载器

- 编辑器侧 45 个验证器（`Assets/Editor/验证/`），覆盖卡表管线、关键词、目标域、网络回环、AI 动作空间；
- 服务端 `verify` 按 V0/V1/… 分段，含同种子对拍与网关跨进程；
- 装载期**不静默降级**：能算错的直接报 Error 并拒绝整卡，残余数据点名告警（例：「原子残留已退役分支——剥离」）。

**看点**：「不知道什么时候坏的」是这个规模项目最贵的成本，这里的解法是把断言写进入口，而不是靠人记得。

---

## 3. 架构：一次出牌发生了什么

```
 UI / AI / 网络 intent
        │
        ▼
 GameActions ──── 意图闸：CanAfford（潜力口径）/ 目标合法性 / 回合锁 / 响应窗
        │
        ▼
 StackEngine ─── 速度与优先权：条件发动直接入栈；速度发动比记速器；双方 Pass 后 LIFO 结算
        │
        ▼
 EffectExecutor + StackEngine.FinishResolution ── 单效果结算 → 自发连锁（收触发 → SBA 入栈开窗 →
 到点重查 → 再收触发，跑到稳定）
        │
        ▼
 EffectHandlerRegistry ── 按 EffectType 分派原子 handler（伤害/抽牌/指示物/光环/引擎…）
        │
        ▼ 事件
 GameCore.PublishEvent
        ├─► ReplacementEngine（事件改写 → 取最终值，最先过）
        ├─► EventManager（观察者、战报）
        ├─► TriggerEngine（触发式入栈）
        └─► LayerEngine（MTG 式 7 层属性计算）
        │
        ▼
 GameState / ZoneContainer（状态与区域迁移）
```

三个值得一提的实现口径：

- **属性只有一个算法**：`LayerEngine` 七层（Copy → Control → Text → Type → Color → Ability 增减 → P/T，P/T 再分 7a CDA / 7b set / 7c counters / 7d 加减 / 7e 互换）。旧的计算器已删除，避免「两处算攻防、结果不一致」。
- **SBA 是速度 1 的栈对象**：死亡/判负不是无条件立即执行，而是入栈开响应窗；到点重查，被救回就空转。救场是速度特权，规则自洽。
- **伤害是 7 层管线**（`CardCore/Damage/DamagePipeline.cs`），层序是规则契约而不是实现细节；替代引擎在落血前取最终值，`DamageEvent` 只由一处发布，防重复通知。

---

## 4. 代码地图

| 路径 | 内容 | 第一次看建议从 |
|---|---|---|
| `Assets/Scripts/HotUpdate/CardCore/` | 规则引擎本体（196 文件 / 6.0 万行） | `GameCore/GameCore.cs` |
| `…/Attribute/` | 原子表、handler 注册表、死亡/关键词/指示物/诅咒规则 | `EffectHandlerRegistry.cs`、`DeathRules.cs` |
| `…/Effects/` | 效果定义与结算、分支引擎、计价、目标域、替代/规则钩子 | `EffectDefinition.cs`、`CostDerivation.cs` |
| `…/BaseSystems/` | 回合、战斗、元素池、英雄技能、SBA | `TurnEngine.cs`、`ElementPool.cs` |
| `…/Layers/` | 七层属性计算、复制/控制权/文本修改 | `LayerEngine.cs` |
| `…/Damage/` | 7 层伤害管线与循环链 | `DamagePipeline.cs` |
| `…/Network/`、`…/NetSession/` | 线格式（MemoryPack 信封）与会话层 | `docs/网络协议.md` |
| `…/Serialization/` | 双轨序列化（Unity `[Serializable]` ↔ 网络 DTO） | `TagTable.cs` |
| `…/AI/` | 三套脚本 AI + 训练环境（观测 / 动作空间 / 奖励） | `LegalActionEnumerator.cs`、`TideObservation.cs` |
| `…/UI/` | 界面：**只绑定烘焙好的预制体，不代码拼 UI** | `Screens/` |
| `TideServer/` | 权威服务器、gateway、verify 套件 | `TideServer/README.md` |
| `TideSim/` | 无头批量对战与统计 | `TideSim/README.md` |
| `tide_rl/` | 训练脚本、编码器、ONNX 导出 | `tide_rl/README.md` |
| `Assets/Editor/验证/` | 45 个验证器（菜单 `Tools/验证/…`） | 任一 `*Verifier.cs` |
| `E2E/` | 安卓真机冒烟（adb + MuMu，带污染检测与报告） | `E2E/README.md` |

---

## 5. 怎么跑

```powershell
# ① 数据装载自检：不需要 Unity，验证卡表/效果/原子表都能装载
dotnet run --project TideServer -- loadcheck

# ② 批量无头对战：同 seed 同结果，可复现对拍
dotnet run --project TideSim -c Release -- --games 200 --matchup all --seed 20261201 --quiet

# ③ 服务端端到端门禁
TideServer/verify.ps1            # 快档：编译 + loadcheck + verify --quick
TideServer/verify.ps1 -Full      # 全量：含同种子对拍与网关跨进程
```

编辑器内：

- `Tools/验证/…`——45 个验证器，改完引擎或卡表跑对应段；
- `Tools/重推导测试卡表费用与ID`——改卡内容后重推费用并落盘（正式池 / 教学与预组 / 训练池三池一次跑完）。

> 注意：无头工程（`TideServer`、`TideSim`）的共享源清单写在各自 `.csproj` 的 `ItemGroup` 里。**新增 `.cs` 源文件后要同步登记**，否则无头侧不会参与编译——这是共享源方案唯一的维护动作。

---

## 6. 文档地图

新人最短路径：**本文件 → [`docs/项目概览.md`](docs/项目概览.md) → [`设计文稿.md`](设计文稿.md)**。

### 规则与设计

| 文档 | 一句话 |
|---|---|
| [`设计文稿.md`](设计文稿.md) | 规则唯一来源：三条核心规则、基础数值、区域/费用/时机、原子组装、栈与结算、伤害管线（原 README 正文，2026-12-01 迁出） |
| [`docs/计价与塑形_统一口径.md`](docs/计价与塑形_统一口径.md) | 牌价系统与 AI 奖励塑形为什么必须是同一套价，以及每一项的单价 |

### 实现（改引擎前必读）

| 文档 | 一句话 |
|---|---|
| [`docs/项目概览.md`](docs/项目概览.md) | 架构、数据流、接线点、里程碑：先读这个再读代码 |
| [`docs/目标域契约.md`](docs/目标域契约.md) | 目标/参照的域声明、解析分层、选择权归属（`Domain` / `RefDomain` / spec 计划） |
| [`docs/时机系数规格_v0.1.md`](docs/时机系数规格_v0.1.md) | 自动效果按「一回合触发次数」分档计价，权重表在 `Assets/Configs/TimingWeights.json` |
| [`docs/动态数量规格_v0.1.md`](docs/动态数量规格_v0.1.md) | 运行时才确定的数值（按目标数、按变形费差、按衍生物模板）如何计价与展示 |
| [`docs/伤害管线与循环链接口草案.md`](docs/伤害管线与循环链接口草案.md) | 单次伤害分层 / 伤害后果 / 多伤害之间循环的三层接口（把循环当一等公民） |
| [`docs/循环控制盘点_v0.1.md`](docs/循环控制盘点_v0.1.md) | 无限连锁与空转的控制点盘点 |
| [`docs/费用减免盘点与规则设计.md`](docs/费用减免盘点与规则设计.md) | 各类减费的效果与「同类只减一次」规则设计 |

### 联机与表现

| 文档 | 一句话 |
|---|---|
| [`docs/网络协议.md`](docs/网络协议.md) | 线格式唯一规范：intent 上行 / 事件流下行 / 快照与座位过滤 / 版本闸（当前 v20） |
| [`docs/联机战报行流改造方案.md`](docs/联机战报行流改造方案.md) | 战报从「客户端渲染」改为「服务端行流下发」，体积约为事件流的 8.5% |
| [`docs/战斗演出统一重构方案.md`](docs/战斗演出统一重构方案.md) | 演出 = 剧本回放：帧数据 + 播放头，本地/联机/观战同一播放器 |
| [`docs/D2d_对手回合响应停靠_实施方案.md`](docs/D2d_对手回合响应停靠_实施方案.md) | 对手回合内响应窗的停靠与恢复 |
| [`docs/战场美术·回放表现缺口清单.md`](docs/战场美术·回放表现缺口清单.md) | 表现侧待补清单（美术与回放） |

### AI 与训练

| 文档 | 一句话 |
|---|---|
| [`docs/AI训练说明.md`](docs/AI训练说明.md) | 训练总纲：算法与网络结构、奖励口径、改动判据、冻结面——碰训练先读它 |
| [`docs/AI训练_实施规划_2026-12.md`](docs/AI训练_实施规划_2026-12.md) | P0–P3 实施计划与验收门槛（当前路线） |
| [`docs/AI训练_错误方向与证据.md`](docs/AI训练_错误方向与证据.md) | 试过并否掉的方向与证据，避免重走 |
| [`docs/AI训练_P0诊断结论_2026-12.md`](docs/AI训练_P0诊断结论_2026-12.md) | 一页诊断结论 |
| [`docs/AI动作空间_移动与宣言_规格_v0.3.md`](docs/AI动作空间_移动与宣言_规格_v0.3.md) | 动作空间规范（移动、宣言、目标选择） |
| [`docs/训练池覆盖矩阵.md`](docs/训练池覆盖矩阵.md) | 训练卡池的覆盖矩阵，保证环境不漏教学点 |
| [`docs/动作预测_实施计划.md`](docs/动作预测_实施计划.md) | 动作可用性辅助头与 mask 事件奖励 |
| [`docs/模仿学习_训练路线调整_实施计划.md`](docs/模仿学习_训练路线调整_实施计划.md) | 脚本示范与行为克隆路线 |
| [`docs/残局求解器_修改计划.md`](docs/残局求解器_修改计划.md) | 精确搜索 + 世界采样的残局求解 |
| [`docs/预组改造方案.md`](docs/预组改造方案.md)、[`docs/绿预组策略执行.md`](docs/绿预组策略执行.md) | 三套预组的当前口径与脚本 AI 纪律 |

### 方向与工程约定

| 文档 | 一句话 |
|---|---|
| [`docs/拓展方向.md`](docs/拓展方向.md) | 条件表达式 / 数值表达式的表达力扩张方向与契约 |
| [`AGENTS.md`](AGENTS.md) | 工程约定：UI 只绑定不生成、费用必须推导、改代码必须同批改注释与文档、临时文件落 `.ztmp/` |
| [`TideServer/README.md`](TideServer/README.md)、[`TideSim/README.md`](TideSim/README.md)、[`tide_rl/README.md`](tide_rl/README.md)、[`E2E/README.md`](E2E/README.md) | 各子工程自己的用法与口径 |

---

## 7. 工程约定（精简版，全文见 AGENTS.md）

1. **界面只绑定不生成**：UI 元素烘焙在预制体里，代码只按名绑定与填数；动态列表 = 共用行预制体实例化。
2. **新卡费用必须推导**：只允许 `CardCostService` / `CostDerivationService` 从卡内容算出，禁止手填、禁止按卡 ID 硬编码。
3. **改行为必须同批改注释与文档**：数值门槛变更要全仓 grep 旧值，交付时列出引用点。
4. **临时文件落 `.ztmp/`**（已 gitignore），不污染仓库。

---

## 技术栈

Unity 6000.5.10f1 · C#（共享源按 C# 9 书写，服务器用最新编译器）· HybridCLR 热更 · UniTask · YooAsset · MemoryPack（含自建标签表与哈希）· .NET 10（服务端 / 模拟器）· Python + PyTorch + ONNX Runtime（训练与推理）

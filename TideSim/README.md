# TideSim —— 三套预组无头对战（单局/批量同源）

2026-11-04 新建，用来替代旧的 `Tools/AI 自动对战` 作为**批量统计**入口。

> 现行规则（[Tide v2](../docs/Tide_v2.md)，2026-12-30 基线；原 v3 文档已并入）的攻防、光环、费用推导和原格复活使用共享引擎。旧卡表含待重制项，`--cost-audit` 仅比较缓存，不写回旧卡。

## 一致性约定（重要）

Unity 窗口 `Tools/AI 自动对战（选卡组）` 的**单局与批量**、以及本工程的**批量**，
现在都调用同一份执行器：

`Assets/Scripts/HotUpdate/AI/AiDuelRunner.cs`

它统一负责：

- `InitGame`：卡组顺序、`tokenBindings`、**seed**（英雄技能 `skillCardId` 参数 2026-12-25 随定稿版移除角色技能系统删除）
- 双方 `IsAI=true`、P2 后手护甲（`GameCore.SecondPlayerArmorBonus`，+5 永久护甲——2026-12-23 D2）
- `AiStrategyRegistry.Bind` + `ResponseWindowService.AiResponder`（响应窗策略）
- `SimpleAI` 回合循环 + `TurnEngine.CheckPhaseTransition()`（End→Standby 补泵）
- 收尾：解绑策略、清响应窗、清 `TargetSelectionService.AiOrder`、清召唤模板、拆棋盘

因此：**同卡组 + 同技能 + 同策略 + 同 seed = 同一局**。
Unity 窗口的 `seed` 输入框：单局直接用该 seed；批量第 i 局用 `seed+i`，
所以**批量第 1 局与同 seed 的单局是同一局**。

> 神经网络（ONNX）座位仍走旧的 `AiBattleDriver` 神经路径，不在本一致性约定内；
> 三套预组的脚本局全部走共享 runner。

## 用法

```powershell
# 先单局 dry-run（含每回合手牌/出牌/技能/结果）
dotnet run --project TideSim -- --games 1 --matchup red-blue --detail --seed 20261104

# 同时导出与 Unity 窗口同源的 MatchLog（逐行对账）
dotnet run --project TideSim -- --games 1 --matchup red-blue --detail --match-log --seed 20261104

# 批量（每组对阵 N 局，换边轮替先手）
dotnet run --project TideSim -- --games 100 --matchup all --seed 20261104

# 只跑某组
dotnet run --project TideSim -- --games 50 --matchup red-blue --seed 20261104
```

参数：

- `--games N`：每个对阵的局数（默认 20）
- `--seed S`：seed 基数（默认 20261104；第 i 局 = S+i）
- `--max-turns N`：每方单回合上限（默认 200）
- `--matchup all|cross|mirror|red-blue|red-green|blue-green`
- `--detail`：逐回合/逐出牌/技能/结果日志
- `--quiet`：只打汇总
- `--match-log`：导出与 Unity 窗口同源的 MatchLog（对账用）
- `--lock-order`：固定排序局（预组按固定序抽牌/出牌，2026-11-15 起）

回归入口（不跑对局）：

```powershell
dotnet run --project TideSim -- --scenario          # 红快攻策略闸（血偿准入 + 拆波 + 战后收尾资源闸，2026-11-30）
dotnet run --project TideSim -- --tutorial-scenario # 固定盘面（红快攻7场景 + 蓝充盈9场景〔2026-11-30 v4 加 ⑦⑧⑨ 寒冬硬门槛〕 + 自由分支）
dotnet run --project TideSim -- --red-lethal-ab     # 新旧红策略 A/B（同卡组先后手各 100；--games 200）
dotnet run --project TideSim -- --green-general-survival --games 200 --seed 20261207
                                                    # 绿=通用 general（无 GreenRamp）vs 红=RedAggro：只测绿先/后手存活回合 Tx（2026-12-07）
dotnet run --project TideSim -- --blue-winter-check # 蓝策略闸（保留项；潮落首效回收窗闸已随 2026-12-26 第 1 组删卡退役）
dotnet run --project TideSim -- --chain-cast          # 连锁直伤的代价、参照与伤害，明确选择对方角色
dotnet run --project TideSim -- --negate-window-probe # 两层无效、错座拒绝、嵌套触发、逐项降速和致死状态检查
dotnet run --project TideSim -- --deck-rule           # 组合互斥、印刷关键词预算、攻守与体力存档、生物槽数
dotnet run --project TideSim -- --death-revive-probe  # 死亡格、复活消费、历史保留与牺牲直接除外
dotnet run --project TideSim -- --sacrifice-probe     # 牺牲的死亡事件和临时元素
dotnet run --project TideSim -- --price-anchor        # 费用锚点
dotnet run --project TideSim -- --cost-audit          # 逐卡核对推导费用与存档缓存
dotnet run --project TideSim -- --keyword-scenario  # 旧关键词课归档回归口（keyword_legacy，不随教学二装载；2026-12-26 删狩猎段后 10 段）
dotnet run --project TideSim -- --aura-scenario    # 教学四光环课常驻回归口（2026-12-13：结构 + 数据对账 + 三段引擎断言）
dotnet run --project TideSim -- --freeze-land-probe # 冻结扩地牌探针
```

> **2026-12-26 删卡退役**：`--blue-winter-ab`（旧策略 A/B 依赖已删潮落）、`--panther-probe`（整条依赖已删归根）已删除；`--green-probe` 缺省卡表去掉归根；`--blue-winter-check` 去掉潮落回收窗夹具。
> **2026-12-26 D2 删狩猎**：`--hunt-reset` 探针已删除（关键词表行 a81e2068 / GrantHunt / CombatSystem.ResolveHuntAttacks / 教学·狩猎卡 全链清理）；`--keyword-scenario` 同步删段（11→10 段）+ 绝缘体段改用非狩猎夹具。

> 另有若干**临时探针参数**（`--cost-audit` / `--data-hash` / `--price-anchor` / `--green-probe` /
> `--bloom-cost-probe` 等，标注「跑完删」），以 `TideSim/Program.cs` 实际注册为准，不在此登记。

## 预检（跑批量前自动执行）

- 三套预组可读、卡表 ID 全部解析
- 衍生物模板解析（`tokenCardIds`；英雄技能卡解析随 2026-12-25 移除角色技能系统退役）
- 策略**按预组名显式绑定**（红→RedAggro / 绿→GreenRamp / 蓝→BlueControl），不走 AutoMatch 猜测
- 单色套非主色费告警（例如某张牌实际费用落在套牌付不起的颜色）

## 产物

- `Logs/TideSim_<时间>.csv`：逐局 seed / 双方卡组 / 策略 / 胜者 / 回合 / 生命 / 出牌数（「技能发动」列 2026-12-25 随角色技能系统删除）
- `Logs/TideSim_<时间>.md`：预检 + 汇总 + 逐局表
- `Logs/MatchLog_*.md`：Unity 端单局战报（由窗口驱动导出）

## 备注

- 规则直接编译 `Assets/Scripts/HotUpdate/CardCore/**` 与游戏同源，不复制规则。
- 单局/批量若出现结果不同，先核对：seed、双方卡组（含技能/衍生物）、策略 key、`max-turns`、P2 护甲。

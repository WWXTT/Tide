using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;
using CardCore.Attribute.Handlers;
using CardCore.Network;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// D7 探针（2026-12-26）：普通死亡档案 / 点格查询 / 绿5 复活原子 / 湮灭·抹除·牺牲·摧毁归档边界。
    /// 全程无头、直调真实引擎（InitGame + TutorialScenarioSeeder + BoardState + PlayCard），不依赖 Unity。
    /// 用法：dotnet run --project TideSim -- --death-revive-probe
    ///
    /// 覆盖：
    /// A 原子表：一般效果表新增复活行 5a67c4e5「复活目标单位」/Revive/绿5/己方墓地:生物/Revivable；
    ///   颜色审计基准=Green；合成卡费用经推导=绿5（不硬编码）。
    /// B 普通死亡（伤害致死）→ Zone.Graveyard 档案 + 原格 (2,1)、不占格、不进除外；点格 RecordsAt；
    ///   原格被活体占用→不可作为复活候选；双方同格阵亡记录都可查（P1 熊 + P2 小兵）。
    /// C 真卡施放绿5 复活：己方阵亡生物回原格、回满生命/体力、清指示物、保留关键词、移出档案；
    ///   不占格的原格被占用时不会被选中；只能选己方记录（对方同格记录不进候选）。
    /// D 湮灭（ExileHandler / DeathCause.Annihilate）→ 除外区、不记档；延迟死亡不误送。
    /// E 耐久归零（LoseDurability）与摧毁（SmashHandler）→ 建筑普通死亡归档、不占格、不进除外。
    /// F 牺牲（SacrificeHandler）→ 直接除外、+1 临时灰。
    /// G 抹除（EraseHandler）→ 不进档案不进除外，已有档案记录一并清理。
    /// </summary>
    internal static class DeathReviveProbe
    {
        private const string LandId = "C_11B82155"; // 教学生物·35 地牌载体（D1 起改有色载体）
        private const string ReviveAtomRef = "5a67c4e5";
        private const string ReviveId = "C_VERIFY_REVIVE";
        private const string BearId = "C_VERIFY_BEAR";
        private const string FillerId = "C_VERIFY_FILLER";
        private const string SacUnitId = "C_VERIFY_SAC_UNIT";
        private const string BuildingId = "C_VERIFY_BUILDING";
        private const string EnemyUnitId = "C_VERIFY_ENEMY";
        private const string EnemyFillId = "C_VERIFY_ENEMY_FILL";
        private const string AnnUnitId = "C_VERIFY_ANN";
        private const string EraseUnitId = "C_VERIFY_ERASE";
        private const int RngSeed = 20261226;
        private const int BearX = 2, BearZ = 1;

        private static int _fail;
        private static GameBoard.BoardState _board;
        private static List<CardDestroyEvent> _destroyEvents;
        private static List<CardExileEvent> _exileEvents;

        private static void Assert(bool ok, string what)
        {
            Console.WriteLine($"    {(ok ? "✓" : "✗")} {what}");
            if (!ok) _fail++;
        }

        public static int Run()
        {
            CardCatalog.LoadAll();
            Console.WriteLine("【D7 死亡档案/复活探针】普通死亡归档 + 点格查询 + 绿5 复活 + 湮灭/抹除/建筑/牺牲边界");
            TargetSelectionService.Current = null;
            TargetSelectionService.AiOrder = null;
            TargetSelectionService.AiOrderOverride = null;
            TargetSelectionService.ExplicitAutoOrder = null;

            var core = Setup();
            _destroyEvents = new List<CardDestroyEvent>();
            _exileEvents = new List<CardExileEvent>();
            Action<CardDestroyEvent> onDestroy = e => _destroyEvents.Add(e);
            Action<CardExileEvent> onExile = e => _exileEvents.Add(e);
            EventManager.Instance.Subscribe(onDestroy);
            EventManager.Instance.Subscribe(onExile);
            try
            {
                var p1 = core.Player1;
                var p2 = core.Player2;
                var bear = OnField(core, p1, BearId);
                Assert(bear != null && boardOk(bear, BearX, BearZ),
                    $"前置：验证熊在 (2,1)（board={CellOf(bear)}）");

                // ==================== A. 原子表/颜色/费用 ====================
                Console.WriteLine("  —— A. 原子表 + 枚举 + 色表 + 费用推导");
                var row = AtomicEffectTable.GetByHashId(ReviveAtomRef);
                Assert(row != null && row.EnumName == "Revive" && row.DisplayName == "复活"
                       && row.Description == "复活目标单位" && row.Domain == "己方墓地:生物"
                       && row.TargetFilter == "Revivable" && Math.Abs(row.Polarity - 1f) < 0.001f,
                    "原子行 5a67c4e5：枚举=Revive / 短名=复活 / 模板=复活目标单位 / 域=己方墓地:生物 / Filter=Revivable / 极性+1");
                Assert(row != null && row.ManaList != null
                       && row.ManaList[ManaType.Gray] == 0 && row.ManaList[ManaType.Red] == 0
                       && row.ManaList[ManaType.Blue] == 0 && row.ManaList[ManaType.Green] == 5,
                    "原子 ManaList=[0,0,0,5]（灰0 红0 蓝0 绿5）");
                Assert(row?.ManaList != null && row.ManaList.Total == 5f,
                    "原子表计价基数=5（绿5）");
                Assert(!(row?.Description ?? "").Contains("2026") && !(row?.Description ?? "").Contains("D7")
                       && !(row?.Description ?? "").Contains("裁定"),
                    "玩家可见模板不含日期/裁定/开发备注");
                Assert(Enum.TryParse("Revive", out AtomicEffectType reviveType) && reviveType == AtomicEffectType.Revive
                       && AtomicEffectTable.GetByType(AtomicEffectType.Revive)?.HashId == ReviveAtomRef,
                    "枚举 AtomicEffectType.Revive 已接入原子表");
                Assert(AtomColorRules.For(AtomicEffectType.Revive, row.EnumName) == SpecColor.Green,
                    "颜色审计基准：复活=绿（SpecColor.Green）");
                var general = AtomicEffectTable.GetGeneralRows();
                Assert(general.Count == 36 && general.Any(r => r.HashId == ReviveAtomRef),
                    $"一般效果表 36 行且含复活行（实际 {general.Count} 行）；全表 {AtomicEffectTable.RowCount} 行");
                Assert(TargetAxisRules.TryParseDomain(row.Domain, out var reviveAxis) && reviveAxis.Zh == "己方墓地:生物",
                    "域「己方墓地:生物」可由新语法解析");

                var reviveCard = OnHand(core, p1, ReviveId);
                Assert(reviveCard != null, "验证·复活 奇迹在手牌");
                var derived = GameActions.GetCardCost(reviveCard);
                Assert(derived != null && derived[ManaType.Green] == 5 && derived.Total == 5f,
                    $"费用推导：绿5（实际 绿{derived?[ManaType.Green]} 总{derived?.Total}）");

                // ==================== B. 死亡前候选为空 → 普通死亡归档 ====================
                Console.WriteLine("  —— B. 伤害致死 → 阵亡档案（原格/不占格/不进除外/事件）");
                var ctx = NewCtx(core, p1, p1);
                Assert(ResolveRevive(core, p1, ctx).Count == 0, "死亡前：己方墓地无目标（候选空）");

                int countersBefore = bear.GetCounterCount(KeywordRules.ArmorCounter);
                bear.AddCounters(KeywordRules.ArmorCounter, 2, p1);
                Assert(bear.GetCounterCount(KeywordRules.ArmorCounter) == countersBefore + 2, "前置：给熊挂 2 层护甲指示物");
                Assert(bear._keywords.Contains(KeywordRules.Guardian), "前置：熊带印刷关键词 Guardian");

                _destroyEvents.Clear();
                bool killed = DeathRules.TryKill(bear, DeathCause.DamageLethal, p2, core.ZoneManager);
                Assert(killed, "TryKill(DamageLethal) 返回 true");
                Assert(bear.GetZone() == Zone.Graveyard && GraveyardOf(core, p1).Contains(bear),
                    "普通死亡入持有者阵亡档案 Zone.Graveyard");
                Assert(!ExileOf(core, p1).Contains(bear), "普通死亡不进除外区");
                Assert(DeathArchive.TryGetDeathCell(bear, out int dx, out int dz) && dx == BearX && dz == BearZ,
                    $"档案原格=(2,1)（实际 ({dx},{dz})）");
                Assert(_board.CardAt(BearX, BearZ) == null && !_board.TryGetCell(bear, out _, out _),
                    "阵亡卡不占格（BoardState 无占用）");
                var rec = DeathArchive.RecordsAt(core, BearX, BearZ);
                Assert(rec.Count == 1 && rec[0] == bear && DeathArchive.HasRecordsAt(core, BearX, BearZ),
                    "点格查询 RecordsAt(2,1) 命中该阵亡记录");
                Assert(_destroyEvents.Any(e => e.DestroyedCard == bear && e.Cause == DeathCause.DamageLethal),
                    "CardDestroyEvent(DamageLethal) 照常发布（OnDeath 时点）");
                Assert(DeathArchive.IsRevivable(bear, p1, core, _board, out _, out _, out _),
                    "IsRevivable(己方, 原格空)=true");
                Assert(!DeathArchive.IsRevivable(bear, p2, core, _board, out _, out _, out var reasonOther)
                       && (reasonOther ?? "").Contains("己方"),
                    $"对方不可复活我方阵亡生物（reason={reasonOther}）");
                var candsAfterDeath = ResolveRevive(core, p1, ctx);
                Assert(candsAfterDeath.Count == 1 && candsAfterDeath[0] == bear,
                    "目标域候选：己方墓地:生物 + Revivable → 只列该阵亡熊");

                // ==================== C. 原格被占 → 不可选；双方同格记录 ====================
                Console.WriteLine("  —— C. 原格被占不可复活；同格双方阵亡记录都保留");
                var filler = PullToField(core, p1, FillerId);
                _board.PinCard(filler, BearX, BearZ);
                Assert(_board.CardAt(BearX, BearZ) == filler, "活体占住原格 (2,1)（阵亡卡不占格，可再放活体）");
                Assert(!DeathArchive.IsRevivable(bear, p1, core, _board, out _, out _, out var reasonOccupied)
                       && (reasonOccupied ?? "").Contains("占用"),
                    $"原格被占：IsRevivable=false（reason={reasonOccupied}）");
                var candsOccupied = ResolveRevive(core, p1, ctx);
                Assert(candsOccupied.Count == 0, "原格被占：复活候选为空（Revivable 过滤）");
                _board.PinCard(filler, 3, BearZ);

                var enemyFill = PullToField(core, p2, EnemyFillId);
                _board.PinCard(enemyFill, BearX, BearZ);
                bool enemyKilled = DeathRules.TryKill(enemyFill, DeathCause.DestroyEffect, p1, core.ZoneManager);
                Assert(enemyKilled && enemyFill.GetZone() == Zone.Graveyard && GraveyardOf(core, p2).Contains(enemyFill),
                    "对方小兵在同格被消灭 → 入对方阵亡档案");
                Assert(DeathArchive.TryGetDeathCell(enemyFill, out int ex, out int ez) && ex == BearX && ez == BearZ,
                    "对方阵亡记录同样记原格 (2,1)");
                var bothRecords = DeathArchive.RecordsAt(core, BearX, BearZ);
                Assert(bothRecords.Count == 2 && bothRecords.Contains(bear) && bothRecords.Contains(enemyFill),
                    "点格 RecordsAt 同时列出双方阵亡记录（2 条）");
                var ownCands = ResolveRevive(core, p1, ctx);
                Assert(ownCands.Count == 1 && ownCands[0] == bear,
                    "己方墓地域只列己方熊（对方同格记录不入候选）");

                // ==================== D. 真卡施放绿5 复活 ====================
                Console.WriteLine("  —— D. PlayCard 施放验证·复活（绿5）→ 回原格/回满/清指示物/保留关键词/离档");
                int greenBefore = core.ElementPool.GetAvailableManaCount(ManaType.Green, p1);
                bool played = GameActions.PlayCard(core, p1, reviveCard, null, Zone.Hand, 0, out string reject);
                Assert(played, $"PlayCard 施放成功（reject={reject ?? "无"}）");
                GameActions.DrainStack(core);

                Assert(bear.GetZone() == Zone.Battlefield && GraveyardOf(core, p1).Contains(bear) == false,
                    "复活后回战场且移出阵亡档案");
                Assert(_board.TryGetCell(bear, out int rx, out int rz) && rx == BearX && rz == BearZ,
                    $"回到原格 (2,1)（实际 ({rx},{rz})）");
                Assert(bear.GetLife() == bear.GetMaxLife() && bear.GetLife() == 3,
                    $"回满生命（{bear.GetLife()}/{bear.GetMaxLife()}）");
                Assert(bear.GetStamina() == bear.GetMaxStamina() && bear.GetStamina() == 2,
                    $"回满体力（{bear.GetStamina()}/{bear.GetMaxStamina()}）");
                Assert(!bear.EnumerateCounters().Any(), "清空指示物（护甲层已清）");
                Assert(bear._keywords.Contains(KeywordRules.Guardian), "保留关键词（Guardian 仍在）");
                Assert(bear.EnteredTurn == core.TurnEngine.TurnNumber, "入场记账：EnteredTurn=当前回合（复活按常规入场）");
                Assert(!DeathArchive.HasRecord(bear) && !DeathArchive.TryGetDeathCell(bear, out _, out _),
                    "复活后卡上档案身份清除");
                var remain = DeathArchive.RecordsAt(core, BearX, BearZ);
                Assert(remain.Count == 1 && remain[0] == enemyFill,
                    "点格只剩对方阵亡记录（己方记录随复活移除）");
                Assert(ExileOf(core, p1).Contains(reviveCard), "结算完毕的奇迹照常入除外区（不进阵亡档案）");
                int greenAfter = core.ElementPool.GetAvailableManaCount(ManaType.Green, p1);
                Assert(greenBefore - greenAfter == 5, $"施放实际支付绿5（{greenBefore}→{greenAfter}）");
                Assert(!DeathArchive.TryRevive(bear, p1, core, core.ZoneManager, out var reasonAgain)
                       && (reasonAgain ?? "").Contains("不在阵亡档案"),
                    $"重复复活被拒（reason={reasonAgain}）");
                Assert(ResolveRevive(core, p1, ctx).Count == 0, "复活后己方墓地无候选");

                // ==================== E. 湮灭 ====================
                Console.WriteLine("  —— E. 湮灭（ExileHandler → DeathCause.Annihilate）→ 除外区、不记档");
                var ann = PullToField(core, p2, AnnUnitId);
                Assert(_board.TryGetCell(ann, out int ax, out int az), "前置：湮灭靶标已落格");
                _destroyEvents.Clear();
                _exileEvents.Clear();
                var exileCtx = NewCtx(core, p1, p1);
                exileCtx.Targets = new List<Entity> { ann };
                new ExileHandler().Execute(new AtomicEffectInstance { Type = AtomicEffectType.Exile, RowHashId = "63a5dc1a" }, exileCtx);
                Assert(ann.GetZone() == Zone.Exile && ExileOf(core, p2).Contains(ann),
                    "湮灭：目标死亡并入持有者除外区");
                Assert(!GraveyardOf(core, p2).Contains(ann) && !DeathArchive.HasRecord(ann)
                       && DeathArchive.RecordsAt(core, ax, az).Count == 0,
                    "湮灭：不记阵亡档案、不留原格记录");
                Assert(_destroyEvents.Any(e => e.DestroyedCard == ann && e.Cause == DeathCause.Annihilate),
                    "湮灭死亡事件 CardDestroyEvent(Cause=Annihilate) 已发布");
                Assert(_exileEvents.Any(e => e.Card == ann), "CardExileEvent 照常发布（OnExile 时点）");
                Assert(!DeathArchive.IsRevivable(ann, p2, core, _board, out _, out _, out _), "除外区卡不可复活");

                // ==================== F. 建筑：耐久归零 / 摧毁 ====================
                Console.WriteLine("  —— F. 建筑普通死亡：耐久归零(LoseDurability) + 摧毁(SmashHandler)");
                var b1 = PullToField(core, p1, BuildingId);
                Assert(b1.GetCounterCount(CounterRules.DurabilityCounter) == 2,
                    $"前置：建筑入场耐久 2（实际 {b1.GetCounterCount(CounterRules.DurabilityCounter)}）");
                Assert(_board.TryGetCell(b1, out int b1x, out int b1z), "前置：建筑已落格");
                _destroyEvents.Clear();
                CounterRules.LoseDurability(core, b1, 2, "探针");
                Assert(b1.GetZone() == Zone.Graveyard && GraveyardOf(core, p1).Contains(b1),
                    "耐久归零：建筑入阵亡档案（不再进除外区）");
                Assert(!ExileOf(core, p1).Contains(b1), "耐久归零：不进除外区");
                Assert(DeathArchive.TryGetDeathCell(b1, out int dbx, out int dbz) && dbx == b1x && dbz == b1z
                       && _board.CardAt(b1x, b1z) == null,
                    $"耐久归零：原格 ({b1x},{b1z}) 入档且不占格");
                Assert(_destroyEvents.Any(e => e.DestroyedCard == b1 && e.Reason == DestroyReason.Smashed),
                    "耐久归零：CardDestroyEvent(Smashed) 照常发布");
                Assert(DeathArchive.RecordsAt(core, b1x, b1z).Contains(b1), "耐久归零：点格可查");
                Assert(!DeathArchive.IsRevivable(b1, p1, core, _board, out _, out _, out var reasonBuilding)
                       && (reasonBuilding ?? "").Contains("生物"),
                    $"建筑仍留档但不可被复活（reason={reasonBuilding}）");

                // 第二座建筑用摧毁原子
                var b2Data = new CardData
                {
                    ID = "C_VERIFY_BUILDING2", CardName = "验证建筑·摧毁", Supertype = Cardtype.Enchantment,
                    Durability = 2, Cost = CostOf((ManaType.Gray, 1)),
                };
                var b2 = InjectToField(core, p1, b2Data);
                Assert(_board.TryGetCell(b2, out int b2x, out int b2z), "前置：验证建筑2已落格");
                _destroyEvents.Clear();
                var smashCtx = NewCtx(core, p1, p1);
                smashCtx.Targets = new List<Entity> { b2 };
                new SmashHandler().Execute(new AtomicEffectInstance { Type = AtomicEffectType.Smash, RowHashId = "70150d27" }, smashCtx);
                Assert(b2.GetZone() == Zone.Graveyard && GraveyardOf(core, p1).Contains(b2),
                    "摧毁：建筑入阵亡档案（不进除外区）");
                Assert(!ExileOf(core, p1).Contains(b2) && !b2.IsAlive, "摧毁：不进除外区、标死");
                Assert(DeathArchive.TryGetDeathCell(b2, out int d2x, out int d2z) && d2x == b2x && d2z == b2z
                       && DeathArchive.RecordsAt(core, b2x, b2z).Contains(b2),
                    "摧毁：原格入档、点格可查");
                Assert(_destroyEvents.Any(e => e.DestroyedCard == b2 && e.Reason == DestroyReason.Smashed),
                    "摧毁：CardDestroyEvent(Smashed) 照常发布");
                var candsWithBuilding = ResolveRevive(core, p1, ctx);
                Assert(candsWithBuilding.All(c => c != b1 && c != b2),
                    "复活候选不含阵亡建筑（域类别=生物）");

                // ==================== G. 牺牲 ====================
                Console.WriteLine("  —— G. 牺牲 → 直接除外，+1 临时灰");
                var sacUnit = PullToField(core, p1, SacUnitId);
                Assert(sacUnit._keywords.Contains(KeywordRules.Indestructible), "前置：牺牲靶标带不灭关键词");
                Assert(_board.TryGetCell(sacUnit, out int sx, out int sz), "前置：牺牲靶标已落格");
                int grayBefore = core.ElementPool.GetAvailableManaCount(ManaType.Gray, p1);
                _destroyEvents.Clear();
                var sacCtx = NewCtx(core, p1, p1);
                sacCtx.Targets = new List<Entity> { sacUnit };
                new SacrificeHandler().Execute(new AtomicEffectInstance { Type = AtomicEffectType.Sacrifice, RowHashId = "84136d36" }, sacCtx);
                Assert(sacUnit.GetZone() == Zone.Exile && ExileOf(core, p1).Contains(sacUnit),
                    "牺牲不灭生物直接除外");
                Assert(!DeathArchive.HasRecord(sacUnit) && _board.CardAt(sx, sz) == null
                    && !_destroyEvents.Any(e => e.DestroyedCard == sacUnit), "牺牲释放占位且不触发死亡");
                Assert(core.ElementPool.GetAvailableManaCount(ManaType.Gray, p1) == grayBefore + 1,
                    $"牺牲：+1 临时灰（{grayBefore}→{core.ElementPool.GetAvailableManaCount(ManaType.Gray, p1)}）");

                var pooled = core.ElementPool.GetPooledCards(p1).FirstOrDefault(pc => pc?.SourceCard != null);
                Assert(pooled != null, "前置：元素池有地牌可牺牲");
                var landCard = pooled.SourceCard;
                int gray2 = core.ElementPool.GetAvailableManaCount(ManaType.Gray, p1);
                var sacLandCtx = NewCtx(core, p1, p1);
                sacLandCtx.Targets = new List<Entity> { landCard };
                new SacrificeHandler().Execute(new AtomicEffectInstance { Type = AtomicEffectType.Sacrifice, RowHashId = "84136d36" }, sacLandCtx);
                Assert(landCard.GetZone() == Zone.Exile && !DeathArchive.HasRecord(landCard),
                    "R05 牺牲地牌直接除外");
                Assert(!core.ElementPool.GetPooledCards(p1).Any(pc => pc?.SourceCard == landCard), "牺牲地牌：已出池");
                Assert(core.ElementPool.GetAvailableManaCount(ManaType.Gray, p1) == gray2 + 1,
                    "牺牲地牌：+1 临时灰");
                Assert(core.ZoneManager.GetCards(p1, Zone.Graveyard).Count(c => c == landCard) == 0
                       && DeathArchive.RecordsAt(core, BearX, BearZ).All(c => c != landCard),
                    "牺牲地牌：不入档案");

                // ==================== H. 抹除 ====================
                Console.WriteLine("  —— H. 抹除 → 不进档案/不进除外/不留残骸；已有档案记录一并清理");
                var eraseUnit = PullToField(core, p2, EraseUnitId);
                Assert(_board.TryGetCell(eraseUnit, out int erx, out int erz), "前置：抹除靶标已落格");
                var eraseCtx = NewCtx(core, p1, p1);
                eraseCtx.Targets = new List<Entity> { eraseUnit };
                new EraseHandler().Execute(new AtomicEffectInstance { Type = AtomicEffectType.Erase, RowHashId = "96155537" }, eraseCtx);
                Assert(eraseUnit.GetZone() == Zone.None && !InAnyZone(core, p2, eraseUnit),
                    "抹除：目标直接移除卡信息（不在任何区域）");
                Assert(!GraveyardOf(core, p2).Contains(eraseUnit) && !ExileOf(core, p2).Contains(eraseUnit),
                    "抹除：不进阵亡档案、不进除外区");
                Assert(!DeathArchive.HasRecord(eraseUnit) && _board.CardAt(erx, erz) == null,
                    "抹除：无档案记录、不占格");
                Assert(!_destroyEvents.Any(e => e.DestroyedCard == eraseUnit),
                    "抹除：不发 CardDestroyEvent（非死亡）");

                // 已有档案记录清理：抹除档案中的对方阵亡小兵（(2,1) 记录）
                Assert(DeathArchive.RecordsAt(core, BearX, BearZ).Contains(enemyFill), "前置：对方小兵仍在阵亡档案");
                var erase2Ctx = NewCtx(core, p1, p1);
                erase2Ctx.Targets = new List<Entity> { enemyFill };
                new EraseHandler().Execute(new AtomicEffectInstance { Type = AtomicEffectType.Erase, RowHashId = "96155537" }, erase2Ctx);
                Assert(!GraveyardOf(core, p2).Contains(enemyFill) && !ExileOf(core, p2).Contains(enemyFill)
                       && !DeathArchive.HasRecord(enemyFill),
                    "抹除已有档案：移除档案卡、清记录、不进除外区");
                Assert(DeathArchive.RecordsAt(core, BearX, BearZ).Count == 0,
                    "抹除已有档案：该格阵亡记录清空（点格不再有阵亡信息）");

                // ==================== I. 联机快照：阵亡档案公开 + 原格 + 计数 ====================
                Console.WriteLine("  —— I. 快照：Graveyard 区公开、阵亡原格 CellX/CellZ、GraveyardCount=实际档案数");
                var snap = NetSnapshotBuilder.Build(core, 0, fullInfo: false, board: _board);
                var g1 = snap.ZoneCards.FirstOrDefault(z => z.Seat == 0 && z.Zone == (int)Zone.Graveyard);
                Assert(g1 != null && g1.Cards.Any(c => c.RuntimeId == b1.RuntimeId)
                       && !g1.Cards.Any(c => c.RuntimeId == sacUnit.RuntimeId)
                       && snap.DeathHistory.Any(r => r.CardId == b1.ID && !r.Creature)
                       && !snap.DeathHistory.Any(r => r.CardId == sacUnit.ID),
                    "快照历史保留建筑，牺牲不入档");
                var b1State = g1?.Cards.FirstOrDefault(c => c.RuntimeId == b1.RuntimeId);
                Assert(b1State != null && b1State.CellX == b1x && b1State.CellZ == b1z,
                    $"快照阵亡记录带原格（建筑原格 ({b1x},{b1z}) → CellX={b1State?.CellX},CellZ={b1State?.CellZ}）");
                Assert(!g1.Cards.Any(c => c.RuntimeId == bear.RuntimeId),
                    "已复活的熊不在快照阵亡档案区（回到战场区）");
                var battle1 = snap.ZoneCards.FirstOrDefault(z => z.Seat == 0 && z.Zone == (int)Zone.Battlefield);
                Assert(battle1 != null && battle1.Cards.Any(c => c.RuntimeId == bear.RuntimeId),
                    "复活的熊在快照战场区");
                var ps1 = snap.Players.First(p => p.Seat == 0);
                int liveGrave = core.ZoneManager.GetCards(p1, Zone.Graveyard).Count;
                Assert(ps1.GraveyardCount == liveGrave,
                    $"PlayerState.GraveyardCount=实际阵亡档案数（{ps1.GraveyardCount} == {liveGrave}）");
                var g2 = snap.ZoneCards.FirstOrDefault(z => z.Seat == 1 && z.Zone == (int)Zone.Graveyard);
                Assert(g2 != null && g2.Cards.Length == 0,
                    "对方阵亡档案已清空（湮灭/抹除均不入档）");
            }
            finally
            {
                EventManager.Instance.Unsubscribe(onDestroy);
                EventManager.Instance.Unsubscribe(onExile);
                Teardown();
            }

            Console.WriteLine();
            Console.WriteLine(_fail == 0 ? "D7 死亡档案/复活探针：通过" : $"D7 死亡档案/复活探针：失败 {_fail} 项");
            return _fail == 0 ? 0 : 1;
        }

        // ==================== 夹具 ====================

        private static GameCore Setup()
        {
            var core = GameCore.Instance;
            var deck1 = new List<CardData>
            {
                CardCatalog.GetById(LandId), CardCatalog.GetById(LandId), CardCatalog.GetById(LandId),
                NewUnit(BearId, "验证熊", 2, 3, 2, KeywordRules.Guardian),
                NewUnit(FillerId, "验证占位兵", 1, 1, 1),
                NewUnit(SacUnitId, "验证牺牲靶", 1, 2, 1, KeywordRules.Indestructible),
                NewBuilding(BuildingId, "验证建筑"),
                NewReviveSpell(),
            };
            var deck2 = new List<CardData>
            {
                CardCatalog.GetById(LandId), CardCatalog.GetById(LandId),
                NewUnit(EnemyUnitId, "验证敌方兵", 1, 2, 1),
                NewUnit(EnemyFillId, "验证敌方占位兵", 1, 1, 1),
                NewUnit(AnnUnitId, "验证湮灭靶", 1, 2, 1),
                NewUnit(EraseUnitId, "验证抹除靶", 1, 2, 1),
            };
            core.InitGame(deck1, deck2, copiesPerCard: 1, rngSeed: RngSeed, lockDeckOrder: true,
                skipOpeningDraw: true, deferStart: true, ai1: true, ai2: true);
            core.Player1.IsAI = true;
            core.Player2.IsAI = true;
            _board = new GameBoard.BoardState(core, core.Player1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat());
            _board.EnableAutoResync();
            CombatSystem.AdjacentResolver = _board.FlankNeighbors;
            CombatSystem.RoleAdjacentResolver = _board.FlankNeighborsOfRole;
            GameBoard.MoveUnitRules.Attach(_board);

            var sc = new TutorialScenario
            {
                startTurn = 20,
                player = new TutorialSideState
                {
                    landCapBonus = 20,
                    bank = new[] { 0, 0, 0, 30 }, // 绿 30（临时钱包，本回合可用）
                    hand = new List<string> { ReviveId },
                    units = new List<TutorialUnitSpec>
                    {
                        new TutorialUnitSpec { card = BearId, x = BearX, z = BearZ },
                    },
                    lands = new List<TutorialLandSpec>
                    {
                        new TutorialLandSpec { card = LandId, tokenType = "Blue" },
                        new TutorialLandSpec { card = LandId, tokenType = "Blue" },
                    },
                },
                ai = new TutorialSideState { landCapBonus = 10, bank = new[] { 0, 0, 0, 0 } },
            };
            TutorialScenarioSeeder.Apply(core, sc, _board);
            core.StartGame();
            return core;
        }

        private static void Teardown()
        {
            GameBoard.MoveUnitRules.Detach();
            _board?.Dispose();
            _board = null;
            CombatSystem.AdjacentResolver = null;
            CombatSystem.RoleAdjacentResolver = null;
        }

        private static ElementCost CostOf(params (ManaType color, float amount)[] entries)
        {
            var c = new ElementCost();
            foreach (var (color, amount) in entries) c[color] = amount;
            return c;
        }

        private static CardData NewUnit(string id, string name, int power, int life, int stamina, params string[] keywords)
        {
            var d = new CardData
            {
                ID = id, CardName = name, Supertype = Cardtype.Creature,
                Power = power, Life = life, Stamina = stamina,
                AttackAbility = true, GuardAbility = true, Cost = CostOf((ManaType.Gray, 1)),
            };
            if (keywords != null) d.Keywords.AddRange(keywords);
            return d;
        }

        private static CardData NewBuilding(string id, string name)
            => new CardData
            {
                ID = id, CardName = name, Supertype = Cardtype.Enchantment, Durability = 2,
                Cost = CostOf((ManaType.Gray, 1)),
            };

        private static CardData NewReviveSpell()
            => new CardData
            {
                ID = ReviveId, CardName = "验证·复活", Supertype = Cardtype.Spell,
                Cost = CostOf((ManaType.Green, 5)),
                Effects = new List<CardEffectData>
                {
                    new CardEffectData
                    {
                        Id = "VERIFY_REVIVE_FX",
                        DisplayName = "复活目标单位",
                        Description = "复活目标单位",
                        TriggerTiming = (int)TriggerTiming.Activate_Active,
                        ActivationType = (int)EffectActivationType.Voluntary,
                        SelectionMode = 0, // 选一
                        TargetCount = 1,
                        AtomicEffects = new List<AtomicEffectEntry>
                        {
                            new AtomicEffectEntry { refId = ReviveAtomRef },
                        },
                    },
                },
            };

        private static Card OnField(GameCore core, Player p, string id)
            => core.ZoneManager.GetCards(p, Zone.Battlefield).FirstOrDefault(c => c.ID == id);

        private static Card OnHand(GameCore core, Player p, string id)
            => core.ZoneManager.GetCards(p, Zone.Hand).FirstOrDefault(c => c.ID == id);

        private static List<Card> GraveyardOf(GameCore core, Player p) => core.ZoneManager.GetCards(p, Zone.Graveyard);
        private static List<Card> ExileOf(GameCore core, Player p) => core.ZoneManager.GetCards(p, Zone.Exile);

        private static bool InAnyZone(GameCore core, Player p, Card card)
        {
            foreach (Zone z in Enum.GetValues(typeof(Zone)))
                if (core.ZoneManager.GetCards(p, z).Contains(card)) return true;
            return false;
        }

        private static string CellOf(Card c)
            => c != null && _board != null && _board.TryGetCell(c, out int x, out int z) ? $"({x},{z})" : "(未落格)";

        private static bool boardOk(Card c, int x, int z)
            => c != null && _board != null && _board.TryGetCell(c, out int cx, out int cz) && cx == x && cz == z;

        private static Card PullToField(GameCore core, Player p, string id)
        {
            var deck = core.ZoneManager.GetCards(p, Zone.Deck);
            var card = deck.FirstOrDefault(c => c.ID == id)
                       ?? core.ZoneManager.GetCards(p, Zone.Hand).FirstOrDefault(c => c.ID == id);
            if (card == null)
            {
                TideLog.Warn($"[DeathReviveProbe] 牌库/手牌找不到 {id}");
                return null;
            }
            var from = card.GetZone();
            core.ZoneManager.MoveCard(card, p, from, Zone.Hand);
            if (!core.ZoneManager.TryMoveToBattlefield(card, p, Zone.Hand))
            {
                TideLog.Warn($"[DeathReviveProbe] 入场失败 {id}");
                return null;
            }
            return card;
        }

        private static Card InjectToField(GameCore core, Player p, CardData data)
        {
            var deck = CardLoader.BuildDeck(new List<CardData> { data }, 1);
            var card = deck[0];
            var container = core.ZoneManager.GetZoneContainer(p);
            card.SetController(p);
            container.Add(card, Zone.Hand);
            core.ZoneManager.TryMoveToBattlefield(card, p, Zone.Hand);
            return card;
        }

        private static EffectExecutionContext NewCtx(GameCore core, Player controller, Entity source)
            => new EffectExecutionContext
            {
                Controller = controller, Source = source,
                ZoneManager = core.ZoneManager, ElementPool = core.ElementPool,
            };

        /// <summary>按表行域「己方墓地:生物」+ Filter「Revivable」走真实候选解析链（ResolveCandidates）。</summary>
        private static List<Entity> ResolveRevive(GameCore core, Player p1, EffectExecutionContext ctx)
        {
            AtomicEffectTable.GetByHashId(ReviveAtomRef);
            if (!TargetAxisRules.TryParseDomain("己方墓地:生物", out var axis)) return new List<Entity>();
            axis.Filter = "Revivable";
            ctx.Controller = p1;
            return EffectHandlerRegistry.ResolveCandidates(axis, axis.Filter, ctx);
        }
    }
}

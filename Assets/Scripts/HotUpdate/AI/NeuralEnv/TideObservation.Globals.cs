using System;
using System.Collections.Generic;
using System.IO;
using CardCore;
using CardCore.Attribute;
using GameBoard;

namespace CardCore.AI.NeuralEnv
{
        // D4 拆分（2026-12-02）：全局块写入（WriteGlobals/剩余元素/英雄技能块/计数）；类本体、字段与枚举入口仍在 TideObservation.cs。
    public sealed partial class TideObservation
    {
        private void WriteGlobals(GameCore core, Player me, Player opp, bool responseContext,
            BoardState board = null)
        {
            var g = Globals;
            var zm = core.ZoneManager;
            var ep = core.ElementPool;

            g[0] = me.GetLife() / 30f;
            g[1] = opp.GetLife() / 30f;
            g[2] = core.TurnEngine.TurnNumber / 40f;
            g[3] = (int)(core.TurnEngine.CurrentPhase?.Phase ?? PhaseType.Standby); // 0/1/2
            g[4] = ReferenceEquals(me, core.TurnEngine.TurnPlayer) ? 1f : 0f; // is_my_turn（决策座次视角）
            // S3b（2026-11-04 删发动区）：手牌计数剔除施放中的卡（IsPendingCast 单口全域剔除）——
            // 卡留手牌但不可用（弃牌/上限/展示已剔），观测口径与可用手牌对齐。
            var se = core.StackEngine;
            g[5] = se != null ? zm.GetCards(me, Zone.Hand).FindAll(c => !se.IsPendingCast(c)).Count : zm.GetCards(me, Zone.Hand).Count;
            g[6] = se != null ? zm.GetCards(opp, Zone.Hand).FindAll(c => !se.IsPendingCast(c)).Count : zm.GetCards(opp, Zone.Hand).Count;
            // v15 拆场地：战场计数只数单位（剔场地——场地存在性由专用槽 valid+zoneKind=10 表达）
            g[7] = BattlefieldUnitCount(zm, me);
            g[8] = BattlefieldUnitCount(zm, opp);
            g[9] = ep.GetPooledCards(me).Count;
            g[10] = ep.GetPooledCards(opp).Count;
            g[11] = zm.GetCards(me, Zone.Graveyard).Count / 30f;
            g[12] = zm.GetCards(opp, Zone.Graveyard).Count / 30f;
            g[13] = zm.GetCards(me, Zone.Deck).Count / 60f;
            g[14] = zm.GetCards(opp, Zone.Deck).Count / 60f;
            g[15] = zm.GetCards(me, Zone.Exile).Count;  // v3 新增：放逐计数（v2 完全缺失）
            g[16] = zm.GetCards(opp, Zone.Exile).Count;
            // g[17..28] 临时钱包（现取现用：效果授予元素，回合末清空）——原六色块（维度 v3 冻结）：
            // 2026-10-28 P2 席位收缩删白/黑后实际四色（Gray/Red/Blue/Green=枚举 0..3），
            // g[21][22]/g[27][28] 死位恒 0（四色残留位——g[36]/g[37] 已于 2026-12-03 复活载临时护甲）；
            // 临时灰钱包（2026-10-23 起为 Any 彩、2026-12-23 D1 改读灰）**已进观测**：v19 剩余可用元素块 g[62]/g[68] 单独成维
            //（牺牲/蛰伏入账的临时彩——旧口径「不进观测」2026-11-20 作废，绿套补盲定案）
            for (int i = 0; i <= (int)ManaType.Green; i++) g[17 + i] = ep.GetPool(me).TempElements[(ManaType)i];
            for (int i = 0; i <= (int)ManaType.Green; i++) g[23 + i] = ep.GetPool(opp).TempElements[(ManaType)i];
            g[29] = core.StackEngine.IsEmpty ? 0f : 1f; // 栈占用（二值）
            g[30] = FieldValueReward.TotalValue(core, me) / 30f;  // 己方全资源价值（观测口径含手牌；归一化只为数值健康）
            g[31] = FieldValueReward.TotalValue(core, opp) / 30f;
            // 地牌上限（2026-10-15：自然封顶 10+成长无上限——归一化基准 14 保持 v3 训练分布不变，超出饱和到 1）
            g[32] = Math.Min(ep.GetLandCap(me) / 14f, 1f);
            g[33] = Math.Min(ep.GetLandCap(opp) / 14f, 1f);
            // g[34]/g[35]（2026-11-20，AI训练说明 §4.6）：角色护甲层数 /5——后手开局补偿（2026-12-23 D2 起
            // =+5 永久护甲 ArmorCounter）必须可见，否则模型只能从「莫名少掉的血」反推。视角与 g[0]/g[1] 生命一致（me/opp）。
            // g[36]/g[37]（2026-12-03 复活原黑白死位）：角色**临时护甲**层数 /5——后手补偿 2026-12-03~12-22
            // 曾为 10 层临时护甲，2026-12-23 起改回永久护甲；本两位保留承载卡牌投放的临时护甲（小精灵 +4 等，
            // 对手回合末整清），维度序不变（v3 冻结；旧权重仍可载）。
            g[34] = me != null ? me.GetCounterCount(Attribute.KeywordRules.ArmorCounter) / 5f : 0f;
            g[35] = opp != null ? opp.GetCounterCount(Attribute.KeywordRules.ArmorCounter) / 5f : 0f;
            g[36] = me != null ? me.GetCounterCount(Attribute.KeywordRules.TempArmorCounter) / 5f : 0f;
            g[37] = opp != null ? opp.GetCounterCount(Attribute.KeywordRules.TempArmorCounter) / 5f : 0f;

            // 英雄技能块（绝对座次序：P1=38 / P2=42）
            WriteHeroSkillBlock(core, core.Player1, 38);
            WriteHeroSkillBlock(core, core.Player2, 42);

            var stack = core.StackEngine.GetStackContents(); // Reverse 序（栈顶在末位）
            g[46] = Math.Min(stack.Count, 16) / 16f;          // 栈深度（归一化 /16）
            var top = stack.Count > 0 ? stack[stack.Count - 1] : null;
            g[47] = top?.Source is Card topCard ? Math.Max(0, IndexOfCard(core, me, topCard)) / MaxCardsTotal : 0f;
            g[48] = top?.Definition != null
                ? TideCardIndex.IndexOfEffectDefinition(top.Definition) / 1024f
                : 0f; // 同动作特征 [6] 口径（cast/攻击/SBA 栈顶无效果定义 = 0）
            g[49] = responseContext ? 1f : 0f;                // 决策上下文（0=己方 Main / 1=响应窗口）
            // v9 对方牌库开局标签（g[50..57]，契约 §5）：GameCore.OriginalDeckOf 入局快照计算，
            // 整局恒定（真实玩家口径=开局展示的标签，不随抽牌变化）
            var deckTags = DeckTagsOf(core.OriginalDeckOf(opp));
            for (int i = 0; i < deckTags.Length; i++)
                g[DeckTagStart + i] = deckTags[i];
            // v21 己方牌库开局标签（v25 起 g[90..97]，卡组分布与策略分界）：与对方块同函数同口径
            //（DeckTagsOf 单源、入局快照、整局恒定）——「我是哪套」显式可见（此前只有对方有，
            // 己方只能从牌库块反推）。g[98] deckTruncated 由 WriteOwnDeck 写（牌库块截断标记）。
            var ownDeckTags = DeckTagsOf(core.OriginalDeckOf(me));
            for (int i = 0; i < ownDeckTags.Length; i++)
                g[OwnDeckTagStart + i] = ownDeckTags[i];

            // v21 定稿（2026-11-24 回到一期目标 B0.3）手牌上限三槽：上限走 RuleHooks.GetHandLimit
            // 单源（线性计数，与 g[5]/g[6] 手牌计数同族）；g[101]=己方超上限剩余待弃——弃牌进行中
            //（停靠步：回合可能已切换到对方，以门快照归属为准）取 HandLimitDiscardGate 剩余；
            // 否则按 g[5] 同口径有效手牌（已剔施放中）算差——**不再分回合**（2026-12-23 D3：任意回合均可超限，
            // 旧「对手回合恒 0」随入手闸改投除外区退役；对手回合超限时己方下个回合末仍须弃）。
            g[HandLimitSelfSlot] = RuleHooks.GetHandLimit(me);
            g[HandLimitOppSlot] = RuleHooks.GetHandLimit(opp);
            var pendingSnap = HandLimitDiscardGate.Snapshot();
            int pendingOver = ReferenceEquals(pendingSnap.player, me) ? pendingSnap.over : 0;
            int overIfOwnTurn = Math.Max(0, (int)g[5] - (int)g[HandLimitSelfSlot]);
            g[PendingDiscardSlot] = Math.Max(pendingOver, overIfOwnTurn);

            // v24（2026-12-01 P2）绿计划量八槽（v25 起 g[102..109]）：判据走 GreenPlan 共享单源——与脚本
            // 固定段同判据（相位刻度=ForcePlayCard turn==1/3/5 激活；可付总额=GetRemainingElementTotal
            // 与 g[58..69] 元素块同源；缺口基准=GreenPlan 常量 LandTarget 11 / ReturnBaseCost 6 /
            // PantherMinTotal 15）。非循环卡组（归根<5）：相位恒自由段（g[105]=1），四量全 0。
            if (GreenPlan.IsLoopDeck(core, me))
            {
                int phase = GreenPlan.PlanPhase(core, me);
                g[PlanPhaseStart + phase] = 1f;
                int payable = ep.GetRemainingElementTotal(me); // 钱包 TempElements 总和 + 未横置地牌张数
                g[LandGapSlot] = Clamp((GreenPlan.LandTarget - GreenPlan.TotalLands(core, me)) / 11f, 0f, 1f);
                g[ReturnGapSlot] = Clamp((GreenPlan.ReturnBaseCost - payable) / 6f, 0f, 1f);
                g[PantherGapSlot] = Clamp((GreenPlan.PantherMinTotal - payable) / 15f, 0f, 1f);
                var keep = GreenPlan.BuildKeepSet(core, me);
                g[KeepSizeSlot] = keep != null ? Math.Min(keep.Count, 5) / 5f : 0f;
                // 2026-12-07 判别闸可读特征（给状态不给答案）：key 计数 + M1Done + M2Key。
                // 模型自己做 M1/M2 判断；这里只把手牌构成与「M1 是否已完成」显式化，
                // 不再要求编码器从 pooled global 里数牌/逆推脚本记账。
                g[HandSpiritSlot] = Clamp(GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) / 4f, 0f, 1f);
                g[HandBloomSlot] = Clamp(GreenPlan.HandCopies(core, me, GreenPlan.NameBloom) / 4f, 0f, 1f);
                g[HandReturnSlot] = Clamp(GreenPlan.HandCopies(core, me, GreenPlan.NameReturn) / 4f, 0f, 1f);
                g[M1DoneSlot] = GreenPlan.M1Completed(core, me) ? 1f : 0f;
                g[M2KeySlot] = (GreenPlan.HandCopies(core, me, GreenPlan.NameBloom) > 0
                                && GreenPlan.HandCopies(core, me, GreenPlan.NameReturn) > 0) ? 1f : 0f;
            }
            else
            {
                g[PlanPhaseStart + GreenPlan.PhaseFree] = 1f; // 非绿：无计划相位（四量恒 0）
            }

            // v19 剩余可用元素块（g[58..63]=me / g[64..69]=opp，绿套补盲）：
            // 逐色「钱包余额 + 未横置地牌张数」+ Any 单独成维 + 总量——「还差几点出大哥」
            //「对手能不能响应/斩杀」可算；牺牲/蛰伏的 +1 Any 收益首次可见。
            WriteRemainingElements(ep, me, 58);
            WriteRemainingElements(ep, opp, 64);

            // v20 己方格块（g[70..89]，计划 §3.4 召唤落位/团结观测；v25 战场 9→10 格）：
            // UnitCells 下标序 10 格——[70..79] 占用码（0=空/1=己方/2=敌方，/2）；[80..89] 各格
            // 6 邻己方**生物**数/6（团结口径单源 SummonPlacementRules.AdjacentOwnCreatures；
            // 空格邻接不可从卡特征导出，落格/召唤计划行的价值直读输入）。
            // 无棋盘（无头降级/服务器）=全 0 不炸。
            if (board != null && me != null)
            {
                var cells = BoardLayout.UnitCells(board.PlayerIndex(me));
                for (int i = 0; i < cells.Count && i < 10; i++)
                {
                    var occupant = board.CardAt(cells[i].x, cells[i].z);
                    g[70 + i] = (occupant == null ? 0f
                        : ReferenceEquals(occupant.GetController(), me) ? 1f : 2f) / 2f;
                    g[80 + i] = SummonPlacementRules.AdjacentOwnCreatures(board, cells[i].x, cells[i].z, me) / 6f;
                }
            }
        }

        /// <summary>v19 剩余可用元素 6 维块（g[58..63]=me / g[64..69]=opp，2026-11-20 绿套补盲）：
        /// [b..b+3] 四色剩余（=该色钱包余额 + 该色未横置地牌张数，/10）、[b+4] 临时灰钱包（/10——2026-12-23 D1 起由 Any 彩改读灰；
        /// 地牌不锁 Any——只在钱包）、[b+5] 剩余总量（/20，GetRemainingElementTotal 同源）。
        /// 与脚本侧判据（BlueControlStrategy/RedAggroStrategy 的 GetRemainingElementTotal 族）
        /// 同资源口径；观测不另除钳（钱包持有 2026-11-21 起引擎侧封顶地牌上限——CreditTempWallet
        /// 单源；特征保持线性计数，与手牌计数 g[5]/g[6] 同族）。</summary>
        private void WriteRemainingElements(ElementPoolSystem ep, Player p, int b)
        {
            var g = Globals;
            var pool = ep.GetPool(p);
            for (int i = 0; i <= (int)ManaType.Green; i++)
            {
                int wallet = pool.TempElements.ContainsKey((ManaType)i) ? pool.TempElements[(ManaType)i] : 0;
                int untapped = 0;
                if (pool.PooledCards != null)
                    foreach (var pc in pool.PooledCards)
                        if (pc != null && !pc.IsTapped && pc.LockedColor == (ManaType)i) untapped++;
                g[b + i] = (wallet + untapped) / 10f;
            }
            // g[b+4]（2026-12-23 D1 用户定案：Any 钱包特征改读**灰钱包**——彩退役为无生产者、牺牲/蛰伏改发临时灰；
            // 维度序不变 v3 冻结，旧权重可载但分布变了需重训）
            g[b + 4] = (pool.TempElements.ContainsKey(ManaType.Gray) ? pool.TempElements[ManaType.Gray] : 0) / 10f;
            g[b + 5] = ep.GetRemainingElementTotal(p) / 20f;
        }

        /// <summary>英雄技能 4 维块（契约 g[38..41]=P1 / g[42..45]=P2，绝对座次序）：
        /// [hasSkill, 本回合已用(tapped), 累计使用/10, 角色攻击弹药/5（v3 启用原预留维——
        /// HeroAttackCounter 层数即角色攻击资格与反伤力度）]。技能卡本体在场地区槽 [45] 逐卡编码。</summary>
        private void WriteHeroSkillBlock(GameCore core, Player p, int b)
        {
            var g = Globals;
            var card = p != null ? HeroSkillSystem.ResolveSkillCard(core, p) : null;
            bool has = card != null;
            g[b] = has ? 1f : 0f;
            g[b + 1] = has && card.IsTapped() ? 1f : 0f; // 本回合已用（回合开始重置）
            g[b + 2] = has ? HeroSkillSystem.GetTotalUses(core, p) / 10f : 0f;
            g[b + 3] = p != null ? p.GetCounterCount(Attribute.CounterRules.HeroAttackCounter) / 5f : 0f;
        }

        private static float Clamp(float v, float min, float max)
            => v < min ? min : (v > max ? max : v);

        /// <summary>战场单位数（2026-12-03 场地概念移除后=战场区卡数，与战场槽 [0..9]〔v25 10 槽〕编码口径一致）。</summary>
        private static int BattlefieldUnitCount(ZoneManager zm, Player p)
        {
            int n = 0;
            var cards = zm.GetCards(p, Zone.Battlefield);
            if (cards == null) return 0;
            foreach (var c in cards)
                if (c != null) n++;
            return n;
        }
    }
}

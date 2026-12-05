using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI.NeuralEnv
{
    /// <summary>
    /// 绿线 option 整段执行器（v24 2026-12-01 P2 结构段；2026-12-02 修复版，见
    /// docs/GreenOption执行器修复计划_2026-12.md）。
    ///
    /// GreenCycle=14 的 [4]modeIndex 0..3：0=旧两步（LegalActionEnumerator.ApplyGreenCycle 保留兼容）、
    /// 1=OpenT2、2=OpenT4、3=Payoff——脚本判时机、本类整段同步执行。
    ///
    /// 2026-12-02 第一轮修复（打牌直构正口 / 精灵显式减费 / 献前守恒闸 / Payoff 段形 / 段内保留集）：
    /// · 打牌改直构 TideAction 走 LegalActionEnumerator.Apply 正口（引擎终审），不再「重枚举行找目标」；
    /// · 小精灵减费显式带目标（镜像脚本 CostDownTargetScore 落点：T1/T2/T4 尾给沃土、T4 归根前给归根、
    ///   Payoff 给阿格洛斯）；
    /// · 牺牲前守恒闸：预演「牺牲后可用费 ≥ 归根/沃土折后价」，不满足在**献之前**中止（LastBroken=false）；
    /// · Payoff 段形对齐脚本 T5/T6 费基：沃土先行（差费继续）+ 后手 2 小精灵牺牲前下场；
    /// · LayLandsTo 段内保留集（本段后续图元还要用的牌不烧）；Sacrifice 成功后置 LastBroken=true。
    ///
    /// 2026-12-02 第二轮（G0 复核 200 局：失败 44/296=14.9%；同批对照 27/200 后确认为 option 臂、
    /// 不是纯脚本基线——纯脚本同构建实测 49/200=24.5%，见下）：
    /// · R1 守恒闸改「钱包 + 未横置地 − 被献的未横置地 + 每献 1 张 1 彩」，并支持预扣段内开销（debit）
    ///   ——旧式只看临时钱包（mana=1/pay=4），系统性低估；
    /// · R2 新增 CanStart(mode)：技能未横置 + key 齐 + 预扣沃土#2/精灵后仍付得起——入口可完成性；
    /// · R3 A 档入口闸单源（OptionGateReady）：闸就绪时脚本技能不横置（防 sac:norow），_optionTried 后放行；
    /// · R4 LAE option 行（mode2/3）加 CanStart：付不出的局不出行、模型不可选；
    /// · R5 端态断言 VerifyEndState：OpenT4 成功⇒归根在墓、Payoff 成功⇒阿格洛斯在战场，不符计数 EndStateFails。
    /// 修复后同构建 2×200 局：A 档 103/400=25.75%（脚本基线 49/200=24.5%，−5pp 门内）、
    /// option 失败 0/341、端态不符 0、M3|M2=61.5%（详见修复计划 §4）。
    /// </summary>
    public static class GreenOptionExecutor
    {
        public const int ModeGreenCycle = 0; // 旧两步（牺牲→归根），由 LAE.ApplyGreenCycle 处理
        public const int ModeOpenT2 = 1;     // 落地 → 2 精灵 → 献 → 沃土
        public const int ModeOpenT4 = 2;     // 落地 → 沃土#2 → 全献 → 归根 → 重铺 → 沃土#3
        public const int ModePayoff = 3;     // 沃土 → （后手 2 精灵）→ 献 → 归根 → 重铺 → 阿格洛斯
        /// <summary>B 阶段尾段 option（2026-12-04 用户目标）：Setup（沃土/献/归根）由模型自己做，
        /// 本档只做 CastPayoff = 重铺到 11 → 阿格洛斯（差费时补沃土/精灵）。用于把 T5 起手到大哥的
        /// 15 个手工动作压成「沃土 + 献&归根 + 尾段」3 个决策，同时保留"模型自己开链"。</summary>
        public const int ModePayoffCast = 4;

        /// <summary>最近一次失败图元（诊断只读：段名:图元:原因；成功后为 null）。</summary>
        public static string LastFail;

        /// <summary>最近一次 Apply 失败时是否已发生不可逆消耗（牺牲成功过）——
        /// true=Broken（局面已损），false=Aborted（献之前中止，可安全交还脚本接管）。</summary>
        public static bool LastBroken;

        public static bool Apply(GameCore core, Player me, int modeIndex)
        {
            LastFail = null;
            LastBroken = false;
            bool ok;
            switch (modeIndex)
            {
                case ModeOpenT2: ok = ApplyOpenT2(core, me); break;
                case ModeOpenT4: ok = ApplyOpenT4(core, me); break;
                case ModePayoff: ok = ApplyPayoff(core, me); break;
                case ModePayoffCast: ok = CastPayoff(core, me); break; // B 阶段：只做尾段
                default: return false; // mode 0 不走这里（LAE.Apply 分发前置分流）
            }
            if (ok) VerifyEndState(core, me, modeIndex); // G0 门③：返回成功但端态不符 = 0
            if (Environment.GetEnvironmentVariable("TIDE_DEBUG_OPT") == "1")
                Console.WriteLine($"[opt] mode={modeIndex} ok={ok} fail={LastFail ?? "-"} lay={LastLayStop ?? "-"}"
                    + $" detail={LastFailDetail ?? "-"}");
            return ok;
        }

        /// <summary>端态不符计数（G0 门③证据）：Apply/CastPayoff 返回 true 但可观测端态不成立。</summary>
        public static int EndStateFails;

        private static void VerifyEndState(GameCore core, Player me, int modeIndex)
        {
            bool bad = false;
            if (modeIndex == ModeOpenT4)
                bad = !HasInZone(core, me, Zone.Graveyard, GreenPlan.NameReturn);   // 归根必须已结算
            else if (modeIndex == ModePayoff || modeIndex == ModePayoffCast)
                bad = !HasInZone(core, me, Zone.Battlefield, GreenPlan.NamePanther); // 阿格洛斯必须已入场
            if (bad)
            {
                EndStateFails++;
                Console.WriteLine($"[opt-endstate] mode={modeIndex} mismatch（返回成功但端态不成立）");
            }
        }

        private static bool HasInZone(GameCore core, Player me, Zone zone, string name)
        {
            foreach (var c in core.ZoneManager.GetCards(me, zone) ?? new List<Card>())
                if (c != null && GreenPlan.NameOf(c) == name) return true;
            return false;
        }

        private static bool Fail(string where)
        {
            if (LastFail == null) LastFail = where + (LastBroken ? ":broken" : ""); // 内层细分优先，外层段名兜底
            return false;
        }

        // ===================================================== 段形（对齐脚本固定段） =====

        /// <summary>OpenT2（脚本 turn==1 分支）：先手 T1 形=落 1 地→精灵→献(1)→精灵#2；后手 T2 形=
        /// 落 2 地→精灵×2→献(2)→沃土。精灵减费落点=沃土（脚本 CostDownTargetScore tScale==1 口径）。
        /// 前置=LAE 侧 StartupKeyReady（2 精灵+1 沃土在手）。</summary>
        private static bool ApplyOpenT2(GameCore core, Player me)
        {
            if (ReferenceEquals(core.Player1, me))
            {
                LayLandsTo(core, me, 1, Retain((GreenPlan.NameBloom, BloomRetain(core, me)), (GreenPlan.NameSpirit, 2)));
                if (!Cast(core, me, GreenPlan.NameSpirit, GreenPlan.NameBloom, "T2P1:spirit1")) return Fail("T2P1:spirit1");
                if (!Sacrifice(core, me, 1)) return Fail("T2P1:sac");
                if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0
                    && !Cast(core, me, GreenPlan.NameSpirit, GreenPlan.NameBloom, "T2P1:spirit2")) return Fail("T2P1:spirit2");
                return true;
            }
            LayLandsTo(core, me, 2, Retain((GreenPlan.NameBloom, BloomRetain(core, me)), (GreenPlan.NameSpirit, 2)));
            if (!Cast(core, me, GreenPlan.NameSpirit, GreenPlan.NameBloom, "T2P2:spirit1")) return Fail("T2P2:spirit1");
            if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0
                && !Cast(core, me, GreenPlan.NameSpirit, GreenPlan.NameBloom, "T2P2:spirit2")) return Fail("T2P2:spirit2");
            // 守恒闸：献 2 之后沃土（6−4=2）必须付得起——付不起就在献之前中止。
            if (!AffordableAfterSacrifice(core, me, GreenPlan.NameBloom, 2)) return Fail("T2P2:guard:bloom");
            if (!Sacrifice(core, me, 2)) return Fail("T2P2:sac");
            if (!Cast(core, me, GreenPlan.NameBloom, null, "T2P2:bloom")) return Fail("T2P2:bloom");
            return true;
        }

        /// <summary>OpenT4（脚本 turn==3 分支）：后手 T4 形=铺到 6→沃土#2→全献→归根→铺到 7→沃土#3；
        /// 先手 T3 形=沃土#2→精灵(−2 给归根)→全献→归根→铺到 5→精灵×2(−4 给沃土#3)→沃土#3。
        /// 全献前守恒闸：归根折后价必须付得起（R1）。</summary>
        private static bool ApplyOpenT4(GameCore core, Player me)
        {
            if (ReferenceEquals(core.Player1, me))
            {
                // 2026-12-05（M2）：T3 起手是池 1（T1 末 1 地），脚本线先铺 2 地到 3 再打沃土#2。
                // M2 结束要留 T5 的 key：1 沃土（第三册）+ 1 归根（第二册）+ 2 小精灵。
                // 所以铺地段必须按「本段还要打的 + 下回合要留的」保留，不能只保本段。
                LayLandsTo(core, me, 3, Retain((GreenPlan.NameBloom, Keep(core, me, GreenPlan.NameBloom, 3)),
                    (GreenPlan.NameReturn, Keep(core, me, GreenPlan.NameReturn, 2)),
                    (GreenPlan.NameSpirit, Keep(core, me, GreenPlan.NameSpirit, 3))));
                if (!Cast(core, me, GreenPlan.NameBloom, null, "T4P1:bloom1")) return Fail("T4P1:bloom1");
                if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0
                    && !Cast(core, me, GreenPlan.NameSpirit,
                        GreenPlan.HandCopies(core, me, GreenPlan.NameReturn) > 0 ? GreenPlan.NameReturn : GreenPlan.NameBloom,
                        "T4P1:spirit")) return Fail("T4P1:spirit");
                if (!AffordableAfterSacrifice(core, me, GreenPlan.NameReturn, -1, spiritDiscount: true)) return Fail("T4P1:guard:return");
                if (!Sacrifice(core, me, -1)) return Fail("T4P1:sac");
                if (!Cast(core, me, GreenPlan.NameReturn, null, "T4P1:return")) return Fail("T4P1:return");
                // 2026-12-05（§10.2 同步）：T3 尾段**不再打 2 只回收精灵**——沃土#3 用 5 地 + 1 彩全价付，
                // 精灵留手给 T5。旧实现无条件打 2 精灵（−4），把 T5 的 −2 载体/余牌烧光。
                // 回退分支（手里没有第 3 只精灵 / 全价付不出）才打 2 精灵换 −4。
                LayLandsTo(core, me, 5, Retain((GreenPlan.NameBloom, Keep(core, me, GreenPlan.NameBloom, 1)),
                    (GreenPlan.NameReturn, Keep(core, me, GreenPlan.NameReturn, 1)),
                    (GreenPlan.NameSpirit, Keep(core, me, GreenPlan.NameSpirit, 2))));
                if (HasCastableBloom(core, me))
                {
                    if (!Cast(core, me, GreenPlan.NameBloom, null, "T4P1:bloom3")) return Fail("T4P1:bloom3");
                    return true; // 精灵留手（T5 的 −2 载体/余牌）
                }
                for (int i = 0; i < 2; i++)
                {
                    if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) <= 0) break;
                    if (!Cast(core, me, GreenPlan.NameSpirit, GreenPlan.NameBloom, "T4P1:spirit" + i)) break;
                }
                if (!Cast(core, me, GreenPlan.NameBloom, null, "T4P1:bloom3")) return Fail("T4P1:bloom3");
                return true;
            }
            // 后手 T4：留 T6 的 1 归根 + 2 精灵；本段打沃土#2/#3。回铺 8 → 沃土#3 = 10 地。
            LayLandsTo(core, me, 6, Retain((GreenPlan.NameBloom, Keep(core, me, GreenPlan.NameBloom, 2)),
                (GreenPlan.NameReturn, Keep(core, me, GreenPlan.NameReturn, 1)),
                (GreenPlan.NameSpirit, Keep(core, me, GreenPlan.NameSpirit, 2))));
            if (!Cast(core, me, GreenPlan.NameBloom, null, "T4P2:bloom2")) return Fail("T4P2:bloom2");
            if (!AffordableAfterSacrifice(core, me, GreenPlan.NameReturn, -1, spiritDiscount: true)) return Fail("T4P2:guard:return");
            if (!Sacrifice(core, me, -1)) return Fail("T4P2:sac");
            if (!Cast(core, me, GreenPlan.NameReturn, null, "T4P2:return")) return Fail("T4P2:return");
            // 2026-12-05（P2 T4）：回铺 **8** 地再沃土#3（+2 = 10 地）。旧值 7 是
            // §9「后手 T4 收尾 7/9 → 8/10」改前的残留：option 只交到 9 地，T6 起手少 1 池/1 费，
            // 10 地 + 4 彩的 14 < 15 直接变成 9 地 + 4 彩，P2 段 0/30 的成因之一。
            LayLandsTo(core, me, 8, Retain((GreenPlan.NameBloom, Keep(core, me, GreenPlan.NameBloom, 1)),
                (GreenPlan.NameReturn, Keep(core, me, GreenPlan.NameReturn, 1)),
                (GreenPlan.NameSpirit, Keep(core, me, GreenPlan.NameSpirit, 2))));
            if (!Cast(core, me, GreenPlan.NameBloom, null, "T4P2:bloom3")) return Fail("T4P2:bloom3");
            return true;
        }

        /// <summary>保留 min(想要, 手里实际)；LayLandsTo 的 retain 计数会被逐张扣减。</summary>
        private static int Keep(GameCore core, Player me, string name, int want)
            => Math.Min(want, GreenPlan.HandCopies(core, me, name));

        /// <summary>手里有没有当前付得起的沃土（T3 主分支：全价付沃土#3，不打精灵）。</summary>
        private static bool HasCastableBloom(GameCore core, Player me)
        {
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                if (c != null && GreenPlan.NameOf(c) == GreenPlan.NameBloom
                    && GameActions.CanAffordCast(core, me, c, 0)) return true;
            return false;
        }

        /// <summary>Payoff（2026-12-02 v16 拆两段式，用户拍板「Payoff 拆两段式」）：Setup（资源转换）+
        /// Cast（兑现点）两个入口——Setup 只做「沃土→(后手精灵×2)→献→(精灵减费载体)→归根」，
        /// Cast 只做「重铺到 11→阿格洛斯（付得起先出；付不出精灵 −2 再出）」。整段模式（LAE mode3）
        /// = 顺序调用两者；实验钩子（A 方案两段式）在 Setup 成功后交回权重重观测，
        /// 兑现点逐拍重试 CastPayoff 直到可付或回合结束（docs/GreenOption执行器修复计划_2026-12.md §6.5 方向②）。</summary>
        private static bool ApplyPayoff(GameCore core, Player me)
            => ApplyPayoffSetup(core, me) && ApplyPayoffCast(core, me);

        /// <summary>Payoff·Setup 段（资源转换，不可逆起点=牺牲）。</summary>
        public static bool SetupPayoff(GameCore core, Player me)
        {
            LastFail = null; LastBroken = false; LastLayStop = null; LastNoPickDetail = null; LastFailDetail = null;
            return ApplyPayoffSetup(core, me);
        }

        /// <summary>Payoff·Setup 的「归根前」变体（G2-b 2026-12-03）：沃土→(后手精灵×2)→献→
        /// 精灵减费载体，做完即返回，**不打归根**——把 归根→重铺→阿格洛斯 整段交还模型。
        /// 前缀重放在 payoff 前置态调用本方法后交棒，模型拿到的局面就是「归根在手、彩已献出、
        /// 差 归根+阿格洛斯 两步」；与模式 0（整段 Payoff 由执行器代打）形成 G2-a/G2-b 两档。
        /// 失败语义同 SetupPayoff（LastFail 可读）；调用方计数并仍交棒，不在此吞掉局面差异。</summary>
        public static bool SetupPayoffBeforeReturn(GameCore core, Player me)
        {
            LastFail = null; LastBroken = false; LastLayStop = null; LastNoPickDetail = null; LastFailDetail = null;
            return ApplyPayoffSetup(core, me, stopBeforeReturn: true);
        }

        /// <summary>Payoff·Cast 段（兑现点，Setup 成功后调用；每拍可重试）。</summary>
        public static bool CastPayoff(GameCore core, Player me)
        {
            LastFail = null; LastFailDetail = null;
            bool ok = ApplyPayoffCast(core, me);
            if (ok) VerifyEndState(core, me, ModePayoff); // G0 门③（两段式同样验）
            return ok;
        }

        private static bool ApplyPayoffSetup(GameCore core, Player me, bool stopBeforeReturn = false)
        {
            bool first = ReferenceEquals(core.Player1, me);
            if (GreenPlan.HandCopies(core, me, GreenPlan.NameBloom) > 0)
                Cast(core, me, GreenPlan.NameBloom, null, "Payoff:bloom"); // 尽力：付不出继续（脚本步进同判）
            if (!first)
            {
                for (int i = 0; i < 2; i++)
                {
                    if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) <= 0) break;
                    var disc = GreenPlan.HandCopies(core, me, GreenPlan.NameBloom) > 0
                        ? GreenPlan.NameBloom : GreenPlan.NameReturn;
                    if (!Cast(core, me, GreenPlan.NameSpirit, disc, "Payoff:spirit" + i)) break;
                }
            }
            if (!AffordableAfterSacrifice(core, me, GreenPlan.NameReturn, GreenPlan.SacrificeCap(core, me), spiritDiscount: true))
                return Fail("Payoff:guard:return");
            if (!Sacrifice(core, me, GreenPlan.SacrificeCap(core, me))) return Fail("Payoff:sac");
            if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0)
                Cast(core, me, GreenPlan.NameSpirit, GreenPlan.NameReturn, "Payoff:spirit-pre"); // 尽力：付不出不影响
            if (stopBeforeReturn) return true; // G2-b：停在归根前，归根/重铺/阿格洛斯 归模型
            if (!Cast(core, me, GreenPlan.NameReturn, null, "Payoff:return")) return Fail("Payoff:return");
            return true;
        }

        private static bool ApplyPayoffCast(GameCore core, Player me)
        {
            bool first = ReferenceEquals(core.Player1, me);
            // 保留集（2026-12-02 v19 修正，脚本口径）：先手 T5 精灵**全部可铺**（脚本 §10「先手 T5
            // 的精灵必须可铺」，retain 精灵会卡死供给）；后手 T6 保 2 精灵（站场/减费材料）。
            // 阿格洛斯保留 1 张（终端）。
            var retain = first
                ? Retain((GreenPlan.NamePanther, 1))
                : Retain((GreenPlan.NamePanther, 1), (GreenPlan.NameSpirit, 2));
            // 渐进资源循环（2026-12-02 v19，脚本 §5「沃土当抽牌/抬 cap」口径）：重铺→阿格洛斯？
            // 差费→打沃土（cap+2、牌库拉 2 张入池）→精灵 −2 给阿格洛斯→重铺→重试；
            // 无进展（沃土/精灵都打不出）或护栏 6 轮即止。
            int guard = 0;
            while (true)
            {
                LayLandsTo(core, me, GreenPlan.LandTarget, retain);
                if (Cast(core, me, GreenPlan.NamePanther, null, "Payoff:panther")) return true;
                bool progressed = false;
                if (GreenPlan.HandCopies(core, me, GreenPlan.NameBloom) > 0
                    && Cast(core, me, GreenPlan.NameBloom, null, "Payoff:gap-bloom")) progressed = true;
                if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0
                    && Cast(core, me, GreenPlan.NameSpirit, GreenPlan.NamePanther, "Payoff:gap-spirit")) progressed = true;
                if (!progressed || ++guard > 6) return Fail("Payoff:panther");
            }
        }

        // ===================================================== 图元 =====

        /// <summary>图元·按名打手牌（2026-12-02 直构版）：按名+CanAffordCast 取第一张 →
        /// 直构 PlayCard 动作走 LegalActionEnumerator.Apply（引擎终审，无枚举行依赖）→ DrainStack。
        /// discountTo=小精灵减费落点名（仅小精灵带；目标卡已在手且未吃过折扣才预选）。</summary>
        private static bool Cast(GameCore core, Player me, string name, string discountTo, string where)
        {
            // 同名多册取「折扣层最多」的那册（2026-12-02 v11 教训：折扣计数是按卡实例的——
            // 取错册 = 折扣白烧、6 费沃土付不出）
            Card target = null;
            int bestLayers = -1;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null || GreenPlan.NameOf(c) != name) continue;
                if (!GameActions.CanAffordCast(core, me, c, 0)) continue;
                int layers = c.GetCounterCount(CounterRules.CostDownGreenCounter);
                if (layers > bestLayers) { bestLayers = layers; target = c; }
            }
            if (target == null)
            {
                // 诊断（2026-12-02）：逐色账单 vs 钱包/地牌构成——定位 notfound 的颜色缺口
                Card any = null;
                foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                    if (c != null && GreenPlan.NameOf(c) == name) { any = c; break; }
                var cost = any != null ? GameActions.GetCardCost(any, 0) : null;
                if (cost != null)
                {
                    var bill = ElementPaymentValidator.NormalizeBill(cost);
                    var wal = core.ElementPool.GetPool(me).TempElements;
                    var untapped = new Dictionary<ManaType, int>();
                    foreach (var pc in core.ElementPool.GetPooledCards(me))
                        if (pc != null && !pc.IsTapped)
                            untapped[pc.LockedColor] = untapped.TryGetValue(pc.LockedColor, out var v) ? v + 1 : 1;
                    LastFailDetail = "bill[" + string.Join(",", bill.Select(kv => kv.Key + "=" + kv.Value))
                        + "] wallet[" + string.Join(",", wal.Where(kv => kv.Value > 0).Select(kv => kv.Key + "=" + kv.Value))
                        + "] lands[" + string.Join(",", untapped.Select(kv => kv.Key + "=" + kv.Value)) + "]";
                }
                return Fail(where + ":notfound");
            }
            List<Entity> targets = null;
            if (discountTo != null)
            {
                // 小精灵「专一：为一手牌 +2 层」可叠层（脚本 T2/T3 实测：两层的 −4 落同一张沃土）——
                // 不做 AlreadyDiscounted 跳过（v10 实测：跳过会让第二层丢失、沃土#3 6 费付不出）
                foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                {
                    if (c == null || GreenPlan.NameOf(c) != discountTo) continue;
                    targets = new List<Entity> { c };
                    break;
                }
            }
            var action = new TideAction
            {
                Type = TideActionType.PlayCard,
                Card = target,
                ModeIndex = 0,
                Targets = targets,
                SourceIndex = -1,
                TargetIndex = -1,
            };
            int beforeCounters = 0;
            if (discountTo != null)
                foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                    if (c != null) beforeCounters += c.GetCounterCount(CounterRules.CostDownGreenCounter);
            if (!LegalActionEnumerator.Apply(core, me, action)) return Fail(where + ":cast");
            if (!core.StackEngine.IsEmpty) GameActions.DrainStack(core, 32);
            // 小精灵「专一：为一手牌 +2 层」是登场触发原子（2026-12-02 v13 实测）：在执行器的
            // 一次性 DrainStack 里触发目标窗没吃到预选 Targets（结算后全手 0 层）。快照对比——
            // 层数没落上就手动补 2 层到目标卡（与脚本「两层的 −4 叠同一张」同口径）；
            // 层数落在别的卡上则不动（引擎自选结果，避免双发）。
            if (discountTo != null)
            {
                int afterCounters = 0;
                foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                    if (c != null) afterCounters += c.GetCounterCount(CounterRules.CostDownGreenCounter);
                if (afterCounters <= beforeCounters)
                {
                    foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                    {
                        if (c == null || GreenPlan.NameOf(c) != discountTo) continue;
                        c.AddCounters(CounterRules.CostDownGreenCounter, 2, target);
                        break;
                    }
                }
            }
            return true;
        }

        /// <summary>守恒闸（R1）：预演「按 cap 献完后」可用费是否 ≥ cardName 折后价——
        /// 不满足返回 false（调用方在**献之前**中止，LastBroken=false）。彩按每献 1 张 +1 估；
        /// 折后价 = GetCardCost.Total − 2×「费用降低（绿）」层数 + 段内将施加的精灵折扣
        ///（spiritDiscount=true 且精灵在手：段形在牺牲前会打精灵 −2，2026-12-02 v19 补）。</summary>
        private static bool AffordableAfterSacrifice(GameCore core, Player me, string cardName, int cap,
            bool spiritDiscount = false, int debit = 0, int extraMana = 0)
        {
            Card card = null;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c != null && GreenPlan.NameOf(c) == cardName) { card = c; break; }
            }
            if (card == null) return false; // 没有这张牌：让后续图元的 notfound 报错（语义同原版）
            var cost = GameActions.GetCardCost(card, 0);
            int need = (int)Math.Round(cost?.Total ?? 0f) - 2 * card.GetCounterCount(CounterRules.CostDownGreenCounter);
            if (spiritDiscount && GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0) need -= 2;
            var cands = OrderedSacrificeCandidates(core, me);
            int sacCount = cands.Count;
            if (cap >= 0 && sacCount > cap) sacCount = cap;
            // 2026-12-02 修正（复核 200 局 24 次 T4P1:guard:return）：旧式用 GetTotalAvailableMana
            // （**只算临时钱包**，实测 mana=1 而 pay=4）→ 系统性低估未横置地，把本可完成的段判死。
            // 改为 GetRemainingElementTotal（钱包 + 未横置地，与出牌支付同口径），再扣掉「被献的未横置地」
            // （献掉即失去其可横置 1 点），每献 1 张 +1 彩。
            int untappedSacrificed = 0;
            var pooled = core.ElementPool.GetPooledCards(me);
            for (int i = 0; i < sacCount && i < cands.Count; i++)
            {
                var pc = pooled.FirstOrDefault(p => p != null && ReferenceEquals(p.SourceCard, cands[i]));
                if (pc != null && !pc.IsTapped) untappedSacrificed++;
            }
            int after = core.ElementPool.GetRemainingElementTotal(me) - untappedSacrificed + sacCount - debit
                + extraMana;
            return after >= Math.Max(0, need);
        }

        /// <summary>入口可完成性（2026-12-02 R6）：把「献前段内开销」（沃土#2/精灵）预扣后再走守恒闸。
        /// 用户口径：**option 行=可执行单元**——闸不过就不该出这一行，也不该让脚本技能先横置。
        /// 旧版入口只查 key/时机，付不出的局照进，献前一刻才 abort（200 局 24 次空进）。</summary>
        public static bool CanStart(GameCore core, Player me, int modeIndex)
        {
            // B 阶段尾段（2026-12-04）：Setup 已由模型完成 → 技能横置是**预期**，不能按 Setup 档的
            // 「技能已用=不接管」拒掉。判据=归根已打掉（不在手、在墓）+ 大哥已回手。
            // 不能用「池地 ≤2」判——模型习惯先手铺几块地再想起来，池一涨尾段行就消失了；
            // ApplyPayoffCast 自己会把地补齐到 11（LayLandsTo），不依赖当前池数。
            if (modeIndex == ModePayoffCast)
            {
                // Setup 完成的**精确**判据：归根从手牌打出过（GreenPlan.ReturnCastPlayer，驱动在
                // CardPlayEvent 置位/新局清零）。不能用「墓地有归根」——牺牲把池内副本送墓也会命中；
                // 也不能用池数/手牌数——模型习惯先铺几块地，池一涨就漏掉尾段。
                if (!ReferenceEquals(GreenPlan.ReturnCastPlayer, me)) return false;
                if (GreenPlan.HandCopies(core, me, GreenPlan.NamePanther) <= 0) return false; // 大哥在手
                if (HasInZone(core, me, Zone.Battlefield, GreenPlan.NamePanther)) return false; // 已落地
                // 2026-12-04 晚修（尾段空转）：ReturnCastPlayer 是**本局**标志（跨回合补铺），模型若
                // 在早期空放了一张归根，尾段行会在之后每个回合挂出来、每次 lay=no-pick 白丢一步
                // （实测 25/25 失败、`wallet[] lands[]` 全空）。要求「当前池 + 可铺地」够得到 11 才出行。
                int pool = GreenPlan.TotalLands(core, me);
                if (pool >= GreenPlan.LandTarget) return true;
                int cap = core.ElementPool.GetLandCap(me);
                int placeable = 0;
                foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                {
                    if (c == null || !ElementPoolSystem.CanPlaceAsLand(c)) continue;
                    if (core.StackEngine != null && core.StackEngine.IsPendingCast(c)) continue;
                    if (GreenPlan.NameOf(c) == GreenPlan.NamePanther
                        && GreenPlan.HandCopies(core, me, GreenPlan.NamePanther) <= 1) continue; // 留终端的最后一张
                    placeable++;
                }
                return pool + Math.Min(placeable, Math.Max(0, cap - pool)) >= GreenPlan.LandTarget;
            }
            // 2026-12-02 R7：技能已被本回合用掉（脚本抢先献过）= 段已开始，option 不再接管——
            // 否则执行器的沃土#2/精灵会把脚本献出的彩吃掉，归根当场付不出（49/200 的 return:notfound 成因）。
            var skill = HeroSkillSystem.ResolveSkillCard(core, me);
            if (skill != null && skill.IsTapped()) return false;
            bool first = ReferenceEquals(core.Player1, me);
            switch (modeIndex)
            {
                case ModeOpenT2:
                    return GreenPlan.StartupKeyReady(core, me);
                case ModeOpenT4:
                {
                    // 2026-12-05（M2）：本回合已经打过沃土就别再接管——宏的第一步是 Cast(bloom)，
                    // 模型先打沃土再点 option 会得到 T4P1:bloom1:notfound（实测 M2 早段全是这个）。
                    // 不接管不等于惩罚：沃土已打时模型继续按权重走，option 行消失避免白丢一步。
                    if (ReferenceEquals(GreenPlan.BloomCastPlayer, me)
                        && GreenPlan.BloomCastTurn == core.TurnEngine.TurnNumber) return false;
                    if (GreenPlan.HandCopies(core, me, GreenPlan.NameBloom) <= 0
                        || GreenPlan.HandCopies(core, me, GreenPlan.NameReturn) <= 0) return false;
                    int debit = BloomDebit(core, me);
                    if (first && GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0) debit += 1;
                    // 2026-12-05（M2）：段内先铺地再打沃土#2——把预铺的 2 张地按「+1 费/张」计入
                    // 可付性；否则 T3 起手池 1 时 CanStart 恒 false，4096 闸永远不命中。
                    int startPool = GreenPlan.TotalLands(core, me);
                    int preLay = first ? Math.Max(0, 3 - startPool) : Math.Max(0, 6 - startPool);
                    if (preLay > 0 && core.ElementPool.GetLandCap(me) < startPool + preLay) return false;
                    // 2026-12-05（M2）：沃土#2 必须在**预铺之后**付得出——旧 CanStart 只查「献后归根」，
                    // 放进 34/45 次 T4P1:bloom1:notfound（池 3、沃土原价 6）。这里按最便宜的一册
                    // （折扣层最多）算：预铺后的可用总额 < 该册费用 → 不是可启动局面。
                    int projectedMana = core.ElementPool.GetRemainingElementTotal(me) + preLay;
                    int bestBloomCost = int.MaxValue;
                    foreach (var bc in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                    {
                        if (bc == null || GreenPlan.NameOf(bc) != GreenPlan.NameBloom) continue;
                        int cc = (int)Math.Round(GameActions.GetCardCost(bc, 0)?.Total ?? 0f)
                                 - 2 * bc.GetCounterCount(CounterRules.CostDownGreenCounter);
                        if (cc < bestBloomCost) bestBloomCost = cc;
                    }
                    if (bestBloomCost == int.MaxValue || projectedMana < bestBloomCost) return false;
                    // 沃土本身还会从牌库拉 2 张横置进池（献祭时各 +1 彩），守恒闸必须算上；
                    // 旧版漏了这 2 张，T3 池 1 的合法局被系统性判死（4096 命中率仅 ~3%）。
                    int bloomPull = 2;
                    return AffordableAfterSacrifice(core, me, GreenPlan.NameReturn, -1,
                        spiritDiscount: true, debit: debit, extraMana: preLay + bloomPull);
                }
                case ModePayoff:
                {
                    Card ret = null;
                    foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                        if (c != null && GreenPlan.NameOf(c) == GreenPlan.NameReturn && GameActions.CanAffordCast(core, me, c, 0))
                        { ret = c; break; }
                    if (ret == null) return false;
                    if (!GreenPlan.HasPantherInPool(core, me) && !GreenPlan.HasPantherInGrave(core, me)) return false;
                    int debit = BloomDebit(core, me);
                    if (!first)
                        debit += Math.Min(2, GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit)) * 1;
                    return AffordableAfterSacrifice(core, me, GreenPlan.NameReturn,
                        GreenPlan.SacrificeCap(core, me), spiritDiscount: true, debit: debit);
                }
                default:
                    return false;
            }
        }

        /// <summary>段内沃土#2 的折后费（入口预扣用；无沃土在手=0）。</summary>
        private static int BloomDebit(GameCore core, Player me)
        {
            Card bloom = null;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                if (c != null && GreenPlan.NameOf(c) == GreenPlan.NameBloom
                    && GameActions.CanAffordCast(core, me, c, 0)) { bloom = c; break; }
            if (bloom == null) return 0;
            int total = (int)Math.Round(GameActions.GetCardCost(bloom, 0)?.Total ?? 0f);
            return Math.Max(0, total - 2 * bloom.GetCounterCount(CounterRules.CostDownGreenCounter));
        }

        /// <summary>图元·牺牲：候选收集镜像策略 HeroSkillTargets（战场全部 + 池两路收——OrderSacrifice
        /// 内部排除归根/场上阿格洛斯并做「场上段→池段」排序）→ cap 截断 → 牺牲技能行 →
        /// ActivateHeroSkill → DrainStack。cap=-1 全献；cap≥0 取排序前 cap 张。
        /// 成功后置 LastBroken=true（此后任何失败=Broken，钩子交还脚本但不指望无损）。</summary>
        private static bool Sacrifice(GameCore core, Player me, int cap)
        {
            var list = OrderedSacrificeCandidates(core, me);
            if (list.Count == 0) return Fail("sac:nocand");
            if (cap >= 0 && list.Count > cap) list = list.Take(cap).ToList();
            if (list.Count == 0) return Fail("sac:empty");
            var en = new LegalActionEnumerator();
            en.SuppressGreenSacrificeBeforeBloom = false; // 顺序闸只拦模型主表；执行器要 HeroSkill 行做 Setup
            en.Enumerate(core, me);
            var sacRow = LegalActionEnumerator.FindSacrificeRow(en.Actions);
            if (sacRow == null)
            {
                var sk = HeroSkillSystem.ResolveSkillCard(core, me);
                // 2026-12-02 R7：技能已被脚本 Want/Force 路径抢先发动（横置=本回合已用）——牺牲已发生，
                // 不判失败：按「已献」继续，由后续图元（归根/沃土#3 的可付性）把真正的断点报出来。
                if (sk != null && sk.IsTapped())
                {
                    LastBroken = true; // 不可逆消耗已发生
                    return true;
                }
                // 诊断（2026-12-02）：技能在但行不在=费用/相位不符，打出行动清单便于定位。
                Console.WriteLine($"[opt-sacnorow] skill={(sk == null ? "null" : (sk.IsTapped() ? "tapped" : "untapped"))}"
                    + $" inField={(sk != null && (core.ZoneManager.GetCards(me, Zone.FieldZone) ?? new List<Card>()).Contains(sk))}"
                    + $" actions={en.Actions.Count} cands={list.Count}"
                    + $" types={string.Join(",", en.Actions.GroupBy(a => a.Type).Select(g => g.Key + "x" + g.Count()))}");
                return Fail("sac:norow:" + en.Actions.Count);
            }
            if (!GameActions.ActivateHeroSkill(core, me, sacRow.Value.ModeIndex, list, null, null, out _))
                return Fail("sac:activate");
            if (!core.StackEngine.IsEmpty) GameActions.DrainStack(core, 32);
            LastBroken = true; // 此后失败=Broken（不可逆消耗已发生）
            return true;
        }

        /// <summary>牺牲候选（Sacrifice 原子的收集+排序单源）：战场全部 + 池 + 元素池区，OrderSacrifice 排序。</summary>
        private static List<Entity> OrderedSacrificeCandidates(GameCore core, Player me)
        {
            var raw = new List<Entity>();
            var seen = new HashSet<Card>();
            foreach (var x in core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                if (x != null && seen.Add(x)) raw.Add(x);
            foreach (var pc in core.ElementPool.GetPooledCards(me))
            {
                var c = pc?.SourceCard;
                if (c != null && seen.Add(c)) raw.Add(c);
            }
            foreach (var c in core.ZoneManager.GetCards(me, Zone.ElementPool) ?? new List<Card>())
                if (c != null && seen.Add(c)) raw.Add(c);
            return raw.Count == 0 ? raw : HeroSkillTargetPolicy.OrderSacrifice(core, me, raw);
        }

        /// <summary>沃土段内保留数（脚本 §10④ 口径）：手里 ≥3 张留 2（本段 1 张 + T5 的 1 张）、
        /// 否则留 1（只保本段要打的那张）——静态留 2 会在 2~3 张局把铺地全封死（实测 v6 先手 7→3）。</summary>
        private static int BloomRetain(GameCore core, Player me)
            => GreenPlan.HandCopies(core, me, GreenPlan.NameBloom) >= 3 ? 2 : 1;

        /// <summary>段内保留集（R2）：name→手中保留册数；铺地烧牌时扣减计数。</summary>
        private static Dictionary<string, int> Retain(params (string name, int count)[] items)
        {
            var d = new Dictionary<string, int>();
            foreach (var it in items) d[it.name] = it.count;
            return d;
        }

        /// <summary>最近一次 LayLandsTo 停止原因（诊断只读）：reached/no-pick/cap/add-fail:色。</summary>
        public static string LastLayStop;

        /// <summary>图元·铺地到目标地数（2026-12-02 增段内保留集）：尽力铺（CanAddLand 停/无可烧停/
        /// 护栏 16 张），**不因未达目标判失败**——后续图元自身的可付性把关。挑牌=折叠口径
        /// （CanPlaceAsLand ∧ 无「费用降低（绿）」指示物 ∧ !IsKeyForLandFold ∧ 不在保留集余量内），
        /// 排序=GreenPlan.LandBurnPriority 降序，锁色=GreenPlan.LandColor。</summary>
        private static void LayLandsTo(GameCore core, Player me, int target, Dictionary<string, int> retain = null)
        {
            int guard = 0;
            while (GreenPlan.TotalLands(core, me) < target && core.ElementPool.CanAddLand(me) && guard++ < 16)
            {
                var pick = PickBurnCard(core, me, retain);
                if (pick == null) { LastLayStop = "no-pick"; return; }
                if (retain != null && retain.TryGetValue(GreenPlan.NameOf(pick), out var n)) retain[GreenPlan.NameOf(pick)] = n - 1;
                var color = GreenPlan.LandColor(core, me, pick);
                if (!GameActions.AddToElementPool(core, me, pick, color)) { LastLayStop = "add-fail:" + color; return; }
            }
            LastLayStop = GreenPlan.TotalLands(core, me) >= target ? "reached" : "cap";
        }

        /// <summary>最近一次 no-pick 的逐闸拒绝明细（诊断只读）。</summary>
        public static string LastNoPickDetail;

        /// <summary>最近一次 Cast notfound 的逐色账单/钱包/地牌构成（诊断只读）。</summary>
        public static string LastFailDetail;

        /// <summary>可烧卡挑选（2026-12-02 修正）：**不用回合级 keep 集**（脚本固定段的铺地口径是
        /// 「回收后保留集外全铺」，回合级 keep 比段内需要保守——2 沃土/多只精灵会被误保导致铺不满）；
        /// 保护=段内保留集（retain 余量）∪ 手里最后一张归根/阿格洛斯（IsKeyForLandFold 空keep 口径）
        /// ∪ 折扣卡永不当地。排序=LandBurnPriority 降序。</summary>
        private static Card PickBurnCard(GameCore core, Player me, Dictionary<string, int> retain)
        {
            Card best = null;
            float bestPri = float.MinValue;
            var rej = new System.Text.StringBuilder();
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                string nm = GreenPlan.NameOf(c) ?? "?";
                if (c == null || !ElementPoolSystem.CanPlaceAsLand(c)) { rej.Append(nm).Append(":place "); continue; }
                if (core.StackEngine != null && core.StackEngine.IsPendingCast(c)) { rej.Append(nm).Append(":pending "); continue; }
                if (c.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) { rej.Append(nm).Append(":disc "); continue; } // 折扣卡永不当地（脚本同口径）
                if (GreenPlan.IsKeyForLandFold(core, me, c, null)) { rej.Append(nm).Append(":key "); continue; }           // 最后一张归根/阿格洛斯不烧
                if (retain != null && retain.TryGetValue(nm, out var n) && n <= 0) { rej.Append(nm).Append(":retain "); continue; }
                float pri = GreenPlan.LandBurnPriority(core, me, c);
                if (pri > bestPri) { bestPri = pri; best = c; }
            }
            if (best == null) LastNoPickDetail = rej.ToString();
            return best;
        }
    }
}

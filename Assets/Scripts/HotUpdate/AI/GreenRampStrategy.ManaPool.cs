using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI
{
        // D4 拆分（2026-12-02）：牺牲/回收/降费/法力可付性评分；类本体、字段与枚举入口仍在 GreenRampStrategy.cs。
    public sealed partial class GreenRampStrategy : AiStrategy
    {
        /// <summary>牺牲落点估值（2026-11-15 轮转口径）：
        /// 池中核心/**虚化** 3000（救人：虚化被成长拉进池 → 祭掉进除外区（原墓地），再由归根捞回手）＞
        /// 已横置地 1500（色已花掉：再祭=1 彩 + 腾 1 槽，下一步补地）＞ 场上小精灵 700 ＞
        /// 未横置地/池中小精灵 300 ＞ 场上核心 −3000（绝不能祭）。</summary>
        private static float SacrificeScore(GameCore core, Player me, Card c)
        {
            string name = NameOf(c);
            bool inPool = c.GetZone() == Zone.ElementPool;
            // 豹回收线（T7/T8 起手里没豹）：池中豹优先祭掉送墓，下一个自己回合归根捞回手
            if (name == NamePanther && inPool && PantherSalvageActive(core, me))
            {
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                    Console.WriteLine($"[dbg-green] sacrifice-score 豹 3600 turn={core.TurnEngine?.TurnNumber}");
                return 3600f;
            }
            if (name == NameVeil) return inPool ? 3000f : -3000f;
            if (name != null && CoreNames.Contains(name)) return inPool ? 3000f : -3000f;
            if (inPool)
            {
                bool tappedLand = !IsLandUntapped(core, me, c);
                if (tappedLand) return 1500f;                        // 已横置：祭它最赚（双份产出 + 腾槽）
                return name == NameSpirit ? 300f : 300f;
            }
            if (name == NameSpirit) return 700f;                     // 场上小精灵当废料（次于横置地）
            return 0f;
        }

        /// <summary>地牌是否仍未横置（池里按 SourceCard 对应）。</summary>
        private static bool IsLandUntapped(GameCore core, Player me, Card card)
        {
            foreach (var pc in core.ElementPool.GetPooledCards(me))
                if (pc != null && ReferenceEquals(pc.SourceCard, card)) return !pc.IsTapped;
            return true;
        }

        /// <summary>池里的地是否不是绿色（例如沃土随机拉进来的灰地暗影豹）——T5 优先祭它换彩/腾槽。</summary>
        private static bool IsOffColorLand(GameCore core, Player me, Card card)
        {
            foreach (var pc in core.ElementPool.GetPooledCards(me))
                if (pc != null && ReferenceEquals(pc.SourceCard, card)) return pc.LockedColor != ManaType.Green;
            return false;
        }

        /// <summary>当前元素池地牌数（=可用地数上限的分子）。</summary>
        private static int PoolCount(GameCore core, Player me)
            => GreenPlan.PoolCount(core, me); // v24：下沉 GreenPlan

        /// <summary>地牌槽是否已满（满了就铺不进新地——牺牲一块即可腾位，下一步补地）。</summary>
        private static bool PoolFull(GameCore core, Player me)
            => PoolCount(core, me) >= core.ElementPool.GetLandCap(me);
        /// <summary>回收落点（2026-11-15 用户口径）：
        /// **虚化 / 暗影豹 最优先**（保命件 + 终端）；小精灵/归根 其次；
        /// 沃土 在 **9 地之后不再回收**（成长上限已够，抽到才打），避免把回收额度浪费在它身上。</summary>
        private static float RecoverScore(GameCore core, Player me, Card c)
        {
            string name = NameOf(c);
            int lands = TotalLands(core, me);
            if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1" && PantherSalvageActive(core, me))
                Console.WriteLine($"[dbg-green] recover-cand turn={core.TurnEngine?.TurnNumber} name={name}");
            // T5 固定序（2026-11-15 用户口径）：归根**必须先把沃土捞回来**（T5 目标=小精灵→归根→沃土），
            // 所以 T5 的沃土回收分压过小精灵/豹；否则会捞成小精灵×2+豹，沃土留在除外区（原墓地），T5 打不出沃土。
            if (core?.TurnEngine != null && TurnScale(core, me) == 5 && name == NameBloom) return 1250f;
            // 虚化循环的「回收三格」= 小精灵 + 归根 + **虚化或豹**（2026-11-15 用户口径）：
            //  · 豹还打不出去（地+彩 <12）→ 第三格给虚化（保住对手回合的减伤）；
            //  · 豹打得出去 → 只把第三格换成豹（回收它 → 下一拍直接 9/9 系命再打一轮）。
            //  排序刻意让 小精灵/归根 在最上（循环的燃料），第三格在 虚化/豹 之间随 ready 切换。
            if (name == NameSpirit) return 1200f;
            if (name == NameReturn) return 1190f;
            if (name == NamePanther)
            {
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                    Console.WriteLine($"[dbg-green] RecoverScore 豹 turn={core.TurnEngine?.TurnNumber} salvage={PantherSalvageActive(core, me)} ready={PantherReady(core, me)} hand={HandCopies(core, me, NamePanther)}");
                if (PantherReady(core, me)) return 1180f;
                // T7/T8 起手里没豹：回收豹压过虚化（先捞回手，下一拍出豹）
                if (PantherSalvageActive(core, me)) return 1185f;
                return 1050f;
            }
            if (name == NameVeil) return 1100f;
            if (name == NameBloom) return lands >= GateLands ? 80f : 800f;   // 9 地后不回收
            if (name != null && CoreNames.Contains(name)) return 1000f;
            return 100f;
        }

        // 减费落点排序与评分（CostDownTargetScore 两段重载）2026-12-09 原样下沉 GreenPlan
        //（OrderCostDownTargets / CostDownTargetScore / CostDownForcedName）——脚本座与训练模型座共享序单源。

        /// <summary>这张手牌是否已经吃过小精灵的「费用降低（绿）」——同一张卡只减一次费。</summary>
        private static bool AlreadyDiscounted(Card c)
            => c != null && c.GetCounterCount(CounterRules.CostDownGreenCounter) > 0;

        /// <summary>这一回合能不能把「回收 + 成长」一起开出来（归根 4 + 沃土 6 − 2 层减费 = 8 费）。
        /// 可达费 = 未横置地 + 临时 + 可祭横置地 + 手牌可铺地（牺牲腾槽后补地的量）。
        /// 2026-12-09 改 internal：训练驱动给模型座算减费落点时也走这一份。
        /// 2026-12-13（修绿镜像共用）：进度位改实例字段后本入口保持 static 签名（训练驱动的调用点不变）——
        /// 按 <paramref name="me"/> 取绑定的绿策略实例（<see cref="ForSeat"/>）评估。注意「手牌可铺地」逐张走
        /// <see cref="LandsAsFodder"/>，**读本座进度位**（旧注释「纯状态判据，不读策略状态机」不准确：旧实现读的是
        /// 进程级 static，镜像局/训练里实际是别座或上一局留下的进度）。</summary>
        internal static bool CanCastReturnAndBloom(GameCore core, Player me)
            => ForSeat(me).CanCastReturnAndBloomCore(core, me);

        private bool CanCastReturnAndBloomCore(GameCore core, Player me)
        {
            if (HandCopies(core, me, NameReturn) == 0 || HandCopies(core, me, NameBloom) == 0) return false;
            if (ReturnHeldEarly(core, me)) return false;          // 回收留手期不抢折扣（T3/T4 只做成长）
            int reach = AvailableMana(core, me) + FodderCount(core, me)
                        + Math.Min(LandInHand(core, me), 2);
            return reach >= 8;
        }

        /// <summary>按座位取绿策略实例：该座已绑定绿策略（脚本座 / 前缀代打座，AiStrategyRegistry）= 用它的进度位；
        /// 否则（非脚本座）= <see cref="_unboundProbe"/>（零进度位：T4KeepAgros 等全为初值——等于旧口径下
        /// 进程级 static 尚未被置位时的结果；旧实现在镜像局/训练里会读到别座或上一局留下的进度）。</summary>
        private static GreenRampStrategy ForSeat(Player me)
            => me != null && AiStrategyRegistry.TryGet(me, out var s) && s is GreenRampStrategy g ? g : _unboundProbe;

        /// <summary>未绑定绿策略的座位做只读判据用的零进度位实例（2026-12-13）：只被 CanCastReturnAndBloom 的
        /// 只读链读到、从不驱动回合、进度位恒为初值——不是第二个单例状态源。</summary>
        private static readonly GreenRampStrategy _unboundProbe = new GreenRampStrategy();

        /// <summary>暗影豹的红费缺口：它 14 费里含 **3 点红**，纯绿套的地产不出红，只能用牺牲产出的临时元素垫付（2026-12-23 D1 起为临时灰、灰不垫红——实际不可达，预组待重排）。
        /// 返回还差几彩（手里没有暗影豹 = 0）。2026-12-23 D1：牺牲改发临时灰，灰不能垫红费——
        /// 读数改读灰钱包（用户定案「卡组问题后面再说」，豹线付红实际不可达）。</summary>
        private static int PantherTempNeed(GameCore core, Player me)
        {
            // 暗影豹 / 荒原猎兽 都带 3 点红费，纯绿套只能靠牺牲彩垫付
            if (HandCopies(core, me, NamePanther) == 0 && HandCopies(core, me, NameBeast) == 0) return 0;
            var pool = core.ElementPool.GetPool(me);
            int temp = pool?.TempElements != null ? pool.TempElements[ManaType.Gray] : 0;
            return Math.Max(0, 3 - temp);
        }

        /// <summary>当前可用费：未横置地 + 临时元素（临时灰 1 个算 1 点）。</summary>
        private static int AvailableMana(GameCore core, Player me)
        {
            int n = core.ElementPool.GetPooledCards(me).Count(pc => pc != null && !pc.IsTapped);
            var pool = core.ElementPool.GetPool(me);
            if (pool != null)
                foreach (var kv in pool.TempElements) n += kv.Value;
            return n;
        }

        /// <summary>首卡连招是否成立（2026-11-15 用户口径，小精灵 1 绿）：
        /// 本回合还没出牌 ∧ 手里有**归根或沃土**（−2 层减费的落点）∧ 这一手真的开得出来。
        /// 小精灵 1 费只会横置 1 块地 → 这块正好变可祭废料（+1 彩），牺牲后腾 1 槽再补 1 块地（+1 费），
        /// 所以「可达费」= 当前可用费 + 最多补 1 块地。
        /// 【口径已过时 2026-11-30】小精灵门槛改「专一」（Devotion，预组卡组为纯=真；2026-12-13 起不纯的卡组
        /// 专一无效）——首卡条件不再是减费
        /// 前提，本谓词保留为「固定序仍偏好先出小精灵」的顺序闸，判定语义未跟调。
        /// 实例方法（2026-12-13 修绿镜像共用）：经 LandInHand → LandsAsFodder 读本座进度位。</summary>
        private bool SpiritComboReady(GameCore core, Player me)
        {
            if (!IsFirstEffectThisTurn(core, me)) return false;
            bool hasReturn = HandCopies(core, me, NameReturn) > 0;
            bool hasBloom = HandCopies(core, me, NameBloom) > 0;
            if (!hasReturn && !hasBloom) return false;
            int target = hasReturn ? 2 : BloomCost - 2;          // 归根 4−2 / 沃土 6−2
            int reach = AvailableMana(core, me) + Math.Min(LandInHand(core, me), 1);
            return reach >= target;
        }

        /// <summary>成长(沃土)的总费：6 绿（2026-11-30 沃土改 6/+2；旧锚 9−代价 3 作废）。</summary>
        private const int BloomCost = 6;
        /// <summary>阿格洛斯总费：15（灰10+红2+绿3；2 小精灵减绿后 12）。</summary>
        private const int PantherCost = 15;
        /// <summary>虚化实付——2026-11-15 用户口径：替换「虚化」的这张 3 费保命件，结算实付 绿×3
        /// （锚 6 − 代价 3；对局日志「支付 绿×3」为准，旧 6 是误读锚价）。</summary>
        private const int VeilMana = 3;

        /// <summary>缺口：手里「最接近可打」的那张牌还差几点费（0=没有可补的）。留手牌不算。</summary>
        private static int ShortfallNeed(GameCore core, Player me)
        {
            int avail = AvailableMana(core, me); // 缺口按真实可用费算——小精灵+牺牲的 +3 在 WantHeroSkill 里兑现，不能提前算进余额
            int best = 0;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null || ShouldHoldStatic(core, me, c)) continue;
                if (GameActions.CanAffordCast(core, me, c, 0)) continue;
                int total = (int)Math.Ceiling(GameActions.GetCardCost(c, 0).Total - 1e-4f);
                if (total <= 0) continue;
                int d = total - avail;
                if (d > 0 && (best == 0 || d < best)) best = d;
            }
            return best;
        }

        /// <summary>小精灵+牺牲套路是否可用（手里或场上有 1/1 小精灵）。</summary>
        private static bool SpiritComboAvailable(GameCore core, Player me)
        {
            if (HandCopies(core, me, NameSpirit) > 0) return true;
            return (core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                .Any(c => c != null && c.IsAlive && Is(c, NameSpirit));
        }
        /// <summary>可祭废料量（2026-11-14 连招口径）：**只算已经横置的地** + 场上 1/1 小精灵。
        /// 横置的地本回合的色已花掉，再祭成临时元素=一张地两份产出；未横置的地不祭（还要当费）。
        /// 核心/大生物永不算废料。</summary>
        private static int FodderCount(GameCore core, Player me)
        {
            // 地≥14 时视为「地有余」；另外**要垫红费时**（暗影豹/荒原猎兽的 3 红）也允许祭未横置的地——
            // 那不是亏费，是把绿换成彩（万能色），否则纯绿套永远付不出红。
            int lands = TotalLands(core, me);
            bool surplus = lands >= 14 || PantherTempNeed(core, me) > 0;
            int n = core.ElementPool.GetPooledCards(me).Count(pc => pc != null && (pc.IsTapped || surplus));
            n += (core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                .Count(c => c != null && c.IsAlive && Is(c, NameSpirit));
            return n;
        }
    }
}

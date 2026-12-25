using System;
using System.Collections.Generic;
using System.Linq;


namespace CardCore
{
    /// <summary>
    /// 元素倾向 - 效果与元素颜色的关联
    /// </summary>
    [Serializable]
    public class ElementAffinity
    {
        /// <summary>主要元素颜色（Red/Blue/Green/Gray）</summary>
        public ManaType PrimaryColor { get; set; }

        /// <summary>是否可用任意颜色支付（灰色效果）</summary>
        public bool IsGeneric => PrimaryColor == ManaType.Gray;

        // IsSpecialColor（黑白专属色判定）已随 2026-10-28 P2 席位收缩删除——白/黑枚举退役。

        /// <summary>创建单色倾向</summary>
        public static ElementAffinity Single(ManaType color) => new ElementAffinity { PrimaryColor = color };

        /// <summary>创建通用倾向（灰色，可用任意颜色支付）</summary>
        public static ElementAffinity Generic => new ElementAffinity { PrimaryColor = ManaType.Gray };

        /// <summary>
        /// 获取颜色显示名称
        /// </summary>
        public string GetColorName()
        {
            return PrimaryColor switch
            {
                ManaType.Red => "红",
                ManaType.Blue => "蓝",
                ManaType.Green => "绿",
                ManaType.Gray => "通用",
                ManaType.Any => "任意",
                _ => PrimaryColor.ToString()
            };
        }
    }

    /// <summary>
    /// 元素支付验证器（2026-09-14 统一混付定案）：**账单级规划器**——出牌与效果费
    /// （ElementCostPayment）共用同一算法。2026-10-11 现取现用重做：主规划器移驻
    /// ElementPool.PlanBill（钱包+地牌横置合成模型），本类保留纯函数账单规划（钱包口径）
    /// 供预检/校验复用，链定义同源。
    /// 支付链（2026-10-28 四色重构定案）：红/蓝/绿=本色→任意；灰=通用费，红/蓝/绿/任意
    /// 都能付（黑白不再垫灰——P2 删除枚举成员）；彩色不可由灰替代（单向沿用）。
    /// 浓度上限（2026-10-16 临时元素超上限改版）：本类纯钱包口径——钱包贡献**不受浓度钳**
    /// （获取=对应地块可用+1、可用可超上限），旧「每货币贡献 ≤ cap / 纯色需求超帽拒付」
    /// 随 cap 参数一并退役；地牌侧的浓度钳在 ElementPool.PlanBill 单独保留。
    /// </summary>
    public static class ElementPaymentValidator
    {
        /// <summary>四色需求（红蓝绿灰）的固定处理序。
        /// 公开给 ElementPool.PlanBill（现取现用统一规划器）——分配轨迹须与账单规划器同序。</summary>
        public static readonly ManaType[] FourColorOrder =
            { ManaType.Red, ManaType.Blue, ManaType.Green, ManaType.Gray };

        /// <summary>int/float 账单归一为 ManaType→int（跳过 ≤0 项）。
        /// 2026-10-30 支付进1定案（取代 10-12 四舍五入）：效果费真实小数（DeriveElementCosts 不再
        /// 合成期取整），此处=支付终点——逐色向上取整（大于 0 也消耗 1）；
        /// 1e-4f 护尾噪防把 1.0000001 顶成 2。</summary>
        public static Dictionary<ManaType, int> NormalizeBill(Dictionary<int, float> cost)
        {
            var bill = new Dictionary<ManaType, int>();
            if (cost == null) return bill;
            foreach (var kv in cost)
            {
                int amount = (int)Math.Ceiling(kv.Value - 1e-4f);
                if (amount > 0) bill[(ManaType)kv.Key] = amount;
            }
            return bill;
        }

        /// <summary>ElementCost 账单归一为 ManaType→int（2026-10-04 位置数组化主入口；跳过 ≤0 项）。
        /// 取整口径同上——支付终点逐色进1（复用 CeilBill 单源，防两套 ε）。</summary>
        public static Dictionary<ManaType, int> NormalizeBill(ElementCost cost)
        {
            var bill = new Dictionary<ManaType, int>();
            var ceil = CeilBill(cost);
            foreach (var color in ceil.NonzeroColors())
                bill[color] = (int)ceil[color];
            return bill;
        }

        /// <summary>逐色向上取整（返回 ElementCost 容器；ε=1e-4 与 NormalizeBill 同款）。
        /// 2026-11-09 定案：卡组合阶段口径单源——卡费/卡面主动效果费与支付终点同一进位规则。</summary>
        public static ElementCost CeilBill(ElementCost cost)
        {
            var r = new ElementCost();
            if (cost == null) return r;
            foreach (var c in cost.NonzeroColors())
            {
                int n = (int)Math.Ceiling(cost[c] - 1e-4f);
                if (n > 0) r[c] = n;
            }
            return r;
        }

        /// <summary>填链：需求色的候选货币按支付序排列（2026-10-28 四色重构；2026-10-23 彩元素——
        /// **2026-12-23 D1 起 Any 退役为无生产者，链末 Any 位恒空（死路，席位保留零迁移）**）：
        /// 红/蓝/绿=[本色,任意]（三色缺口只有本色或彩元素能付——灰不垫三色）；
        /// 灰=通用费：红/蓝/绿/任意都能付（黑白删除后不再垫灰）；
        /// 黑/白（过渡态——P2 删除枚举成员后不再出现）落 `_` 默认=[本色]；
        /// 任意=万能货币（原 42e883b2 元素合成生成，2026-11-09 删除；D1 起无生产者），恒处链**末位**垫付——链内前序耗尽才消耗，
        /// 保留其万能性（本色优先消耗）。
        /// 公开给 ElementPool.PlanBill——横置产色候选须沿同一填链评估（地牌锁色不含任意，
        /// 横置侧天然无任意货币）。</summary>
        public static ManaType[] ChainFor(ManaType need) => need switch
        {
            ManaType.Red => new[] { ManaType.Red, ManaType.Any },
            ManaType.Blue => new[] { ManaType.Blue, ManaType.Any },
            ManaType.Green => new[] { ManaType.Green, ManaType.Any },
            // 灰 = 通用费：红/蓝/绿/万能都能付（黑白删除后不再垫灰）
            ManaType.Gray => new[] { ManaType.Gray, ManaType.Red, ManaType.Blue, ManaType.Green, ManaType.Any },
            _ => new[] { need },
        };

        /// <summary>
        /// 整账单支付规划（非破坏——不改 availableMana；纯钱包口径，地牌横置参与的综合规划在
        /// ElementPool.PlanBill）。处理序：按固定序处理红蓝绿灰，每需求沿填链扣减；黑白等
        /// 非四色需求（P2 删枚举成员前的过渡态）垫后沿本色链处理——灰链已不含黑白，
        /// 四色贪心动不到黑白货币，无需先行预留（2026-10-28 四色重构）。钱包贡献不受浓度钳
        /// （2026-10-16 超上限改版——cap 参数随旧口径退役）。
        /// </summary>
        /// <returns>实际扣款组合（货币→数量）；null = 不可付。</returns>
        public static Dictionary<ManaType, int> GetBillPaymentPlan(
            Dictionary<ManaType, int> bill, Dictionary<ManaType, int> availableMana)
        {
            if (bill == null || bill.Count == 0) return new Dictionary<ManaType, int>();

            var working = new Dictionary<ManaType, int>(availableMana ?? new Dictionary<ManaType, int>());
            var plan = new Dictionary<ManaType, int>();
            foreach (ManaType c in Enum.GetValues(typeof(ManaType)))
                if (!working.ContainsKey(c)) working[c] = 0;

            foreach (var need in FourColorOrder)
            {
                if (!bill.TryGetValue(need, out var remaining) || remaining <= 0) continue;
                foreach (var currency in ChainFor(need))
                {
                    if (remaining <= 0) break;
                    int have = working[currency];
                    if (have <= 0) continue;
                    int take = Math.Min(have, remaining); // 钱包无浓度钳（可超上限直付）
                    if (take <= 0) continue;
                    working[currency] = have - take;
                    plan[currency] = plan.TryGetValue(currency, out var prev) ? prev + take : take;
                    remaining -= take;
                }
                if (remaining > 0) return null;
            }

            // 黑白等非四色需求（过渡态——P2 删除枚举成员后不再出现）：沿各自填链（本色）扣。
            // 灰链已不含黑白，四色贪心动不到黑白货币，无需先行预留。
            foreach (var need in bill.Keys)
            {
                if (Array.IndexOf(FourColorOrder, need) >= 0) continue;
                if (!bill.TryGetValue(need, out var remaining) || remaining <= 0) continue;
                foreach (var currency in ChainFor(need))
                {
                    if (remaining <= 0) break;
                    int have = working[currency];
                    if (have <= 0) continue;
                    int take = Math.Min(have, remaining);
                    if (take <= 0) continue;
                    working[currency] = have - take;
                    plan[currency] = plan.TryGetValue(currency, out var prev) ? prev + take : take;
                    remaining -= take;
                }
                if (remaining > 0) return null;
            }

            return plan;
        }

        /// <summary>整账单可付性预检（非破坏）。= GetBillPaymentPlan(...) != null。</summary>
        public static bool CanPayBill(Dictionary<ManaType, int> bill, Dictionary<ManaType, int> availableMana)
            => GetBillPaymentPlan(bill, availableMana) != null;
    }

    /// <summary>
    /// 预定义的元素倾向（仅红蓝绿灰）
    /// 颜色来源：原子表（五分文件）的 ManaList 主色（首个非零下标色）——
    /// AtomicEffectTable.BuildConfig 装载时把中文色名追加到 Tags，本类扫 Tags 取色；
    /// 旧 EffectColor 列已随 2026-10-04 位置数组迁移删除（Tags 现=产出族标签+色名）。
    /// </summary>
    public static class ElementAffinities
    {
        /// <summary>通用效果（可用任意颜色支付）</summary>
        public static ElementAffinity Generic => ElementAffinity.Generic;

        /// <summary>
        /// 根据原子效果类型获取默认元素倾向（颜色由配置表驱动）
        /// </summary>
        public static ElementAffinity GetAffinityForEffect(AtomicEffectType effectType)
        {
            var config = CardCore.Attribute.AtomicEffectTable.GetByType(effectType);
            if (config == null) return Generic;

            // 2026-10-06 中文化：表色由 BuildConfig 追加中文色名（ManaTypeNames 词表），扫描改走
            // TryParseZh 反查（白/黑/灰全覆盖，词表外 token 忽略）。黑白转正（2026-09-11）口径不变：
            // 黑白不由地牌产出，获取通道唯一=卡结算（错边原子/代价补偿），见 CostDerivation/EffectExecutionEngine。
            foreach (var tag in config.GetTagList())
            {
                if (ManaTypeNames.TryParseZh(tag, out var color))
                    return color == ManaType.Gray ? Generic : ElementAffinity.Single(color);
            }
            return Generic;
        }
    }
}

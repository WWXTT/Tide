using CardCore.Attribute;

namespace CardCore
{
    /// <summary>
    /// 结界效果闸单源（原 FieldRules；2026-12-03 场地概念移除后只保留「带自动效果的结界不吃
    /// 玩家投放的指示物」这一条，场地专属的耐久/关键词/指示物特判全部删除）：
    /// ① 带自动效果的结界（战场上的 Enchantment，且至少一条效果不是主动效果）——
    ///    效果类正量指示物一律 0 落账（2026-11-29 用户定案；场地口径随场地移除）；
    /// ② 普通结界与生物不受影响；入场初始化（CounterGrantKind.Init）与负量（移除/伤害）不拦。
    /// 调用点禁止各写一份判定——一律转发本口。计价不加分；网络协议不改。
    /// </summary>
    public static class EnchantmentRules
    {
        /// <summary>指示物效果投放闸：效果类正量对**战场上的带自动效果结界**一律 0 落账
        /// （CounterGrantKind.Effect）；引擎初始化（Init，如入场耐久）与负量（移除/伤害扣耐久）不拦。</summary>
        public static bool BlocksCounterGrant(Entity entity)
            => entity is Card c && c.GetZone() == Zone.Battlefield && IsAutoEffectEnchantment(c);

        /// <summary>带自动效果的结界（2026-11-29 用户定案）：战场上的 Enchantment，且至少一条效果
        /// 不是主动效果（`CardEffectConverter.IsActivatedEffectData` 为假 = 强制/自动/触发式）。</summary>
        public static bool IsAutoEffectEnchantment(Card card)
        {
            if (card == null || card.GetZone() != Zone.Battlefield) return false;
            var data = (card as CardWrapper)?.GetData();
            if (data == null || data.Supertype != Cardtype.Enchantment) return false;
            if (data.Effects == null) return false;
            foreach (var e in data.Effects)
            {
                if (e == null) continue;
                if (!CostDerivationService.IsActivatedEffectData(e)) return true;
            }
            return false;
        }
    }
}

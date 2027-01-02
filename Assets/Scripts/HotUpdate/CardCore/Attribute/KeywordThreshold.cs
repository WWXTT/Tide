using System;
using System.Collections.Generic;

namespace CardCore.Attribute
{
    /// <summary>印刷时同轴累计，战中每个印刷词按当前属性独立校验。档位和属性轴取自逐行配置。</summary>
    public static class KeywordThreshold
    {
        /// <summary>Tags 列里的三个档位标签（与原子表_关键词.json 数据同字面）。</summary>
        public const string Tier1Tag = "1档";
        public const string Tier2Tag = "2档";
        public const string Tier3Tag = "3档";

        /// <summary>从表行 Tags（CSV）解析档位；无档位、未知或自相矛盾返回 false。</summary>
        public static bool MeetsCurrent(Card card, string id)
        {
            if (!(card is CardWrapper wrapper) || !(wrapper.GetData() is CardData data)
                || data.Supertype != Cardtype.Creature || data.Keywords?.Contains(id) != true) return true;
            if (!TryGet(id, out _, out char stat, out int cost)) return false;
            return (stat == 'L' ? card.GetMaxLife() : card.GetPower()) >= cost;
        }

        public static bool TryParseTierTag(string tags, out int tier)
        {
            tier = 0;
            if (string.IsNullOrWhiteSpace(tags)) return false;
            int found = 0;
            foreach (var raw in tags.Split(','))
            {
                string t = raw.Trim();
                int v = t == Tier1Tag ? 1 : t == Tier2Tag ? 2 : t == Tier3Tag ? 3 : 0;
                if (v == 0) continue;
                if (found != 0 && found != v) { tier = 0; return false; }
                found = v;
            }
            tier = found;
            return found > 0;
        }

        /// <summary>档位（1..3）→ 每配置 1 个该档位关键词所需的属性点数（读 KeywordTier 配置表；0=无）。</summary>
        public static int CostOfTier(int tier)
            => CardCore.ValueSystemConfigManager.Instance.GetOrCreateConfig().KeywordTierConfig.PointsForTier(tier);

        /// <summary>查询关键词的档位/属性轨道/配置点数（未知词、无档位或配置为 0 返回 false）。
        /// 属性轨道：'L'=最大生命（绿主色/生存类），'P'=攻击力（其余）。</summary>
        public static bool TryGet(string keywordId, out int tier, out char stat, out int cost)
        {
            tier = 0;
            stat = 'P';
            cost = 0;
            if (string.IsNullOrEmpty(keywordId)) return false;
            var def = CardLoader.GetKeywordDefinition(keywordId);
            if (def == null)
            {
                CardLoader.LoadKeywords();
                def = CardLoader.GetKeywordDefinition(keywordId);
            }
            if (def == null || def.tier <= 0 || (def.attributeStat != 'L' && def.attributeStat != 'P')) return false;
            tier = def.tier;
            stat = def.attributeStat;
            cost = CostOfTier(tier);
            return cost > 0;
        }

        /// <summary>关键词档位（未登记/无档位=0）。</summary>
        public static int TierOf(string keywordId)
            => TryGet(keywordId, out int tier, out _, out _) ? tier : 0;

        /// <summary>该关键词的 UI 标价短句（如「2档·3点攻击」；未登记档位=空串）。</summary>
        public static string Describe(string keywordId)
        {
            if (!TryGet(keywordId, out int tier, out char stat, out int cost)) return "";
            return $"{tier}档·{cost}点{(stat == 'L' ? "最大生命" : "攻击")}";
        }

        /// <summary>按关键词 ID 去重统计攻/生命点。无有效档位的词由 BudgetError 拒绝。</summary>
        public static void UsedPoints(IEnumerable<string> keywords, out int attack, out int life)
            => CountPoints(keywords, out attack, out life);

        private static string CountPoints(IEnumerable<string> keywords, out int attack, out int life)
        {
            attack = life = 0;
            if (keywords == null) return null;
            string error = null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kw in keywords)
            {
                if (!seen.Add(kw)) continue;
                if (!TryGet(kw, out _, out char stat, out int cost))
                {
                    error ??= $"关键词「{CardLoader.GetKeywordDefinition(kw ?? "")?.nameZh ?? kw}」缺少有效档位";
                    continue;
                }
                if (stat == 'L') life += cost; else attack += cost;
            }
            return error;
        }

        /// <summary>印刷预算须同时有有效档位且两项用量不超印刷属性。</summary>
        public static string BudgetError(IEnumerable<string> keywords, int power, int life)
        {
            string error = CountPoints(keywords, out int usedAttack, out int usedLife);
            if (error != null) return error;
            int p = Math.Max(0, power), l = Math.Max(0, life);
            if (usedAttack <= p && usedLife <= l) return null;
            var parts = new List<string>();
            if (usedAttack > p) parts.Add($"攻击点 {usedAttack}/{p}");
            if (usedLife > l) parts.Add($"最大生命点 {usedLife}/{l}");
            return "关键词属性点超支（" + string.Join("，", parts) + "）";
        }

        /// <summary>卡面印刷关键词的构筑期预算校验（非生物不查；null=合规）。</summary>
        public static string BudgetError(CardData card)
        {
            if (card == null || card.Supertype != Cardtype.Creature) return null;
            return BudgetError(card.Keywords, card.Power ?? 0, card.Life ?? 0);
        }

        /// <summary>把候选关键词加入/替换进当前列表后是否仍在属性点预算内
        /// （replaceIndex&lt;0=追加；重复、缺档及超支均拒绝）。</summary>
        public static bool CanConfigure(CardData card, string candidateKeywordId, int replaceIndex, out string reason)
        {
            reason = null;
            if (card == null) return true;
            var list = card.Keywords != null ? new List<string>(card.Keywords) : new List<string>();
            for (int i = 0; i < list.Count; i++)
                if (i != replaceIndex && list[i] == candidateKeywordId)
                {
                    reason = "已配置该关键词";
                    return false;
                }
            if (replaceIndex >= 0 && replaceIndex < list.Count) list[replaceIndex] = candidateKeywordId;
            else list.Add(candidateKeywordId);
            reason = BudgetError(list, card.Power ?? 0, card.Life ?? 0);
            return reason == null;
        }
    }
}

using System;
using System.Collections.Generic;

namespace CardCore.Attribute
{
    /// <summary>
    /// 关键词档位与属性点预算（**2026-12-26 关键词系统改版**，取代 12-25「每词属性门槛 + 局内实时休眠」）。
    ///
    /// **档位参数放在原子表_关键词.json 的 `Tags` 列**（「1档」「2档」「3档」三选一），不放在 MountKinds：
    /// MountKinds 是挂载资格位集（关键词/指示物/可选连接光环/不可组合…，参与合成器库与装载资格判定），
    /// 档位是关键词的数据档位，不决定能不能挂，只被构筑期属性点预算与 UI 标价消费。
    ///
    /// **三档属性点要求走配置表**（`ValueSystemConfig.json` → KeywordTier → `Tier1Points/Tier2Points/Tier3Points`），
    /// 暂定 **1 / 3 / 6**。添加规则：配置 1 个该档位关键词要占用 x 点属性；x=该档位表值。
    /// · 绿主色（生存类）关键词占**最大生命**；其余（进攻/行动/干扰/规则类）占**攻击力**；
    /// · 一只生物的全部印刷关键词在每条轨道上的点数和不得超过印刷属性（Power / Life）；
    /// · 槽位费已退役：关键词不再占效果槽、不再限制为 3 个，数量完全由属性点预算决定。
    ///
    /// 旧「攻击看当前攻击力、生命看最大生命值，跌破门槛即休眠」**已退役**：本类只做构筑期/制卡期预算，
    /// 运行时 `HasKeyword` 不再调用门槛读数——印刷关键词入场即生效，属性变化不会使其休眠。
    /// 构筑期违规由 `CardLoader.ValidateKeywordBudgets` 报 Error、卡面保存闸拦截。
    /// </summary>
    public static class KeywordThreshold
    {
        /// <summary>Tags 列里的三个档位标签（与原子表_关键词.json 数据同字面）。</summary>
        public const string Tier1Tag = "1档";
        public const string Tier2Tag = "2档";
        public const string Tier3Tag = "3档";

        /// <summary>从表行 Tags（CSV）解析档位；无档位、未知或自相矛盾返回 false。</summary>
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
            if (def == null || def.tier <= 0) return false;
            tier = def.tier;
            stat = def.attributeStat == 'L' ? 'L' : 'P';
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

        /// <summary>一组关键词占用的属性点数（攻/最大生命；未知词不计）。</summary>
        public static void UsedPoints(IEnumerable<string> keywords, out int attack, out int life)
        {
            attack = 0;
            life = 0;
            if (keywords == null) return;
            foreach (var kw in keywords)
            {
                if (!TryGet(kw, out _, out char stat, out int cost)) continue;
                if (stat == 'L') life += cost; else attack += cost;
            }
        }

        /// <summary>构筑期属性预算错误串：null=合规；否则指出哪条属性超支（含已用/印刷值）。</summary>
        public static string BudgetError(IEnumerable<string> keywords, int power, int life)
        {
            UsedPoints(keywords, out int usedAttack, out int usedLife);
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
        /// （replaceIndex&lt;0=追加；调用方已做重复检查；未知词按 0 点）。</summary>
        public static bool CanConfigure(CardData card, string candidateKeywordId, int replaceIndex, out string reason)
        {
            reason = null;
            if (card == null) return true;
            var list = card.Keywords != null ? new List<string>(card.Keywords) : new List<string>();
            if (replaceIndex >= 0 && replaceIndex < list.Count) list[replaceIndex] = candidateKeywordId;
            else list.Add(candidateKeywordId);
            reason = BudgetError(list, card.Power ?? 0, card.Life ?? 0);
            return reason == null;
        }
    }
}

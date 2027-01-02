using System.Collections.Generic;
using System.Linq;
using CardCore;

namespace SynergyUI
{
    /// <summary>生物卡面关键词目录条目。</summary>
    public sealed class KeywordCatalogEntry
    {
        public string Id;            // 关键词 id（也是 StringValue）
        public string DisplayName;   // 中文名
        public string AtomicEffect;  // 被动授予的原子效果枚举名（GrantXxx）
        public UIColor Color;        // 颜色分类
        public int Tier;             // 2026-12-26：档位 1..3（原子表关键词行 Tags）
        public char AttributeStat;   // 'P'=占攻击点，'L'=占最大生命点
        public int AttributeCost;    // 该档位每词占用点数（KeywordTier 配置表）
    }

    /// <summary>
    /// 本体关键词按 Grant 登记、关键词挂载位和有效档位列出。目标过滤与印刷资格无关，
    /// 连接光环另查 CanMountAsAura，效果主干不提供赋予通道。
    /// </summary>
    public static class KeywordCatalog
    {
        public static List<KeywordCatalogEntry> LoadAll()
        {
            var keywords = CardLoader.LoadKeywords();
            var result = new List<KeywordCatalogEntry>();
            foreach (var kv in keywords)
            {
                var def = kv.Value;
                if (def == null || string.IsNullOrEmpty(def.id) || string.IsNullOrEmpty(def.atomicEffect))
                {
                    continue;
                }
                var row = CardCore.Attribute.AtomicEffectTable.GetByEnumName(def.atomicEffect);
                if (!ComposerCatalog.HasMountBit(row, MountKind.Keyword)
                    || !CardCore.Attribute.KeywordThreshold.TryGet(def.id, out _, out _, out int cost)) continue;
                result.Add(new KeywordCatalogEntry
                {
                    Id = def.id,
                    DisplayName = string.IsNullOrEmpty(def.nameZh) ? def.id : def.nameZh,
                    AtomicEffect = def.atomicEffect,
                    Color = ColorFilter.OfKeyword(def.id),
                    Tier = def.tier,
                    AttributeStat = def.attributeStat,
                    AttributeCost = cost,
                });
            }
            return result.OrderBy(e => e.Color).ThenBy(e => e.DisplayName).ToList();
        }
    }
}

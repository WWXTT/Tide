using System.Collections.Generic;

namespace CardCore.Attribute
{
    /// <summary>
    /// 关键词属性门槛（2026-12-25 定稿版「关键词属性门槛 1/3/6 与低费有色重定价」）：
    /// 进攻型关键词绑定**攻击力**门槛（红系），生存/防守型绑定**生命值**门槛（绿系），行动/干扰型归蓝系
    ///（按攻击力计）；统一分 1 档 / 3 档 / 6 档。配合关键词表 ManaList 整体下调至 1–3 点对应色。
    /// <list type="bullet">
    /// <item>**构筑期**：`CardLoader.ValidateKeywordThresholds` 强制校验卡面印刷攻/血 ≥ 门槛（不达=Error 点名）；
    ///   卡面下限 生命≥1、体力≥1、攻击≥0。</item>
    /// <item>**局内**：`EntityEffectExtensions.HasKeyword` 读数口实时校验——持有者当前基础攻/血跌破门槛时
    ///   对应关键词**暂时休眠**（读假），属性恢复后重新激活；光环/效果赋予的关键词同样过此闸。</item>
    /// <item>**蓄力前置**：破建筑/横扫/贯穿须先挂本关键词（6 档，攻≥6）方可宣言蓄力（ChargeSystem）。</item>
    /// </list>
    /// 读数口径（**2026-12-26 改版：攻击看当前攻击力、生命看最大生命值**）：
    /// <list type="bullet">
    /// <item>攻击型（红系/蓝系）读 `Entity.GetPower()`——计入增减攻（削弱/增益/光环）；</item>
    /// <item>生存型（绿系）读 `Entity.GetMaxLife()`——**不看当前生命**：最大生命 6 的巨构受伤后只剩 1 点
    ///   当前生命仍生效，最大生命降到 5 才休眠；普通受伤与治疗不改变门槛判定；</item>
    /// <item>防递归：`GetPower/GetMaxLife → LinkAuraSystem → HasKeyword` 可能回环，内层读数回落卡面基础值
    ///  （`_power` / `_maxLife`），外层用完整当前值；</item>
    /// <item>角色（Player）无门槛（恒视为满足）。定稿表未列的关键词（先攻/溅射/缴械/绝缘体/病原体/狩猎/报复）不设门槛。</item>
    /// </list>
    /// </summary>
    public static class KeywordThreshold
    {
        /// <summary>门槛项：Stat='P' 攻击力 / 'L' 生命值；N=档位（1/3/6）。</summary>
        public readonly struct Requirement
        {
            public readonly char Stat;
            public readonly int N;
            public Requirement(char stat, int n) { Stat = stat; N = n; }
            public string Describe => (Stat == 'P' ? "攻" : "血") + "≥" + N;
        }

        private static readonly Dictionary<string, Requirement> Table = new Dictionary<string, Requirement>
        {
            // ---- 1 档（攻≥1 或 血≥1）----
            [KeywordRules.Venom] = new Requirement('P', 1),
            [KeywordRules.Lifesteal] = new Requirement('L', 1),
            [KeywordRules.Lifelink] = new Requirement('L', 1),
            [KeywordRules.Vigilance] = new Requirement('P', 1),
            // 潜行（指示物 GrantStealth 1b6a20e9）门槛在卡面校验口按 Grant 原子反查，运行时层不走关键词读数
            // ---- 3 档（攻≥3 或 血≥3）----
            [KeywordRules.Overwhelm] = new Requirement('P', 3),
            [KeywordRules.Rush] = new Requirement('P', 3),
            [KeywordRules.Guardian] = new Requirement('L', 3),
            [KeywordRules.Regeneration] = new Requirement('L', 3),
            [KeywordRules.Taunt] = new Requirement('P', 3),
            [KeywordRules.Concealed] = new Requirement('P', 3),
            // ---- 6 档（攻≥6 或 血≥6）----
            [KeywordRules.Siege] = new Requirement('P', 6),
            [KeywordRules.Sweep] = new Requirement('P', 6),
            [KeywordRules.Pierce] = new Requirement('P', 6),
            [KeywordRules.Assault] = new Requirement('P', 6),
            [KeywordRules.DoubleStrike] = new Requirement('P', 6),
            [KeywordRules.Indestructible] = new Requirement('L', 6),
            [KeywordRules.Spellban] = new Requirement('L', 6),
            [KeywordRules.Incorporeal] = new Requirement('L', 6),
            [KeywordRules.Untargetable] = new Requirement('P', 6),
        };

        /// <summary>查询门槛（无=未登记关键词，恒满足）。</summary>
        public static bool TryGet(string keywordId, out Requirement req) => Table.TryGetValue(keywordId ?? "", out req);

        /// <summary>防递归深度（GetPower/GetMaxLife → 光环 → HasKeyword → 本口）。</summary>
        [System.ThreadStatic] private static int _depth;

        /// <summary>持有者当前是否满足该关键词门槛（无门槛=满足；角色=满足）。
        /// 攻击型读当前攻击力（GetPower，计入增减攻）；生存型读最大生命值（GetMaxLife，不看当前生命）。</summary>
        public static bool Met(Entity entity, string keywordId)
        {
            if (entity == null || !TryGet(keywordId, out var req)) return entity != null;
            if (!(entity is Card card)) return true;
            if (_depth > 0)
                return (req.Stat == 'P' ? card._power : (card._maxLife > 0 ? card._maxLife : card._life)) >= req.N;
            _depth++;
            try
            {
                int value = req.Stat == 'P' ? card.GetPower() : card.GetMaxLife();
                return value >= req.N;
            }
            finally { _depth--; }
        }

        /// <summary>休眠原因文案（门槛满足返回 null）。</summary>
        public static string DormantReason(Entity entity, string keywordId)
            => Met(entity, keywordId) ? null : $"门槛未达（{Table[keywordId].Describe}）";

        /// <summary>卡面印刷值是否满足（构筑期校验用；null 卡=false）。</summary>
        public static bool PrintedMeets(CardData card, string keywordId)
        {
            if (card == null || !TryGet(keywordId, out var req)) return true;
            int value = req.Stat == 'P' ? (card.Power ?? 0) : (card.Life ?? 0);
            return value >= req.N;
        }
    }
}

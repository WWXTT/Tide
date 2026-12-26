using Cysharp.Threading.Tasks;
using CardCore;
using CardCore.Attribute;
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UInputField = TMPro.TMP_InputField;

namespace SynergyUI
{
    /// <summary>
    /// EffectComposerScreen·规则级光环：光环/保护/跳过三阶段的行名映射表，行识别、
    /// 默认范围与投放步判定（右栏库行与 SwitchMode 共用）。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        // ---- 规则级光环（2026-10-03 定案；2026-10-04 光环改造后 9 行——全局唯一、作用双方、无箭头；普通光环才开箭头预选。
        // 引擎合约=ModifyGameRule 原子挂载体登场效果（str=规则短名），不占 LinkAura 连接位、不写 arrows） ----

        /// <summary>仪典表行 EnumName → 规则短名（RuleAuraComponents 常量，与原子表规则光环族行一一对应；
        /// 2026-10-04 光环改造：丰盈→HealOverflow、蚕褪承接 DamageCap；
        /// 蚕褪→离散改名（2026-10-04 伤害二值离散化，短名承袭）；舍身仪典 2026-10-16 关键词化出族；
        /// 时光仪典（原轮回，DoubleTurn）2026-10-29 阶段3a 删除——额外回合改 TakeExtraTurn 原子行）。
        /// 疾风仪典 2026-10-31 整链删除。</summary>
        private static readonly Dictionary<string, string> RuleAuraIds = new Dictionary<string, string>
        {
            { "三相仪典", RuleAuraComponents.ElementConversion },
            { "苦痛仪典", RuleAuraComponents.BloodPact },     // 2026-10-07 用户改名（原血偿仪典）
            { "丰盈仪典", RuleAuraComponents.HealOverflow },
            { "离散仪典", RuleAuraComponents.DamageCap },
            // 归土仪典（GraveyardPlay）2026-12-25 定稿版随墓地区移除整链删除——表行 7e8d4aa8/常量/结算块同批退役
            // 疾风仪典已删（2026-10-31 整链退役——常量/枚举位/算速口同批）
            // 纳川仪典（HandLimitNoFatigue）2026-12-15 整链删除——表行 0df10778/常量/枚举位/
            // 类型映射/修改链注册/合成器映射/训练卡同批退役
            // 涌泉仪典（疲劳免疫）2026-10-30 表行删除——常量代码侧保留专供教学直挂，不在合成器投放
            // 毒蚀/霜蚀仪典 2026-11-02 随负面仪典族整链删除
            // 舍身仪典已删（2026-10-16 关键词化：舍身改关键词族投放（GrantBattleMage——2026-10-30 战斗法师改版），不在仪典目录）
            { "放血仪典", RuleAuraComponents.HealInversion },  // 2026-10-09 治疗转伤害（受光环影响一方的治疗改写为等量伤害；表行 79ef61f3；2026-10-30 用户更名——历名暗牧仪典/惩戒仪典）
            // 禁令族（2026-10-29）：行为限制光环——受光环影响方按 ScopeHits 判命中（单位/角色同门）
            { "禁攻令", RuleAuraComponents.NoAttackAura },
            { "禁守令", RuleAuraComponents.NoGuardAura },
            { "禁自动令", RuleAuraComponents.NoActivateAura },  // 2026-11-06 改版（原禁发令：拦主动→拦自动；表行 EnumName 同步更名，短名不换）
            { "禁地令", RuleAuraComponents.NoLandAura },
            // 禁令族 1b 扩充（2026-10-29；2026-10-30 起随极性钉对方单侧；禁祭令表行已删）
            { "禁疗令", RuleAuraComponents.NoHealAura },
            // 禁寻令 2026-11-02 整链删除（用户定案无特色）
            { "禁魔令", RuleAuraComponents.NoSpellAura },
            { "禁召令", RuleAuraComponents.NoCreatureAura },
            { "禁抽令", RuleAuraComponents.NoDrawAura },
            // 语料原生禁令族（2026-10-29 阶段2；禁非生物令 2026-10-30 表行删除）
            { "禁低费令", RuleAuraComponents.NoLowCostAura },
            { "禁高费令", RuleAuraComponents.NoHighCostAura },
            // 禁指示物令已删（2026-10-31 用户定案：指示物承载了大部分游戏规则，不能禁止）
            // 禁扰令已删（2026-10-31 用户定案：弃改版整链退役）
            // 信息轴光环（2026-10-29 阶段3c，改写族——范围三档可选，不入固定双方名单）
            // 占卜加成 2026-11-02 整链删除（用户定案无特色——ScryBonus/PeekTop extra 同批退役）
            { "灵视", RuleAuraComponents.RevealedPunishAura },  // 使用已展示手牌者受2伤且其对手回2
            // 阶段3b 改写光环（2026-10-29，改写族——范围三档可选，不入固定双方名单）
            { "延迟死亡", RuleAuraComponents.DelayedDeathAura },       // 单位死亡→下个回合结束时死亡（DeathRules 改写）
            { "牌库顶当手牌", RuleAuraComponents.TopDeckAsHandAura },  // 牌库顶当手牌使用（TopDeckPlaySource 授权）
            { "铭刻", RuleAuraComponents.InscriptionAura },            // 单位被添加指示物时层数+1（AddCounters 咽喉）
            { "破败仪典", RuleAuraComponents.ArmorDecay },             // 战斗伤害转易损（2026-12-03 改版：ApplyDamageLegacy 无实体口后全转换提前出管线；原护甲转易损 AddCounters 一口退役）
        };

        /// <summary>保护行 EnumName → 档位 str（2026-10-30 指示物化定案：目标=己方单位含角色
        ///〔数量档 1/N/全 由效果级承载〕；持续=减半/全免/生命锁护盾指示物层数——持有者回合末−1
        /// 归零，换区清）：表行本身不带 str——合成落槽时按行写入 AtomicEffectEntry.str（Mode，
        /// GrantProtectionHandler 消费）。全体档「·全体→Mode|All」三键已删（2026-10-30 用户定案：
        /// 指示物没有全体的说法，只作用于挂载单位）。</summary>
        private static readonly Dictionary<string, string> ProtectionIds = new Dictionary<string, string>
        {
            { "减半", "Halve" },
            { "免疫", "Null" },
            { "生命锁", "Floor" },
        };

        /// <summary>跳过三阶段行 EnumName（=装载后 DisplayName）→ 相位档 str（2026-10-29 阶段3a，
        /// 同 RuleAuraIds 做法）：SkipTurnHandler 按 str 分派 Whole/Standby/Main/End 档；
        /// 整回合行「跳过回合」不在字典——str 空=Whole 档。</summary>
        // ⚠ 2026-12-26 用户裁定：心智冻结 / 跳过主要阶段 / 跳过准备阶段 / 跳过结束阶段 高危、与现有框架有冲突——仅注释；
        // 跳过结束阶段原子表行已删，本映射与 handler 暂留（其余四项表行/handler 也全部保留）。
        private static readonly Dictionary<string, string> SkipTurnIds = new Dictionary<string, string>
        {
            { "跳过结束阶段", "End" },
            { "跳过准备阶段", "Standby" },
            { "跳过主要阶段", "Main" },
        };

        /// <summary>规则光环默认范围中文（行级——右栏库行说明用；2026-11-06 定案翻转）：
        /// 极性 0 行只能作用于双方（表价即实价）；极性 ±1 行作用方向可选——缺省对双方（表价档），
        /// 卡面可收窄极性单侧（+1 仅己方 / −1 仅对方，计价 ×RuleAuraSingleSideFactor）。
        /// 实际生效范围逐步存于仪典步 entry.value（AutoName/设置盒按步读取，2026-10-07）。
        /// 键=DisplayName（中文短名——装载后 EnumName 列落在 DisplayName，英文枚举名在 EnumName）。</summary>
        private static string RuleAuraScopeOf(AtomicEffectConfig cfg)
        {
            if (cfg == null) return "对双方生效";
            return cfg.Polarity <= -0.5f ? "缺省对双方（卡面可改仅对方，计价 ×1.5）"
                : cfg.Polarity >= 0.5f ? "缺省对双方（卡面可改仅己方，计价 ×1.5）"
                : "对双方生效";
        }

        /// <summary>规则光环行识别（2026-10-05 统一标记定案）：原子表 MountKinds 位 RuleAura 驱动——
        /// 双方仪典+改写仪典（疫蚀 2026-10-09 随剧毒指示物删除退役；眠蚀 2026-10-31、
        /// 毒蚀/霜蚀 2026-11-02 整链删除）；RuleAuraIds 字典只剩 str 短名映射职责。</summary>
        private static bool IsRuleAuraRow(AtomicEffectConfig cfg)
            => ComposerCatalog.HasMountBit(cfg, MountKind.RuleAura);

        /// <summary>steps 中的光环投放原子步（光环形态专有——SwitchMode 切出即清，形态互斥）。
        /// 2026-10-07 改写降级：改写行 MountKinds=连接光环——步识别改走 EffectType（全部 ModifyGameRule 行）。</summary>
        private static bool HasRuleAuraStep(EffectGraphData g)
        {
            if (g?.steps == null) return false;
            foreach (var s in g.steps)
            {
                if (s?.kind != 0 || s.atomic == null) continue;
                if (IsRitualStepRow(AtomicEffectTable.GetByHashId(s.atomic.refId))) return true;
            }
            return false;
        }

        /// <summary>光环投放步行识别（仪典+改写；2026-10-31 阶段D：行类型派生——
        /// Aura* 新型 ∪ 未翻新旧共享型 ModifyGameRule，RuleAuraComponents.IsAuraLike 单源；
        /// MorphSystem.IsRuleAuraEntry 同口径）。</summary>
        private static bool IsRitualStepRow(AtomicEffectConfig cfg)
            => cfg != null
               && Enum.TryParse<AtomicEffectType>(cfg.EnumName ?? "", out var t)
               && RuleAuraComponents.IsAuraLike(t);
    }
}

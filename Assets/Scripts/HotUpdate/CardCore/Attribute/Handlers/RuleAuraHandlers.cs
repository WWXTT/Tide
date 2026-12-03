using CardCore.Attribute;

namespace CardCore.Attribute.Handlers
{
    /// <summary>
    /// 范围光环投放原子（规则轴路线 B，2026-10-03 定案；ModifyGameRule 转正；2026-10-07 作用范围化；
    /// 2026-10-31 阶段D EffectType 唯一化）：**规则 id 改从行类型派生**——每条光环一型
    ///（AuraTriPhase..AuraInscription，29 型），类型→规则短名静态映射=
    /// RuleAuraComponents.RuleIdOfType（源=RuleAuraComponents 常量），str=规则短名口径彻底退役
    ///（表 EffectType 列未翻新期间行仍=ModifyGameRule，按 str 回落过渡；旧卡带 str 新链路忽略）。
    /// Value=作用范围序（RuleAuraScope：0=己方/1=双方（缺省）/2=对方——合成器按表行 Polarity 门控可选项；
    /// 2026-11-06 定案：极性 0 行忽略 value 恒 Both（表价即实价）；±1 行缺省双方=表价档、可收窄极性单侧
    ///（+1 己方/−1 对方，计价 ×RuleAuraSingleSideFactor））。挂在**生物/结界卡**登场效果上
    ///（2026-12-03 开放生物载体）——载体（CastCard）入场结算时激活 RuleAuraSystem：
    /// 持续永久、同名唯一（同名在场时双方都不能再打出，不新换旧/不送墓）、载体离场失效、
    /// 无方向箭头（非连接光环）。效果/指示物分离定案延续：本原子只负责投放，
    /// 规则体由 RuleAuraSystem/RuleHooks/ReplacementEngine 承载。
    /// </summary>
    public class ModifyGameRuleHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.ModifyGameRule;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            var ruleId = RuleIdOf(effect);
            if (string.IsNullOrEmpty(ruleId))
            {
                TideLog.Warn("[ModifyGameRuleHandler] 规则 id 缺失（行类型不在光环映射且 str 空），空转");
                return;
            }

            var carrier = context.CastCard ?? context.Source as Card;
            if (carrier == null)
            {
                TideLog.Warn("[ModifyGameRuleHandler] 无载体（CastCard/Source 非卡），空转");
                return;
            }

            // 作用范围（2026-11-06 定案）：极性 0 行恒双方（表价即实价，无单侧档）——忽略实例 value
            //（存量旧档数据一并矫正，converter 同口径）；±1 行照走原子步 value（缺省双方=表价档，
            // 可收窄极性单侧——+1 己方/−1 对方，计价 ×RuleAuraSingleSideFactor）。
            var scopeRow = AtomicEffectTable.GetByHashId(effect.RowHashId);
            bool fixedBoth = scopeRow != null && scopeRow.Polarity > -0.5f && scopeRow.Polarity < 0.5f;
            int scope = fixedBoth ? (int)RuleAuraScope.Both : effect.Value;
            RuleAuraSystem.Activate(ruleId, carrier, context.Controller, scope);
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
        {
            var ruleId = RuleIdOf(effect);
            return $"范围光环：{ruleId}（{RuleAuraSystem.RuleAuraScopeZh(effect.Value)}，载体离场失效）";
        }

        /// <summary>规则 id 解析：行新型经 RuleAuraComponents.RuleIdOfType（单源映射）；
        /// 旧共享型 ModifyGameRule（表 EffectType 列未翻新行/旧实例数据）回落 str=规则短名。</summary>
        internal static string RuleIdOf(AtomicEffectInstance effect)
            => RuleAuraComponents.RuleIdOfType(effect.Type)
               ?? (effect.Type == AtomicEffectType.ModifyGameRule ? effect.StringValue : null);
    }
}

using System.Collections.Generic;
using System.Linq;
using CardCore.Attribute;

namespace CardCore
{
    /// <summary>
    /// 范围光环系统（规则轴路线 B，2026-10-03 用户定案；2026-10-30 改名「范围光环」）：
    /// ModifyGameRule 原子（str=规则短名）挂在**生物/结界卡**的登场效果上（2026-12-03 开放生物载体）
    /// ——载体入场结算时 Activate，此后该规则按 scope 生效（规则修改是非对称优势的对称面——
    /// CR 613.10 口径）。
    ///
    /// - 同名对局闸（2026-12-03 用户定案，双方统一）：同 ruleId 光环已活跃时，**双方**都不能再打出
    ///   带该光环的卡（GameActions 同名闸）；直投路径由本类 Activate 拒绝兜底。不顶替、不送墓旧载体；
    ///   异名可共存。旧「新光环激活→旧载体送墓」口径已废弃（2026-12-03）。
    ///   注意：卡组构筑**不再**硬限同名光环——允许带多张，只在添加时弹窗警告；本闸只在对局生效。
    /// - 持续永久 + 载体可被摧毁/无效：活性=实时查询（载体在战场且存活）——载体送墓/被摧毁
    ///   （结界耐久归零 Smashed，V9.c 管线；生物死亡）/被效果无效（不入场）即失效，无需注销逻辑
    ///   （RuleHooks「状态无关件实时查询」惯例，同旧 RitualAuras 设计）。
    /// - 无方向箭头：不是 LinkAura（连接光环），范围光环不占连接位、不写 arrows。
    /// - 局重置回收（GameCore.Reset 组合根：槽位/各规则状态清空 + 替代件重挂——
    ///   ReplacementEngine.ClearAll 之后）。
    /// </summary>
    /// <summary>规则光环作用范围（2026-10-07 极性门控定案）：存 ModifyGameRule 原子步 entry.value；
    /// 己方=仅光环控制者一侧，对方=仅其对手一侧，双方=两侧（缺省 1=双方，兼容存量仪典步 value=1）。
    /// 合成器选项按表行 Polarity 门控（2026-11-06 定案翻转）：极性 0 只 {双方}（表价即实价）、
    /// +1 {己方,双方}、-1 {对方,双方}（±1 缺省双方=表价档，单侧档计价 ×RuleAuraSingleSideFactor）；
    /// 旧固定双方名单 IsFixedBothRule 已随本定案整链退役——极性 0 行由表行 Polarity 驱动恒双方。</summary>
    public enum RuleAuraScope
    {
        Own = 0,      // 仅己方（光环控制者一侧）
        Both = 1,     // 双方（缺省）
        Opponent = 2, // 仅对方（光环控制者的对手一侧）
    }

    public static class RuleAuraSystem
    {
        /// <summary>同名光环对局闸的统一拒绝文案（GameActions 返回 / BattleScreen 弹窗共用）。
        /// 2026-12-03 用户定案：卡组可带多张同 ID 光环；场上有一个生效时，带同 ID 光环的卡无法使用。</summary>
        public const string DuplicatePlayMessage = "场上光环生效时，带同ID光环的卡无法使用";

        /// <summary>当前激活的规则光环（查询口：UI/战报展示；null=无）。</summary>
        public sealed class ActiveRuleAura
        {
            public string RuleId;
            public Card Carrier;
            public Player Controller;
            public int Scope = (int)RuleAuraScope.Both; // RuleAuraScope 序（激活时由原子步 Value 传入）
        }

        private static readonly System.Collections.Generic.Dictionary<string, ActiveRuleAura> _active
            = new System.Collections.Generic.Dictionary<string, ActiveRuleAura>();

        /// <summary>当前激活的规则光环（查询口：验证夹具/战报展示；每条仪典各一槽——异名共存）。</summary>
        public static System.Collections.Generic.IReadOnlyList<ActiveRuleAura> ActiveRules
            => _active.Values.ToList();

        /// <summary>指定仪典的活跃载体（null=未激活/已失效；各规则消费口按需取载体）。</summary>
        public static Card CarrierOf(string ruleId)
            => IsActive(ruleId) ? _active[ruleId].Carrier : null;

        /// <summary>指定仪典的活跃控制者（null=未激活；舍身转投目标=其 Opponent）。</summary>
        public static Player ControllerOf(string ruleId)
            => IsActive(ruleId) ? _active[ruleId].Controller : null;

        /// <summary>槽位活性（ruleId 匹配 + 载体在战场且存活——离场/死亡自然失效，无需显式移除；
        /// 2026-10-31 失效改名定案：光环域整体退出压制——载体被「失效」不压光环，
        /// 旧「载体 NullifyCounter 闸」已删，本判定不再读指示物）。</summary>
        private static bool Matches(ActiveRuleAura s, string ruleId)
            => s != null && s.RuleId == ruleId && s.Carrier != null && s.Carrier.IsAlive
               && s.Carrier.GetZone() == Zone.Battlefield;

        /// <summary>规则是否生效（实时查询；2026-10-07 唯一性改版：异名共存——按 ruleId 各自独立槽）。</summary>
        public static bool IsActive(string ruleId)
            => !string.IsNullOrEmpty(ruleId)
               && _active.TryGetValue(ruleId, out var s) && Matches(s, ruleId);

        /// <summary>槽位被活载体占据（失效不压光环后与 Matches 同口径；载体离场/死亡才释放槽位）。</summary>
        private static bool SlotOccupied(string ruleId)
            => _active.TryGetValue(ruleId, out var s) && s.Carrier != null && s.Carrier.IsAlive
               && s.Carrier.GetZone() == Zone.Battlefield;

        /// <summary>作用范围命中（2026-10-07 范围化）：规则活跃且 p 一侧在生效范围内。
        /// 各规则消费点按「规则作用于谁」传对应玩家——三相=支付者、轮回=回合玩家、
        /// 离散/丰盈=受击/受疗方、血偿=受伤回合方、负面光环族=受咒方。</summary>
        public static bool ScopeHits(string ruleId, Player p)
        {
            if (p == null || !IsActive(ruleId)) return false;
            var s = _active[ruleId];
            var scope = (RuleAuraScope)s.Scope;
            if (scope == RuleAuraScope.Both) return true;
            var ctrl = s.Controller;
            return ctrl == null ? false
                : scope == RuleAuraScope.Opponent
                    ? ReferenceEquals(p, ctrl.Opponent)
                    : ReferenceEquals(p, ctrl);
        }

        /// <summary>
        /// 激活范围光环（ModifyGameRuleHandler 调；2026-10-07 唯一性改版：**同名禁止、异名共存**——
        /// 2026-12-03 双方统一：同 ruleId 光环已活跃（载体在场）→ 拒绝激活（告警空转，不送墓任何旧光环，
        /// 无论活跃载体属于哪一方）；异名 → 各自独立槽登记。载体可为生物/结界。
        /// 卡组面不硬限同名（构筑仅警告）——本口只兜对局中绕过同名闸的直投路径。
        /// scope=RuleAuraScope 序（缺省双方）。打出侧拦截见 GameActions 同名范围光环闸；
        /// 直投路径（教学 Seeder）由本拒绝兜底。
        /// </summary>
        public static void Activate(string ruleId, Card carrier, Player controller,
            int scope = (int)RuleAuraScope.Both)
        {
            if (string.IsNullOrEmpty(ruleId) || carrier == null) return;

            // 清扫失效槽（载体离场/死亡残留——活性本就可推导，清扫防字典膨胀）
            System.Collections.Generic.List<string> dead = null;
            foreach (var kv in _active)
                if (!Matches(kv.Value, kv.Key))
                    (dead ??= new System.Collections.Generic.List<string>()).Add(kv.Key);
            if (dead != null)
                foreach (var k in dead) _active.Remove(k);

            if (SlotOccupied(ruleId))
            {
                TideLog.Warn($"[RuleAuraSystem] 同一规则全局唯一（双方不能各挂一份；载体离场/死亡才释放槽位）：{ruleId}");
                return;
            }

            _active[ruleId] = new ActiveRuleAura { RuleId = ruleId, Carrier = carrier, Controller = controller, Scope = scope };

            EventManager.Instance.Publish(new KeywordAppliedEvent
            {
                Target = carrier,
                Keyword = "范围光环",
                Detail = $"范围光环激活：{ruleId}（{RuleAuraScopeZh(scope)}；同名在场时不可再打出，载体离场即失效）",
                Source = controller,
            });
        }

        /// <summary>同名范围光环打出闸（GameActions.PlayCard/PlayCardInResponse 消费，2026-10-07 唯一性定案；
        /// 2026-12-03 双方统一）：卡的任一光环投放原子步指向当前活跃范围光环（同名在场）→ true=禁止打出
        /// （不分敌我——己方/对手的活跃载体都拦）；异名不受限。载体为生物/结界均同。
        /// 卡组构筑可带多张同 ID 光环（仅添加弹窗警告），本闸只在对局生效。
        /// 2026-10-31 阶段D：规则 id 改从行类型派生（RuleIdOfAtom）；表 EffectType 列未翻新
        /// 期间回落 str=规则短名（空 str 守卫保留——非规则原子不进 SlotOccupied 字典键）。</summary>
        public static bool BlocksDuplicatePlay(Card card)
        {
            var data = (card as CardWrapper)?.GetData();
            if (data?.Effects == null || _active.Count == 0) return false;
            foreach (var fx in data.Effects)
            {
                if (fx == null) continue;
                if (fx.AtomicEffects != null)
                    foreach (var a in fx.AtomicEffects)
                    {
                        var rid = RuleIdOfAtom(a);
                        if (!string.IsNullOrEmpty(rid) && SlotOccupied(rid)) return true;
                    }
                if (fx.Steps != null)
                    foreach (var s in fx.Steps)
                        if (s?.kind == 0)
                        {
                            var rid = RuleIdOfAtom(s.atomic);
                            if (!string.IsNullOrEmpty(rid) && SlotOccupied(rid)) return true;
                        }
            }
            return false;
        }

        /// <summary>原子条目的规则短名（阶段D 唯一化）：行类型经 RuleAuraComponents.RuleIdOfType
        /// 派生优先；表 EffectType 未翻新行（仍=ModifyGameRule）回落 str=规则短名；
        /// 行缺失（旧数据）沿用 str。非光环条目返回 null。</summary>
        private static string RuleIdOfAtom(AtomicEffectEntry a)
        {
            if (a == null) return null;
            var row = Attribute.AtomicEffectTable.GetByHashId(a.refId);
            if (row != null && System.Enum.TryParse<AtomicEffectType>(row.EnumName, out var t))
            {
                var rid = RuleAuraComponents.RuleIdOfType(t);
                if (rid != null) return rid;
                return t == AtomicEffectType.ModifyGameRule ? a.str : null;
            }
            return a.str;
        }

        /// <summary>组合根登记（GameCore.Reset 调，幂等）：转给规则组件——幂等由组件层保证（钩子按进程、
        /// 事件订阅按总线实例各记一次）。2026-12-13 前这里另有一道布尔闩：域重载关闭时它跨 Play 存活，
        /// 会挡住总线重建后的重订，已删。</summary>
        public static void EnsureRegistered()
            => RuleAuraComponents.EnsureRegistered();

        /// <summary>局重置（GameCore.Reset 调）：槽位与各规则状态跨局不残留。</summary>
        public static void Reset()
        {
            _active.Clear();
            RuleAuraComponents.Reset();
        }

        /// <summary>对局重挂（ReplacementEngine.ClearAll 之后调，GameCore.Reset 内时序在后）：
        /// 状态无关替代件（伤害帽/疲劳免疫）逐局重注册。</summary>
        public static void OnGameReset()
            => RuleAuraComponents.OnGameReset();

        /// <summary>归土回合末复活（GameCore.OnTurnEnded 于延迟死亡之后显式调——2026-10-30 改版）：
        /// 回合结束时从自己墓地复活一张费用≤己方绿色地牌数的生物（自动取费用最高者；容量满留墓地）。</summary>
        public static void ReviveAtTurnEnd(Player turnPlayer)
            => RuleAuraComponents.ReviveAtTurnEnd(turnPlayer);

        /// <summary>规则光环作用范围中文（播报/UI 共用，2026-10-07 范围化定案）：按激活时选择的范围。
        ///（原改写仪典"仅持有者生效"硬编码口径退役——运行时一律 ScopeHits 按范围判定；
        /// 旧按规则 id 报文的 string 重载已随 2026-10-30 枚举收拢删除——调用方一律传 int。）</summary>
        public static string RuleAuraScopeZh(int scope)
            => scope == (int)RuleAuraScope.Own ? "仅己方生效"
             : scope == (int)RuleAuraScope.Opponent ? "仅对方生效" : "对双方生效";
    }

    /// <summary>
    /// 七条规则组件（规则轴首批=全部旧仪式，2026-10-03 定案）。
    /// 状态无关惯例（同旧 RitualAuras / RuleHooks 注释约定）：钩子进程内一次注册，
    /// 活性实时查询 RuleAuraSystem.IsActive——规则开关即载体存亡，无逐条启停。
    /// 规则短名 = 原子实例 str 的合法值，与原子表 7 行（EffectType=ModifyGameRule）一一对应。
    /// </summary>
    public static class RuleAuraComponents
    {
        // ---- 规则短名（str 合法值——与原子表规则光环族行对应；2026-10-04 光环改造后 9 行） ----
        public const string ElementConversion = "ElementConversion"; // 三相仪典
        public const string BloodPact = "BloodPact";                 // 血偿仪典（2026-10-04 改造：己方回合角色受伤→对手角色承担）
        public const string HealOverflow = "HealOverflow";           // 丰盈仪典（2026-10-04 改造：回复溢出→生命上限+1）
        public const string DamageCap = "DamageCap";                 // 离散仪典（2026-10-04 蚕褪改版：单次伤害>5→5、<5→3；短名承袭存量卡数据）
        // 窥渊仪典（LockRevealed：回合末随机展示对手手牌+锁定）2026-11-02 用户定案整链删除——
        // 常量/枚举位/类型映射/回合末结算块/GameCore 调用点/合成器映射同批退役
        //（锁定原子 LockCard 与锁定指示物独立存续，不受影响）。
        public const string GraveyardPlay = "GraveyardPlay";         // 归土仪典（2026-10-30 改版：回合结束时从
                                                                     // 自己墓地复活一张费用≤己方绿色地牌数的生物——
                                                                     // 旧「墓地视手牌中使用」整链退役；短名承袭存量卡数据 str）
        // 疾风仪典（CastSpeedUp）2026-10-31 整链删除——常量/类型映射/IsFixedBothRule 名单/
        // OnBoardActiveSpeedBonus 算速口（PendingEffect.Create 与 PushAttackDeclaration 两消费点）同批退役。
        // 轮回/时光仪典（DoubleTurn：双人连两回合）已删（2026-10-29 阶段3a）——额外回合改走
        // TakeExtraTurn 原子行（7da143c9 彼时可叠加；现行行 2026-11-02 定案不可叠加），表行/常量/映射/OnTurnEnd 结算块同批退役。
        // 纳川仪典 2026-10-30 改版：手牌上限不再固定 15，改 +自己蓝色地牌数（动态）。
        // 短名承袭不动（存量卡数据 str 兼容）。涌泉仪典（疲劳免疫）同日晚表行删除——常量与替代件
        // 曾按 AdditionalEnergy 先例代码侧保留（教学三课 Boss 直挂专用），2026-11-02 随教学三
        // 连战改版（boss 战退役）零引用整链删除（常量/重挂注册/FatigueImmunityReplacement）。
        public const string HandLimitNoFatigue = "HandLimitNoFatigue"; // 纳川仪典（手牌上限+自己蓝色地牌数）

        // ---- 负面光环仪典族已整族退役：毒蚀（CombatToxin 受伤叠毒素）/霜蚀（CombatFreeze
        // 攻击后横置）2026-11-02 用户定案删除（无特色）——常量/枚举位/类型映射/
        // DamageEvent·AttackResolvedEvent 两钩/合成器映射同批退役；疫蚀 2026-10-09、
        // 眠蚀 2026-10-31 先行删除；舍身 2026-10-16 关键词化出族（GrantMartyrdom——
        // 2026-10-30 战斗法师改版后 MartyrdomRules 配对表亦退役）。----

        // ---- 治疗改写仪典（2026-10-09 引入，黑8，表行 79ef61f3；2026-10-30 用户更名「放血仪典」，
        // 历名暗牧仪典/惩戒仪典）：受光环影响一方的单位与角色受到的治疗改写为等量伤害
        //（改写口=EntityEffectExtensions.Heal 咽喉→TryRewriteHealAsDamage；
        // 范围按受疗方一侧判 ScopeHits——同丰盈/离散的"受疗方"口径）。配套的实体级姊妹机制=
        // 反疗指示物（DepravityCounter，任意有生命单位·消耗层），
        // 共用 IsHealInverted/TryRewriteHealAsDamage。----
        public const string HealInversion = "HealInversion";         // 放血仪典（治疗转伤害）

        // ---- 禁令族（2026-10-29）：行为限制，受光环影响方按 ScopeHits 判命中。
        // 2026-10-30 表行改版：禁祭令/禁非生物令表行删除（常量/闸门同批退役）；
        // 2026-11-06 定案：IsFixedBothRule 名单整链退役——禁令族（−1）作用方向可选
        //（缺省双方=表价档，可收窄仅对方 ×1.5）。
        // 禁寻令 2026-11-02 用户定案删除——表行/常量/枚举位/类型映射/检索·发现两闸/
        // 合成器映射同批退役。----
        public const string NoAttackAura = "NoAttackAura";     // 禁攻令
        public const string NoGuardAura = "NoGuardAura";       // 禁守令
        public const string NoActivateAura = "NoActivateAura"; // 禁自动令（2026-11-06 改版，原禁发令：
        // 拦自动效果——触发式全拦（FindMatchingEffects 光环闸），主动发动放开；短名沿用不换身份）
        public const string NoLandAura = "NoLandAura";         // 禁地令
        public const string NoHealAura = "NoHealAura";           // 禁疗令（2026-11-06 扩版拦护甲；2026-12-03 临时护甲同收）
        public const string NoSpellAura = "NoSpellAura";         // 禁魔令
        public const string NoCreatureAura = "NoCreatureAura";   // 禁召令（2026-11-07 改版：攻击>己方红地牌数或生命>己方绿地牌数的生物禁放）
        public const string NoDrawAura = "NoDrawAura";           // 禁抽令

        // ---- 语料原生禁令族（2026-10-29 阶段2：MTG 出处的行为限制全局化） ----
        public const string NoLowCostAura = "NoLowCostAura";       // 禁低费令（梦魇异音布瑟拉：mana value ≤3）
        public const string NoHighCostAura = "NoHighCostAura";     // 禁高费令（俄佐立变节者拉温妮改版：
                                                                   // 原始费用>对手地牌数不能施放——2026-11-07
                                                                   // 口径细化：原始费=代价/减免指示物抵扣前，地牌数不含临时元素）
        // 禁指示物令已删（2026-10-31 用户定案：指示物承载了大部分游戏规则，不能禁止）——
        // 表行 d436b741/常量 NoCounterAura/AddCounters 闸/合成器映射整链移除。
        // 禁扰令已删（2026-10-31 用户定案：弃改版整链退役）——
        // 表行 1bb1ea6d/常量 OwnTurnCastAura/枚举位 AuraNoInterfere/合成器映射/
        // PlayCardInResponse 与响应手牌候选两道旧闸整链移除。

        // ---- 信息轴光环（2026-10-29 阶段3c，百闻牌参考）：改写族（作用方向可选）。
        // 灵视=使用已展示手牌者受2伤且其对手回2（消费口=本类
        // CardPlayEvent 订阅）。
        // 占卜加成（ScryBonusAura：受影响一方占卜数量+1，消费口原=LookAtTopCardsHandler
        // /DeckArrangeHelper.PeekTop extra 参数）2026-11-02 用户定案删除——表行/常量/枚举位/
        // 类型映射/ScryBonus 查询与 extra 参数/合成器映射同批退役。----
        public const string RevealedPunishAura = "RevealedPunishAura"; // 灵视（已展示惩罚）

        // ---- 阶段3b 改写光环（2026-10-29）：延迟死亡/牌库顶当手牌——改写族（作用方向可选，
        // 缺省双方=表价档）。延迟死亡=受影响单位的死亡改写为下个回合结束时死亡
        //（改写口=DeathRules.TryKill 头部 + 本类回合末消费 OnTurnEndDelayedDeaths）；
        // 牌库顶当手牌=受影响一方可将牌库顶的卡当手牌使用（授权口=TopDeckPlaySource/IPlaySource，
        // PlayCard fromZone=Deck 路径由此放行；UI=手牌扇末尾虚拟手牌，本地局 BattleScreen 消费）。----
        public const string DelayedDeathAura = "DelayedDeathAura";     // 延迟死亡
        public const string TopDeckAsHandAura = "TopDeckAsHandAura";   // 牌库顶当手牌

        // ---- 铭刻（2026-10-31 新增，绿6 表行 759e17c5）：只作用于场上单位（战场卡——生物+结界）：
        // 受光环影响一方的场上单位被添加指示物时，该次添加层数+1——角色/手牌/牌库的指示物
        // 不受影响；消费口=EntityEffectExtensions.AddCounters 咽喉（引擎/关键词/效果 handler
        // 全部加层入口共口）。系统指示物不加深（特殊裁定终稿：系统指示物不受影响——
        // 倒计时/死亡计数等引擎主干层不沾）。极性 0=恒双方（2026-11-06 定案，无单侧档）。----
        public const string InscriptionAura = "InscriptionAura";       // 铭刻（单位加层+1）

        // ---- 破败仪典（2026-11-09 新增；2026-12-03 改版，改写族）：受光环影响一方的单位与角色
        // **受到的战斗伤害**全转换为等量易损指示物（不落生命损失）——改写口=KeywordRules.
        // ApplyDamageLegacy 无实体口之后、巨构钳 1 之前（原护甲转易损口=AddCounters 咽喉，随本改版
        // 退役——护甲投放恢复照常落账，禁疗令拦截口径不变）。原「易损生效后全移」覆盖口
        // （KeywordRules.ApplyDamage 易损步）2026-11-09 已随易损改版退役——全移已是全局默认。----
        public const string ArmorDecay = "ArmorDecay";               // 破败仪典（战斗伤害转易损）

        // ---- 阶段D·EffectType 唯一化（2026-10-31）：范围光环行类型 → 规则短名静态映射 ----
        // 源=上方常量，与原子表光环族行对应（枚举名↔短名↔中文行名见各常量行注；
        // 窥渊/毒蚀/霜蚀 2026-11-02 整链删除，不在映射内）；
        // ModifyGameRuleHandler 投放、CostDerivation 计价、MorphSystem/合成器行识别、
        // DeckUniqueSlots/同名打出闸 一律经本映射取规则 id，彻底脱离 str=规则短名。
        // 禁指示物令（NoCounterAura）/疾风（CastSpeedUp）/禁扰令（OwnTurnCastAura·AuraNoInterfere）
        // 行与常量均 2026-10-31 删——不在映射内。
        // 表 EffectType 列未翻新期间（行仍=ModifyGameRule）：各消费口按 str 回落（过渡，见各口注释）。
        private static readonly Dictionary<AtomicEffectType, string> _typeRuleIds
            = new Dictionary<AtomicEffectType, string>
        {
            { AtomicEffectType.AuraTriPhase, ElementConversion },
            { AtomicEffectType.AuraSharedPain, BloodPact },
            { AtomicEffectType.AuraOverflowLife, HealOverflow },
            { AtomicEffectType.AuraDamageClamp, DamageCap },
            { AtomicEffectType.AuraGraveRevive, GraveyardPlay },
            { AtomicEffectType.AuraHandLimit, HandLimitNoFatigue },
            { AtomicEffectType.AuraBleed, HealInversion },
            { AtomicEffectType.AuraNoAttack, NoAttackAura },
            { AtomicEffectType.AuraNoGuard, NoGuardAura },
            { AtomicEffectType.AuraNoActivate, NoActivateAura },
            { AtomicEffectType.AuraNoLand, NoLandAura },
            { AtomicEffectType.AuraNoHeal, NoHealAura },
            { AtomicEffectType.AuraNoSpell, NoSpellAura },
            { AtomicEffectType.AuraNoSummon, NoCreatureAura },
            { AtomicEffectType.AuraNoDraw, NoDrawAura },
            { AtomicEffectType.AuraNoLowCost, NoLowCostAura },
            { AtomicEffectType.AuraNoHighCost, NoHighCostAura },
            { AtomicEffectType.AuraRevealPunish, RevealedPunishAura },
            { AtomicEffectType.AuraDelayedDeath, DelayedDeathAura },
            { AtomicEffectType.AuraTopDeckAsHand, TopDeckAsHandAura },
            { AtomicEffectType.AuraInscription, InscriptionAura },
            { AtomicEffectType.AuraArmorDecay, ArmorDecay },
        };

        /// <summary>是否范围光环行类型（阶段D 新型——投放/识别口用）。</summary>
        public static bool IsAuraType(AtomicEffectType type)
            => _typeRuleIds.ContainsKey(type);

        /// <summary>类型 → 规则短名（非光环新型返回 null——含旧共享型 ModifyGameRule）。</summary>
        public static string RuleIdOfType(AtomicEffectType type)
            => _typeRuleIds.TryGetValue(type, out var rid) ? rid : null;

        /// <summary>是否按范围光环口径计价/识别（新型 ∪ 旧共享型 ModifyGameRule——
        /// 表 EffectType 列未翻新期间的过渡合集；翻表后可收缩为 IsAuraType）。</summary>
        public static bool IsAuraLike(AtomicEffectType type)
            => type == AtomicEffectType.ModifyGameRule || _typeRuleIds.ContainsKey(type);

        /// <summary>光环行新型全集（handler 别名注册/验证器枚举用）。</summary>
        public static System.Collections.Generic.IReadOnlyCollection<AtomicEffectType> AuraTypes => _typeRuleIds.Keys;

        // 固定双方名单 IsFixedBothRule 已删（2026-11-06 定案）：极性 0 行恒双方改由表行
        // Polarity 驱动（converter 矫正 value / handler 兜底 / 合成器锁选项），±1 行方向可选。

        // 登记态分两半（2026-12-13，仿 MatchLogService._subscribedBus）：
        // ① RuleHooks 钩子=进程一次——钩子表是静态列表、不随总线，跨局复用（重复登记会追加重复实例）；
        // ② 事件订阅按**总线实例**记——工程关了域重载时本静态引用跨 Play 存活，而 UIBootstrap 进 Play 会
        //    EventManager.ResetInstance 重建总线、旧订阅随旧实例消失；旧口径单布尔闩会让第二次进 Play 起
        //    三相消耗计数与灵视惩罚不再触发。
        private static bool _hooksRegistered;
        private static EventManager _subscribedBus;

        // 三相：各玩家各纯色的累计消耗（满 3 兑换；Player 键随局重置回收）
        private static readonly Dictionary<Player, Dictionary<ManaType, int>> _spendCounters
            = new Dictionary<Player, Dictionary<ManaType, int>>();
        // 锁定指示物（原窥渊投放，2026-11-02 起仅锁定原子投放）：LockCounter 层数=剩余回合，
        // 持有者回合末倒数（手牌区同样结算——CounterRules 持有者侧结算域含手牌）。
        // 归土配额（墓地出牌每回合一用）已随 2026-10-30 改版整删——新效果无逐回合状态
        // 禁抽令：按「玩家 × 全局回合」计数的抽牌闸（自然抽/效果抽同口）
        private static readonly Dictionary<Player, int> _drawTurn = new Dictionary<Player, int>();
        private static readonly Dictionary<Player, int> _drawCounts = new Dictionary<Player, int>();

        /// <summary>卡是否被锁定（不可使用）——出牌限制与 UI 共用查询口。
        /// 读锁定指示物（LockCounter&gt;0）——锁定原子投放，持有者回合末逐层倒数。</summary>
        public static bool IsLockedThisTurn(Card card)
            => card != null && card.GetCounterCount(Attribute.CounterRules.LockCounter) > 0;

        /// <summary>禁抽令：每回合至多 1 张（自然抽/效果抽同口；被拦的抽不发事件、不疲劳）。</summary>
        public static bool TryConsumeDraw(Player player)
        {
            if (player == null) return true;
            int turn = GameCore.Instance?.TurnEngine?.TurnNumber ?? 0;
            if (!_drawTurn.TryGetValue(player, out var t) || t != turn)
            {
                _drawTurn[player] = turn;
                _drawCounts[player] = 0;
            }
            _drawCounts.TryGetValue(player, out var n);
            if (RuleAuraSystem.ScopeHits(NoDrawAura, player) && n >= 1) return false;
            _drawCounts[player] = n + 1;
            return true;
        }

        public static void EnsureRegistered()
        {
            if (!_hooksRegistered)
            {
                _hooksRegistered = true;

                // 牌库顶当手牌（2026-10-29 阶段3b）：牌库作为出牌来源（不限额——牌库顶是流动窗口）
                RuleHooks.RegisterPlaySource(new TopDeckPlaySource());
                // 锁定：经出牌限制钩子接入 PlayCard/PlayCardInResponse（锁定原子投放）
                RuleHooks.RegisterPlayRestriction(new LockedCardRestriction());
                // 禁魔/禁召令（2026-10-29 1b）：出牌类型闸（同批注册——PlayCard/PlayCardInResponse 同门；
                // 禁召 2026-11-07 改版=攻击>己方红地牌数或生命>己方绿地牌数的生物禁放，闸体见 NoCreaturePlayRestriction）
                RuleHooks.RegisterPlayRestriction(new NoSpellPlayRestriction());
                RuleHooks.RegisterPlayRestriction(new NoCreaturePlayRestriction());
                // 语料原生禁令（2026-10-29 阶段2）：低费/高费 两道出牌闸
                //（禁非生物令 2026-10-30 表行删除，闸门同批退役）
                RuleHooks.RegisterPlayRestriction(new NoLowCostPlayRestriction());
                RuleHooks.RegisterPlayRestriction(new NoHighCostPlayRestriction());
                // 纳川：手牌上限 +自己蓝色地牌数（修改链，实时查询；2026-10-30 改版前=固定 15）
                RuleHooks.RegisterHandLimitModifier(new HandLimitModifier());
            }

            var bus = EventManager.Instance;
            if (ReferenceEquals(_subscribedBus, bus)) return;
            _subscribedBus = bus;

            // 三相：己方消耗累计（出牌支付与效果元素费两路发布的 ElementPoolPayEvent 都算）
            bus.Subscribe<ElementPoolPayEvent>(OnElementPaid);
            // 归土复活不经事件订阅——由 GameCore.OnTurnEnded 在指示物倒数后显式调
            //（订阅序相对 GameCore.OnTurnEnded 随局数漂移，先后无保证）
            // 负面光环两钩（毒蚀 DamageEvent 分流/霜蚀 AttackResolvedEvent）已随
            // 2026-11-02 负面仪典族整族退役删除
            // 灵视（2026-10-29 阶段3c 信息轴）：使用已展示手牌时惩罚——锚 CardPlayEvent
            //（使用宣言时点、付费前，卡仍在手牌=ExposedCounter 尚未因换区清除，
            // 恰是「使用已展示的手牌」的判定窗口；离开手牌后不追溯）
            bus.Subscribe<CardPlayEvent>(OnCardPlayedForRevealedPunish);
        }

        // ============ 灵视仪典（2026-10-29 阶段3c 信息轴）：使用已展示的手牌 → 使用者受2伤、其对手回2 ============

        /// <summary>灵视钩（CardPlayEvent，使用宣言时点付费前）：作用范围决定谁被惩罚——
        /// ScopeHits(使用者) 未命中一侧不受罚（缺省 Polarity=-1 落「仅对方」=只罚对手使用已展示手牌；
        /// 选双方则互相惩罚/回血）。伤害走 KeywordRules.ApplyDamage 全管线（可被护盾/坚韧/离散挡），
        /// 回血走 EntityEffectExtensions.Heal 咽喉（禁疗/反疗/丰盈自然参与）。</summary>
        private static void OnCardPlayedForRevealedPunish(CardPlayEvent e)
        {
            if (!(e?.PlayedCard is Card played) || !Attribute.RevealRules.IsExposed(played)) return;
            var user = e.Player;
            if (user == null || user.Opponent == null) return;
            if (!RuleAuraSystem.ScopeHits(RevealedPunishAura, user)) return;

            var carrier = RuleAuraSystem.CarrierOf(RevealedPunishAura);
            EventManager.Instance.Publish(new KeywordAppliedEvent
            {
                Target = user,
                Keyword = RevealedPunishAura,
                Detail = $"灵视光环：{EffectText.Name(user)} 使用已展示的手牌「{EffectText.Name(played)}」→ 受 2 点伤害，其对手回复 2 点生命",
                Source = carrier,
            });
            Attribute.KeywordRules.ApplyDamage(carrier, user, 2, isCombat: false);
            user.Opponent.Heal(2);
        }

        // ============ 反疗改写（2026-10-09 放血仪典 HealInversion + 反疗指示物 DepravityCounter 共用单源） ============

        /// <summary>反疗命中查询（只读）：目标持反疗层（任意有生命单位）或暗牧光环活跃且受疗方一侧
        /// 在范围内。消费方：IsHealMeaningfulAtFullHp（满血豁免单源）与引擎错边豁免快照
        ///（执行前取——改写会消耗反疗层，执行后查不回）。改写本体见 TryRewriteHealAsDamage。</summary>
        public static bool IsHealInverted(Entity target)
        {
            if (target == null || !target.IsAlive) return false;
            // 效果口径读数（2026-10-31 绝缘体裁定）：放血层对绝缘体单位不生效
            if (target.GetEffectiveCounterCount(Attribute.CounterRules.DepravityCounter) > 0)
                return true;
            var side = target is Player p ? p : (target as Card)?.GetController();
            return side != null && RuleAuraSystem.ScopeHits(HealInversion, side);
        }

        /// <summary>满血治疗仍有实得（2026-11-02 跨极性满血豁免）：反疗改写（放血仪典/反疗指示物
        ///——治疗转伤害）或丰盈溢出（满血回复溢出→生命上限+1、当前+1，Heal 咽喉同口径）。
        /// 消费方：TargetFilterSystem.DamagedFilter 与 CostPayability.IsHealChangeable——两极性
        /// 光环任一命中，满血单位即合法治疗目标（治疗恒非白嫖）。同侧并存时 Heal 咽喉反疗优先，
        /// 但本查询只判「治疗会不会有实得」，两支任一为真即真。</summary>
        public static bool IsHealMeaningfulAtFullHp(Entity target)
        {
            if (IsHealInverted(target)) return true;
            var side = target is Player p ? p : (target as Card)?.GetController();
            return side != null && RuleAuraSystem.ScopeHits(HealOverflow, side);
        }

        // 重入闸：改写产生的伤害若再触发治疗（吸血等回环），嵌套治疗不再改写——封死自递归
        private static bool _inHealRewrite;

        /// <summary>反疗改写口（EntityEffectExtensions.Heal 咽喉最前调用）：治疗改写为等量伤害。
        /// ① 反疗指示物（实体级优先，任意有生命单位）：消耗 1 层，伤害光源=施加方（GetCounterSource）；
        /// ② 放血仪典（光环级）：受疗方一侧 ScopeHits 命中，伤害光源=光环载体。
        /// 伤害走 KeywordRules.ApplyDamage 全管线（圣盾/护甲/坚韧/易损/离散伤害帽自然参与）；
        /// 与丰盈溢出同侧时反疗优先（治疗不发生、无溢出）。命中返回 true（调用方短路）。幂等安全：
        /// 反疗层>0 恒改写一次，光环持续期间恒改写（无层可耗）。</summary>
        public static bool TryRewriteHealAsDamage(Entity target, int amount)
        {
            if (_inHealRewrite || target == null || !target.IsAlive || amount <= 0) return false;

            // 效果口径读数（2026-10-31 绝缘体裁定）：放血层对绝缘体单位不改写、不消耗
            if (target.GetEffectiveCounterCount(Attribute.CounterRules.DepravityCounter) > 0)
            {
                var src = target.GetCounterSource(Attribute.CounterRules.DepravityCounter);
                target.RemoveCounters(Attribute.CounterRules.DepravityCounter, 1);
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = target,
                    Keyword = Attribute.CounterRules.DepravityCounter,
                    Detail = $"反疗发作：{EffectText.Name(target)} 受到的治疗改写为 {amount} 点伤害（消耗 1 层）",
                    Source = src,
                });
                _inHealRewrite = true;
                try { target.TakeDamage(amount, src); }
                finally { _inHealRewrite = false; }
                return true;
            }

            var side = target is Player p2 ? p2 : (target as Card)?.GetController();
            if (side != null && RuleAuraSystem.ScopeHits(HealInversion, side))
            {
                var carrier = RuleAuraSystem.CarrierOf(HealInversion);
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = target,
                    Keyword = HealInversion,
                    Detail = $"放血光环：{EffectText.Name(target)} 受到的治疗改写为 {amount} 点伤害",
                    Source = carrier,
                });
                _inHealRewrite = true;
                try { target.TakeDamage(amount, carrier); }
                finally { _inHealRewrite = false; }
                return true;
            }

            return false;
        }

        public static void Reset()
        {
            _spendCounters.Clear();
            _drawTurn.Clear();
            _drawCounts.Clear();
        }

        /// <summary>对局重挂：状态无关替代件（ReplacementEngine.ClearAll 之后由 GameCore.Reset 调）。
        /// 2026-10-04 光环改造：离散（原蚕褪：伤害二值离散）+ 血偿（己方回合角色受伤转对手承担）入列。</summary>
        public static void OnGameReset()
        {
            var engine = GameCore.Instance?.ReplacementEngine;
            if (engine == null) return;
            engine.RegisterReplacementEffect(new DamageCapReplacement(), typeof(DamageEvent));
            engine.RegisterReplacementEffect(new BloodPactDamageRedirectReplacement(), typeof(DamageEvent));
            //（FatigueImmunityReplacement 注册 2026-11-02 随教学三连战改版整删——涌泉疲劳免疫
            //  唯一挂接方=旧 boss 幻卡清算，同批退役）
        }

        // ============ 三相仪典：每消耗 3 点同色纯元素 → 红/蓝/绿各 1（双方各自计数） ============

        private static void OnElementPaid(ElementPoolPayEvent e)
        {
            var core = GameCore.Instance;
            if (core == null || e?.Player == null || e.PaidCost == null) return;
            if (!RuleAuraSystem.ScopeHits(ElementConversion, e.Player)) return;

            if (!_spendCounters.TryGetValue(e.Player, out var perColor))
            {
                perColor = new Dictionary<ManaType, int>();
                _spendCounters[e.Player] = perColor;
            }
            foreach (var kv in e.PaidCost)
            {
                var color = (ManaType)kv.Key;
                if (color != ManaType.Red && color != ManaType.Blue && color != ManaType.Green) continue;

                perColor.TryGetValue(color, out var count);
                count += (int)kv.Value;
                while (count >= 3)
                {
                    count -= 3;
                    GrantTrinity(core, e.Player);
                }
                perColor[color] = count;
            }
        }

        /// <summary>红/蓝/绿各 +1 入**临时钱包**（2026-10-11 现取现用：CreditTempWallet 入账 +
        /// 发 AddManaEvent；三色不受黑白钳约束，回合末随钱包清空；2026-11-21 持有钳：每类型余额
        /// 封顶地牌上限——顶格色实发 0 不发事件）。</summary>
        private static void GrantTrinity(GameCore core, Player player)
        {
            foreach (var color in new[] { ManaType.Red, ManaType.Blue, ManaType.Green })
            {
                int granted = core.ElementPool.CreditTempWallet(player, color, 1);
                if (granted <= 0) continue;
                EventManager.Instance.Publish(new AddManaEvent
                {
                    Player = player,
                    ManaType = color,
                    Amount = granted,
                    Source = RuleAuraSystem.CarrierOf(ElementConversion),
                });
            }
        }

        // ============ 归土仪典（2026-10-30 改版）：回合结束时，从自己墓地复活一张费用不大于
        // 己方绿色地牌数量的生物（旧「每回合一次，墓地视手牌中使用」IPlaySource 配额链整删） ============
        // 触发口=GameCore.OnTurnEnded 组合根显式调（不走事件订阅：订阅序相对 GameCore.OnTurnEnded
        // 随局数漂移，先后无保证），排指示物倒数/延迟死亡之后——同回合末刚入墓的生物可被复活。
        // 固定双方规则：双方各在自己回合末结算一次。候选=墓地生物且运行时费（mode 0）≤己方
        // 绿色地牌数（0 费生物无绿地也可复活——费用不大于含等号）；自动取费用最高者（平局取
        // 墓地序首位——无选择窗口）；入场经容量闸门：满则留在墓地。

        internal static void ReviveAtTurnEnd(Player turnPlayer)
        {
            if (!RuleAuraSystem.ScopeHits(GraveyardPlay, turnPlayer)) return;
            var core = GameCore.Instance;
            var zm = core?.ZoneManager;
            if (zm == null) return;

            // 己方绿色地牌数（元素池内锁色=绿的地牌——同纳川蓝色地牌计数口径）
            int greenLands = core.ElementPool.GetPool(turnPlayer)?.PooledCards
                ?.Count(pc => pc != null && pc.LockedColor == ManaType.Green) ?? 0;

            Card best = null;
            float bestCost = -1f;
            foreach (var c in zm.GetCards(turnPlayer, Zone.Graveyard))
            {
                if (!(c is IHasSupertype ht) || ht.Supertype != Cardtype.Creature) continue;
                var data = (c as CardWrapper)?.GetData();
                if (data == null) continue;
                float cost = CardCostService.GetRuntimeCost(data, 0).Total;
                if (cost > greenLands || cost <= bestCost) continue;
                best = c;
                bestCost = cost;
            }
            if (best == null) return;

            if (!zm.TryMoveToBattlefield(best, turnPlayer, Zone.Graveyard))
                return; // 入场容量满：卡留在墓地（来源即墓地，无移动）
            best.SetController(turnPlayer);
            EventManager.Instance.Publish(new KeywordAppliedEvent
            {
                Target = best,
                Keyword = GraveyardPlay,
                Detail = $"归土光环：{EffectText.Name(turnPlayer)} 回合结束——从墓地复活「{EffectText.Name(best)}」（费用 {bestCost:0.#} ≤ 绿色地牌 {greenLands}）",
                Source = RuleAuraSystem.CarrierOf(GraveyardPlay),
            });
        }

        // ============ 牌库顶当手牌（2026-10-29 阶段3b，蓝12 表行 5d1a7907）：牌库作为出牌来源 ============
        // 受光环影响的一方可将牌库顶的卡当作手牌使用：PlayCard(fromZone: Deck) 经本来源授权放行
        //（不限额——与墓地 1 次/回合相对，牌库顶是流动窗口：打出后顶牌自动换新）；打出后照常
        // 结算/入墓/入场，牌库空则无从打出（UI 不显示虚拟手牌）。虚拟手牌视图=本地局
        // BattleScreen.RefreshFans 末尾一张（不计手牌上限、不可弃/放地、对手不可见）。

        private sealed class TopDeckPlaySource : IPlaySource
        {
            public Zone SourceZone => Zone.Deck;
            public bool CanUse(Player player) => RuleAuraSystem.ScopeHits(TopDeckAsHandAura, player);
            public bool TryBeginUse(Player player) => CanUse(player);
        }

        // ============ 锁定指示物：出牌限制（PlayCard / PlayCardInResponse 同门） ============
        // 读锁定指示物（锁定原子投放；持有者回合末逐层倒数，归零解锁）

        private sealed class LockedCardRestriction : IPlayRestrictionWithReason
        {
            public bool CanPlay(GameCore core, Player player, Card card, Zone fromZone)
                => card == null || card.GetCounterCount(Attribute.CounterRules.LockCounter) == 0;

            public string RejectText => "该卡被锁定指示物锁定——暂不可打出";
        }

        // ============ 禁魔/禁召令（2026-10-29 1b）：出牌类型闸——禁魔=不能施放法术；
        // 禁召 2026-11-07 改版=不能施放攻击大于己方红色地牌数、或生命大于己方绿色地牌数的生物
        //（旧=全禁生物 → 2026-10-31 单阈值=属性>己方灰色地牌数） ============

        private sealed class NoSpellPlayRestriction : IPlayRestrictionWithReason
        {
            public bool CanPlay(GameCore core, Player player, Card card, Zone fromZone)
                => !(RuleAuraSystem.ScopeHits(NoSpellAura, player)
                     && card is CardWrapper w && w.GetData() is CardData d && d.Supertype == Cardtype.Spell);

            public string RejectText => "禁魔令生效——不能打出法术";
        }

        private sealed class NoCreaturePlayRestriction : IPlayRestrictionWithReason
        {
            // 2026-11-07 改版（2026-10-31 旧版=攻击/生命共用灰色地牌单阈值）：攻击>己方红色地牌数
            // 或生命>己方绿色地牌数的生物禁放（印刷值），等于放行（同归土"费用≤绿地数含等号"口径；
            // 双色各 0 时仅剩 0 攻 0 血生物可放）。地牌计数=元素池内 LockedColor 对应色的地牌
            //（同纳川蓝地/归土绿地口径）。
            public bool CanPlay(GameCore core, Player player, Card card, Zone fromZone)
            {
                if (!RuleAuraSystem.ScopeHits(NoCreatureAura, player)) return true;
                if (!(card is CardWrapper w2) || !(w2.GetData() is CardData d2)
                    || d2.Supertype != Cardtype.Creature) return true;
                var lands2 = core?.ElementPool?.GetPool(player)?.PooledCards;
                int redLands = lands2?.Count(pc => pc != null && pc.LockedColor == ManaType.Red) ?? 0;
                int greenLands = lands2?.Count(pc => pc != null && pc.LockedColor == ManaType.Green) ?? 0;
                return (d2.Power ?? 0) <= redLands && (d2.Life ?? 0) <= greenLands;
            }

            public string RejectText => "禁召令生效——攻击大于己方红色地牌数或生命大于己方绿色地牌数的生物不可打出";
        }

        // ============ 语料原生禁令（2026-10-29 阶段2）：低费/高费 两道出牌闸 ============
        // 模式费取 mode 0（多模式卡近似——先按首模式=数据契约最高消耗档判，最严侧；后续要精确再改
        // PlayCard 的 modeIndex 口）。低费=运行时推导费；高费 2026-11-07 改=**代价抵扣前**推导费
        //（GetPrePayloadCost 原始费用口径，见闸体注）。

        private sealed class NoLowCostPlayRestriction : IPlayRestrictionWithReason
        {
            public bool CanPlay(GameCore core, Player player, Card card, Zone fromZone)
            {
                if (!RuleAuraSystem.ScopeHits(NoLowCostAura, player)) return true;
                if (!(card is CardWrapper w) || !(w.GetData() is CardData d)) return true;
                return CardCostService.GetRuntimeCost(d, 0).Total > 3f;
            }

            public string RejectText => "禁低费令生效——费用不高于 3 的牌不可打出";
        }

        private sealed class NoHighCostPlayRestriction : IPlayRestrictionWithReason
        {
            // 2026-11-07 表行文本口径对齐：比对**原始费用**=代价抵扣前的推导费（GetPrePayloadCost
            // 单源——卡层代价行不折算；四色费用增减指示物在 GetCardCost 指示物层才套算，推导费
            // 天然不含——减免指示物压不下卡费来绕闸）。阈值=对手地牌张数（元素池 PooledCards 全为
            // 地牌卡；临时元素落 TempElements 钱包非地牌——天然不计）。恰等于阈值放行（同归土含等号口径）。
            public bool CanPlay(GameCore core, Player player, Card card, Zone fromZone)
            {
                if (!RuleAuraSystem.ScopeHits(NoHighCostAura, player)) return true;
                if (!(card is CardWrapper w) || !(w.GetData() is CardData d)) return true;
                var opp = player?.Opponent;
                int oppLands = opp != null ? (core?.ElementPool?.GetPool(opp)?.PooledCards?.Count ?? 0) : 0;
                CardCostService.GetPrePayloadCost(d, 0, out var original, out _);
                return original.Total <= oppLands;
            }

            public string RejectText => "禁高费令生效——原始费用超过对手地牌数（不含临时元素）的牌不可打出";
        }

        // ============ 纳川仪典（2026-10-30 改版）：手牌上限 + 自己蓝色地牌数（动态实时查询）。
        // 固定双方规则——双方光环各自按各自蓝色地牌数提升（疲劳免疫已随涌泉表行删除退役）。 ============

        private sealed class HandLimitModifier : IHandLimitModifier
        {
            public int Modify(Player player, int currentLimit)
            {
                if (!RuleAuraSystem.ScopeHits(HandLimitNoFatigue, player)) return currentLimit;
                var pool = GameCore.Instance?.ElementPool?.GetPool(player);
                int blueLands = pool?.PooledCards?.Count(pc => pc != null && pc.LockedColor == ManaType.Blue) ?? 0;
                return currentLimit + blueLands;
            }
        }

        // ============ 离散仪典（原蚕褪，2026-10-04 改版）：单次伤害二值离散——
        // 超过 5 改为 5、低于 5 改为 3（恰为 3/5 不动；生物与角色同门） ============

        private sealed class DamageCapReplacement : ReplacementEffectBase
        {
            public const int CapValue = 5;
            public const int FloorValue = 3;

            public DamageCapReplacement() : base(typeof(DamageEvent), "RuleAuraDamageCap") { }

            public override bool CanReplace(IGameEvent e)
                => e is DamageEvent d
                   && d.Amount > 0
                   && d.Amount != CapValue && d.Amount != FloorValue // 恰 3/5 不改写；1/2/4→3、6+→5
                   && (d.Target is Player
                       || (d.Target is Card dc && dc.IsLivingUnit())) // 生物（活体单位）与角色同门
                   && RuleAuraSystem.ScopeHits(DamageCap,
                       d.Target is Player tp ? tp : (d.Target as Card)?.GetController()); // 受击方一侧在范围内

            public override IGameEvent CreateReplacement(IGameEvent originalEvent, Effect sourceEffect)
                => originalEvent is DamageEvent d
                    ? new DamageEvent
                    {
                        Source = d.Source,
                        Target = d.Target,
                        Amount = d.Amount > CapValue ? CapValue : FloorValue,
                    }
                    : null;
        }

        // ============ 血偿仪典：己方回合中，回合方角色受到的伤害改由对手角色承担（2026-10-04 改造） ============
        // 旧语义（自己支付的生命代价改由对手支付——LifeLossHandler 转嫁）已退役；
        // 新语义=DamageEvent 替代件：任意来源伤害（战斗+效果），受伤者=当前回合玩家角色 → 同额改由其对手承担。

        private sealed class BloodPactDamageRedirectReplacement : ReplacementEffectBase
        {
            public BloodPactDamageRedirectReplacement() : base(typeof(DamageEvent), "RuleAuraBloodPactRedirect") { }

            public override bool CanReplace(IGameEvent e)
            {
                if (!RuleAuraSystem.IsActive(BloodPact)) return false;
                if (!(e is DamageEvent d) || d.Amount <= 0) return false;
                // 己方回合判定：受伤者=当前回合玩家的角色（对手回合打我=不转移，回合对称）；
                // 范围化（2026-10-07）：受伤回合方一侧须在生效范围内（缺省双方=旧行为）
                var core = GameCore.Instance;
                return d.Target is Player victim
                       && RuleAuraSystem.ScopeHits(BloodPact, victim)
                       && core?.TurnEngine?.TurnPlayer != null
                       && ReferenceEquals(victim, core.TurnEngine.TurnPlayer);
            }

            public override IGameEvent CreateReplacement(IGameEvent originalEvent, Effect sourceEffect)
                => originalEvent is DamageEvent d && d.Target is Player victim
                    ? new DamageEvent { Source = d.Source, Target = victim.Opponent, Amount = d.Amount }
                    : null;
        }

        //（涌泉仪典疲劳免疫替代件 FatigueImmunityReplacement 2026-11-02 随教学三连战改版整删——
        //  唯一挂接方=旧 boss 幻卡清算 RuleAuraSystem.Activate 直挂，boss 战退役后零引用）
    }
}

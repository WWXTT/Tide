using System;
using System.Collections.Generic;
using CardCore;
using Cysharp.Threading.Tasks;
using GameBoard;
using MonsterRig;
using UnityEngine;

namespace SynergyUI
{
    // ============================================================
    // 回放演出入口（2026-11-11 战斗演出统一重构 S2·方案 §2.2）：
    // ref 版（FxRef 视图空间引用）演出——与 Entity 版（EffectFx/DeathFx，Live 闭包路径）共用
    // 私有原语（EffectTarget 结构/_units/_heroes/串行链/视觉门/浮字/VFX 路由）；
    // 颜色/锚点全部由 BattleFxOp 捕获时解析好的数据携带（Tint/CastX/CastZ/Seat），执行侧不查引擎。
    // S5 本地 Live 切数据指令后，本文件即唯一实现（Entity 版随闭包路径退役）。
    // ============================================================
    public sealed partial class BattleFieldView
    {
        /// <summary>ref 目标解析（镜像 ResolveEffectTarget）：单位=场上 _units[Rid]；角色=立柱 _heroes[Seat]。
        /// 不在视图（未上场/已退场/未建柱）返回 null——调用方静默跳过，绝不报错。</summary>
        private EffectTarget ResolveFxTarget(FxRef r)
        {
            if (r == null) return null;
            if (!r.IsPlayer)
            {
                if (r.Rid == 0 || !_units.TryGetValue(r.Rid, out var uv) || uv.Wrapper == null) return null;
                return new EffectTarget
                {
                    Unit = uv,
                    FloatParent = uv.Wrapper,
                    FloatHeight = uv.StatsHeightY + 0.55f,
                    ImpactAnchor = uv.Wrapper.position + Vector3.up * uv.LookHeight,
                };
            }
            if (r.Seat < 0 || !_heroes.TryGetValue(r.Seat, out var hv) || hv.Root == null) return null;
            return new EffectTarget
            {
                HeroOwner = r.Seat,
                FloatParent = hv.Root,
                FloatHeight = 1.9f,
                ImpactAnchor = hv.Root.position + Vector3.up * 1.1f,
            };
        }

        /// <summary>ref 源锚点（镜像 ResolveEffectSourceAnchor）：场上单位=胸口；否则（施放中法术/
        /// 角色/无源）= Seat 角色立柱。解析失败 null——调用方跳过飞行段直落爆点。</summary>
        private Vector3? ResolveFxSourceAnchor(FxRef r)
        {
            if (r == null) return null;
            if (!r.IsPlayer && r.Rid != 0
                && _units.TryGetValue(r.Rid, out var v) && v.Wrapper != null && !v.Dead)
                return v.Wrapper.position + Vector3.up * v.LookHeight;
            int seat = r.IsPlayer ? r.Seat : -1; // 非场上卡来源=施法者（捕获时 Seat 已留 -1 的走立柱兜底不可能——见 Capture 端 Source 记 Controller seat）
            if (seat < 0) seat = 0; // 数据缺座位（防御）——我方立柱兜底
            return _heroes.TryGetValue(seat, out var hv) && hv.Root != null
                ? hv.Root.position + Vector3.up * 1.1f
                : (Vector3?)null;
        }

        /// <summary>法术位（op.CastX/Z >= 0 时转爆点参照）：法术位起飞+先等扣费粒子到位（同 Entity 版口径）。</summary>
        private (int x, int z)? CastCellOf(BattleFxOp op)
            => op != null && op.CastX >= 0 && op.CastZ >= 0 ? (op.CastX, op.CastZ) : null;

        /// <summary>法术位等待的付费座位（Source.Seat——捕获时 Controller 座位；缺省我方兜底）。</summary>
        private static int CastSeatOf(BattleFxOp op)
            => op?.Source != null && op.Source.Seat >= 0 ? op.Source.Seat : 0;

        /// <summary>目标/来源的「所在点」（单位 = wrapper 位，角色 = 立柱位）：受击定向拿来当来向点。不在视图 = null。</summary>
        private static Vector3? FxPointOf(EffectTarget et)
            => et == null ? (Vector3?)null
               : et.Unit != null && et.Unit.Wrapper != null ? et.Unit.Wrapper.position
               : et.FloatParent != null ? et.FloatParent.position : (Vector3?)null;

        /// <summary>单位受击（2026-12-13 用户定案「按生物相对位置播不同方向的受击」）：给了来向点 = 按攻击者相对受击者的
        /// 方位选受击片段（IUnitAnimator.PlayHitFrom，倒地随即按同一来向选）；没给（范围伤害这类不知道从哪打来的）=
        /// 整池随机。受击判据（退场未开演）由调用方把。</summary>
        private static void PlayUnitHit(UnitVisual u, Vector3? attackFrom)
        {
            if (u?.Anim == null) return;
            if (attackFrom.HasValue) u.Anim.PlayHitFrom(attackFrom.Value);
            else u.Anim.Play(MonsterAction.Hit);
        }

        /// <summary>Cast→弹体→Hit 三节点 VFX 路由（镜像 DamageFxCoreAsync 路由段；false=回落旧链）。</summary>
        private async UniTask<bool> TryRouteCastChainAsync(ManaType mana, Vector3? src, Vector3 dst)
        {
            if (!BattleVfxFx.Enabled || src == null) return false;
            bool used = false;
            try
            {
                used = BattleVfxFx.TryPlayCast(mana, src.Value, 1f);
                if (used) used = await BattleVfxFx.TryPlayProjectileAsync(mana, src.Value, dst, 1f);
                if (used) BattleVfxFx.TryPlayHit(mana, dst, 1f);
            }
            catch (Exception ex) { BattleVfxFx.NoteFailure(ex); used = false; }
            return used;
        }

        /// <summary>效果伤害（ref 版·镜像 PlayEffectDamageAsync）：法术位先等扣费粒子；单位目标入串行链。</summary>
        public async UniTask PlayDamageByRefAsync(BattleFxOp op)
        {
            var et = ResolveFxTarget(op?.Target);
            if (et == null) return;
            BeginVisual();
            try
            {
                if (et.Unit != null)
                    await RunUnitFxAsync(op.Target.Rid, () => DamageRefCoreAsync(et, op));
                else
                    await DamageRefCoreAsync(et, op);
            }
            finally { EndVisual(); }
        }

        private async UniTask DamageRefCoreAsync(EffectTarget et, BattleFxOp op)
        {
            var castCell = CastCellOf(op);
            if (castCell != null) await WaitCastPayArrived(CastSeatOf(op));
            var mana = (op.TintOf ?? ManaType.Gray);
            // 范围伤害（L4-4·2026-11-13 阶段2）：AOE 伤害在目标处播 Area 大件（1.2s），命中链
            //（Cast→弹体→Hit）退为回落——缺条目/并发满自动回旧链，不喧宾夺主。
            if (op.Flag)
            {
                bool area = false;
                if (BattleVfxFx.Enabled)
                {
                    try { area = BattleVfxFx.TryPlayArea(mana, et.ImpactAnchor, 1f); }
                    catch (Exception ex) { BattleVfxFx.NoteFailure(ex); }
                }
                if (area)
                {
                    if (et.Unit != null && !et.Unit.DeathExitStarted)
                        PlayUnitHit(et.Unit, null); // 范围伤害在目标身上炸开，没有单一来向——整池随机
                    else if (et.Unit == null)
                        HeroImpactPulseAsync(et.HeroOwner).Forget();
                    await FloatTextAsync(et.FloatParent, et.FloatHeight, "-" + op.Amount, StatDownColor);
                    return;
                }
            }
            var src = castCell != null
                ? CastingAnchor(castCell.Value.x, castCell.Value.z) + Vector3.up * 0.35f
                : ResolveFxSourceAnchor(op.Source);
            var tint = BattleCastArrival.ManaColor(mana);
            bool used = await TryRouteCastChainAsync(mana, src, et.ImpactAnchor);
            if (!used)
            {
                if (src != null) await BattleEffectFx.PlayOrbAsync(src.Value, et.ImpactAnchor, tint);
                BattleEffectFx.PlayImpact(et.ImpactAnchor, tint);
            }
            if (et.Unit != null && !et.Unit.DeathExitStarted)
                PlayUnitHit(et.Unit, src); // 受击定向：来向点 = 弹体起飞处（法术位 / 来源单位胸口 / 施放者立柱）
            else if (et.Unit == null)
                HeroImpactPulseAsync(et.HeroOwner).Forget();
            await FloatTextAsync(et.FloatParent, et.FloatHeight, "-" + op.Amount, StatDownColor);
        }

        /// <summary>回复（ref 版·镜像 PlayEffectHealAsync）：效果色火花+「+N」浮字（L4-1：
        /// op.Tint 捕获时已解析——Heal 原子带效果基准色，其余来源 null=回落绿）；单位目标入串行链。</summary>
        public async UniTask PlayHealByRefAsync(BattleFxOp op)
        {
            if (op.Amount <= 0) return;
            var et = ResolveFxTarget(op?.Target);
            if (et == null) return;
            BeginVisual();
            try
            {
                if (et.Unit != null) await RunUnitFxAsync(op.Target.Rid, () => HealRefCoreAsync(et, op.Amount, op.TintOf));
                else await HealRefCoreAsync(et, op.Amount, op.TintOf);
            }
            finally { EndVisual(); }
        }

        private async UniTask HealRefCoreAsync(EffectTarget et, int amount, ManaType? tint)
        {
            Vector3 ground = et.Unit != null && et.Unit.Wrapper != null
                ? et.Unit.Wrapper.position
                : et.FloatParent != null ? et.FloatParent.position : et.ImpactAnchor;
            var mana = tint ?? ManaType.Green; // 回复吃效果色（L4-1）；无基准=绿（回复旧行为）
            bool healed = false;
            if (BattleVfxFx.Enabled)
            {
                try { healed = BattleVfxFx.TryPlayHeal(mana, ground + Vector3.up * SparkLift, 1f); }
                catch (Exception ex) { BattleVfxFx.NoteFailure(ex); }
            }
            if (!healed) BattleEffectFx.PlaySpark(ground + Vector3.up * SparkLift, SparkUpColor);
            await FloatTextAsync(et.FloatParent, et.FloatHeight, "+" + amount, StatUpColor);
        }

        /// <summary>效果飞行（ref 版·镜像 PlayEffectFlightAsync——效果无效/不适用，发动照播）。</summary>
        public async UniTask PlayFlightByRefAsync(BattleFxOp op)
        {
            var et = ResolveFxTarget(op?.Target);
            if (et == null) return;
            BeginVisual();
            try
            {
                if (et.Unit != null) await RunUnitFxAsync(op.Target.Rid, () => FlightRefCoreAsync(et, op));
                else await FlightRefCoreAsync(et, op);
            }
            finally { EndVisual(); }
        }

        private async UniTask FlightRefCoreAsync(EffectTarget et, BattleFxOp op)
        {
            var castCell = CastCellOf(op);
            if (castCell != null) await WaitCastPayArrived(CastSeatOf(op));
            var src = castCell != null
                ? CastingAnchor(castCell.Value.x, castCell.Value.z) + Vector3.up * 0.35f
                : ResolveFxSourceAnchor(op.Source);
            var mana = (op.TintOf ?? ManaType.Gray);
            var tint = BattleCastArrival.ManaColor(mana);
            bool routed = false;
            if (BattleVfxFx.Enabled)
            {
                try
                {
                    if (src != null)
                    {
                        routed = await BattleVfxFx.TryPlayProjectileAsync(mana, src.Value, et.ImpactAnchor, 1f);
                        if (routed) BattleVfxFx.TryPlayHit(mana, et.ImpactAnchor, 1f);
                    }
                    else routed = BattleVfxFx.TryPlayHit(mana, et.ImpactAnchor, 1f);
                }
                catch (Exception ex) { BattleVfxFx.NoteFailure(ex); routed = false; }
            }
            if (!routed)
            {
                if (src != null) await BattleEffectFx.PlayOrbAsync(src.Value, et.ImpactAnchor, tint);
                BattleEffectFx.PlayImpact(et.ImpactAnchor, tint);
            }
        }

        /// <summary>效果死亡预持（ref 版·镜像 HoldForEffectDeath——PreOps 段，先于 View 应用）。</summary>
        public void HoldForDeathByRef(uint rid)
        {
            if (rid == 0) return;
            if (!_units.TryGetValue(rid, out var v) || v.Wrapper == null) return;
            if (v.Dead || IsHeld(rid)) return;
            v.Dead = true;
            HoldUnit(rid);
            _effectDeathHeld.Add(rid);
        }

        /// <summary>效果死亡演出（ref 版·镜像 PresentEffectDeathAsync）：消灭族（Destroyed/Smashed）
        /// 飞行体+紫火花；预持接管时碎裂退场。整体入单位串行链。</summary>
        public async UniTask PresentDeathByRefAsync(BattleFxOp op)
        {
            var card = op?.Target;
            if (card == null || card.Rid == 0) return;
            bool destroyFamily = op.Reason == (int)DestroyReason.Destroyed || op.Reason == (int)DestroyReason.Smashed;
            bool heldTaken = _effectDeathHeld.Remove(card.Rid);
            if (!heldTaken && !destroyFamily) return; // 编舞器接管/无预持且非消灭族=零动作
            // 2026-11-13 补位（L3-5）：目标恒解析——非消灭族死因（Combat/Annihilated/LegendaryRule）
            // 此前 et 恒 null=只有碎裂退场、零爆点；现在要拿 ImpactAnchor 补一枚 Death 角色爆点。
            var et = ResolveFxTarget(card);
            bool fly = destroyFamily && et?.Unit?.Wrapper != null;
            var castCell = CastCellOf(op);
            BeginVisual();
            try
            {
                await RunUnitFxAsync(card.Rid, async () =>
                {
                    if (fly)
                    {
                        if (castCell != null)
                            await WaitCastPayArrived(CastSeatOf(op));
                        var src = castCell != null
                            ? CastingAnchor(castCell.Value.x, castCell.Value.z) + Vector3.up * 0.35f
                            : ResolveFxSourceAnchor(op.Source);
                        var mana = op.TintOf ?? ManaType.Gray;
                        var tint = BattleCastArrival.ManaColor(mana);
                        bool areaRouted = false;
                        if (BattleVfxFx.Enabled)
                        {
                            try { areaRouted = BattleVfxFx.TryPlayArea(mana, et.ImpactAnchor, 1f); }
                            catch (Exception ex) { BattleVfxFx.NoteFailure(ex); }
                        }
                        if (!areaRouted)
                        {
                            if (src != null) await BattleEffectFx.PlayOrbAsync(src.Value, et.ImpactAnchor, tint);
                            BattleEffectFx.PlayImpact(et.ImpactAnchor, tint);
                        }
                        BattleEffectFx.PlaySpark(et.Unit.Wrapper.position + Vector3.up * SparkLift, DestroySparkColor, 16000f);
                    }
                    else if (et != null)
                    {
                        // 补位（L3-5·2026-11-13）：非消灭族死因补一记短爆——PixPlays Blast 四色
                        // （此前从未入表）。缺条目/并发满=回落紫 Spark（消灭印记同色，与消灭族尾巴一致）。
                        var mana = op.TintOf ?? ManaType.Gray;
                        bool burst = false;
                        if (BattleVfxFx.Enabled)
                        {
                            try { burst = BattleVfxFx.TryPlayDeath(mana, et.ImpactAnchor, 1f); }
                            catch (Exception ex) { BattleVfxFx.NoteFailure(ex); }
                        }
                        if (!burst)
                            BattleEffectFx.PlaySpark(et.Unit?.Wrapper != null
                                ? et.Unit.Wrapper.position + Vector3.up * SparkLift
                                : et.ImpactAnchor, DestroySparkColor);
                    }
                    if (heldTaken)
                    {
                        if (_units.TryGetValue(card.Rid, out var v) && v.Wrapper != null)
                        {
                            v.DeathExitStarted = true;
                            await PlayDeathExitAsync(card.Rid, v.Owner);
                        }
                        ReleaseUnit(card.Rid);
                    }
                });
            }
            finally { EndVisual(); }
        }

        /// <summary>属性指示物浮字（ref 版·镜像 PlayCounterFloatAsync——白名单同表，非属性族零成本直返）。</summary>
        public async UniTask PlayCounterFloatByRefAsync(BattleFxOp op)
        {
            string label;
            Color color;
            switch (op?.Text)
            {
                case CardCore.Attribute.CounterRules.PowerUpCounter:
                    label = "P +" + op.Amount; color = StatUpColor; break;
                case CardCore.Attribute.CounterRules.PowerDownCounter:
                    label = "P -" + op.Amount; color = StatDownColor; break;
                case CardCore.Attribute.CounterRules.LifeUpCounter:
                    label = "L +" + op.Amount; color = StatUpColor; break;
                case CardCore.Attribute.CounterRules.LifeDownCounter:
                    label = "L -" + op.Amount; color = StatDownColor; break;
                case CardCore.Attribute.CounterRules.PlusOneCounter:
                    label = "+" + op.Amount + "/+" + op.Amount; color = StatUpColor; break;
                case CardCore.Attribute.CounterRules.MinusOneCounter:
                    label = "-" + op.Amount + "/-" + op.Amount; color = StatDownColor; break;
                case CardCore.Attribute.CounterRules.HeroAttackCounter:
                    label = "P +" + op.Amount; color = StatUpColor; break;
                default: return; // 非属性族（毒素/护甲/耐久/系统计数…）——已有指示物 UI，零成本直返
            }
            var et = ResolveFxTarget(op.Target);
            if (et == null) return;
            BeginVisual();
            try { await FloatTextAsync(et.FloatParent, et.FloatHeight, label, color); }
            finally { EndVisual(); }
        }

        // ==== 值浮字统一入口（2026-11-13 战场数值 P2·§4.3）====
        // 与伤害/回复共用 FloatTextAsync/锚点/字号（CreateStatsText 单源），差异三则：
        // · 不占视觉门（装饰层——多指示物不拖 AI 节拍；伤害/回复/疲劳仍占门属战斗节拍）；
        // · 颜色由 op.Polarity 三档（+1 绿/-1 红/0 灰），Text=生产侧拼好的短标签（含符号）；
        // · 同目标并发堆叠（§3.2）：每条起点 +0.28 高度、最多 4 条，超出按 0.18s 间隔排队。
        private static readonly Color ValueNeutralColor = new Color(0.9f, 0.9f, 0.9f); // §3.2 中性 #E6E6E6
        private readonly Dictionary<uint, int> _valueFloatStack = new Dictionary<uint, int>();

        /// <summary>值浮字（ValueFloat op）：标签/极性由 BattleProjector 经 ValueFloatRules 单源拼好。
        /// 不在视图/已退场静默；同单位走 RunUnitFxAsync 串行链（与伤害/回复同链防穿插）。</summary>
        public async UniTask PlayValueFloatByRefAsync(BattleFxOp op)
        {
            if (op == null || string.IsNullOrEmpty(op.Text)) return;
            var et = ResolveFxTarget(op.Target);
            if (et == null) return; // 目标不在视图（未上场/已退场/未建柱）——静默不报错
            Color color = op.Polarity > 0 ? StatUpColor : op.Polarity < 0 ? StatDownColor : ValueNeutralColor;

            // 堆叠：同目标并发计数（角色键=高位标记|Seat，单位键=Rid）
            uint stackKey = op.Target.IsPlayer
                ? 0x80000000u | (uint)Math.Max(0, op.Target.Seat)
                : op.Target.Rid;
            _valueFloatStack.TryGetValue(stackKey, out int depth);
            if (depth >= 4) await UniTask.Delay(180 * (depth - 3)); // 超出 4 条按 0.18s/条排队（§3.2）
            _valueFloatStack[stackKey] = depth + 1;
            float lift = Mathf.Min(depth, 3) * 0.28f;

            async UniTask Core()
            {
                try { await FloatTextAsync(et.FloatParent, et.FloatHeight + lift, op.Text, color); }
                finally
                {
                    if (--_valueFloatStack[stackKey] <= 0) _valueFloatStack.Remove(stackKey);
                }
            }
            if (et.Unit != null) await RunUnitFxAsync(op.Target.Rid, Core); // 同单位串行链
            else await Core();
        }

        /// <summary>赋予爆发粒子（ref 版·CounterBurst/KeywordBurst 共口·镜像 PlayGrantBurstAsync：
        /// 减益=Hit 族/增益=Shield→Heal 族，颜色=捕获 Tint）。</summary>
        public async UniTask PlayGrantBurstByRefAsync(BattleFxOp op)
        {
            var et = ResolveFxTarget(op?.Target);
            if (et == null) return;
            if (et.Unit != null) await RunUnitFxAsync(op.Target.Rid, () => GrantBurstRefCoreAsync(et, op));
            else await GrantBurstRefCoreAsync(et, op);
        }

        private UniTask GrantBurstRefCoreAsync(EffectTarget et, BattleFxOp op)
        {
            var mana = op.TintOf ?? ManaType.Gray;
            Vector3 at = et.ImpactAnchor + Vector3.up * SparkLift;
            bool played = false;
            if (BattleVfxFx.Enabled)
            {
                try
                {
                    // 2026-11-13 补位（L4-5）：正面赋予改走 Shield「罩住」件（红/绿两条配置此前零消费者），
                    // 缺色（蓝/灰）回落 Heal——先有画面，观感后调。
                    played = op.Flag
                        ? BattleVfxFx.TryPlayHit(mana, at, 1f)
                        : (BattleVfxFx.TryPlayShield(mana, at, 1f) || BattleVfxFx.TryPlayHeal(mana, at, 1f));
                }
                catch (Exception ex) { BattleVfxFx.NoteFailure(ex); }
            }
            if (!played) BattleEffectFx.PlaySpark(at, BattleCastArrival.ManaColor(mana));
            return UniTask.CompletedTask;
        }

        /// <summary>诅咒/祝福牌库标记（ref 版·镜像 PlayDeckMarkAsync）：卡堆顶爆发+脉冲（归属座位直连）。</summary>
        public UniTask PlayDeckMarkByRefAsync(int seat, bool blessing)
        {
            if (seat >= 0 && BattleZoneProps.DeckTopWorldPosition(seat, out var top))
            {
                BattleZoneProps.PulseDeck(seat);
                Vector3 at = top + Vector3.up * 0.3f;
                // 2026-11-13 补位（L4-2）：祝福/诅咒不再同灰——祝福走红档暖黄爆（SparkleExplosionYellow），
                // 诅咒维持灰档暗爆（ShadowExplosion）；缺条目回落 Spark（暖绿/暗紫旧色）。
                var color = blessing ? ManaType.Red : ManaType.Gray;
                bool played = false;
                if (BattleVfxFx.Enabled)
                {
                    try
                    {
                        played = blessing ? BattleVfxFx.TryPlayHeal(color, at, 1f) : BattleVfxFx.TryPlayHit(color, at, 1f);
                    }
                    catch (Exception ex) { BattleVfxFx.NoteFailure(ex); }
                }
                if (!played) BattleEffectFx.PlaySpark(at, blessing ? SparkUpColor : DeckMarkCurseColor);
            }
            return UniTask.CompletedTask;
        }

        /// <summary>拼抢结果浮字（ref 版·镜像 PlayClashResolvedAsync）。</summary>
        public async UniTask PlayClashByRefAsync(BattleFxOp op)
        {
            var et = ResolveFxTarget(op?.Target);
            if (et == null) return;
            BeginVisual();
            try
            {
                await RunUnitFxAsync(op.Target.Rid, () => FloatTextAsync(et.FloatParent, et.FloatHeight,
                    $"己方{op.D1}，对方{op.D2}，{(op.Flag ? "成功" : "失败")}",
                    op.Flag ? ClashWinColor : ClashLoseColor, ClashFontSize));
            }
            finally { EndVisual(); }
        }

        /// <summary>运势掷骰浮字（ref 版·镜像 PlayLuckRollAsync）。</summary>
        public async UniTask PlayLuckRollByRefAsync(BattleFxOp op)
        {
            var et = ResolveFxTarget(op?.Target);
            if (et == null) return;
            BeginVisual();
            try
            {
                await RunUnitFxAsync(op.Target.Rid, () => FloatTextAsync(et.FloatParent, et.FloatHeight,
                    $"投掷结果 {op.D1}+{op.D2}，效果{(op.Flag ? "通过" : "不通过")}",
                    op.Flag ? ClashWinColor : ClashLoseColor, LuckRollFontSize));
            }
            finally { EndVisual(); }
        }

        /// <summary>法术扣费粒子（ref 版·镜像 CapturePaid 的 PlayCastPay 段）：实付色粒子自地格汇聚
        /// 至施放者角色格（座位→布局角色格，不查引擎棋盘）。</summary>
        public void PlayCastPayByRef(int seat, Dictionary<int, float> paid)
        {
            if (seat < 0 || paid == null || paid.Count == 0) return;
            var (hx, hz) = BoardLayout.CharacterCell(seat);
            PlayCastPay(seat, paid, hx, hz);
        }

        /// <summary>轻入场（2026-11-13 补位 L2-1）：召唤/复活/衍生物/控制权变更——单位脚下播一枚
        /// Summon 角色汇聚件（PixPlays Aura 四色，此前从未入表）；**不走** BattleCastArrival 的
        /// 2s 消融（模型即显，纯叠加，绝不遮挡入场）。单位不在视图/已退场静默返回；
        /// 缺条目/并发满回落灰色 Spark。一次性件不占视觉门、不占用单位串行链。</summary>
        public void PlaySummonArrivalByRef(uint rid, int seat, Dictionary<int, float> paid)
        {
            if (rid == 0) return;
            if (!_units.TryGetValue(rid, out var v) || v.Wrapper == null || v.Dead) return;
            var mana = BattleCastArrival.DominantManaType(paid);
            Vector3 at = v.Wrapper.position + Vector3.up * SparkLift;
            bool played = false;
            if (BattleVfxFx.Enabled)
            {
                try { played = BattleVfxFx.TryPlaySummon(mana, at, 1f); }
                catch (Exception ex) { BattleVfxFx.NoteFailure(ex); }
            }
            if (!played) BattleEffectFx.PlaySpark(at, BattleCastArrival.ManaColor(mana));
        }

        /// <summary>放地入池短闪（L2-2·2026-11-13 阶段4）：对应元素地格顶面一枚小 Hit 件
        ///（0.8s 一次性自灭——不走 BattleTileFx 候选波：那是选择期状态标志、会被对账 ClearAll 清）。
        /// 缺条目/并发满回落元素色 Spark；未装台静默。</summary>
        public void PlayLandPulseByRef(BattleFxOp op)
        {
            if (op == null || op.Seat < 0 || !BattleBoardGrid.Ready) return;
            var element = op.TintOf ?? ManaType.Any;
            var (x, z) = GameBoard.BoardLayout.LandCellOfElement(op.Seat, element);
            Vector3 at = CastingAnchor(x, z) + Vector3.up * 0.1f;
            bool played = false;
            if (BattleVfxFx.Enabled)
            {
                try { played = BattleVfxFx.TryPlayHit(element == ManaType.Any ? ManaType.Gray : element, at, 0.7f); }
                catch (Exception ex) { BattleVfxFx.NoteFailure(ex); }
            }
            if (!played) BattleEffectFx.PlaySpark(at, BattleTileFx.ElementColorOf((int)element));
        }

        /// <summary>离场微拖尾（L2-2·阶段4）：弃牌/牌库弃置/除外——起点（op 格≥0=战场除外直送；
        /// 否则牌堆顶近似）→ 对应漩涡格心一枚灰 Orb（0.35s 单程短拖尾）。占视觉门；未装台静默。</summary>
        public async UniTask PlayDepartByRefAsync(BattleFxOp op)
        {
            if (op == null || op.Seat < 0 || !BattleBoardGrid.Ready) return;
            var cell = op.Reason == 1 ? BattleZoneProps.ExileCellOf(op.Seat) : BattleZoneProps.GraveCellOf(op.Seat);
            Vector3 dst = CastingAnchor(cell.x, cell.z) + Vector3.up * 0.15f;
            // src/dst 先算再占门（异常须发生在 BeginVisual 之前——编辑器冒烟守卫契约）
            Vector3 src;
            if (op.CastX >= 0 && op.CastZ >= 0) src = CastingAnchor(op.CastX, op.CastZ) + Vector3.up * 0.5f;
            else if (BattleZoneProps.DeckTopWorldPosition(op.Seat, out var top)) src = top;
            else return;
            BeginVisual();
            try { await BattleEffectFx.PlayOrbAsync(src, dst, BattleCastArrival.ManaColor(ManaType.Gray)); }
            finally { EndVisual(); }
        }

        // ======================================== 战斗演出回放（CombatShotPlayer） ========================================

        /// <summary>守卫挡位偏移（镜像 CombatChoreographer.GuardCoverOffset=0.7）：原目标格心向
        /// 攻击侧挪——与被保护者错开身位（L3-1 闪现赴挡落点）。</summary>
        private const float ReplayGuardCoverOffset = 0.7f;

        /// <summary>持握攻击命中后的缓冲下限（毫秒）：弹体飞行吃掉大半节拍时，受击至少露面这么久
        ///（编舞器同值，见 CombatChoreographer.RangedTailFloorMs——改一处须两处一起改）。</summary>
        private const int ReplayRangedTailFloorMs = 140;

        /// <summary>战斗落点（持握攻击弹体的终点与命中件地面点，2026-12-13）：单位 = 场上 wrapper（终点 = 胸口
        /// 注视高，同 ResolveFxTarget 的单位锚）；角色 = 立柱位（终点抬 1.1，同角色锚）。不在视图 = false——
        /// 调用方不回落别处（编舞器的本地实时局用；回放走 ResolveFxTarget 的 EffectTarget）。</summary>
        internal bool TryGetCombatImpactPoint(uint id, bool hero, int owner, out Vector3 ground, out Vector3 anchor)
        {
            ground = anchor = Vector3.zero;
            if (hero)
            {
                if (!_heroes.TryGetValue(owner, out var hv) || hv == null || hv.Root == null) return false;
                ground = hv.Root.position;
                anchor = ground + Vector3.up * 1.1f;
                return true;
            }
            if (!_units.TryGetValue(id, out var v) || v.Wrapper == null) return false;
            ground = v.Wrapper.position;
            anchor = ground + Vector3.up * v.LookHeight;
            return true;
        }

        /// <summary>持握攻击的弹体终点与命中件地面点（回放口径）：目标在视图 = 其命中锚与脚下（角色 = 立柱根）；
        /// 不在视图但剧本带目标格 = 该格格心（终点抬 0.8，同 PlayCombatShotAsync 的 tgtAnchor 回落）；
        /// 都没有 = false——弹体不放，回落定时命中（不回落到别处，免得莫名其妙多挨一发）。</summary>
        private static bool TryGetRangedTarget(EffectTarget et, CombatShot shot, out Vector3 to, out Vector3 ground)
        {
            to = ground = Vector3.zero;
            if (et != null)
            {
                to = et.ImpactAnchor;
                ground = et.Unit != null && et.Unit.Wrapper != null ? et.Unit.Wrapper.position : et.FloatParent.position;
                return true;
            }
            if (shot.TargetX < 0) return false;
            ground = CastingAnchor(shot.TargetX, shot.TargetZ);
            to = ground + Vector3.up * 0.8f;
            return true;
        }

        /// <summary>战斗演出回放（方案 §2.2 CombatShot；2026-11-13 阶段3 精度批）：攻击者飞向目标临格
        ///（sin 半弧）→攻击前扑→目标受击+逐笔伤害浮字（反击笔挂攻击者+受击退让；致死笔加强爆+大字；
        /// 受击按来向选招——主击来自攻击者、反击笔来自原目标，2026-12-13，倒地按同一来向）
        /// →幸存者飞回。持握攻击（弓/法杖，2026-12-09 晚用户定案）的攻击者不飞临、不出招：原地转向目标、
        /// 保持持握站立，攻击内容 = 弹体飞向目标 + 命中件（BattleRangedAttackFx，2026-12-13 接线）——飞到即
        /// 进入逐笔命中，命中节拍 = 飞行时长；打完恢复朝向。守卫闪现赴挡（Blocker+Original 格：现身→挡位→归位）；角色攻击者立柱前扑脉冲
        ///（L3-3）。死亡退场归 Death 指令（PreOps/Ops）。旧剧本缺字段容错（Blocker null/Lethal false/
        /// Original=-1 / AttackerTint=-1 → 退化 v1 行为 / 法杖按秘法弹）。占视觉门。</summary>
        public async UniTask PlayCombatShotAsync(CombatShot shot)
        {
            if (shot?.Attacker == null || shot.Target == null) return;
            var attEt = ResolveFxTarget(shot.Attacker);
            var tgtEt0 = ResolveFxTarget(shot.Target);
            if (tgtEt0 == null && shot.TargetX < 0) return;

            BeginVisual();
            try
            {
                // 守卫闪现赴挡（L3-1）：拦截者瞬移到原目标格向攻击侧偏移的挡位（Aura 现身件），
                // 战后归位。守卫不在视图/旧剧本无载荷=静默跳过（退化为 v1 目标侧演出）。
                Transform guardWrapper = null;
                Vector3 guardHome = Vector3.zero;
                if (shot.Blocker != null && shot.OriginalX >= 0)
                {
                    var guardEt = ResolveFxTarget(shot.Blocker);
                    var guardUnit = guardEt?.Unit;
                    if (guardUnit != null && guardUnit.Wrapper != null && !guardUnit.Dead)
                    {
                        Vector3 attackerPos = attEt?.ImpactAnchor
                            ?? (shot.Attacker.IsPlayer && shot.Attacker.Seat >= 0 && _heroes.TryGetValue(shot.Attacker.Seat, out var ahv) && ahv.Root != null
                                ? ahv.Root.position + Vector3.up * 1.1f
                                : Vector3.zero);
                        Vector3 origAnchor = CastingAnchor(shot.OriginalX, shot.OriginalZ);
                        Vector3 dir = attackerPos - origAnchor;
                        dir.y = 0f;
                        Vector3 cover = dir.sqrMagnitude > 0.01f
                            ? origAnchor + dir.normalized * ReplayGuardCoverOffset
                            : origAnchor;
                        guardWrapper = guardUnit.Wrapper;
                        guardHome = guardWrapper.position;
                        guardWrapper.position = cover;
                        BattleVfxFx.TryPlaySummon(ManaType.Gray, cover + Vector3.up * SparkLift, 1f); // 现身汇聚（缺件静默）
                        Debug.Log($"[PlaybackFx] 守卫闪现赴挡：rid={shot.Blocker.Rid} → ({shot.OriginalX},{shot.OriginalZ}) 偏移 {ReplayGuardCoverOffset}");
                    }
                }
                // 闪现后重解析目标锚（拦截者已在挡位——飞行临格按新位算）
                var tgtEt = ResolveFxTarget(shot.Target);
                Vector3 tgtAnchor = tgtEt?.ImpactAnchor
                    ?? (shot.TargetX >= 0 ? CastingAnchor(shot.TargetX, shot.TargetZ) + Vector3.up * 0.8f : Vector3.zero);

                var attUnit = attEt?.Unit;
                Transform wrapper = attUnit?.Wrapper;
                Vector3 home = wrapper != null ? wrapper.position : Vector3.zero;
                var attAnim = attUnit != null ? attUnit.Anim : null;
                // 持握攻击（弓/法杖，2026-12-09 晚用户定案，同编舞 CombatChoreographer）：不飞临、不出招——原地转向
                // 目标、保持持握站立，攻击内容 = 下面的弹体 + 命中件（BattleRangedAttackFx）。回放是快进演出：转向直接
                // 对准（不做匀速转）
                bool hold = attAnim != null && attAnim.HoldsWhenAttacking;
                bool turned = false;
                bool moved = false;
                if (wrapper != null && tgtEt != null && tgtEt.Unit != null && !hold)
                {
                    // 飞行段：目标格心向攻击侧回撤一格当临格（近似——回放不寻路）
                    Vector3 dir = home - tgtEt.Unit.Wrapper.position;
                    dir.y = 0f;
                    Vector3 dest = dir.sqrMagnitude > 0.01f
                        ? tgtEt.Unit.Wrapper.position + dir.normalized * 1.1f
                        : tgtEt.Unit.Wrapper.position;
                    await ArcMoveAsync(wrapper, home, dest, 0.9f, 13f);
                    moved = true;
                }
                if (hold && wrapper != null)
                {
                    // 模型转向目标：单位目标取其 wrapper 位置，角色目标取命中锚
                    bool unitTarget = tgtEt != null && tgtEt.Unit != null && tgtEt.Unit.Wrapper != null;
                    FaceWrapper(wrapper, unitTarget ? tgtEt.Unit.Wrapper.position : tgtAnchor, attUnit.ModelYaw);
                    turned = true;
                }
                attAnim?.Play(MonsterAction.Attack);
                if (attUnit == null && shot.Attacker.IsPlayer && shot.Attacker.Seat >= 0)
                    HeroImpactPulseAsync(shot.Attacker.Seat).Forget(); // 英雄攻方立柱前扑脉冲（L3-3）
                // 持握攻击（2026-12-13）：弹体从攻击者胸口前飞向目标，飞到即播命中件并进入逐笔命中——命中节拍 =
                // 飞行时长（不出招，没有接触帧可等）。弹药按攻击者主色认（AttackerTint 捕获时写入；旧剧本/联机剧本
                // 缺 = 灰）；弹体放不出来（落点取不到/弹药 None）回落下面的定时命中，缺件回落旧法术弹体。
                // 回放走墙钟（scaledTime=false），与 ArcMoveAsync 同为 realtime 驱动
                int impactMs = ImpactDelayMsOf(attAnim);
                bool ranged = false;
                if (hold && wrapper != null)
                {
                    Vector3 to, ground;
                    if (TryGetRangedTarget(tgtEt, shot, out to, out ground)
                        && _units.TryGetValue(shot.Attacker.Rid, out var shooter) && shooter.Wrapper != null)
                    {
                        BattleRangedAttackFx.Aim(shooter.Wrapper.position + Vector3.up * shooter.LookHeight, to,
                            out var fireFrom, out to);
                        var tint = shot.AttackerTint >= 0 ? (ManaType)shot.AttackerTint : ManaType.Gray;
                        var ammo = BattleRangedAttackFx.AmmoOf(attAnim, tint);
                        bool fired = false;
                        try { fired = await BattleRangedAttackFx.TryFireAsync(ammo, fireFrom, to, false, null); }
                        catch (Exception ex) { BattleVfxFx.NoteFailure(ex); }
                        var color = BattleCastArrival.ManaColor(tint);
                        if (!fired) await BattleEffectFx.PlayOrbAsync(fireFrom, to, color); // 缺件=立即返回直落爆点
                        if (!BattleRangedAttackFx.TryPlayHit(ammo, ground)) BattleEffectFx.PlayImpact(to, color);
                        impactMs = Mathf.RoundToInt(BattleRangedAttackFx.FlightSeconds(ammo, fireFrom, to) * 1000f);
                        ranged = true;
                    }
                }
                if (!ranged)
                    await UniTask.Delay(impactMs); // 攻击起手到命中节拍（驱动自报，同编舞 ImpactDelayMsOf）
                // 逐笔命中：主击挂目标、反击笔挂攻击者（就地浮字+受击拍+退让；致死笔加强爆+大字）
                Vector3 hitFrom = wrapper != null ? wrapper.position : tgtAnchor;
                // 受击定向（2026-12-13）：这一笔的来向点——反击笔（守方打回攻击者）来自原目标，其余来自攻击者
                //（单位 = 当前 wrapper 位：近战已飞到临格；角色 = 立柱位）。致死笔紧跟着的死亡退场按同一来向选倒地片段
                Vector3? attackFrom = FxPointOf(attEt), counterFrom = FxPointOf(tgtEt);
                for (int i = 0; i < shot.Hits.Count; i++)
                {
                    var hit = shot.Hits[i];
                    var hitEt = ResolveFxTarget(hit.Target);
                    if (hitEt == null) continue;
                    if (hitEt.Unit != null && !hitEt.Unit.DeathExitStarted)
                    {
                        PlayUnitHit(hitEt.Unit, hit.IsCounter ? counterFrom : attackFrom);
                        if (hitEt.Unit.Wrapper != null)
                            RecoilAsync(hitEt.Unit.Wrapper, hitFrom).Forget(); // 受击退让（L3-2：反击/溅射第三方同款）
                    }
                    else if (hitEt.Unit == null)
                        HeroImpactPulseAsync(hitEt.HeroOwner).Forget();
                    if (hit.Lethal)
                    {
                        // 致死特写（L3-4）：目标处加强爆（Area 大件 1.2s）+大字浮标
                        bool burst = false;
                        try { burst = BattleVfxFx.TryPlayArea(ManaType.Red, hitEt.ImpactAnchor, 1.3f); }
                        catch (Exception ex) { BattleVfxFx.NoteFailure(ex); }
                        FloatTextAsync(hitEt.FloatParent, hitEt.FloatHeight,
                            (hit.IsCounter ? "↩-" : "-") + hit.Amount, StatDownColor, ClashFontSize).Forget();
                        if (!burst)
                            BattleEffectFx.PlayImpact(hitEt.ImpactAnchor, BattleCastArrival.ManaColor(ManaType.Red));
                    }
                    else
                        FloatTextAsync(hitEt.FloatParent, hitEt.FloatHeight,
                            (hit.IsCounter ? "↩-" : "-") + hit.Amount, StatDownColor).Forget();
                }
                // 命中后缓冲：整拍仍 520ms（同编舞 AttackBeatMs 尾段）；持握攻击弹体飞得久（impactMs 接近或超过
                // 520）时只保底 ReplayRangedTailFloorMs——受击/浮字露面不被下一拍直接盖掉
                await UniTask.Delay(ranged ? Mathf.Max(520 - impactMs, ReplayRangedTailFloorMs) : 520 - impactMs);
                if (turned && wrapper != null) wrapper.rotation = Quaternion.identity; // 原地攻击的收尾：朝向恢复对敌默认（wrapper 恒零）
                if (moved) await ArcMoveAsync(wrapper, wrapper.position, home, 0.7f, 13f);
                if (guardWrapper != null) // 守卫归位（L3-1 尾段：挡完回原格）
                    await ArcMoveAsync(guardWrapper, guardWrapper.position, guardHome, 0.7f, 13f);
            }
            finally { EndVisual(); }
        }

        /// <summary>wrapper 转向目标（只转竖轴；朝向归模型层——期望世界朝向减 ModelYaw，同 CombatChoreographer.Face2D：
        /// 模型烘焙前向 = 本地 +Z）。</summary>
        private static void FaceWrapper(Transform wrapper, Vector3 target, float modelYaw)
        {
            Vector3 dir = target - wrapper.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 1e-4f)
                wrapper.rotation = Quaternion.Euler(0f, Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg - modelYaw, 0f);
        }

        /// <summary>受击退让（L3-2·反击/溅射走位近似）：受击者沿攻击来向快速被推 0.35 格再弹回
        ///（180ms 往返，fire-and-forget 不占节拍）；wrapper 中途销毁自动中止。</summary>
        private static async UniTaskVoid RecoilAsync(Transform t, Vector3 attackFrom)
        {
            if (t == null) return;
            Vector3 home = t.position;
            Vector3 dir = home - attackFrom;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) return;
            Vector3 pushed = home + dir.normalized * 0.35f;
            const float half = 0.09f;
            float t0 = Time.realtimeSinceStartup;
            while (t != null)
            {
                float k = Mathf.Clamp01((Time.realtimeSinceStartup - t0) / (half * 2f));
                // 去程快回程缓：k<0.5 推出、k>=0.5 弹回
                float bend = k < 0.5f ? k * 2f : (1f - k) * 2f;
                t.position = Vector3.Lerp(home, pushed, bend);
                if (k >= 1f) break;
                await UniTask.Yield();
            }
            if (t != null) t.position = home;
        }

        /// <summary>sin 半弧位移（编舞飞行同数学：拔起-掠行-落定；realtime 驱动——不受 Time.timeScale 影响）。</summary>
        private static async UniTask ArcMoveAsync(Transform t, Vector3 from, Vector3 to, float height, float speed)
        {
            if (t == null) return;
            float dist = Vector3.Distance(from, to);
            float dur = dist <= 0.05f ? 0.05f : dist / speed;
            float t0 = Time.realtimeSinceStartup;
            while (t != null)
            {
                float k = Mathf.Clamp01((Time.realtimeSinceStartup - t0) / dur);
                t.position = Vector3.Lerp(from, to, k) + Vector3.up * (height * 4f * k * (1f - k));
                if (k >= 1f) break;
                await UniTask.Yield();
            }
        }
    }
}

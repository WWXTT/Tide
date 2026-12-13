using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using Cysharp.Threading.Tasks;
using GameBoard;
using MonsterRig;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SynergyUI
{
    public sealed partial class BattleFieldView
    {
        // ======================================== 单位 ========================================

        private sealed class UnitVisual
        {
            public Transform Wrapper;
            public GameObject Model;
            public IUnitAnimator Anim;        // 动作驱动（人形=HumanoidUnitAnimator）；占位胶囊、没挂人形控制器的模型为 null
            // 格面三槽读数（2026-10-26 头顶数值迁格定案）：生物=左攻/右血两槽（旧 Attack/Defense
            // 键位）、无生命单位（结界）=中槽耐久（旧 Activate 键位）——三槽钉 tile 平贴格面，
            // 随对账数据格迁移（箭头同口径），死亡隐藏/复活恢复
            public TextMeshPro StatAtk, StatLife, StatMid;
            // AC/FX/DC 头顶能力图标簇（2026-11-23 改版：替格面平贴图标+点击弹出文字钮组两代——
            // 用户定案「图标固定头顶、去掉点击弹出的文字按钮」）：wrapper 子件随单位位移/演出自动
            // 跟随；存在=能力在身才显示（无攻击能力不显）、可用=彩色+外圈高亮+点击面开、不可用=灰。
            // 状态单源：己方=BattleScreen.ReconcileTileButtons 每帧推（主阶段/守卫窗/待发奖励交互
            // 真源），对手=ReconcileUnit 对账推（引擎可用真值）。仅生物建（结界/装备无能力概念）
            public BattleUnitAbilityIcons AbilityIcons;
            public float StatsHeightY = 1.35f; // 头顶锚高（包围盒顶+余量·旧读数位）：浮字基线/图标簇锚用
            public int X, Z;
            public bool Dead;
            public bool DeathExitStarted;    // 碎裂退场已开演（2026-10-20 时序定案：效果伤害受击判据——
                                             // Dead 会被 HoldForEffectDeath 在死亡事件期早锁，链化后伤害
                                             // 演出执行时 Dead 常 true 但碎裂尚未开演=受击照放）
            public int Owner;                 // 归属 0/1（头注视敌我分辨）
            public float ModelYaw;            // 模型层对敌本地偏航（2026-10-15 定案：朝向归模型层；结界=箭头净朝向 180/0）
            public bool IsCreature = true;    // 生物才作注视目标（结界三件模型不参与对视）
            public float LookHeight = 0.6f;   // 注视点高度（包围盒胸口位估算）
            public Func<Vector3?> LookPin;    // 战斗注视钉（编舞器）：非空优先于待机注视
            public int IdleGazeVer;           // 待机注视缓存版本（_gazeVersion 对账递增——版本不符才重扫最近敌人）
            public UnitVisual IdleGazeEnemy;  // 缓存的最近敌方生物（null=无→回落角色立柱）
            public UnitCardPlate CardPlate;   // 脚下卡背指示牌（2026-11-03 横置视觉：竖直=可用/横置=旋90°；仅生物挂载）。
                                              // 钉数据格不随 wrapper 演出位移（2026-12-13）；效果发动浮起期临时随 wrapper（Activate）
            public ActivateFloat Activate;    // 效果发动浮起扩张的在途状态（惰性建——见 BattleFieldView.ActivateFx.cs）

            // —— 头顶数值节拍（2026-10-15 定案：攻击结算同帧改血，展示等命中时刻）——
            // Shown=当前展示值（滚动起点/逐帧推进）；Target=对账目标值（冻结期只缓冲）；
            // StatsVersion=滚动作废令牌（新目标即作废在途滚动，从当前展示值续走）
            public int ShownPower = int.MinValue, ShownLife = int.MinValue;
            public int TargetPower, TargetLife;
            public int ShownArmor = int.MinValue, TargetArmor; // 护甲同步走节拍（2026-10-16：吸收与命中同拍滚动）
            public int? BasePower, BaseLife;
            public int StatsVersion;
            public bool StatsHeld;            // 战斗演出数值冻结：命中节拍释放并滚动落值
            public bool DurabilityOnly;       // 无生命单位（结界，2026-10-16）：只显耐久值（中槽），不显 攻/血 对（侧槽）

            /// <summary>对账写入口：冻结期只更新目标值；否则值变化滚动过渡（0.4s 缓出，逐格推进）。</summary>
            public void SetStatsValues(int power, int life, int armor, int? basePower, int? baseLife)
            {
                TargetPower = power; TargetLife = life; TargetArmor = armor; BasePower = basePower; BaseLife = baseLife;
                if (StatsHeld) return;
                if (ShownPower == int.MinValue) // 首写直落（无滚动起点）
                {
                    ShownPower = power; ShownLife = life; ShownArmor = armor;
                    WriteStats(power, life, armor);
                    return;
                }
                if (power == ShownPower && life == ShownLife && armor == ShownArmor)
                {
                    WriteStats(power, life, armor);
                    return;
                }
                StatsVersion++;
                RollStatsAsync().Forget();
            }

            /// <summary>命中节拍释放：缓冲目标值滚动落地（编舞器调）。</summary>
            public void ReleaseStatsHold()
            {
                if (!StatsHeld) return;
                StatsHeld = false;
                if (TargetPower == ShownPower && TargetLife == ShownLife && TargetArmor == ShownArmor) return;
                StatsVersion++;
                RollStatsAsync().Forget();
            }

            private async UniTaskVoid RollStatsAsync()
            {
                int ver = StatsVersion;
                int fromP = ShownPower, fromL = ShownLife, fromA = ShownArmor;
                const float dur = 0.4f;
                float t0 = Time.realtimeSinceStartup;
                while (Wrapper != null && StatsVersion == ver)
                {
                    float t = Mathf.Clamp01((Time.realtimeSinceStartup - t0) / dur);
                    float e = 1f - (1f - t) * (1f - t); // 缓出：命中落值后减速收尾
                    ShownPower = Mathf.RoundToInt(Mathf.Lerp(fromP, TargetPower, e));
                    ShownLife = Mathf.RoundToInt(Mathf.Lerp(fromL, TargetLife, e));
                    ShownArmor = Mathf.RoundToInt(Mathf.Lerp(fromA, TargetArmor, e));
                    WriteStats(ShownPower, ShownLife, ShownArmor);
                    if (t >= 1f) return;
                    await UniTask.Yield();
                }
            }

            private void WriteStats(int p, int l, int a)
            {
                // 无生命单位（结界）：Life 即耐久层数，写中槽；生物攻/血写左右侧槽（2026-10-26 迁格）
                if (DurabilityOnly)
                {
                    if (StatMid != null) StatMid.text = StatSpan(l, BaseLife) + ArmorSuffix(a);
                }
                else
                {
                    if (StatAtk != null) StatAtk.text = StatSpan(p, BasePower);
                    if (StatLife != null) StatLife.text = StatSpan(l, BaseLife) + ArmorSuffix(a);
                }
            }

            /// <summary>格面读数显隐：死亡碎裂同帧即隐，复活由对账恢复（2026-10-16 口径随迁）。
            /// 隐期间 WriteStats 照常写 text（组件在失活 GO 上仍可写），恢复显示即最新值。
            /// 头顶图标簇随读数同拍灭/显（2026-11-23 改版：复活态由状态推送复原）。</summary>
            public void SetStatsVisible(bool on)
            {
                if (StatAtk != null && StatAtk.gameObject.activeSelf != on) StatAtk.gameObject.SetActive(on);
                if (StatLife != null && StatLife.gameObject.activeSelf != on) StatLife.gameObject.SetActive(on);
                if (StatMid != null && StatMid.gameObject.activeSelf != on) StatMid.gameObject.SetActive(on);
                AbilityIcons?.SetVisible(on);
            }

            /// <summary>数据格迁移：三槽重钉新 tile（演出 hold 只锁 wrapper 位姿——读数与箭头同口径
            /// 不等演出；已在目标 tile=幂等无操作；tile null=跳过待下轮对账）。头顶图标簇挂 wrapper
            /// 随单位走，不钉格（2026-11-23 改版）。</summary>
            public void ReparentStats(Transform tile)
            {
                if (tile == null) return;
                if (StatAtk != null && StatAtk.transform.parent != tile) StatAtk.transform.SetParent(tile, false);
                if (StatLife != null && StatLife.transform.parent != tile) StatLife.transform.SetParent(tile, false);
                if (StatMid != null && StatMid.transform.parent != tile) StatMid.transform.SetParent(tile, false);
            }

            /// <summary>销毁格面读数件（RemoveStale/RetireUnit/Dispose：三槽钉 tile 不随 wrapper 销毁，须自清；
            /// 图标簇挂 wrapper 本应随毁，显式 Destroy 兜字段防 fake-null 误用）。</summary>
            public void DestroyStatLabels()
            {
                if (StatAtk != null) { Object.Destroy(StatAtk.gameObject); StatAtk = null; }
                if (StatLife != null) { Object.Destroy(StatLife.gameObject); StatLife = null; }
                if (StatMid != null) { Object.Destroy(StatMid.gameObject); StatMid = null; }
                if (AbilityIcons != null) { AbilityIcons.Destroy(); AbilityIcons = null; }
            }
        }

        private void ReconcileUnit(BattleCardView card, int owner,
            HashSet<uint> seen, ref int created, ref int moved, ref string lastModel)
        {
            seen.Add(card.RuntimeId);
            if (card.X < 0 || card.Z < 0)
            {
                // 2026-10-21 段零召唤物无视觉取证：视图数据无格=BoardState._cellOf 缺该卡。
                // 埋点输出卡身份/运行区——下一轮复测据此分辨（钉无效/未Resync/满格/链未达）。
                TideLog.Warn($"[BattleField] 单位 {card.Name}#{card.RuntimeId} 未落格 X={card.X}——对账跳过建视觉");
                return;
            }

            UnitVisual v;
            if (!_units.TryGetValue(card.RuntimeId, out v))
            {
                v = CreateUnit(card, owner);
                _units[card.RuntimeId] = v;
                created++;
                lastModel = MonsterModelResolver.LastPolicy;
            }

            // 入场演出（2026-10-15）：载荷消费放对账级幂等——CardZoneChange 刷新可能先于
            // CardPutToBattlefieldEvent（载荷入队）创建单位，创建时一次性消费会永久错过；
            // 逐对账 TryGetValue 命中即启动（未命中=无载荷/已消费，零成本返回）
            TryBeginArrival(card, v.Model);

            if (v.X != card.X || v.Z != card.Z)
            {
                if (!IsHeld(card.RuntimeId))
                {
                    v.Wrapper.position = UnitAnchor(card.X, card.Z);
                    v.X = card.X;
                    v.Z = card.Z;
                    moved++;
                }
                // 演出持有（2026-10-13 战斗编舞）：位姿归编舞器独占——不写位置也不改记账，
                // 释放后对账按差量重新落笔
                // 格面读数钉格不跟 wrapper（箭头同口径）：数据格已迁即重钉，不等演出
                v.ReparentStats(BattleTileFx.TileOf(card.X, card.Z));
                v.CardPlate?.Repin(card.X, card.Z); // 脚下卡背同口径钉数据格（2026-12-13：演出位移不跟，换格即重钉）
            }

            // 朝向架构（2026-10-15 用户定案·二次修订）：模型层持对敌朝向（己方0/对手180）、stats 自
            // billboard、wrapper 恒 identity（横置 24° 侧倾同日退役；2026-11-03 起横置由脚下卡背牌
            // 朝向表达（UnitCardPlate：竖直=可用/横置=旋 90°）；走位/演出期 wrapper 转向=期望世界
            // 朝向−ModelYaw，归编舞器）；hold 中归编舞器
            if (!IsHeld(card.RuntimeId))
            {
                v.Wrapper.rotation = Quaternion.identity;
                if (v.Model != null)
                    v.Model.transform.localRotation = Quaternion.Euler(0f, v.ModelYaw, 0f);
            }

            // 横置视觉（2026-11-03 波语义重定义）：旧「未横置=脚下扩散波常亮」整链退役——
            // 横置状态由卡背牌旋转表达；波改为目标选择期的候选区域专属标志（选择器逐帧回补，
            // 常态对账不再点亮，见 BattleTileFx.SetUnitGlow）
            v.CardPlate?.SetTapped(card.IsTapped);

            // 死亡↔复活（驱动基础态）：死亡翻转只落一次记账（v.Dead 锁存）；
            // 非 hold 的死亡走通用退场演出（生物=倒地——非人形碎裂散落/人形死亡片段——驻留片刻即收，
            // 结界等无 rig 单位整身沉降入板面——2026-10-17 砍掉滚墓+自旋段，退场不再去墓地格）
            if (card.IsDead && !v.Dead)
            {
                v.Dead = true;
                v.CardPlate?.SetVisible(false); // 卡背随死亡收起（复活随 v.Dead 翻转恢复）
                if (!IsHeld(card.RuntimeId))
                    PlayDeathExitAsync(card.RuntimeId, owner).Forget();
                // hold 中：记账已锁存，退场时机归编舞器⑤（数值/体型照常刷新）
            }
            else if (!card.IsDead && v.Dead)
            {
                v.Dead = false;
                v.CardPlate?.SetVisible(true);
                v.SetStatsVisible(true); // 死亡碎裂时隐去的格面读数随复活恢复（2026-10-26 迁格）
                v.Anim?.Revive();
                v.Anim?.Play(MonsterAction.Breath);
            }

            if (card.Runtime != null)
            {
                // 无生命单位（结界/装备，DurabilityOnly 同口径）：生命位喂耐久层数——_life 恒 0，
                // 耐久真源=指示物（2026-10-16 修；持续型结界无层=显 0）
                int statLife = card.Type != Cardtype.Creature
                    ? card.Runtime.Counters?.FirstOrDefault(c => c.Key == CardCore.Attribute.CounterRules.DurabilityCounter)?.Value ?? 0
                    : card.Runtime.Life;
                v.SetStatsValues(card.Runtime.Power, statLife, card.Armor, card.BasePower, card.BaseLife);
            }

            // AC/FX/DC 头顶图标状态（2026-11-23 改版）：**对手单位**=视图层直推引擎可用真值——
            // 存在=能力在身（无攻击能力不显攻击图标）、可用=彩色+外圈高亮、不可用=灰；己方单位不在此
            // 推（BattleScreen.ReconcileTileButtons 每帧推交互级真源——主阶段/守卫窗/待发奖励，双源
            // 会打架）；死亡经 SetStatsVisible(false) 整簇灭（复活由推送复原）
            if (owner == 1 && v.AbilityIcons != null)
                v.AbilityIcons.SetStates(
                    card.AttackAbility, card.CanAttackNow,
                    card.HasUsableActiveEffect, card.HasUsableActiveEffect,
                    card.GuardAbility, card.IsGuarding);
                // 数值节拍（2026-10-15）：不再直写——冻结期缓冲、命中节拍释放、变化滚动过渡
                //（2026-10-26 迁格：节拍数学不变，落笔对象=格面三槽）
        }

        private UnitVisual CreateUnit(BattleCardView card, int owner)
        {
            var wrapper = new GameObject("unit-" + card.RuntimeId % 10000);
            wrapper.transform.SetParent(_root, false);
            wrapper.transform.position = UnitAnchor(card.X, card.Z);
            wrapper.transform.rotation = Quaternion.identity; // 朝向归模型层（2026-10-15）：wrapper 只承载位移/演出旋转

            GameObject model;
            IUnitAnimator anim = null;
            Vector3 baseScale = Vector3.one, basePos = Vector3.zero;

            // 结界（2026-10-14）：专属三件模型（圆锥本体+光环环+六向箭头底座）——不走怪兽模型解析；
            // 箭头/光环环按卡数据对账（圆环=有链接光环效果的结界，箭头=卡面箭头方向的绝对指向）。
            // 2026-12-09 建筑本体：卡的立绘名命中结界建筑库（Assets/Art/SyntyMonsters/Building）→
            // 圆锥换成同名建筑、光环环贴合建筑包围盒（AttachEnchantBuilding）。
            // 2026-12-13 用户定案「结界不再用临时模型」：立绘名未命中（Title/空/生物名/已删建筑）时按卡 ID
            // 稳定哈希取一栋兜底建筑——同一张卡恒同一栋；只有建筑库为空才维持圆锥本体
            if (card.Type == Cardtype.Enchantment)
            {
                var enchantPrefab = BattleEnchantModel.Load();
                if (enchantPrefab != null)
                {
                    model = Object.Instantiate(enchantPrefab, wrapper.transform);
                    model.name = enchantPrefab.name;
                    model.transform.localPosition = Vector3.zero;
                    // 箭头绝对方向（2026-10-15 架构）：wrapper 恒 identity，净朝向全落模型层——
                    // 180/0=结界箭头 10-14 定案时的世界朝向（对手 Opposite 镜像配套）
                    model.transform.localRotation = Quaternion.Euler(0f, owner == 0 ? 180f : 0f, 0f);
                    model.transform.localScale = Vector3.one;
                    var fx = model.GetComponent<BattleEnchantFx>();
                    if (fx != null)
                        fx.Apply((HexDirection)card.ArrowDirs, owner == 1, card.HasAura);
                    string building = AttachEnchantBuilding(model, card.Illustration, card.CardId, fx, out bool byFallback);
                    Debug.Log($"[BattleField] 结界 {card.Name}({card.CardId}) 建筑={(building == null ? "无（建筑库空，圆锥本体）" : building + (byFallback ? "（立绘未命中建筑库，按卡 ID 哈希兜底）" : ""))}"
                              + $"（箭头={(HexDirection)card.ArrowDirs} 光环环={(card.HasAura ? "亮" : "无")}）");
                    var ve = FinishUnit(card, wrapper.transform, model, null, owner);
                    ve.ModelYaw = owner == 0 ? 180f : 0f;
                    return ve;
                }
#if UNITY_EDITOR
                Debug.Log($"[BattleField] 结界 {card.Name}({card.CardId}) prefab 缺失→占位胶囊");
#endif
            }

            var prefab = MonsterModelResolver.Resolve(card.CardId, card.Name, card.Illustration);
            if (prefab != null)
            {
                model = Object.Instantiate(prefab, wrapper.transform);
                model.name = prefab.name; // 去 (Clone)：目录名/日志一致性
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.Euler(0f, FacingYaw(owner), 0f); // 对敌朝向归模型层（2026-10-15）
                model.transform.localScale = Vector3.one; // 运行时不缩放，体型以模型 prefab 为准（旧方块库的模块数分档烘入已随 2026-12-09 换库退役）
                // 驱动分流（2026-12-09）：人形 Animator 带人形 Avatar + 战斗控制器 → 播资源包片段；
                // 其余（未挂控制器的人形等）不挂驱动、原地静态站立（同占位胶囊）——非人形程序动画兜底已于 2026-12-13 退役
                var unitAnimator = model.GetComponent<Animator>();
                bool humanoid = unitAnimator != null && unitAnimator.avatar != null && unitAnimator.avatar.isHuman
                                && unitAnimator.runtimeAnimatorController != null;
                model.SetActive(false); // 驱动的 OnEnable 必须赶在根位姿摆好之后（人形驱动重捕获）
                if (humanoid)
                    anim = model.AddComponent<HumanoidUnitAnimator>();
                model.SetActive(true);  // 此刻按正确根位姿构建
#if UNITY_EDITOR
                Debug.Log($"[BattleField] 单位 {card.Name}({card.CardId}) 模型={MonsterModelResolver.LastPolicy} 驱动={(humanoid ? "人形片段" : "无（模型缺人形 Avatar/战斗控制器，静态站立）")}");
#endif
            }
            else
            {
                // 占位胶囊（模型清单空/加载失败的兜底）——不再静默：点名到卡（2026-10-13）
#if UNITY_EDITOR
                Debug.Log($"[BattleField] 单位 {card.Name}({card.CardId}) 无模型→占位胶囊（清单空或 prefab 加载失败）");
#endif
                model = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                Object.Destroy(model.GetComponent<Collider>());
                model.transform.SetParent(wrapper.transform, false);
                baseScale = new Vector3(0.7f, 0.9f, 0.7f);
                basePos = new Vector3(0f, 0.9f, 0f);
                model.transform.localScale = baseScale;
                model.transform.localPosition = basePos;
                model.GetComponent<Renderer>().material.color = owner == 0 ? P1UnitColor : P2UnitColor;
            }

            // 生物模型不投真影（2026-10-26 用户定案：光追阴影闪烁收口）——RTAS/阴影图双路按
            // shadowCastingMode=Off 自动排除；脚下以 UnitBlobShadow 贴地软圆片代替（结界/
            // 角色柱/卡堆不动，仅生物——占位胶囊同为生物占位一并处理）
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            UnitBlobShadow.Attach(wrapper.transform, card.X, card.Z);

            // 脚下卡背指示牌（2026-11-03 横置视觉改版）：竖直=可用、横置=原地旋 90°——
            // 仅生物（结界走三件模型早退分支，无横置概念不挂）。钉数据格（2026-12-13）：位姿取自
            // 所在地块，不随 wrapper 的出击飞行/守卫赴挡/受击退让/归位走（UnitCardPlate 类注）
            var plate = UnitCardPlate.Attach(wrapper.transform, card.X, card.Z);

            // 头顶数值高度=实际包围盒顶+余量（2026-10-14 体型分档后各模型高低不一，不能再按统一基准估算）
            var uv = FinishUnit(card, wrapper.transform, model, anim, owner);
            uv.ModelYaw = FacingYaw(owner);
            uv.CardPlate = plate;
            return uv;
        }

        /// <summary>结界建筑本体（2026-12-09）：立绘名命中结界建筑库（MonsterRigAssets.LoadBuildingPrefab——
        /// 只认建筑名单）→ 圆锥隐藏、同名建筑 prefab 挂到结界根下；2026-12-13 起未命中（Title/空/生物名/
        /// 已删建筑）不再维持圆锥，改按卡 ID 稳定哈希取一栋兜底建筑（<paramref name="fallbackKey"/>，
        /// MonsterRigAssets.LoadFallbackBuildingPrefab），<paramref name="byFallback"/> 报告是否走了兜底。
        /// 建筑保留库内根变换（统一大小已烘进 BuildingLibraryBuilder 生成的变体：底面中心在原点、高度对齐
        /// 生物库最大的 SM_Chr_Kaiju_02 身高 2.46 米、占地兜底 3.53 米——2026-12-09 用户定案；运行时不缩放
        /// 不挪位），随结界根转 180/0 对敌；渲染器不投真影（同生物 2026-10-26 口径）；光环环按
        /// 建筑包围盒贴合（BattleEnchantFx.FitTo）。返回建筑名，null=建筑库为空或建筑无渲染器（圆锥照旧）。</summary>
        private static string AttachEnchantBuilding(GameObject model, string illustration, string fallbackKey, BattleEnchantFx fx,
            out bool byFallback)
        {
            byFallback = false;
            var prefab = Tide.HotUpdate.MonsterRigAssets.LoadBuildingPrefab(illustration);
            if (prefab == null)
            {
                prefab = Tide.HotUpdate.MonsterRigAssets.LoadFallbackBuildingPrefab(fallbackKey);
                byFallback = prefab != null;
            }
            if (prefab == null) return null;
            var cone = model.transform.Find("cone");
            if (cone != null) cone.gameObject.SetActive(false);
            var building = Object.Instantiate(prefab, model.transform);
            building.name = prefab.name;
            var renderers = building.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                Debug.LogWarning($"[BattleField] 结界建筑 {prefab.name} 无渲染器——维持圆锥");
                Object.Destroy(building);
                if (cone != null) cone.gameObject.SetActive(true);
                return null;
            }
            foreach (var r in renderers)
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            bool has = false;
            var bounds = new Bounds();
            var toLocal = model.transform.worldToLocalMatrix;
            // 包围盒只取激活的渲染器（同 FinishUnit / ModelHeightAbove 口径）：库里停用的不可见面片
            //（如充电站的全息片）不能把环顶高
            foreach (var r in building.GetComponentsInChildren<Renderer>())
            {
                var wb = r.bounds;
                var mn = wb.min;
                var mx = wb.max;
                if (wb.size.sqrMagnitude < 1e-10f || float.IsNaN(mn.x) || float.IsInfinity(mx.y)) continue; // 无网格/退化盒
                for (int i = 0; i < 8; i++)
                {
                    var c = toLocal.MultiplyPoint3x4(new Vector3(
                        (i & 1) == 0 ? mn.x : mx.x, (i & 2) == 0 ? mn.y : mx.y, (i & 4) == 0 ? mn.z : mx.z));
                    if (!has) { bounds = new Bounds(c, Vector3.zero); has = true; }
                    else bounds.Encapsulate(c);
                }
            }
            if (fx != null && has) fx.FitTo(bounds);
            return prefab.name;
        }

        // ---- 出场粒子汇聚（2026-10-15）：CastPlayed 入场的模型隐藏至粒子回调显现 ----

        /// <summary>登记入场演出载荷（BattleScreen 在 CardPutToBattlefieldEvent(CastPlayed) 时组装；
        /// 键=RuntimeId。消费点=CreateUnit（一次性取出；未消费残留随 Dispose 清空）。</summary>
        public void EnqueueArrival(uint runtimeId, int seat, Dictionary<int, float> paid)
            => _arrivals[runtimeId] = (seat, paid);

        /// <summary>有载荷才演出：模型全程可见——世界Y消融（MPB 驱动 Tide/YGOMonster shader 分支）
        /// +地格粒子汇聚，t=1s 消融线沉底=完全显现（v2 定案：不再隐藏 wrapper，头顶数值随出）。
        /// model=入场模型根（拼装预制体亦可——影子内部合并网格）。演出异常兜底立即复位（BattleCastArrival 契约）。</summary>
        private void TryBeginArrival(BattleCardView card, GameObject model)
        {
            if (!_arrivals.TryGetValue(card.RuntimeId, out var payload)) return;
            _arrivals.Remove(card.RuntimeId);
            BattleCastArrival.Play(card.RuntimeId, payload.seat, payload.paid,
                UnitAnchor(card.X, card.Z), model,
                () => { }); // 模型消融自显——回调仅节拍通知（保留契约供外部观察）
        }

        /// <summary>单位装配收尾（结界/生物两路汇流）：格面读数三槽钉数据格 tile（2026-10-26 迁格：
        /// 生物=左攻/右血·结界=中槽耐久，槽位=旧格前三键位）；头顶锚高=实际包围盒顶+余量
        /// （体型分档后各模型高低不一——浮字基线/动作按钮锚仍按头顶口径）；生物挂头注视供应商
        /// （2026-10-15 战场接线：待机=最近敌方生物→对方角色，战斗注视钉优先——见 ResolveGazeOf）。</summary>
        private UnitVisual FinishUnit(BattleCardView card, Transform wrapper, GameObject model,
            IUnitAnimator anim, int owner)
        {
            float textY = 1.35f;
            float lookY = 0.6f;
            var unitRenderers = model.GetComponentsInChildren<Renderer>();
            if (unitRenderers.Length > 0)
            {
                var b = unitRenderers[0].bounds;
                for (int ri = 1; ri < unitRenderers.Length; ri++) b.Encapsulate(unitRenderers[ri].bounds);
                textY = b.max.y - wrapper.transform.position.y + 0.35f;
                lookY = Mathf.Clamp((b.max.y - wrapper.transform.position.y) * 0.55f, 0.3f, 1.6f);
            }

            var v = new UnitVisual
            {
                Wrapper = wrapper,
                Model = model,
                Anim = anim,
                X = card.X,
                Z = card.Z,
                Dead = card.IsDead,
                Owner = owner,
                IsCreature = card.Type != Cardtype.Enchantment,
                DurabilityOnly = card.Type != Cardtype.Creature, // 无生命单位（结界/装备）只显耐久（2026-10-16）
                LookHeight = lookY,
                StatsHeightY = textY,
            };
            CreateStatSlotLabels(card, v);
            // AC/FX/DC 头顶图标簇（2026-11-23 改版）：wrapper 子件随单位位移/演出，锚高=头顶读数位
            // 之上 0.35（浮字基线 StatsHeightY+0.55 之下不撞浮字）；clickable=己方（对手纯状态显示，
            // 碰撞体恒关=点击穿透到格面原路由）。结界（DurabilityOnly）不建——无攻守/发动概念
            if (v.IsCreature)
            {
                v.AbilityIcons = new BattleUnitAbilityIcons();
                v.AbilityIcons.Ensure(wrapper.transform, v.StatsHeightY + 0.35f,
                    card.RuntimeId.ToString(), clickable: owner == 0);
            }
            anim?.SetLookTarget(() => ResolveGazeOf(v)); // 供应商在组件层持有，驱动重建自动重挂
            return v;
        }

        // ---- 格面读数三槽（2026-10-26 头顶数值迁格定案）：槽位=旧格前三键位 ----
        //（BattleHex.prefab 三键子件 2026-10-23 退役时实测局部值：Attack 左(-0.6,0.02,-0.45) /
        //  Defense 右(0.6,0.02,-0.45) / Activate 中(0.003,0.02,-0.657)——生物攻/血占两侧、
        //  结界耐久占中间；中槽对生物暂无第三读数，位子留着（用户口径：三个用完·暂时没啥可显）。
        //  2026-10-30 地块 mesh×1.2 联动：三槽局部值同步 ×1.2，与格面相对位置不变）
        private static readonly Vector3 AtkSlotLocal = new Vector3(-0.72f, 0.02f, -0.54f);
        private static readonly Vector3 LifeSlotLocal = new Vector3(0.72f, 0.02f, -0.54f);
        private static readonly Vector3 MidSlotLocal = new Vector3(0.0036f, 0.02f, -0.7884f);
        // AC/FX/DC 头顶图标簇（2026-11-23 改版）：原格面平贴图标（AcIconLocal 三槽位/CreateFlatTileIcon/
        // sprite 加载口）整链退役——sprite 加载与三态渲染单源迁 BattleUnitAbilityIcons（生物建簇见
        // FinishUnit；角色=SetHeroIconStates 惰性建）。摆位/尺寸（0.34 边长·槽距 0.45）走查后可调

        /// <summary>按单位类型建槽（结界=中槽耐久；生物=左攻右血两槽；tile 缺失/字体
        /// 缺失=空挂，对账照写 null 安全）。</summary>
        private void CreateStatSlotLabels(BattleCardView card, UnitVisual v)
        {
            var tile = BattleTileFx.TileOf(card.X, card.Z);
            if (tile == null) return;
            if (v.DurabilityOnly)
                v.StatMid = CreateFlatStatLabel(tile, "stat-mid", MidSlotLocal);
            else
            {
                v.StatAtk = CreateFlatStatLabel(tile, "stat-atk", AtkSlotLocal);
                v.StatLife = CreateFlatStatLabel(tile, "stat-life", LifeSlotLocal);
            }
        }

        /// <summary>格面平贴读数槽（EnsureFlatCellLabel 同口径：面朝上·读向 +x·可读面朝相机——
        /// 正解=LookRotation(down, forward)；1/TileScale 反缩保原字号；y=0.02 在箭头/图标/计数条之上）。</summary>
        private static TextMeshPro CreateFlatStatLabel(Transform tile, string name, Vector3 local)
        {
            if (!EnsureTmpFont()) return null;
            var go = new GameObject(name);
            go.transform.SetParent(tile, false);
            go.transform.localPosition = local;
            go.transform.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            go.transform.localScale = Vector3.one / BattleBoardGrid.TileScale; // P0 缩格补偿（同地牌计数条）
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.fontSize = 4.2f;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
            tmp.rectTransform.sizeDelta = new Vector2(1.2f, 0.9f);
            return tmp;
        }

        // ======================================== 教学表现层查询口（2026-11-21 遮罩/高亮/暂停计划 §3） ========================================

        /// <summary>按引擎卡取单位视觉体（TutorialTargetResolver 消费）：RuntimeId 直查 _units；
        /// 卡不在场/无视图在役=false（解析器记警告跳过）。wrapper=模型根（bounds 取其下全部 renderer）。</summary>
        public bool TryGetUnitVisual(Card card, out Transform wrapper)
        {
            wrapper = null;
            if (card == null) return false;
            if (_units.TryGetValue(card.RuntimeId, out var uv) && uv != null && uv.Wrapper != null)
            {
                wrapper = uv.Wrapper;
                return true;
            }
            return false;
        }

        /// <summary>按引擎卡取该单位的 3D TMP 读数（攻/血/耐久三槽，§2.1 tmp: 词的目标）：
        /// 死亡隐藏/结界单槽等情形按在位槽返回（空数组=无 TMP，调用方回落宿主包围盒）。</summary>
        public bool TryGetUnitTmpLabels(Card card, out List<TMP_Text> labels)
        {
            labels = null;
            if (card == null) return false;
            if (!_units.TryGetValue(card.RuntimeId, out var uv) || uv == null) return false;
            var list = new List<TMP_Text>(3);
            if (uv.StatAtk != null) list.Add(uv.StatAtk);
            if (uv.StatLife != null) list.Add(uv.StatLife);
            if (uv.StatMid != null) list.Add(uv.StatMid);
            if (list.Count == 0) return false;
            labels = list;
            return true;
        }

        /// <summary>按归属取英雄柱（owner 0=己方 / 1=对方；§2.1 hero/oppHero 词的目标）。</summary>
        public bool TryGetHeroVisual(int owner, out Transform root, out TMP_Text stats)
        {
            root = null;
            stats = null;
            if (owner != 0 && owner != 1) return false;
            if (!_heroes.TryGetValue(owner, out var hv) || hv == null || hv.Root == null) return false;
            root = hv.Root;
            stats = hv.Stats;
            return true;
        }

        // ======================================== 头顶能力图标簇·状态推送口（2026-11-23 改版） ========================================
        // 状态单源分工：己方单位+角色=BattleScreen.ReconcileTileButtons 每帧推（主阶段/守卫窗/待发
        // 奖励——交互级真源）；对手单位=ReconcileUnit 对账推（引擎可用真值）。

        private BattleUnitAbilityIcons _heroIcons; // 角色头顶图标簇（惰性建——柱/读数就位才挂；Map 总根钉世界位）

        /// <summary>己方单位头顶图标状态（存在/可用六位；未建=惰性建挂 wrapper）。死亡单位不推
        ///（SetStatsVisible(false) 已整簇灭——复活后由本口恢复）。</summary>
        public void SetUnitIconStates(uint runtimeId, bool aPresent, bool aLit, bool fPresent, bool fLit, bool dPresent, bool dLit)
        {
            if (!_units.TryGetValue(runtimeId, out var v) || v == null || v.AbilityIcons == null) return;
            if (v.Dead) return;
            v.AbilityIcons.SetStates(aPresent, aLit, fPresent, fLit, dPresent, dLit);
        }

        /// <summary>角色头顶图标状态（BattleScreen 每帧推；柱未建=null 锚时静默待下帧——教学介绍段
        /// 闸建柱前的窗口期）。</summary>
        public void SetHeroIconStates(bool aPresent, bool aLit, bool fPresent, bool fLit, bool dPresent, bool dLit)
        {
            if (_heroIcons == null)
            {
                var anchor = HeroStatsAnchor(0);
                if (anchor == null) return; // 柱未建（教学生命周期闸）——待下帧
                _heroIcons = new BattleUnitAbilityIcons();
                // 锚=角色读数位上 0.35（读数 billboard 位+0.25 锚口径再抬半格）；"hero" 哨兵=点击路由分流角色
                _heroIcons.EnsureWorld(anchor.Value + Vector3.up * 0.35f, "hero", clickable: true);
            }
            _heroIcons.SetStates(aPresent, aLit, fPresent, fLit, dPresent, dLit);
        }

    }
}

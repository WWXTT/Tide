using System;
using System.Collections.Generic;
using CardCore;
using Cysharp.Threading.Tasks;
using MonsterRig;
using Tide.HotUpdate;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SynergyUI
{
    /// <summary>持握攻击（弓/法杖）的弹药种类 = 弹体 + 命中件一对（<see cref="BattleRangedAttackFx"/>）。
    /// 资产在 Assets/Art/SpellActions/：弹体 = Attack_&lt;枚举名&gt;，命中件查 <see cref="BattleRangedAttackFx.HitNameOf"/>。
    /// None = 不是持握武器（拳脚/剑），或攻击者不是人形驱动。</summary>
    public enum RangedAmmo
    {
        None = -1,
        BowFantasy,
        BowMedieval,
        BowPrimitive,
        BowScifi,
        StaffArcane,
        StaffFire,
        StaffFrost,
        StaffLightning,
    }

    /// <summary>
    /// 持握攻击（弓/法杖）的弹体 + 命中播放器（2026-12-13 接线）。口径沿 2026-12-09 晚用户定案：弓/法杖攻击
    /// 不出招——编舞把模型转向目标、保持持握站立（IUnitAnimator.HoldsWhenAttacking），具体攻击内容交给粒子
    /// = 弹体飞向目标 + 命中。这个类只管「弹体怎么飞、命中件怎么放」；谁在什么时候调它、命中之后结算什么，
    /// 归两条攻击链：
    /// · 本地实时局：CombatChoreographer.PerformAsync（攻击与反击各一处）；
    /// · 回放/联机/观战：BattleFieldView.PlaybackFx.PlayCombatShotAsync。
    /// 两条链都是：攻击者出手点放弹体 → 匀速直线飞到目标 → 弹体销毁、目标脚下播命中件 → await 返回即命中
    ///（受击/立柱脉冲/伤害数值落地由调用方接着结算）。所以持握攻击的命中节拍 = 飞行时长，不再用
    /// IUnitAnimator.ImpactLeadSeconds（那是出招片段的接触帧提前量；只在弹体放不出来时当兜底节拍）。
    ///
    /// 资产（Assets/Art/SpellActions/&lt;名&gt;/&lt;名&gt;.prefab，YooAsset ArtRuntime 组按相对路径寻址——同
    /// BattleVfxCatalog 的取件口）：弹体原点 = 视觉中心、本地 +Z = 飞行方向；命中件原点 = 地面点（爆点在约
    /// 1 m 高，播在目标脚下）。按 prefab 原样播放——不走 BattleVfxFx.Tune 的密度调校（那是对「演出档」粒子件
    /// 的性能预算，这批动作件是按成品调好的）；件内无 AudioSource（2026-12-19 核查：SpellActions 各 prefab
    /// 本就不挂音源，Epic Toon FX 粒子包的自带音效也已全部摘除，演出出声只走 AudioService）。
    ///
    /// 降级纪律（同 BattleVfxFx）：缺件/未启用/异常——弹体返回 false、命中件返回 false，由调用方回退
    /// BattleEffectFx 的 MagicOrb + Impact（染攻击者卡费用主色），绝不悬挂演出态、不空引用、不双系统同播。
    /// </summary>
    public static class BattleRangedAttackFx
    {
        /// <summary>总开关：false = 弹体与命中件都返回 false，整段回落 BattleEffectFx 的 MagicOrb + Impact。</summary>
        public static bool Enabled = true;

        // ---- 调参 ----
        /// <summary>箭矢飞行速度（世界米/秒）。棋盘邻格心距约 1.19 米。</summary>
        public const float BowSpeed = 22f;
        /// <summary>法球飞行速度（世界米/秒）：比箭矢慢，同旧法术弹体 MagicOrb 的观感档。</summary>
        public const float StaffSpeed = 12f;
        /// <summary>飞行时长下限/上限（秒）：箭矢。近身不闪帧、远距不拖节拍。</summary>
        public const float BowFlyMin = 0.16f, BowFlyMax = 0.60f;
        /// <summary>飞行时长下限/上限（秒）：法球。</summary>
        public const float StaffFlyMin = 0.25f, StaffFlyMax = 0.70f;
        /// <summary>出手点让位（米）：攻击者胸口沿射击方向前移这么多，弹体不从身体里穿出来。</summary>
        public const float LaunchClearance = 0.45f;
        /// <summary>落点让位（米）：目标胸口沿来向往回退这么多——箭头停在身前，不扎进身体中心。</summary>
        public const float ImpactClearance = 0.30f;
        /// <summary>最短弹道（米）：出手点与落点两个让位加起来不能把整段弹道吃光，近身时按比例缩。</summary>
        public const float MinPath = 0.35f;
        /// <summary>命中件驻留（秒）后销毁：要盖过库内最长的粒子寿命（冰霜命中雪花 2.2 秒）。</summary>
        public const float HitLingerSeconds = 2.8f;

        // ---- 资产名表（下标 = (int)RangedAmmo）----
        private const string AssetFolder = "Assets/Art/SpellActions/";
        private const string AddressFolder = "Art/SpellActions/"; // YooAsset 相对路径地址 = 去 Assets/ 前缀（HotUpdateAssets.Load 同变换）
        private static readonly string[] ProjectileNames =
        {
            "Attack_Bow_Fantasy", "Attack_Bow_Medieval", "Attack_Bow_Primitive", "Attack_Bow_Scifi",
            "Attack_Staff_Arcane", "Attack_Staff_Fire", "Attack_Staff_Frost", "Attack_Staff_Lightning",
        };
        /// <summary>命中件：箭矢按尾迹族配——星光/蓝光尾配火花，白烟/扬尘尾配扬尘；法球与弹体同名加 _Hit。</summary>
        private static readonly string[] HitNames =
        {
            "Attack_Bow_Hit_Spark", "Attack_Bow_Hit_Dust", "Attack_Bow_Hit_Dust", "Attack_Bow_Hit_Spark",
            "Attack_Staff_Arcane_Hit", "Attack_Staff_Fire_Hit", "Attack_Staff_Frost_Hit", "Attack_Staff_Lightning_Hit",
        };

        // ---- 选型规则 ----
        /// <summary>弓手模型 → 箭矢风格点名表（键 = 模型名，区分大小写）。库里六个弓手按所在世界观文件夹配：
        /// CyberTech 三个 = 科幻箭，DarkFantasy 三个 = 奇幻箭。真机拿不到模型的世界观（MonsterRigAssets.WorldOf
        /// 编辑器专有），所以在这里点名；再加弓手模型往这张表加一行，不点名走 <see cref="AmmoOf"/> 的关键词兜底。
        /// 中世纪箭/粗制箭两个风格现在没有弓手用，留给别的世界观的弓手。</summary>
        public static readonly Dictionary<string, RangedAmmo> BowArrowOverrides = new Dictionary<string, RangedAmmo>(StringComparer.Ordinal)
        {
            { "SM_Chr_Hunter_Female_01_SciFiSpace", RangedAmmo.BowScifi }, // CyberTech
            { "SM_Chr_Junker_Female_01", RangedAmmo.BowScifi },            // CyberTech
            { "SM_Chr_Junker_Male_01", RangedAmmo.BowScifi },              // CyberTech
            { "SM_Chr_Hunter_Female_01_DarkFantasy", RangedAmmo.BowFantasy }, // DarkFantasy
            { "SM_Chr_Hunter_Male_01", RangedAmmo.BowFantasy },            // DarkFantasy
            { "SM_Chr_Skeleton_Ranger_01", RangedAmmo.BowFantasy },        // DarkFantasy
        };

        private static readonly GameObject[] _projectiles = new GameObject[ProjectileNames.Length];
        private static readonly GameObject[] _hits = new GameObject[HitNames.Length];
        private static readonly bool[] _tried = new bool[ProjectileNames.Length * 2];
        private static bool _loggedFailure;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() // 域重载关闭防跨 Play 残留（同 BattleVfxFx 口径）
        {
            Array.Clear(_projectiles, 0, _projectiles.Length);
            Array.Clear(_hits, 0, _hits.Length);
            Array.Clear(_tried, 0, _tried.Length);
            _loggedFailure = false;
            Enabled = true;
        }

        /// <summary>按驱动认弹药：人形驱动按武器种类（拳脚/剑 = None）；弓看模型名，法杖看攻击者卡费用主色。
        /// 不是人形驱动（不可能是持握攻击）= None。</summary>
        public static RangedAmmo AmmoOf(IUnitAnimator anim, ManaType tint)
        {
            var human = anim as HumanoidUnitAnimator;
            return human == null ? RangedAmmo.None : AmmoOf(human.Weapon, human.name, tint);
        }

        /// <summary>按武器种类 + 模型名 + 攻击者主色认弹药（选型规则单源，编舞与回放同口径）。
        /// · 弓：先查 <see cref="BowArrowOverrides"/>；没点名的模型名含 scifi / junker = 科幻箭，其余 = 奇幻箭；
        /// · 法杖：红 = 火焰、蓝 = 冰霜、绿 = 闪电、灰（或无主色）= 秘法——「颜色定效果本家」，与法术效果按
        ///   效果基准色/来源卡费用主色路由（BattleVfxFx）同一套四色口径；
        /// · 拳脚/剑 = None。</summary>
        public static RangedAmmo AmmoOf(WeaponKind weapon, string modelName, ManaType tint)
        {
            switch (weapon)
            {
                case WeaponKind.Bow:
                    RangedAmmo forced;
                    if (!string.IsNullOrEmpty(modelName) && BowArrowOverrides.TryGetValue(modelName, out forced)) return forced;
                    string n = (modelName ?? "").ToLowerInvariant();
                    return n.Contains("scifi") || n.Contains("junker") ? RangedAmmo.BowScifi : RangedAmmo.BowFantasy;
                case WeaponKind.Staff:
                    switch (tint)
                    {
                        case ManaType.Red: return RangedAmmo.StaffFire;
                        case ManaType.Blue: return RangedAmmo.StaffFrost;
                        case ManaType.Green: return RangedAmmo.StaffLightning;
                        default: return RangedAmmo.StaffArcane;
                    }
                default:
                    return RangedAmmo.None;
            }
        }

        /// <summary>是不是弓（箭矢档的速度与时长）。</summary>
        public static bool IsBow(RangedAmmo kind) => kind >= RangedAmmo.BowFantasy && kind <= RangedAmmo.BowScifi;

        /// <summary>弹道端点整定：出手点沿射击方向让开身体，落点退到目标身前——两端都不埋在模型里。
        /// chest = 攻击者胸口（BattleFieldView.TryGetUnitLookPoint），targetAnchor = 目标胸口/立柱锚。
        /// 两个让位加起来长过弹道时按比例一起缩（最短弹道 MinPath）。</summary>
        public static void Aim(Vector3 chest, Vector3 targetAnchor, out Vector3 from, out Vector3 to)
        {
            from = chest;
            to = targetAnchor;
            Vector3 dir = targetAnchor - chest;
            float dist = dir.magnitude;
            if (dist < 1e-4f) return;
            dir /= dist;
            float room = LaunchClearance + ImpactClearance;
            float k = dist - MinPath >= room ? 1f : Mathf.Max(0f, dist - MinPath) / room;
            from = chest + dir * (LaunchClearance * k);
            to = targetAnchor - dir * (ImpactClearance * k);
        }

        /// <summary>飞行时长（秒）= 弹道长 ÷ 速度，夹在该弹药的下限与上限之间。编舞与回放都拿它当命中节拍。</summary>
        public static float FlightSeconds(RangedAmmo kind, Vector3 from, Vector3 to)
        {
            float d = Vector3.Distance(from, to);
            return IsBow(kind)
                ? Mathf.Clamp(d / BowSpeed, BowFlyMin, BowFlyMax)
                : Mathf.Clamp(d / StaffSpeed, StaffFlyMin, StaffFlyMax);
        }

        /// <summary>命中件资产名（诊断读数/自检用）。</summary>
        public static string HitNameOf(RangedAmmo kind)
        {
            int i = (int)kind;
            return i >= 0 && i < HitNames.Length ? HitNames[i] : "";
        }

        /// <summary>弹体飞行：在 from 放弹体（+Z 对准 to），匀速直线飞到 to 即销毁并返回 true——调用方到点结算
        /// 命中。箭矢/法球不加速（与法术弹体 MagicOrb 的 easeIn 加速冲不是一个口径）。
        /// scaledTime = true 走 Time.deltaTime（本地实时局：随 Time.timeScale，暂停系统生效）；false 走墙钟
        ///（回放：与 ArcMoveAsync 同为 realtime 驱动）。frozen 非空且返回 true 的帧不计时（编舞的连锁窗口期停帧）。
        /// 拆台/场景卸载（弹体已销）按已播返回 true——调用方照常结算命中，不触发双兜底。
        /// 缺件/未启用/异常返回 false，调用方回退 BattleEffectFx.PlayOrbAsync。</summary>
        public static async UniTask<bool> TryFireAsync(RangedAmmo kind, Vector3 from, Vector3 to, bool scaledTime, Func<bool> frozen)
        {
            if (!Enabled || kind == RangedAmmo.None) return false;
            GameObject go = null;
            try
            {
                var prefab = ProjectileOf(kind);
                if (prefab == null) return false;
                go = Object.Instantiate(prefab);
                go.name = "fx-ranged-" + kind;
                if (BattleStageDirector.MapRoot != null) go.transform.SetParent(BattleStageDirector.MapRoot, true);
                Vector3 dir = to - from;
                go.transform.SetPositionAndRotation(from,
                    dir.sqrMagnitude > 1e-8f ? Quaternion.LookRotation(dir.normalized) : Quaternion.identity);
                Play(go);
                float fly = FlightSeconds(kind, from, to);
#if UNITY_EDITOR
                Debug.Log($"[RangedFx] 弹体 {kind} 起点({from.x:F2},{from.y:F2},{from.z:F2}) → 终点({to.x:F2},{to.y:F2},{to.z:F2}) 飞行 {fly:F2}s");
#endif
                float flown = 0f;
                float last = Time.realtimeSinceStartup;
                while (true)
                {
                    await UniTask.Yield();
                    if (go == null) return true;
                    float now = Time.realtimeSinceStartup;
                    float dt = scaledTime ? Time.deltaTime : now - last;
                    last = now;
                    if (frozen == null || !frozen()) flown += dt;
                    if (flown >= fly) break;
                    go.transform.position = Vector3.Lerp(from, to, flown / fly);
                }
                Object.Destroy(go);
                go = null;
                return true;
            }
            catch (Exception ex)
            {
                LogFailureOnce(ex);
                return false;
            }
            finally
            {
                if (go != null) Object.Destroy(go); // 异常路径不留在途弹体
            }
        }

        /// <summary>命中件：播在 groundPoint（目标脚下地面点，件内爆点自带约 1 m 高），按 HitLingerSeconds 定时
        /// 销毁。缺件/未启用/异常返回 false，调用方回退 BattleEffectFx.PlayImpact。</summary>
        public static bool TryPlayHit(RangedAmmo kind, Vector3 groundPoint)
        {
            if (!Enabled || kind == RangedAmmo.None) return false;
            try
            {
                var prefab = HitOf(kind);
                if (prefab == null) return false;
                var go = Object.Instantiate(prefab);
                go.name = "fx-ranged-hit-" + kind;
                if (BattleStageDirector.MapRoot != null) go.transform.SetParent(BattleStageDirector.MapRoot, true);
                go.transform.SetPositionAndRotation(groundPoint, Quaternion.identity);
                Play(go);
                Object.Destroy(go, HitLingerSeconds);
#if UNITY_EDITOR
                Debug.Log($"[RangedFx] 命中件 {HitNameOf(kind)} @({groundPoint.x:F2},{groundPoint.y:F2},{groundPoint.z:F2})");
#endif
                return true;
            }
            catch (Exception ex)
            {
                LogFailureOnce(ex);
                return false;
            }
        }

        /// <summary>弹体 prefab（惰性取件 + 缓存；取不到缓存空结果、只报一次，恒走降级）。编辑器验证用。</summary>
        public static GameObject ProjectileOf(RangedAmmo kind) => Load(kind, false);

        /// <summary>命中件 prefab（同 <see cref="ProjectileOf"/>）。编辑器验证用。</summary>
        public static GameObject HitOf(RangedAmmo kind) => Load(kind, true);

        private static GameObject Load(RangedAmmo kind, bool hit)
        {
            int i = (int)kind;
            if (i < 0 || (!hit && i >= ProjectileNames.Length) || (hit && i >= HitNames.Length)) return null;
            int slot = hit ? ProjectileNames.Length + i : i;
            if (!_tried[slot])
            {
                _tried[slot] = true;
                string name = hit ? HitNames[i] : ProjectileNames[i];
                GameObject prefab = null;
                try
                {
                    prefab = HotUpdateAssets.Load<GameObject>(AddressFolder + name + "/" + name,
                        AssetFolder + name + "/" + name + ".prefab", false);
                }
                catch (Exception ex)
                {
                    LogFailureOnce(ex);
                }
                if (prefab == null)
                    Debug.LogWarning($"[RangedFx] {AssetFolder}{name}/{name}.prefab 缺失——{(hit ? "命中件" : "弹体")}回落 BattleEffectFx");
                else if (hit) _hits[i] = prefab;
                else _projectiles[i] = prefab;
            }
            return hit ? _hits[i] : _projectiles[i];
        }

        /// <summary>全子层级粒子起播（prefab 都开着 playOnAwake；显式 Play 一遍保证子件齐起）。</summary>
        private static void Play(GameObject go)
        {
            var systems = go.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < systems.Length; i++) systems[i].Play(true);
        }

        private static void LogFailureOnce(Exception ex)
        {
            if (_loggedFailure) return;
            _loggedFailure = true;
            Debug.LogWarning($"[RangedFx] 持握攻击特效异常（后续同类静默返回 false 走降级）：{ex}");
        }
    }
}

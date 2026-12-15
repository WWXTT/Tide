using System;
using System.Collections.Generic;
using UnityEngine;

namespace MonsterRig
{
    /// <summary>武器种类（2026-12-09 用户定案：攻击动作要和武器相符，四种）。认法在
    /// <see cref="HumanoidAnimTuning.KindOf"/>，攻击池在 <see cref="HumanoidAnimTuning.AttackFamilyOf"/>，
    /// 「攻击时持握站立、不播片段」在 <see cref="HumanoidAnimTuning.HoldsWhenAttacking"/>。</summary>
    public enum WeaponKind
    {
        /// <summary>手上没有武器（去了武器的大体形怪物等）：播 Beast 套手脚攻击。</summary>
        Fist,
        /// <summary>剑与一切近战武器（斧、锤、矛、匕首、工具……）：播 Sword 套。</summary>
        Sword,
        /// <summary>弓（挂在左手）：待机是持弓待机；攻击不播片段——原地转向目标、保持持握站立，攻击表现交给粒子
        /// （弹体 + 命中件，2026-12-09 晚用户定案；2026-12-13 由 BattleRangedAttackFx 接上）。</summary>
        Bow,
        /// <summary>法杖（含权杖、魔杖）：不准备专属动作，攻击同弓——原地转向目标、保持持握站立，攻击表现交给粒子
        /// （2026-12-09 晚用户定案；此前「暂借剑套」的过渡口径已废；弹体 + 命中件 2026-12-13 接上）。</summary>
        Staff,
    }

    /// <summary>来向方位（2026-12-13 用户定案「根据生物相对位置播放不同方向的受击动画」，受伤和死亡两类）：
    /// 攻击者相对**受击者自身朝向**在哪一侧——Front=正面（模型本地 +Z）、Back=背后（−Z）、Left=受击者左手侧
    ///（本地 −X）、Right=受击者右手侧（本地 +X）。None=分不出方向（来向点与自身重合/没给来向）→ 整池随机。
    /// 换算在 <see cref="HumanoidAnimTuning.SideOfLocalDir"/>，状态名到方位在 <see cref="HumanoidAnimTuning.BlowSideOf"/>。</summary>
    public enum HitSide
    {
        None = 0,
        Front,
        Back,
        Left,
        Right,
    }

    /// <summary>
    /// 人形片段动画的节拍/幅度参数（编辑器生成工具 HumanoidBattleAnimBuilder 与运行时驱动
    /// <see cref="HumanoidUnitAnimator"/> 共用——改一处两边同时生效）。节拍常量（ImpactLeadSeconds /
    /// AttackMaxSpeed）参与烘焙：改后须重跑生成工具，运行时以状态表里烘进去的值为准。
    /// 大体形怪物名单、巨兽套名（大型生物攻击包）、翅膀/尾巴附属动画的调参也在这个类里（编辑器工具与自检同样读这里）。
    /// 武器种类（拳脚/剑/弓/法杖，2026-12-09 用户定案「攻击动作要和武器相符」）的认法也在这里，是编辑器工具、
    /// 自检、运行时驱动三方共用的单一来源。
    /// </summary>
    public static class HumanoidAnimTuning
    {
        /// <summary>攻击起手到命中（接触帧）的时长（秒）：资源包攻击片段按分段（蓄力段 WindUp + 挥击段 Hit）取
        /// 接触帧，烘「倍速 + 起始偏移」让接触帧恰好在这段时长到达——长前摇只保留末段，不整段快进。
        /// 编舞器按驱动自报的提前量等命中（IUnitAnimator.ImpactLeadSeconds）；改这个值后须重跑
        /// Tools/Synty模型/人形战斗动画/1（倍速/偏移烘在状态与状态表里）。程序前扑另有自己的档（0.18s）。
        /// 持握攻击（弓/法杖）不出招，命中节拍 = 弹体飞行时长（BattleRangedAttackFx，2026-12-13），不读这个常量——
        /// 要调那边的快慢改 BattleRangedAttackFx 的 BowSpeed/StaffSpeed 与时长上下限，不用重跑生成工具。</summary>
        public const float ImpactLeadSeconds = 0.25f;
        /// <summary>攻击片段倍速上限：接触帧再靠后也最多快进到这个倍速，其余前摇直接跳过。</summary>
        public const float AttackMaxSpeed = 2.0f;

        /// <summary>死亡片段的目标实播时长（秒）：更长的片段按比例提速（上限 DeathMaxSpeed）。</summary>
        public const float DeathClipSeconds = 1.1f;
        public const float DeathMaxSpeed = 1.6f;
        /// <summary>死亡片段播完后原地停留（秒）再收走——并入 IUnitAnimator.DeathHoldSeconds。</summary>
        public const float DeathRestAfter = 0.4f;

        /// <summary>待机小动作（fidget）间隔区间（秒）：每个单位独立随机，不与同场单位同步。</summary>
        public const float FidgetMinInterval = 10f;
        public const float FidgetMaxInterval = 22f;

        /// <summary>大型生物攻击包那一套的状态族名（状态名第二段，如 Attack_Beast_SweepL）——大体形怪物的攻击池：
        /// 手/脚攻击（横扫、合击、转身踢、踩地、砸地），片段在 Assets/Art/SyntyMonsters/Animation/Humanoid/Inplace/。
        /// 同一包的防御片段也挂这个族名（Guard_Beast_BlockL / _BlockR，2026-12-13），但防御**不按武器分池**——
        /// 不分套、人人可播（守卫赴挡用，见 <see cref="HumanoidUnitAnimator"/> 类说明）。</summary>
        public const string BeastFamily = "Beast";
        /// <summary>诊断读数里攻击池是巨兽套时跟在攻击数后面的标记（DebugSummary 打它、自检找它，单源）。</summary>
        public const string BeastPoolTag = "(巨兽)";

        // ---- 武器种类（2026-12-09 用户定案：攻击动作要和武器相符，四种 = 拳脚 / 剑 / 弓 / 法杖）----
        // 攻击池按种类分：拳脚 → Beast 套（大型生物攻击包的手/脚攻击）；剑 → Sword 套；
        // 弓与法杖 → 不播攻击片段（2026-12-09 晚用户定案：攻击时原地转向目标、保持持握站立，具体攻击内容交给
        // 粒子效果，不在动画这边处理——见 HoldsWhenAttacking；粒子 = 弹体 + 命中件，由 BattleRangedAttackFx 在编舞/
        // 回放里播，2026-12-13 接线）。
        // 斧/锤/矛/匕首/工具等近战武器都归「剑」这一类。

        /// <summary>弓那一套的状态族名：待机 Idle_Bow_Base_Femn / _Masc（持弓站立，分性别）+ 受击/死亡。
        /// 弓手的待机套固定是它（不看模型名关键词），并且没有待机小动作（小动作都是剑/哥布林套的，起止姿态接不上）。
        /// 攻击状态不在这一套里——弓手攻击不播片段（见 <see cref="HoldsWhenAttacking"/>）。</summary>
        public const string BowFamily = "Bow";
        /// <summary>诊断读数里「攻击时持握站立、不播攻击片段」跟在攻击数（0）后面的标记（弓/法杖）。</summary>
        public const string HoldAttackTag = "(持握站立)";
        /// <summary>模型上手里的武器节点名（右手的近战武器、左手的弓都叫它）：编辑器工具 CreatureLibraryBuilder
        /// 建节点，运行时与编辑器工具都按这个名字找武器、按节点下的网格名认种类。</summary>
        public const string WeaponNodeName = "Weapon";
        /// <summary>网格名含这些词 = 法杖（权杖、魔杖并入）。</summary>
        static readonly string[] StaffWords = { "staff", "sceptre", "scepter", "wand" };

        /// <summary>按网格名认不出种类的模型在这里点名（包里武器网格以角色名命名、名字不带武器类型时用；
        /// 键 = 模型名，区分大小写）。没点名的按 <see cref="KindOf"/> 的规则认。
        /// Fantasy Rivals 包（2026-12-09 入库）的武器网格都叫 SM_Wep_&lt;角色名&gt;_01，看不出类型，拿杖的四个在这里点名；
        /// 同包其余带武器的都是剑类（剑/矛/锤/刀），不用点名。</summary>
        public static readonly Dictionary<string, WeaponKind> WeaponKindOverrides = new Dictionary<string, WeaponKind>(StringComparer.Ordinal)
        {
            { "SM_Chrr_AncientQueen_01", WeaponKind.Staff },   // 安卡杖
            { "SM_Chr_ForestWitch_01", WeaponKind.Staff },     // 短杖
            { "SM_Chr_ForestGuardian_01", WeaponKind.Staff },  // 树枝法杖
            { "SM_Chr_Medusa_01", WeaponKind.Staff },          // 蛇缠杖
        };

        /// <summary>按武器网格名认种类：没有武器 = 拳脚；名字带 bow = 弓；带 staff/sceptre/wand = 法杖；其余（剑、斧、
        /// 锤、矛、匕首、工具……）都是剑。多个武器节点时弓优先、其次法杖。<see cref="WeaponKindOverrides"/> 里点过名的模型以表为准。</summary>
        public static WeaponKind KindOf(string modelName, IList<string> weaponMeshNames)
        {
            WeaponKind forced;
            if (!string.IsNullOrEmpty(modelName) && WeaponKindOverrides.TryGetValue(modelName, out forced)) return forced;
            bool any = false, bow = false, staff = false;
            if (weaponMeshNames != null)
            {
                foreach (var raw in weaponMeshNames)
                {
                    if (string.IsNullOrEmpty(raw)) continue;
                    any = true;
                    string n = raw.ToLowerInvariant();
                    if (n.Contains("bow")) bow = true;
                    foreach (var w in StaffWords) if (n.Contains(w)) staff = true;
                }
            }
            if (!any) return WeaponKind.Fist;
            if (bow) return WeaponKind.Bow;
            if (staff) return WeaponKind.Staff;
            return WeaponKind.Sword;
        }

        /// <summary>这个种类播哪一套攻击（状态名第二段）。弓与法杖返回 null——攻击不播片段
        /// （<see cref="HoldsWhenAttacking"/>）。</summary>
        public static string AttackFamilyOf(WeaponKind kind)
        {
            switch (kind)
            {
                case WeaponKind.Fist: return BeastFamily;
                case WeaponKind.Sword: return "Sword";
                default: return null; // 弓 / 法杖：持握站立，不播攻击片段
            }
        }

        /// <summary>攻击时是否「持握站立」：弓与法杖 = true（2026-12-09 晚用户定案——法杖不准备专属动作，攻击时复用
        /// 持握动作站立；弓与法杖都由编舞把模型转向目标，具体攻击内容交给粒子效果，不在动画这边处理）。
        /// true 的单位：驱动器收到攻击不播片段、不前扑，保持待机那个持握站姿（IUnitAnimator.HoldsWhenAttacking）；
        /// 编舞与回放据此不飞临目标、原地转向，转向后放弹体（BattleRangedAttackFx：箭矢/法球飞向目标 + 命中件），
        /// 命中节拍 = 飞行时长——2026-12-13 起不再用 ImpactLeadSeconds 当命中提前量（弹体放不出来时才兜底用它）。</summary>
        public static bool HoldsWhenAttacking(WeaponKind kind) => kind == WeaponKind.Bow || kind == WeaponKind.Staff;

        /// <summary>读数用的中文名。</summary>
        public static string KindLabel(WeaponKind kind)
        {
            switch (kind)
            {
                case WeaponKind.Fist: return "拳脚";
                case WeaponKind.Bow: return "弓";
                case WeaponKind.Staff: return "法杖";
                default: return "剑";
            }
        }

        // ---- 定向受击 / 倒地（2026-12-13 用户定案：按攻击者相对受击者的方位播不同方向的受击，受伤和死亡两类）----
        // 口径：来向 = 攻击者相对受击者自身朝向的方位，四向（前/后/受击者左/受击者右，每向 90°）。受击按来向选片段；
        // 倒地按「最后一击」的来向选片段（挨击时记下，DeathBlowMemorySeconds 内倒地才用；隔太久或没挨过击=整池随机）。
        // 方位从哪来：状态名的 Variant 末位字母 B/F/L/R（生成工具 HumanoidBattleAnimBuilder 的命名约定）。**字母的含义按包分**，
        // 下面是 2026-12-13 在库内真人形模型上逐帧采样头/胸/髋位移量出来的（坐标：+Z 正面、+X 受击者右手侧）：
        // · 剑包受击 A_Hit_{B|F|L|R}_{React|Stagger}_Sword：字母 = **身体被击退的方向**，不是来向——ReactB 头胸向后仰
        //   （正面挨打）、ReactF 前扑（背后挨打）、ReactL 倒向左手侧（右手侧挨打）。所以来向 = 字母的反方向；
        // · 弓包受击（{部位}_{B|F|L|R}_React）：字母 = 来向——Head_B 前扑（背后挨打）、Head_F 后仰、Head_L 倒向右手侧；
        // · 死亡（剑包 A_Death_{B|F|L|R}、弓包 Death_{部位}_{B|F|L|R}）：字母 = 来向——B 背后挨打（先前冲、再仰倒）、
        //   F 正面挨打（向前扑倒）、L/R 左/右挨打往对侧倒。
        // 两个包的受击字母含义相反，只看字母选招必有一包是反的——改这里的规则前先重采样（自检 ⑩ 会按片段实测复核）。

        /// <summary>最后一击的来向记忆时长（秒）：挨击后这么久之内倒地，死亡片段按这一击的来向选；超过=隔太久了，
        /// 不是这一击打死的，整池随机。战斗击杀=命中后 0.1–1.2s 内倒地，法术致死=受击后下一演出步倒地，都落在这个窗口里。</summary>
        public const float DeathBlowMemorySeconds = 3f;

        /// <summary>来向点相对受击者的方向（**模型本地空间**）→ 四向方位。模型本地 +Z 是正面、+X 是受击者右手侧
        ///（库内人形模型都是这个朝向：左手在 −X）。水平分量为零（来向点与自身重合）= None。</summary>
        public static HitSide SideOfLocalDir(Vector3 localDir)
        {
            var d = new Vector3(localDir.x, 0f, localDir.z);
            if (d.sqrMagnitude < 1e-8f) return HitSide.None;
            float deg = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg; // 0=正前，+90=右手侧，±180=背后，−90=左手侧
            if (deg < 0f) deg += 360f;
            if (deg < 45f || deg >= 315f) return HitSide.Front;
            if (deg < 135f) return HitSide.Right;
            if (deg < 225f) return HitSide.Back;
            return HitSide.Left;
        }

        /// <summary>反方向：前↔后、左↔右。</summary>
        public static HitSide Opposite(HitSide side)
        {
            switch (side)
            {
                case HitSide.Front: return HitSide.Back;
                case HitSide.Back: return HitSide.Front;
                case HitSide.Left: return HitSide.Right;
                case HitSide.Right: return HitSide.Left;
                default: return HitSide.None;
            }
        }

        /// <summary>方位的中文名（读数用）。</summary>
        public static string SideLabel(HitSide side)
        {
            switch (side)
            {
                case HitSide.Front: return "正面";
                case HitSide.Back: return "背后";
                case HitSide.Left: return "左手侧";
                case HitSide.Right: return "右手侧";
                default: return "无方向";
            }
        }

        /// <summary>状态名 → 这一招是「哪一侧挨打」的（受击/死亡状态才有方向，其余=None）。读的是 Variant 末位字母
        ///（状态名 = {Kind}_{Family}_{Variant}[_Femn|_Masc]），含义按上面的实测口径：剑包受击取反，其余照字母。
        /// 末位不是 B/F/L/R 的状态（以后加的不带方向的受击/死亡）= None，留在整池里当随机兜底。</summary>
        public static HitSide BlowSideOf(string stateName)
        {
            if (string.IsNullOrEmpty(stateName)) return HitSide.None;
            bool hit = stateName.StartsWith("Hit_", StringComparison.Ordinal);
            bool death = stateName.StartsWith("Death_", StringComparison.Ordinal);
            if (!hit && !death) return HitSide.None;
            string[] parts = stateName.Split('_'); // [Kind, Family, Variant, (Style)]
            if (parts.Length < 3 || parts[2].Length == 0) return HitSide.None;
            HitSide letter;
            switch (char.ToUpperInvariant(parts[2][parts[2].Length - 1]))
            {
                case 'F': letter = HitSide.Front; break;
                case 'B': letter = HitSide.Back; break;
                case 'L': letter = HitSide.Left; break;
                case 'R': letter = HitSide.Right; break;
                default: return HitSide.None;
            }
            return hit && parts[1] == "Sword" ? Opposite(letter) : letter; // 剑包受击：字母是击退方向，来向取反
        }

        /// <summary>大体形怪物名单（2026-12-09 用户定案：去武器、攻击换成非剑类）。按肩宽聚类取的：肩宽约为
        /// 常人 1.7 倍的宽体 + 同族的 Kaiju_03；Fantasy Rivals 包里 9 个 BigRig 骨架的怪物（肩宽 0.652m = 常人
        /// 0.382m 的 1.71 倍，2026-12-09 入库时并入）——同骨架的 BR_Dwarf、BR_Slayer 是人形角色，照常拿武器。
        /// 名单现在只给编辑器工具用——生物模型工具去武器、自检对账；运行时的攻击池不看名单，看模型手上有没有武器
        /// （去完武器 = 拳脚，见 <see cref="KindOf"/>）。
        /// 增删只动这张表（编辑器工具在 CreatureLibraryBuilder，重跑菜单 7）。</summary>
        public static readonly string[] BigMonsterNames =
        {
            "SM_Chr_Kaiju_01", "SM_Chr_Kaiju_02", "SM_Chr_Kaiju_03", "SM_Chr_Kaiju_04",
            "SM_Chr_Behemoth_01", "SM_Chr_Colossus_01", "SM_Chr_Gargoyle_01", "SM_Chr_Demon_01_DarkFantasy",
            "SM_Chr_BR_BigAlien_01", "SM_Chr_BR_BigAlien_02", "SM_Chr_BR_War_Robot_01",
            "SM_Chr_BR_BarbarianGiant_01", "SM_Chr_BR_BigOrk_01", "SM_Chr_BR_ElementalGolem_01", "SM_Chr_BR_FortGolem_01",
            "SM_Chr_BR_MechanicalGolem_01", "SM_Chr_BR_MutantGuy_01", "SM_Chr_BR_PigButcher_01", "SM_Chr_BR_RedDemon_01",
            "SM_Chr_BR_Troll_01",
        };

        public static bool IsBigMonster(string modelName)
            => !string.IsNullOrEmpty(modelName) && Array.IndexOf(BigMonsterNames, modelName) >= 0;

        // ---- 附属程序动画（翅膀/尾巴，AppendageSway；2026-12-09 用户定案：自动运行、不参与动作变换）----
        /// <summary>尾巴尾尖的合计摆角（度，各节叠加起来的尾尖偏转）：摊到各节，越靠尾端幅度越大。</summary>
        public const float TailTipSwingDeg = 16f;
        /// <summary>尾巴俯仰幅度占左右摆幅的比例。</summary>
        public const float TailPitchShare = 0.35f;
        /// <summary>尾巴相邻两节的相位延迟（弧度）：摆动沿链向尾端传。</summary>
        public const float TailSegDelayRad = 0.7f;
        /// <summary>尾巴摆动谐波次数（周期 = RigMotionTuning.BasePeriod ÷ 次数 = 4 秒）。</summary>
        public const int TailHarmonic = 3;
        /// <summary>翅膀开合幅度（度，绕模型前轴）。</summary>
        public const float WingFlapDeg = 10f;
        /// <summary>翅膀开合谐波次数（周期 3 秒）。</summary>
        public const int WingHarmonic = 4;
        /// <summary>停摆（倒地）后回到 rest 姿态的收敛时间（秒）；暂停是原地冻结，不用它。</summary>
        public const float AppendageSettleSeconds = 0.4f;

        /// <summary>攻击状态烘焙参数：返回倍速与起始偏移（片段归一化时间）。contact=接触帧在片段内的秒数
        /// （蓄力段末 + 挥击段的一半，HumanoidBattleAnimBuilder.ContactHitShare）。</summary>
        public static void AttackTiming(float contact, float clipLength, out float speed, out float cycleOffset)
        {
            speed = Mathf.Clamp(contact / ImpactLeadSeconds, 1f, AttackMaxSpeed);
            // 节拍内实播的片段时长；接触帧比它靠后则从接触帧前这段时长处起播
            float leadClip = ImpactLeadSeconds * speed;
            cycleOffset = clipLength > 0f ? Mathf.Clamp01((contact - leadClip) / clipLength) : 0f;
        }

        /// <summary>死亡状态倍速：片段实播时长压到 DeathClipSeconds 附近。</summary>
        public static float DeathSpeed(float clipLength)
            => clipLength > 0f ? Mathf.Clamp(clipLength / DeathClipSeconds, 1f, DeathMaxSpeed) : 1f;
    }

    /// <summary>
    /// 人形单位动作驱动（2026-12-09，用户定案：人形用资源包动画控制器、同义动作多备几组；非人形程序动画
    /// 兜底 MonsterRigAnimator 已于 2026-12-13 退役——归档「我的程序动画.unitypackage」后从工程移除）：
    /// Animator 播人形控制器（BattleHumanoid.controller，
    /// 由编辑器工具 HumanoidBattleAnimBuilder 用 Synty ANIMATION 包片段生成、烘在人形 prefab 的
    /// Animator 上）里的状态，实现 <see cref="IUnitAnimator"/>。
    ///
    /// 状态清单来自 <see cref="HumanoidAnimTable"/>（控制器旁同批生成的状态表；运行时读不到
    /// AnimatorController），状态名 = {Kind}_{Family}_{Variant}[_Femn|_Masc]，全部靠约定：
    /// · Kind（前缀）：Idle（循环待机）/ Fidget（一次性待机小动作，随机间隔插入）/ Attack（一次性，接触帧落在
    ///   编舞器命中节拍）/ Guard（一次性防御：抬手格挡→保持→收手，2026-12-13 守卫赴挡用——赴挡即起，命中落在
    ///   保持段里、由受击片段打断，没人打断则播完回待机）/ Hit（一次性；按来向分前/后/左/右，2026-12-13 定向受击
    ///   <see cref="PlayHitFrom"/>）/ Death（一次性，播完定格；同分四向，按最后一击的来向选片段）/ Walk（循环）；
    /// · Family（套 = 姿态族）：待机与小动作的起止姿态绑在同一套上（剑待机姿 / 哥布林蹲姿相差 80°+），
    ///   单位按模型名认一套待机（<see cref="InferIdleFamily"/>），小动作只播这一套的；
    ///   攻击按武器分池（见下）；防御/受击/死亡/走跑不分套；
    /// · 性别后缀 _Femn / _Masc：分性别片段只分给对应性别的模型（<see cref="InferStyle"/>）。
    ///
    /// 武器与攻击池（2026-12-09 用户定案「攻击动作要和武器相符」）：就绪时按模型手上的武器节点认种类
    /// （<see cref="HumanoidAnimTuning.KindOf"/>，四种 = 拳脚/剑/弓/法杖，读数 <see cref="Weapon"/>）——
    /// 拳脚只播 Beast 套（大型生物攻击包的手/脚攻击），剑播剑套；弓与法杖**攻击不播片段**（2026-12-09 晚用户定案：
    /// 攻击时复用持握动作站立，编舞把模型转向目标，具体攻击内容交给粒子效果，不在动画这边处理——粒子 =
    /// BattleRangedAttackFx 的弹体 + 命中件，2026-12-13 在编舞/回放接上；见
    /// <see cref="HoldsWhenAttacking"/>）；弓手的待机换成持弓待机、没有待机小动作。表里缺对应那组攻击时兜底放开
    /// 全部攻击（宁可错招，不能不攻击）。
    ///
    /// 防御（2026-12-13 用户定案「守卫赴挡改播防御动画」）：Guard_* 是大型生物攻击包的防御片段（左手/右手单臂
    /// 格挡两段，不分套、不分武器，人人可播）。编舞器在守卫飞抵挡位后播它（CombatChoreographer.GuardCoverMoveAsync），
    /// 原速整段播：起手 0.6s 抬手 → 保持到 2.7s → 收手；守卫先到起防、攻击者至少晚 0.65s 到达后再接命中提前量
    ///（人形攻击者约 1.15s），命中落在保持段里，由受击片段打断；没人打断（演出中止等）就播完自己回待机（3.6s）。
    ///
    /// 根运动：片段全是原地版（applyRootMotion 关），只有攻击前扑沿用程序动画的根反应
    /// （<see cref="RootIdleModule"/>，关掉根浮动）；召唤现身与复活**不做动作**（2026-12-09 用户定案：这两个在
    /// 战场上有完整的粒子演出）；头注视在 Animator 求值之后叠加（LateUpdate）。
    ///
    /// 附属程序动画（<see cref="AppendageSway"/>，2026-12-09 用户定案）：带翅膀/尾巴的模型，翅膀开合与尾巴摆动
    /// 自动运行、不参与动作变换——片段只驱动 Avatar 映射的人形骨骼，碰不到这些部件。
    /// </summary>
    [AddComponentMenu("Tide/Humanoid Unit Animator")]
    public class HumanoidUnitAnimator : MonoBehaviour, IUnitAnimator
    {
        const float AttackFade = 0.08f;   // 攻击起手过渡（秒）——节拍内要完成蓄力末段，过渡要短
        const float GuardFade = 0.1f;    // 防御起手过渡（秒）：赴挡瞬间从待机接格挡——片段自带 0.6s 抬手，过渡只管接上
        const float HitFade = 0.06f;
        const float DeathFade = 0.15f;
        const float IdleFade = 0.25f;
        const float FidgetFade = 0.3f;

        /// <summary>模型名含这些词的认蹲姿待机套（哥布林包）——怪物体型；其余模型用剑包站立待机。
        /// 改口径只动这张表（小写子串匹配）。2026-12-09 用户定案 Tengu 是人类：已从表里去掉，走站立套。</summary>
        public static readonly string[] MonsterIdleKeywords =
        {
            "alien", "cat", "kitten", "chick", "fairy", "behemoth", "colossus", "kaiju", "demon", "gargoyle",
            "plague", "werewolf", "ghoul", "yokai", "skeleton", "undead", "wraith", "corpse", "charred",
        };

        /// <summary>状态表里的一个状态（EnsureReady 从 <see cref="HumanoidAnimTable"/> 读出缓存，按前缀分组）。</summary>
        public sealed class ClipState
        {
            public int Hash;
            public string Name;
            public string Family;   // 套（姿态族）
            public float Length;      // 片段原长
            public float Speed;       // 状态倍速
            public float CycleOffset; // 起始偏移（归一化）
            public bool Loop;
            public string Style;      // "" / Femn / Masc
            /// <summary>受击/死亡状态的来向（2026-12-13 定向受击/倒地，<see cref="HumanoidAnimTuning.BlowSideOf"/>）；
            /// 其余动作与不分方向的片段 = None。</summary>
            public HitSide Side;
            /// <summary>全长实播时长（秒）= 片段秒 ÷ 倍速——FixedTime 起播偏移实参（状态秒）的换算基。</summary>
            public float PlayLength => Length > 0f ? Length / Speed : 0f;
            /// <summary>起始偏移之后的实播时长（秒）。</summary>
            public float RealLength => Length > 0f ? Length * (1f - CycleOffset) / Speed : 0f;
            public override string ToString() => Name + " (" + RealLength.ToString("F2") + "s)";
        }

        [Tooltip("分性别片段归属：Femn / Masc。留空按模型名推断（含 Female 等为 Femn）。")]
        [SerializeField] private string _style = "";

        static int s_seq = Environment.TickCount & 0x7fffffff;

        Animator _animator;
        RootIdleModule _root;
        BoneRef _rootRef;
        System.Random _rng; // EnsureReady 里按「模型名哈希 × 实例序号」播种（Mono 构造期不碰 Unity API）
        readonly List<ClipState> _idle = new List<ClipState>();
        readonly List<ClipState> _fidget = new List<ClipState>();   // 只收本单位待机那套的
        readonly List<ClipState> _attack = new List<ClipState>();
        readonly List<ClipState> _guard = new List<ClipState>();      // 防御（2026-12-13 守卫赴挡）：不分套、不分性别、不分武器
        readonly List<ClipState> _hit = new List<ClipState>();      // 不分性别 + 本单位性别
        readonly List<ClipState> _death = new List<ClipState>();
        readonly List<ClipState> _walk = new List<ClipState>();
        readonly Dictionary<int, ClipState> _byHash = new Dictionary<int, ClipState>(); // 状态哈希 → 状态（读回当前状态名用）

        ClipState _baseIdle, _curDeath, _oneShot;
        MonsterAction _base = MonsterAction.Breath;
        bool _paused, _fallen, _ready;
        bool _tapped; // 横置：停随机待机小动作（fidget），只留基础呼吸待机；SetTapped 推入
        int _lastAttack = -1, _lastGuard = -1, _lastHit = -1, _lastDeath = -1;
        float _nextFidget;
        HitSide _blowSide;  // 最后一击的来向（PlayHitFrom 记下；紧接着的倒地按它选片段，用过/过期/复活即清）
        float _blowTime;    // 最后一击的时刻（Time.time）——判断倒地时这一击还作不作数
        readonly List<int> _sideIdx = new List<int>(); // PickSide 按来向筛出的下标（复用，不逐击分配）

        Func<Vector3?> _lookTarget;
        Transform _head, _neck;
        float _lookYaw, _lookPitch;
        bool _lookEngaged;

        /// <summary>翅膀/尾巴的附属程序动画（没有这类部件 = null）。自动运行、不参与动作变换。</summary>
        AppendageSway _appendage;
        float _appT;      // 附属动画自己的时钟（暂停不走；编辑模式验证也靠它推进，不读 Time.time）
        float _appPhase;  // 每个单位随机相位（同场不同步）

        /// <summary>当前生效动作：暂停 &gt; 倒地 &gt; 基础态。</summary>
        public MonsterAction CurrentAction
            => _paused ? MonsterAction.Pause
            : (_fallen ? MonsterAction.FallDown : _base);

        /// <summary>死亡退场驻留时长：死亡片段实播时长 + DeathRestAfter；没有死亡状态回落兜底常量 RigMotionTuning.DeathRestSeconds。</summary>
        public float DeathHoldSeconds
            => _curDeath != null ? _curDeath.RealLength + HumanoidAnimTuning.DeathRestAfter
                                 : RigMotionTuning.DeathRestSeconds;

        /// <summary>攻击起手到命中的提前量：取状态表烘进去的那份（片段倍速/偏移就是按它算的，保证对得上拍）；
        /// 表缺失/未就绪回落当前常量。持握攻击（弓/法杖）不出招，命中节拍 = 弹体飞行时长（BattleRangedAttackFx），
        /// 这个值只作弹体放不出来时的兜底节拍。</summary>
        public float ImpactLeadSeconds
            => _ready && HumanoidAnimTable.ImpactLead > 0f ? HumanoidAnimTable.ImpactLead : HumanoidAnimTuning.ImpactLeadSeconds;

        public Animator Animator => _animator;
        /// <summary>最近一次进入的状态名（日志/验证读数）。</summary>
        public string CurrentStateName { get; private set; } = "";
        public bool Fallen => _fallen;
        public string Style => _style;
        /// <summary>本单位认的待机套（Sword / Gbl / Bow…），诊断读数。</summary>
        public string IdleFamily { get; private set; } = "";
        /// <summary>就绪时按模型手上的武器认出的种类（2026-12-09 用户定案：攻击动作要和武器相符），诊断读数。</summary>
        public WeaponKind Weapon { get; private set; } = WeaponKind.Sword;
        /// <summary>武器种类的中文名 + 认它用的网格名，诊断读数。</summary>
        public string WeaponLabel { get; private set; } = "";
        /// <summary>攻击时持握站立、不播攻击片段（弓/法杖，2026-12-09 晚用户定案；口径单源
        /// <see cref="HumanoidAnimTuning.HoldsWhenAttacking"/>）。编舞与回放据此让攻击者原地转向目标、不飞临、
        /// 转向后放弹体（BattleRangedAttackFx）。</summary>
        public bool HoldsWhenAttacking => HumanoidAnimTuning.HoldsWhenAttacking(Weapon);
        /// <summary>翅膀/尾巴附属动画的读数（没有这类部件返回"无"）。</summary>
        public string AppendageSummary => _appendage != null ? _appendage.Describe() : "无";
        /// <summary>翅膀/尾巴附属动画本体（验证器读各节姿态用；没有这类部件 = null）。</summary>
        public AppendageSway Appendage => _appendage;

        void OnEnable()
        {
            EnsureReady();
            if (!_ready) return;
            _animator.speed = 1f;
            _paused = false;
            // 起播待机：随机相位，同场单位不同步（Play 的偏移实参对循环片段=归一化相位）
            if (_baseIdle != null)
            {
                _animator.Play(_baseIdle.Hash, 0, (float)_rng.NextDouble());
                CurrentStateName = _baseIdle.Name;
            }
            ScheduleFidget(); // 重新启用也重排小动作
        }

        void OnDisable()
        {
            // 附属动画是直接写骨骼的：驱动停用/销毁时写回 rest，别把模型留在摆到一半的姿态
            if (_appendage != null) _appendage.ApplyRest();
        }

        void LateUpdate() => Step(Time.deltaTime);

        /// <summary>每帧推进（LateUpdate 调用；编辑器验证先 Animator.Update 再调本口）。</summary>
        public void Step(float dt)
        {
            if (!_ready) return;
            if (_oneShot != null && OneShotFinished())
            {
                _oneShot = null;
                if (!_fallen && !IsCurrent(_baseIdle)) Enter(_baseIdle, IdleFade, IdlePhase(_baseIdle)); // 攻击/受击/小动作播完回待机
            }
            if (!_paused && !_fallen && !_tapped && _oneShot == null && _base == MonsterAction.Breath
                && _fidget.Count > 0 && Time.time >= _nextFidget)
            {
                _oneShot = _fidget[_rng.Next(_fidget.Count)];
                if (_oneShot != null) Enter(_oneShot, FidgetFade, OffsetArg(_oneShot));
                ScheduleFidget();
            }
            if (_root != null) _root.Tick(Time.time, dt);
            UpdateLook(dt);
            if (_appendage != null)
            {
                // 自动运行、不参与动作变换：攻击/受击/走跑期间照常摆。两个例外：暂停 = 原地冻结（整身都停，
                // 恢复时从原处接着摆，不跳）；倒地 = 向 rest 收敛（死了的怪物尾巴翅膀不该还在动）
                if (_fallen) _appendage.Tick(_appT + _appPhase, dt, false);
                else if (!_paused) { _appT += dt; _appendage.Tick(_appT + _appPhase, dt, true); }
            }
        }

        /// <summary>按动作类别播放（语义见 <see cref="MonsterAction"/>；重复的 Breath/Walk 不重启循环）。
        /// 受击这里不分方向（整池随机）——要按攻击者相对位置选受击片段用 <see cref="PlayHitFrom"/>；倒地按最近一击的
        /// 来向选死亡片段（<see cref="HumanoidAnimTuning.DeathBlowMemorySeconds"/> 内挨过击才算，否则整池随机）。
        /// 防御（<see cref="MonsterAction.Guard"/>，2026-12-13 守卫赴挡）：从片头起播一段防御片段（不与上一段相同），
        /// 打断正播着的小动作/攻击/受击——赴挡必须立刻起手；受击会反过来打断它，没人打断则播完回待机。</summary>
        public void Play(MonsterAction action)
        {
            EnsureReady();
            if (!_ready) return;
            switch (action)
            {
                case MonsterAction.Breath:
                    if (_fallen) return; // 倒地中：复活归 Revive()
                    _paused = false; _animator.speed = 1f; _base = MonsterAction.Breath;
                    bool reentered = false;
                    if (_oneShot != null && _fidget.Contains(_oneShot))
                    {
                        _oneShot = null;                              // 待机小动作被打断：立刻回待机
                        Enter(_baseIdle, IdleFade, IdlePhase(_baseIdle));
                        reentered = true;
                    }
                    else if (_oneShot == null && !IsCurrent(_baseIdle))
                    {
                        Enter(_baseIdle, IdleFade, IdlePhase(_baseIdle));     // 从走跑回待机；已在待机则不动（不重启循环）
                        reentered = true;
                    }
                    // 攻击/受击一次性动作还在播：让它演完（挥击收势），Step 检测播完自动回待机。
                    // 没发起新过渡时才按 Animator 实际状态对齐读数（刚 Enter 的过渡要到下一帧求值才生效）
                    if (!reentered) SyncStateName();
                    break;
                case MonsterAction.Walk:
                    if (_fallen) return;
                    _paused = false; _animator.speed = 1f; _base = MonsterAction.Walk;
                    if (_oneShot == null && (_walk.Count == 0 || _walk.Exists(IsCurrent))) { SyncStateName(); break; } // 已在走
                    _oneShot = null;
                    if (_walk.Count > 0) { var w = _walk[_rng.Next(_walk.Count)]; Enter(w, IdleFade, IdlePhase(w)); }
                    break;
                case MonsterAction.Pause:
                    _paused = true;
                    _animator.speed = 0f;
                    break;
                case MonsterAction.Attack:
                    if (_fallen) return;
                    _paused = false; _animator.speed = 1f;
                    if (HoldsWhenAttacking)
                    {
                        // 持握站立（弓/法杖，2026-12-09 晚用户定案）：不播攻击片段、不前扑——保持待机那个持握站姿，
                        // 具体攻击内容交给粒子（弹体 + 命中件由编舞/回放经 BattleRangedAttackFx 播，2026-12-13）。
                        // 正插着待机小动作/上一下没演完的一律打断回待机（要的是面向目标的持握站姿）；
                        // 小动作计时重排，攻击这一拍里不再插小动作。
                        // 判「已经在待机」不能只看当前态：待机→小动作的过渡中途当前态仍是待机（2026-12-09 自检抓出），
                        // Animator 没在过渡里才算站稳；正在转去待机的则不必再起一次过渡。
                        _oneShot = null;
                        ScheduleFidget();
                        bool inTrans = _animator.IsInTransition(0);
                        bool toIdle = inTrans && _baseIdle != null && _animator.GetNextAnimatorStateInfo(0).shortNameHash == _baseIdle.Hash;
                        if (!toIdle && (inTrans || !IsCurrent(_baseIdle))) Enter(_baseIdle, IdleFade, IdlePhase(_baseIdle));
                        else SyncStateName();
                        return;
                    }
                    var atk = Pick(_attack, _lastAttack);
                    _lastAttack = atk != null ? _attack.IndexOf(atk) : -1;
                    if (atk != null) { _oneShot = atk; Enter(atk, AttackFade, OffsetArg(atk)); }
                    if (_root != null) _root.PlayAttack(); // 前扑沿用程序动画根反应
                    break;
                case MonsterAction.Guard:
                    if (_fallen) return;
                    _paused = false; _animator.speed = 1f;
                    var gd = Pick(_guard, _lastGuard);
                    _lastGuard = gd != null ? _guard.IndexOf(gd) : -1;
                    if (gd != null) { _oneShot = gd; Enter(gd, GuardFade, 0f); } // 从片头起播：抬手→保持→收手（原速，不烘偏移）
                    break;
                case MonsterAction.Hit:
                    if (_fallen) return;
                    _paused = false; _animator.speed = 1f;
                    var hit = Pick(_hit, _lastHit);
                    _lastHit = hit != null ? _hit.IndexOf(hit) : -1;
                    if (hit != null) { _oneShot = hit; Enter(hit, HitFade, OffsetArg(hit)); }
                    break;
                case MonsterAction.FallDown:
                    if (_fallen) return;
                    _paused = false; _animator.speed = 1f;
                    _fallen = true;
                    _oneShot = null;
                    // 定向倒地（2026-12-13）：DeathBlowMemorySeconds 内挨过击 → 死亡片段按最后一击的来向选（正面挨打就仰倒、
                    // 左侧挨打就往右倒，和紧接着的那一下受击是同一个方向）；隔太久（不是这一击打死的）/没挨过击 = 整池随机
                    HitSide blow = _blowSide;
                    if (Time.time - _blowTime > HumanoidAnimTuning.DeathBlowMemorySeconds) blow = HitSide.None;
                    _blowSide = HitSide.None; // 用过即清：复活后再死不能沿用上一条命的来向
                    _curDeath = PickSide(_death, _lastDeath, blow, out int di);
                    _lastDeath = di;
                    if (_curDeath != null) Enter(_curDeath, DeathFade, OffsetArg(_curDeath)); // 播完定格（不循环）
                    break;
            }
        }

        /// <summary>定向受击（2026-12-13 用户定案「根据生物相对位置播放不同方向的受击动画」）：attackFrom = 这一击的
        /// 来向点（世界坐标——攻击者位置 / 弹体起点 / 法术源锚点），按它相对自身朝向的方位（<see cref="HitSide"/>，四向）
        /// 从受击池里选对应来向的片段；该来向没有片段（或来向点与自身重合）回落整池随机，所以不会没有受击。
        /// 同时记下这一击的来向：紧接着的倒地（<see cref="MonsterAction.FallDown"/>）按同一来向选死亡片段。
        /// 其它同 <see cref="Play"/>(Hit)：倒地中不播；打断待机小动作，播完回待机。</summary>
        public void PlayHitFrom(Vector3 attackFrom)
        {
            EnsureReady();
            if (!_ready || _fallen) return;
            _paused = false; _animator.speed = 1f;
            HitSide side = HumanoidAnimTuning.SideOfLocalDir(transform.InverseTransformPoint(attackFrom));
            _blowSide = side;
            _blowTime = Time.time;
            var hit = PickSide(_hit, _lastHit, side, out int i);
            _lastHit = i;
            if (hit != null) { _oneShot = hit; Enter(hit, HitFade, OffsetArg(hit)); }
        }

        /// <summary>复活：不做复活动作（2026-12-09 用户定案——复活在战场上有完整的粒子演出，不使用动作）。
        /// 只复位状态并**立即**切回待机（Animator.Play，不从死亡定格交叉淡化），姿态切换由粒子演出盖住。</summary>
        public void Revive()
        {
            _fallen = false;
            _curDeath = null;
            if (!_ready || _baseIdle == null) return;
            _paused = false;
            _animator.speed = 1f;
            _oneShot = null;
            _blowSide = HitSide.None; // 上一条命的最后一击不作数：复活后的倒地不沿用它的来向
            _animator.Play(_baseIdle.Hash, 0, (float)_rng.NextDouble()); // 循环待机：第 3 参 = 归一化相位（随机，同场不同步）
            CurrentStateName = _baseIdle.Name;
        }

        /// <summary>召唤现身：不做动作（2026-12-09 用户定案——召唤在战场上有完整的粒子演出，不使用动作）。
        /// 接口保留（<see cref="IUnitAnimator.PlaySummonPop"/>；原非人形程序动画的根起落已于 2026-12-13 退役）。</summary>
        public void PlaySummonPop()
        {
        }

        public void SetLookTarget(Func<Vector3?> supplier) => _lookTarget = supplier;

        /// <summary>横置态（2026-12-14）：横置只停随机待机小动作，基础呼吸待机继续循环；正在演的
        /// 随机小动作立刻切回呼吸，攻击/受击等一次性动作照常演完。解横置时重排下一次小动作。</summary>
        public void SetTapped(bool tapped)
        {
            if (_tapped == tapped) return;
            _tapped = tapped;
            if (!_ready) return;
            if (tapped)
            {
                if (_oneShot != null && _fidget.Contains(_oneShot))
                {
                    _oneShot = null;
                    Enter(_baseIdle, IdleFade, IdlePhase(_baseIdle));
                }
            }
            else
            {
                ScheduleFidget();
            }
        }

        /// <summary>对象池复用前复位：清倒地/死亡/一次性动作/横置态，丢弃旧随机序列，使下次
        /// OnEnable 的 EnsureReady 按新的实例序号重播随机种子——每个生物得到独立待机相位与攻击动作。</summary>
        public void ResetForReuse()
        {
            _paused = false;
            _fallen = false;
            _oneShot = null;
            _curDeath = null;
            _base = MonsterAction.Breath;
            _tapped = false;
            _blowSide = HitSide.None;
            _blowTime = 0f;
            _lastAttack = _lastGuard = _lastHit = _lastDeath = -1;
            _rng = null;
            _ready = false;
            _baseIdle = null;
            _lookTarget = null;
            _lookEngaged = false;
            _lookYaw = 0f;
            _lookPitch = 0f;
            CurrentStateName = "";
        }

        /// <summary>宿主移动/旋转模型根之后调用：重捕获根 rest（根反应的基准位姿）。</summary>
        public void Recapture()
        {
            BuildRoot();
        }

        /// <summary>诊断读数（验证/日志）。</summary>
        public string DebugSummary
        {
            get
            {
                if (!_ready) return name + ": 人形驱动未就绪（缺 Animator/人形 Avatar/控制器或状态表为空）";
                // 性别标签先算成局部变量：内插串里的三元表达式不能直接跟 ':'（会被当成格式分隔符）
                string styleLabel = _style.Length > 0 ? _style : "中性";
                // 攻击池标记：池里第一招的套——Beast 有标记；弓/法杖不播攻击片段（池为空），标「持握站立」
                string poolTag = HoldsWhenAttacking ? HumanoidAnimTuning.HoldAttackTag
                    : _attack.Count == 0 ? ""
                    : _attack[0].Family == HumanoidAnimTuning.BeastFamily ? HumanoidAnimTuning.BeastPoolTag : "";
                return name + ": " + styleLabel + " 武器=" + WeaponLabel + " 待机套=" + IdleFamily + "，状态 待机" + _idle.Count + "/小动作" + _fidget.Count
                    + "/攻击" + _attack.Count + poolTag
                    + "/受击" + _hit.Count + "/死亡" + _death.Count + "/走跑" + _walk.Count + "/防御" + _guard.Count
                    + "，当前 " + CurrentStateName + "，动作 " + CurrentAction + "，附属 " + AppendageSummary;
            }
        }

        // ---------------------------------------------------------------- 内部

        void EnsureReady()
        {
            if (_ready) return;
            _animator = GetComponent<Animator>();
            if (_animator == null || _animator.avatar == null || !_animator.avatar.isHuman
                || _animator.runtimeAnimatorController == null)
            {
                Debug.LogWarning("[HumanoidAnim] " + name + " 缺 Animator/人形 Avatar/控制器——人形驱动未就绪（战场侧该模型不挂驱动、静态站立）");
                enabled = false;
                return;
            }
            _animator.applyRootMotion = false;                      // 片段全是原地版
            _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; // 离屏单位也要把动作演完（受击/死亡时序不看镜头）
            if (_style.Length == 0) _style = InferStyle(name);
            // 武器种类（拳脚/剑/弓/法杖）：按模型手上的武器节点认，认不出种类的以 HumanoidAnimTuning.WeaponKindOverrides 为准
            Weapon = HumanoidAnimTuning.KindOf(name, WeaponMeshNames(transform, out _weaponMesh));
            WeaponLabel = HumanoidAnimTuning.KindLabel(Weapon) + (string.IsNullOrEmpty(_weaponMesh) ? "" : "(" + _weaponMesh + ")");
            if (string.IsNullOrEmpty(IdleFamily)) IdleFamily = InferIdleFamily(name, Weapon);
            if (_rng == null)
            {
                // 同名模型的不同实例也要拿到不同待机相位/不同动作序列：名哈希 × 实例序号
                unchecked { _rng = new System.Random(StableHash(name) * 31 + (s_seq++ % 100000) * 7919); }
            }
            // 挂错控制器自检（状态表只对它自己那份控制器成立）
            var rc = _animator.runtimeAnimatorController;
            string tableCtrl = HumanoidAnimTable.ControllerName;
            if (tableCtrl.Length > 0 && s_warnedController != rc && rc.name != tableCtrl)
            {
                s_warnedController = rc;
                Debug.LogWarning("[HumanoidAnim] " + name + " 的控制器 " + rc.name + " 不是状态表对应的 " + tableCtrl + "——人形片段会按错位处理");
            }
            BuildTables();
            BuildRoot();
            // 翅膀/尾巴的附属程序动画：此刻模型还在 rest 姿态（Animator 没求值过），各节的 rest 与轴向在这里捕获
            _appendage = AppendageSway.Build(transform);
            if (_appendage != null) _appPhase = (float)_rng.NextDouble() * (2f * Mathf.PI);
            _ready = _idle.Count > 0 || _attack.Count > 0;
            ScheduleFidget(); // 就绪即排第一个小动作（不能只靠 OnEnable：没经过 OnEnable 就绪时计时器初值 0，一次性动作一结束就会立刻插小动作）
            if (!_ready)
                Debug.LogWarning("[HumanoidAnim] " + name + " 的人形控制器 " + rc.name
                                 + " 没有可用的 Idle_*/Attack_* 状态（状态表缺失或错位：" + (HumanoidAnimTable.LoadError ?? "见表/控制器一致性告警") + "）");
        }

        // 控制器 → 片段名/时长索引（同控制器的单位共用，不逐实例重取）
        static readonly Dictionary<RuntimeAnimatorController, Dictionary<string, float>> s_clipIndex
            = new Dictionary<RuntimeAnimatorController, Dictionary<string, float>>();
        static RuntimeAnimatorController s_warnedController; // 已报过「表与控制器错位/挂错」的控制器（只报一次）

        /// <summary>按状态名前缀分组状态表（AnimatorController 是编辑器类型，运行时读不到状态——
        /// 列表来自 HumanoidAnimTable）。表里的片段在本控制器的片段集里查不到、或时长不符，即视为
        /// 表与控制器错位：该行跳过并告警一次（提示重跑生成工具），其余照常。</summary>
        void BuildTables()
        {
            _idle.Clear(); _fidget.Clear(); _attack.Clear(); _guard.Clear(); _hit.Clear(); _death.Clear(); _walk.Clear(); _byHash.Clear();
            var rc = _animator.runtimeAnimatorController;
            var index = ClipIndexOf(rc);
            int stale = 0;
            foreach (var row in HumanoidAnimTable.States)
            {
                float len;
                if (string.IsNullOrEmpty(row.name) || !index.TryGetValue(row.clip ?? "", out len)
                    || Mathf.Abs(len - row.len) > 0.01f)
                {
                    stale++;
                    continue;
                }
                var cs = new ClipState
                {
                    Hash = Animator.StringToHash(row.name),
                    Name = row.name,
                    Family = row.family ?? "",
                    Length = len,
                    Speed = row.speed > 0f ? row.speed : 1f,
                    CycleOffset = Mathf.Clamp01(row.offset),
                    Loop = row.loop,
                    Style = row.style ?? "",
                };
                int cut = row.name.IndexOf('_');
                string kind = cut > 0 ? row.name.Substring(0, cut) : row.name;
                if (kind == "Hit" || kind == "Death") cs.Side = HumanoidAnimTuning.BlowSideOf(row.name); // 定向受击/倒地：读状态名末位字母
                _byHash[cs.Hash] = cs;
                // 分性别片段只归对应性别；中性片段人人可用
                if (cs.Style.Length > 0 && cs.Style != _style) continue;
                switch (kind)
                {
                    case "Idle": _idle.Add(cs); break;
                    case "Fidget": _fidget.Add(cs); break;
                    case "Attack": _attack.Add(cs); break;
                    case "Guard": _guard.Add(cs); break; // 防御（不分套/性别/武器：规则出的防御状态没有性别后缀）
                    case "Hit": _hit.Add(cs); break;
                    case "Death": _death.Add(cs); break;
                    case "Walk": _walk.Add(cs); break;
                    default: break; // 其它名字的状态不属于战斗动作分组
                }
            }
            // 待机：认本单位那一套；表里没有这套（包没导）就随机落一套
            _baseIdle = _idle.Find(s => s.Family == IdleFamily) ?? (_idle.Count > 0 ? _idle[_rng.Next(_idle.Count)] : null);
            // 小动作只留待机同套的（起止姿态才接得上）
            _fidget.RemoveAll(s => _baseIdle == null || s.Family != _baseIdle.Family);
            if (_baseIdle != null) IdleFamily = _baseIdle.Family;
            SplitAttackPool(Weapon);
            if (stale > 0 && s_warnedController != rc)
            {
                s_warnedController = rc;
                Debug.LogWarning("[HumanoidAnim] 状态表与控制器 " + rc.name + " 错位 " + stale + " 行——重跑 Tools/Synty模型/人形战斗动画/1 重建战斗控制器和状态表");
            }
        }

        static string s_warnedPool; // 已报过「攻击池缺组」的单位名（只报一次）

        /// <summary>攻击池按武器分（2026-12-09 用户定案：攻击动作要和武器相符）：只留本单位武器该播的那一套
        /// （<see cref="HumanoidAnimTuning.AttackFamilyOf"/>——拳脚 = Beast 套、剑 = Sword 套）。
        /// 弓与法杖攻击不播片段（<see cref="HumanoidAnimTuning.HoldsWhenAttacking"/>）：池清空，攻击时保持待机
        ///（攻击内容 = 编舞/回放放的弹体 + 命中件，BattleRangedAttackFx）。
        /// 表里缺对应那组时兜底放开全部攻击并告警一次（宁可错招，不能不攻击）。</summary>
        void SplitAttackPool(WeaponKind weapon)
        {
            if (HoldsWhenAttacking)
            {
                _attack.Clear();
                return;
            }
            string family = HumanoidAnimTuning.AttackFamilyOf(weapon);
            var picked = _attack.FindAll(s => s.Family == family);
            if (picked.Count == 0)
            {
                if (_attack.Count > 0 && s_warnedPool != name)
                {
                    s_warnedPool = name;
                    Debug.LogWarning("[HumanoidAnim] " + name + " 的武器是" + HumanoidAnimTuning.KindLabel(weapon)
                                     + "，但状态表里没有 " + family + " 套的攻击——兜底放开全部攻击（重跑 Tools/Synty模型/人形战斗动画/1）");
                }
                return;
            }
            _attack.Clear();
            _attack.AddRange(picked);
        }

        string _weaponMesh = "";

        /// <summary>模型手上武器节点的网格名（节点名 <see cref="HumanoidAnimTuning.WeaponNodeName"/>，在左右手骨下；
        /// 这里按名字找、不经 Animator 的骨骼映射——就绪时 Animator 还没第一次求值，取不到骨骼变换）。
        /// first 返回第一个有网格的武器名，没有武器返回空串。</summary>
        static IList<string> WeaponMeshNames(Transform root, out string first)
        {
            first = "";
            var names = new List<string>();
            if (root == null) return names;
            // 嵌套的弓 prefab 实例下也是同名节点：连不活动的子物体一起找（武器节点不参与显隐）
            var nodes = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].name != HumanoidAnimTuning.WeaponNodeName) continue;
                var mf = nodes[i].GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                names.Add(mf.sharedMesh.name);
                if (first.Length == 0) first = mf.sharedMesh.name;
            }
            return names;
        }

        /// <summary>按模型 prefab 认武器种类（编辑器工具与自检对账用；运行时驱动走的是同一套认法）。
        /// weaponMesh = 第一个武器的网格名（没有武器为空串）。</summary>
        public static WeaponKind DetectWeaponKind(GameObject model, out string weaponMesh)
        {
            var names = WeaponMeshNames(model != null ? model.transform : null, out weaponMesh);
            return HumanoidAnimTuning.KindOf(model != null ? model.name : null, names);
        }

        /// <summary>控制器的片段名 → 时长（RuntimeAnimatorController.animationClips 是运行时唯一能读到的片段清单）。</summary>
        static Dictionary<string, float> ClipIndexOf(RuntimeAnimatorController rc)
        {
            Dictionary<string, float> index;
            if (!s_clipIndex.TryGetValue(rc, out index))
            {
                index = new Dictionary<string, float>(StringComparer.Ordinal);
                foreach (var c in rc.animationClips)
                    if (c != null && !index.ContainsKey(c.name)) index[c.name] = c.length;
                s_clipIndex[rc] = index;
            }
            return index;
        }

        /// <summary>攻击前扑复用程序动画根模块：只碰模型根，不碰 Animator 驱动的骨骼。</summary>
        void BuildRoot()
        {
            var t = transform;
            _rootRef = new BoneRef
            {
                T = t,
                RestLocal = t.localRotation,
                RestLocalPos = t.localPosition,
                RestLocalScale = t.localScale,
                ParentRestWorld = t.parent != null ? t.parent.rotation : Quaternion.identity,
                OriginalParent = t.parent,
            };
            _root = new RootIdleModule(_rootRef, Vector3.up, Vector3.forward, Vector3.right)
            {
                FloatEnabled = false, // 片段自带呼吸，不叠根浮动
                GaitBlend = 0f,
            };
        }

        /// <summary>交叉淡化进入状态（按秒的 FixedTime 版）。实测口径（2026-12-09 隔离探针，见
        /// HumanoidBattleAnimBuilder.SelfCheck ②③）：归一化版 CrossFade 的过渡时长以「出发状态时长」为基准
        /// （待机→攻击传 0.156 实测 0.275s），出发态随情境变，不用；FixedTime 版过渡时长即秒。</summary>
        void Enter(ClipState s, float fadeSeconds, float offsetStateSeconds)
        {
            if (s == null) return;
            _animator.CrossFadeInFixedTime(s.Hash, fadeSeconds, 0, offsetStateSeconds);
            CurrentStateName = s.Name;
        }

        /// <summary>循环待机的随机相位（同场单位不同步），换算成状态秒。</summary>
        float IdlePhase(ClipState s) => s == null ? 0f : (float)_rng.NextDouble() * s.PlayLength;

        /// <summary>起始偏移换算成 FixedTime 版的偏移实参：状态秒 = 片段秒 ÷ 倍速（归一化版 CrossFade 的
        /// 第 4 参才是片段归一化偏移，循环/非循环都是）。</summary>
        static float OffsetArg(ClipState s) => s.CycleOffset <= 0f ? 0f : s.CycleOffset * s.PlayLength;

        /// <summary>把读数用的当前状态名对齐到 Animator 实际所在状态（没经 Enter 就在的状态，如控制器的默认待机）。</summary>
        void SyncStateName()
        {
            ClipState s;
            int h = (_animator.IsInTransition(0) ? _animator.GetNextAnimatorStateInfo(0) : _animator.GetCurrentAnimatorStateInfo(0)).shortNameHash;
            if (h != 0 && _byHash.TryGetValue(h, out s)) CurrentStateName = s.Name;
        }

        /// <summary>Animator 当前（或过渡目标）是否就是这个状态。</summary>
        bool IsCurrent(ClipState s)
        {
            if (s == null) return false;
            int hash = s.Hash;
            return _animator.GetCurrentAnimatorStateInfo(0).shortNameHash == hash
                || _animator.GetNextAnimatorStateInfo(0).shortNameHash == hash;
        }

        bool OneShotFinished()
        {
            if (_animator.IsInTransition(0))
            {
                var next = _animator.GetNextAnimatorStateInfo(0);
                return next.shortNameHash == _oneShot.Hash && next.normalizedTime >= 1f;
            }
            var cur = _animator.GetCurrentAnimatorStateInfo(0);
            return cur.shortNameHash != _oneShot.Hash || cur.normalizedTime >= 1f;
        }

        void ScheduleFidget()
        {
            _nextFidget = Time.time + Mathf.Lerp(HumanoidAnimTuning.FidgetMinInterval,
                HumanoidAnimTuning.FidgetMaxInterval, (float)_rng.NextDouble());
        }

        /// <summary>随机取一个且不与上次相同（池内 ≥2 个时）。</summary>
        ClipState Pick(List<ClipState> pool, int last)
        {
            if (pool.Count == 0) return null;
            if (pool.Count == 1 || last < 0 || last >= pool.Count) return pool[_rng.Next(pool.Count)];
            int i;
            do { i = _rng.Next(pool.Count); } while (i == last);
            return pool[i];
        }

        /// <summary>按来向取一个（2026-12-13 定向受击/倒地）：只在池里 <see cref="ClipState.Side"/>==side 的片段中随机
        ///（该来向 ≥2 段时不与上次同），返回整池下标（给「不与上次相同」用）。该来向没有片段、或 side=None
        /// = 整池随机（同 <see cref="Pick"/>）——定向是锦上添花，绝不会因为分了方向就没有受击/倒地。</summary>
        ClipState PickSide(List<ClipState> pool, int last, HitSide side, out int index)
        {
            index = -1;
            if (side != HitSide.None)
            {
                _sideIdx.Clear();
                for (int i = 0; i < pool.Count; i++) if (pool[i].Side == side) _sideIdx.Add(i);
                int n = _sideIdx.Count;
                if (n == 1) { index = _sideIdx[0]; return pool[index]; }
                if (n > 1)
                {
                    int pick;
                    do { pick = _sideIdx[_rng.Next(n)]; } while (pick == last);
                    index = pick;
                    return pool[index];
                }
            }
            var fallback = Pick(pool, last);
            index = fallback != null ? pool.IndexOf(fallback) : -1;
            return fallback;
        }

        // ---- 头注视：Animator 求值后叠加（每帧 Animator 先写回片段姿态，这里再加偏转，不累积）----

        void UpdateLook(float dt)
        {
            if (_fallen) return;
            if (_head == null && !ResolveLookBones()) return;
            Vector3? target = _lookTarget != null ? _lookTarget() : null;
            bool valid = target.HasValue && (target.Value - _head.position).sqrMagnitude > 1e-6f;
            if (valid)
            {
                // 目标方向 → 模型根空间相对前向（+Z）的偏航/俯仰（度）
                Vector3 dir = transform.InverseTransformDirection(target.Value - _head.position);
                Vector3 horiz = new Vector3(dir.x, 0f, dir.z);
                float yaw = horiz.sqrMagnitude > 1e-8f ? Mathf.Atan2(horiz.x, horiz.z) * Mathf.Rad2Deg : _lookYaw;
                float pitch = -Mathf.Atan2(dir.y, horiz.magnitude) * Mathf.Rad2Deg;
                yaw = Mathf.Clamp(yaw, -RigMotionTuning.LookYawClampDeg, RigMotionTuning.LookYawClampDeg);
                pitch = Mathf.Clamp(pitch, -RigMotionTuning.LookPitchClampDeg, RigMotionTuning.LookPitchClampDeg);
                SmoothLook(yaw, pitch, dt);
                _lookEngaged = true;
            }
            else if (_lookEngaged)
            {
                SmoothLook(0f, 0f, dt);
                if (Mathf.Abs(_lookYaw) < RigMotionTuning.LookRecenterEpsDeg
                    && Mathf.Abs(_lookPitch) < RigMotionTuning.LookRecenterEpsDeg)
                {
                    _lookYaw = _lookPitch = 0f;
                    _lookEngaged = false;
                    return;
                }
            }
            else return; // 默认不控头

            if (Mathf.Abs(_lookYaw) < 0.01f && Mathf.Abs(_lookPitch) < 0.01f) return;
            // 根空间偏转 → 世界偏转（战场会随走位旋转模型根）；头承担 LookHeadShare，颈承担其余
            Quaternion worldDelta = transform.rotation
                * Quaternion.AngleAxis(_lookYaw, Vector3.up)
                * Quaternion.AngleAxis(_lookPitch, Vector3.right);
            ApplyLook(_neck, worldDelta, 1f - RigMotionTuning.LookHeadShare);
            ApplyLook(_head, worldDelta, RigMotionTuning.LookHeadShare);
        }

        void SmoothLook(float yaw, float pitch, float dt)
        {
            float k = 1f - Mathf.Exp(-RigMotionTuning.LookSpeed * Mathf.Max(dt, 1e-4f));
            _lookYaw = Mathf.LerpAngle(_lookYaw, yaw, k);
            _lookPitch = Mathf.LerpAngle(_lookPitch, pitch, k);
        }

        static void ApplyLook(Transform bone, Quaternion worldDelta, float share)
        {
            if (bone == null) return;
            bone.rotation = Quaternion.Slerp(Quaternion.identity, worldDelta, share) * bone.rotation;
        }

        bool ResolveLookBones()
        {
            // Animator 首次绑定后才有骨骼变换：惰性取，取不到下帧再试
            _head = _animator.GetBoneTransform(HumanBodyBones.Head);
            _neck = _animator.GetBoneTransform(HumanBodyBones.Neck);
            return _head != null;
        }

        /// <summary>按模型名推断分性别片段归属：名字带 Female/Fem 或女性专属称呼为 Femn，其余 Masc。</summary>
        public static string InferStyle(string modelName)
        {
            if (string.IsNullOrEmpty(modelName)) return "Masc";
            string n = modelName.ToLowerInvariant();
            if (n.Contains("female") || n.Contains("_fem") || n.Contains("girl") || n.Contains("woman")) return "Femn";
            string[] femaleWords = { "witch", "queen", "princess", "geisha", "kunoichi", "nun", "maiden", "madien", "bride", "goddess", "heroine", "priestess", "medusa" };
            foreach (var w in femaleWords) if (n.Contains(w)) return "Femn";
            return "Masc";
        }

        /// <summary>按模型名推断待机套：名字含 <see cref="MonsterIdleKeywords"/> 的认蹲姿套（Gbl），其余站立套（Sword）。
        /// 这是「没有武器信息」时的口径（编辑器样本用）；驱动就绪时走带武器种类的重载。</summary>
        public static string InferIdleFamily(string modelName) => InferIdleFamily(modelName, WeaponKind.Sword);

        /// <summary>按武器种类 + 模型名推断待机套：弓手固定认持弓待机（Bow，不看名字——名字里的
        /// skeleton 等词本来会把 Skeleton_Ranger 归到蹲姿套）；其余按名字关键词。</summary>
        public static string InferIdleFamily(string modelName, WeaponKind weapon)
        {
            if (weapon == WeaponKind.Bow) return HumanoidAnimTuning.BowFamily;
            if (string.IsNullOrEmpty(modelName)) return "Sword";
            string n = modelName.ToLowerInvariant();
            foreach (var w in MonsterIdleKeywords) if (n.Contains(w)) return "Gbl";
            return "Sword";
        }

        static int StableHash(string s)
        {
            uint h = 2166136261u;
            if (s != null) for (int i = 0; i < s.Length; i++) { h ^= (uint)s[i]; h *= 16777619u; }
            return (int)(h & 0x7fffffff);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CardCore;
using MonsterRig;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace SyntyModels
{
    /// <summary>
    /// 人形战斗动画控制器生成器（2026-12-09，用户定案：人形用资源包动画、同义动作多备几组）。
    ///
    /// 输入 = Synty ANIMATION 包片段（只导了战斗要用的原地版 FBX，在
    /// Assets/Art/SyntyMonsters/Sources/{SwordCombat,GoblinLocomotion,BowCombat}/…）+ 大型生物攻击包
    /// （<see cref="BeastClipRoot"/>，2026-12-09 用户提供）+ 拼段（<see cref="Composites"/>，弓攻击）：
    ///   Sword Combat：        待机 1 / 待机小动作 3 / 攻击 10（重·轻连击 A/B/C、重挥、突刺、轻刺、跃击）/
    ///                        受击 8（反应·踉跄 × 前后左右）/ 死亡 4；
    ///   Goblin Locomotion：  待机 1 / 小动作 3（含徒手前挥 Swipe）/ 走·跑·冲刺（原地）；
    ///   Bow Combat：         受击 14 / 死亡 10（男女各一套，只分给对应性别的模型）+ 持弓待机 2（男女）/
    ///                        弓攻击 1（拼段，见下）；包里举弓、取箭、跃射、翻滚、蹲跪瞄准等不取；
    ///   大型生物攻击包：      攻击 8（Beast 套，只给拳脚单位——手/脚攻击：横扫 ×2、合击、转身踢、
    ///                        踩地 ×2、砸地 ×2）+ 防御 2（defence02 / defence03：左 / 右手单臂格挡，人人可播——
    ///                        守卫赴挡用，2026-12-13）；包里其余内容不取，见 <see cref="Rules"/>。
    ///
    /// 拼段（2026-12-09，弓攻击）：Synty 弓包把一次射击拆成状态机式的多段（举弓、搭箭未拉、拉弦、满弓保持、
    /// 松手、取箭……），没有一段完整的「拉弓放箭」。这里把「拉弦到满弓」和「松手甩弦」两段按时间拼成一个片段
    /// （曲线逐条截取平移后接起来，输出到 <see cref="CompositeDir"/>，重建时原地覆写、GUID 不变）当弓的攻击。
    /// 接缝选在两段手部姿态相差不到 0.3cm 的一帧；放箭帧 = 松手段的起点（实测：松手段从第一个子帧起右手就以
    /// 4.6m/s 甩开，之前静止）。
    /// 【备用，运行时不播】2026-12-09 晚用户定案：弓与法杖的攻击不在动画这边处理——攻击时原地转向目标、保持
    /// 持握站立，具体攻击内容交给粒子效果（口径单源 HumanoidAnimTuning.HoldsWhenAttacking，驱动器的弓/法杖
    /// 攻击池为空）。拼段这套生成代码与产物按用户要求整套保留（有价值、后续可能用得上；当年一并保留的非人形程序动画
    /// 已于 2026-12-13 退役：归档 我的程序动画.unitypackage 后从工程移除），
    /// 每次重建照常重拼、自检照常复核它的放箭帧，不让它烂掉。
    ///
    /// 输出（一对产物，不手改）：
    ///   · <see cref="ControllerPath"/>：第 0 层平铺状态，无过渡，状态名 = {Kind}_{Family}_{Variant}[_Femn|_Masc]；
    ///   · <see cref="TablePath"/>：状态表——AnimatorController 是编辑器类型，运行时读不到状态，驱动器
    ///     HumanoidUnitAnimator 按表寻址（HumanoidAnimTable），倍速/起始偏移/循环/性别/套随表下发。
    ///
    /// 分组（状态名前缀，运行时约定）：Idle_*（循环待机）/ Fidget_*（一次性待机小动作）/ Attack_* / Guard_*（一次性
    /// 防御，2026-12-13：原速整段播，守卫赴挡起手 → 保持，命中由受击片段打断）/ Hit_* / Death_*（一次性，播完定格）/
    /// Walk_*（循环）。分套（第二段）= 姿态族：待机与小动作的起止姿态绑在
    /// 同一套上（实测：剑包小动作起止贴剑待机姿，哥布林小动作起止贴哥布林站立姿，两姿相差 80°+），
    /// 驱动器只让单位播自己待机那套的小动作；攻击按武器分池（拳脚 = Beast 套、剑 = Sword 套；弓与法杖攻击
    /// 不播片段——见上；武器四种的认法在 HumanoidAnimTuning.KindOf，2026-12-09 用户定案「攻击动作要和武器相符」）；
    /// 防御/受击/死亡/走跑不分套，人人可播。受击与死亡的状态名末位字母是方向（B/F/L/R）：运行时按攻击者相对受击者的
/// 方位选片段（受伤按这一击的来向、死亡按最后一击的来向，2026-12-13 用户定案），读法 HumanoidAnimTuning.BlowSideOf。
    ///
    /// 攻击状态：Synty 剑包的攻击 FBX 自带 WindUp / Hit / FollowThrough 分段。取接触帧 = 蓄力段末 + 挥击段的一半
    /// （ContactHitShare），按 HumanoidAnimTuning.AttackTiming 算出「倍速 + 起始偏移」，让接触帧落在编舞器的
    /// 命中节拍上（长前摇只保留末段，不整段快进）：倍速烘进状态，起始偏移只随状态表下发、由驱动器起播时带入。
    /// 大型生物攻击包的片段和拼段片段没有分段，接触帧由规则按实测指定（Rule.ContactSeconds）——怎么测的、
    /// 怎么复核见 <see cref="Rules"/> 里 Beast 那一段、<see cref="Composites"/> 和自检 ⑦。
    /// 死亡状态按 HumanoidAnimTuning.DeathSpeed 提速。防御状态不烘倍速 / 起始偏移（原速整段播：编舞的命中时点要落在
    /// 它的保持段里——见 <see cref="Rules"/> 的防御那一段，自检 ⑪ 按片段实测复核）。
    /// 循环标记：待机/走跑片段的 loopTime 按归类表置位（与包内标记一致时不动、不重导入）。
    ///
    /// 片段名以包内实际为准（包内起名并不规整：HeavyFlourish01 的片段名没有 01、HeavyCombo01C 的蓄力段
    /// 少一个下划线、个别 Bow 片段名与文件名不符）——主片段取与文件同名者，没有就取最长的一段。
    ///
    /// 菜单：0 干跑报告（Logs/HumanoidBattleAnimReport.txt）→ 1 重建控制器 + 状态表（先重拼拼段片段）→ 2 挂到人形模型。
    /// 增减片段 = 把 FBX 拷进上述目录并在 <see cref="Rules"/> 加一条归类正则（一个文件可以命中多条规则、
    /// 各出一个状态），重跑 1、2。控制器是原地重建（不删不建），GUID 不变、模型上的引用不断——重跑 1 之后
    /// 跑 2 只做查漏，正常不改任何模型。
    /// </summary>
    public static class HumanoidBattleAnimBuilder
    {
        public const string ControllerPath = "Assets/Art/SyntyMonsters/Animation/BattleHumanoid.controller";
        /// <summary>状态表（Configs 组，地址=文件名；与 HumanoidAnimTable.ConfigRelativePath 同一文件——改一处须两处一起改）。</summary>
        public const string TablePath = "Assets/Configs/HumanoidBattleAnim.json";
        /// <summary>模型库根（目录口径的单一来源 = <see cref="SyntyLibrary"/>：人类/怪物逐世界观一层）。</summary>
        public const string LibraryRoot = SyntyLibrary.LibraryRoot;
        /// <summary>片段根：其下 Animations/ 里的 FBX 都参与归类（未命中任何规则 = 不进控制器，报告点名）。</summary>
        public const string ClipRoot = LibraryRoot + "/Sources";
        /// <summary>大型生物攻击包的片段根（2026-12-09 用户提供）：只认原地版 Inplace/——同级根目录下还有一套
        /// 同名的带位移版（片段名相同，会撞「片段名被多个文件共用」的校验）；且只取 attack（攻击）与 defence（防御，
        /// 2026-12-13）开头的文件，包里的受击/死亡/走跑/待机等不参与归类（那些仍用 Synty 包的）。</summary>
        public const string BeastClipRoot = LibraryRoot + "/Animation/Humanoid/Inplace";
        /// <summary>拼段片段的输出目录（<see cref="Composites"/> 生成的 .anim，重建时原地覆写；不手改）。</summary>
        public const string CompositeDir = LibraryRoot + "/Animation/Composite";
        /// <summary>状态表里大型生物攻击包的 pack 标签。</summary>
        public const string BeastPack = "Creature";
        /// <summary>状态表里拼段片段的 pack 标签。</summary>
        public const string CompositePack = "Composite";
        /// <summary>拼段片段的文件名前缀：拼段的归类规则只匹配它开头的文件。</summary>
        public const string CompositePrefix = "TIDE_";
        /// <summary>接触帧在挥击段（Hit 分段）内的位置：0=挥击开始、0.5=挥到一半。</summary>
        public const float ContactHitShare = 0.5f;
        /// <summary>报告落工程根下 Logs/（按 Assets 上级定位，不依赖进程工作目录——批处理/命令行启动时工作目录不定）。</summary>
        static readonly string ProjectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        static string ReportPath => Path.Combine(ProjectRoot, "Logs", "HumanoidBattleAnimReport.txt");

        enum Kind { Idle, Fidget, Attack, Guard, Hit, Death, Walk }

        /// <summary>接触帧的判据（没有蓄力/挥击分段的攻击用——大型生物攻击包与拼段；自检 ⑦ 按它重新采样片段复核规则里的实测值）。</summary>
        enum ContactMode
        {
            /// <summary>发力肢体相对髋部的前伸在接触帧前后半秒内最大（挥击扫过正前方、踢到最远）。</summary>
            FrontReach,
            /// <summary>发力肢体落定：接触帧处的速度降到落地前峰值的三成以下（砸地、踩地）。</summary>
            Landed,
            /// <summary>放箭：接触帧（= 拼段接缝）处拉弦手还静止（满弓保持，速度不到 ReleaseStillSpeed），下一采样点
            /// 已经甩开（速度不低于 ReleaseMoveSpeed）——箭是在手动的前一瞬间离弦的。</summary>
            Release,
        }

        /// <summary>放箭判据的速度门槛（m/s）：接触帧前低于它算「还拉着」，接触帧处高于它算「已甩开」。
        /// 实测：满弓保持时右手 ≤0.2m/s，松手段第一个子帧就到 4.6m/s。</summary>
        const float ReleaseStillSpeed = 0.5f, ReleaseMoveSpeed = 1.0f;

        sealed class Entry
        {
            public string File, ClipName, StateName, Style, Family, Pack;
            public Kind Kind;
            public bool Loop;
            public AnimationClip Clip;
            public float Speed = 1f, CycleOffset;
            /// <summary>接触帧在片段内的秒数（蓄力段末 + 挥击段一半；大型生物攻击包/拼段 = 规则实测值）——自检对拍用。</summary>
            public float Contact;
            /// <summary>接触帧复核用：发力的手/脚与判据（只有规则指定的那几条攻击有）。</summary>
            public HumanBodyBones? ContactLimb;
            public ContactMode ContactMode;
            public string Note = "";
            public float RealLength => Clip != null ? Clip.length * (1f - CycleOffset) / Speed : 0f;
        }

        sealed class Rule
        {
            public Regex Re;
            public Kind Kind;
            public string Family;
            public bool Loop;
            /// <summary>取最后一段捕获作 _Femn/_Masc 性别后缀。</summary>
            public bool StyleSuffix;
            public Func<Match, string> Variant;
            /// <summary>攻击专用：片段没有蓄力/挥击分段时，由规则直接指定接触帧在片段内的秒数（实测值）。
            /// 拼段的攻击规则不填——接触帧取自 <see cref="Composites"/> 的定义。</summary>
            public float? ContactSeconds;
            /// <summary>接触帧复核用（配合 ContactSeconds）：发力的手/脚与判据。</summary>
            public HumanBodyBones? ContactLimb;
            public ContactMode ContactMode;
        }

        /// <summary>拼段的一节：源片段（按片段名找，不分在哪个 FBX）里 [Start, End] 秒这一段。</summary>
        sealed class Segment
        {
            public string Clip;
            public float Start, End; // End ≤ 0 = 到片尾
        }

        /// <summary>拼段定义：几节按先后接成一个片段，文件名（去扩展名）= 片段名 = 归类规则的匹配对象。</summary>
        sealed class Composite
        {
            public string Name;
            public Segment[] Parts;
            /// <summary>接触帧在拼后片段内的秒数（实测值，自检 ⑦ 复核）与判据。</summary>
            public float ContactSeconds;
            public HumanBodyBones ContactLimb;
            public ContactMode ContactMode;
            public string Note = "";
        }

        /// <summary>拼段表（弓攻击，2026-12-09）。弓包里一次射击是状态机式的多段，这里取「拉弦」与「松手」接起来：
        /// · Stand_Aiming_ToDrawn（0.63s）：从搭箭未拉位拉到满弓，第 15–19 帧基本拉满——截到第 16 帧（0.533s），
        ///   该帧两手与松手段第 0 帧相差 0.3cm/0.1cm，接缝看不出来；
        /// · Stand_Shoot_Only（0.133s，和 Reload 同在一个 FBX 里）：从满弓起右手向头后甩弦。
        /// 放箭帧 = 接缝（0.533s）：松手段从第一个子帧（8ms）起右手就以 4.6m/s 甩开，箭是在手动的前一瞬间离弦的。
        /// 拼后 0.667s；按 HumanoidAnimTuning.AttackTiming 烘出来是倍速 2.0、跳过头 0.033s——放箭恰好落在命中节拍上。
        /// 【备用】2026-12-09 晚用户定案弓/法杖攻击不在动画这边处理（持握站立，攻击表现交给粒子）：运行时不播这一段，
        /// 拼段代码与产物按用户要求整套保留、照常重建与自检。</summary>
        static readonly Composite[] Composites =
        {
            new Composite
            {
                Name = CompositePrefix + HumanoidAnimTuning.BowFamily + "_Attack_Shoot",
                Parts = new[]
                {
                    new Segment { Clip = "A_POLY_BOW_Stand_Aiming_ToDrawn_Neut", Start = 0f, End = 16f / 30f },
                    new Segment { Clip = "A_POLY_BOW_Stand_Shoot_Only_Neut", Start = 0f, End = 0f },
                },
                ContactSeconds = 16f / 30f, ContactLimb = HumanBodyBones.RightHand, ContactMode = ContactMode.Release,
                Note = "拉弦到满弓（截到第 16 帧）+ 松手甩弦",
            },
        };

        /// <summary>片段归类表（按文件名不含扩展名匹配；一个文件可以命中多条规则、各出一个状态——顺序 = 各组内状态编号顺序）。</summary>
        static readonly Rule[] Rules =
        {
            // ---- Sword Combat（Sword 套）----
            new Rule { Re = new Regex(@"^A_Idle_Base_Sword$"),                    Kind = Kind.Idle,   Family = "Sword", Loop = true, Variant = m => "Base" },
            new Rule { Re = new Regex(@"^A_Idle_EnergeticStance01_Sword$"),       Kind = Kind.Fidget, Family = "Sword", Variant = m => "Energetic" },
            new Rule { Re = new Regex(@"^A_Idle_Flourish01_Sword$"),              Kind = Kind.Fidget, Family = "Sword", Variant = m => "Flourish" },
            // Menacing01：包内 loop 未勾、首尾差 3.4°、离基础待机 104°——是「摆出威吓架势」的一次性动作，不当循环待机
            new Rule { Re = new Regex(@"^A_Idle_Menacing01_Sword$"),             Kind = Kind.Fidget, Family = "Sword", Variant = m => "Menacing" },
            new Rule { Re = new Regex(@"^A_Attack_(.+)_Sword$"),                 Kind = Kind.Attack, Family = "Sword", Variant = m => m.Groups[1].Value },
            // 受击/死亡的状态名末位字母 = 方向（Variant 末位 B/F/L/R，2026-12-13 定向受击/倒地：运行时按攻击者相对受击者的方位
            // 选片段，读法在 HumanoidAnimTuning.BlowSideOf）。**字母的含义两个包相反**：剑包受击的字母 = 身体被击退的方向
            // （ReactB 后仰 = 正面挨打），弓包受击与全部死亡 = 来向——那里的注释是逐段采样头/髋位移量出来的，自检 ⑩ 按同一判据复核。
            new Rule { Re = new Regex(@"^A_Hit_([BFLR])_(React|Stagger)_Sword$"), Kind = Kind.Hit,    Family = "Sword", Variant = m => m.Groups[2].Value + m.Groups[1].Value },
            new Rule { Re = new Regex(@"^A_Death_([BFLR])_01_Sword$"),           Kind = Kind.Death,  Family = "Sword", Variant = m => "Fall" + m.Groups[1].Value },
            // ---- Goblin Locomotion（Gbl 套：蹲姿，怪物体型用）----
            new Rule { Re = new Regex(@"^A_POLY_GBL_Idle_Standing_Neut$"),        Kind = Kind.Idle,   Family = "Gbl", Loop = true, Variant = m => "Standing" },
            new Rule { Re = new Regex(@"^A_POLY_GBL_Idle_Fidget_(.+)_Neut$"),     Kind = Kind.Fidget, Family = "Gbl", Variant = m => m.Groups[1].Value },
            new Rule { Re = new Regex(@"^A_POLY_GBL_(Walk|Run|Sprint)_F_Neut$"),  Kind = Kind.Walk,   Family = "Gbl", Loop = true, Variant = m => m.Groups[1].Value },
            // ---- 大型生物攻击包（Beast 套；2026-12-09 用户提供。用户口径：取手和脚的攻击，包里混进来的别的内容不用）----
            // 只给拳脚单位播（手上没有武器的 = 去了武器的大体形怪物，名单 HumanoidAnimTuning.BigMonsterNames；
            // 运行时按武器认，不按名单）。这些 FBX 没有蓄力/挥击分段，
            // 接触帧逐个实测：在库内人形模型上 30fps 逐帧采样发力肢体相对髋部的轨迹（常人/巨兽两个体型各采一遍，
            // 发力帧一致，所以按片段定一次全模型通用）——挥击/踢取扫过正前方或伸到最远的那一帧，砸地/踩地取落定的那一帧。
            // 自检 ⑦ 按同一判据重新采样复核这些值；换片段/改导入设置后复核不过就重测。
            // 包里另外四个攻击片段不取（不命中任何规则，重建时报告点名）：attack_throwstone 扔石头要道具；
            // attack_jumpAtk 起跳段会被命中节拍截掉（接触帧前只保留 0.5s 片段时间），单位凭空出现在半空；
            // attack_DashAtk 冲刺攻击；attack_whirlwind 原地转四圈半——都不属于手/脚的攻击。
            new Rule { Re = new Regex(@"^attack01_inplace$"),          Kind = Kind.Attack, Family = HumanoidAnimTuning.BeastFamily, Variant = m => "SweepL",
                ContactSeconds = 1.78f, ContactLimb = HumanBodyBones.LeftHand,  ContactMode = ContactMode.FrontReach }, // 左手贴地横扫
            new Rule { Re = new Regex(@"^attack02_inplace$"),          Kind = Kind.Attack, Family = HumanoidAnimTuning.BeastFamily, Variant = m => "SweepSpin",
                ContactSeconds = 1.96f, ContactLimb = HumanBodyBones.LeftHand,  ContactMode = ContactMode.FrontReach }, // 转身连扫两下：取后一下（左手）
            new Rule { Re = new Regex(@"^attack03_inplace$"),          Kind = Kind.Attack, Family = HumanoidAnimTuning.BeastFamily, Variant = m => "SmashPalm",
                ContactSeconds = 1.77f, ContactLimb = HumanBodyBones.LeftHand,  ContactMode = ContactMode.FrontReach }, // 双手在身前合击
            new Rule { Re = new Regex(@"^attack04_inplace$"),          Kind = Kind.Attack, Family = HumanoidAnimTuning.BeastFamily, Variant = m => "Kick",
                ContactSeconds = 1.18f, ContactLimb = HumanBodyBones.RightFoot, ContactMode = ContactMode.FrontReach }, // 转身踢
            new Rule { Re = new Regex(@"^attack_foot_left_inplace$"),  Kind = Kind.Attack, Family = HumanoidAnimTuning.BeastFamily, Variant = m => "StompL",
                ContactSeconds = 1.68f, ContactLimb = HumanBodyBones.LeftFoot,  ContactMode = ContactMode.Landed },    // 抬左脚停一下再踩地
            new Rule { Re = new Regex(@"^attack_foot_right_inplace$"), Kind = Kind.Attack, Family = HumanoidAnimTuning.BeastFamily, Variant = m => "StompR",
                ContactSeconds = 1.68f, ContactLimb = HumanBodyBones.RightFoot, ContactMode = ContactMode.Landed },   // 抬右脚停一下再踩地
            new Rule { Re = new Regex(@"^attack_ground01_inplace$"),   Kind = Kind.Attack, Family = HumanoidAnimTuning.BeastFamily, Variant = m => "Slam1H",
                ContactSeconds = 1.89f, ContactLimb = HumanBodyBones.RightHand, ContactMode = ContactMode.Landed },   // 单手过顶砸地
            new Rule { Re = new Regex(@"^attack_ground02_inplace$"),   Kind = Kind.Attack, Family = HumanoidAnimTuning.BeastFamily, Variant = m => "Slam2H",
                ContactSeconds = 1.18f, ContactLimb = HumanBodyBones.LeftHand,  ContactMode = ContactMode.Landed },   // 双手过顶砸地（两手一帧内先后落定）
            // ---- 防御（2026-12-13 用户定案「守卫赴挡改播防御动画」；同一包的 defence 片段。挂 Beast 族名，但不按武器分池：
            //      不分套、不分性别、人人可播——HumanoidUnitAnimator 的 Guard 分组）----
            // 两段都是「起手抬手挡在脸前 → 保持 → 收手」的整段，首末帧同姿；左手 / 右手互为镜像（BlockL / BlockR）。
            // 不烘倍速与起始偏移，原速整段播——编舞在守卫瞬移赴挡那一刻起播，命中时点 = 赴挡就位窗口
            // （CombatChoreographer.GuardCoverReadySeconds 0.9s）+ 攻击者的命中提前量（人形 0.25s → 1.15s；无驱动 0.18s、
            // 持握攻击 = 弹体飞行时长，都在保持段里），须落在保持段里，由受击片段打断。
            // 片内时序（2026-12-13 在库内模型上 30fps 采样两手相对髋的位置量的；常人 SM_Chr_Chief_01_Black / 巨兽
            // SM_Chr_Kaiju_02 / 哥布林体 SM_Chr_Ghoul_01 三个体型一致）：抬手 0–0.6s 到位，后摆的那条手臂到 0.9s 甩回
            // 身侧，0.9–2.7s 静止（两手速度 ≤0.30m/s），2.7s 起收手、3.6s 回到起手姿。自检 ⑪ 按同一判据复核。
            // defence01（1.33s：下蹲、双手护头，静止段只有 0.2–0.8s）不取（不命中任何规则，重建时报告点名）：
            // 命中落下时它已经在收手。
            new Rule { Re = new Regex(@"^defence02_inplace$"), Kind = Kind.Guard, Family = HumanoidAnimTuning.BeastFamily, Variant = m => "BlockL" }, // 左手抬到脸前
            new Rule { Re = new Regex(@"^defence03_inplace$"), Kind = Kind.Guard, Family = HumanoidAnimTuning.BeastFamily, Variant = m => "BlockR" }, // 右手抬到脸前
            // ---- Bow Combat（Bow 套）----
            // 持弓待机（男女各一，循环）：弓手的待机套（HumanoidAnimTuning.BowFamily）——弓在手里的站姿，剑待机接不上。
            // 弓包的小动作/走跑不取：没有持弓版的小动作，走跑沿用哥布林包那三段。
            new Rule { Re = new Regex(@"^A_POLY_BOW_Stand_Idle_Base_WithBow_(Femn|Masc)$"), Kind = Kind.Idle, Family = HumanoidAnimTuning.BowFamily, Loop = true, StyleSuffix = true, Variant = m => "Base" },
            // 受击/死亡（男女各一套）：片段名自带「部位_方向」（Hit_Head_F / Hit_Back_B / Death_Spine_B / Death_Stomach_F …），
            // Variant = 部位 + 方向字母（HeadF / BackB / SpineB），末位字母就是上面说的方向（弓包 = 来向）
            new Rule { Re = new Regex(@"^A_POLY_BOW_Hit_(.+)_React_(Femn|Masc)$"), Kind = Kind.Hit,   Family = "Bow", StyleSuffix = true, Variant = m => m.Groups[1].Value.Replace("_", "") },
            new Rule { Re = new Regex(@"^A_POLY_BOW_Death_(.+)_(Femn|Masc)$"),      Kind = Kind.Death, Family = "Bow", StyleSuffix = true, Variant = m => m.Groups[1].Value.Replace("_", "") },
            // ---- 拼段（<see cref="Composites"/> 生成到 CompositeDir 的 .anim；文件名 = TIDE_{套}_{动作}）----
            // 弓攻击（TIDE_Bow_Attack_Shoot = 拉弦 + 松手）：【备用】照常生成进控制器，但运行时不播——2026-12-09 晚用户
            // 定案弓手攻击是持握站立（HumanoidAnimTuning.HoldsWhenAttacking：弓/法杖攻击池为空）。接触帧/判据取自拼段定义
            // （放箭 = 松手段起点）。弓包里其余片段不取（不命中任何规则，重建时报告点名）：举弓 ToAiming / 收弓 ToBowDown
            // 是从满弓起步的收势段，单独当不了攻击；Stand_Shoot_Reload 是松手后取下一支箭；跃射 Leaping 整段 5.3s 太长
            // 且落在蹲姿；Blocking_Attack_01 是拿弓近战格挡反击——远程单位平白挥弓不像射击；Aiming_* 是瞄准保持位。
            new Rule { Re = new Regex(@"^" + CompositePrefix + HumanoidAnimTuning.BowFamily + @"_Attack_(.+)$"), Kind = Kind.Attack, Family = HumanoidAnimTuning.BowFamily, Variant = m => m.Groups[1].Value,
                ContactLimb = HumanBodyBones.RightHand, ContactMode = ContactMode.Release },
        };

        static readonly string[] PackOrder = { "SwordCombat", "GoblinLocomotion", "BowCombat" };
        /// <summary>状态表/控制器里的分组次序（待机→走跑→小动作→攻击→防御→受击→死亡）。</summary>
        static readonly Kind[] KindOrder = { Kind.Idle, Kind.Walk, Kind.Fidget, Kind.Attack, Kind.Guard, Kind.Hit, Kind.Death };

        [MenuItem("Tools/Synty模型/人形战斗动画/0 干跑报告")]
        public static void MenuReport() => Debug.Log(Report(applyLoops: false));

        [MenuItem("Tools/Synty模型/人形战斗动画/1 重建战斗控制器和状态表")]
        public static void MenuBuild()
        {
            var sb = new StringBuilder();
            sb.Append(BuildComposites());
            var entries = Collect(out var unmatched, out var problems);
            sb.Append(ApplyLoops(entries));
            sb.Append(BuildController(entries, unmatched, problems));
            Debug.Log(sb.ToString());
        }

        [MenuItem("Tools/Synty模型/人形战斗动画/2 控制器挂到人形模型")]
        public static void MenuAssign() => Debug.Log(AssignToPrefabs());

        [MenuItem("Tools/Synty模型/人形战斗动画/3 自检")]
        public static void MenuSelfCheck() => Debug.Log(SelfCheck());

        /// <summary>一键：拼段 → 补循环标记 → 重建控制器 + 状态表 → 挂到全部人形模型（MCP/命令行调用口）。</summary>
        public static string RebuildAll(bool assign = true)
        {
            var sb = new StringBuilder();
            sb.Append(BuildComposites());
            var entries = Collect(out var unmatched, out var problems);
            sb.Append(ApplyLoops(entries));
            sb.Append(BuildController(entries, unmatched, problems));
            if (assign) sb.Append(AssignToPrefabs());
            var summary = sb.ToString();
            Debug.Log(summary);
            return summary;
        }

        // ------------------------------------------------------------------ 拼段

        /// <summary>把 <see cref="Composites"/> 重新拼出来（已存在的原地覆写、GUID 不变）。每条曲线：各节按
        /// [Start, End] 截取关键帧，截点不在关键帧上就按曲线值补一帧，平移到拼后的时间轴后首尾相接；接缝处
        /// （前一节的末帧与后一节的首帧同一时刻）丢掉后一节的首帧，接缝两侧的切线改成线性——两段在那里本来就是
        /// 同一姿态，不让原片段的切线在接缝处拐弯。肌肉曲线、根运动曲线、非人形骨骼（手指、道具节点）的变换曲线
        /// 一视同仁，绑定原样照搬；片段设置也照抄源片段（根运动的烘焙方式必须一致，见函数体内的注释）。</summary>
        public static string BuildComposites()
        {
            var sb = new StringBuilder("[HumanoidBattleAnim] 拼段：\n");
            Directory.CreateDirectory(CompositeDir);
            foreach (var c in Composites)
            {
                string path = CompositeDir + "/" + c.Name + ".anim";
                var clip = new AnimationClip { name = c.Name, frameRate = 30f };
                var curves = new Dictionary<EditorCurveBinding, List<Keyframe>>();
                var seams = new List<float>();
                var missing = new List<string>();
                float cursor = 0f; // 拼后时间轴上下一节的起点
                bool first = true;
                AnimationClip settingsSource = null; // 片段设置照抄第一节的源片段（见下）
                foreach (var seg in c.Parts)
                {
                    var src = FindSourceClip(seg.Clip);
                    if (src == null) { missing.Add(seg.Clip); continue; }
                    if (settingsSource == null) settingsSource = src;
                    float end = seg.End > 0f ? Mathf.Min(seg.End, src.length) : src.length;
                    float shift = cursor - seg.Start;
                    foreach (var b in AnimationUtility.GetCurveBindings(src))
                    {
                        if (b.isPPtrCurve) continue; // 对象引用曲线拼不了（包里的片段没有）
                        var curve = AnimationUtility.GetEditorCurve(src, b);
                        List<Keyframe> keys;
                        if (!curves.TryGetValue(b, out keys)) { keys = new List<Keyframe>(); curves[b] = keys; }
                        var part = new List<Keyframe>();
                        foreach (var k in curve.keys)
                        {
                            if (k.time < seg.Start - 1e-5f) continue;
                            if (k.time > end + 1e-5f) break;
                            part.Add(k);
                        }
                        if (part.Count > 0)
                        {
                            if (part[part.Count - 1].time < end - 1e-5f) part.Add(new Keyframe(end, curve.Evaluate(end)));
                            if (part[0].time > seg.Start + 1e-5f) part.Insert(0, new Keyframe(seg.Start, curve.Evaluate(seg.Start)));
                        }
                        for (int i = 0; i < part.Count; i++) { var k = part[i]; k.time += shift; part[i] = k; }
                        // 接缝：留前一节的末帧（这一节的首帧与它同一时刻、姿态相同）
                        if (!first && keys.Count > 0 && part.Count > 1) part.RemoveAt(0);
                        keys.AddRange(part);
                    }
                    if (!first) seams.Add(cursor);
                    cursor += end - seg.Start;
                    first = false;
                }
                foreach (var kv in curves)
                {
                    var keys = kv.Value;
                    foreach (var s in seams)
                    {
                        int i = keys.FindIndex(k => Mathf.Abs(k.time - s) < 1e-5f);
                        if (i < 0 || i + 1 >= keys.Count) continue;
                        float dt = keys[i + 1].time - keys[i].time;
                        float slope = dt > 1e-6f ? (keys[i + 1].value - keys[i].value) / dt : 0f;
                        var a = keys[i]; a.outTangent = slope; a.outWeight = 0f; a.weightedMode = WeightedMode.None; keys[i] = a;
                        var b2 = keys[i + 1]; b2.inTangent = slope; b2.inWeight = 0f; b2.weightedMode = WeightedMode.None; keys[i + 1] = b2;
                    }
                    AnimationUtility.SetEditorCurve(clip, kv.Key, new AnimationCurve(keys.ToArray()));
                }
                // 片段设置照抄源片段（2026-12-09 自检抓出的坑）：FBX 片段的根运动烘焙是「保持原始朝向 / 位置」
                // （keepOriginalOrientation / keepOriginalPositionY / XZ 勾着，loopBlend 同）。新建的 .anim 这些开关默认是关的，
                // 导入器会把 RootQ 曲线当成「要施加到身上的根旋转」——Animator 播的时候整个人侧转 90°（弓包瞄准姿态的
                // 根节点本来就是侧对着目标的），弓手朝侧面放箭；AnimationClip.SampleAnimation 不施加根旋转，用它验不出来。
                // 只有起止时间与循环标记按拼段改。
                var settings = AnimationUtility.GetAnimationClipSettings(settingsSource);
                settings.startTime = 0f;
                settings.stopTime = cursor;
                settings.loopTime = false;
                AnimationUtility.SetAnimationClipSettings(clip, settings);
                if (missing.Count > 0)
                {
                    sb.AppendLine("  [注意] " + c.Name + " 缺源片段 " + string.Join("，", missing.ToArray()) + "——没有落盘");
                    continue;
                }
                var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                if (existing != null)
                {
                    EditorUtility.CopySerialized(clip, existing);
                    EditorUtility.SetDirty(existing);
                    AssetDatabase.SaveAssetIfDirty(existing);
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate); // 重新导入才有肌肉片段数据（humanMotion）
                }
                else AssetDatabase.CreateAsset(clip, path);
                var saved = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                sb.AppendLine("  " + c.Name + "：" + string.Join(" + ", c.Parts.Select(p => p.Clip.Replace("A_POLY_", "") + "[" + p.Start.ToString("F3") + "–" + p.End.ToString("F3") + "]").ToArray())
                    + " → " + (saved == null ? "落盘失败" : saved.length.ToString("F3") + "s，曲线 " + AnimationUtility.GetCurveBindings(saved).Length + " 条，人形=" + saved.humanMotion)
                    + "，放箭帧 " + c.ContactSeconds.ToString("F3") + "s（" + c.Note + "）");
            }
            return sb.ToString();
        }

        /// <summary>按片段名找包里的源片段（不分在哪个 FBX；排除 __preview__ 副本）。拼段按片段名引用：
        /// 弓包里 Stand_Shoot_Only 和 Reload 同在一个 FBX 里，按文件名找会拿到整段。</summary>
        public static AnimationClip FindSourceClip(string clipName)
        {
            string path = FindSourceFile(clipName);
            if (path == null) return null;
            foreach (var o in AssetDatabase.LoadAllAssetRepresentationsAtPath(path))
            {
                var c = o as AnimationClip;
                if (c != null && c.name == clipName) return c;
            }
            return null;
        }

        /// <summary>含这个片段名的 FBX 路径；找不到返回 null。</summary>
        public static string FindSourceFile(string clipName)
        {
            foreach (var path in SyntyClipPaths())
            {
                foreach (var o in AssetDatabase.LoadAllAssetRepresentationsAtPath(path))
                {
                    var c = o as AnimationClip;
                    if (c != null && c.name == clipName) return path;
                }
            }
            return null;
        }

        // ------------------------------------------------------------------ 收集与归类

        /// <summary>Synty 包的片段 FBX：片段根下 Animations/ 里的。</summary>
        static IEnumerable<string> SyntyClipPaths() =>
            AssetDatabase.FindAssets("t:Model", new[] { ClipRoot })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) && p.Contains("/Animations/"));

        /// <summary>全部待归类的片段文件：Synty 包 = <see cref="SyntyClipPaths"/>；大型生物攻击包 = 原地目录里
        /// attack / defence 开头的（口径见 <see cref="BeastClipRoot"/>）；拼段 = <see cref="CompositeDir"/> 下的 .anim。</summary>
        static List<string> ClipPaths()
        {
            IEnumerable<string> beast = AssetDatabase.FindAssets("t:Model", new[] { BeastClipRoot })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)
                            && (Path.GetFileNameWithoutExtension(p).StartsWith("attack", StringComparison.Ordinal)
                                || Path.GetFileNameWithoutExtension(p).StartsWith("defence", StringComparison.Ordinal)));
            IEnumerable<string> composed = AssetDatabase.IsValidFolder(CompositeDir)
                ? AssetDatabase.FindAssets("t:AnimationClip", new[] { CompositeDir })
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .Where(p => p.EndsWith(".anim", StringComparison.OrdinalIgnoreCase))
                : Enumerable.Empty<string>();
            return SyntyClipPaths().Concat(beast).Concat(composed).OrderBy(p => p, StringComparer.Ordinal).ToList();
        }

        /// <summary>扫 <see cref="ClipPaths"/> 里的片段文件，按文件名归类（一个文件命中几条规则就出几个状态）；
        /// 攻击片段顺手取同 FBX 里的蓄力段/挥击段算倍速与起始偏移（拼段与大型生物攻击包没有分段，用规则/拼段定义里的实测接触帧）。</summary>
        static List<Entry> Collect(out List<string> unmatched, out List<string> problems)
        {
            unmatched = new List<string>();
            problems = new List<string>();
            var entries = new List<Entry>();
            foreach (var path in ClipPaths())
            {
                string file = Path.GetFileNameWithoutExtension(path);
                bool isComposite = path.StartsWith(CompositeDir + "/", StringComparison.Ordinal);
                Composite def = isComposite ? Composites.FirstOrDefault(c => c.Name == file) : null;
                bool matched = false;
                foreach (var rule in Rules)
                {
                    var match = rule.Re.Match(file);
                    if (!match.Success) continue;
                    matched = true;

                    // __preview__ 是导入器给检视面板生成的副本，不参与
                    var clips = isComposite ? new List<AnimationClip>()
                        : AssetDatabase.LoadAllAssetRepresentationsAtPath(path).OfType<AnimationClip>()
                            .Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal)).ToList();
                    // 主片段：拼段文件整份就是一段；其余 = 与文件同名者；大型生物攻击包的文件名比片段名多一个
                    // _inplace 后缀，去掉后缀再对一次；都没有则最长的一段（攻击 FBX 的完整段最长，蓄力/挥击/收势都是它的子段）
                    AnimationClip windUp = null, hitSeg = null;
                    bool measured = rule.ContactSeconds.HasValue || def != null;
                    if (rule.Kind == Kind.Attack && !measured)
                    {
                        windUp = clips.FirstOrDefault(c => c.name.IndexOf("WindUp", StringComparison.OrdinalIgnoreCase) >= 0);
                        hitSeg = clips.FirstOrDefault(c => c != windUp && c.name.IndexOf("Hit", StringComparison.OrdinalIgnoreCase) >= 0);
                    }
                    AnimationClip clip = isComposite ? AssetDatabase.LoadAssetAtPath<AnimationClip>(path)
                        : clips.FirstOrDefault(c => c.name == file)
                        ?? clips.FirstOrDefault(c => c.name == file.Replace("_inplace", ""))
                        ?? clips.Where(c => c != windUp && c != hitSeg).OrderByDescending(c => c.length).FirstOrDefault();
                    if (clip == null) { problems.Add("主片段缺失 " + path); continue; }
                    if (!clip.humanMotion) { problems.Add("非 Humanoid 片段 " + path); continue; }

                    string pack = "Other";
                    foreach (var p in PackOrder) if (path.Contains("/Sources/" + p + "/")) pack = p;
                    if (path.StartsWith(BeastClipRoot + "/", StringComparison.Ordinal)) pack = BeastPack;
                    if (isComposite) pack = CompositePack;
                    string style = rule.StyleSuffix ? match.Groups[match.Groups.Count - 1].Value : "";
                    var e = new Entry
                    {
                        File = path, ClipName = clip.name, Clip = clip, Kind = rule.Kind, Loop = rule.Loop,
                        Pack = pack, Family = rule.Family, Style = style,
                        StateName = rule.Kind + "_" + rule.Family + "_" + rule.Variant(match) + (style.Length > 0 ? "_" + style : ""),
                        ContactLimb = rule.ContactLimb, ContactMode = rule.ContactMode,
                    };
                    if (rule.Kind == Kind.Attack)
                    {
                        // 接触帧：有分段的 = 蓄力段末 + 挥击段的一半；没分段的（大型生物攻击包/拼段）由规则或拼段定义按实测指定
                        float contact;
                        if (def != null)
                        {
                            contact = def.ContactSeconds;
                            e.ContactLimb = def.ContactLimb; e.ContactMode = def.ContactMode;
                            e.Note = def.Note + "；接触帧=拼段定义 " + contact.ToString("F3") + "s";
                        }
                        else if (rule.ContactSeconds.HasValue)
                        {
                            contact = rule.ContactSeconds.Value;
                            e.Note = "接触帧=规则指定 " + contact.ToString("F2") + "s";
                        }
                        else
                        {
                            contact = (windUp != null ? windUp.length : 0f) + (hitSeg != null ? hitSeg.length * ContactHitShare : 0f);
                            if (windUp == null) problems.Add("攻击片段缺蓄力段（按无蓄力处理）" + file);
                            e.Note = "蓄力=" + (windUp != null ? windUp.length : 0f).ToString("F2") + "s 挥击=" + (hitSeg != null ? hitSeg.length : 0f).ToString("F2") + "s";
                        }
                        e.Contact = contact;
                        HumanoidAnimTuning.AttackTiming(contact, clip.length, out e.Speed, out e.CycleOffset);
                        e.Note += " speed=" + e.Speed.ToString("F2") + "x 起点=" + (e.CycleOffset * clip.length).ToString("F2") + "s";
                    }
                    else if (rule.Kind == Kind.Death)
                    {
                        e.Speed = HumanoidAnimTuning.DeathSpeed(clip.length);
                        e.Note = "speed=" + e.Speed.ToString("F2") + "x";
                    }
                    entries.Add(e);
                }
                if (!matched) unmatched.Add(path);
            }

            foreach (var g in entries.GroupBy(e => e.StateName).Where(g => g.Count() > 1)) problems.Add("状态名重复 " + g.Key);
            // 同一段片段出多个状态是允许的（一个文件命中多条规则）；不同文件共用片段名才是问题（状态表按片段名校验时长）
            foreach (var g in entries.GroupBy(e => e.ClipName).Where(g => g.Select(e => e.File).Distinct().Count() > 1))
                problems.Add("片段名被多个文件共用 " + g.Key + "（状态表按片段名校验，时长不同即有一行失效）");
            // 拼段的源片段自己不出状态（已经拼进 CompositeDir 的 .anim），不算未归类
            var compositeSources = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in Composites)
                foreach (var seg in c.Parts)
                {
                    string p = FindSourceFile(seg.Clip);
                    if (p != null) compositeSources.Add(p);
                }
            unmatched.RemoveAll(p => compositeSources.Contains(p));
            return entries;
        }

        /// <summary>片段的循环标记按归类表置位（待机/走跑 = 循环；攻击/防御/受击/死亡/小动作 = 不循环；与包内标记
        /// 一致时不动、不重导入）。2026-12-13 修：ModelImporter.clipAnimations 每次读到的都是一份拷贝（数组和新对象），
        /// 只改元素不整组写回 = 只改了拷贝——旧写法照样报「改写并重导入」但标记原样（给防御片段去掉循环标记时实测抓出；
        /// 此前库内片段的标记早已与归类表一致，所以一直没露出来）。</summary>
        static string ApplyLoops(List<Entry> entries)
        {
            var dirty = new Dictionary<string, ModelImporter>();
            foreach (var e in entries)
            {
                var mi = AssetImporter.GetAtPath(e.File) as ModelImporter;
                if (mi == null) continue;
                var clipAnims = mi.clipAnimations; // 拷贝：改完必须写回（同一文件命中多条规则时逐条读—改—写回）
                bool changed = false;
                foreach (var ca in clipAnims)
                {
                    if (ca.name != e.ClipName || ca.loopTime == e.Loop) continue;
                    ca.loopTime = e.Loop;
                    changed = true;
                }
                if (!changed) continue;
                mi.clipAnimations = clipAnims;
                dirty[e.File] = mi;
            }
            if (dirty.Count == 0) return "[HumanoidBattleAnim] 循环标记：与归类表一致，0 个 FBX 需要重导入\n";
            foreach (var kv in dirty)
            {
                kv.Value.SaveAndReimport();
                // 重导入后片段对象换了：重新取
                foreach (var e in entries)
                {
                    if (e.File != kv.Key) continue;
                    foreach (var o in AssetDatabase.LoadAllAssetRepresentationsAtPath(kv.Key))
                    {
                        var c = o as AnimationClip;
                        if (c != null && c.name == e.ClipName) e.Clip = c;
                    }
                }
            }
            return "[HumanoidBattleAnim] 循环标记：改写并重导入 " + dirty.Count + " 个 FBX\n";
        }

        // ------------------------------------------------------------------ 生成控制器 + 状态表

        static string BuildController(List<Entry> entries, List<string> unmatched, List<string> problems)
        {
            if (entries.Count == 0) return "[HumanoidBattleAnim] ABORT：没有可用的战斗片段\n";
            // 原地重建（不删不建）：控制器 GUID 不变，模型上挂着的引用不断——重跑后不必全库重挂。
            // 已有的状态全部删掉再按归类表加（第 0 层平铺，没有过渡/子状态机可留）
            Directory.CreateDirectory(Path.GetDirectoryName(ControllerPath));
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath)
                ?? AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            var sm = ctrl.layers[0].stateMachine;
            foreach (var tr in sm.anyStateTransitions) sm.RemoveAnyStateTransition(tr);
            foreach (var tr in sm.entryTransitions) sm.RemoveEntryTransition(tr);
            var oldStates = sm.states;
            sm.defaultState = null;
            foreach (var s in oldStates) sm.RemoveState(s.state);

            // 固定次序：分组（KindOrder）→ 状态名——控制器与状态表同序，重跑结果稳定
            var ordered = entries.OrderBy(e => Array.IndexOf(KindOrder, e.Kind)).ThenBy(e => e.StateName, StringComparer.Ordinal).ToList();
            AnimatorState firstIdle = null;
            var table = new HumanoidAnimTableRoot
            {
                controller = Path.GetFileNameWithoutExtension(ControllerPath),
                impactLead = HumanoidAnimTuning.ImpactLeadSeconds, // 编舞器按它等命中，与下面的倍速/偏移同批生成
                generatedNote = "HumanoidBattleAnimBuilder 生成，勿手改；增减片段改工具归类表后重跑",
            };
            var sb = new StringBuilder();
            sb.AppendLine("[HumanoidBattleAnim] 控制器 " + ControllerPath + "：");
            foreach (var group in ordered.GroupBy(e => e.Kind))
            {
                int row = Array.IndexOf(KindOrder, group.Key);
                sb.AppendLine("  " + group.Key + " ×" + group.Count());
                int col = 0;
                foreach (var e in group)
                {
                    // 状态机视图里按组排成一行（只是看着清楚，运行时不读坐标）
                    var st = sm.AddState(e.StateName, new Vector3(220f + 200f * col++, -80f - 90f * row));
                    st.motion = e.Clip;
                    st.speed = e.Speed;
                    // 起始偏移不烘进状态（保持 0）：驱动器起播时按表带入 CrossFade 的 normalizedTimeOffset，烘了会叠两遍
                    if (e.Kind == Kind.Idle && firstIdle == null) firstIdle = st;
                    table.states.Add(new HumanoidAnimStateRow
                    {
                        name = e.StateName, clip = e.Clip.name, family = e.Family, len = e.Clip.length,
                        speed = e.Speed, offset = e.CycleOffset, loop = e.Clip.isLooping, style = e.Style, pack = e.Pack,
                    });
                    sb.AppendLine("    " + e.StateName.PadRight(34) + " 片段=" + e.Clip.name.PadRight(40) + " len=" + e.Clip.length.ToString("F2")
                        + "s 实播=" + e.RealLength.ToString("F2") + "s loop=" + e.Clip.isLooping + (e.Note.Length > 0 ? "  " + e.Note : ""));
                }
            }
            sm.defaultState = firstIdle;
            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssetIfDirty(ctrl); // 只存这一个（SaveAssets 会把并行会话的脏资产一并落盘）

            // 状态表（驱动器的运行时状态清单）——与控制器同批落盘
            Directory.CreateDirectory(Path.GetDirectoryName(TablePath));
            File.WriteAllText(TablePath, TideJson.ToJson(table, true), new UTF8Encoding(false));
            AssetDatabase.ImportAsset(TablePath);
            sb.AppendLine("  状态表 " + TablePath + "：" + table.states.Count + " 行");
            if (unmatched.Count > 0)
            {
                sb.AppendLine("  未归类（不进控制器）" + unmatched.Count + " 个：");
                foreach (var u in unmatched) sb.AppendLine("    " + u);
            }
            foreach (var p in problems) sb.AppendLine("  [注意] " + p);
            WriteReport(sb.ToString());
            return sb.ToString();
        }

        static void WriteReport(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text, new UTF8Encoding(false));
        }

        // ------------------------------------------------------------------ 自检

        /// <summary>自检（不改资产）：①表↔控制器一致 ②起始偏移实参口径 ③过渡时长口径
        /// ④接触帧对拍（提前量到时片内时间=接触帧）⑤驱动器状态机（攻击/受击→回待机、死亡定格、
        /// 复活立切回待机、重复 Breath 不重启、头注视不累积、召唤不做动作）⑥走跑/暂停/小动作/攻击不连续重复/倒地只落一次
        /// ⑦分套与性别（女模型、怪物体型模型的池读数）+ 武器 → 攻击池/待机套（弓男女各一 = 持弓待机、没有小动作、
        /// 攻击池为空；法杖 = 普通持械待机、攻击池为空；拳脚 = 大体形怪物只播巨兽套 Beast）+ 持握攻击（弓/法杖攻击
        /// 不播片段、不前扑、打断小动作回持握待机；2026-12-09 晚用户定案）+ 备用拼段在位
        /// + 接触帧复核（大型生物攻击包与拼段的实测接触帧，重新采样片段核对）
        /// ⑧分流对账 / 命中提前量口径 ⑨附属程序动画（翅膀/尾巴：自动运行、不随动作变、
        /// 暂停冻结、倒地收敛、还原写回 rest）⑩定向受击/倒地（受击片段的击退方向背离状态名读出的来向——两个包的
        /// 字母含义相反，按片段实测复核；死亡片段左右挨打往对侧倒、背后挨打髋先前冲；方位换算与状态名读法的边界；
        /// 驱动器四向选招、倒地沿用来向、来向记忆过期/复活回落整池）。
    /// ⑪ 防御（2026-12-13 守卫赴挡改播防御片段）：状态表里防御状态不循环、原速无偏移；按片段实测保持段罩住编舞的
    /// 命中时点（赴挡就位窗口 + 命中提前量）、首末帧同姿；驱动器防御 → Guard_ 态、命中时点仍在该态、受击能打断、
    /// 两段都用到且不连续重复。
        /// （非人形程序动画〔目录驱动的 MonsterRigAnimator〕已于 2026-12-13 退役：归档 我的程序动画.unitypackage 后
        /// 从工程移除，它的回归项与「定向受击不分方向」探针一并删除；人形攻击前扑仍走保留下来的根反应模块 RootIdleModule。）
        /// 预览场景里对临时实例做编辑器内播放（Animator.Update 逐帧推进 + 驱动器 Step），全部是数据断言；
        /// 改节拍常量/片段后复验用。</summary>
        public static string SelfCheck()
        {
            var sb = new StringBuilder("[HumanoidBattleAnim] 自检（不改资产）\n");
            int fails = 0;
            void Check(bool ok, string line)
            {
                if (!ok) fails++;
                sb.Append(ok ? "  [PASS] " : "  [FAIL] ").Append(line).Append('\n');
            }

            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            var table = File.Exists(TablePath) ? TideJson.FromJson<HumanoidAnimTableRoot>(File.ReadAllText(TablePath)) : null;
            if (ctrl == null || table == null || table.states.Count == 0)
                return "[HumanoidBattleAnim] ABORT：控制器或状态表缺失，先跑 1 重建战斗控制器和状态表\n";

            // ① 表 ↔ 控制器
            var states = new Dictionary<string, AnimatorState>();
            foreach (var cs in ctrl.layers[0].stateMachine.states) states[cs.state.name] = cs.state;
            int missing = 0, wrongClip = 0, wrongSpeed = 0, bakedOffset = 0;
            foreach (var row in table.states)
            {
                AnimatorState st;
                if (!states.TryGetValue(row.name, out st)) { missing++; continue; }
                var clip = st.motion as AnimationClip;
                if (clip == null || clip.name != row.clip || Mathf.Abs(clip.length - row.len) > 0.01f) wrongClip++;
                if (Mathf.Abs(st.speed - row.speed) > 1e-4f) wrongSpeed++;
                if (Mathf.Abs(st.cycleOffset) > 1e-6f) bakedOffset++;
            }
            Check(missing == 0 && states.Count == table.states.Count,
                "① 状态一一对应：表 " + table.states.Count + " 行 / 控制器 " + states.Count + " 个状态（表里有控制器没有 " + missing + "）");
            Check(table.controller == ctrl.name, "① 状态表 controller=" + table.controller + " ↔ 控制器 " + ctrl.name);
            Check(wrongClip == 0, "① 状态的片段名与时长和表一致（不符 " + wrongClip + "）");
            Check(wrongSpeed == 0, "① 状态倍速和表一致（不符 " + wrongSpeed + "）");
            Check(bakedOffset == 0, "① 起始偏移不烘进状态（由驱动器起播时带入，烘了会叠两遍；烘了 " + bakedOffset + " 个）");
            Check(Mathf.Abs(table.impactLead - HumanoidAnimTuning.ImpactLeadSeconds) < 1e-4f,
                "① 状态表命中提前量 " + table.impactLead.ToString("F2") + "s = 当前常量 " + HumanoidAnimTuning.ImpactLeadSeconds.ToString("F2")
                + "s（不等=改了常量没重跑 1）");
            foreach (var g in table.states.GroupBy(r => r.name.Split('_')[0]).OrderBy(g => g.Key, StringComparer.Ordinal))
                sb.Append("    ").Append(g.Key).Append(" ×").Append(g.Count()).Append('\n');

            // ②③④ 编辑器内播放： Animator.Play/CrossFade 的口径实测 + 接触帧对拍
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            try
            {
                const string sampleName = "SM_Chr_Chief_01_Black"; // 剑包站立待机套的男模型
                string samplePath = FindModelPath(sampleName) ?? FirstHumanoidPath();
                var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(samplePath), scene);
                var an = go.GetComponent<Animator>();
                an.applyRootMotion = false;
                an.cullingMode = AnimatorCullingMode.AlwaysAnimate; // 预览场景没相机：不离屏剔除
                an.enabled = true;
                an.Rebind();
                Check(an.runtimeAnimatorController == ctrl, "样本 " + Path.GetFileNameWithoutExtension(samplePath) + " 的 Animator 挂着 " + ctrl.name);

                string fam = HumanoidUnitAnimator.InferIdleFamily(go.name);
                var baseIdle = table.states.FirstOrDefault(r => r.name.StartsWith("Idle_") && r.family == fam) ?? table.states.First(r => r.name.StartsWith("Idle_"));
                int idleHash = Animator.StringToHash(baseIdle.name);
                var probe = table.states.First(r => r.name.StartsWith("Attack_") && r.len > 0.4f && r.len < 1.2f && r.offset <= 0f);
                int probeHash = Animator.StringToHash(probe.name);

                // ② 起始偏移实参口径（隔离探针 2026-12-09 实测，这里在库内真模型上复验）：
                //    归一化版 CrossFade 第 4 参=片段归一化偏移（循环/非循环都是）；FixedTime 版=状态秒（片段秒÷倍速）
                an.Play(probeHash, 0, 0.2f); an.Update(0f); an.Update(0f);
                float ntPlay = an.GetCurrentAnimatorStateInfo(0).normalizedTime;
                Check(Mathf.Abs(ntPlay - 0.2f) < 0.03f, "② Play(非循环片段, 0.2) 起播=" + ntPlay.ToString("F3") + "（归一化，期望 0.200）");
                an.Play(idleHash, 0, 0.37f); an.Update(0f); an.Update(0f);
                float ntLoop = an.GetCurrentAnimatorStateInfo(0).normalizedTime % 1f;
                Check(Mathf.Abs(ntLoop - 0.37f) < 0.03f, "② Play(循环待机, 0.37) 起播相位=" + ntLoop.ToString("F3") + "（归一化相位）");
                an.Play(idleHash, 0, 0f); an.Update(0f);
                an.CrossFade(probeHash, 0.05f, 0, 0.3f); an.Update(0f);
                var nxt = an.GetNextAnimatorStateInfo(0);
                Check(nxt.shortNameHash == probeHash && Mathf.Abs(nxt.normalizedTime - 0.3f) < 0.03f,
                    "② CrossFade(非循环, 第 4 参=0.3) 目标态起播=" + nxt.normalizedTime.ToString("F3") + "（归一化，期望 0.300）");
                an.Play(idleHash, 0, 0f); an.Update(0f);
                float offStateSec = 0.3f * probe.len / probe.speed;
                an.CrossFadeInFixedTime(probeHash, 0.08f, 0, offStateSec); an.Update(0f);
                nxt = an.GetNextAnimatorStateInfo(0);
                Check(nxt.shortNameHash == probeHash && Mathf.Abs(nxt.normalizedTime - 0.3f) < 0.03f,
                    "② CrossFadeInFixedTime(非循环, 第 4 参=0.3×片长÷倍速=" + offStateSec.ToString("F3") + "s) 目标态起播=" + nxt.normalizedTime.ToString("F3")
                    + "（期望 0.300）——驱动器 OffsetArg 的前提");

                // ③ 过渡时长：FixedTime 版即秒（归一化版以出发态时长为基准，出发态随情境变，驱动器不用）
                const float dtF = 1f / 240f;
                an.Play(idleHash, 0, 0f); an.Update(0f);
                an.CrossFadeInFixedTime(probeHash, 0.08f, 0, 0f); an.Update(0f);
                int frames = 0;
                while (an.IsInTransition(0) && frames < 600) { an.Update(dtF); frames++; }
                float fadeSec = frames * dtF;
                Check(Mathf.Abs(fadeSec - 0.08f) <= dtF * 2.5f,
                    "③ CrossFadeInFixedTime 过渡 0.08s 实测 " + fadeSec.ToString("F3") + "s（待机→攻击，倍速 " + probe.speed.ToString("F2") + "）");
                an.Play(probeHash, 0, 0f); an.Update(0f);
                an.CrossFadeInFixedTime(idleHash, 0.25f, 0, 0f); an.Update(0f);
                frames = 0;
                while (an.IsInTransition(0) && frames < 600) { an.Update(dtF); frames++; }
                fadeSec = frames * dtF;
                Check(Mathf.Abs(fadeSec - 0.25f) <= dtF * 2.5f, "③ CrossFadeInFixedTime 过渡 0.25s 实测 " + fadeSec.ToString("F3") + "s（攻击→待机）");

                // ④ 接触帧对拍：按驱动器口径起播，推进一个命中提前量，片内时间应=接触帧
                var entries = Collect(out _, out _);
                float maxErr = 0f; string worst = ""; int tested = 0;
                foreach (var e in entries.Where(x => x.Kind == Kind.Attack))
                {
                    var row = table.states.FirstOrDefault(r => r.name == e.StateName);
                    if (row == null) continue;
                    an.Play(idleHash, 0, 0f); an.Update(0f);
                    an.CrossFadeInFixedTime(Animator.StringToHash(row.name), 0.08f, 0, row.offset * row.len / row.speed);
                    an.Update(0f);
                    int n = Mathf.RoundToInt(table.impactLead / dtF);
                    for (int i = 0; i < n; i++) an.Update(dtF);
                    var cur = an.GetCurrentAnimatorStateInfo(0);
                    if (cur.shortNameHash != Animator.StringToHash(row.name)) { maxErr = 99f; worst = row.name + "（提前量到时还没进入攻击态）"; continue; }
                    float err = Mathf.Abs(cur.normalizedTime * row.len - e.Contact);
                    tested++;
                    if (err > maxErr) { maxErr = err; worst = row.name; }
                }
                Check(tested > 0 && maxErr <= 0.02f + dtF * 2.2f,
                    "④ 接触帧对拍：提前量 " + table.impactLead.ToString("F2") + "s 到时，" + tested + " 个攻击片段的片内时间=接触帧（最大误差 "
                    + maxErr.ToString("F3") + "s @ " + worst + "）");

                // ⑤ 驱动器状态机
                const float dt = 1f / 60f;
                var drv = go.AddComponent<HumanoidUnitAnimator>();
                drv.Play(MonsterAction.Breath); // 编辑模式不跑 OnEnable：经 Play 触发就绪
                sb.Append("    样本读数 ").Append(drv.DebugSummary).Append('\n');
                Check(Mathf.Abs(drv.ImpactLeadSeconds - table.impactLead) < 1e-4f, "⑤ 驱动器自报命中提前量 " + drv.ImpactLeadSeconds.ToString("F2") + "s");
                bool atIdle()
                {
                    var c = an.GetCurrentAnimatorStateInfo(0);
                    return c.shortNameHash == idleHash && !an.IsInTransition(0);
                }
                void Advance(int n)
                {
                    for (int i = 0; i < n; i++) { an.Update(dt); drv.Step(dt); }
                }
                Func<float> backToIdle = () =>
                {
                    int guard = 0;
                    float tBack = -1f;
                    while (tBack < 0f && guard++ < 900) { Advance(1); if (atIdle()) tBack = guard * dt; }
                    return tBack;
                };
                foreach (var act in new[] { MonsterAction.Attack, MonsterAction.Hit, MonsterAction.Guard })
                {
                    drv.Play(act);
                    string stateName = drv.CurrentStateName;
                    var row = table.states.FirstOrDefault(r => r.name == stateName);
                    // 一次性动作各自的状态名前缀（防御是 2026-12-13 加的一组，同属「播完回待机」）
                    string actPrefix = act == MonsterAction.Attack ? "Attack_" : act == MonsterAction.Hit ? "Hit_" : "Guard_";
                    if (row == null) { Check(false, "⑤ " + act + " 后当前状态 " + stateName + " 不在状态表"); continue; }
                    float real = row.len * (1f - row.offset) / row.speed;
                    float tBack = backToIdle();
                    Check(stateName.StartsWith(actPrefix, StringComparison.Ordinal)
                          && tBack >= real - 0.02f && tBack <= real + 0.26f + 0.1f,
                        "⑤ " + act + " → " + stateName + "（实播 " + real.ToString("F2") + "s + 回待机过渡 0.25s），实测 " + tBack.ToString("F2") + "s 回到待机");
                }
                drv.Play(MonsterAction.FallDown);
                string deathName = drv.CurrentStateName;
                float hold = drv.DeathHoldSeconds;
                Advance(Mathf.CeilToInt((hold + 0.6f) / dt));
                var dc = an.GetCurrentAnimatorStateInfo(0);
                Check(drv.Fallen && deathName.StartsWith("Death_", StringComparison.Ordinal)
                          && dc.shortNameHash == Animator.StringToHash(deathName) && dc.normalizedTime >= 1f,
                    "⑤ FallDown → " + deathName + "：驻留 " + hold.ToString("F2") + "s 后仍定格在片尾（没循环、没回待机）");
                drv.Revive();
                Advance(2); // 不做复活动作（2026-12-09 用户定案）：Play 立切，两帧求值后就该停在待机，没有过渡
                Check(!drv.Fallen && atIdle(), "⑤ Revive → 立即回待机（不做复活动作：无过渡）");
                float nt0 = an.GetCurrentAnimatorStateInfo(0).normalizedTime;
                drv.Play(MonsterAction.Breath); drv.Play(MonsterAction.Breath);
                Check(Mathf.Abs(an.GetCurrentAnimatorStateInfo(0).normalizedTime - nt0) < 1e-4f && atIdle(), "⑤ 重复 Play(Breath) 不重启待机循环");

                // 头注视：先暂停动画（speed=0）冻结片段自身的头部运动，剩下的变化只可能来自注视
                drv.Play(MonsterAction.Pause);
                Advance(2);
                var head = an.GetBoneTransform(HumanBodyBones.Head);
                if (head == null) Check(false, "⑤ 取不到头骨（HumanBodyBones.Head）");
                else
                {
                    Quaternion q0 = head.localRotation;
                    Vector3 target = go.transform.TransformPoint(new Vector3(3f, 1.5f, 2f)); // 右前方
                    drv.SetLookTarget(() => target);
                    Advance(90); Quaternion qA = head.localRotation;
                    Advance(90); Quaternion qB = head.localRotation;
                    Check(Quaternion.Angle(q0, qA) > 3f, "⑤ 头注视：目标在右前方，头骨转开 " + Quaternion.Angle(q0, qA).ToString("F1") + "°");
                    Check(Quaternion.Angle(qA, qB) < 0.5f, "⑤ 头注视不逐帧累积（再过 1.5s 偏转变化 " + Quaternion.Angle(qA, qB).ToString("F2") + "°）");
                    drv.SetLookTarget(null);
                    Advance(90);
                    Check(Quaternion.Angle(q0, head.localRotation) < 1.5f, "⑤ 撤销目标后头回正（残余 " + Quaternion.Angle(q0, head.localRotation).ToString("F2") + "°）");
                }
                drv.Play(MonsterAction.Breath);

                // 召唤现身不做动作（2026-12-09 用户定案：战场有粒子演出）：1s 内根位姿不得变化
                Vector3 restPos = go.transform.localPosition, restScale = go.transform.localScale;
                bool still = true;
                drv.PlaySummonPop();
                for (int i = 0; i < 60; i++)
                {
                    Advance(1);
                    if ((go.transform.localPosition - restPos).magnitude > 1e-5f
                        || (go.transform.localScale - restScale).magnitude > 1e-5f) still = false;
                }
                Check(still, "⑤ 召唤现身不做动作：1s 内根位置/缩放不变");

                // ⑥ 走跑 / 暂停 / 小动作 / 攻击不连续重复 / 倒地只落一次
                drv.Play(MonsterAction.Walk);
                Advance(30);
                Check(drv.CurrentStateName.StartsWith("Walk_", StringComparison.Ordinal) && drv.CurrentAction == MonsterAction.Walk
                          && an.GetCurrentAnimatorStateInfo(0).shortNameHash == Animator.StringToHash(drv.CurrentStateName),
                    "⑥ Walk → " + drv.CurrentStateName);
                drv.Play(MonsterAction.Breath);
                Advance(45);
                Check(atIdle(), "⑥ 走跑后 Play(Breath) 回待机");
                drv.Play(MonsterAction.Pause);
                Advance(2);
                float ntP = an.GetCurrentAnimatorStateInfo(0).normalizedTime;
                Advance(30);
                Check(drv.CurrentAction == MonsterAction.Pause && Mathf.Abs(an.GetCurrentAnimatorStateInfo(0).normalizedTime - ntP) < 1e-4f,
                    "⑥ Pause 冻结（1.5s 内待机相位不变）");
                drv.Play(MonsterAction.Breath);
                Advance(30);
                Check(drv.CurrentAction == MonsterAction.Breath && an.GetCurrentAnimatorStateInfo(0).normalizedTime > ntP && atIdle(), "⑥ Pause 后 Play(Breath) 恢复");
                // 小动作：把计时器拨到已到期，接下来应插入本单位待机同套的小动作，播完回待机
                typeof(HumanoidUnitAnimator).GetField("_nextFidget", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .SetValue(drv, Time.time - 1f);
                Advance(3);
                string fid = drv.CurrentStateName;
                var fidRow = table.states.FirstOrDefault(r => r.name == fid);
                Check(fidRow != null && fid.StartsWith("Fidget_" + baseIdle.family + "_", StringComparison.Ordinal),
                    "⑥ 小动作到期 → " + fid + "（待机同套 " + baseIdle.family + "）");
                float fidReal = fidRow != null ? fidRow.len * (1f - fidRow.offset) / fidRow.speed : 99f;
                float fBack = backToIdle();
                Check(fBack >= fidReal - 0.02f && fBack <= fidReal + 0.3f + 0.15f,
                    "⑥ 小动作 " + fid + "（实播 " + fidReal.ToString("F2") + "s + 回待机过渡 0.3s），实测 " + fBack.ToString("F2") + "s 回到待机");
                string prevAttack = ""; bool repeated = false, notIdle = false, badKind = false;
                var seen = new HashSet<string>();
                for (int i = 0; i < 12; i++)
                {
                    if (!atIdle()) notIdle = true;
                    drv.Play(MonsterAction.Attack);
                    string a = drv.CurrentStateName;
                    var aRow = table.states.FirstOrDefault(r => r.name == a);
                    if (aRow == null || !a.StartsWith("Attack_", StringComparison.Ordinal)) { badKind = true; break; }
                    if (a == prevAttack) repeated = true;
                    prevAttack = a;
                    seen.Add(a);
                    Advance(Mathf.CeilToInt((aRow.len * (1f - aRow.offset) / aRow.speed + 0.45f) / dt));
                }
                Check(!badKind && !repeated && !notIdle, "⑥ 攻击连打 12 次：每次都是攻击态、不与上一招相同、打完先回待机（用到 " + seen.Count + " 招）");
                drv.Play(MonsterAction.FallDown);
                string d1 = drv.CurrentStateName;
                Advance(20);
                drv.Play(MonsterAction.FallDown);
                Check(drv.Fallen && drv.CurrentStateName == d1 && an.GetCurrentAnimatorStateInfo(0).shortNameHash == Animator.StringToHash(d1),
                    "⑥ 倒地中重复 FallDown 不换片段（" + d1 + "）");
                drv.Revive();
                Advance(45);

                // ⑦ 分套与性别：女模型 / 怪物体型模型按名推断后的池读数（攻击数后面可能跟武器标记——剑样本后面是
                //    「攻击10」；拿法杖的女巫是「攻击0(持握站立)」；拳脚样本是「攻击8(巨兽)」——所以攻击数与后面的读数分开对）
                foreach (var pair in new[]
                {
                    Tuple.Create("SM_Chr_Witch_Female_01", "Femn", "Sword", "Idle_Sword_Base", "/攻击0" + HumanoidAnimTuning.HoldAttackTag, true),
                    Tuple.Create("SM_Chr_Ghoul_01", "Masc", "Gbl", "Idle_Gbl_Standing", "/攻击10", false),
                })
                {
                    string pp = FindModelPath(pair.Item1);
                    if (pp == null) { Check(false, "⑦ 样本模型缺失 " + pair.Item1); continue; }
                    var g2 = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(pp), scene);
                    var d2 = g2.AddComponent<HumanoidUnitAnimator>();
                    d2.Play(MonsterAction.Breath);
                    sb.Append("    样本读数 ").Append(d2.DebugSummary).Append('\n');
                    Check(d2.Style == pair.Item2 && d2.IdleFamily == pair.Item3 && d2.CurrentStateName == pair.Item4
                              && d2.DebugSummary.Contains(pair.Item5) && d2.DebugSummary.Contains("/受击15/死亡9/走跑3")
                              && d2.HoldsWhenAttacking == pair.Item6,
                        "⑦ " + pair.Item1 + " → " + d2.Style + "/" + d2.IdleFamily + "，当前 " + d2.CurrentStateName
                              + "（持握攻击=" + d2.HoldsWhenAttacking + "）");
                }

                // 武器 → 攻击池 / 待机套 + 持握攻击（2026-12-09 用户定案「攻击动作要和武器相符」；当晚晚些定案：
                // 弓/法杖攻击不播片段——原地转向目标、保持持握站立，攻击表现交给粒子）：弓男女各一、法杖一
                foreach (var s in new[]
                {
                    Tuple.Create("SM_Chr_Hunter_Male_01", WeaponKind.Bow, "Masc", HumanoidAnimTuning.BowFamily, "Idle_Bow_Base_Masc",
                        "/小动作0/攻击0" + HumanoidAnimTuning.HoldAttackTag + "/受击15/死亡9/走跑3"),
                    Tuple.Create("SM_Chr_Hunter_Female_01_DarkFantasy", WeaponKind.Bow, "Femn", HumanoidAnimTuning.BowFamily, "Idle_Bow_Base_Femn",
                        "/小动作0/攻击0" + HumanoidAnimTuning.HoldAttackTag + "/受击15/死亡9/走跑3"),
                    Tuple.Create("SM_Chr_Mage_01", WeaponKind.Staff, "Masc", "Sword", "Idle_Sword_Base",
                        "/小动作3/攻击0" + HumanoidAnimTuning.HoldAttackTag + "/受击15/死亡9/走跑3"),
                })
                {
                    string sp = FindModelPath(s.Item1);
                    if (sp == null) { Check(false, "⑦ 样本模型缺失 " + s.Item1); continue; }
                    var g4 = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(sp), scene);
                    var a4 = g4.GetComponent<Animator>();
                    a4.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    a4.enabled = true;
                    var d4 = g4.AddComponent<HumanoidUnitAnimator>();
                    d4.Play(MonsterAction.Breath);
                    sb.Append("    样本读数 ").Append(d4.DebugSummary).Append('\n');
                    Check(d4.Weapon == s.Item2 && d4.Style == s.Item3 && d4.IdleFamily == s.Item4 && d4.CurrentStateName == s.Item5
                              && d4.DebugSummary.Contains(s.Item6),
                        "⑦ " + s.Item1 + " → 武器 " + d4.WeaponLabel + "，" + d4.IdleFamily + " 待机套，当前 " + d4.CurrentStateName
                        + "（期望 " + HumanoidAnimTuning.KindLabel(s.Item2) + " / " + s.Item5 + "）");

                    // 持握攻击：攻击不播片段、不前扑——连打 6 次，每一拍里 Animator 都停在待机那个持握站姿（一帧都不进
                    // 攻击/受击/死亡态），根位姿不变；正插着待机小动作的要被打断回待机（弓手没有小动作，这步自然空过）
                    Action<int> advance4 = n => { for (int i = 0; i < n; i++) { a4.Update(dt); d4.Step(dt); } };
                    advance4(20); // 待机过渡走完
                    int idleHash4 = Animator.StringToHash(d4.CurrentStateName);
                    Func<bool> inIdle4 = () => a4.IsInTransition(0)
                        ? a4.GetCurrentAnimatorStateInfo(0).shortNameHash == idleHash4 && a4.GetNextAnimatorStateInfo(0).shortNameHash == idleHash4
                        : a4.GetCurrentAnimatorStateInfo(0).shortNameHash == idleHash4;
                    Vector3 rootPos4 = g4.transform.localPosition;
                    Quaternion rootRot4 = g4.transform.localRotation;
                    typeof(HumanoidUnitAnimator).GetField("_nextFidget", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                        .SetValue(d4, Time.time - 1f);
                    advance4(3);
                    bool fidget4 = d4.CurrentStateName.StartsWith("Fidget_", StringComparison.Ordinal);
                    bool held4 = d4.HoldsWhenAttacking;
                    for (int i = 0; i < 6; i++)
                    {
                        d4.Play(MonsterAction.Attack);
                        if (d4.CurrentStateName != s.Item5) held4 = false; // 读数立刻是持握待机
                        advance4(Mathf.RoundToInt(0.3f / dt)); // 命中提前量那一拍
                        if (!inIdle4()) held4 = false;
                    }
                    bool rootStill4 = (g4.transform.localPosition - rootPos4).magnitude < 1e-5f && Quaternion.Angle(rootRot4, g4.transform.localRotation) < 0.01f;
                    Check(held4 && rootStill4 && Mathf.Abs(d4.ImpactLeadSeconds - table.impactLead) < 1e-4f,
                        "⑦ " + s.Item1 + " 持握攻击 6 次：每次停在 " + d4.CurrentStateName + "（不进攻击态），根位姿不变=" + rootStill4
                        + "，小动作打断=" + (fidget4 ? "验到（攻击前正插着小动作）" : "无小动作可验") + "，命中提前量 " + d4.ImpactLeadSeconds.ToString("F2") + "s 不变");
                    UnityEngine.Object.DestroyImmediate(g4);
                }
                // 常规样本（剑）不是持握攻击
                Check(!drv.HoldsWhenAttacking && drv.CurrentStateName.StartsWith("Idle_", StringComparison.Ordinal),
                    "⑦ 剑样本 " + drv.WeaponLabel + " 不是持握攻击（照常播攻击片段）");
                drv.Play(MonsterAction.Attack);
                Check(drv.CurrentStateName.StartsWith("Attack_Sword_", StringComparison.Ordinal), "⑦ 剑样本攻击 → " + drv.CurrentStateName);
                drv.Play(MonsterAction.Breath);

                // 攻击池按武器分（2026-12-09 用户定案：大体形怪物去武器、攻击换非剑类 → 手上没武器 = 拳脚 = 大型生物攻击包 Beast 套）
                var beastRows = table.states.Where(r => r.name.StartsWith("Attack_" + HumanoidAnimTuning.BeastFamily + "_", StringComparison.Ordinal)).ToList();
                Check(beastRows.Count > 0, "⑦ 状态表里有巨兽套 " + HumanoidAnimTuning.BeastFamily + " 的攻击 " + beastRows.Count + " 个（"
                        + string.Join("，", beastRows.Select(r => r.name + " " + r.clip + " ×" + r.speed.ToString("F2")).ToArray()) + "）");

                // 接触帧复核：大型生物攻击包的接触帧是规则里的实测值，这里在样本模型上重新采样片段、按同一判据核对。
                // 60Hz 采样（比片段的 30fps 密，接触帧落在两帧之间也不吃亏）；样本用常人体型——发力帧与体型无关（实测）
                {
                    string cp = FindModelPath("SM_Chr_Chief_01_Black") ?? FirstHumanoidPath();
                    var proxy = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(cp), scene);
                    try
                    {
                        var pa = proxy.GetComponent<Animator>();
                        Transform ph = pa.GetBoneTransform(HumanBodyBones.Hips);
                        Vector3 fwd = proxy.transform.forward;
                        const float hs = 1f / 60f, win = 0.5f;
                        foreach (var e in entries.Where(x => x.ContactLimb.HasValue && x.Clip != null))
                        {
                            var limb = pa.GetBoneTransform(e.ContactLimb.Value);
                            int n = Mathf.CeilToInt(e.Clip.length / hs) + 1;
                            var rel = new Vector3[n]; var spd = new float[n]; var reach = new float[n];
                            for (int i = 0; i < n; i++)
                            {
                                e.Clip.SampleAnimation(proxy, Mathf.Min(i * hs, e.Clip.length));
                                rel[i] = limb.position - ph.position;
                                spd[i] = i > 0 ? (rel[i] - rel[i - 1]).magnitude / hs : 0f;
                                reach[i] = Vector3.Dot(rel[i], fwd);
                            }
                            // 第一个不早于接触帧的采样点；放箭的接触帧 = 拼段接缝，取最接近的采样点（60Hz 下正落在接缝上）
                            int ci = Mathf.Clamp(e.ContactMode == ContactMode.Release ? Mathf.RoundToInt(e.Contact / hs) : Mathf.CeilToInt(e.Contact / hs), 0, n - 1);
                            int w = Mathf.RoundToInt(win / hs);
                            string reading;
                            bool ok;
                            if (e.ContactMode == ContactMode.FrontReach)
                            {
                                float best = float.MinValue;
                                for (int i = Mathf.Max(0, ci - w); i <= Mathf.Min(n - 1, ci + w); i++) best = Mathf.Max(best, reach[i]);
                                ok = reach[ci] >= best - 0.03f;
                                reading = "接触帧处前伸 " + reach[ci].ToString("F2") + "m（前后 " + win.ToString("F1") + "s 内最大 " + best.ToString("F2") + "m）";
                            }
                            else if (e.ContactMode == ContactMode.Landed)
                            {
                                float peak = 0f;
                                for (int i = Mathf.Max(0, ci - w); i <= ci; i++) peak = Mathf.Max(peak, spd[i]);
                                ok = spd[ci] <= peak * 0.35f;
                                reading = "接触帧处速度 " + spd[ci].ToString("F1") + "m/s（落定前 " + win.ToString("F1") + "s 内峰值 " + peak.ToString("F1") + "m/s）";
                            }
                            else
                            {
                                // 放箭：接触帧处（及之前 50ms）拉弦手还静止，下一个采样点已甩开
                                float before = 0f;
                                for (int i = Mathf.Max(0, ci - 3); i <= ci; i++) before = Mathf.Max(before, spd[i]);
                                float after = ci + 1 < n ? spd[ci + 1] : 0f;
                                ok = ci + 1 < n && before < ReleaseStillSpeed && after >= ReleaseMoveSpeed;
                                reading = "接触帧处及之前 50ms 拉弦手最高 " + before.ToString("F2") + "m/s，下一采样点 " + after.ToString("F2") + "m/s";
                            }
                            Check(ok, "⑦ 接触帧复核 " + e.StateName + " ← " + e.ClipName + " " + e.Contact.ToString("F2") + "s：" + reading);
                        }
                    }
                    finally { UnityEngine.Object.DestroyImmediate(proxy); }
                }

                string bigName = HumanoidAnimTuning.BigMonsterNames.FirstOrDefault(n => FindModelPath(n) != null);
                string bigPath = bigName != null ? FindModelPath(bigName) : null;
                if (bigPath == null) Check(false, "⑦ 大体形怪物样本缺失（名单 " + HumanoidAnimTuning.BigMonsterNames.Length + " 个都不在库里）");
                else
                {
                    var g3 = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(bigPath), scene);
                    var a3 = g3.GetComponent<Animator>();
                    a3.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    a3.enabled = true;
                    a3.Rebind();
                    var d3 = g3.AddComponent<HumanoidUnitAnimator>();
                    d3.Play(MonsterAction.Breath);
                    sb.Append("    样本读数 ").Append(d3.DebugSummary).Append('\n');
                    // 池读数：攻击 = 巨兽套全部；小动作 = 本待机套全部（攻击包与待机小动作没有共用片段）
                    int gblFidget = table.states.Count(r => r.name.StartsWith("Fidget_" + d3.IdleFamily + "_", StringComparison.Ordinal));
                    bool poolOk = d3.DebugSummary.Contains("/攻击" + beastRows.Count + HumanoidAnimTuning.BeastPoolTag)
                                  && d3.DebugSummary.Contains("/小动作" + gblFidget + "/");
                    for (int i = 0; i < 20; i++) { a3.Update(dt); d3.Step(dt); } // 待机过渡走完
                    int idleHash3 = Animator.StringToHash(d3.CurrentStateName);
                    Func<float> backToIdle3 = () =>
                    {
                        int guard = 0;
                        float tBack = -1f;
                        while (tBack < 0f && guard++ < 900)
                        {
                            a3.Update(dt); d3.Step(dt);
                            var c = a3.GetCurrentAnimatorStateInfo(0);
                            if (c.shortNameHash == idleHash3 && !a3.IsInTransition(0)) tBack = guard * dt;
                        }
                        return tBack;
                    };
                    // 连打 24 次：每次都是巨兽套、打完回待机（不卡在攻击态）；随机抽取不要求 8 招全用到
                    var seen3 = new HashSet<string>();
                    bool stray = false, stuck = false;
                    string lastState = "";
                    float lastTBack = 0f, lastReal = 0f;
                    for (int i = 0; i < 24 && !stuck; i++)
                    {
                        d3.Play(MonsterAction.Attack);
                        string s = d3.CurrentStateName;
                        var row = beastRows.FirstOrDefault(r => r.name == s);
                        if (row == null) stray = true;
                        seen3.Add(s);
                        float real = row != null ? row.len * (1f - row.offset) / row.speed : 0f;
                        float tBack = backToIdle3();
                        lastState = s; lastTBack = tBack; lastReal = real;
                        if (row == null || tBack < real - 0.02f || tBack > real + 0.26f + 0.1f) stuck = true;
                    }
                    // 常规样本的攻击池里不该有巨兽套
                    drv.Play(MonsterAction.Attack);
                    bool normalClean = !beastRows.Any(r => r.name == drv.CurrentStateName);
                    Check(poolOk && !stray && !stuck && seen3.Count >= 4 && normalClean && d3.Weapon == WeaponKind.Fist
                              && Mathf.Abs(d3.ImpactLeadSeconds - table.impactLead) < 1e-4f,
                        "⑦ 攻击池按武器分：" + bigName + " 武器 " + d3.WeaponLabel + " → 攻击 " + beastRows.Count + " 招全为巨兽套，连打 24 次用到 " + seen3.Count + " 招、每次打完回待机（末次 "
                        + lastState + " 实播 " + lastReal.ToString("F2") + "s，实测 " + lastTBack.ToString("F2") + "s 回到待机），小动作 " + gblFidget
                        + " 段 = 本套全部，普通样本进 " + drv.CurrentStateName + "（不含巨兽套），命中提前量 " + d3.ImpactLeadSeconds.ToString("F2") + "s 不变");
                    UnityEngine.Object.DestroyImmediate(g3);
                }

                // 备用拼段在位：弓的射击拼段照常生成进控制器与状态表（2026-12-09 晚用户定案：运行时不播——弓手攻击是
                // 持握站立、攻击表现交给粒子；拼段代码与产物整套保留，这里守住它不烂掉；放箭帧由上面的接触帧复核把关）
                {
                    foreach (var c in Composites)
                    {
                        var row = table.states.FirstOrDefault(r => r.name == "Attack_" + HumanoidAnimTuning.BowFamily + "_" + c.Name.Substring((CompositePrefix + HumanoidAnimTuning.BowFamily + "_Attack_").Length));
                        AnimatorState st;
                        bool inCtrl = states.TryGetValue("Attack_" + HumanoidAnimTuning.BowFamily + "_" + c.Name.Substring((CompositePrefix + HumanoidAnimTuning.BowFamily + "_Attack_").Length), out st) && st.motion != null;
                        Check(row != null && inCtrl && row.clip == c.Name, "⑦ 备用拼段在位：" + c.Name + " 在状态表" + (row != null ? "（×" + row.speed.ToString("F2") + "）" : "（缺）") + "与控制器" + (inCtrl ? "里" : "里没有"));
                    }
                }

                // ⑧ 分流对账 / 命中提前量口径
                //   分流条件同 BattleFieldView.CreateUnit：根 Animator 带人形 Avatar + 控制器 → 片段动画，其余不挂驱动
                int humanWithCtrl = 0, humanAvatar = 0, other = 0;
                foreach (var g in AssetDatabase.FindAssets("t:prefab", new[] { LibraryRoot }))
                {
                    var p = AssetDatabase.GUIDToAssetPath(g);
                    string fn = Path.GetFileNameWithoutExtension(p);
                    if (Path.GetFileName(Path.GetDirectoryName(p)) != fn) continue; // 只看模型目录里的同名 prefab
                    var a = AssetDatabase.LoadAssetAtPath<GameObject>(p).GetComponent<Animator>();
                    bool isHumanoid = a != null && a.avatar != null && a.avatar.isHuman;
                    if (!isHumanoid) { other++; continue; }
                    humanAvatar++;
                    if (a.runtimeAnimatorController != null) humanWithCtrl++;
                }
                // 两类目录（人类 Humanoid / 怪物 Monster）里的模型全部带人形骨架——须全部挂着控制器。
                // 「非人形」类别 2026-12-09 晚已取消（样本太少）：库里的生物现在都是人形片段动画；
                // 非人形程序动画兜底 2026-12-13 退役，没挂控制器的模型在战场上不挂驱动（静态站立）——所以这一关必须过
                int humanRigDirs = SyntyLibrary.ModelDirs(SyntyCategory.Human).Count + SyntyLibrary.ModelDirs(SyntyCategory.Monster).Count;
                Check(humanAvatar == humanWithCtrl && humanWithCtrl >= humanRigDirs,
                    "⑧ 分流：带人形 Avatar 的模型 " + humanAvatar + " 个全部挂了控制器走片段动画（实测 " + humanWithCtrl
                    + " = 人类+怪物目录 " + humanRigDirs + " + 两类目录之外带人形骨架的 " + (humanWithCtrl - humanRigDirs) + "），其余 " + other
                    + " 个不挂驱动（没挂控制器的 " + (humanAvatar - humanWithCtrl) + "，先跑 2）");

                var impactMi = typeof(SynergyUI.BattleFieldView).GetMethod("ImpactDelayMsOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                int msNone = impactMi != null ? (int)impactMi.Invoke(null, new object[] { null }) : -1;
                int msHuman = impactMi != null ? (int)impactMi.Invoke(null, new object[] { drv }) : -1;
                int msFallback = Mathf.RoundToInt(RigMotionTuning.ImpactLeadSeconds * 1000f); // 无驱动/表现缺失的兜底档（原程序动画前扑节拍常量；程序动画 2026-12-13 退役）
                Check(impactMi != null && msNone == msFallback && Mathf.Abs(msHuman - Mathf.RoundToInt(table.impactLead * 1000f)) == 0,
                    "⑧ 命中提前量口径：无驱动/表现缺失 " + msNone + "ms（兜底档 = RigMotionTuning.ImpactLeadSeconds，原 180ms 不变）、人形 " + msHuman
                    + "ms（=状态表 " + table.impactLead.ToString("F2") + "s）");

                // ⑨ 附属程序动画（翅膀/尾巴）：自动运行、不随动作变；暂停冻结、倒地收敛、还原写回 rest
                foreach (var sample in new[]
                {
                    Tuple.Create("SM_Chr_Kaiju_02", "尾巴"), Tuple.Create("SM_Chr_Gargoyle_01", "尾巴+整片翅膀"), Tuple.Create("SM_Chr_Fairy_01", "骨骼翅膀"),
                })
                {
                    string sp = FindModelPath(sample.Item1);
                    if (sp == null) { Check(false, "⑨ 样本模型缺失 " + sample.Item1); continue; }
                    var g5 = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(sp), scene);
                    var a5 = g5.GetComponent<Animator>();
                    a5.applyRootMotion = false;
                    a5.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    a5.enabled = true;
                    a5.Rebind(); // rest 姿态下建驱动：附属动画在这里捕获各节的 rest 与轴向
                    var d5 = g5.AddComponent<HumanoidUnitAnimator>();
                    d5.Play(MonsterAction.Breath);
                    var app = d5.Appendage;
                    if (app == null) { Check(false, "⑨ " + sample.Item1 + "（" + sample.Item2 + "）：没识别到翅膀/尾巴"); continue; }
                    var rest = app.Pieces.Select(p => p.Node.localRotation).ToList();
                    var maxDev = new float[app.Pieces.Count];
                    var tip = app.Pieces[app.Pieces.Count - 1].Node; // 尾巴链的最后一节 / 最后一片翅膀
                    Action step = () => { a5.Update(dt); d5.Step(dt); };
                    Action measure = () =>
                    {
                        for (int i = 0; i < app.Pieces.Count; i++)
                            maxDev[i] = Mathf.Max(maxDev[i], Quaternion.Angle(rest[i], app.Pieces[i].Node.localRotation));
                    };
                    for (int i = 0; i < 120; i++) { step(); measure(); } // 待机 2s：至少跨过一个摆幅极值
                    float idleMax = maxDev.Max();
                    // 攻击期间照常摆（不参与动作变换）：起播后 0.67s 里尾端相对起播时仍在变。
                    // 按窗口比、不按相邻帧比：Quaternion.Angle 对 <0.16° 的差恒返回 0，尾巴每帧只动 0.04° 量级
                    d5.Play(MonsterAction.Attack);
                    Quaternion atAttackStart = tip.localRotation;
                    for (int i = 0; i < 40; i++) step();
                    measure();
                    float attackSwing = Quaternion.Angle(atAttackStart, tip.localRotation);
                    // 暂停：原地冻结
                    d5.Play(MonsterAction.Pause);
                    step(); step();
                    var frozen = app.Pieces.Select(p => p.Node.localRotation).ToList();
                    bool pauseStill = true;
                    for (int i = 0; i < 30; i++)
                    {
                        step();
                        for (int j = 0; j < app.Pieces.Count; j++)
                            if (Quaternion.Angle(frozen[j], app.Pieces[j].Node.localRotation) > 0.01f) pauseStill = false;
                    }
                    d5.Play(MonsterAction.Breath);
                    for (int i = 0; i < 30; i++) step();
                    // 倒地：向 rest 收敛
                    d5.Play(MonsterAction.FallDown);
                    for (int i = 0; i < Mathf.RoundToInt(1f / dt); i++) step();
                    float restErr = 0f;
                    for (int j = 0; j < app.Pieces.Count; j++) restErr = Mathf.Max(restErr, Quaternion.Angle(rest[j], app.Pieces[j].Node.localRotation));
                    // 复活：恢复摆动
                    d5.Revive();
                    Quaternion afterRevive = tip.localRotation;
                    float reviveSwing = 0f;
                    for (int i = 0; i < 60; i++) { step(); reviveSwing = Mathf.Max(reviveSwing, Quaternion.Angle(afterRevive, tip.localRotation)); }
                    // 还原：写回 rest（驱动 OnDisable 调的就是它；编辑模式不跑 OnEnable/OnDisable，这里直接调）
                    app.ApplyRest();
                    float offErr = 0f;
                    for (int j = 0; j < app.Pieces.Count; j++) offErr = Mathf.Max(offErr, Quaternion.Angle(rest[j], app.Pieces[j].Node.localRotation));
                    float limit = Mathf.Max(HumanoidAnimTuning.TailTipSwingDeg, HumanoidAnimTuning.WingFlapDeg) * 1.1f;
                    bool attackMoving = attackSwing > 0.3f;
                    Check(idleMax > 1f && idleMax <= limit && attackMoving && pauseStill && restErr < 0.5f && reviveSwing > 1f && offErr < 1e-3f,
                        "⑨ " + sample.Item1 + "（" + sample.Item2 + "；" + d5.AppendageSummary + "）：待机 2s 内最大偏转 " + idleMax.ToString("F2")
                        + "°（上限 " + limit.ToString("F1") + "°），攻击起播后 0.67s 内仍在摆 " + attackSwing.ToString("F2") + "°，暂停冻结=" + pauseStill + "，倒地 1s 后离 rest "
                        + restErr.ToString("F2") + "°，复活后恢复摆动 " + reviveSwing.ToString("F2") + "°，还原后离 rest " + offErr.ToString("F4") + "°");
                }

                // ⑩ 定向受击 / 倒地（2026-12-13 用户定案：按攻击者相对受击者的方位播不同方向的受击，受伤和死亡两类）
                //   a) 受击片段的字母含义按片段实测复核：头在片段内的最大水平位移必须**背离**状态名读出的来向。两个包的受击字母
                //      含义相反（剑包 = 击退方向、弓包 = 来向，见 HumanoidAnimTuning.BlowSideOf），只看字母选招必有一包是反的——
                //      改那条规则 / 往表里加新片段后先过这一关；
                //   b) 死亡片段：能从动作判出来的两条——左右挨打往对侧倒、背后挨打髋先向前冲，用来确认「字母 = 来向」；
                //      正面挨打的死亡包里有两种做法（被打得仰倒 / 弯腰前扑倒），动作上分不出来向，只报读数不断言；
                //   c) 方位换算与状态名读法的边界；
                //   d) 驱动器：模型转过一个角度后给**世界系**来向点，四个方位各自只进本方位的受击片段、不连续重复、能抽全，
                //      倒地沿用同一来向；来向记忆过期、复活之后回落整池；
                {
                    // 实测口径（2026-12-13，样本 SM_Chr_Chief_01_Black；头/髋相对片段起点的水准位移，模型本地 +Z 正面、+X 右手侧；
                    // 每段等距采 16 个点）：受击 22 段峰值最小 0.11m、离「背离」最偏 47°；死亡 14 段里左右挨打的片尾头横向最小 0.60m、
                    // 背后挨打的髋前冲最小 0.44m。门槛都留了余量——复核不过先看是片段的事还是规则的事，别直接动门槛。
                    const float HitAwayMinM = 0.05f, HitAwayMinDot = 0.5f, DeathSideMinM = 0.3f, DeathLurchMinM = 0.2f;
                    const int TrackSamples = 16;
                    Func<float, string> degOff = dot => (Mathf.Acos(Mathf.Clamp(dot, -1f, 1f)) * Mathf.Rad2Deg).ToString("F0");
                    Transform mdl = go.transform;
                    var headBone = an.GetBoneTransform(HumanBodyBones.Head);
                    var hipsBone = an.GetBoneTransform(HumanBodyBones.Hips);
                    var handL = an.GetBoneTransform(HumanBodyBones.LeftHand);
                    var handR = an.GetBoneTransform(HumanBodyBones.RightHand);
                    drv.Revive(); an.Update(0f); an.Update(0f); // 回待机站姿再量手的位置
                    float lx = handL != null ? mdl.InverseTransformPoint(handL.position).x : 0f;
                    float rx = handR != null ? mdl.InverseTransformPoint(handR.position).x : 0f;
                    Check(headBone != null && hipsBone != null && handL != null && handR != null && lx < rx,
                        "⑩ 朝向前提：样本 " + Path.GetFileNameWithoutExtension(samplePath) + " 站姿下左手 x=" + lx.ToString("F2") + " < 右手 x=" + rx.ToString("F2")
                        + "（模型本地 +X=右手侧、+Z=正面——方位换算与字母含义都按它）");

                    // 来向 → 被击退的方向（模型本地 x/z）：正面挨打推向背后，背后挨打推向正面，左手侧挨打推向右手侧
                    Func<HitSide, Vector2> awayOf = side =>
                    {
                        switch (side)
                        {
                            case HitSide.Front: return new Vector2(0f, -1f);
                            case HitSide.Back: return new Vector2(0f, 1f);
                            case HitSide.Left: return new Vector2(1f, 0f);
                            case HitSide.Right: return new Vector2(-1f, 0f);
                            default: return Vector2.zero;
                        }
                    };
                    var headTrack = new Vector2[TrackSamples]; // (x, z)：头相对片段起点的水准位移，模型本地
                    var hipsTrack = new Vector2[TrackSamples];
                    void SampleTrack(string stateName)
                    {
                        int h = Animator.StringToHash(stateName);
                        an.Play(h, 0, 0f); an.Update(0f); an.Update(0f);
                        Vector3 h0 = mdl.InverseTransformPoint(headBone.position), p0 = mdl.InverseTransformPoint(hipsBone.position);
                        for (int k = 1; k <= TrackSamples; k++)
                        {
                            an.Play(h, 0, k / (float)TrackSamples); an.Update(0f); an.Update(0f);
                            Vector3 delta = mdl.InverseTransformPoint(headBone.position) - h0;
                            headTrack[k - 1] = new Vector2(delta.x, delta.z);
                            delta = mdl.InverseTransformPoint(hipsBone.position) - p0;
                            hipsTrack[k - 1] = new Vector2(delta.x, delta.z);
                        }
                    }

                    // a) 受击：分性别片段也直接在样本上放（人形重定向不看性别，性别只管运行时分池）
                    int hitN = 0, hitBad = 0; string hitBadList = "";
                    float minHitMag = float.MaxValue, minHitDot = 1f; string minHitDotAt = "";
                    foreach (var row in table.states.Where(r => r.name.StartsWith("Hit_", StringComparison.Ordinal)))
                    {
                        HitSide side = HumanoidAnimTuning.BlowSideOf(row.name);
                        if (side == HitSide.None) { hitBad++; hitBadList += row.name + "(读不出方位) "; continue; }
                        SampleTrack(row.name);
                        Vector2 peakVec = Vector2.zero; float peakMag = -1f;
                        for (int k = 0; k < TrackSamples; k++)
                            if (headTrack[k].magnitude > peakMag) { peakMag = headTrack[k].magnitude; peakVec = headTrack[k]; }
                        hitN++;
                        float peakDot = Vector2.Dot(peakVec.normalized, awayOf(side));
                        minHitMag = Mathf.Min(minHitMag, peakMag);
                        if (peakDot < minHitDot) { minHitDot = peakDot; minHitDotAt = row.name; }
                        if (peakMag < HitAwayMinM || peakDot < HitAwayMinDot)
                            hitBadList += row.name + "(峰值 " + peakMag.ToString("F2") + "m、离背离 " + degOff(peakDot) + "°) ";
                    }
                    Check(hitN > 0 && hitBad == 0,
                        "⑩ 受击片段实测：" + hitN + " 段的头最大水平位移都背离状态名读出的来向（最小 " + minHitMag.ToString("F2") + "m、离背离最偏 " + degOff(minHitDot)
                        + "°@" + minHitDotAt + "；门槛 ≥" + HitAwayMinM + "m 且 ≤" + degOff(HitAwayMinDot) + "°" + (hitBad > 0 ? "；不符 " + hitBad + "：" + hitBadList : ""));

                    // b) 死亡：左右 / 背后按动作断言；正面只报做法
                    int deathN = 0, deathBad = 0, deathNoSide = 0; string deathBadList = "", deathPosture = "";
                    float minDeathSide = float.MaxValue, minDeathLurch = float.MaxValue;
                    foreach (var row in table.states.Where(r => r.name.StartsWith("Death_", StringComparison.Ordinal)))
                    {
                        HitSide side = HumanoidAnimTuning.BlowSideOf(row.name);
                        if (side == HitSide.None) { deathNoSide++; continue; }
                        SampleTrack(row.name);
                        deathN++;
                        Vector2 finalHead = headTrack[TrackSamples - 1];
                        if (side == HitSide.Left || side == HitSide.Right)
                        {
                            // 左右挨打：往对侧倒（字母要是「击退方向」，这里就会倒向同名那一侧）
                            float lateral = side == HitSide.Left ? finalHead.x : -finalHead.x; // 朝对侧为正
                            minDeathSide = Mathf.Min(minDeathSide, lateral);
                            if (lateral < DeathSideMinM) { deathBad++; deathBadList += row.name + "(片尾头横向 " + finalHead.x.ToString("F2") + "m) "; }
                        }
                        else if (side == HitSide.Back)
                        {
                            // 背后挨打：身体先被推得向前冲（髋前移），之后才倒下
                            float lurch = 0f;
                            for (int k = 0; k < TrackSamples / 2; k++) lurch = Mathf.Max(lurch, hipsTrack[k].y);
                            minDeathLurch = Mathf.Min(minDeathLurch, lurch);
                            if (lurch < DeathLurchMinM) { deathBad++; deathBadList += row.name + "(髋前冲 " + lurch.ToString("F2") + "m) "; }
                        }
                        else deathPosture += row.name + (finalHead.y < 0f ? "仰倒 " : "前扑倒 ");
                    }
                    Check(deathN > 0 && deathBad == 0 && deathNoSide == 0,
                        "⑩ 死亡片段实测：" + deathN + " 段——左右挨打的往对侧倒（片尾头横向最小 " + minDeathSide.ToString("F2") + "m，门槛 ≥" + DeathSideMinM
                        + "）、背后挨打的髋先前冲（最小 " + minDeathLurch.ToString("F2") + "m，门槛 ≥" + DeathLurchMinM + "）；读不出方位 " + deathNoSide
                        + (deathBad > 0 ? "；不符 " + deathBad + "：" + deathBadList : "")
                        + (deathPosture.Length > 0 ? "；正面挨打的两种做法（动作分不出来向，只报不断言）：" + deathPosture : ""));

                    // c) 方位换算与状态名读法
                    int sideErr = 0;
                    void WantSide(Vector3 localDir, HitSide want) { if (HumanoidAnimTuning.SideOfLocalDir(localDir) != want) sideErr++; }
                    void WantBlow(string stateName, HitSide want) { if (HumanoidAnimTuning.BlowSideOf(stateName) != want) sideErr++; }
                    var bearings = new[]
                    {
                        Tuple.Create(0f, HitSide.Front), Tuple.Create(44.5f, HitSide.Front), Tuple.Create(45.5f, HitSide.Right), Tuple.Create(90f, HitSide.Right),
                        Tuple.Create(134.5f, HitSide.Right), Tuple.Create(135.5f, HitSide.Back), Tuple.Create(180f, HitSide.Back), Tuple.Create(-180f, HitSide.Back),
                        Tuple.Create(224.5f, HitSide.Back), Tuple.Create(225.5f, HitSide.Left), Tuple.Create(270f, HitSide.Left), Tuple.Create(314.5f, HitSide.Left), Tuple.Create(315.5f, HitSide.Front),
                    };
                    foreach (var b in bearings)
                        WantSide(new Vector3(Mathf.Sin(b.Item1 * Mathf.Deg2Rad), 0.4f, Mathf.Cos(b.Item1 * Mathf.Deg2Rad)), b.Item2);
                    WantSide(Vector3.zero, HitSide.None);   // 来向点与自身重合
                    WantSide(new Vector3(0f, 3f, 0f), HitSide.None); // 正上/正下
                    // 状态名读来向：剑包受击取反、弓包受击与全部死亡照字母；非受击/死亡状态、末位不是方向字母 = None
                    WantBlow("Hit_Sword_ReactB", HitSide.Front); WantBlow("Hit_Sword_StaggerF", HitSide.Back);
                    WantBlow("Hit_Sword_ReactL", HitSide.Right); WantBlow("Hit_Sword_StaggerR", HitSide.Left);
                    WantBlow("Hit_Bow_HeadF_Femn", HitSide.Front); WantBlow("Hit_Bow_BackB_Masc", HitSide.Back);
                    WantBlow("Hit_Bow_HeadL_Femn", HitSide.Left); WantBlow("Hit_Bow_ShoulderR_Masc", HitSide.Right);
                    WantBlow("Death_Sword_FallB", HitSide.Back); WantBlow("Death_Sword_FallL", HitSide.Left);
                    WantBlow("Death_Bow_SpineB_Femn", HitSide.Back); WantBlow("Death_Bow_StomachF_Masc", HitSide.Front);
                    WantBlow("Attack_Sword_HeavyA", HitSide.None); WantBlow("Idle_Sword_Base", HitSide.None);
                    WantBlow("Hit_Sword_React", HitSide.None); WantBlow("", HitSide.None);
                    Check(sideErr == 0, "⑩ 方位换算与状态名读法：" + bearings.Length + " 个方向（含四个分界两侧各 0.5°）+ 2 个重合/竖直 + 16 个状态名，不符 " + sideErr);

                    // d) 驱动器定向选招：男样本（drv）+ 女样本（弓包分性别的那一半受击/死亡片段归她）
                    string femPath = FindModelPath("SM_Chr_Witch_Female_01");
                    var femGo = femPath != null ? (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(femPath), scene) : null;
                    HumanoidUnitAnimator femDrv = null;
                    if (femGo != null)
                    {
                        var femAn = femGo.GetComponent<Animator>();
                        femAn.applyRootMotion = false; femAn.cullingMode = AnimatorCullingMode.AlwaysAnimate; femAn.enabled = true; femAn.Rebind();
                        femDrv = femGo.AddComponent<HumanoidUnitAnimator>();
                        femDrv.Play(MonsterAction.Breath);
                    }
                    if (femDrv == null || femDrv.Animator == null) Check(false, "⑩ 女模型样本 SM_Chr_Witch_Female_01 缺失或驱动未就绪");
                    var blowDirs = new[]
                    {
                        Tuple.Create(new Vector3(0f, 0f, 1f), HitSide.Front, "正面"), Tuple.Create(new Vector3(1f, 0f, 0f), HitSide.Right, "右手侧"),
                        Tuple.Create(new Vector3(0f, 0f, -1f), HitSide.Back, "背后"), Tuple.Create(new Vector3(-1f, 0f, 0f), HitSide.Left, "左手侧"),
                    };
                    var pickers = new List<HumanoidUnitAnimator> { drv };
                    if (femDrv != null && femDrv.Animator != null) pickers.Add(femDrv);
                    int pickFails = 0; string pickReading = "";
                    foreach (var one in pickers)
                    {
                        one.Revive();
                        Transform mdlTr = one.transform;
                        Animator mdlAn = one.Animator;
                        string mdlStyle = one.Style;
                        mdlTr.rotation = Quaternion.Euler(0f, 137f, 0f); // 模型转过一个角度：来向点按世界坐标给，驱动自己换算到本地
                        string oneLine = "";
                        foreach (var dir in blowDirs)
                        {
                            Vector3 fromWorld = mdlTr.TransformPoint(dir.Item1 * 2f + Vector3.up * 0.5f); // 攻击者所在位置（世界坐标）
                            var wantHit = new HashSet<string>(table.states.Where(r => r.name.StartsWith("Hit_", StringComparison.Ordinal)
                                && (r.style.Length == 0 || r.style == mdlStyle) && HumanoidAnimTuning.BlowSideOf(r.name) == dir.Item2).Select(r => r.name));
                            var wantDeath = new HashSet<string>(table.states.Where(r => r.name.StartsWith("Death_", StringComparison.Ordinal)
                                && (r.style.Length == 0 || r.style == mdlStyle) && HumanoidAnimTuning.BlowSideOf(r.name) == dir.Item2).Select(r => r.name));
                            var gotHit = new HashSet<string>(); var gotDeath = new HashSet<string>();
                            int wrongSide = 0; bool hitRepeat = false, deathRepeat = false; string lastHitName = "", lastDeathName = "";
                            for (int k = 0; k < 80; k++)
                            {
                                one.PlayHitFrom(fromWorld); mdlAn.Update(0f);
                                string hitName = one.CurrentStateName;
                                if (!wantHit.Contains(hitName)) wrongSide++;
                                if (wantHit.Count >= 2 && hitName == lastHitName) hitRepeat = true; // 该来向 ≥2 段时不与上次同
                                lastHitName = hitName; gotHit.Add(hitName);
                                one.Play(MonsterAction.FallDown); mdlAn.Update(0f); // 倒地沿用这一击的来向
                                string fallName = one.CurrentStateName;
                                if (!wantDeath.Contains(fallName)) wrongSide++;
                                if (wantDeath.Count >= 2 && fallName == lastDeathName) deathRepeat = true;
                                lastDeathName = fallName; gotDeath.Add(fallName);
                                one.Revive(); mdlAn.Update(0f);
                            }
                            bool sideOk = wrongSide == 0 && !hitRepeat && !deathRepeat && gotHit.SetEquals(wantHit) && gotDeath.SetEquals(wantDeath);
                            if (!sideOk) pickFails++;
                            oneLine += (oneLine.Length > 0 ? "、" : "") + dir.Item3 + "（受击 " + gotHit.Count + "/" + wantHit.Count + "、倒地 " + gotDeath.Count + "/" + wantDeath.Count
                                + (sideOk ? "" : "；错选 " + wrongSide + " 连重 " + (hitRepeat || deathRepeat)) + "）";
                        }
                        mdlTr.rotation = Quaternion.identity;
                        pickReading += "\n      " + one.name + "(" + mdlStyle + ")：" + oneLine;
                    }
                    Check(pickFails == 0, "⑩ 驱动器定向选招（模型转向 137°、给世界系来向点；每向连打 80 次，每次挨打后紧跟倒地）：" + pickReading);

                    // 来向记忆：挨打后紧接着倒地只出该来向；把这一击拨到记忆窗口之前 / 挨打后先复活 = 整池随机
                    var blowTimeField = typeof(HumanoidUnitAnimator).GetField("_blowTime", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    Func<HumanoidAnimStateRow, bool> ownDeath = r => r.name.StartsWith("Death_", StringComparison.Ordinal) && (r.style.Length == 0 || r.style == drv.Style);
                    int allDeaths = table.states.Count(ownDeath);
                    int frontDeaths = table.states.Count(r => ownDeath(r) && HumanoidAnimTuning.BlowSideOf(r.name) == HitSide.Front);
                    Vector3 frontWorld = drv.transform.TransformPoint(new Vector3(0f, 0.5f, 2f));
                    var freshDeaths = new HashSet<string>(); var agedDeaths = new HashSet<string>(); var revivedDeaths = new HashSet<string>();
                    for (int k = 0; k < 200; k++)
                    {
                        drv.Revive(); drv.PlayHitFrom(frontWorld); drv.Play(MonsterAction.FallDown); freshDeaths.Add(drv.CurrentStateName);
                        drv.Revive(); drv.PlayHitFrom(frontWorld);
                        if (blowTimeField != null) blowTimeField.SetValue(drv, Time.time - HumanoidAnimTuning.DeathBlowMemorySeconds - 0.5f);
                        drv.Play(MonsterAction.FallDown); agedDeaths.Add(drv.CurrentStateName);
                        drv.Revive(); drv.PlayHitFrom(frontWorld); drv.Revive(); drv.Play(MonsterAction.FallDown); revivedDeaths.Add(drv.CurrentStateName);
                    }
                    Check(blowTimeField != null && frontDeaths > 0 && freshDeaths.Count == frontDeaths && agedDeaths.Count == allDeaths && revivedDeaths.Count == allDeaths,
                        "⑩ 来向记忆：正面挨打后紧接着倒地，只出 " + frontDeaths + " 段正面来向的死亡（200 次抽到 " + freshDeaths.Count + " 段）；把这一击拨到 "
                        + HumanoidAnimTuning.DeathBlowMemorySeconds.ToString("0.#") + "s 之前再倒地 = 整池 " + allDeaths + " 段随机（抽到 " + agedDeaths.Count
                        + " 段）；挨打后先复活再倒地也不沿用来向（抽到 " + revivedDeaths.Count + " 段）");

                    if (femGo != null) UnityEngine.Object.DestroyImmediate(femGo);
                }

                // ⑪ 防御（2026-12-13 用户定案「守卫赴挡改播防御动画」——大型生物攻击包的格挡片段）
                //   a) 状态表：防御状态 ≥2 段、不分性别、不循环、原速无偏移（命中要落在保持段里，烘了倍速/偏移就对不上）；
                //   b) 片段实测：两手相对髋的速度 ≤0.30m/s 的最长静止段 = 保持段，须罩住编舞的命中时点 = 赴挡就位窗口
                //      （CombatChoreographer.GuardCoverReadySeconds）+ 命中提前量；首末帧同姿（没被打断时播完回待机不跳）；
                //   c) 驱动器：防御 → Guard_ 态，命中时点仍在该态，受击能打断并回待机；连打 8 次两段都用到、不连续重复。
                {
                    drv.Revive(); Advance(45);
                    var guardRows = table.states.Where(r => r.name.StartsWith("Guard_", StringComparison.Ordinal)).ToList();
                    int guardBadRows = guardRows.Count(r => r.loop || Mathf.Abs(r.speed - 1f) > 1e-4f || Mathf.Abs(r.offset) > 1e-6f || r.style.Length > 0);
                    var readyField = typeof(SynergyUI.CombatChoreographer).GetField("GuardCoverReadySeconds",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    float readySec = readyField != null ? (float)readyField.GetRawConstantValue() : -1f;
                    float hitAt = readySec + table.impactLead;
                    Check(guardRows.Count >= 2 && guardBadRows == 0 && drv.DebugSummary.Contains("/防御" + guardRows.Count),
                        "⑪ 状态表防御 " + guardRows.Count + " 段（" + string.Join("，", guardRows.Select(r => r.name + " ← " + r.clip + " " + r.len.ToString("F2") + "s").ToArray())
                        + "）：不分性别、不循环、原速无偏移（不符 " + guardBadRows + "）；驱动器防御池 " + guardRows.Count + " 段");

                    const float ghs = 1f / 30f, StillSpeed = 0.30f, LoopJumpMax = 0.02f;
                    int guardTested = 0; bool guardTimingOk = true; string guardReading = "";
                    string gsp = FindModelPath("SM_Chr_Chief_01_Black") ?? FirstHumanoidPath();
                    var gproxy = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(gsp), scene);
                    try
                    {
                        var gan = gproxy.GetComponent<Animator>();
                        Transform gHips = gan.GetBoneTransform(HumanBodyBones.Hips);
                        Transform gHandL = gan.GetBoneTransform(HumanBodyBones.LeftHand);
                        Transform gHandR = gan.GetBoneTransform(HumanBodyBones.RightHand);
                        if (gHips == null || gHandL == null || gHandR == null) { guardTimingOk = false; guardReading = "样本取不到髋/手骨"; }
                        else foreach (var e in entries.Where(x => x.Kind == Kind.Guard && x.Clip != null))
                        {
                            int n = Mathf.RoundToInt(e.Clip.length * 30f);
                            var hl = new Vector3[n + 1]; var hr = new Vector3[n + 1];
                            for (int i = 0; i <= n; i++)
                            {
                                e.Clip.SampleAnimation(gproxy, Mathf.Min(i * ghs, e.Clip.length));
                                Vector3 hp = gproxy.transform.InverseTransformPoint(gHips.position);
                                hl[i] = gproxy.transform.InverseTransformPoint(gHandL.position) - hp;
                                hr[i] = gproxy.transform.InverseTransformPoint(gHandR.position) - hp;
                            }
                            // 第 i 帧的速度 = 第 i−1→i 帧的位移 ÷ 采样间隔，取两手较大者；静止段 = 连续不超门槛的最长一段
                            int bs = -1, be = -1, cs = -1;
                            for (int i = 1; i <= n; i++)
                            {
                                float s = Mathf.Max((hl[i] - hl[i - 1]).magnitude, (hr[i] - hr[i - 1]).magnitude) / ghs;
                                if (s > StillSpeed) { cs = -1; continue; }
                                if (cs < 0) cs = i;
                                if (i - cs > be - bs) { bs = cs; be = i; }
                            }
                            float holdStart = bs < 0 ? -1f : bs * ghs, holdEnd = be < 0 ? -1f : (be + 1) * ghs;
                            float jump = Mathf.Max((hl[n] - hl[0]).magnitude, (hr[n] - hr[0]).magnitude);
                            bool ok = bs >= 0 && holdStart <= hitAt && hitAt <= holdEnd && jump <= LoopJumpMax;
                            guardTested++;
                            if (!ok) guardTimingOk = false;
                            guardReading += (guardReading.Length > 0 ? "；" : "") + e.StateName + " 保持段 [" + holdStart.ToString("F2") + ", " + holdEnd.ToString("F2") + "]s"
                                + (ok ? "" : "（不符）") + "，首末帧手位移 " + jump.ToString("F3") + "m";
                        }
                    }
                    finally { UnityEngine.Object.DestroyImmediate(gproxy); }
                    Check(readyField != null && guardTested > 0 && guardTimingOk,
                        "⑪ 防御片段实测（样本 " + Path.GetFileNameWithoutExtension(gsp) + "，30fps 采两手相对髋的位置）：" + guardTested
                        + " 段的保持段（两手速度 ≤" + StillSpeed.ToString("F2") + "m/s 的最长静止段）都罩住编舞命中时点 " + hitAt.ToString("F2") + "s（赴挡就位窗口 "
                        + readySec.ToString("F2") + "s + 命中提前量 " + table.impactLead.ToString("F2") + "s），首末帧手位移 ≤" + LoopJumpMax + "m——" + guardReading);

                    string prevGuard = ""; bool guardRepeat = false, guardBadState = false, guardHeld = true, guardInterrupt = true;
                    var guardSeen = new HashSet<string>();
                    for (int i = 0; i < 8; i++)
                    {
                        drv.Play(MonsterAction.Guard);
                        string g = drv.CurrentStateName;
                        if (!guardRows.Any(r => r.name == g)) { guardBadState = true; break; }
                        if (g == prevGuard) guardRepeat = true;
                        prevGuard = g;
                        guardSeen.Add(g);
                        Advance(Mathf.CeilToInt(hitAt / dt)); // 编舞节拍：赴挡起防御 → 命中
                        var gc = an.GetCurrentAnimatorStateInfo(0);
                        if (gc.shortNameHash != Animator.StringToHash(g) || an.IsInTransition(0)) guardHeld = false;
                        drv.Play(MonsterAction.Hit); // 命中：受击片段打断防御
                        if (!drv.CurrentStateName.StartsWith("Hit_", StringComparison.Ordinal)) guardInterrupt = false;
                        if (backToIdle() < 0f) guardInterrupt = false;
                    }
                    Check(!guardBadState && !guardRepeat && guardHeld && guardInterrupt && guardSeen.Count >= 2,
                        "⑪ 驱动器防御：连打 8 次，每次进 Guard_ 态（用到 " + guardSeen.Count + " 段：" + string.Join("，", guardSeen.OrderBy(x => x, StringComparer.Ordinal).ToArray())
                        + "，不连续重复=" + !guardRepeat + "）；推进到命中时点 " + hitAt.ToString("F2") + "s 时仍在防御态=" + guardHeld
                        + "；随后受击打断防御并回待机=" + guardInterrupt);
                }
            }
            catch (Exception ex)
            {
                fails++;
                sb.Append("  [FAIL] 自检异常 ").Append(ex).Append('\n');
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene); }

            sb.Insert("[HumanoidBattleAnim] 自检（不改资产）\n".Length, fails == 0 ? "  结论：全部通过\n" : "  结论：" + fails + " 项未通过\n");
            WriteReport(sb.ToString());
            return sb.ToString();
        }

        /// <summary>按模型名取库内 prefab（样本用）：只认生物模型目录（Sources/ 下的同名源 prefab 不算）——
        /// 怪物样本（如 SM_Chr_Ghoul_01）2026-12-09 起在 Monster/ 下，不能只搜 Humanoid/。</summary>
        static string FindModelPath(string modelName) => SyntyLibrary.FindCreaturePrefab(modelName);

        static string FirstHumanoidPath()
        {
            var dirs = SyntyLibrary.ModelDirs(SyntyCategory.Human);
            return dirs.Count > 0 ? SyntyLibrary.PrefabPathOf(dirs[0]) : null;
        }

        // ------------------------------------------------------------------ 挂到人形模型

        /// <summary>把控制器写到模型库里「根 Animator 带人形 Avatar」的模型上：走序列化对象改两个属性
        /// （m_Controller / m_ApplyRootMotion），变体 prefab 只增覆盖项、不重存整份（diff 最小）。
        /// 挂不挂看骨架不看目录（判定同 BattleFieldView.CreateUnit：只认根上的 Animator）：人类、怪物两类
        /// （2026-12-09 拆库，SM_Chr_Helper_Bot_01 等机器人随怪物挪到 Monster/）都按骨架挂；库里目前没有
        /// 无人机形骨架的模型（非人形类别已于 2026-12-09 取消），真遇到也不动——战场侧该模型不挂驱动、静态站立（非人形程序动画 2026-12-13 退役）。
        /// 幂等：已挂且已关根运动的跳过。</summary>
        public static string AssignToPrefabs()
        {
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (ctrl == null) return "[HumanoidBattleAnim] ABORT：控制器不存在，先跑 1 重建战斗控制器\n";
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int assigned = 0, already = 0, noHumanRig = 0, failed = 0;
            // 模型目录：全部生物（人类/怪物逐世界观一层），口径见 SyntyLibrary
            foreach (var modelDir in SyntyLibrary.CreatureModelDirs())
            {
                string name = Path.GetFileName(modelDir);
                string path = modelDir.Replace('\\', '/') + "/" + name + ".prefab";
                if (!File.Exists(path)) continue;
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var an = asset != null ? asset.GetComponent<Animator>() : null; // 只认根上的（CreateUnit 同口径）
                if (an == null || an.avatar == null || !an.avatar.isHuman) { noHumanRig++; continue; }
                if (an.runtimeAnimatorController == ctrl && !an.applyRootMotion) { already++; continue; }
                var so = new SerializedObject(an);
                so.FindProperty("m_Controller").objectReferenceValue = ctrl;
                so.FindProperty("m_ApplyRootMotion").boolValue = false; // 片段全是原地版
                so.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(asset);
                if (an.runtimeAnimatorController == ctrl && !an.applyRootMotion) assigned++;
                else failed++;
            }
            // 只存自己改过的资产（SaveAssets 会把并行会话的脏资产一并落盘）
            return "[HumanoidBattleAnim] 控制器挂到人形模型：新挂 " + assigned + "｜已是 " + already + "｜无人机形骨架跳过 " + noHumanRig
                   + "｜失败 " + failed + "｜" + sw.ElapsedMilliseconds + " ms\n";
        }

        /// <summary>干跑报告（不改任何资产）：归类结果 + 循环标记差异。</summary>
        public static string Report(bool applyLoops)
        {
            var entries = Collect(out var unmatched, out var problems);
            var ordered = entries.OrderBy(e => Array.IndexOf(KindOrder, e.Kind)).ThenBy(e => e.StateName, StringComparer.Ordinal);
            var sb = new StringBuilder("[HumanoidBattleAnim] 干跑报告（不落盘）\n");
            foreach (var group in ordered.GroupBy(e => e.Kind))
            {
                sb.AppendLine("  " + group.Key + " ×" + group.Count());
                foreach (var e in group) sb.AppendLine("    " + e.StateName.PadRight(34) + " 片段=" + e.Clip.name.PadRight(40) + " loop=" + (e.Clip.isLooping ? 1 : 0) + "→" + (e.Loop ? 1 : 0)
                    + " len=" + e.Clip.length.ToString("F2") + "s" + (e.Note.Length > 0 ? "  " + e.Note : ""));
            }
            if (unmatched.Count > 0) { sb.AppendLine("  未归类 " + unmatched.Count + " 个"); foreach (var u in unmatched) sb.AppendLine("    " + u); }
            foreach (var p in problems) sb.AppendLine("  [注意] " + p);
            WriteReport(sb.ToString());
            return sb.ToString();
        }
    }
}

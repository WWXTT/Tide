using System;
using System.Collections.Generic;
using UnityEngine;

namespace MonsterRig
{
    /// <summary>
    /// 人形片段动画的节拍/幅度参数（编辑器生成工具 HumanoidBattleAnimBuilder 与运行时驱动
    /// <see cref="HumanoidUnitAnimator"/> 共用——改一处两边同时生效）。节拍常量（ImpactLeadSeconds /
    /// AttackMaxSpeed）参与烘焙：改后须重跑生成工具，运行时以状态表里烘进去的值为准。
    /// </summary>
    public static class HumanoidAnimTuning
    {
        /// <summary>攻击起手到命中（接触帧）的时长（秒）：资源包攻击片段按分段（蓄力段 WindUp + 挥击段 Hit）取
        /// 接触帧，烘「倍速 + 起始偏移」让接触帧恰好在这段时长到达——长前摇只保留末段，不整段快进。
        /// 编舞器按驱动自报的提前量等命中（IUnitAnimator.ImpactLeadSeconds）；改这个值后须重跑
        /// Tools/Synty模型/人形战斗动画/1（倍速/偏移烘在状态与状态表里）。程序前扑另有自己的档（0.18s）。</summary>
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
    /// 人形单位动作驱动（2026-12-09，用户定案：人形用资源包动画控制器、同义动作多备几组；非人形沿用
    /// <see cref="MonsterRigAnimator"/> 程序动画）：Animator 播人形控制器（BattleHumanoid.controller，
    /// 由编辑器工具 HumanoidBattleAnimBuilder 用 Synty ANIMATION 包片段生成、烘在人形 prefab 的
    /// Animator 上）里的状态，实现 <see cref="IUnitAnimator"/>。
    ///
    /// 状态清单来自 <see cref="HumanoidAnimTable"/>（控制器旁同批生成的状态表；运行时读不到
    /// AnimatorController），状态名 = {Kind}_{Family}_{Variant}[_Femn|_Masc]，全部靠约定：
    /// · Kind（前缀）：Idle（循环待机）/ Fidget（一次性待机小动作，随机间隔插入）/ Attack（一次性，接触帧落在
    ///   编舞器命中节拍）/ Hit（一次性）/ Death（一次性，播完定格）/ Walk（循环）；
    /// · Family（套 = 姿态族）：待机与小动作的起止姿态绑在同一套上（剑待机姿 / 哥布林蹲姿相差 80°+），
    ///   单位按模型名认一套待机（<see cref="InferIdleFamily"/>），小动作只播这一套的；
    ///   攻击/受击/死亡/走跑不分套；
    /// · 性别后缀 _Femn / _Masc：分性别片段只分给对应性别的模型（<see cref="InferStyle"/>）。
    ///
    /// 根运动：片段全是原地版（applyRootMotion 关），攻击前扑与召唤起落沿用程序动画的根反应
    /// （<see cref="RootIdleModule"/>，关掉根浮动）；头注视在 Animator 求值之后叠加（LateUpdate）。
    /// </summary>
    [AddComponentMenu("Tide/Humanoid Unit Animator")]
    public class HumanoidUnitAnimator : MonoBehaviour, IUnitAnimator
    {
        const float AttackFade = 0.08f;   // 攻击起手过渡（秒）——节拍内要完成蓄力末段，过渡要短
        const float HitFade = 0.06f;
        const float DeathFade = 0.15f;
        const float IdleFade = 0.25f;
        const float FidgetFade = 0.3f;
        const float ReviveFade = 0.35f;

        /// <summary>模型名含这些词的认蹲姿待机套（哥布林包）——怪物体型；其余模型用剑包站立待机。
        /// 改口径只动这张表（小写子串匹配）。</summary>
        public static readonly string[] MonsterIdleKeywords =
        {
            "alien", "cat", "kitten", "chick", "fairy", "behemoth", "colossus", "kaiju", "demon", "gargoyle",
            "plague", "werewolf", "ghoul", "yokai", "skeleton", "undead", "wraith", "corpse", "charred", "tengu",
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
        readonly List<ClipState> _hit = new List<ClipState>();      // 不分性别 + 本单位性别
        readonly List<ClipState> _death = new List<ClipState>();
        readonly List<ClipState> _walk = new List<ClipState>();
        readonly Dictionary<int, ClipState> _byHash = new Dictionary<int, ClipState>(); // 状态哈希 → 状态（读回当前状态名用）

        ClipState _baseIdle, _curDeath, _oneShot;
        MonsterAction _base = MonsterAction.Breath;
        bool _paused, _fallen, _ready;
        int _lastAttack = -1, _lastHit = -1, _lastDeath = -1;
        float _nextFidget;

        Func<Vector3?> _lookTarget;
        Transform _head, _neck;
        float _lookYaw, _lookPitch;
        bool _lookEngaged;

        /// <summary>当前生效动作：暂停 &gt; 倒地 &gt; 基础态。</summary>
        public MonsterAction CurrentAction
            => _paused ? MonsterAction.Pause
            : (_fallen ? MonsterAction.FallDown : _base);

        /// <summary>死亡退场驻留时长：死亡片段实播时长 + DeathRestAfter；没有死亡状态回落程序动画档常量。</summary>
        public float DeathHoldSeconds
            => _curDeath != null ? _curDeath.RealLength + HumanoidAnimTuning.DeathRestAfter
                                 : RigMotionTuning.DeathRestSeconds;

        /// <summary>攻击起手到命中的提前量：取状态表烘进去的那份（片段倍速/偏移就是按它算的，保证对得上拍）；
        /// 表缺失/未就绪回落当前常量。</summary>
        public float ImpactLeadSeconds
            => _ready && HumanoidAnimTable.ImpactLead > 0f ? HumanoidAnimTable.ImpactLead : HumanoidAnimTuning.ImpactLeadSeconds;

        public Animator Animator => _animator;
        /// <summary>最近一次进入的状态名（日志/验证读数）。</summary>
        public string CurrentStateName { get; private set; } = "";
        public bool Fallen => _fallen;
        public string Style => _style;
        /// <summary>本单位认的待机套（Sword / Gbl…），诊断读数。</summary>
        public string IdleFamily { get; private set; } = "";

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
            if (!_paused && !_fallen && _oneShot == null && _base == MonsterAction.Breath
                && _fidget.Count > 0 && Time.time >= _nextFidget)
            {
                _oneShot = _fidget[_rng.Next(_fidget.Count)];
                if (_oneShot != null) Enter(_oneShot, FidgetFade, OffsetArg(_oneShot));
                ScheduleFidget();
            }
            if (_root != null) _root.Tick(Time.time, dt);
            UpdateLook(dt);
        }

        /// <summary>按动作类别播放（语义同 <see cref="MonsterRigAnimator.Play"/>；重复的 Breath/Walk 不重启循环）。</summary>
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
                    var atk = Pick(_attack, _lastAttack);
                    _lastAttack = atk != null ? _attack.IndexOf(atk) : -1;
                    if (atk != null) { _oneShot = atk; Enter(atk, AttackFade, OffsetArg(atk)); }
                    if (_root != null) _root.PlayAttack(); // 前扑沿用程序动画根反应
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
                    _curDeath = Pick(_death, _lastDeath);
                    _lastDeath = _curDeath != null ? _death.IndexOf(_curDeath) : -1;
                    if (_curDeath != null) Enter(_curDeath, DeathFade, OffsetArg(_curDeath)); // 播完定格（不循环）
                    break;
            }
        }

        /// <summary>复活：从死亡定格交叉淡化回待机。</summary>
        public void Revive()
        {
            _fallen = false;
            _curDeath = null;
            if (!_ready) return;
            _paused = false;
            _animator.speed = 1f;
            _oneShot = null;
            Enter(_baseIdle, ReviveFade, IdlePhase(_baseIdle));
        }

        public void PlaySummonPop()
        {
            if (_fallen) return;
            if (_root != null) _root.PlaySummonPop();
        }

        public void SetLookTarget(Func<Vector3?> supplier) => _lookTarget = supplier;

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
                return name + ": " + styleLabel + " 待机套=" + IdleFamily + "，状态 待机" + _idle.Count + "/小动作" + _fidget.Count
                    + "/攻击" + _attack.Count + "/受击" + _hit.Count + "/死亡" + _death.Count + "/走跑" + _walk.Count
                    + "，当前 " + CurrentStateName + "，动作 " + CurrentAction;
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
                Debug.LogWarning("[HumanoidAnim] " + name + " 缺 Animator/人形 Avatar/控制器——人形驱动未就绪（战场会回落占位/程序动画）");
                enabled = false;
                return;
            }
            _animator.applyRootMotion = false;                      // 片段全是原地版
            _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; // 离屏单位也要把动作演完（受击/死亡时序不看镜头）
            if (_style.Length == 0) _style = InferStyle(name);
            if (string.IsNullOrEmpty(IdleFamily)) IdleFamily = InferIdleFamily(name);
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
            _idle.Clear(); _fidget.Clear(); _attack.Clear(); _hit.Clear(); _death.Clear(); _walk.Clear(); _byHash.Clear();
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
                _byHash[cs.Hash] = cs;
                // 分性别片段只归对应性别；中性片段人人可用
                if (cs.Style.Length > 0 && cs.Style != _style) continue;
                switch (kind)
                {
                    case "Idle": _idle.Add(cs); break;
                    case "Fidget": _fidget.Add(cs); break;
                    case "Attack": _attack.Add(cs); break;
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
            if (stale > 0 && s_warnedController != rc)
            {
                s_warnedController = rc;
                Debug.LogWarning("[HumanoidAnim] 状态表与控制器 " + rc.name + " 错位 " + stale + " 行——重跑 Tools/Synty模型/人形战斗动画/1 重建战斗控制器和状态表");
            }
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

        /// <summary>根反应（前扑/召唤起落）复用程序动画根模块：只碰模型根，不碰 Animator 驱动的骨骼。</summary>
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
            string[] femaleWords = { "witch", "queen", "princess", "geisha", "kunoichi", "nun", "maiden", "madien", "bride", "goddess", "heroine", "priestess" };
            foreach (var w in femaleWords) if (n.Contains(w)) return "Femn";
            return "Masc";
        }

        /// <summary>按模型名推断待机套：名字含 <see cref="MonsterIdleKeywords"/> 的认蹲姿套（Gbl），其余站立套（Sword）。</summary>
        public static string InferIdleFamily(string modelName)
        {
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

using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using Cysharp.Threading.Tasks;
using GameBoard;
using MonsterRig;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 战斗编舞器（2026-10-13 攻击演出定案）：3D 目标选择（寻路箭头）+ 战斗演出序列。
    ///
    /// 架构背景：引擎战斗是同步结算（宣言→横置→伤害→死亡同帧发完事件），表现层
    /// BattleFieldView 是快照对账。本编舞器先于对账订阅引擎事件，在攻击宣言时即 hold
    /// 参战双方（对账跳过其位置/旋转/移除销毁），缓冲伤害事件，栈清空后组装
    /// CombatPlan 跑 UniTask 演出，结束后释放 hold、刷新对账钉死终态。
    ///
    /// 任务① 目标选择：点单位直接进入（2026-10-14 定案：无操作弹层——产元素全自动）——
    /// 3D 箭头以生物为起点随鼠标动态拉长（悬停合法目标箭头变绿），左键点目标=吸附目标格
/// 冻结渐隐并回传目标给宣言链路（本地 DeclareAttack / 网络 intent，下游不变；确认时
/// 另算 BFS 接近路径供演出定飞行终点）；右键/ESC/点空地取消。
        /// 任务② 演出（2026-10-21 定案：走动退役，移动方式唯一=快速飞行）：直线飞行到目标
        /// 临格（sin 半弧拔起-掠行-落定，不迈步保持呼吸）→攻击前扑→目标受击（溅射第三方
        /// 原地受击；角色目标=立柱脉动；受击按攻击者相对受击者的方位选招，IUnitAnimator.PlayHitFrom，
        /// 2026-12-13，倒地按同一来向）→反击（以实际伤害事件存在性判定——守方横置/先击杀
        /// 自然无）→死者倒地碎裂、原地沉降片刻即收（BattleFieldView.PlayDeathExitAsync，
        /// 2026-10-17 砍掉滚墓+自旋段）→幸存者飞回待机（准备阶段回正由对账恢复；24° 横置
        /// 侧倾 2026-10-15 退役）。
        /// 持握攻击（弓/法杖，2026-12-09 晚用户定案）：攻击者不飞临——原地匀速转向目标、保持持握站立
        /// （IUnitAnimator.HoldsWhenAttacking），不出招；攻击内容交给粒子 = 弹体飞向目标 + 命中件
        /// （BattleRangedAttackFx，2026-12-13 接线：转向后从胸口前放弹体，飞到即播命中件并结算受击/数值，
        /// 命中节拍 = 飞行时长）；打完把朝向恢复成对敌默认，没有归位飞行。守方的持握反击同款（原地转向放弹体）。
        /// 守卫拦截（2026-10-15 挡位定案；2026-12-15 用户定案取消瞬移改双飞）：守卫者与攻击者同帧快速飞向
        /// 被攻击者附近，守卫先到（守卫高速、攻击者慢速）；守卫到挡位即起防御动作 Guard，攻击者至少晚
        /// GuardCoverReadySeconds 到达；挡位点向攻击侧偏移与被保护者错开身位，战后各自飞回归位。规划失败
        /// 回落（攻击者单方飞到守卫者临格开打）。
    ///
    /// 边界：宣攻被取消/响应窗内目标被移走→释放 hold 防幽灵；模型缺失占位胶囊=只动位姿不播
    /// 动作；AI 发起的攻击同走本编舞（事件驱动）；网络模式只接目标选择（事件订阅关闭——
    /// 快照驱动无本地战斗事件）；角色为攻击者=原地不动、目标侧受击（2026-10-13 裁定②）。
    /// 生命周期：BattleScreen.OnEnter 创建、OnExit Dispose（epoch 代际使在途演出自弃）。
    ///
    /// 文件布局（2026-12-13 结构重排，行为零漂移——原 1251 行单文件按职责拆分部）：
    /// CombatChoreographer.cs=字段/构造/Dispose（本文件）｜.Targeting=任务① 目标选择｜
    /// .Capture=任务② 事件捕获与 CombatShot｜.Reticle=瞄准贴片与目标箭头跟踪｜
    /// .Plan=演出计划装配｜.Perform=演出序列（PerformAsync 各段）｜.Motion=飞行/转向/几何｜
    /// .Gaze=战斗注视与工具。
    /// </summary>
    public sealed partial class CombatChoreographer : IDisposable
    {
        // ---- 演出调参 ----
        private const float FlySpeed = 13f;         // 飞行速度（世界单位/秒·2026-10-21 走动退役——移动方式唯一=快速飞行）
        private const float FlyArcHeight = 0.9f;    // 飞行离地弧高（sin 半弧：拔起-掠行-落定）
        // 攻击起手到命中节拍：改由驱动自报（BattleFieldView.ImpactDelayMsOf——人形=资源包攻击片段接触帧的
        // 提前量，程序前扑=固定 0.18s），2026-12-09 起替代原私有常量 ImpactDelayMs=180
        private const int AttackBeatMs = 520;        // 一次攻击完整节拍（含缓冲）
        /// <summary>持握攻击命中后的缓冲下限（毫秒）：弹体飞行吃掉大半节拍时（命中节拍接近/超过整拍），
        /// 受击/数值至少露面这么久再进下一段（回放同值，见 BattleFieldView.PlaybackFx.ReplayRangedTailFloorMs——
        /// 改一处须两处一起改）。</summary>
        private const int RangedTailFloorMs = 140;
        private const float GuardCoverOffset = 0.7f; // 守卫挡位偏移：原目标格心向攻击侧挪——与被保护者错开身位
        private const float GuardCoverCenterPull = 0.5f; // 2026-10-30：挡位点再向盘心（屏幕中心）提半格——两侧对称收拢
        /// <summary>守卫赴挡就位提前量（秒，2026-12-15 取消瞬移改双飞）：守卫先以更快速度到达挡位并起
        /// Guard 防御片段，攻击者至少晚这么久到达/命中；防御抬手约 0.6s，0.65s 留余量。旧 0.9s 是
        /// 瞬移时代等待窗口，瞬移取消后改由守卫飞行+该提前量表达。</summary>
        private const float GuardCoverReadySeconds = 0.65f;
        private const float GuardFlySpeed = 26f;       // 守卫赴挡飞行速度（比普通 FlySpeed 13 快，先到）
        private const float GuardAttackerSlowSpeed = 8f; // 守卫局攻击者速度（比普通慢，后到）
        // 24° 横置侧倾（TiltTapped）2026-10-15 退役：wrapper 恒零；横置当晚再裁=呼吸也不停，只由光波熄表达

        private readonly BattleFieldView _field;
        private readonly Func<BattleViewData> _view;
        private readonly Action _requestRefresh;
        private readonly Func<Player> _selfPlayer;
        private readonly bool _listenEvents;
        private readonly BattleAttackArrow _arrow = new BattleAttackArrow();
        private readonly BattleAttackArrow _guardArrow = new BattleAttackArrow(); // 守卫拦截蓝箭（2026-10-15）
        private bool _arrowLive; // 演出期箭头逐帧跟踪开关（命中节拍关断→渐隐）
        private bool _disposed;
        private int _epoch; // Dispose/新一轮开局代际：在途循环检测即弃
        // ---- 目标选择态 ----
        private BattleCardView _picker;                    // 发起攻击的我方单位
        private Action<BattleCardView> _onPicked;          // 回调：参数 null=对方角色
        // 候选波记账（2026-11-03 波=选择期候选标志）：逐帧回补的已点格——退出选择（取消/确认）
        // 逐格 ClearUnitGlow 显式收，防对账长时间不来残留红波
        private readonly List<(int x, int z)> _waveCells = new List<(int x, int z)>();
        // picker → 宣言的路径交接（寻路固定：确认时的路径供演出直接复用）
        private List<(int x, int z)> _pickedPath;
        private uint _pathAttackerId, _pathTargetId;
        // ---- 战斗捕获态 ----
        private bool _capturing;
        private int _captureSerial;                       // 捕获代次（2026-12-15：防旧帧迟到开演偷走下一场）
        private bool _resolved;                           // 攻击已结算（伤害已发）：参战离场=预期死亡
        private Entity _attackerEntity, _targetEntity;
        private uint _attackerId, _targetId;               // 0=角色
        private bool _heroAttacker, _heroTarget, _attackingIsSelf;
        private readonly List<CombatDamageEvent> _damages = new List<CombatDamageEvent>();
        // ---- 守卫拦截捕获态（2026-10-15 挡位演出）----
        private bool _blocked;                             // 攻击被守卫拦截（目标已改写为守卫者）
        private (int x, int z)? _originalTargetCell;       // 原攻击目标格：守卫者挡位终点（踏此格挡伤害）
        // ---- 攻击瞄准贴片（2026-10-18 晚定案：只挂攻击——放置/发动美术已够）----
        // 守卫不改写贴片（用户定案：守卫飞抵原目标格附近挡位，贴片仍在原目标格）
        private const uint ReticleId = 0x40000000u; // 伪键：真键=RuntimeId 小整数·角色伪键=MaxValue-i，中段不撞
        private bool _reticleUp;          // 贴片在盘
        private uint _reticleSubjectId;   // 贴片主体（0=角色格口径）——并行演出 finally 对账防代拆
        private uint _declaredTargetId;   // 宣言期原目标（守卫改写不覆盖）——贴片主体，演出收尾按此对账
        // ---- 战斗注视钉（2026-10-15 头跟随）：本编舞器下发过的注视单位集（ClearCapture 兜底全清） ----
        private readonly List<uint> _gazePinned = new List<uint>();
        public bool IsTargeting => _picker != null;
        public CombatChoreographer(BattleFieldView field, Func<BattleViewData> view,
            Action requestRefresh, bool listenEvents, Func<Player> selfPlayer)
        {
            _field = field;
            _view = view;
            _requestRefresh = requestRefresh;
            _listenEvents = listenEvents;
            _selfPlayer = selfPlayer;
            if (!listenEvents) return;

            var bus = EventManager.Instance;
            bus.Subscribe<AttackDeclarationEvent>(OnAttackDeclared);
            bus.Subscribe<BlockDeclarationEvent>(OnBlockDeclared);
            bus.Subscribe<AttackResolvedEvent>(OnAttackResolved);
            bus.Subscribe<CombatDamageEvent>(OnCombatDamage);
            bus.Subscribe<CombatCancelledEvent>(OnCombatCancelled);
            bus.Subscribe<CardZoneChangeEvent>(OnCardZoneChanged);
            bus.Subscribe<TurnStartEvent>(OnTurnStart);
            bus.Subscribe<StackEmptyEvent>(OnStackEmpty);
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _epoch++;
            CancelTargeting();
            _arrow.Dispose();
            _guardArrow.Dispose();
            _arrowLive = false;
            ClearCapture();
            if (!_listenEvents) return;

            var bus = EventManager.Instance;
            bus.Unsubscribe<AttackDeclarationEvent>(OnAttackDeclared);
            bus.Unsubscribe<BlockDeclarationEvent>(OnBlockDeclared);
            bus.Unsubscribe<AttackResolvedEvent>(OnAttackResolved);
            bus.Unsubscribe<CombatDamageEvent>(OnCombatDamage);
            bus.Unsubscribe<CombatCancelledEvent>(OnCombatCancelled);
            bus.Unsubscribe<CardZoneChangeEvent>(OnCardZoneChanged);
            bus.Unsubscribe<TurnStartEvent>(OnTurnStart);
            bus.Unsubscribe<StackEmptyEvent>(OnStackEmpty);
        }
    }
}

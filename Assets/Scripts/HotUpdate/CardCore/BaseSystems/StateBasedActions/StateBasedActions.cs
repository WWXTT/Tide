using System;
using System.Collections.Generic;
using System.Linq;
using CardCore.Attribute;

namespace CardCore
{
    /// <summary>
    /// 状态动作类型
    /// </summary>
    public enum SBAActionType
    {
        /// <summary>
        /// 生命值归零：实体进入坟墓
        /// </summary>
        ZeroToughness,

        /// <summary>
        /// 玩家生命值归零：游戏结束
        /// </summary>
        ZeroLife,

        /// <summary>
        /// 区域变更：区域离开触发
        /// </summary>
        ZoneChange,

        /// <summary>
        /// 文本变更：文本变化触发
        /// </summary>
        TextChange,
        // 特征变更（CharacteristicChange，±1/+1 成对湮灭）2026-10-13 用户裁定退役——湮灭会丢失
        // 效果来源，两类计数层允许混挂；枚举位已随 2026-10-30 枚举收拢删除。
    }

    /// <summary>
    /// 状态记录
    /// </summary>
    public class SBAActionRecord
    {
        public SBAActionType Type { get; set; }
        public Entity AffectedEntity { get; set; }
        public object OldValue { get; set; }
        public object NewValue { get; set; }
        public DateTime CheckTime { get; set; }
        public bool Executed { get; set; }
    }

    /// <summary>
    /// 状态动作系统（SBA）
    /// 自动检查器，效果结算后和状态变化后执行检测
    /// 参考MTG：循环执行直到状态稳定
    /// </summary>
    public class StateBasedActions
    {
        private List<SBAActionRecord> _pendingActions = new List<SBAActionRecord>();
        private List<SBAActionRecord> _history = new List<SBAActionRecord>();
        private List<ISBAChecker> _checkers = new List<ISBAChecker>();
        private GameCore _gameCore;
        private int _stabilityCheckCount = 0;
        private const int MAX_STABILITY_CHECKS = 100; // 防止死循环

        // 角色亡语宣判标记（2026-09-15 定案）：RoleDeathEvent 已发、亡语在途——
        // Life 仍 ≤0 但不再开 SBA 窗口/发事件；亡语排干仍未终局时 CheckLifeGameOver 兜底判负
        private readonly HashSet<Player> _proclaimedPlayers = new HashSet<Player>();

        /// <summary>
        /// 是否有待执行的状态动作
        /// </summary>
        public bool HasPendingActions => _pendingActions.Count > 0;

        /// <summary>关键 SBA：影响存活/胜负的两类——只有它们开响应窗口（2026-09-15 SBA=栈对象定案）。</summary>
        private static bool IsCritical(SBAActionRecord a) =>
            a.Type == SBAActionType.ZeroToughness || a.Type == SBAActionType.ZeroLife;

        /// <summary>
        /// 探测（2026-09-15 SBA=栈对象定案）：跑一轮 checker 收集（不执行），只问是否存在关键 SBA
        /// （送墓/判负）。ZoneChange 等记账型不开窗口、照旧自发执行——每次出牌都会产生
        /// 区域变更记录（手牌→发动区→墓地），若一并发窗口会对每次使用开假响应窗。
        /// </summary>
        public bool HasCriticalPendingAfterCheck()
        {
            foreach (var checker in _checkers)
                checker.Check(this, _gameCore);
            return _pendingActions.Any(IsCritical);
        }

        /// <summary>
        /// 清关键记录（信号化）：SBA 栈对象不携带载荷，到点（ResolveStack 的 IsSBA 分支）
        /// 重查——窗口内被救回的 checker 不再 AddAction。记账型记录保留
        /// （ZoneChangeChecker 的 _lastSeen 基线在 Check 内已前移，记录被丢弃=事件永久丢失）。
        /// </summary>
        public void ClearCriticalPending() => _pendingActions.RemoveAll(a => IsCritical(a));

        /// <summary>
        /// 初始化SBA系统
        /// </summary>
        public void Initialize(GameCore gameCore)
        {
            _gameCore = gameCore;
        }

        /// <summary>
        /// 注册检查器
        /// </summary>
        public void RegisterChecker(ISBAChecker checker)
        {
            _checkers.Add(checker);
        }

        /// <summary>
        /// 添加状态动作到待处理列表
        /// </summary>
        public void AddAction(SBAActionRecord action)
        {
            // 检查是否已经存在相同的动作
            if (!_pendingActions.Any(a =>
                a.Type == action.Type &&
                a.AffectedEntity == action.AffectedEntity))
            {
                action.CheckTime = DateTime.Now;
                _pendingActions.Add(action);
            }
        }

        /// <summary>
        /// 执行所有待处理的状态动作
        /// </summary>
        public void ExecuteAll()
        {
            _stabilityCheckCount = 0;

            // 循环执行，直到状态稳定
            do
            {
                if (_gameCore != null && _gameCore.IsGameOver)
                    break; // 判负后空转截断：ZeroLifeChecker 见 Life≤0 恒重排队，烧满 100 轮无意义

                if (!CheckAndExecute())
                    break;

                _stabilityCheckCount++;

                // 防止死循环
                if (_stabilityCheckCount > MAX_STABILITY_CHECKS)
                {
                    break;
                }
            } while (HasPendingActions);
        }

        /// <summary>
        /// 检查并执行状态动作
        /// 返回是否执行了任何动作
        /// </summary>
        public bool CheckAndExecute()
        {
            // 调用所有注册的检查器
            foreach (var checker in _checkers)
            {
                checker.Check(this, _gameCore);
            }

            // 如果有待执行动作，执行并返回true
            if (_pendingActions.Count > 0)
            {
                ExecutePendingActions();
                return true;
            }

            return false;
        }

        /// <summary>
        /// 执行待处理的状态动作
        /// 双杀=平局（2026-12-23 P4）：本批 ZeroLife 到点重查后**双方**都仍归零（救场窗内无人救回、复生层
        /// 也救不回）→ 直接平局终局（GameCore.PublishDrawOnce），不再逐个宣判 RoleDeathEvent——旧口径下两个
        /// 亡语各自「宣告对手获胜」按入队顺序先到先得（=先判 Player1 负），是只写在设计文稿里的隐式裁决。
        /// </summary>
        private void ExecutePendingActions()
        {
            var zeroLife = _pendingActions.Where(a => a.Type == SBAActionType.ZeroLife).ToList();
            if (zeroLife.Count >= 2)
            {
                // 到点重查 + 复生闸先行（与 ExecuteZeroLife 单人口径同款）：仍归零的玩家集合
                var stillDead = new List<SBAActionRecord>();
                foreach (var a in zeroLife)
                {
                    var p = a.AffectedEntity as Player;
                    if (p == null || p.Life > 0) continue;
                    if (Attribute.KeywordRules.TryReborn(p)) continue; // 复生消耗：回 1 血、不宣判
                    stillDead.Add(a);
                }
                if (stillDead.Count >= 2 && _gameCore != null)
                {
                    foreach (var a in stillDead) { a.Executed = true; _history.Add(a); }
                    _pendingActions.Clear();
                    _gameCore.PublishDrawOnce(GameOverReason.Draw);
                    return;
                }
            }

            foreach (var action in _pendingActions)
            {
                ExecuteAction(action);
            }

            _pendingActions.Clear();
        }

        /// <summary>
        /// 执行单个状态动作
        /// </summary>
        private void ExecuteAction(SBAActionRecord action)
        {
            switch (action.Type)
            {
                case SBAActionType.ZeroToughness:
                    ExecuteZeroToughness(action);
                    break;
                case SBAActionType.ZeroLife:
                    ExecuteZeroLife(action);
                    break;
                case SBAActionType.ZoneChange:
                    ExecuteZoneChange(action);
                    break;
                case SBAActionType.TextChange:
                    ExecuteTextChange(action);
                    break;
                // CharacteristicChange 臂已删（2026-10-13 成对湮灭退役——枚举位已随 2026-10-30 枚举收拢删除）
            }

            action.Executed = true;
            _history.Add(action);
        }

        /// <summary>角色亡语宣判中（RoleDeathEvent 已发、亡语在途）——ZeroLifeChecker 与
        /// CheckLifeGameOver 据此跳过，防窗口重开与判负抢跑。</summary>
        public bool IsProclaimed(Player player) => player != null && _proclaimedPlayers.Contains(player);

        /// <summary>
        /// 执行生命值归零动作
        /// </summary>
        private void ExecuteZeroLife(SBAActionRecord action)
        {
            var player = action.AffectedEntity as Player;
            if (player == null) return;
            // 到点重验（2026-09-15 SBA=栈对象定案）：记录检出后状态可能已被响应窗口内的救场改写——
            // 血量已回正或已判负 → 空转
            if (player.Life > 0 || (_gameCore != null && _gameCore.IsGameOver)) return;

            // 复生消耗闸（2026-10-19 角色复生定案，镜像 DeathRules.TryKill 的复生闸）：宣判前先问
            // 复生层——消耗 1 层、生命回 1、不发 RoleDeathEvent 也不落宣判标记（Life>0 后下轮
            // ZeroLifeChecker 自然不再检出）。时点=响应窗口之后（ZeroLife 为关键 SBA，结算前照常
            // 开窗口——救场治疗与复生同窗口语义，与生物死亡路径口径一致）。
            if (Attribute.KeywordRules.TryReborn(player)) return;

            // 角色亡语定案（2026-09-15，判负效果化）：不直接终局——发角色死亡事件，
            // 角色亡语（默认=宣告对手获得胜利，宣判即终局）经触发式轮结算；
            // 亡语被全拦/未挂时由 GameCore.CheckLifeGameOver 兜底判负 LifeZero。
            // 宣判标记防重入：此后 Life 仍 ≤0，但不再开 SBA 窗口、不再发事件。
            _proclaimedPlayers.Add(player);
            PublishEvent(new RoleDeathEvent { Player = player });
        }

        /// <summary>
        /// 执行防御力归零动作（单位死亡：含战场尸体清理）——经死亡决策表统一裁决。
        /// 死亡归因（2026-09-07）：伤害/流失路径标死时在卡上留档（死因+死亡来源），此处消费——
        /// 伤害致死→DamageLethal+伤害来源；减益致死（未标死、toughness≤0）无来源→ZeroToughness+null。
        /// </summary>
        private void ExecuteZeroToughness(SBAActionRecord action)
        {
            var card = action.AffectedEntity as Card;
            if (card == null) return;
            // 到点重验（2026-09-15 SBA=栈对象定案）：记录检出后状态可能已被响应窗口内的救场改写——
            // 已离场（含本批先杀，TryKill 对已死卡不设防、CardDestroyEvent 会再发=亡语二触发）
            // 或已被救回（治疗解标死 IsAlive 复位）→ 空转，不重复送墓。
            if (card.GetZone() != Zone.Battlefield) return;
            bool stillDead = !card.IsAlive
                || (_gameCore != null && _gameCore.LayerEngine.CalculateToughness(card) <= 0);
            if (!stillDead) return;
            Attribute.DeathRules.TryKill(
                card,
                card._pendingDeathCause ?? Attribute.DeathCause.ZeroToughness,
                card._pendingDeathSource,
                _gameCore?.ZoneManager);
        }

        /// <summary>
        /// 执行区域变更动作：补发区域变更事件，使离开/进入区域触发式可观察。
        /// </summary>
        private void ExecuteZoneChange(SBAActionRecord action)
        {
            var card = action.AffectedEntity as Card;
            if (card == null) return;

            Zone oldZone = action.OldValue is Zone oz ? oz : Zone.None;
            Zone newZone = action.NewValue is Zone nz ? nz : Zone.None;

            PublishEvent(new CardZoneChangeEvent
            {
                Card = card,
                OldZone = oldZone,
                NewZone = newZone,
                Controller = card.GetController()
            });
        }

        /// <summary>
        /// 执行文本变更动作。当前数据模型无文本源，留空（对应 TextChangeChecker 的空实现）。
        /// </summary>
        private void ExecuteTextChange(SBAActionRecord action)
        {
        }
        // 成对湮灭执行器（特征变更）已随 2026-10-13 用户裁定删除——同 SBACheckers.cs 尾注。

        /// <summary>
        /// 发布事件：优先经由 GameCore 统一路由（使 Trigger/Layer 引擎能观察到 SBA 产生的
        /// 销毁/区域/指示物事件），未注入时退化为直接走事件总线。
        /// </summary>
        private void PublishEvent<T>(T e) where T : IGameEvent
        {
            if (_gameCore != null)
                _gameCore.PublishEvent(e);
            else
                EventManager.Instance.Publish(e);
        }

        /// <summary>
        /// 清空历史记录（GameCore.Reset 调；验证器夹具重置也用）
        /// </summary>
        public void ClearHistory()
        {
            _pendingActions.Clear();
            _history.Clear();
            _stabilityCheckCount = 0;
            _proclaimedPlayers.Clear(); // 宣判标记随对局重置
            // 区域变更检查器（2026-12-13 改走「一回合一次全量 + 变更记录增量」）：重置后的首次检查
            // 回到全量扫描重建基线
            foreach (var checker in _checkers)
                if (checker is ZoneChangeChecker zoneChecker) zoneChecker.RequestFullScan();
        }
    }

    /// <summary>
    /// 扩展方法：获取最近的状态变化
    /// </summary>
    public static class SBAExtensions
    {
        /// <summary>
        /// 获取最近的状态变化
        /// </summary>
        public static List<StateChangeEvent> GetRecentStateChanges(this List<StateChangeEvent> events, int count = 10)
        {
            return events.TakeLast(count).ToList();
        }
    }
}

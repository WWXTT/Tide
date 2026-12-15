using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CardCore
{
    /// <summary>
    /// 卡牌效果可作用对象。
    /// 世界观定案：角色（玩家化身）就是普通生物单位——关键词存储放在 Entity 层，
    /// Player 与 Card 同构持有（角色默认带神佑状态已随 2026-10-13 神佑删除退役）。
    /// </summary>
    public abstract class Entity : ITimestamped
    {
        private TimestampInfo _timestamp;
        private bool _isAlive = true;

        // 关键词存储（不叠加定案 2026-10-08；2026-10-09 全轨取代修订：Contains 去重——同一关键词至多一份；
        // 文本（印刷/设置）与战中附加状态**互不补充**——新授予全轨取代旧实例，消耗=整词撤除无跨轨回补）
        internal List<string> _keywords = new List<string>();

        // 指示物存储（上移 Entity：角色/卡牌同构——剧毒/毒素可指向玩家；对齐 _keywords 先例）。
        // 计数模型：_counters 字典存净量（带符号——攻/血/费指示物可 ±）。
        // 回合时钟 _counterClocks 已删（2026-10-08 死路径清理：限时档一律 UntilEndOfTurn
        // 回合末整清或 TickPolicy 逐层倒数，无多回合时钟消费者）。
        internal Dictionary<string, int> _counters = new Dictionary<string, int>();

        // 指示物来源（2026-09-07 定案：增益/减益经指示物承载，指示物也带来源）：
        // 与 _counters 同粒度——每类 id 记最后施加方，计数归零即丢弃（GetCounterSource 查询）。
        // 消费方：剧毒死亡来源、减益致死归因；毒素回合末伤害保持 null（定案：毒素不是伤害来源实体）。
        internal Dictionary<string, Entity> _counterSources = new Dictionary<string, Entity>();

        // 关键词轨别台账（2026-09-09 三轨制定案；2026-10-08 不叠加；2026-10-09 全轨取代修订）：
        // _keywords 是真身，台账按关键词全轨唯一——新授予无论轨别取代旧实例；
        // 只服务清除口径与值/次数读数（换区清 Temp、净化清 Temp+Status、保留 Printed+Setting）。
        internal List<KeywordGrant> _keywordGrants = new List<KeywordGrant>();

        public TimestampInfo TimestampInfo => _timestamp;
        public DateTime CreationTime => _timestamp.DateTime;
        public uint SequenceNumber => _timestamp.Sequence;

        // 网络实体身份（M1 协议定案 2026-09-10）：进程内全局唯一自增实例 ID。
        // 不能复用 Card.ID（那是卡表模板 ID，BuildDeck 副本共享）；时间戳路线也不通
        // （Card 构造 createTimestamp:false，Sequence 恒 0）。构造期分配 → token/复制卡
        // 天然有 ID，无惰性登记时序耦合；跨局不重置（同进程多局防串号）。
        // Interlocked 必需：无头桥在后台线程构造实体。
        private static long _nextRuntimeId;
        public uint RuntimeId { get; } = (uint)Interlocked.Increment(ref _nextRuntimeId);

        /// <summary>
        /// 对拍重置（M3，2026-09-23）：RuntimeId 计数器归零，使同种子两局的事件流/快照
        /// 可逐值对拍。**仅供验证器在局边界调用**——旧局实体必须已不再被引用，且须同步
        /// NetEntityDirectory.Clear()（防旧缓存与新 ID 串号）。运行时路径禁用。
        /// </summary>
        public static void ResetRuntimeIdCounterForVerification()
        {
            _nextRuntimeId = 0;
        }

        /// <summary>
        /// 是否存活。默认 true；死亡 / 牺牲 / 被消灭时置 false，此后只在四个时点复位为 true：再次进战场
        /// （ZoneContainer.OnCardMoved 入场复活，2026-11-15）、进手牌（同处「进手牌复位」，2026-12-09）、
        /// 复生 / 延迟死亡、治疗救回。墓地 / 牌库 / 除外里的死卡保持 false。
        /// </summary>
        public bool IsAlive
        {
            get => _isAlive;
            set => _isAlive = value;
        }

        protected Entity(bool createTimestamp = true)
        {
            if (createTimestamp)
            {
                _timestamp = TimestampSystem.CreateTimestamp();
            }
            else
            {
                _timestamp = default;
            }
        }

        /// <summary>
        /// 更新时间戳（用于复制等情况）
        /// </summary>
        public void UpdateTimestamp(TimestampInfo newTimestamp)
        {
            _timestamp = newTimestamp;
        }

        /// <summary>
        /// 指示物只读快照（滤 0 层——展示口径与 SerializableRuntimeCardState.FromCard 一致）。
        /// _counters 是 internal：Card 快照走同程序集直读，Player 不是 Card 走不了那条路，
        /// UI 程序集（角色立柱/悬停状态段）经此口枚举角色层指示物。
        /// </summary>
        public IEnumerable<KeyValuePair<string, int>> EnumerateCounters()
        {
            foreach (var kvp in _counters)
                if (kvp.Value != 0) yield return kvp;
        }
    }

    /// <summary>
    /// 关键词轨别（三轨制定案 2026-09-09）：同文本赋予按来源分轨后的清除口径。
    /// 2026-12-03 效果层赋予通道删除后：运行时只写 Printed（卡面本体）与光环 live-query；
    /// Setting/Temp 无新写入者，保留枚举供旧档/清除逻辑兼容。
    /// </summary>
    public enum KeywordLane
    {
        /// <summary>卡面本体（装载期注入；净化/换区都不清）</summary>
        Printed,
        /// <summary>设置类（旧魔法卡赋予；2026-12-03 起无效果层写入者，净化/换区都不清——兼容保留）</summary>
        Setting,
        // GrantedPermanent（生物赋的永久关键词）车道已删（2026-10-08 死车道清理：
        // GrantKeywordHandler 判轨只有 Setting/Temp，运行时无任何写入者——轨制收敛）。
        /// <summary>临时关键词（旧效果层赋予；2026-12-03 起无新写入者，换区清、净化清——兼容保留）</summary>
        Temp,
        /// <summary>可移除状态（净化清）</summary>
        Status,
    }

    /// <summary>关键词授予台账条目：_keywords 是真身，本台账只记轨别与来源供清除口径消费。
    /// 2026-10-07 深夜参数化定案：Value=实例值、Limit=生效次数/回合（随授予效果的次数档传入）——
    /// 运行时消费已清零（坚韧 2026-10-08 指示物化、守护配对制无限次改写），现仅作
    /// 不叠加（2026-10-09 全轨取代）台账账目。字段默认 1/1：旧构造点（印刷装载/形态复制）与旧档自动兜底。</summary>
    public class KeywordGrant
    {
        public string Keyword;
        public KeywordLane Lane;
        public Entity Source;
        public int Value = 1;
        public int Limit = 1;
    }

    /// <summary>
    /// 战斗单位基类
    /// </summary>
    public class Unit : Entity
    {
        private int _baseAttack = 0;

        public int BaseAttack
        {
            get => _baseAttack;
            set => _baseAttack = value;
        }
    }

    /// <summary>
    /// 玩家类
    /// </summary>
    public class Player : Entity
    {
        private string _name;
        private int _maxHealth;
        private int _life;
        private List<Card> _deck = new List<Card>();
        private List<Card> _hand = new List<Card>();

        public Player Opponent { get; set; }
        /// <summary>AI 玩家标志。true 时目标选择器跳过弹窗，直接自动选择。</summary>
        public bool IsAI { get; set; } = false;
        public string Name => _name;
        public int MaxHealth => _maxHealth;

        /// <summary>
        /// 提升生命值上限（溢出治疗经 LifeUp 指示物转化时调用——层效果，角色不换区→默认持续时间 max=整局）。
        /// 不做负值钳制：调用方语义保证 amount&gt;0。
        /// </summary>
        public void IncreaseMaxHealth(int amount)
        {
            if (amount > 0) _maxHealth += amount;
        }

        /// <summary>
        /// 降低生命值上限（2026-09-11 定案：流失及所有扣命代价改扣上限）。
        /// 超出的当前血一起裁掉；本来就受伤只扣上限（当前血不动）；归零=正常死亡（生命判定收尾）。
        /// </summary>
        public void DecreaseMaxHealth(int amount)
        {
            if (amount <= 0) return;
            _maxHealth -= amount;
            if (_maxHealth < 0) _maxHealth = 0;
            if (_life > _maxHealth) _life = _maxHealth;
        }

        /// <summary>
        /// 跨局复位（GameCore.Reset 专用）：上限与当前生命回初始。
        /// 上限可能被回血溢出（LifeUp）抬高、被流失压低——跨局都不得残留
        /// （2026-09-20 修复：原 Reset 只做 Life=Max，虚高上限被带进新局，连跑多局开局生命 33/40）。
        /// </summary>
        public void ResetVitals(int maxHealth)
        {
            _maxHealth = maxHealth;
            _life = maxHealth;
        }

        public int Life
        {
            get => _life;
            set => _life = value;
        }
        public List<Card> Deck => _deck;
        public List<Card> Hand => _hand;

        // 抵消（流失/弃牌/送墓兑换黑元素）单局计数已删（2026-09-14：CostOffset 抵消系统随错边经济全面退役，
        // 资源支付改走代价栏 Payload 原子——黑白获取通道唯一=卡结算，无单局兑换上限）。

        /// <summary>疲劳计数：空卡组抽牌次数，第 N 次疲劳造成 N 点递增伤害（炉石式）。</summary>
        // FatigueCount 已进 PlayerState DTO（M1 网络协议 2026-09-10，GetTagDefinitions 已登记）。
        public int FatigueCount { get; set; }

        // ===== 英雄技能（2026-10-07 卡牌化改版：技能=构筑标记的结界卡，旧三色硬编码技能退役）=====
        /// <summary>技能卡实体：开局由 InitGame 从牌库抽出放入 FieldZone（英雄技能栏），
        /// 发动=横置本卡（一回合一次=回合开始重置），走通用主动路径（入栈可被响应）。
        /// 资格/抽取/落位见 HeroSkillSystem（CanBeSkillCard/ExtractSkillCard/AssignSkill）。
        /// 运行时引用，每局 InitGame 重建；快照恢复后由 ResolveSkillCard 惰性回填。</summary>
        public Card HeroSkillCard;
        /// <summary>英雄技能预选主动效果序号（0 基准，序=CardData 主动效果序；AssignSkill 写入，
        /// 运行期 SkillEffectsOf 只暴露该条；0=旧档/首条兼容）。无技能卡时=0。</summary>
        public int HeroSkillEffectIndex;
        // 玩家级 HeroSkill id 字段已删（卡牌化后无枚举可指）；发动计数=技能卡 SkillUse 指示物。

        /// <summary>重置疲劳计数（新对局开始时调用）。</summary>
        public void ResetFatigueCount()
        {
            FatigueCount = 0;
        }


        public Player(string name, int maxHealth)
        {
            _name = name;
            _maxHealth = maxHealth;
            _life = maxHealth;
            // 神佑（效果死亡免疫状态）已删（2026-10-13）：角色不被效果处决由目标层保障
            //（消灭行 TargetFilter=NoRole）；未来「效果处决角色」按高价终极手段直写表。
        }

        public void AddToDeck(Card card)
        {
            _deck.Add(card);
        }

        public void AddToHand(Card card)
        {
            _hand.Add(card);
        }

        public void RemoveFromHand(Card card)
        {
            _hand.Remove(card);
        }

        public void RemoveFromDeck(Card card)
        {
            _deck.Remove(card);
        }

        /// <summary>
        /// 选择连锁响应
        /// </summary>
        public EffectInstance ChooseChainResponse(object currentChain)
        {
            // UI：弹窗
            // AI：规则判断
            return null; // 表示 Pass
        }

        /// <summary>
        /// 检查是否有可行动作
        /// </summary>
        public bool HasAvailableAction()
        {
            // 检查手牌中是否有可发动的卡牌
            return _hand.Any(card => card is IHasRuntimeEffects hasEffects &&
                hasEffects.RuntimeEffects != null &&
                hasEffects.RuntimeEffects.Count > 0);
        }
    }
}

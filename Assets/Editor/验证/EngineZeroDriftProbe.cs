using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using CardCore.AI;
using UnityEditor;
using UnityEngine;

namespace CardCore.Editor
{
    /// <summary>
    /// 引擎零漂移探针（2026-12-13）：同一批种子、同一批脚本 AI 对局，对每局的**事件流 + 终局面板**取 SHA256。
    /// 声称「行为不变」的引擎改造（投影开关 / 层引擎读路径 / SBA 快照改增量 / 效果转换缓存等）前后各跑一次，
    /// 逐局哈希必须相同——比「胜率没变」「E2E 计数没变」强：事件流逐值逐序可比。
    ///
    /// - 对局：`AiDuelRunner.Run`（与无头 TideSim 同一执行器）。三色预组两两对阵（含镜像）× 3 个种子段
    ///   （前两段用预组对应的脚本策略，第三段双方通用策略），共 18 局，序号固定。
    /// - 身份：每局前把 RuntimeId / EventId 计数器归零并清 `NetEntityDirectory`（回环验证器 M3 对拍同款），
    ///   哈希可跨进程、跨改动比对。
    /// - 指纹：`AnyPublished` 上的每个游戏事件做反射字段转储（类型名 + 公开字段/属性 + 实体 RuntimeId）——
    ///   **不依赖 `NetEventProjector`**（投影本身也是被改造对象，且单机局改后不再投影）。
    ///   时间戳类字段不参与。终局面板：双方全部区域的卡序、攻/血/横置/存活/指示物/关键词、生命、回合号。
    /// - 用法：菜单 Tools/验证/引擎零漂移探针，或 `EngineZeroDriftProbe.Run(from, count, maxTurns, savePath)`。
    ///   分段跑是为了单次调用不超时；savePath 非空时把报告写盘（`.ztmp` 下），改动前后各存一份再 diff。
    /// </summary>
    public static class EngineZeroDriftProbe
    {
        private const int MatchupCount = 6; // 三套预组的有序对阵（含镜像）

        /// <summary>固定对局总数（3 段 × 6 个对阵）。</summary>
        public static int GameCount => MatchupCount * 3;

        // ======================================== 采集缓冲 ========================================

        private static readonly StringBuilder _buf = new StringBuilder(1 << 22);
        private static bool _capturing;
        private static int _eventCount;
        private static string _rawPath; // DumpRaw 调试口：非空时把本局指纹原文写盘
        private static readonly Dictionary<Type, MemberInfo[]> _members = new Dictionary<Type, MemberInfo[]>();
        private static readonly Dictionary<string, FieldInfo> _cardFields = new Dictionary<string, FieldInfo>();
        private static readonly FieldInfo _entityCounters = typeof(Entity).GetField("_counters", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo _entityKeywords = typeof(Entity).GetField("_keywords", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly string[] CardStateFields =
        {
            "_power", "_life", "_maxLife", "_zone", "_isTapped", "_isNegated", "_isNullified", "_isRevealed",
            "_baseCost", "_costModifier", "_controller",
        };

        private static void OnAnyPublished(IEventData eventData)
        {
            if (!_capturing || !(eventData is IGameEvent e)) return;
            _eventCount++;
            _buf.Append(e.GetType().Name).Append('#').Append(e.EventId).Append('{');
            DumpMembers(_buf, e, 0);
            _buf.Append("}\n");
        }

        /// <summary>转储对象的公开实例字段与属性（按名排序；只读，不触发任何引擎路径）。</summary>
        private static void DumpMembers(StringBuilder sb, object o, int depth)
        {
            if (o == null || depth > 3) return;
            var t = o.GetType();
            MemberInfo[] members;
            lock (_members)
            {
                if (!_members.TryGetValue(t, out members))
                {
                    // Timestamp / TimestampInfo / SequenceNumber 是 TimestampSystem 的进程级流水号，局间不归零，不参与指纹
                    members = t.GetMembers(BindingFlags.Public | BindingFlags.Instance)
                        .Where(m => (m.MemberType == MemberTypes.Field || m.MemberType == MemberTypes.Property)
                                    && m.Name != "Timestamp" && m.Name != "TimestampInfo" && m.Name != "SequenceNumber")
                        .OrderBy(m => m.Name, StringComparer.Ordinal)
                        .ToArray();
                    _members[t] = members;
                }
            }
            for (int i = 0; i < members.Length; i++)
            {
                object v;
                try
                {
                    if (members[i] is FieldInfo f) v = f.GetValue(o);
                    else if (members[i] is PropertyInfo p)
                    {
                        if (p.GetIndexParameters().Length > 0) continue;
                        v = p.GetValue(o);
                    }
                    else continue;
                }
                catch
                {
                    v = null;
                    sb.Append(members[i].Name).Append("=!");
                    continue;
                }
                sb.Append(members[i].Name).Append('=');
                DumpValue(sb, v, depth + 1);
                sb.Append('|');
            }
        }

        private static void DumpValue(StringBuilder sb, object v, int depth)
        {
            if (v == null) { sb.Append('~'); return; }
            var t = v.GetType();
            if (v is string s) { sb.Append(s.Replace('|', '/').Replace('\n', ' ')); return; }
            if (t.IsEnum) { sb.Append(v.ToString()); return; }
            if (v is bool || v is char || v is int || v is long || v is short || v is byte || v is uint || v is ulong || v is sbyte || v is ushort)
            {
                sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture)); return;
            }
            if (v is float fl) { sb.Append(BitConverter.DoubleToInt64Bits(fl)); return; }
            if (v is double d) { sb.Append(BitConverter.DoubleToInt64Bits(d)); return; }
            if (v is decimal m) { sb.Append(m.ToString(CultureInfo.InvariantCulture)); return; }
            if (v is Entity ent)
            {
                sb.Append(ent.GetType().Name).Append('#').Append(ent.RuntimeId);
                if (ent is Card c) sb.Append(':').Append(StableCardId(c.ID));
                return;
            }
            if (v is DateTime || v is TimeSpan) { sb.Append('T'); return; }
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Nullable<>))
            {
                DumpValue(sb, t.GetProperty("Value").GetValue(v), depth);
                return;
            }
            if (v is IEnumerable list)
            {
                sb.Append('[');
                foreach (object item in list)
                {
                    if (item == null) { sb.Append("~;"); continue; }
                    if (item is Entity || item.GetType().IsPrimitive || item.GetType().IsEnum || item is string)
                    {
                        DumpValue(sb, item, depth + 1);
                        sb.Append(';');
                    }
                    else
                    {
                        // 复合元素（结构体/类）：转储其公开成员，避免只留类型名
                        sb.Append(item.GetType().Name).Append('{');
                        DumpMembers(sb, item, depth + 1);
                        sb.Append("};");
                    }
                }
                sb.Append(']');
                return;
            }
            if (t.IsClass && !t.IsSubclassOf(typeof(Delegate)))
            {
                // 其它引用类型载荷：转储公开成员（深度上限内），规则对象过大时自然被深度截断
                sb.Append(t.Name).Append('{');
                DumpMembers(sb, v, depth);
                sb.Append('}');
                return;
            }
            sb.Append(t.Name);
        }

        /// <summary>衍生物卡 ID = 模板 ID + "#" + TimestampSystem 进程级流水号（SummonTokenHandler），局间不归零——
        /// 指纹只取 "#" 前的模板 ID。</summary>
        private static string StableCardId(string id)
        {
            if (string.IsNullOrEmpty(id)) return id;
            int cut = id.IndexOf('#');
            return cut < 0 ? id : id.Substring(0, cut);
        }

        private static FieldInfo CardField(string name)
        {
            lock (_cardFields)
            {
                if (!_cardFields.TryGetValue(name, out var fi))
                {
                    fi = typeof(Card).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
                    _cardFields[name] = fi;
                }
                return fi;
            }
        }

        private static void DumpCounters(StringBuilder sb, Entity e)
        {
            var dict = _entityCounters?.GetValue(e) as Dictionary<string, int>;
            if (dict == null || dict.Count == 0) return;
            foreach (var kv in dict.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.Append(' ').Append(kv.Key).Append('*').Append(kv.Value);
        }

        private static void DumpKeywords(StringBuilder sb, Entity e)
        {
            var list = _entityKeywords?.GetValue(e) as List<string>;
            if (list == null || list.Count == 0) return;
            sb.Append(" kw=").Append(string.Join(",", list));
        }

        /// <summary>终局面板：双方生命/指示物/关键词 + 全部区域的卡序与逐卡状态（对局结束后棋盘已卸，读数确定）。</summary>
        private static void DumpFinalState(GameCore core)
        {
            var allZones = (Zone[])Enum.GetValues(typeof(Zone));
            _buf.Append("FINAL turn=").Append(core.TurnEngine.TurnNumber).Append('\n');
            foreach (var p in new[] { core.Player1, core.Player2 })
            {
                _buf.Append("PLAYER#").Append(p.RuntimeId).Append(" life=").Append(p.Life).Append(" alive=").Append(p.IsAlive);
                DumpCounters(_buf, p);
                DumpKeywords(_buf, p);
                _buf.Append('\n');
                foreach (var zone in allZones)
                {
                    var cards = core.ZoneManager.GetCards(p, zone);
                    _buf.Append(" Z ").Append(zone).Append(" [");
                    for (int i = 0; i < cards.Count; i++)
                    {
                        var c = cards[i];
                        if (c == null) { _buf.Append("~;"); continue; }
                        _buf.Append(c.GetType().Name).Append('#').Append(c.RuntimeId).Append(':').Append(StableCardId(c.ID));
                        foreach (var name in CardStateFields)
                        {
                            var fi = CardField(name);
                            _buf.Append(' ').Append(name).Append('=');
                            if (fi == null) { _buf.Append('?'); continue; }
                            var v = fi.GetValue(c);
                            if (v is Player cp) { _buf.Append("Player#").Append(cp.RuntimeId); continue; }
                            _buf.Append(v);
                        }
                        DumpCounters(_buf, c);
                        DumpKeywords(_buf, c);
                        _buf.Append(';');
                    }
                    _buf.Append("]\n");
                }
            }
        }

        // ======================================== 区域变更检查器 新旧对拍 ========================================

        /// <summary>
        /// 区域变更检查器新旧对拍（2026-12-13 SBA 快照改造的自检）：同一份真实 GameCore 上随机移牌
        /// （Move×2 / Add×2 / Remove / Clear，含空移动、同一张卡跨玩家容器双挂、手牌满员改投），每步之后让
        /// 「现行检查器（一回合一次全量 + 变更记录增量）」与「旧检查器（每次全量重建，见 <see cref="LegacyZoneScan"/>，
        /// 旧算法原样重写）」各查一遍，逐条比对发出的区域变更记录（卡、旧区、新区、顺序）。待执行记录按概率保留，
        /// 让两条路径走到同样的「已有同卡待执行记录则去重」分支。全程不执行记录（不发布事件、不改局面）。
        /// 返回 "SAME" 或首个分歧的步骤与内容。对局内回合号不变，走的是增量路径（首步为全量）。
        /// </summary>
        public static string SbaZoneDifferential(int seed, int steps)
        {
            var core = GameCore.Instance;
            EnsureThemes();
            int z = ((Zone[])Enum.GetValues(typeof(Zone))).Length;
            core.InitGame(CardLoader.BuildDeck(_themes[0].deck, 1), CardLoader.BuildDeck(_themes[1].deck, 1), rngSeed: seed);

            var sbaNew = new StateBasedActions();
            sbaNew.Initialize(core);
            var checker = new ZoneChangeChecker();
            sbaNew.RegisterChecker(checker);
            var sbaOld = new StateBasedActions();
            sbaOld.Initialize(core);
            sbaOld.RegisterChecker(new LegacyZoneScan());

            var pendingField = typeof(StateBasedActions).GetField("_pendingActions", BindingFlags.NonPublic | BindingFlags.Instance);
            var rng = new System.Random(seed * 7919 + 13);
            var all = new List<Card>();
            var positions = (DeckPosition[])Enum.GetValues(typeof(DeckPosition));

            for (int step = 1; step <= steps; step++)
            {
                // 操作
                var p = rng.Next(2) == 0 ? core.Player1 : core.Player2;
                var container = core.ZoneManager.GetZoneContainer(p);
                all.Clear();
                foreach (var player in new[] { core.Player1, core.Player2 })
                    foreach (var zone in Enum.GetValues(typeof(Zone)))
                        all.AddRange(core.ZoneManager.GetCards(player, (Zone)zone));
                var card = all[rng.Next(all.Count)];
                int op = rng.Next(7);
                Zone from = rng.Next(10) < 7 ? card.GetZone() : (Zone)rng.Next(z);
                Zone to = (Zone)rng.Next(z);
                try
                {
                    if (op == 0) { if (from != to) container.Move(card, from, to); }
                    else if (op == 1) { if (from != to) container.Move(card, from, to, positions[rng.Next(positions.Length)]); }
                    else if (op == 2) container.Add(card, to);
                    else if (op == 3) container.Add(card, to, positions[rng.Next(positions.Length)]);
                    else if (op == 4) container.Remove(card, from);
                    else if (op == 5) container.Clear(to);
                    // op == 6：不动，只检查
                }
                catch (Exception ex)
                {
                    return $"OP_THROW step={step} op={op} {ex.GetType().Name}: {ex.Message}";
                }

                // 两个检查器各查一遍，比对记录序列
                sbaNew.HasCriticalPendingAfterCheck();
                sbaOld.HasCriticalPendingAfterCheck();
                var a = (List<SBAActionRecord>)pendingField.GetValue(sbaNew);
                var b = (List<SBAActionRecord>)pendingField.GetValue(sbaOld);
                if (a.Count != b.Count)
                    return $"DIFF step={step} op={op} count new={a.Count} old={b.Count}";
                for (int i = 0; i < a.Count; i++)
                {
                    if (!ReferenceEquals(a[i].AffectedEntity, b[i].AffectedEntity)
                        || !Equals(a[i].OldValue, b[i].OldValue) || !Equals(a[i].NewValue, b[i].NewValue))
                        return $"DIFF step={step} op={op} card={card.ID} index={i}: "
                            + $"new=({a[i].AffectedEntity?.RuntimeId},{a[i].OldValue}->{a[i].NewValue}) "
                            + $"old=({b[i].AffectedEntity?.RuntimeId},{b[i].OldValue}->{b[i].NewValue})";
                }
                // 待执行记录按概率保留（两侧同步），走到「同卡已有待执行记录则去重」分支
                if (rng.Next(10) < 7) { a.Clear(); b.Clear(); }
            }
            return $"SAME steps={steps} seed={seed}";
        }

        /// <summary>旧区域变更检查器（2026-12-13 改造前的算法原样重写，只作对拍参照，不走引擎里的现行代码）。</summary>
        private sealed class LegacyZoneScan : ISBAChecker
        {
            private readonly Dictionary<Card, (Player owner, Zone zone)> _lastSeen
                = new Dictionary<Card, (Player owner, Zone zone)>();

            public void Check(StateBasedActions sba, GameCore gameCore)
            {
                var zones = (Zone[])Enum.GetValues(typeof(Zone));
                var current = new Dictionary<Card, (Player owner, Zone zone)>();
                foreach (var player in new[] { gameCore.Player1, gameCore.Player2 })
                {
                    foreach (var zone in zones)
                    {
                        foreach (var card in gameCore.ZoneManager.GetCards(player, zone))
                            current[card] = (player, zone);
                    }
                }

                foreach (var kv in current)
                {
                    if (_lastSeen.TryGetValue(kv.Key, out var prev) &&
                        (prev.zone != kv.Value.zone || prev.owner != kv.Value.owner))
                    {
                        sba.AddAction(new SBAActionRecord
                        {
                            Type = SBAActionType.ZoneChange,
                            AffectedEntity = kv.Key,
                            OldValue = prev.zone,
                            NewValue = kv.Value.zone
                        });
                    }
                }

                _lastSeen.Clear();
                foreach (var kv in current)
                    _lastSeen[kv.Key] = kv.Value;
            }
        }

        // ======================================== 对局矩阵 ========================================

        private static readonly AiStrategy[] BlockStrategies =
        {
            null, // 第 0 段：预组对应的脚本策略（AutoMatch）
            null, // 第 1 段：同上
            AiStrategy.General, // 第 2 段：双方通用策略
        };
        private static readonly int[] BlockSeeds = { 1101, 2203, 3307 };

        private static List<(string key, List<CardData> deck, string skillCardId)> _themes;

        private static void EnsureThemes()
        {
            if (_themes != null) return;
            _themes = Tests.BattleDeckSources.ThemeDecksWithSkills();
            if (_themes.Count != 3)
                throw new InvalidOperationException($"主题预组应为 3 套，实际 {_themes.Count}");
        }

        // ======================================== 入口 ========================================

        [MenuItem("Tools/验证/引擎零漂移探针")]
        public static void RunMenu()
        {
            string path = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), ".ztmp", "engine_perf", "zerodrift_menu.txt");
            Debug.Log(Run(0, GameCount, 60, path));
        }

        /// <summary>调试口：单跑一局并把指纹原文（事件转储 + 终局面板）写盘，用于定位两份指纹的首次分歧点。</summary>
        public static string DumpRaw(int gameIndex, int maxTurns, string path)
        {
            _rawPath = path;
            try { return Run(gameIndex, 1, maxTurns, null); }
            finally { _rawPath = null; }
        }

        /// <summary>跑第 from .. from+count-1 局（见 GameCount），返回逐局报告；savePath 非空则写盘。</summary>
        public static string Run(int from, int count, int maxTurns = 60, string savePath = null)
        {
            EnsureThemes();
            int to = Math.Min(GameCount, from + Math.Max(1, count));
            var sb = new StringBuilder();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int g = from; g < to; g++)
            {
                int block = g / MatchupCount;
                int pair = g % MatchupCount;
                var d1 = _themes[pair / 3];
                var d2 = _themes[pair % 3];
                var fixedStrategy = BlockStrategies[block];
                string line = RunOne(g, d1, d2, BlockSeeds[block], fixedStrategy, maxTurns);
                sb.AppendLine(line);
                Debug.Log("[ZeroDrift] " + line);
            }
            sb.Insert(0, $"[ZeroDrift] games {from}..{to - 1} maxTurns={maxTurns} elapsed={watch.ElapsedMilliseconds}ms\n");
            string report = sb.ToString();
            if (!string.IsNullOrEmpty(savePath))
            {
                string dir = System.IO.Path.GetDirectoryName(savePath);
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllText(savePath, report);
            }
            return report;
        }

        private static string RunOne(int index, (string key, List<CardData> deck, string skillCardId) a,
            (string key, List<CardData> deck, string skillCardId) b, int seed, AiStrategy fixedStrategy, int maxTurns)
        {
            var core = GameCore.Instance;
            Entity.ResetRuntimeIdCounterForVerification();
            GameEventBase.ResetEventIdCounterForVerification();
            Network.NetEntityDirectory.Clear();

            _buf.Clear();
            _eventCount = 0;
            EventManager.Instance.AnyPublished += OnAnyPublished;
            DuelResult r;
            _capturing = true;
            try
            {
                r = AiDuelRunner.Run(new DuelConfig
                {
                    Deck1 = a.deck, Deck2 = b.deck,
                    SkillCardId1 = a.skillCardId, SkillCardId2 = b.skillCardId,
                    Strategy1 = fixedStrategy ?? AiStrategy.AutoMatch(a.deck),
                    Strategy2 = fixedStrategy ?? AiStrategy.AutoMatch(b.deck),
                    Seed = seed, MaxTurns = maxTurns,
                    Label1 = a.key, Label2 = b.key,
                });
                DumpFinalState(core);
            }
            finally
            {
                _capturing = false;
                EventManager.Instance.AnyPublished -= OnAnyPublished;
            }

            string winner = r.Winner == null ? "none" : ReferenceEquals(r.Winner, core.Player1) ? "P1" : "P2";
            string hash;
            if (_rawPath != null) System.IO.File.WriteAllText(_rawPath, _buf.ToString());
            using (var sha = SHA256.Create())
            {
                byte[] raw = Encoding.UTF8.GetBytes(_buf.ToString());
                byte[] digest = sha.ComputeHash(raw);
                var hex = new StringBuilder(digest.Length * 2);
                for (int i = 0; i < digest.Length; i++) hex.Append(digest[i].ToString("x2"));
                hash = hex.ToString();
            }
            return $"g{index:D2} {a.key}v{b.key} seed={seed} strat={(fixedStrategy == null ? "auto" : fixedStrategy.Key)} " +
                   $"win={winner} turns={r.TotalTurns} life={r.Life1}/{r.Life2} events={_eventCount} err={r.Errors.Count} sha={hash}";
        }
    }
}

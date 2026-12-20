using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Network;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SynergyUI
{
    /// <summary>
    /// 战场五段式开局编排器（2026-10-19 掷币演出挪战场定案）：
    /// 1 地块就位（等 BattleBoardAssemble 浮起落位）→ 2 角色就位（立柱自板下升起）→
    /// 3 硬币先后手（镜头推近板心+BattleCoinToss）→
    /// 4 战场选卡组（BattleDeckPickStage·双选两轮/教学五连战单轮·后续场沿用已选；木桩局跳过——
    /// 卡组与对手开局前已定，2026-11-20 改序：先选卡组→再定先后手→掷币后直接开战）→ 5 交班段五：
    /// 组装卡组喂 BattleScreen.EngageLocalBattle（StartNewGame/教学装配/AI 先手 kickoff 全在段五）。
    ///
    /// 演出期任意点击=当前段快进（skip 旗标，段四选卡组除外——须真实输入）；相机推拉自持
    /// （快照/还原均为战场定档位姿，不碰 StageDirector 的菜单位姿快照）。纯 C# 类——依赖经 ctor
    /// 注入（BattleTutorialDirector 先例）；全程发生在引擎开局前，无 Core/无事件订阅可撞。
    /// 时序红线：段五前不 StartNewGame（_log.Wire/WireEarly 紧贴 StartNewGame 的既有次序由
    /// EngageLocalBattle 保持）；RefreshFieldWhenBoardReady 随段五起步（45s deadline 不在选卡组期空转）。
    /// </summary>
    public sealed class BattleOpeningDirector
    {
        private readonly Func<bool> _running;
        private readonly BattleFieldView _field;
        private readonly bool _graduation;      // 教学五毕业连战（2026-11-02 改版·2026-11-11 编为教学四·2026-12-13 挪为教学六·2026-12-15 顺延教学五）：段四单轮选我方（后续场沿用）、段五对手=预组序列
        private readonly bool _dummy;          // 木桩测试局（2026-10-23；2026-11-20 改序）：卡组与对手开局前已定（见 _dummyMyDeck/_dummyAiDeck），段四跳过
        private readonly Action<List<CardData>, string, int, List<CardData>, string, int, bool?,
            List<DeckTokenBinding>, List<DeckTokenBinding>> _engage;
        private readonly bool? _fixedPlayerFirst; // 木桩测试固定先后手（null=照常掷币）
        private readonly string _dummyMyDeck;     // 木桩局卡组（2026-11-20 改序：开局前 StartDummyOpeningAsync 弹窗选定；null=随机）
        private readonly string _dummyAiDeck;     // 木桩局对方卡组（同上；null=随机）
        private readonly RectTransform _overlayParent;  // 网络段四面板挂载父（BattleScreen.Root；木桩段四弹窗已随 2026-11-20 改序退役）

        // 联机五段式（2026-10-28 开局流程改版）：段三掷币结果=服务器权威注入（掷币模式照常演出/
        // 固定先后手模式快进直出浮字），段四=NetworkDeckPanel（30s 服务器权威倒计时+各自选卡组），
        // 段五=netEngage(deckName, cardIds, skill, tokenCardIds, tokenBindings) 发 DeckSubmit 握手
        //（UI 关闭后、对局开始前——用户定案时序）。token 两块=P9b 衍生物区/槽绑定（随机预组=null
        //——模板仍在 cardIds 内随组直提）。deckName（2026-11-09 协议 v11）=真实卡组名（随机=null），
        // 随提交上送、终局摘要回显（对局记录 OwnDeckName）。
        private readonly bool _network;
        private readonly bool _netPlayerFirst;       // 服务器先手结果（FirstSeatThisMatch 对 own seat）
        private readonly bool _netCoinAnimation;     // true=掷币模式（演出）；false=固定先后手（快进）
        private readonly Action<string, string[], string, int, string[], List<DeckTokenBinding>> _netEngage;
        private readonly bool _netDeckSubmitted; // S7a：LobbyScreen 已提前提交 DeckSubmit——段四整段跳过

        private BattleDeckPickStage _pickStage;
        private bool _deckPicking;        // 段四输入期（点击归卡堆，不作跳过）
        private bool _skip;               // 演出快进旗标（点击置位，各段动画消费后自复位）
        private bool _disposed;

        /// <summary>网络段四面板（BattleScreen.NetOnRoomState 转发倒计时/manifest 强制收口用）。</summary>
        internal NetworkDeckPanel NetDeckPanel { get; private set; }

        /// <summary>开场在途（BattleScreen.PollFieldPointer 顶部闸——开场期点击不进游戏分支）。</summary>
        public bool Active { get; private set; }

        public BattleOpeningDirector(Func<bool> running, BattleFieldView field, bool graduation,
            Action<List<CardData>, string, int, List<CardData>, string, int, bool?,
                List<DeckTokenBinding>, List<DeckTokenBinding>> engage,
            bool? fixedPlayerFirst = null, bool dummy = false,
            string dummyMyDeck = null, string dummyAiDeck = null,
            RectTransform overlayParent = null,
            bool network = false, bool netPlayerFirst = false, bool netCoinAnimation = true,
            Action<string, string[], string, int, string[], List<DeckTokenBinding>> netEngage = null,
            bool netDeckSubmitted = false)
        {
            _running = running;
            _field = field;
            _graduation = graduation;
            _engage = engage;
            _fixedPlayerFirst = fixedPlayerFirst;
            _dummy = dummy;
            _dummyMyDeck = dummyMyDeck;
            _dummyAiDeck = dummyAiDeck;
            _overlayParent = overlayParent;
            _network = network;
            _netPlayerFirst = netPlayerFirst;
            _netCoinAnimation = netCoinAnimation;
            _netEngage = netEngage;
            _netDeckSubmitted = netDeckSubmitted;
        }

        private bool Dead => _disposed || _field == null || !_running();

        // ======================================== 主流程 ========================================

        public async UniTaskVoid RunAsync()
        {
            Active = true;
            try
            {
                // ---- 段一：地块就位（棋盘浮起≤2s 与日出并行，落位即续） ----
                await WaitBoardAssembledAsync();
                await BeatAsync(0.35f);
                Debug.Log("[BattleOpening] 段一 地块就位完成");

                // ---- 段二：角色就位（2026-11-02 教学三连战改版：boss intro 揭示段退役，恒播） ----
                await PlaceHeroesAsync();
                Debug.Log("[BattleOpening] 段二 角色就位完成");

                // ---- 段三：硬币先后手（固定先后手=跳过掷币——木桩测试选项；镜头推近属掷币演出一并省） ----
                bool playerFirst;
                if (_network)
                {
                    // 联机（2026-10-28）：先手=服务器权威（选卡组相位进入时已定）。掷币模式照常演出
                    //（结果注入）；固定先后手=快进演出直出结果浮字。
                    // S7b 摘要窗（2026-11-10 改版）：双方卡组分布不再掷币段独立展示——常驻摘要窗
                    //（btn-abstract 点开 self/opp-deck-row）归 BattleScreen.Net。
                    playerFirst = await CoinStageForcedAsync(_netPlayerFirst, _netCoinAnimation);
                    Debug.Log("[BattleOpening] 段三（网络）先后手落定 playerFirst=" + playerFirst + "（服务器权威）");
                }
                else if (_fixedPlayerFirst.HasValue)
                {
                    playerFirst = _fixedPlayerFirst.Value;
                    Debug.Log("[BattleOpening] 段三 先后手已固定 playerFirst=" + playerFirst + "（跳过掷币）");
                }
                else
                {
                    playerFirst = await CoinStageAsync();
                    Debug.Log("[BattleOpening] 段三 硬币落定 playerFirst=" + playerFirst);
                }

                // ---- 段四+段五（联机分支）。S7a（2026-11-10）：LobbyScreen 已在相位到达时用大厅
                //      选中卡组提前提交（netDeckSubmitted）——整段跳过（不建 NetDeckPanel、不等待
                //      选卡），掷币（段三）照常，manifest 抵达即校验、硬币结束等首快照。
                //      未提前提交（兜底路径）= 旧流：选卡组面板 → 确认发 DeckSubmit 握手。----
                if (_network)
                {
                    if (_netDeckSubmitted)
                    {
                        Debug.Log("[BattleOpening] 段四+段五（网络·S7a）：卡组已提前提交——跳过选卡段，等 manifest/首快照");
                        return;
                    }
                    await NetworkDeckPickAsync();
                    return; // 段五=握手提交（netEngage 内），对局开始=manifest→首快照（BattleScreen 收口）
                }

                // ---- 段四：战场选卡组 ----
                var (myName, aiName) = await DeckPickStageAsync();
                if (Dead) return;

                // ---- 段五交班：组装卡组（旧 PreMatchScreen.OnStart 门槛口径平移）→ Engage ----
                // 教学五毕业连战（2026-11-02 改版·2026-11-11 编为教学四·2026-12-13 挪为教学六·2026-12-15 顺延教学五）：对手=连战当前场预组
                //（GraduationGauntlet.OpponentName 按胜场索引：红·快攻→蓝·控制→绿·慢速）。
                var aiDeckName = _graduation ? GraduationGauntlet.OpponentName : aiName;
                var myDeck = BuildDeckOf(myName, "我方");
                var aiDeck = BuildDeckOf(aiDeckName, "对方");
                var mySkill = myDeck != null ? SkillOf(myName) : null;
                var aiSkill = aiDeck != null ? SkillOf(aiDeckName) : null;
                int mySkillEffect = myDeck != null ? SkillEffectIndexOf(myName) : 0;
                int aiSkillEffect = aiDeck != null ? SkillEffectIndexOf(aiDeckName) : 0;
                // P9b 衍生物槽绑定随组交班（随机/预组=固定绑定 → null）
                var myTokens = myDeck != null ? TokenBindingsOf(myName) : null;
                var aiTokens = aiDeck != null ? TokenBindingsOf(aiDeckName) : null;
                Debug.Log($"[BattleOpening] 段五 交班开战：我方={myName ?? "随机"}({myDeck?.Count ?? 0}张) "
                    + $"对方={aiDeckName ?? "随机"}({aiDeck?.Count ?? 0}张) playerFirst={playerFirst}"
                    + (_graduation
                        ? $"（连战第 {GraduationGauntlet.Wins + 1} 场·已胜 {GraduationGauntlet.Wins}）"
                        : ""));
                _engage(myDeck, mySkill, mySkillEffect, aiDeck, aiSkill, aiSkillEffect, playerFirst, myTokens, aiTokens);
            }
            catch (Exception ex)
            {
                Debug.LogError("[BattleOpening] 开场流程异常：" + ex);
            }
            finally
            {
                Active = false;
            }
        }

        // ======================================== 段实现 ========================================

        /// <summary>段一：棋盘装台+浮起落位（装台缺件=静态盘直过——不阻塞开场）；附 4s 保险 deadline。</summary>
        private async UniTask WaitBoardAssembledAsync()
        {
            float deadline = Time.realtimeSinceStartup + 4f;
            while (!Dead && Time.realtimeSinceStartup < deadline)
            {
                if (BattleBoardGrid.Ready && !BattleBoardAssemble.Running) break;
                await UniTask.Yield();
            }
        }

        /// <summary>段二：立柱自板下 +1.6 升入定位（easeOutCubic，P1→P2 顺次小间隔）。
        /// 预置柱由 BattleFieldView.PlaceOpeningHero 建（规格同 ReconcileHero，段五首次对账按名收养）。</summary>
        private async UniTask PlaceHeroesAsync()
        {
            for (int owner = 0; owner <= 1; owner++)
            {
                var pillar = _field.PlaceOpeningHero(owner);
                if (pillar == null) continue;
                var target = pillar.position;
                var from = target - Vector3.up * 1.6f;
                pillar.position = from;
                _skip = false;
                float t0 = Time.realtimeSinceStartup;
                const float dur = 0.55f;
                while (!Dead && Time.realtimeSinceStartup - t0 < dur)
                {
                    if (_skip) break;
                    float k = (Time.realtimeSinceStartup - t0) / dur;
                    float e = 1f - (1f - k) * (1f - k) * (1f - k);
                    pillar.position = Vector3.Lerp(from, target, e);
                    await UniTask.Yield();
                }
                if (pillar != null) pillar.position = target; // 终态钉死（跳过/自然到位同口）
                await BeatAsync(0.18f);
            }
        }

        /// <summary>段三：BattleCoinToss 掷币（结果即 startingPlayer）。2026-10-23 13:00 v3：
        /// 推近板心与还原机位两段 Tween 整删——机位全程保持定档 (7,8,-2)/(60,0,0)。
        /// 2026-10-26：落点改连锁速度格（hud-tile-chain-speed 正上方）；2026-12-14 对称重排把连锁速度格
        /// 由正中 tile-3-3 对调到 tile-4-3，但用户定案硬币仍落正中格 → 改读 BattleHudRow.CenterTile（tile-3-3），
        /// 不再跟随 ChainSpeedTile。中线行未装台回落板心。</summary>
        private async UniTask<bool> CoinStageAsync()
        {
            var tile = BattleHudRow.CenterTile;
            var rest = tile != null ? tile.position : BoardCenterWorld();
            var playerFirst = await BattleCoinToss.PlayAsync(rest, () => _skip);
            return playerFirst;
        }

        /// <summary>段三（网络）：服务器权威结果注入掷币演出；animate=false（固定先后手）=快进直出浮字。</summary>
        private async UniTask<bool> CoinStageForcedAsync(bool playerFirst, bool animate)
        {
            var tile = BattleHudRow.CenterTile;
            var rest = tile != null ? tile.position : BoardCenterWorld();
            return await BattleCoinToss.PlayAsync(rest, animate ? (Func<bool>)(() => _skip) : () => true, playerFirst);
        }

        /// <summary>段四+段五（网络，2026-10-28）：NetworkDeckPanel 各自选卡组（30s 服务器权威倒计时）
        /// → 确认即关 UI、发 DeckSubmit 握手（卡组数据交换在对局开始前完成——用户定案时序）。
        /// S7a 后仅兜底路径可达（提前提交失败/异常局）；服务器超时代提/握手已完成（manifest
        /// 强制收口）=不发本地提交，直接等 manifest 开战。</summary>
        private async UniTask NetworkDeckPickAsync()
        {
            NetDeckPanel = new NetworkDeckPanel(_overlayParent);
            _deckPicking = true; // 点击不作快进（面板为 uGUI，指针闸同时屏蔽棋盘误触）
            var pick = await NetDeckPanel.WaitAsync(() => Dead);
            _deckPicking = false;
            var panel = NetDeckPanel;
            NetDeckPanel = null;
            panel?.Dispose();
            if (Dead || pick == null || pick.ServerClosed) return; // 服务器已代提——不再重复提交

            string[] cardIds;
            string skill;
            int skillEffectIndex = 0;
            string[] tokenIds = null;                  // P9b 衍生物区（随机预组=null——模板仍在 cardIds 内）
            List<DeckTokenBinding> tokenBindings = null; // P9b 槽绑定（预组固定绑定=null）
            if (pick.DeckName == null)
            {
                cardIds = NetPresetDecks.RandomPreset(out skill, out skillEffectIndex);
                if (cardIds == null)
                {
                    Debug.LogError("[BattleOpening]（网络）随机预组不可读——等待服务器超时代提");
                    return;
                }
            }
            else
            {
                var data = DeckCatalog.Load(pick.DeckName);
                if (data?.cardIds == null || data.cardIds.Count == 0)
                {
                    Debug.LogError($"[BattleOpening]（网络）卡组 {pick.DeckName} 缺失——等待服务器超时代提");
                    return;
                }
                cardIds = data.cardIds.ToArray();
                skill = data.skillCardId;
                skillEffectIndex = data.skillEffectIndex;
                if (data.tokenCardIds != null && data.tokenCardIds.Count > 0)
                    tokenIds = data.tokenCardIds.ToArray();
                if (data.tokenBindings != null && data.tokenBindings.Count > 0)
                    tokenBindings = data.tokenBindings;
            }
            Debug.Log($"[BattleOpening] 段五（网络）确认卡组「{pick.DeckName ?? "随机预组"}」（{cardIds.Length}张）——提交握手");
            _netEngage?.Invoke(pick.DeckName, cardIds, skill, skillEffectIndex, tokenIds, tokenBindings);
        }

        /// <summary>段四：候选卡组建堆 → 双选两轮/教学五连战单轮；返回卡组名（null=随机）。
        /// 连战后续场次（2026-11-02 改版）：GraduationGauntlet.Picked=沿用已选卡组跳过重选
        ///（MyDeckName=null=首轮选了随机，同样沿用）。
        /// 木桩局（2026-10-23 弹窗选卡；2026-11-20 改序提前）不走 3D 卡堆也不在本段弹窗——卡组与
        /// 对手难度已在开局前由 BattleScreen.StartDummyOpeningAsync 第一步弹窗选定（DummyDeckPanel），
        /// 本段直接返回已选名（null=随机），掷币落定即段五交班。</summary>
        private async UniTask<(string myName, string aiName)> DeckPickStageAsync()
        {
            if (_graduation && GraduationGauntlet.Picked)
            {
                Debug.Log($"[BattleOpening] 段四（连战第 {GraduationGauntlet.Wins + 1} 场）沿用卡组 "
                    + $"{GraduationGauntlet.MyDeckName ?? "随机"}——对手={GraduationGauntlet.OpponentName}");
                return (GraduationGauntlet.MyDeckName, null); // 对手名段五按预组序列自取（不消费本返回值）
            }
            if (_dummy)
            {
                // 木桩局（2026-11-20 改序）：卡组与对手难度开局前已定（StartDummyOpeningAsync 第一步
                // 弹窗，难度同步写 BattleEntry.DummyDifficulty）——段四跳过，掷币落定即段五交班开战。
                Debug.Log($"[BattleOpening] 段四（木桩·卡组已提前选定）我方={_dummyMyDeck ?? "随机"} "
                    + $"对方={_dummyAiDeck ?? "随机"}——跳过选卡段，先后手落定直接开战");
                return (_dummyMyDeck, _dummyAiDeck);
            }

            // 普通局：3D 卡堆双选（2026-10-22 三套主题卡组迁教学：候选=玩家存档+只读预组合并口。
            // 预组带「·预组」后缀仅作展示，deckName 仍是原卡组名（BuildDeckOf 经 DeckCatalog 回落教学目录）。
            // 预组恒入候选（同日修正）：预组在 LoadAll 里固定追加在玩家档之后，整列 Take(5) 会把它们
            // 挤出——改为玩家档限量（5−预组数）、预组全保。
            var all = DeckCatalog.LoadAll()
                .Where(d => d != null && !string.IsNullOrEmpty(d.name))
                .ToList();
            var presets = all.Where(d => DeckCatalog.IsPreset(d.name)).ToList();
            var players = all.Where(d => !DeckCatalog.IsPreset(d.name))
                .Take(Math.Max(0, 5 - presets.Count))
                .ToList();
            var decks = players.Concat(presets)
                .Select(d => new BattleDeckPickStage.Entry(DeckCatalog.DisplayNameOf(d), d.name))
                .ToList();
            decks.Add(new BattleDeckPickStage.Entry("随机卡组", null)); // 末位兜底堆（恒在）

            _pickStage = new BattleDeckPickStage(_graduation, decks);
            _pickStage.Mount();
            _deckPicking = true;
            var picked = await _pickStage.PickAsync(() => Dead);
            _deckPicking = false;
            if (!Dead) _pickStage.Dispose(); // 拆堆收尾（飞堆已在 PickAsync 内演完）
            if (_graduation && !Dead) GraduationGauntlet.OnDeckPicked(picked.myName); // 连战首场选完记档（后续场沿用）
            return picked;
        }

        // ======================================== 指针（PollFieldPointer 开场闸转发） ========================================

        /// <summary>开场期指针：deckpick- 命中转发卡堆选择；其余点击=当前演出段快进（段四输入期除外）。</summary>
        public void PollPointer()
        {
            if (!Active) return;
            var cam = BattleStageDirector.WorldCam;
            if (cam == null) return;
            var aim = BattlePointer.ConfirmPressed ? BattlePointer.ConfirmPoint : BattlePointer.AimPoint;
            string hitName = Physics.Raycast(cam.ScreenPointToRay(aim), out var hit, 300f)
                ? hit.collider.gameObject.name : "";
            if (_deckPicking)
            {
                _pickStage?.HandlePointer(hitName, BattlePointer.ConfirmPressed);
                return;
            }
            if (BattlePointer.ConfirmPressed) _skip = true;
        }

        // ======================================== 生命周期 ========================================

        /// <summary>退屏兜底（BattleScreen.OnExit）：停流程、拆卡堆。（相机=场景控制——
        /// 2026-10-23 v4 定案，推镜还原链已随 v3 掷币改版退役，此处不再碰相机。）</summary>
        public void Dispose()
        {
            _disposed = true;
            Active = false;
            _pickStage?.Dispose();
            _pickStage = null;
            NetDeckPanel?.Dispose(); // 网络段四面板兜底拆（正常路径 NetworkDeckPickAsync 已自拆）
            NetDeckPanel = null;
        }

        // ======================================== 内部 ========================================

        private static Vector3 BoardCenterWorld()
            => BattleBoardGrid.Root != null
                ? BattleBoardGrid.Root.TransformPoint(BattleBoardGrid.LocalBounds().center)
                : Vector3.zero;

        /// <summary>卡组名→开局卡组（旧 PreMatchScreen.OnStart 口径平移：BuildDeck 断链容忍，
        /// 张数≥起手才用，不足回落随机=null；skill 随卡组标记，卡组弃用则同弃）。
        /// P9b：组卡走 DeckTokenSupport.BuildCardList——衍生物区模板随组入局（落额外区）。</summary>
        private static List<CardData> BuildDeckOf(string deckName, string side)
        {
            if (deckName == null) return null;
            var data = DeckCatalog.Load(deckName); // 玩家存档 / 只读预组（2026-10-22 统一口）
            if (data?.cardIds == null) return null;
            var built = DeckTokenSupport.BuildCardList(data);
            if (built != null && built.Count >= GameCore.OpeningHandSize) return built;
            TideLog.Warn($"[BattleOpening] {side}卡组 {deckName} 缺卡/张数不足（{built?.Count ?? 0}）——回落随机");
            return null;
        }

        private static string SkillOf(string deckName)
        {
            var data = deckName != null ? DeckCatalog.Load(deckName) : null;
            return data?.skillCardId;
        }

        private static int SkillEffectIndexOf(string deckName)
            => (deckName != null ? DeckCatalog.Load(deckName) : null)?.skillEffectIndex ?? 0;

        /// <summary>卡组名→衍生物槽绑定（P9b）：无绑定条目返回 null（固定绑定/预组/随机）。</summary>
        private static List<DeckTokenBinding> TokenBindingsOf(string deckName)
        {
            var data = deckName != null ? DeckCatalog.Load(deckName) : null;
            return data?.tokenBindings != null && data.tokenBindings.Count > 0
                ? data.tokenBindings
                : null;
        }

        /// <summary>节拍停顿（skip 点击即缩短至收）。</summary>
        private async UniTask BeatAsync(float seconds)
        {
            float t0 = Time.realtimeSinceStartup;
            _skip = false;
            while (!Dead && Time.realtimeSinceStartup - t0 < seconds)
            {
                if (_skip) return;
                await UniTask.Yield();
            }
        }
    }

    /// <summary>
    /// 木桩测试选项面板（2026-10-22；2026-10-23 预制体化）：预制体 Assets/Art/Prefab/dummy-options
    ///（用户从初版代码面板提取）——结构=全屏遮罩+居中盒（lbl-title/lbl-hint+先后手/卡组洗牌/元素池
    /// 三行循环选钮+btn-start/btn-back）。版式（锚点/字号/字重）以预制体为正本（2026-10-24 用户
    /// 手调定案，代码不再改写）；运行时只写文案内容与按钮接线（文案以代码为唯一正本）。
    /// 循环选钮=点击换档（LobbyScreen 选卡组钮先例）。
    /// ShowAsync 返回 Options：null=取消/返回主菜单（dead 拆屏同判）。
    /// </summary>
    public sealed class DummyOptionsPanel
    {
        /// <summary>面板结果：PlayerFirst=null=掷硬币；Shuffle=false=锁牌库序；FullPool=true=充满预设。
        /// 须为引用类型（2026-10-24 真机实录）：UniTask 泛型参=热更 struct 时，async 状态机的
        /// AsyncUniTaskMethodBuilder 属「AOT 泛型×热更值类型」组合——AOT 侧编不出也锚不住
        /// （锚点程序集看不见热更类型），真机首个 await 前即 MissingMethodException（木桩面板
        /// 弹不出即此）。引用类型走已锚的 UniTask&lt;object&gt; 共享形态（HotUpdateLoader 静态构造）。
        /// 热更域 UniTask 泛型返回一律照此，勿再用热更 struct。</summary>
        public sealed class Options
        {
            public readonly bool? PlayerFirst;
            public readonly bool Shuffle;
            public readonly bool FullPool;
            /// <summary>随机种子钉子（2026-11-11 日志复现链）：0=每局新抽；钉值=复现局。</summary>
            public readonly int Seed;
            public Options(bool? playerFirst, bool shuffle, bool fullPool, int seed)
            {
                PlayerFirst = playerFirst;
                Shuffle = shuffle;
                FullPool = fullPool;
                Seed = seed;
            }
        }

        private static readonly string[] OrderLabels = { "掷硬币决定", "我方先手（固定）", "对方先手（固定）" };
        private static readonly string[] ShuffleLabels = { "洗牌", "不洗牌（卡组文件序）" };
        private static readonly string[] PoolLabels = { "常规开局", "充满40个四色地" };
        private const string HintText = "双方卡组与对手难度已在上一步选定；本页确定先后手与开局选项——掷硬币后直接开战。";

        private RectTransform _root;
        private Options _result;
        private bool _cancelled;
        private readonly int[] _idx = new int[3]; // 0=先后手 1=洗牌 2=元素池（数组槽位可被闭包安全捕获）

        /// <summary>弹面板并等结果（dead=已死该退出判定；返回 null=取消/拆屏——调用方退回主菜单）。
        /// 2026-10-22 根因注记：dead 语义与 BattleOpeningDirector._running（内部取反）相反，
        /// 调用方必须传「!运行中」——传反=面板当帧判死退出（木桩进不去的根因，已修）。</summary>
        public static async UniTask<Options> ShowAsync(Func<bool> dead, RectTransform parent)
        {
            var panel = new DummyOptionsPanel(parent);
            try
            {
                while (!dead() && panel._result == null && !panel._cancelled)
                    await UniTask.Yield();
                return panel._result;
            }
            finally
            {
                panel.Dispose();
            }
        }

        private DummyOptionsPanel(RectTransform parent)
        {
            var prefab = Tide.HotUpdate.HotUpdateAssets.Load<GameObject>(
                "dummy-options", UiKit.PrefabPath("dummy-options")); // 屏预制体同口（Yoo 地址+编辑器兜底）
            if (prefab == null)
            {
                Debug.LogError("[木桩] dummy-options 预制体缺失（Assets/Art/Prefab/dummy-options.prefab）——面板弹不出，退回主菜单");
                _cancelled = true; // ShowAsync 立即以取消收场（调用方 Back），不悬死
                return;
            }
            var inst = UnityEngine.Object.Instantiate(prefab, parent, false);
            inst.name = "dummy-options";
            _root = (RectTransform)inst.transform;
            _root.SetAsLastSibling();

            // 文案正本在代码：标题/提示/三行题栏逐名回写（循环钮文案由 Refresh 统一）；
            // 字号/字重=预制体手调值，代码不碰（2026-10-24 版式定案）
            SetText("lbl-title", "木桩测试设置");
            SetText("lbl-hint", HintText);
            SetText("lbl-row-order", "先后手");
            SetText("lbl-row-shuffle", "卡组洗牌");
            SetText("lbl-row-pool", "元素池");
            SetText("btn-start", "开始");
            SetText("btn-back", "返回主菜单");

            WireCycle("btn-row-order", 0);
            WireCycle("btn-row-shuffle", 1);
            WireCycle("btn-row-pool", 2);
            var start = ButtonOf("btn-start");
            if (start != null)
            {
                start.onClick.RemoveAllListeners();
                start.onClick.AddListener(() =>
                {
                    Debug.Log("[UI点击] btn-start");
                    _result = new Options(
                        _idx[0] == 0 ? (bool?)null : _idx[0] == 1, _idx[1] == 0, _idx[2] == 1,
                        SeedFieldValue()); // 随机种子钉子（input-seed；空/非法=0=每局新抽）
                });
            }
            var back = ButtonOf("btn-back");
            if (back != null)
            {
                back.onClick.RemoveAllListeners();
                back.onClick.AddListener(() => { Debug.Log("[UI点击] btn-back"); _cancelled = true; });
            }
            Refresh();
        }

        /// <summary>随机种子输入读取（2026-11-11）：input-seed 烘焙整数输入（未烘焙=恒 0=每局新抽）；
        /// 空/非法（负数/非整数）按 0 收口，不阻塞确认。</summary>
        private int SeedFieldValue()
        {
            var node = _root != null ? UiKit.FindDeep(_root, "input-seed") : null;
            var field = node != null ? node.GetComponent<TMPro.TMP_InputField>() : null;
            if (field == null) return 0;
            var t = (field.text ?? "").Trim();
            if (t.Length == 0) return 0;
            return int.TryParse(t, out int v) && v > 0 ? v : 0;
        }

        /// <summary>循环选钮接线（点击换档+刷新文案；重入先清旧监听）。</summary>
        private void WireCycle(string btnName, int slot)
        {
            var btn = ButtonOf(btnName);
            if (btn == null) return;
            btn.onClick.RemoveAllListeners();
            btn.onClick.AddListener(() =>
            {
                Debug.Log("[UI点击] " + btnName);
                _idx[slot] = (_idx[slot] + 1) % CycleCount(slot);
                Refresh();
            });
        }

        private int CycleCount(int slot)
            => slot == 0 ? OrderLabels.Length : slot == 1 ? ShuffleLabels.Length : PoolLabels.Length;

        /// <summary>循环钮文案刷新（三行钮逐名深找回写）。</summary>
        private void Refresh()
        {
            SetText("btn-row-order", OrderLabels[_idx[0]]);
            SetText("btn-row-shuffle", ShuffleLabels[_idx[1]]);
            SetText("btn-row-pool", PoolLabels[_idx[2]]);
        }

        private UnityEngine.UI.Button ButtonOf(string name)
        {
            var node = _root != null ? UiKit.FindDeep(_root, name) : null;
            return node != null ? node.GetComponentInChildren<UnityEngine.UI.Button>(true) : null;
        }

        /// <summary>按名深找 TMP 回写文案（字号/字重=预制体值，代码只写内容）。</summary>
        private void SetText(string name, string text)
        {
            var node = _root != null ? UiKit.FindDeep(_root, name) : null;
            var t = node != null ? node.GetComponentInChildren<TMPro.TMP_Text>(true) : null;
            if (t == null)
            {
                Debug.LogWarning("[木桩] 预制体缺文本节点：" + name);
                return;
            }
            t.text = text;
        }

        public void Dispose()
        {
            if (_root != null)
            {
                UnityEngine.Object.Destroy(_root.gameObject);
                _root = null;
            }
        }
    }

    /// <summary>
    /// 木桩测试·选卡组弹窗（2026-10-23 替 3D 卡堆；2026-10-24 预制体化+下拉改版）：预制体
    /// Assets/Art/Prefab/dummy-deck（用户手调，版式/下拉模板以预制体为正本，代码只绑文案与事件）——
    /// row-my/row-ai 各一 TMP_Dropdown（卡组会很多，循环钮退役、下拉可滚，全量列出不封顶）、
    /// row-diff 循环钮（难度三档）、btn-start/btn-back。对方卡组选项随难度分化（2026-10-24 定案）：
    /// 木桩/脚本=仅三套主题预组；AI=玩家牌库+预组皆可选（换列表同名保值）。
    /// 2026-11-20 改序：弹窗迁到开局首位（先定卡组与对手→再定先后手→掷币后直接开战）——调用方=
    /// BattleScreen.StartDummyOpeningAsync（原掷币后段四弹出退役）；确认=进入先后手选项面板而非
    /// 直接开战；返回主菜单=Cancelled（调用方退屏）。
    /// </summary>
    public sealed class DummyDeckPanel
    {
        /// <summary>弹窗结果（引用类型=刻意，AOT 约束同 DummyOptionsPanel.Options·2026-10-24）：
        /// 卡组名（DeckCatalog 原名，段五 BuildDeckOf 消费）+难度档（BattleEntry 口径）。</summary>
        public sealed class Pick
        {
            public readonly string MyDeckName;
            public readonly string AiDeckName;
            public readonly int Difficulty;   // 0=木桩 1=脚本 2=AI
            public readonly bool Cancelled;
            public Pick(string my, string ai, int difficulty, bool cancelled)
            {
                MyDeckName = my;
                AiDeckName = ai;
                Difficulty = difficulty;
                Cancelled = cancelled;
            }
        }

        // 2026-11-15 用户定案：0=全让过木桩（PassiveDummyAi）·1=脚本（AutoMatch 预组打法）·2=AI（训练后 NeuralAiDriver）
        public static readonly string[] DifficultyLabels = { "木桩（全让过）", "脚本（预组打法）", "AI（训练后）" };

        private RectTransform _root;
        private Pick _result;
        private bool _cancelled;
        private readonly List<string> _openNames = new List<string>();  // 玩家牌库+预组（我方与 AI 档对方共用）
        private readonly List<string> _openLabels = new List<string>();
        private readonly List<string> _presetNames = new List<string>(); // 仅三套预组（木桩/脚本档对方）
        private readonly List<string> _presetLabels = new List<string>();
        private TMPro.TMP_Dropdown _drpMy; // row-my 下拉
        private TMPro.TMP_Dropdown _drpAi; // row-ai 下拉（选项随难度分化）
        private int _diff;                 // 难度档（0=木桩 1=脚本 2=AI）

        /// <summary>弹窗并等结果（dead=已死该退出；Cancelled=true=返回主菜单）。
        /// 30s 倒计时已随 2026-11-20 改序退役：原语义=超时以当前对方卡组+随机我方卡组直接开战，
        /// 弹窗迁到开局首位后其后还有先后手选项面板，「超时开战」不再成立，故不做超时强制选择。</summary>
        public static async UniTask<Pick> ShowAsync(Func<bool> dead, RectTransform parent)
        {
            var panel = new DummyDeckPanel(parent);
            try
            {
                while (!dead() && panel._result == null && !panel._cancelled)
                    await UniTask.Yield();
                return panel._result ?? new Pick(null, null, 0, true); // dead/取消=取消口径
            }
            finally
            {
                panel.Dispose();
            }
        }

        private DummyDeckPanel(RectTransform parent)
        {
            // 候选：玩家牌库（存档卡组，全量不封顶——下拉可滚）与三套主题预组。
            var all = DeckCatalog.LoadAll()
                .Where(d => d != null && !string.IsNullOrEmpty(d.name))
                .ToList();
            var presets = all.Where(d => DeckCatalog.IsPreset(d.name)).ToList();
            var players = all.Where(d => !DeckCatalog.IsPreset(d.name)).ToList();
            foreach (var d in players.Concat(presets))
            {
                _openNames.Add(d.name);
                _openLabels.Add(DeckCatalog.DisplayNameOf(d));
            }
            foreach (var d in presets)
            {
                _presetNames.Add(d.name);
                _presetLabels.Add(DeckCatalog.DisplayNameOf(d));
            }
            if (_presetNames.Count == 0)
            {
                Debug.LogError("[木桩] 三套主题预组缺失（TutorialData）——选卡窗弹不出，退回主菜单");
                _cancelled = true;
                return;
            }

            var prefab = Tide.HotUpdate.HotUpdateAssets.Load<GameObject>(
                "dummy-deck", UiKit.PrefabPath("dummy-deck")); // 屏预制体同口（Yoo 地址+编辑器兜底）
            if (prefab == null)
            {
                Debug.LogError("[木桩] dummy-deck 预制体缺失（Assets/Art/Prefab/dummy-deck.prefab）——选卡窗弹不出，退回主菜单");
                _cancelled = true;
                return;
            }
            var inst = UnityEngine.Object.Instantiate(prefab, parent, false);
            inst.name = "dummy-deck";
            _root = (RectTransform)inst.transform;
            _root.SetAsLastSibling();

            // 文案正本在代码；版式（锚点/字号/下拉模板/模态遮罩）=预制体手调值，代码不碰
            SetText("lbl-title", "木桩测试 · 选卡组");
            SetText("lbl-hint", "对手难度：木桩=全让过；脚本=按所选预组的主题打法出牌（行为随驱动自身）；AI=正式对手。"
                + "木桩/脚本对方限三套预组；AI 对方可选任意牌库。");
            SetText("lbl-row-my", "我方卡组");
            SetText("lbl-row-ai", "对方卡组");
            SetText("lbl-row-diff", "对手难度");
            SetText("btn-start", "确认"); // 2026-11-20 改序：确认后进先后手选项面板（非直接开战，「开战」文案退役）
            SetText("btn-back", "返回主菜单");
            SetText("btn-row-diff", DifficultyLabels[_diff]);

            _drpMy = DropdownOf("row-my");
            if (_drpMy != null)
            {
                _drpMy.ClearOptions();
                _drpMy.AddOptions(_openLabels);
                _drpMy.SetValueWithoutNotify(0);
                _drpMy.onValueChanged.RemoveAllListeners();
                _drpMy.onValueChanged.AddListener(_ => Debug.Log("[UI点击] drp-my=" + _drpMy.value));
            }
            else Debug.LogWarning("[木桩] 预制体缺下拉节点：row-my");

            _drpAi = DropdownOf("row-ai");
            if (_drpAi == null) Debug.LogWarning("[木桩] 预制体缺下拉节点：row-ai");
            else
            {
                _drpAi.onValueChanged.RemoveAllListeners();
                _drpAi.onValueChanged.AddListener(_ => Debug.Log("[UI点击] drp-ai=" + _drpAi.value));
            }
            RebuildAiOptions(null);

            var diff = ButtonOf("btn-row-diff");
            if (diff != null)
            {
                diff.onClick.RemoveAllListeners();
                diff.onClick.AddListener(() =>
                {
                    Debug.Log("[UI点击] btn-row-diff");
                    string keep = AiSelectionName(); // 旧列表选中名（换列表同名保值）
                    _diff = (_diff + 1) % DifficultyLabels.Length;
                    SetText("btn-row-diff", DifficultyLabels[_diff]);
                    RebuildAiOptions(keep);
                });
            }

            var fight = ButtonOf("btn-start");
            if (fight != null)
            {
                fight.onClick.RemoveAllListeners();
                fight.onClick.AddListener(() =>
                {
                    Debug.Log("[UI点击] btn-start");
                    var aiNames = CurrentAiNames();
                    _result = new Pick(
                        _drpMy != null && _drpMy.value >= 0 && _drpMy.value < _openNames.Count
                            ? _openNames[_drpMy.value] : null,
                        aiNames[_drpAi != null ? Mathf.Clamp(_drpAi.value, 0, aiNames.Count - 1) : 0],
                        _diff, false);
                });
            }

            var back = ButtonOf("btn-back");
            if (back != null)
            {
                back.onClick.RemoveAllListeners();
                back.onClick.AddListener(() => { Debug.Log("[UI点击] btn-back"); _cancelled = true; });
            }
        }

        /// <summary>对方卡组候选随难度分化：木桩/脚本=仅三套预组；AI=玩家牌库+预组（2026-10-24 定案）。</summary>
        private List<string> CurrentAiNames() => _diff == 2 ? _openNames : _presetNames;

        private List<string> CurrentAiLabels() => _diff == 2 ? _openLabels : _presetLabels;

        /// <summary>重建对方下拉选项；keepName 在新列表中同名保值、否则回 0。</summary>
        private void RebuildAiOptions(string keepName)
        {
            if (_drpAi == null) return;
            _drpAi.ClearOptions();
            _drpAi.AddOptions(CurrentAiLabels());
            int idx = keepName != null ? CurrentAiNames().IndexOf(keepName) : -1;
            _drpAi.SetValueWithoutNotify(idx >= 0 ? idx : 0);
        }

        private string AiSelectionName()
            => _drpAi != null && _drpAi.value >= 0 && _drpAi.value < CurrentAiNames().Count
                ? CurrentAiNames()[_drpAi.value] : null;

        private UnityEngine.UI.Button ButtonOf(string name)
        {
            var node = _root != null ? UiKit.FindDeep(_root, name) : null;
            return node != null ? node.GetComponentInChildren<UnityEngine.UI.Button>(true) : null;
        }

        /// <summary>行节点下深找下拉（row-my/row-ai 的 Dropdown 同名，按行找）。</summary>
        private TMPro.TMP_Dropdown DropdownOf(string rowName)
        {
            var row = _root != null ? UiKit.FindDeep(_root, rowName) : null;
            return row != null ? row.GetComponentInChildren<TMPro.TMP_Dropdown>(true) : null;
        }

        /// <summary>按名深找 TMP 回写文案（字号/字重=预制体值，代码只写内容）。</summary>
        private void SetText(string name, string text)
        {
            var node = _root != null ? UiKit.FindDeep(_root, name) : null;
            var t = node != null ? node.GetComponentInChildren<TMPro.TMP_Text>(true) : null;
            if (t == null)
            {
                Debug.LogWarning("[木桩] 预制体缺文本节点：" + name);
                return;
            }
            t.text = text;
        }

        public void Dispose()
        {
            if (_root != null)
            {
                UnityEngine.Object.Destroy(_root.gameObject);
                _root = null;
            }
        }
    }

    /// <summary>
    /// 联机选卡组面板（2026-10-28 开局流程改版·五段式段四网络版）：预制体
    /// Assets/Art/Prefab/net-deck-panel.prefab（2026-12-13 预制体化——原为 UiKit 纯代码构建「美术换皮后置」；
    /// 同日用户定案常驻界面件一律烘进预制体）。界面正本在预制体：模态遮罩 / 面板盒 / 标题 / 倒计时 / 提示 /
    /// 选卡行 / 确认钮，主布局=固定锚点坐标（无布局组，可在编辑器里排版）；代码只按名绑定与填数，文案正本仍在代码。
    /// 预制体不引用热更脚本——点击音 UiClickSfx 由本类运行时挂。
    /// 30s 倒计时=服务器权威（RoomState.DeckPickSecondsLeft 整秒推送校准 + 本地每秒走字平滑显示）
    /// + 卡组循环选（随机预组/玩家档/预组）+「确认出战」。超时未确认=服务器替落随机预组
    /// （manifest 到达强制收口，客户端不再发本地提交——Pick.ServerClosed 口径）。
    /// Pick 为引用类型（AOT 约束同 DummyDeckPanel.Pick·2026-10-24 定案：热更 struct 泛型 UniTask 禁用）。
    /// </summary>
    public sealed class NetworkDeckPanel
    {
        public sealed class Pick
        {
            public readonly string DeckName;     // null=随机预组
            public readonly bool ServerClosed;   // 服务器已代提/握手已完成——不再发本地 DeckSubmit
            public Pick(string deckName, bool serverClosed)
            {
                DeckName = deckName;
                ServerClosed = serverClosed;
            }
        }

        private RectTransform _root;
        private TMPro.TMP_Text _countText;
        private TMPro.TMP_Text _pickLabel;
        private readonly List<string> _deckNames = new List<string>(); // 玩家档+预组（DeckCatalog 原名）
        private readonly List<string> _deckLabels = new List<string>();
        private int _idx = -1;                // -1=随机预组（循环头位）；0..N-1=卡组
        private Pick _result;
        private int _serverSeconds = -1;      // 服务器权威剩秒（-1=未收到，本地 30 起跳）
        private float _localSeconds = 30f;

        public NetworkDeckPanel(RectTransform parent)
        {
            // 界面取自预制体（2026-12-13）：缺预制体=面板弹不出——按「服务器已代提」口径收场
            //（WaitAsync 立即返回 ServerClosed，不发本地提交），等服务器超时代提，不悬死。
            var prefab = Tide.HotUpdate.HotUpdateAssets.Load<GameObject>(
                "net-deck-panel", UiKit.PrefabPath("net-deck-panel")); // 屏预制体同口（Yoo 地址+编辑器兜底）
            if (prefab == null)
            {
                Debug.LogError("[BattleOpening] net-deck-panel 预制体缺失（Assets/Art/Prefab/net-deck-panel.prefab）"
                    + "——联机选卡面板弹不出，等待服务器超时代提");
                _result = new Pick(null, true);
                return;
            }
            var inst = UnityEngine.Object.Instantiate(prefab, parent, false);
            inst.name = "net-deck-panel";
            _root = (RectTransform)inst.transform;
            _root.SetAsLastSibling(); // 全屏弹层置顶（同 UiKit.Overlay 口径）

            // 文案正本在代码；版式（锚点/字号/字重/配色）=预制体值，代码不碰
            SetText("lbl-title", "选卡组出战");
            _countText = TextOf("lbl-count");
            if (_countText != null) _countText.text = "30s";
            SetText("lbl-hint", "倒计时结束未确认将随机出战一套预组。确认后等待对手与开局。");
            SetText("lbl-pick-title", "我的卡组：");

            LoadDeckCandidates();
            RefreshPickLabel();

            var pickBtn = ButtonOf("btn-pick");
            _pickLabel = pickBtn != null ? pickBtn.GetComponentInChildren<TMPro.TMP_Text>(true) : null;
            if (pickBtn != null)
            {
                UiClickSfx.Attach(pickBtn); // 预制体不引用热更脚本：点击音运行时挂（原 UiKit.Button 同款）
                pickBtn.onClick.RemoveAllListeners(); // 烘焙按钮勿带序列化 onClick（会被这里的管理语义覆盖）
                pickBtn.onClick.AddListener(() =>
                {
                    Debug.Log("[UI点击] btn-pick");
                    _idx = _idx + 1 >= _deckNames.Count ? -1 : _idx + 1; // -1=随机 ↔ 0..N-1 循环
                    RefreshPickLabel();
                });
            }

            var fight = ButtonOf("btn-confirm");
            if (fight != null)
            {
                UiClickSfx.Attach(fight);
                var fightLabel = fight.GetComponentInChildren<TMPro.TMP_Text>(true);
                if (fightLabel != null) fightLabel.text = "确认出战";
                fight.onClick.RemoveAllListeners();
                fight.onClick.AddListener(() =>
                {
                    Debug.Log("[UI点击] btn-confirm");
                    _result = new Pick(_idx < 0 ? null : _deckNames[_idx], false);
                });
            }
        }

        /// <summary>按名深找节点（预制体缺节点=null；_root 为空时恒 null）。</summary>
        private RectTransform NodeOf(string name)
            => _root != null ? UiKit.FindDeep(_root, name) : null;

        /// <summary>按名深找 TMP（缺节点/缺文本组件=null）。</summary>
        private TMPro.TMP_Text TextOf(string name)
        {
            var node = NodeOf(name);
            return node != null ? node.GetComponentInChildren<TMPro.TMP_Text>(true) : null;
        }

        /// <summary>按名深找 TMP 回写文案（字号/字重/配色=预制体值，代码只写内容；缺节点告警不阻断）。</summary>
        private void SetText(string name, string text)
        {
            var t = TextOf(name);
            if (t == null)
            {
                Debug.LogWarning("[BattleOpening] net-deck-panel 预制体缺文本节点：" + name);
                return;
            }
            t.text = text;
        }

        /// <summary>按名深找按钮（预制体缺按钮=null——缺「确认出战」时玩家无法本地提交，等服务器超时代提）。</summary>
        private UnityEngine.UI.Button ButtonOf(string name)
        {
            var node = NodeOf(name);
            var btn = node != null ? node.GetComponentInChildren<UnityEngine.UI.Button>(true) : null;
            if (btn == null)
                Debug.LogWarning("[BattleOpening] net-deck-panel 预制体缺按钮：" + name);
            return btn;
        }

        /// <summary>候选=玩家存档+只读预组（DeckCatalog 合并口，同 DummyDeckPanel 口径）。</summary>
        private void LoadDeckCandidates()
        {
            foreach (var d in DeckCatalog.LoadAll())
            {
                if (d == null || string.IsNullOrEmpty(d.name)) continue;
                _deckNames.Add(d.name);
                _deckLabels.Add(DeckCatalog.DisplayNameOf(d));
            }
        }

        private void RefreshPickLabel()
        {
            if (_pickLabel == null) return;
            _pickLabel.text = _idx < 0 ? "卡组：随机（预组三选一）"
                : $"卡组：{_deckLabels[_idx]}";
        }

        /// <summary>服务器权威剩秒校准（BattleScreen.NetOnRoomState 转发；-1=非倒计时）。</summary>
        public void OnServerSeconds(int secondsLeft)
        {
            if (secondsLeft < 0) return;
            _serverSeconds = secondsLeft;
            _localSeconds = secondsLeft; // 整秒校准
            RefreshCountdown();
        }

        /// <summary>manifest 已到（握手完成/服务器代提）——强制收口：ServerClosed=true，不再本地提交。</summary>
        public void ForceClose()
        {
            if (_result == null)
                _result = new Pick(_idx < 0 ? null : _deckNames[_idx], true);
        }

        /// <summary>等待结果（dead=拆屏判定）。本地每秒走字（服务器整秒推送校准）。</summary>
        public async UniTask<Pick> WaitAsync(Func<bool> dead)
        {
            float lastWhole = -1f;
            while (!dead() && _result == null)
            {
                _localSeconds -= Time.deltaTime;
                float shown = Mathf.Max(0f, _serverSeconds >= 0 ? _serverSeconds : _localSeconds);
                if (Mathf.FloorToInt(shown) != lastWhole)
                {
                    lastWhole = shown;
                    RefreshCountdown();
                }
                await UniTask.Yield();
            }
            return _result;
        }

        private void RefreshCountdown()
        {
            if (_countText == null) return;
            float shown = Mathf.Max(0f, _serverSeconds >= 0 ? _serverSeconds : _localSeconds);
            if (shown <= 0f)
            {
                _countText.text = "时间到";
                _countText.color = new Color(0.95f, 0.30f, 0.24f);
            }
            else
            {
                _countText.text = $"{Mathf.FloorToInt(shown)}s";
                _countText.color = shown <= 10f
                    ? new Color(0.95f, 0.30f, 0.24f)
                    : new Color(0.95f, 0.76f, 0.30f);
            }
        }

        public void Dispose()
        {
            if (_root != null)
            {
                UnityEngine.Object.Destroy(_root.gameObject);
                _root = null;
            }
        }
    }
}

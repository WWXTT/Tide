using System;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using CardCore;
using SynergyUI.Dialogue;
using Tide.HotUpdate;

namespace SynergyUI
{
    /// <summary>
    /// 主菜单 —— 子界面入口（2026-10-01 预制体化：层级来自 Assets/Art/Prefab/MainUI.prefab，
    /// Build 只做按名绑定+闭包接线；title/subtitle 等静态文本由预制体烘焙）。
    /// 教学接线（2026-12-15 新五课制）：btn-teaching=纯进度路由（basics→effect_category→conditional_branching→
    /// creation→graduation 逐课推进：基础战斗→效果分类→条件分支→自研卡组→毕业连战；自动效果课移出课序）。
    /// 教学四 creation（自研卡组）不是战斗局：下一课=creation 时分流到 CreationGuide.Start（聚光灯走查
    /// 三个合成界面），其余课走战斗入口。
    /// 2026-10-25 本地对战入口退役（打 AI 归木桩测试难度档承接）——IsTutorialDone 后教学按钮
    /// 隐藏，战斗入口=btn-match 联机 + btn-teststart 木桩测试。
    /// 2026-12-01 木桩测试入门闸：教学进度 0（教学三 conditional_branching 未完成）隐藏 btn-teststart——与
    /// 卡组/卡面/效果合成三入口同门解封（RefreshTutorialGates 单源），防新玩家绕过教学直入战场。
    /// 2026-12-09 设置全局化（用户定案）：设置按钮与设置面板不再属于本屏——右上角图标钮 + 面板
    /// 住在全局设置层（SettingUI.prefab，SynergyUI.SettingsLayer，UIManager 持有），本屏只剩
    /// 「与站长对话互斥」一条联动（见 OnEnter 的 SettingsLayer.OpenStateChanged 订阅）。
    /// </summary>
    public sealed class MainMenuScreen : UIScreen
    {
        protected override string PrefabName => "MainUI";
        protected override string RootName => "main-menu";

        /// <summary>主界面选项点击音=确认音（2026-11-29 用户定案：确定 + 主界面选项走 sfx_ui_confirm）：
        /// 名字分型仍优先（取消族照走取消音），其余入口按钮走确认音。</summary>
        protected override SfxId DefaultButtonSfx => SfxId.UiConfirm;

        private RectTransform _teachingNode;
        private Button _teachingButton;
        private TMP_Text _teachingLabel;
        private RectTransform _matchNode;
        private readonly RectTransform[] _comboNodes = new RectTransform[3]; // 卡组/卡面/效果三入口（对局记录 2026-11-10 移联机屏）
        private RectTransform _testStartNode; // 木桩测试入口（2026-12-01 起=组合界面同门：conditional_branching〔教学三〕完成才解封）

        // ---- 站长对话（2026-12-07 起；2026-12-08 面板预制体化·点击立绘后实例化）：文本在 Configs/MainDialogue.json ----
        // panel-dialogue 是独立预制体 Assets/Art/Prefab/panel-dialogue.prefab（含 lbl-speaker/lbl-text
        // + 四个选项槽 btn-choice-0..3（各带 lbl-choice-N）+ amy-voice 音源与 AmyVoicePlayer），
        // **不在场景常驻、不在 MainUI 内嵌**：Build 只预载预制体引用，点击立绘碰撞体才 Instantiate 到 UI 根，
        // 关闭对话即销毁实例（实例化共用预制体=「UI 只绑定不生成」允许的唯一生成方式）。
        // 打字机与 btn-dialogue-skip 已随 2026-12-08 文字整段显示定案退役。
        private GameObject _dialoguePrefab;  // panel-dialogue.prefab（Build 预载，点立绘后实例化）
        private MainDialogueController _dialogue; // 本次打开的对话控制器（随面板实例创建/销毁）
        private RectTransform _dialoguePanel;     // 本次打开的面板实例根（关闭时销毁）
        private RectTransform _menuNode; // menu（对话打开时收起——面板铺在底部会盖住菜单按钮）

        // 账号区（2026-11-23 烘焙改版；2026-12-09 随设置面板迁入全局设置层 SettingUI.prefab）：
        // 登录/退出登录/存档上传/云存档下载四钮（slot-login/slot-logout/up-cloud/down-cloud）的接线与
        // 登录态显隐在 Tide.TapTap 侧 CloudSaveMenuController（经 TapBridge.Module.OnSettingsBuilt）——
        // 本屏不再持有任何设置/账号节点。

        protected override void Build()
        {
            // 主菜单 3D 布景（2026-12-08 双模式改版）：MainMode.prefab 运行时生成到 (0,0,-300)。
            // 必须在 BindDialogue 之前生成/认领——立绘点击入口（Live2DTalkBridge.AttachClick）要
            // 先找到场景里的 CubismCharacterDriver 才能给模型根挂碰撞体触发组件。
            SceneModeDirector.EnsureMenuModeInstance();

            _teachingButton = BindButton("btn-teaching", EnterTutorialFlow);

            // 联机入口（2026-10-21 P2P 复活）：btn-match 复活为联机房间屏入口
            //（房主=进程内服务器/客人直连 IP——RefreshTutorialGates 随教学完成换装显隐）。
            // 旧联机大厅 MatchScreen 已随 2026-10-18 网络簇整删，现行= LobbyScreen。
            BindButton("btn-match", () => Manager.Show<LobbyScreen>());
            BindButton("btn-deck", () => Manager.Show<DeckBuilderScreen>());
            BindButton("btn-card", () => Manager.Show<CardComposerScreen>());
            BindButton("btn-effect", () => Manager.Show<EffectComposerScreen>());

            // 木桩测试（2026-10-22，接管原 2026-10-16 测试开局入口；2026-11-03 对手统一预组策略 AI）：
            // 进入战场先弹选项面板（先后手/洗牌/元素池），确认后走五段式开局变体（固定先后手=跳过
            // 掷币段；掷硬币照常），先选你的卡组、再从三套主题卡组里给木桩选一套；
            // 对手=预组主题策略 AI（AutoMatch：红快攻/绿慢速/蓝控制，三档难度同源——旧「全让过
            // 木桩」2026-11-03 退役）。
            // 旧一键「地牌充满」直入链保留在 TestStartFlow.EnterFullLandsTest（代码入口，无 UI 挂接）。
            BindButton("btn-teststart", () =>
            {
                BattleEntry.Mode = BattleMode.LocalAI;
                BattleEntry.StagedOpening = true; // 木桩走五段式变体（选项面板先于段一）
                BattleEntry.DummyTest = true;
                EnterBattleViaStage();
            });

            _teachingNode = Find("btn-teaching");
            _matchNode = Find("btn-match");
            _comboNodes[0] = Find("btn-deck");
            _comboNodes[1] = Find("btn-card");
            _comboNodes[2] = Find("btn-effect");
            _testStartNode = Find("btn-teststart");

            // 教学按钮文案节点（label 在 btn-teaching 子级；预制体不烘焙文字，运行时按进度写）
            var teachingLabel = _teachingNode != null ? FindUnder(_teachingNode, "label") : null;
            _teachingLabel = teachingLabel != null ? teachingLabel.GetComponentInChildren<TMP_Text>(true) : null;

            // 设置面板（2026-11-22 音效系统 B4；2026-11-23 账号区烘焙改版）：**已随 2026-12-09 设置全局化
            // 迁出本屏**——按钮/面板/音量与静音绑定都在 SynergyUI.SettingsLayer（SettingUI.prefab），
            // 账号区接线在 Tide.TapTap 侧（TapModule.OnSettingsBuilt）。本屏不再 BindSettingsPanel，也
            // 不再调 TapBridge.Module.OnMainMenuBuilt（该口随迁退役）。

            // 站长对话（2026-12-07）：panel-dialogue 独立预制体，点立绘碰撞体才实例化到 UI 根、关闭即销毁
            //（2026-12-08 用户定案）；台词从 Configs/MainDialogue.json 读；btn-talk 退役（节点已删）。
            // 与设置面板互斥。不做进屏自动打招呼（对话必须由点击立绘触发）。
            BindDialogue();
        }

        public override void OnEnter()
        {
            // 场景模式：首次进入播「布景消融显形 → 立绘出现」；从战斗返回只保证两者可见
            //（2026-12-08 双模式改版：入口过渡由 StageDissolveDirector 的 AD 模型消融提供）。
            SceneModeDirector.EnterMenuAsync().Forget();

            TutorialProgressManager.Instance.OnProgressChanged += RefreshTutorialGates;
            RefreshTutorialGates();
            SettingsLayer.OpenStateChanged += OnSettingsOpenChanged; // 设置面板展开=收起站长对话（互斥）
            TapBridge.Module?.OnMainMenuEnter(this); // 静默续登 + 云存档事件订阅（单机风味 no-op）
            // 2026-12-08 用户定案：进主菜单不再自动打招呼（原 TryAutoGreet 退役）——对话只由点击立绘碰撞体触发
        }

        public override void OnExit()
        {
            TutorialProgressManager.Instance.OnProgressChanged -= RefreshTutorialGates;
            SettingsLayer.OpenStateChanged -= OnSettingsOpenChanged;
            CloseDialogue(); // 离屏销毁对话面板实例（停配音、口型归零，防重进残留）
            Live2DTalkBridge.DetachClick(); // 立绘碰撞体不再回调已离屏的主菜单
            Live2DTalkBridge.RevertForm(); // 变身演出提前收场（停笑声、奶蛙换回猫娘）——笑声不挂在对话面板上，离屏要显式收
            TapBridge.Module?.OnMainMenuExit(this); // 云存档退订 + 关面板（单机风味 no-op）
        }

        /// <summary>设置面板开/关（全局设置层通知，2026-12-09）：展开时销毁站长对话实例（两者互斥——
        /// 旧实现是本屏内部 ShowSettingsPanel(true)→CloseDialogue，设置迁出后改由静态事件联动）。</summary>
        private void OnSettingsOpenChanged(bool open)
        {
            if (open) CloseDialogue();
        }

        // ======================================== 站长对话（2026-12-07） ========================================

        /// <summary>预载对话面板预制体并接立绘点击入口（2026-12-08 定案：panel-dialogue 是独立预制体，
        /// 点立绘才实例化、关闭即销毁，不常驻场景/MainUI）。Build 阶段只 Load 预制体引用——
        /// 预制体缺失只报错不抛，主菜单其余功能照常。文本、选项、分支、Live2D 动作全部来自
        /// Configs/MainDialogue.json。</summary>
        private void BindDialogue()
        {
            // 独立预制体（YooAsset 地址=文件名；编辑器 AssetDatabase 兜底路径同 CreateRoot 口径）
            _dialoguePrefab = HotUpdateAssets.Load<GameObject>("panel-dialogue",
                "Assets/Art/Prefab/panel-dialogue.prefab");
            if (_dialoguePrefab == null)
            {
                Debug.LogWarning("[MainMenu] 预制体缺失：panel-dialogue——站长对话不可用"
                    + "（检查 Assets/Art/Prefab/panel-dialogue.prefab）");
                return;
            }

            // 对话是模态的：打开时收起 menu（panel-dialogue 铺在底部会盖住菜单按钮），关闭/销毁时放回
            _menuNode = FindOptional("menu");

            // 2026-12-08 入口换代：btn-talk 退役，点击入口=模型根节点的 3D 碰撞体（用户已在 Main.unity 的
            // CubismCharacterDriver 节点加 BoxCollider）。MainUI.prefab 已删 btn-talk 节点（2026-12-09 核对）
            // ——下方 FindOptional 常态为 null 空转，只留作旧预制体兜底（仍在则隐藏）。
            var talkButton = FindOptional("btn-talk");
            if (talkButton != null) talkButton.gameObject.SetActive(false);
            Live2DTalkBridge.AttachClick(OnLive2DClicked);
        }

        /// <summary>立绘碰撞体点击：开着就关（销毁实例），关着就开（实例化预制体）。
        /// 设置面板开着时点模型不抢（设置面板是模态的；状态问全局设置层——立绘点击走 3D 碰撞体，
        /// 不经 uGUI 射线，面板遮罩拦不住它）。</summary>
        private void OnLive2DClicked()
        {
            if (_dialoguePrefab == null) return;
            if (Manager.Settings != null && Manager.Settings.IsOpen) return;

            if (_dialogue != null && _dialogue.IsOpen) CloseDialogue();
            else OpenDialogue();
        }

        /// <summary>实例化 panel-dialogue 预制体、按名绑定节点并打开对话（每次点击全新实例——
        /// 版式/组件全由预制体携带，代码只绑节点与填数据）。</summary>
        private void OpenDialogue()
        {
            if (_dialoguePrefab == null) return;
            if (_dialogue != null)
            {
                if (_dialogue.IsOpen) return;
                CloseDialogue(); // 上一次会话走「（结束）」内部关闭：先销毁残留实例再开新的
            }
            if (Manager.Settings != null) Manager.Settings.Close(); // 与设置面板互斥

            var go = UnityEngine.Object.Instantiate(_dialoguePrefab, Parent, false);
            go.name = "panel-dialogue"; // 实例名去掉 (Clone) 后缀，保持按名断言口径
            _dialoguePanel = (RectTransform)go.transform;

            var speaker = UiKit.FindDeep(_dialoguePanel, "lbl-speaker");
            var body = UiKit.FindDeep(_dialoguePanel, "lbl-text");

            var choiceButtons = new Button[MainDialogueController.MaxChoices];
            var choiceLabels = new TMP_Text[MainDialogueController.MaxChoices];
            for (int i = 0; i < MainDialogueController.MaxChoices; i++)
            {
                var btnRt = UiKit.FindDeep(_dialoguePanel, "btn-choice-" + i);
                choiceButtons[i] = btnRt != null ? btnRt.GetComponentInChildren<Button>(true) : null;
                var lblRt = UiKit.FindDeep(_dialoguePanel, "lbl-choice-" + i);
                choiceLabels[i] = lblRt != null ? lblRt.GetComponentInChildren<TMP_Text>(true) : null;
            }

            // 配音播放器烘焙在预制体根上（AmyVoicePlayer + amy-voice 子节点的 AudioSource 均随实例化带出，
            // 代码只绑定不创建）；缺组件=预制体配置错误，报错走纯文字。
            var voicePlayer = go.GetComponent<AmyVoicePlayer>();
            if (voicePlayer == null)
                Debug.LogError("[MainMenu] panel-dialogue 预制体缺 AmyVoicePlayer 组件——配音不可用（文字照常）");

            _dialogue = new MainDialogueController(
                _dialoguePanel,
                speaker != null ? speaker.GetComponentInChildren<TMP_Text>(true) : null,
                body != null ? body.GetComponentInChildren<TMP_Text>(true) : null,
                choiceButtons,
                choiceLabels,
                voicePlayer);
            _dialogue.OpenStateChanged += OnDialogueOpenChanged;
            _dialogue.Open();
        }

        /// <summary>关闭对话并销毁面板实例（面板=点击时实例化的临时弹层，不留场景残留）。
        /// 先 Close 再退订（2026-12-09 修复既有顺序缺陷）：Close 会发 OpenStateChanged(false)——
        /// 菜单列表靠它放回；旧实现先退订再 Close，通知落空，经本口关对话（再点立绘/开设置/离屏）
        /// 后 menu 一直藏着，重进主菜单才恢复。</summary>
        private void CloseDialogue()
        {
            if (_dialogue == null) return;
            _dialogue.Close();               // 先关：OnDialogueOpenChanged(false) 放回 menu
            _dialogue.OpenStateChanged -= OnDialogueOpenChanged;
            _dialogue = null;
            if (_dialoguePanel != null)
            {
                UnityEngine.Object.Destroy(_dialoguePanel.gameObject);
                _dialoguePanel = null;
            }
        }

        /// <summary>对话框开/关：收起/放回 menu 列表（面板铺在底部会盖住菜单按钮）。</summary>
        private void OnDialogueOpenChanged(bool open)
        {
            if (_menuNode != null) _menuNode.gameObject.SetActive(!open);
        }

        /// <summary>教学门禁（2026-10-19 三课制·2026-10-25 本地对战退役改版）：教学未整体完成=
        /// btn-teaching 在、btn-match 藏；IsTutorialDone（CourseOrder 全完成）反转——教学按钮隐藏、联机入口
        /// 外露（考验未胜不换装=依旧不给用；本地对战按钮已退役，打 AI 走木桩测试难度档）。
        /// 三个组合界面按钮（2026-10-21 提前）：教学三（conditional_branching/条件分支）完成即显示——供自组卡组备战
        /// （教学五毕业连战的卡组来源；教学四开课前也已解封），此前隐藏。btn-teststart 木桩测试同门
        ///（2026-12-01 用户定案：教学进度 0 不显示，与效果合成界面一起解封）。
        /// btn-teaching 文案按下一课显示：基础教学一/二/三/四/五（单源 <see cref="TeachingLabelOf"/>——
        /// 2026-11-02 教学三连战改版上线——原「内容尚未完成」置灰闸退役；2026-11-11 课程重编号：
        /// 2026-12-15 新五课制：基础战斗→效果分类→条件分支→自研卡组→毕业连战，自动效果课移出课序）。
        /// public=全局设置层跨程序集转发重订调用（Tide.TapTap → SettingsLayer.AfterCloudRestore → 本口）。</summary>
        public void RefreshTutorialGates()
        {
            var p = TutorialProgressManager.Instance;
            bool done = p.IsTutorialDone;
            if (_teachingNode != null) _teachingNode.gameObject.SetActive(!done);
            if (_matchNode != null) _matchNode.gameObject.SetActive(done); // 联机入口（2026-10-21 P2P 复活；2026-10-25 起 done 态唯一对战主入口）
            bool comboUnlocked = p.CompletedTutorials.Contains(TutorialProgressManager.ConditionalBranchingId); // 教学三（conditional_branching）完成（教学全完成时必含 conditional_branching，无需再兜底）
            foreach (var node in _comboNodes)
                if (node != null) node.gameObject.SetActive(comboUnlocked);
            if (_testStartNode != null) _testStartNode.gameObject.SetActive(comboUnlocked); // 木桩测试=组合界面同门（2026-12-01）

            // 文案跟随下一课进度
            if (_teachingLabel != null)
                _teachingLabel.text = TeachingLabelOf(p.NextTutorialId);
        }

        /// <summary>下一课 id → 教学按钮文案（纯静态函数，验证器可断言）：一 basics 基础战斗 / 二 effect_category 效果分类 /
        /// 三 conditional_branching 条件分支 / 四 creation 自研卡组 / 五 graduation 毕业连战（三套预组三场全胜过课）；
        /// 其余/空（课程全完成，按钮已隐藏）=一。auto_effects 已移出五课序，不再映射。</summary>
        public static string TeachingLabelOf(string nextTutorialId)
        {
            if (nextTutorialId == TutorialProgressManager.EffectCategoryId) return "基础教学二";
            if (nextTutorialId == TutorialProgressManager.ConditionalBranchingId) return "基础教学三";
            if (nextTutorialId == TutorialProgressManager.CreationLessonId) return "基础教学四";
            if (nextTutorialId == TutorialProgressManager.GraduationId) return "基础教学五";
            return "基础教学一";
        }

        /// <summary>「基础教学」入口（纯进度路由，无任何询问/跳过路径）：
        /// 按 CourseOrder 推进——basics 基础战斗 → effect_category 效果分类（教学二）→
        /// conditional_branching 条件分支（教学三）→ creation 自研卡组（教学四，2026-12-13 建）→
        /// graduation 毕业连战（预组三连战，教学五）；CourseOrder 全完成=教学整体完成
        ///（教学按钮隐藏，本口不可达）。</summary>
        private void EnterTutorialFlow()
        {
            if (TutorialProgressManager.Instance.IsTutorialDone) return; // 换装漏网兜底
            StartTutorialBattleWithSplit();
        }

        /// <summary>开教学课（序列=basics→effect_category→conditional_branching→creation→graduation）。
        /// 教学四 creation 自研卡组（2026-12-13 建·2026-12-15 由教学五提前到教学四）：CreationGuide.Start——
        /// 聚光灯走查三个合成界面，不是战斗局，不经战场入口。教学五 graduation 毕业连战（2026-11-02 改版）：
        /// GraduationGauntlet.Begin() 开新一轮
        ///（每次入口从头计胜场），走战场五段式开局（段四首场单轮选我方卡组、后续场沿用；对手=预组序列），
        /// 三场全胜过课。</summary>
        private void StartTutorialBattleWithSplit()
        {
            var id = TutorialProgressManager.Instance.NextTutorialId;
            if (id == TutorialProgressManager.CreationLessonId)
            {
                CreationGuide.Start(Manager);
                return;
            }
            if (id == TutorialProgressManager.GraduationId)
            {
                GraduationGauntlet.Begin(); // 每次入口=全新一轮连战（中途退屏的残留状态就此作废）
                BattleEntry.Mode = BattleMode.Tutorial;
                BattleEntry.TutorialId = TutorialProgressManager.GraduationId;
                BattleEntry.StagedOpening = true; // 连战开场变体（场间 Replace 重入沿用现值——胜场/卡组在 Gauntlet 态）
                BattleEntry.DummyTest = false;    // 同 StagedOpening 清残留口径
                EnterBattleViaStage();
                return;
            }
            BattleEntry.StagedOpening = false; // 脚本化教学局（教学一至三）=立即启动（防上次普通局残留串模式）
            BattleEntry.DummyTest = false;     // 同上清残留
            TutorialFlow.StartTutorialBattle(id);
            EnterBattleViaStage();
        }

        // ======================================== 云存档还原回调（UI 实现住 Tide.TapTap 的 CloudSaveMenuController） ========================================

        /// <summary>云存档还原后重订教学事件（还原会重建 TutorialProgressManager 单例——旧实例
        /// 订阅随实例消亡，须向新实例补订并刷新门槛）。调用链（2026-12-09 设置全局化起）：
        /// Tide.TapTap CloudSaveMenuController.OnCloudRestored → 全局设置层
        /// <see cref="SettingsLayer.AfterCloudRestore"/>（当前在主菜单才调本口；在其它界面则由
        /// 设置层 ResetTo 回主菜单，本屏 OnEnter 自行补订）。</summary>
        public void RebindTutorialProgressEvents()
        {
            TutorialProgressManager.Instance.OnProgressChanged -= RefreshTutorialGates; // 新实例上 no-op 兜底
            TutorialProgressManager.Instance.OnProgressChanged += RefreshTutorialGates;
            RefreshTutorialGates();
        }

        private void EnterBattleViaStage()
            => BattleStageDirector.EnterBattleAsync(() => Manager.Show<BattleScreen>()).Forget();
    }
}

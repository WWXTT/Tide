using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using CardCore;
using Cysharp.Threading.Tasks;
using SynergyUI.Dialogue;
using Tide.HotUpdate;

namespace SynergyUI
{
    /// <summary>
    /// 主菜单 —— 子界面入口（2026-10-01 预制体化：层级来自 Assets/Art/Prefab/MainUI.prefab，
    /// Build 只做按名绑定+闭包接线；title/subtitle 等静态文本由预制体烘焙）。
    /// 教学接线（2026-11-11 起四课制）：btn-teaching=纯进度路由（basics→basics_plus→advanced→lunzhuan 逐课推进）。
    /// 2026-10-25 本地对战入口退役（打 AI 归木桩测试难度档承接）——IsTutorialDone 后教学按钮
    /// 隐藏，战斗入口=btn-match 联机 + btn-teststart 木桩测试。
    /// 2026-12-01 木桩测试入门闸：教学进度 0（教学三 advanced 未完成）隐藏 btn-teststart——与
    /// 卡组/卡面/效果合成三入口同门解封（RefreshTutorialGates 单源），防新玩家绕过教学直入战场。
    /// </summary>
    public sealed class MainMenuScreen : UIScreen
    {
        protected override string PrefabName => "MainUI";
        protected override string RootName => "main-menu";

        /// <summary>主界面选项点击音=确认音（2026-11-29 用户定案：确定 + 主界面选项走 sfx_ui_confirm）：
        /// 名字分型仍优先（btn-settings-close 等取消族照走取消音），其余入口按钮走确认音。</summary>
        protected override SfxId DefaultButtonSfx => SfxId.UiConfirm;

        private RectTransform _teachingNode;
        private Button _teachingButton;
        private TMP_Text _teachingLabel;
        private RectTransform _matchNode;
        private readonly RectTransform[] _comboNodes = new RectTransform[3]; // 卡组/卡面/效果三入口（对局记录 2026-11-10 移联机屏）
        private RectTransform _testStartNode; // 木桩测试入口（2026-12-01 起=组合界面同门：advanced 完成才解封）

        // ---- 设置面板（2026-11-22 音效系统 B4·计划 §4.5）：节点全部烘焙在 MainUI.prefab，代码只按名绑定 ----
        private RectTransform _settingsPanel;             // panel-settings（默认 inactive）
        private Slider _musicSlider;                      // slider-music（0..1）
        private Slider _sfxSlider;                        // slider-sfx（0..1）
        private TMP_Text _musicValueLabel;                // lbl-music-value（「60%」）
        private TMP_Text _sfxValueLabel;                  // lbl-sfx-value（「80%」）
        private TMP_Text _muteLabel;                      // btn-mute 的 label（静音开关文案）
        private Toggle _muteToggle;                       // btn-mute（2026-11-23 重排改版：纯 Toggle，isOn↔MuteOn 同步）

        // ---- 站长对话（2026-12-07）：节点全部烘焙在 MainUI.prefab，文本在 Configs/MainDialogue.json ----
        // panel-dialogue/lbl-speaker/lbl-text/btn-dialogue-skip + 四个选项槽 btn-choice-0..3（各带 lbl-choice-N）
        private MainDialogueController _dialogue;
        private RectTransform _menuNode; // menu（对话打开时收起——面板铺在底部会盖住菜单按钮）

        // 账号区（2026-11-23 烘焙改版）：登录/退出登录/存档上传/云存档下载四钮（slot-login/
        // slot-logout/up-cloud/down-cloud）烘焙在 MainUI.prefab panel-settings，接线与登录态
        // 显隐在 Tide.TapTap 侧 CloudSaveMenuController——旧跨程序集槽位（SettingsLoginSlot/
        // SettingsCloudSlot）与 TapLoginBadge/CloudSaveEntry 注入链退役。

        protected override void Build()
        {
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
                SwallowToBattle();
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

            // 设置面板（2026-11-22 音效系统 B4；2026-11-23 账号区烘焙改版）：音乐/音效两条滑条+
            // 静音+关闭，主音量不单列（§4.5 定案）；账号区（登录/退出登录/存档上传/云存档下载）
            // 四钮烘焙在预制体，接线在 Tide.TapTap 侧——必须先于下方 TapBridge 挂件。
            //（TapBridge.Module 由 HotUpdateEntry.Start 扫域安装；本地单机风味无 Tide.TapTap
            // 程序集=Module null，账号区在 BindSettingsPanel 整体隐藏，主菜单只剩本地方案）。
            BindSettingsPanel();

            // 站长对话（2026-12-07）：面板/选项槽烘焙在 MainUI.prefab，台词从 Configs/MainDialogue.json 读；
            // 2026-12-08 起入口改为 Live2D 模型根节点的 3D 碰撞体（btn-talk 退役并隐藏），
            // 点击模型开/关；与设置面板互斥（panel-dialogue 是更晚的兄弟节点，否则会盖住设置）。
            BindDialogue();

            TapBridge.Module?.OnMainMenuBuilt(this);
        }

        public override void OnEnter()
        {
            TutorialProgressManager.Instance.OnProgressChanged += RefreshTutorialGates;
            RefreshTutorialGates();
            TapBridge.Module?.OnMainMenuEnter(this); // 静默续登 + 云存档事件订阅（单机风味 no-op）
            // 本次启动第一次进主菜单：Amy 主动打招呼（之后靠点立绘碰撞体重开；不想要就删这一行）
            _dialogue?.TryAutoGreet();
        }

        public override void OnExit()
        {
            TutorialProgressManager.Instance.OnProgressChanged -= RefreshTutorialGates;
            _dialogue?.Close(); // 离屏收掉对话框（取消打字、口型归零，防重进残留）
            Live2DTalkBridge.DetachClick(); // 立绘碰撞体不再回调已离屏的主菜单
            TapBridge.Module?.OnMainMenuExit(this); // 云存档退订 + 关面板（单机风味 no-op）
        }

        // ======================================== 设置面板（2026-11-22 音效系统 B4·计划 §4.5） ========================================

        /// <summary>按名绑定设置面板（节点烘焙在 MainUI.prefab：btn-settings/panel-settings/
        /// slider-music/lbl-music-value/slider-sfx/lbl-sfx-value/btn-mute/btn-settings-close）。
        /// 滑条 onValueChanged → AudioService.SetBusVolume（实时生效+防抖持久化）；静音=btn-mute
        /// Toggle（2026-11-23 重排改版：无 Button——onValueChanged → SetMute，isOn 回填同步勾选态）。
        /// 账号区四钮（slot-login/slot-logout/up-cloud/down-cloud）由 Tide.TapTap 侧
        /// CloudSaveMenuController 按名接线（TapModule.OnMainMenuBuilt）；单机风味 Module=null
        /// 时此处整体隐藏账号区（缺席即正确态——节点常驻烘焙后必须主动藏；2026-11-24 定案：
        /// 有 Tide.TapTap 时账号区默认显示（登录钮未登录态常驻），TapTap 侧按平台隐藏链已退役）。</summary>
        private void BindSettingsPanel()
        {
            BindButton("btn-settings", () => ShowSettingsPanel(true));

            _settingsPanel = Find("panel-settings");
            if (_settingsPanel != null) _settingsPanel.gameObject.SetActive(false); // 默认收起（§4.5）

            BindButton("btn-settings-close", () => ShowSettingsPanel(false));

            var muteNode = Find("btn-mute");
            _muteLabel = muteNode != null ? muteNode.GetComponentInChildren<TMP_Text>(true) : null;
            _muteToggle = muteNode != null ? muteNode.GetComponentInChildren<Toggle>(true) : null;
            if (_muteToggle != null)
            {
                _muteToggle.SetIsOnWithoutNotify(AudioService.MuteOn); // 初值不带通知（防绑定期误触发写盘）
                _muteToggle.onValueChanged.AddListener(on =>
                {
                    AudioService.SetMute(on); // Master 闸（§4.2 SetMute；防抖持久化）
                    RefreshMuteLabel();
                });
            }

            _musicSlider = BindVolumeSlider("slider-music", "lbl-music-value", AudioBus.Music);
            _sfxSlider = BindVolumeSlider("slider-sfx", "lbl-sfx-value", AudioBus.Sfx);

            // 账号区（2026-11-23 烘焙改版）：接线在 Tide.TapTap 侧（CloudSaveMenuController——
            // 旧 SettingsLoginSlot/SettingsCloudSlot 槽位注入链退役）；单机风味整体隐藏。
            bool hasTap = TapBridge.Module != null;
            foreach (var nodeName in new[] { "lbl-account", "slot-login", "slot-logout", "up-cloud", "down-cloud" })
            {
                var node = FindOptional(nodeName);
                if (node != null) node.gameObject.SetActive(hasTap);
            }

            RefreshMuteLabel();
        }

        // ======================================== 站长对话（2026-12-07） ========================================

        /// <summary>按名绑定对话框（节点烘焙在 MainUI.prefab：panel-dialogue / lbl-speaker / lbl-text /
        /// btn-dialogue-skip / btn-choice-0..3 / lbl-choice-0..3）。缺节点只报错不抛——对话框整体缺席时
        /// 主菜单其余功能照常。文本、选项、分支、Live2D 动作全部来自 Configs/MainDialogue.json。</summary>
        private void BindDialogue()
        {
            var panel = FindOptional("panel-dialogue");
            if (panel == null)
            {
                Debug.LogWarning("[MainMenu] 预制体缺 panel-dialogue——站长对话不可用"
                    + "（节点清单见 docs/主界面对话与Live2D交互_2026-12.md §4）");
                return;
            }

            var speaker = FindOptional("lbl-speaker");
            var body = FindOptional("lbl-text");
            var skip = FindOptional("btn-dialogue-skip");

            var choiceButtons = new Button[MainDialogueController.MaxChoices];
            var choiceLabels = new TMP_Text[MainDialogueController.MaxChoices];
            for (int i = 0; i < MainDialogueController.MaxChoices; i++)
            {
                var btnRt = FindOptional("btn-choice-" + i);
                choiceButtons[i] = btnRt != null ? btnRt.GetComponentInChildren<Button>(true) : null;
                var lblRt = FindOptional("lbl-choice-" + i);
                choiceLabels[i] = lblRt != null ? lblRt.GetComponentInChildren<TMP_Text>(true) : null;
            }

            // 配音播放器挂在同一个 panel 上（不新增可见节点）：行上有 voice 才加载/播放，
            // 缺文件只记日志，对话框退回纯文字；口型由它把 AudioSource 交给立绘驱动。
            var voicePlayer = panel.GetComponent<AmyVoicePlayer>();
            if (voicePlayer == null) voicePlayer = panel.gameObject.AddComponent<AmyVoicePlayer>();

            _dialogue = new MainDialogueController(
                panel,
                speaker != null ? speaker.GetComponentInChildren<TMP_Text>(true) : null,
                body != null ? body.GetComponentInChildren<TMP_Text>(true) : null,
                skip != null ? skip.GetComponentInChildren<Button>(true) : null,
                choiceButtons,
                choiceLabels,
                voicePlayer);

            // 对话是模态的：打开时收起 menu（panel-dialogue 在底部铺满，会压住左侧菜单按钮），关闭时放回
            _menuNode = FindOptional("menu");
            _dialogue.OpenStateChanged += open =>
            {
                if (_menuNode != null) _menuNode.gameObject.SetActive(!open);
            };

            // 2026-12-08 入口换代：btn-talk 退役（预制体节点保留但隐藏），点击入口=模型根节点的
            // 3D 碰撞体（用户已在 Main.unity 的 CubismCharacterDriver 节点加 BoxCollider）。
            var talkButton = FindOptional("btn-talk");
            if (talkButton != null) talkButton.gameObject.SetActive(false);
            Live2DTalkBridge.AttachClick(OnLive2DClicked);
        }

        /// <summary>立绘碰撞体点击：开/关对话。设置面板开着时点模型不抢（设置面板是模态的）。</summary>
        private void OnLive2DClicked()
        {
            if (_dialogue == null) return;
            if (_settingsPanel != null && _settingsPanel.gameObject.activeSelf) return;

            if (_dialogue.IsOpen) _dialogue.Close();
            else
            {
                ShowSettingsPanel(false);
                _dialogue.Open();
            }
        }

        private void ShowSettingsPanel(bool open)
        {
            if (open) _dialogue?.Close(); // 设置面板与对话框互斥（对话框是更晚的兄弟节点，会盖住设置）
            if (_settingsPanel != null) _settingsPanel.gameObject.SetActive(open);
        }

        private void RefreshMuteLabel()
        {
            if (_muteLabel != null) _muteLabel.text = AudioService.MuteOn ? "静音：开" : "静音：关";
        }

        /// <summary>单条音量滑条绑定：初值不带通知回填（防 Awake 期误触发写盘），拖动实时生效。</summary>
        private Slider BindVolumeSlider(string sliderName, string valueLabelName, AudioBus bus)
        {
            var sliderRt = Find(sliderName);
            var slider = sliderRt != null ? sliderRt.GetComponentInChildren<Slider>(true) : null;
            if (slider == null) return null;

            var labelRt = Find(valueLabelName);
            var label = labelRt != null ? labelRt.GetComponentInChildren<TMP_Text>(true) : null;
            if (bus == AudioBus.Music) _musicValueLabel = label; else _sfxValueLabel = label;

            float v = AudioService.GetBusVolume(bus);
            slider.SetValueWithoutNotify(v);
            if (label != null) label.text = Mathf.RoundToInt(v * 100f) + "%";

            slider.onValueChanged.AddListener(nv =>
            {
                AudioService.SetBusVolume(bus, nv);
                if (label != null) label.text = Mathf.RoundToInt(nv * 100f) + "%";
            });
            return slider;
        }

        /// <summary>教学门禁（2026-10-19 三课制·2026-10-25 本地对战退役改版）：教学未整体完成=
        /// btn-teaching 在、btn-match 藏；IsTutorialDone（四课全胜）反转——教学按钮隐藏、联机入口
        /// 外露（考验三未胜不换装=依旧不给用；本地对战按钮已退役，打 AI 走木桩测试难度档）。
        /// 三个组合界面按钮（2026-10-21 提前）：教学三（advanced）完成即显示——供自组卡组备战
        /// （教学四毕业连战的卡组来源），此前隐藏。btn-teststart 木桩测试同门（2026-12-01 用户定案：
        /// 教学进度 0 不显示，与效果合成界面一起解封）。btn-teaching 文案按进度显示：基础教学一/二/三/四
        ///（2026-11-02 教学三连战改版上线——原「内容尚未完成」置灰闸退役；2026-11-11 课程重编号：
        /// basics_plus 关键词课升格教学二，原教学二/三顺延为教学三/四）。
        /// public=云存档控制器跨程序集（Tide.TapTap）重订调用。</summary>
        public void RefreshTutorialGates()
        {
            var p = TutorialProgressManager.Instance;
            bool done = p.IsTutorialDone;
            if (_teachingNode != null) _teachingNode.gameObject.SetActive(!done);
            if (_matchNode != null) _matchNode.gameObject.SetActive(done); // 联机入口（2026-10-21 P2P 复活；2026-10-25 起 done 态唯一对战主入口）
            bool comboUnlocked = p.CompletedTutorials.Contains(TutorialProgressManager.AdvancedId); // 教学三（advanced）完成（四课全胜时必含 advanced，无需再兜底）
            foreach (var node in _comboNodes)
                if (node != null) node.gameObject.SetActive(comboUnlocked);
            if (_testStartNode != null) _testStartNode.gameObject.SetActive(comboUnlocked); // 木桩测试=组合界面同门（2026-12-01）

            // 文案跟随下一课进度（教学四=毕业连战：三套预组三场全胜过课）
            var next = p.NextTutorialId;
            if (_teachingLabel != null)
                _teachingLabel.text = next == TutorialProgressManager.BasicsPlusId ? "基础教学二"
                    : next == TutorialProgressManager.AdvancedId ? "基础教学三"
                    : next == TutorialProgressManager.LunzhuanId ? "基础教学四"
                    : "基础教学一";
        }

        /// <summary>「基础教学」入口（纯进度路由，无任何询问/跳过路径）：
        /// 按 CourseOrder 推进——basics 攻防 → basics_plus 关键词（2026-11-11 升格教学二）→
        /// advanced 主动效果 → lunzhuan 毕业连战（预组三连战，2026-11-02 改版）；
        /// 四课全胜=教学整体完成（教学按钮隐藏，本口不可达）。</summary>
        private void EnterTutorialFlow()
        {
            if (TutorialProgressManager.Instance.IsTutorialDone) return; // 换装漏网兜底
            StartTutorialBattleWithSplit();
        }

        /// <summary>开教学局（序列=basics→basics_plus→advanced→lunzhuan 纯对战局）。
        /// 第四课 lunzhuan 毕业连战（2026-11-02 改版）：LunzhuanGauntlet.Begin() 开新一轮（每次
        /// 入口从头计胜场），走战场五段式开局（段四首场单轮选我方卡组、后续场沿用；对手=预组序列），
        /// 三场全胜过课。</summary>
        private void StartTutorialBattleWithSplit()
        {
            var id = TutorialProgressManager.Instance.NextTutorialId;
            if (id == TutorialProgressManager.LunzhuanId)
            {
                LunzhuanGauntlet.Begin(); // 每次入口=全新一轮连战（中途退屏的残留状态就此作废）
                BattleEntry.Mode = BattleMode.Tutorial;
                BattleEntry.TutorialId = TutorialProgressManager.LunzhuanId;
                BattleEntry.StagedOpening = true; // 连战开场变体（场间 Replace 重入沿用现值——胜场/卡组在 Gauntlet 态）
                BattleEntry.DummyTest = false;    // 同 StagedOpening 清残留口径
                SwallowToBattle();
                return;
            }
            BattleEntry.StagedOpening = false; // 教学一二=立即启动（防上次普通局残留串模式）
            BattleEntry.DummyTest = false;     // 同上清残留
            TutorialFlow.StartTutorialBattle(id);
            SwallowToBattle();
        }

        // ======================================== 云存档还原回调（UI 实现住 Tide.TapTap 的 CloudSaveMenuController） ========================================

        /// <summary>云存档还原后重订教学事件（还原会重建 TutorialProgressManager 单例——旧实例
        /// 订阅随实例消亡，须向新实例补订并刷新门槛；云存档控制器在 OnRestored 时跨程序集调用）。</summary>
        public void RebindTutorialProgressEvents()
        {
            TutorialProgressManager.Instance.OnProgressChanged -= RefreshTutorialGates; // 新实例上 no-op 兜底
            TutorialProgressManager.Instance.OnProgressChanged += RefreshTutorialGates;
            RefreshTutorialGates();
        }

        private void SwallowToBattle()
            => BattleStageDirector.SwallowToBattleAsync(() => Manager.Show<BattleScreen>()).Forget();
    }
}

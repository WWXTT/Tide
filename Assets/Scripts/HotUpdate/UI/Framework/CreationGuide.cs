using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using Tide.HotUpdate;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace SynergyUI
{
    /// <summary>
    /// 教学五·做卡与卡组·表现层协调（2026-12-13 建）。逻辑在 TutorialCreationFlow（步骤机+宏检查点），
    /// 本类只管三件事：①主菜单入口起步（Start——教学按钮在 NextTutorialId=creation 时分流到本口）；
    /// ②按段切换三个合成界面（首段 Manager.Show 压栈——主菜单留在栈底；段间 Manager.Replace 换栈顶、深度不变；
    /// 于是栈恒为「主菜单→当前界面」，界面自带的「返回」天然回主菜单，不改三个界面的返回语义）；
    /// ③给每个界面挂载聚光灯覆盖层（CreationGuideOverlay，预制体 GuideSpotlight）。
    /// 会话收口两处：ExitToMenu（退出教学钮/整课收尾）与覆盖层销毁（界面被其它途径离开——非拦截步点了
    /// 「返回」、效果库「编辑」跳效果合成器等）都结束会话；存档进度保留，下次主菜单点教学按存档续。
    /// 静态会话态在域重载关闭环境跨 Play 存活——ResetStatics 清（TutorialMaskController 同口径）。
    /// </summary>
    public static class CreationGuide
    {
        /// <summary>聚光灯覆盖层预制体（Assets/Art/Prefab/GuideSpotlight.prefab；YooAsset 地址=文件名）。</summary>
        public const string OverlayPrefabName = "GuideSpotlight";

        private static UIManager _manager;
        private static CreationGuideOverlay _overlay;
        private static int _mountedStage = -1; // 覆盖层所在段号（-1=未挂载）
        private static bool _hooked;

        /// <summary>教学五会话在役（步骤机会话开且覆盖层已挂载）。</summary>
        public static bool Active => TutorialCreationFlow.SessionActive && _overlay != null;

        /// <summary>域重载关闭防跨 Play 残留：清协调态（步骤机侧由 TutorialCreationFlow.ResetStatics 清）。</summary>
        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _manager = null;
            _overlay = null;
            _mountedStage = -1;
            _hooked = false;
        }

        /// <summary>开课入口（主菜单教学按钮）：开课落基线 → 开步骤机会话（按存档定段与步）→ 进对应界面。
        /// 返回 false=无法开课（步骤表缺失/存档已到终态）——已报错，调用方无需再处理。</summary>
        public static bool Start(UIManager manager)
        {
            if (manager == null) return false;
            ExitSession(); // 残留会话清场（幂等）
            _manager = manager;
            TutorialCreationFlow.BeginLesson();
            if (!TutorialCreationFlow.BeginSession())
            {
                Debug.LogError("[CreationGuide] 教学五无法开课：步骤表缺失或存档已到终态"
                               + "（检查 Assets/Configs/TutorialConfig5.json 与 TutorialProgress.json 的 creation 字段）");
                _manager = null;
                return false;
            }
            Hook();
            return EnterStage(TutorialCreationFlow.StageIndex);
        }

        /// <summary>退出教学回主菜单（覆盖层「退出教学」钮/整课收尾共用）：结束会话、拆覆盖层、弹回主菜单。
        /// 存档进度保留（宏检查点 + 解说段续课步），下次开课按存档续。</summary>
        public static void ExitToMenu()
        {
            var manager = _manager;
            ExitSession();
            _manager = null;
            if (manager != null) manager.Back();
        }

        /// <summary>覆盖层销毁回调（CreationGuideOverlay.OnDestroy）：当前覆盖层没了=界面被其它途径离开，
        /// 会话就地收口（进度保留）。换界面期间旧覆盖层的销毁不算（_overlay 已指向新实例或已清）。</summary>
        internal static void NotifyOverlayDestroyed(CreationGuideOverlay overlay)
        {
            if (overlay != null && _overlay == overlay) ExitSession();
        }

        /// <summary>结束会话：退订、步骤机收口、拆覆盖层。不动存档进度。</summary>
        private static void ExitSession()
        {
            Unhook();
            TutorialCreationFlow.EndSession();
            var overlay = _overlay;
            _overlay = null;
            _mountedStage = -1;
            if (overlay != null) UnityEngine.Object.Destroy(overlay.gameObject);
        }

        private static void Hook()
        {
            if (_hooked) return;
            TutorialCreationFlow.OnStepChanged -= OnStepChanged; // 先减后加：域重载关闭环境防重复订阅
            TutorialCreationFlow.OnStepChanged += OnStepChanged;
            TutorialCreationFlow.OnLessonFinished -= OnLessonFinished;
            TutorialCreationFlow.OnLessonFinished += OnLessonFinished;
            _hooked = true;
        }

        private static void Unhook()
        {
            if (!_hooked) return;
            TutorialCreationFlow.OnStepChanged -= OnStepChanged;
            TutorialCreationFlow.OnLessonFinished -= OnLessonFinished;
            _hooked = false;
        }

        /// <summary>步骤机步进：段号没变=原地刷新气泡/聚光灯；段号变了（段末转场确认）=进下一段的界面。</summary>
        private static void OnStepChanged(int stage, int step)
        {
            if (!TutorialCreationFlow.SessionActive || _manager == null) return;
            if (stage != _mountedStage)
            {
                EnterStage(stage);
                return;
            }
            var overlay = _overlay;
            if (overlay != null) overlay.ShowStep();
        }

        /// <summary>整课收尾（最后一段的段末解说确认）：结束会话并回主菜单（落档在检查点③已完成）。</summary>
        private static void OnLessonFinished()
        {
            ExitToMenu();
        }

        /// <summary>进第 stage 段的界面并挂覆盖层。三界面一律按「空白新内容」进屏：先清跨屏会话残留
        ///（ComposerSession/PendingEditCardId——否则上次手动编辑的卡会被当成当前编辑对象）。</summary>
        private static bool EnterStage(int stage)
        {
            var stages = TutorialCreationFlow.GuideSpec?.stages;
            string screenId = stages != null && stage >= 0 && stage < stages.Count ? stages[stage]?.screen : null;
            if (_manager == null || screenId == null) return false;

            _overlay = null; // 旧覆盖层随旧界面销毁——先摘引用，其 OnDestroy 不再当作会话收口
            ComposerSession.Clear();
            CardComposerScreen.PendingEditCardId = null;
            // 首段压栈（主菜单是教学按钮所在屏，留在栈底）；段间切换替换栈顶（深度不变）。
            // 首段不能用 Replace：UIManager.Replace 会把主菜单一并弹掉、栈深变 1，Back 成了空操作——
            // 「退出教学」与界面自带的「返回」都回不了主菜单（2026-12-13 Play 走查实测）
            bool firstStage = _mountedStage < 0;
            UIScreen screen;
            switch (screenId)
            {
                case "effect":
                    screen = firstStage ? _manager.Show<EffectComposerScreen>() : _manager.Replace<EffectComposerScreen>();
                    break;
                case "card":
                    screen = firstStage ? _manager.Show<CardComposerScreen>() : _manager.Replace<CardComposerScreen>();
                    break;
                case "deck":
                    screen = firstStage ? _manager.Show<DeckBuilderScreen>() : _manager.Replace<DeckBuilderScreen>();
                    break;
                default:
                    Debug.LogError($"[CreationGuide] 教学五步骤表：未知界面 id「{screenId}」（检查 TutorialConfig5.json 的 screen）");
                    return false;
            }
            if (screen == null || screen.Root == null)
            {
                Debug.LogError($"[CreationGuide] 界面 {screenId} 进屏失败（预制体缺失）——教学五中断");
                ExitSession();
                return false;
            }
            // 卡牌编辑器实例按类型缓存：上次手动编辑的卡会留在实例里——开课强制回到空白新卡
            var cardScreen = screen as CardComposerScreen;
            if (cardScreen != null) cardScreen.GuideBeginNewCard();

            _mountedStage = stage;
            _overlay = CreationGuideOverlay.Mount(screen.Root, screenId, screen);
            if (_overlay == null)
            {
                Debug.LogError("[CreationGuide] 聚光灯覆盖层挂载失败（GuideSpotlight.prefab 缺失或节点不全）——教学五中断");
                ExitSession();
                return false;
            }
            return true;
        }
    }
}

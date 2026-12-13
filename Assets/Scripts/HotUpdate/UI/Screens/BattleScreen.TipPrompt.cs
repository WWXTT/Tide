using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.AI;
using CardCore.Attribute;
using CardCore.Network;
using CardCore.Serialization;
using GameBoard;
using Tide.HotUpdate;
    using Cysharp.Threading.Tasks;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;
    using TMPro;

namespace SynergyUI
{
    /// <summary>
    /// BattleScreen·提示弹窗：复用 TipPanel 预制体的提示类弹窗（胜局结算/败局重试/投降确认），
    /// 同屏单例、按钮回调经 TaskCompletionSource 回传。类总览见 BattleScreen.cs。
    /// </summary>
    public sealed partial class BattleScreen : UIScreen
    {
        // ======================================== TipPanel 提示弹窗（2026-10-17 定案） ========================================
        // 提示类弹窗（胜局结算/败局重试/投降确认）统一复用 TipPanel 预制体；Region 面板只留给
        // 对局中的目标/效果/模式选择（非提示弹窗不占 Region——用户定案）。

        private GameObject _tipPromptPanel; // 当前提示实例（同屏单例：新提示顶替旧提示）

        private GameObject _tipPanelPrefab; // 惰性加载（TipPanel.prefab——教学导演侧另持一份引用，2026-10-18 拆分）

        private System.Threading.Tasks.TaskCompletionSource<bool?> _tipPromptTcs; // true=btn-ok / false=btn-no / null=未点即清（拆屏/顶替）

        /// <summary>TipPanel 提示弹窗：msg=正文，两键文案运行时填（noText=null 隐藏 btn-no 单键形态）。
        /// 返回 true=确定键、false=第二键；拆屏/被顶替/预制体缺失=null（调用方按取消口径处理）。</summary>
        private async UniTask<bool?> ShowTipPromptAsync(string msg, string okText, string noText)
        {
            if (_tipPanelPrefab == null)
                _tipPanelPrefab = HotUpdateAssets.Load<GameObject>("TipPanel", UiKit.PrefabPath("TipPanel"));
            if (_tipPanelPrefab == null)
            {
                Debug.LogWarning($"[BattleScreen] TipPanel.prefab 加载失败——提示弹窗不可用：{msg}");
                return null;
            }
            CloseTipPrompt();
            var panel = UnityEngine.Object.Instantiate(_tipPanelPrefab, Root, false);
            panel.name = "tip-prompt";
            var rt = panel.transform as RectTransform;
            var msgTmp = UiKit.FindDeep(rt, "msg")?.GetComponent<TMP_Text>();
            if (msgTmp != null) msgTmp.text = msg;
            var tcs = new System.Threading.Tasks.TaskCompletionSource<bool?>();
            BindTipPromptButton(rt, "btn-ok", okText, true, tcs);
            var noBtn = UiKit.FindDeep(rt, "btn-no");
            if (noText == null) noBtn?.gameObject.SetActive(false); // 单键形态
            else BindTipPromptButton(rt, "btn-no", noText, false, tcs);
            _tipPromptPanel = panel;
            _tipPromptTcs = tcs;
            return await tcs.Task;
        }

        /// <summary>提示键接线：文案写按钮 label（TMP 子节点），点击=记结果并关面板。</summary>
        private void BindTipPromptButton(RectTransform panel, string btnName, string text, bool result,
            System.Threading.Tasks.TaskCompletionSource<bool?> tcs)
        {
            var btnT = UiKit.FindDeep(panel, btnName);
            if (btnT == null) return;
            var lbl = btnT.GetComponentInChildren<TMP_Text>(true);
            if (lbl != null) lbl.text = text;
            var button = btnT.GetComponent<Button>();
            if (button != null)
                button.onClick.AddListener(() => { tcs.TrySetResult(result); CloseTipPrompt(); });
        }

        /// <summary>关提示面板（点击收尾/拆屏清理/新提示顶替共用）：未点即关=结果置 null。</summary>
        private void CloseTipPrompt()
        {
            if (_tipPromptPanel != null)
            {
                UnityEngine.Object.Destroy(_tipPromptPanel);
                _tipPromptPanel = null;
            }
            var tcs = _tipPromptTcs;
            _tipPromptTcs = null;
            tcs?.TrySetResult(null);
        }
    }
}

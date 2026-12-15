using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UButton = UnityEngine.UI.Button;

namespace SynergyUI
{
    /// <summary>
    /// 挑战模式界面（2026-10-06）：选卡组 + 选难度（1-9 单值联动）后进战场。
    /// 纯代码屏（PrefabName=null，UiKit 构建）——节点按名稳定（deck-row-*、btn-diff-*、
    /// lbl-preview 等），验证走层级/字符串断言（截图验收禁令口径）。
    /// 难度语义：电脑地牌槽曲线上移 N（封顶 10+N；2026-10-15 基值 7→10，旧「7+N 触顶14」废止）、
    /// 电脑起手 = 起手基值+N（基值现 7：2026-11-15 定案 6→7；GameCore.InitGame 加成参数 +
    /// ResourceCurve.ChallengeLandCurve）；九档全开自由选，战绩落 ChallengeProgressManager。
    /// </summary>
    public sealed class ChallengeScreen : UIScreen
    {
        protected override string RootName => "challenge-screen";

        private UiKit.Scroll _deckList;
        private TMP_Text _preview;
        private readonly Dictionary<int, UButton> _diffButtons = new Dictionary<int, UButton>();
        private readonly Dictionary<string, UButton> _deckRows = new Dictionary<string, UButton>();
        private UButton _randomDeckRow;

        private string _selectedDeckName; // null=随机卡组
        private int _difficulty = 1;

        private const string RandomDeckLabel = "随机卡组";

        protected override void Build()
        {
            Root = UiKit.Screen(RootName, Parent);

            // ---- 顶栏 ----
            var top = UiKit.Row("topbar", Root, spacing: 8f);
            UiKit.Button("btn-back", top, "返回", () => Manager.Back(), width: 72f);
            var title = UiKit.Label("title", top, "挑战模式", UiStyle.HeaderSize, UiStyle.TextPrimary);
            UiKit.Size(title, w: 180f);
            UiKit.Label("subtitle", top, "自选卡组 vs 强化电脑——难度越高，电脑地牌槽与起手越多",
                UiStyle.SmallSize, UiStyle.TextFaint);

            // ---- 卡组选择 ----
            UiKit.Label("deck-header", Root, "选择你的卡组（在「卡组构筑」里保存）", UiStyle.BodySize, UiStyle.TextBody);
            _deckList = UiKit.ScrollColumn("list-decks", Root, spacing: 4f, pad: 4f);
            UiKit.Size(_deckList.Rect, fw: 1f, h: 150f);

            // ---- 难度选择 ----
            var diffHead = UiKit.Row("diff-header", Root, spacing: 8f);
            UiKit.Label("diff-title", diffHead, "难度", UiStyle.BodySize, UiStyle.TextBody);
            // 数值取引擎单源（2026-12-13）：地牌槽封顶=ResourceCurve.StandardCurveCap（表 GameRules.LandCurveCap）、
            // 起手基值=GameCore.OpeningHandSize（表 GameRules.OpeningHandSize）——与 RefreshPreview 同源，改表即同步。
            UiKit.Label("diff-note", diffHead,
                $"电脑：地牌槽上限 {ResourceCurve.StandardCurveCap}+N · 起手 {GameCore.OpeningHandSize}+N（N=难度）",
                UiStyle.SmallSize, UiStyle.TextFaint);
            var diffRow = UiKit.Row("diff-row", Root, spacing: 6f);
            for (int d = 1; d <= ChallengeProgressManager.MaxDifficulty; d++)
            {
                var captured = d;
                var btn = UiKit.MiniButton($"btn-diff-{captured}", diffRow, captured.ToString(),
                    () => SelectDifficulty(captured), width: 34f);
                _diffButtons[captured] = btn;
            }

            // ---- 预览与开战 ----
            _preview = UiKit.Label("lbl-preview", Root, "", UiStyle.BodySize, UiStyle.TextBody);
            UiKit.Size(_preview, fw: 1f);
            UiKit.Button("btn-start", Root, "开战", OnStart, bg: UiStyle.BtnPrimary, width: 200f);
        }

        public override void OnEnter()
        {
            RefreshDeckList();
            SelectDifficulty(1);
        }

        // ======================================== 卡组列表 ========================================

        private void RefreshDeckList()
        {
            ClearChildren(_deckList.Content);
            _deckRows.Clear();
            _randomDeckRow = null;

            // 随机卡组行（缺省选中——无存档卡组时的唯一选项）
            MakeDeckRow(RandomDeckLabel, null);
            // 2026-10-22 三套主题卡组迁教学：列表=玩家存档 + 只读预组（DeckCatalog 合并口；
            // 预组名后带「·预组」仅展示，点选仍用 deck.name）。
            foreach (var deck in DeckCatalog.LoadAll())
            {
                if (deck == null || string.IsNullOrEmpty(deck.name)) continue;
                MakeDeckRow(DeckCatalog.DisplayNameOf(deck), deck);
            }
            SelectDeck(_selectedDeckName); // 保持上次选择（缺失回落随机）
        }

        /// <summary>卡组行（含张数；行点击=选中，Outline 高亮）。
        /// 2026-10-16 全局对齐：不可用口径=断链/形状/违色任一（DeckCompositionValidator.UnusableTag
        /// 单源）——开战本就回落随机，选前可见。</summary>
        private void MakeDeckRow(string displayName, DeckData deck)
        {
            var row = UiKit.Row($"deck-row-{Sanitize(displayName)}", _deckList.Content, spacing: 8f, pad: 6f);
            UiKit.BgRow(row);
            UiKit.Size(row, h: 34f);
            var name = UiKit.Label("name", row, displayName, UiStyle.BodySize, UiStyle.TextBody);
            UiKit.Size(name, fw: 1f);
            var tag = deck != null ? DeckCompositionValidator.UnusableTag(deck) : "";
            UiKit.Label("meta", row,
                deck?.cardIds != null
                    ? DeckCountText(deck) + (tag.Length > 0 ? "·" + tag : "")
                    : "30 张随机",
                UiStyle.SmallSize, tag.Length > 0 ? UiStyle.DotRed : UiStyle.TextFaint);

            var rowBtn = row.gameObject.AddComponent<Button>();
            rowBtn.transition = Selectable.Transition.None;
            rowBtn.targetGraphic = row.GetComponent<Image>();
            rowBtn.onClick.AddListener(() => SelectDeck(deck?.name)); // 随机行传 null

            if (deck == null)
                _randomDeckRow = rowBtn;
            else
                _deckRows[deck.name] = rowBtn;
        }

        /// <summary>卡组张数文案（2026-10-22 额外区配套）：正卡数+衍生物M——模板卡开局摘额外区不计张数。
        /// P9b：模板自 tokenCardIds 取（旧档读取时已规范化迁出 cardIds）。</summary>
        private static string DeckCountText(DeckData deck)
        {
            int main = deck?.cardIds?.Count ?? 0;
            int tokens = deck?.tokenCardIds?.Count ?? 0;
            return tokens > 0 ? $"{main} 张+衍生物{tokens}" : $"{main} 张";
        }

        private void SelectDeck(string deckName)
        {
            if (deckName != null && !_deckRows.ContainsKey(deckName)) deckName = null;
            _selectedDeckName = deckName;
            foreach (var kv in _deckRows)
                Highlight(kv.Value, kv.Key == deckName);
            if (_randomDeckRow != null)
                Highlight(_randomDeckRow, deckName == null);
            RefreshPreview();
        }

        // ======================================== 难度 ========================================

        private void SelectDifficulty(int d)
        {
            _difficulty = Mathf.Clamp(d, 1, ChallengeProgressManager.MaxDifficulty);
            foreach (var kv in _diffButtons)
                Highlight(kv.Value, kv.Key == _difficulty);
            RefreshPreview();
        }

        private void RefreshPreview()
        {
            var progress = ChallengeProgressManager.Instance;
            string deckText = _selectedDeckName ?? RandomDeckLabel;
            // 2026-12-13 修正：此前这里写死 7+N / 6+N（2026-11-15 之前的旧基值，与上方说明行自相矛盾）
            // ——改取引擎单源：电脑地牌槽封顶=ResourceCurve.StandardCurveCap+N（ChallengeLandCurve），
            // 起手=GameCore.OpeningHandSize+N（InitGame 的 p2ExtraOpeningDraws）。
            _preview.text = $"卡组：{deckText}　难度 {_difficulty}：电脑地牌槽上限 {ResourceCurve.StandardCurveCap + _difficulty}、起手 {GameCore.OpeningHandSize + _difficulty} 张"
                + $"（战绩 {progress.RecordText(_difficulty)}）";
        }

        // ======================================== 开战 ========================================

        private void OnStart()
        {
            List<CardData> deck = null;
            string skillCardId = null; // 玩家卡组的英雄技能标记（2026-10-07 卡牌化；随机兜底=null）
            int skillEffectIndex = 0;
            List<DeckTokenBinding> tokenBindings = null; // P9b 衍生物槽绑定（随机兜底=null）
            if (_selectedDeckName != null)
            {
                var data = DeckCatalog.Load(_selectedDeckName); // 玩家存档 / 只读预组（2026-10-22）
                // 2026-10-16 全局对齐：构成校验未过（断链/形状/违色）与缺卡/张数不足同判不可用
                bool usable = data?.cardIds != null && DeckCompositionValidator.Usable(data);
                if (usable)
                    deck = DeckTokenSupport.BuildCardList(data); // P9b：含衍生物区模板（落额外区）
                if (deck == null || deck.Count < GameCore.OpeningHandSize)
                {
                    TideLog.Warn($"[ChallengeScreen] 卡组 {_selectedDeckName} 不可用" +
                        $"（{(usable ? "缺卡/张数不足" : "构成校验未过——断链/形状/违色")}）——回落随机卡组");
                    deck = null;
                }
                else
                {
                    skillCardId = data.skillCardId;
                    skillEffectIndex = data.skillEffectIndex;
                    if (data.tokenBindings != null && data.tokenBindings.Count > 0)
                        tokenBindings = data.tokenBindings;
                }
            }

            BattleEntry.Mode = BattleMode.Challenge;
            BattleEntry.StagedOpening = false; // 挑战=立即启动（2026-10-19 防普通局五段开场旗标残留串模式）
            BattleEntry.DummyTest = false;     // 同上清残留（防上次木桩局劫持挑战开局分支）
            BattleEntry.ChallengeDifficulty = _difficulty;
            BattleEntry.ChallengeDeck = deck; // null=StartLocalFan 兜底随机
            BattleEntry.ChallengeSkillCardId = skillCardId;
            BattleEntry.ChallengeSkillEffectIndex = skillEffectIndex;
            BattleEntry.ChallengeTokenBindings = tokenBindings; // P9b：与 ChallengeDeck 成对消费
            BattleStageDirector.EnterBattleAsync(() => Manager.Show<BattleScreen>()).Forget();
        }

        // ======================================== 小件 ========================================

        /// <summary>选中高亮：Outline 开关（DeckBuilderScreen 过滤 chip 同口径）。</summary>
        private static void Highlight(UButton btn, bool active)
        {
            if (btn == null) return;
            var ol = btn.GetComponent<Outline>();
            if (active && ol == null)
            {
                ol = btn.gameObject.AddComponent<Outline>();
                ol.effectColor = UiStyle.TextPrimary;
                ol.effectDistance = new Vector2(1.5f, -1.5f);
            }
            if (ol != null) ol.enabled = active;
        }

        /// <summary>节点名安全化（中文卡组名直接可用；只清路径非法字符）。</summary>
        private static string Sanitize(string name)
        {
            return string.IsNullOrEmpty(name) ? "空" : name.Replace('/', '_').Replace('\\', '_');
        }

        /// <summary>清空容器直系子节点（DeckBuilderScreen 同款幂等清理）。</summary>
        private static void ClearChildren(RectTransform container)
        {
            if (container == null) return;
            for (int i = container.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(container.GetChild(i).gameObject);
        }
    }
}

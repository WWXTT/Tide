using CardCore;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 主题常量（2026-10-01 UITK→UGUI 全量替换，最初自旧 USS 深色主题提取；**2026-12-09 整体切到资源包
    /// UltimateCleanGUIPack「Modern Dark」配色**——EffectUI 试点换皮定案后并回统一取色，覆盖全部代码生成 UI）。
    ///
    /// 口径：
    /// - 界面底/边/钮/文字/强调色一律取 Modern Dark 主题色，十六进制写在行尾注释（同名注释=主题里的用途）。
    /// - 主题只给四档文字、四档蓝，这里的语义档位更多：标「派生」的是由主题色插值/提亮得到的中间档
    ///   （深底上的次要文字、战报行、校验字要可读，不能用主题的深色字 #3D4D65）。
    /// - **元素色（Dot*/ManaBlock*）不随换肤改动**：它们是游戏五元素的标识色，与烘焙资产（DeckUI 色点）和
    ///   战场地牌锁色环同值，资源包没有这层语义。
    /// - 各屏预制体里烘焙的颜色不经过这里——尚未换肤的屏幕仍是旧的灰系烘焙色（推广按 EffectUI 配方：
    ///   同主题色 + 资源包圆角/图标）。
    /// </summary>
    public static class UiStyle
    {
        // ---------- 背景（主题面层由深到浅：屏幕 #132541 → 内嵌 #1C2A41 → 卡 #212E43 → 行 #2B3C57） ----------
        public static readonly Color ScreenBg = Rgb(19, 37, 65);     // #132541 .screen（主题最深面）
        public static readonly Color PanelBg = Rgb(37, 56, 89);      // #253859 .panel / .battle-zone
        public static readonly Color ListBg = Rgb(28, 42, 65);       // #1C2A41 .list / .card-row / .battle-log
        public static readonly Color RowBg = Rgb(33, 46, 67);        // #212E43 .list-row
        public static readonly Color RowHoverBg = Rgb(43, 60, 87);   // #2B3C57 .list-row:hover
        public static readonly Color CellBg = Rgb(28, 42, 65);       // #1C2A41 .hex-cell
        public static readonly Color SlotBg = Rgb(33, 46, 67);       // #212E43 卡牌占位槽
        public static readonly Color FieldBg = Rgb(64, 90, 125);     // #405A7D 输入框底

        // ---------- 边框 ----------
        public static readonly Color Border = Rgb(56, 85, 125);        // #38557D .panel border
        public static readonly Color BorderOpponent = Rgb(179, 35, 73); // 派生：资源包红 #EF2F61 压深 25%
        public static readonly Color BorderSelf = Rgb(0, 111, 213);     // #006FD5 渐变钮蓝（起点色）
        public static readonly Color SelectedRowBg = Rgb(52, 83, 125);  // #34537D .list-row--selected（弹层蓝——比悬停行亮一档，两者可区分）

        // ---------- 按钮 ----------
        public static readonly Color BtnBg = Rgb(64, 90, 125);           // #405A7D .btn（主题标准钮）
        public static readonly Color BtnPrimary = Rgb(0, 139, 226);      // #008BE2 .btn--primary
        public static readonly Color BtnPrimaryHover = Rgb(57, 126, 224); // #397EE0 主题滑条柄蓝（主蓝提亮档）
        public static readonly Color BtnDanger = Rgb(239, 47, 97);       // #EF2F61 .btn--danger
        public static readonly Color White = new Color(1f, 1f, 1f, 1f);

        // ---------- 文本（主题四档 #FFFFFF / #EBEFF3 / #C9D3DF / #ADB9C9；Faint/Hint 为派生的更深两档） ----------
        public static readonly Color TextPrimary = Rgb(255, 255, 255);  // .screen__title
        public static readonly Color TextBody = Rgb(235, 239, 243);     // #EBEFF3 .btn / .list-row__name
        public static readonly Color TextSecondary = Rgb(201, 211, 223);// #C9D3DF .panel__header
        public static readonly Color TextDim = Rgb(173, 185, 201);      // #ADB9C9 .battle-meta
        public static readonly Color TextFaint = Rgb(154, 172, 194);    // #9AACC2 派生 .screen__subtitle
        public static readonly Color TextHint = Rgb(138, 155, 179);     // #8A9BB3 派生 .hint（EffectUI 的 tpl-hint 模板烘焙同值）
        public static readonly Color ToastGreen = Rgb(3, 189, 91);      // #03BD5B .toast（主题绿）
        public static readonly Color ErrorRed = Rgb(255, 107, 139);     // #FF6B8B 派生：主题红 #EF2F61 提亮——校验/败局红字与败局色点（深底上红字要可读；纯色底用 BtnDanger）
        public static readonly Color DescStrip = Rgb(143, 211, 255);    // #8FD3FF 派生：主蓝提亮 .desc-strip

        // ---------- 战报/强调（语义行色相取主题红/蓝/绿，深底上用提亮档） ----------
        public static readonly Color LogBase = Rgb(173, 185, 201);    // #ADB9C9 .log-line
        public static readonly Color LogTurn = Rgb(127, 203, 255);    // #7FCBFF .log-line--turn（主蓝提亮）
        public static readonly Color LogCombat = Rgb(255, 138, 163);  // #FF8AA3 .log-line--combat（主题红提亮）
        public static readonly Color LogSystem = Rgb(63, 207, 124);   // #3FCF7C .log-line--system（主题绿提亮）
        public static readonly Color LogEffect = Rgb(111, 219, 158);  // #6FDB9E .log-line--effect 淡绿（效果发动/结算）
        public static readonly Color LogCard = Rgb(154, 172, 194);    // #9AACC2 .log-line--card 灰（卡的打出/放置）
        public static readonly Color LogPhase = Rgb(138, 155, 179);   // #8A9BB3 .log-line--phase 阶段分段（暗灰，让位于内容行）
        public static readonly Color AccentBlue = Rgb(0, 139, 226);   // #008BE2 主题蓝
        public static readonly Color BarFill = Rgb(0, 139, 226);      // 统计曲线柱（2026-10-23 deck-ui-plan §2 定案——替 DeckBuilder 旧硬编码柱色；柱底色烘焙在 tpl-stat-bar）

        // ---------- 色点（USS 提亮版——深底上小圆点需加饱和；2026-12-09 换肤不改：元素标识色） ----------
        public static readonly Color DotRed = Rgb(232, 82, 82);
        public static readonly Color DotBlue = Rgb(84, 138, 242);
        public static readonly Color DotGreen = Rgb(74, 200, 108);
        public static readonly Color DotGray = Rgb(148, 154, 166);
        public static readonly Color DotBorder = new Color(0.92f, 0.94f, 0.96f, 0.45f);

        // ---------- 元素色块（2026-10-24 七组配色定案：CostSquares 费用块底色与战场3D 地牌锁色环共用单源） ----------
        // Dot* 是深底小圆点的提亮饱和版——作大块底/常驻发光环时高饱和刺眼，且白字承数字对比不足
        // （对 DotGreen 仅约 2.2:1）；本组=同语义深调压饱和色，五组色相保持可辨。
        // 任意=万能货币鎏金压深档（战斗侧槽位专用——费用不使用 Any）。
        // 白/黑两组的色点与色块字段（Dot/ManaBlock 共四个）已随 2026-10-29 P4 色序清尾删除
        //（白/黑 ManaType 席位 2026-10-28 P2 删后全仓零引用）。
        public static readonly Color ManaBlockGray = Rgb(98, 104, 118);
        public static readonly Color ManaBlockRed = Rgb(172, 64, 64);
        public static readonly Color ManaBlockBlue = Rgb(62, 104, 170);
        public static readonly Color ManaBlockGreen = Rgb(56, 122, 78);
        public static readonly Color ManaBlockAny = Rgb(160, 120, 48);

        /// <summary>ManaType → 元素色块底色（2026-10-29 P4 后五组=四色+任意；灰及未来扩色回退灰组）。</summary>
        public static Color ManaBlockColor(ManaType m) => m switch
        {
            ManaType.Red => ManaBlockRed,
            ManaType.Blue => ManaBlockBlue,
            ManaType.Green => ManaBlockGreen,
            ManaType.Any => ManaBlockAny,
            _ => ManaBlockGray,
        };

        // ---------- 遮罩 ----------
        public static readonly Color OverlayDim = new Color(10f / 255f, 12f / 255f, 13f / 255f, 0.72f); // #0A0C0D 主题阴影色

        // ---------- 效果合成（2026-10-02 自 EffectComposerScreen 散落字面量归并） ----------
        public static readonly Color ChipActiveBg = Rgb(0, 139, 226);     // #008BE2 模式 chip 选中底
        public static readonly Color ChipActiveText = Rgb(255, 255, 255); // chip 选中字（白）
        public static readonly Color ChipActiveEdge = Rgb(111, 183, 242); // #6FB7F2 派生：主蓝提亮 chip 选中描边
        // 未选 chip（2026-12-09 新增）：开关型 chip 未选时用主题卡色——比标准钮 #405A7D 深一档，才与选中蓝形成开/关对比；
        // EffectUI 的 mode-* 烘焙同值（编辑器预览与运行一致）。
        public static readonly Color ChipBg = Rgb(43, 60, 87);            // #2B3C57 未选 chip 底
        public static readonly Color ChipText = Rgb(201, 211, 223);      // #C9D3DF 未选 chip 字（次级字色）
        public static readonly Color DropSlotBg = new Color(43f / 255f, 60f / 255f, 87f / 255f, 0.68f); // 原子槽底（#2B3C57@0.68，与 EffectUI slot 烘焙同值）
        public static readonly Color DropSlotEdge = Rgb(56, 85, 125);    // #38557D 原子槽边
        public static readonly Color SlotTrunkEdge = Rgb(72, 115, 167);  // #4873A7 主题滚动条柄蓝——自由分支主干槽边
        public static readonly Color SlotRewardEdge = Rgb(62, 174, 116); // #3EAE74 派生：主题绿压深——奖励槽边
        public static readonly Color ErrorText = Rgb(255, 122, 150);     // #FF7A96 派生：主题红提亮——校验红字
        public static readonly Color DescStripBg = new Color(52f / 255f, 83f / 255f, 125f / 255f, 0.92f); // #34537D@0.92
        public static readonly Color DescStripBorder = Rgb(69, 105, 148);// #456994

        // ---------- 字号 ----------
        public const int TitleSize = 28;    // .screen__title
        public const int SubtitleSize = 14; // .screen__subtitle
        public const int BodySize = 14;     // .btn
        public const int HeaderSize = 16;   // .panel__header
        public const int SmallSize = 12;    // .list-row__meta
        public const int MiniSize = 11;     // .battle-card__name
        public const int TinySize = 10;     // .land-tokens

        // ---------- 尺寸 ----------
        public const float Pad = 16f;       // .screen padding
        public const float BtnHeight = 36f; // .btn
        public const float MiniBtnHeight = 26f;
        public const float RowHeight = 40f; // .list-row
        public const float FieldHeight = 32f;

        private static Color Rgb(int r, int g, int b) =>
            new Color(r / 255f, g / 255f, b / 255f, 1f);
    }
}

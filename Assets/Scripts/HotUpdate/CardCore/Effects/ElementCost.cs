using System;
using System.Collections.Generic;
using System.Text;

namespace CardCore
{
    /// <summary>
    /// 费用的全链唯一表示（2026-10-04 定案：**位置数组**，下标 = ManaType 枚举序号）。
    ///
    /// 下标序 = 现行枚举序 [灰,红,蓝,绿]（Gray=0 … Green=3，共 4 位）。2026-12-25 定稿版：彩元素
    ///（Any，旧序号 4）彻底移除，`ElementCost` 由内部五位收缩为四位。旧档读入迁移：长度 5 → 取前 4
    ///（旧 Any 位非零记 Warn 后丢弃）；长度 6/7（2026-10-28 P2 前）→ 取 old[0..3]，白/黑位（old[4]/old[5]）
    /// 非零记 Error、旧 Any 位（old[6]）非零记 Warn，一律丢弃。例：碾压红3 = [0,3,0,0]。
    ///
    /// 落盘形态统一为 float 位置数组（原子表 ManaList / Cards.json costList / Effects.json cost 同款）；
    /// 边界适配（FromLegacyDict/ToLegacyDict）供网络快照、事件 DTO 等仍持 Dictionary&lt;int,float&gt;
    /// 的内部传输结构过渡使用——核心链路（原子表→推导→卡 Cost→支付入口→UI 数据源）一律本类型。
    /// </summary>
    public sealed class ElementCost
    {
        /// <summary>数组长度 = ManaType 成员数（扩缩色只改枚举，这里自动跟随；现行 = 4）。</summary>
        public static readonly int Length;

        /// <summary>旧枚举序位（迁移读入用）：白/黑退役前的席位号 4/5、Any 退役前席位号 4——永久留空不回收。</summary>
        public const int RetiredWhiteSlot = 4;
        public const int RetiredBlackSlot = 5;
        /// <summary>旧 Any（彩元素）在五位数组里的席位号（2026-12-25 退役）。</summary>
        public const int RetiredAnySlot = 4;

        static ElementCost()
        {
            Length = Enum.GetValues(typeof(ManaType)).Length;
        }

        /// <summary>位置数组本体（只读引用；内容可变——累加/缩放原地改）。</summary>
        public readonly float[] v;

        public ElementCost()
        {
            v = new float[Length];
        }

        /// <summary>从位置数组构建（null → 空费用）。2026-12-25 定稿版迁移：
        /// 长度 ≤4 → 补零到 4；长度 5（旧含 Any 位）→ 取前 4，old[4]（Any）非零记 Warn 丢弃；
        /// 长度 6/7（更旧档）→ 取 old[0..3]，白/黑位非零记 Error、旧 Any 位（old[6]）非零记 Warn，一律丢弃；
        /// 其它长度 → Error + 置零。</summary>
        public ElementCost(float[] source)
        {
            v = new float[Length];
            if (source == null) return;
            switch (source.Length)
            {
                case int n when n >= 0 && n <= Length:
                    // 现行 4 位或更短：补零
                    for (int i = 0; i < n; i++) v[i] = source[i];
                    break;
                case 5:
                    // 旧五位 [灰,红,蓝,绿,任意] → 取前 4；Any 位非零=旧档彩元素份额（已退役）
                    if (source[RetiredAnySlot] != 0f)
                        TideLog.Warn($"[ElementCost] 旧 5 位位置数组含任意份额 {source[RetiredAnySlot]}——彩元素已退役（2026-12-25），丢弃");
                    for (int i = 0; i < Length; i++) v[i] = source[i];
                    break;
                case 6:
                case 7:
                    // 更旧档 [灰,红,蓝,绿,白,黑,(任意)] → 只取四色
                    WarnRetiredSlots(source);
                    for (int i = 0; i < 4; i++) v[i] = source[i];
                    if (source.Length > 6 && source[6] != 0f)
                        TideLog.Warn($"[ElementCost] 旧 {source.Length} 位位置数组含任意份额 {source[6]}——彩元素已退役（2026-12-25），丢弃");
                    break;
                default:
                    TideLog.Error($"[ElementCost] 位置数组长度 {source.Length} 非法（合法 0~7），已置零");
                    break;
            }
        }

        private static void WarnRetiredSlots(float[] source)
        {
            if (source[RetiredWhiteSlot] != 0f || source[RetiredBlackSlot] != 0f)
                TideLog.Error($"[ElementCost] 旧 {source.Length} 长位置数组含白/黑份额 " +
                              $"[白={source[RetiredWhiteSlot]},黑={source[RetiredBlackSlot]}]——席位已退役（2026-10-28），" +
                              "按 0 处理丢弃（无兼容层）");
        }

        /// <summary>单色便捷构造（如兜底行 Gray1）。</summary>
        public static ElementCost FromValue(ManaType color, float amount)
        {
            var c = new ElementCost();
            c.v[(int)color] = amount;
            return c;
        }

        public float this[ManaType m]
        {
            get => v[(int)m];
            set => v[(int)m] = value;
        }

        /// <summary>各色份额合计（原 TotalUnitCost 口径）。</summary>
        public float Total
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < Length; i++) sum += v[i];
                return sum;
            }
        }

        public bool IsZero
        {
            get
            {
                for (int i = 0; i < Length; i++)
                    if (v[i] != 0f) return false;
                return true;
            }
        }

        /// <summary>首个非零色（序数序，确定性——原 ManaList[0] 首项语义的替身）；全零 = Gray。</summary>
        public ManaType PrimaryColor
        {
            get
            {
                for (int i = 0; i < Length; i++)
                    if (v[i] != 0f) return (ManaType)i;
                return ManaType.Gray;
            }
        }

        /// <summary>序数序非零色枚举——显示/遍历的统一口径（取代字典插入序的旧不稳定口径）。</summary>
        public IEnumerable<ManaType> NonzeroColors()
        {
            for (int i = 0; i < Length; i++)
                if (v[i] != 0f) yield return (ManaType)i;
        }

        public ElementCost Clone()
        {
            var c = new ElementCost();
            Array.Copy(v, c.v, Length);
            return c;
        }

        /// <summary>原地累加另一份费用（桶聚合用）。</summary>
        public void Add(ElementCost other)
        {
            if (other == null) return;
            for (int i = 0; i < Length && i < other.v.Length; i++) v[i] += other.v[i];
        }

        /// <summary>原地缩放（比例拆分用）。</summary>
        public void Scale(float factor)
        {
            for (int i = 0; i < Length; i++) v[i] *= factor;
        }

        // ---- 边界适配（过渡）：网络快照/事件等仍持字典的内部结构 ----

        /// <summary>旧字典表示 → 位置数组（键=枚举 int；越界键忽略）。</summary>
        public static ElementCost FromLegacyDict(Dictionary<int, float> dict)
        {
            var c = new ElementCost();
            if (dict == null) return c;
            foreach (var kv in dict)
                if (kv.Key >= 0 && kv.Key < Length)
                    c.v[kv.Key] = kv.Value;
            return c;
        }

        /// <summary>位置数组 → 旧字典表示（只含非零项——装载形态口径）。</summary>
        public Dictionary<int, float> ToLegacyDict()
        {
            var dict = new Dictionary<int, float>();
            for (int i = 0; i < Length; i++)
                if (v[i] != 0f)
                    dict[i] = v[i];
            return dict;
        }

        /// <summary>计价内部桶（枚举键字典）→ 位置数组（越界键忽略）。</summary>
        public static ElementCost FromColorDict(Dictionary<ManaType, float> dict)
        {
            var c = new ElementCost();
            if (dict == null) return c;
            foreach (var kv in dict)
                c.v[(int)kv.Key] = kv.Value;
            return c;
        }

        /// <summary>位置数组 → 枚举键 int 字典（只含非零项；黑白获得/退款等 int 消费口）。</summary>
        public Dictionary<ManaType, int> ToColorDictInt()
        {
            var dict = new Dictionary<ManaType, int>();
            for (int i = 0; i < Length; i++)
                if (v[i] != 0f)
                    dict[(ManaType)i] = (int)v[i];
            return dict;
        }

        /// <summary>序数序无损文本（R 往返格式，invariant）——日志/断言/**指纹哈希**共用口径。</summary>
        public string DebugText()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < Length; i++)
            {
                if (v[i] == 0f) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append((ManaType)i).Append(':').Append(v[i].ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            }
            return sb.Length > 0 ? sb.ToString() : "0";
        }

        public override string ToString() => DebugText();
    }

    /// <summary>ManaType 中文名与反查（2026-10-06 单一来源定案）：原子表 Tags 表色追加/
    /// ElementAffinity 色名扫描/UI ColorFilter 共用。既有四处展示映射（ElementAffinity.GetColorName
    /// 的 Gray=「通用」、ColorFilter/GameActions/HeroSkillSystem 的「灰」）属各自展示语境不强制归一——
    /// **表列词表统一用本表的「灰」**。</summary>
    public static class ManaTypeNames
    {
        /// <summary>中文名（下标=枚举序 [灰,红,蓝,绿]；白/黑随 2026-10-28 P2 退役、「任意」随 2026-12-25
        /// 定稿版彩元素移除而删——TryParseZh 反查「白」「黑」「任意」均返回 false，不再静默落旧席位）。
        /// 2026-11-05 定案：展示色名=本色名 灰/红/蓝/绿——旧主题词 火/水/植物 废弃
        /// （TryParseZh 反查旧词返回 false，主题词只存在于卡名/文案语境）。</summary>
        private static readonly string[] ZhNames =
        {
            "灰", // Gray
            "红", // Red
            "蓝", // Blue
            "绿", // Green
        };

        /// <summary>中文名（越界回退枚举名）。</summary>
        public static string ZhNameOf(ManaType m)
        {
            int i = (int)m;
            return i >= 0 && i < ZhNames.Length ? ZhNames[i] : m.ToString();
        }

        /// <summary>中文反查（词表外返回 false——不静默落灰）。</summary>
        public static bool TryParseZh(string name, out ManaType m)
        {
            m = default;
            if (string.IsNullOrEmpty(name)) return false;
            int i = Array.IndexOf(ZhNames, name.Trim());
            if (i < 0) return false;
            m = (ManaType)i;
            return true;
        }
    }
}

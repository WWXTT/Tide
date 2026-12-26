using CardCore;
using CardCore.Attribute;

namespace CardCore.Editor
{
    /// <summary>2026-12-26：Editor 验证夹具的旧「横置」API 兼容层——2026-12-25 体力规则把生物横置改为**体力消耗/力竭**
    /// （旧 Tap/TapEvent/IsTapped/Untap/ShouldTap/SleepFreezeUntapBlockRule 全部退役）。仅 Editor 验证代码使用（不改运行时语义）：
    /// IsTapped=力竭（体力 0）；Tap=耗 1 体；Untap=恢复满体。</summary>
    internal static class VerifierTapCompat
    {
        internal static bool IsTapped(this Card card) => StaminaRules.IsExhausted(card);

        internal static bool IsTapped(this Entity entity) => entity is Card c && StaminaRules.IsExhausted(c);

        internal static bool Tap(this Card card) => StaminaRules.SpendStamina(card, 1, "验证夹具：横置→耗体 1");

        internal static bool Untap(this Card card)
        {
            StaminaRules.RestoreToFull(card);
            return true;
        }
    }
}

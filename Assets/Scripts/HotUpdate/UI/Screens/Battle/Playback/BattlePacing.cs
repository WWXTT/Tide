using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 播放时间配置表（2026-12-13 用户定案：动画表现基本做完，播放等待时间改由一张表统一控制）。
    /// 战斗播放器 <see cref="BattlePlayhead"/> 的全部节拍数值只在本表：帧后节拍按「本帧出了什么事件」查行，
    /// 首帧导拍 / 轮末链消散延迟 / 联机积压阈值 / 全局倍率同表。
    ///
    /// **只管播放器等多久**，不含三类时间：
    /// ① 演出自身的动画/粒子时长（各 Fx 实现内，如 UnitActivateTuning、编舞器攻击节拍）；
    /// ② AI 节奏（SimpleAI 动作间最小间隔 / 出牌舞台——规则层程序集，且在方案文档「明确不动」范围内）；
    /// ③ 教学导演自己的等待。看门狗（15s 无进展强收）是安全闸，不进表、不乘倍率。
    ///
    /// 热调口径（同 UnitActivateTuning）：static 字段，Play 中 execute_code 直改即时生效——播放器每次用值时读表，
    /// 在途的对局下一帧就按新值走。例：SynergyUI.BattlePacing.Empty.LiveMs = 200; / SynergyUI.BattlePacing.Scale = 0.5f;
    /// 满意后把值写回此处缺省；SynergyUI.BattlePacing.Describe() 读回当前全表。
    ///
    /// 表不进剧本：<see cref="BattleFilm"/> 只记演出指令（<see cref="BattleFxOp"/>），节拍一直是播放器的事——
    /// 改表不影响旧剧本回放；回放与联机共用快列。缺省值 = 建表前播放器内写死的原值（本地实时 900 / 快列 350 /
    /// 导拍 600 / 联机积压 6 / 链消散 350），即建表当刻播放行为零变化。
    /// </summary>
    public static class BattlePacing
    {
        /// <summary>一行的两列（毫秒）。</summary>
        public struct Beat
        {
            /// <summary>本地实时列（人机 / 本地对局的 LiveData）。</summary>
            public int LiveMs;
            /// <summary>快列：回放与联机共用（复盘快进 / 联机低延迟）。</summary>
            public int FastMs;

            public Beat(int liveMs, int fastMs) { LiveMs = liveMs; FastMs = fastMs; }
        }

        // ======================================== 全局 ========================================

        /// <summary>全局倍率：乘在本表全部节拍上（帧后节拍 / 导拍 / 链消散延迟）。1=原速；0=只等演出收束、帧间不停；
        /// 小于 0 按 0。只缩放播放器的等待，不缩放演出动画本身（动画时长在各 Fx 实现内），也不缩放 AI 节奏
        ///（SimpleAI 的动作间最小间隔不受本倍率影响——倍率调得很小时 AI 回合仍受它兜底）。</summary>
        public static float Scale = 1f;

        /// <summary>首帧导拍（本地实时）：每次回放会话首帧前先停这么久——先看清链堆叠再开演。0=直开。</summary>
        public static int LeadMs = 600;

        /// <summary>首帧导拍（联机）：缺省 0=低延迟直开。</summary>
        public static int NetLeadMs = 0;

        /// <summary>联机积压压缩阈值：播放队列积压帧数超过它，当前帧就不加帧后节拍（追帧，防演出越落越远）。
        /// 最小按 1。本地实时不压缩。</summary>
        public static int NetBacklogSkip = 6;

        /// <summary>轮末链消散延迟：结算轮收尾后连锁链高亮再留这么久才消散（期间新轮激活则取消消散）。</summary>
        public static int DissolveLingerMs = 350;

        // ======================================== 帧后节拍行 ========================================
        // 一帧「等演出收束」之后再停多久 = 本帧事件行的值。帧级两行 + 演出指令逐项一行（行名 = BattleFxKind 成员名）。
        // 攻击步取 Attack 行；其余步有演出指令就取所选列数值最大的一行（最需要停留的事件决定这一步的停顿），
        // 一条都没有才取 Empty 行；负值按 0。

        /// <summary>无演出步：本帧没有任何计入的演出指令——状态动作 / 阶段窗口 / 守卫宣言 / 纯局面帧。
        /// 看不见变化却每步都停的拖沓感归这一行。</summary>
        public static Beat Empty = new Beat(900, 350);

        /// <summary>攻击步（BattleFrame.IsAttack）：走位 / 出招 / 命中 / 退场整段战斗演出之后的停顿。</summary>
        public static Beat Attack = new Beat(900, 350);

        /// <summary>效果伤害（非战斗）。</summary>
        public static Beat Damage = new Beat(900, 350);

        /// <summary>回复。</summary>
        public static Beat Heal = new Beat(900, 350);

        /// <summary>效果飞行（效果无效 / 不适用时的发动飞行）。</summary>
        public static Beat Flight = new Beat(900, 350);

        /// <summary>效果死亡演出（碎裂 + 消灭族飞行）。死亡预持 DeathHold 不单列行——它只是预持票不是演出，
        /// 死亡步的停顿调本行。</summary>
        public static Beat Death = new Beat(900, 350);

        /// <summary>入场粒子汇聚（打出入场 / 轻入场）。</summary>
        public static Beat Arrival = new Beat(900, 350);

        /// <summary>扣费粒子。</summary>
        public static Beat Paid = new Beat(900, 350);

        /// <summary>疲劳受击。</summary>
        public static Beat Fatigue = new Beat(900, 350);

        /// <summary>属性指示物浮字。</summary>
        public static Beat CounterFloat = new Beat(900, 350);

        /// <summary>赋予指示物爆发粒子。</summary>
        public static Beat CounterBurst = new Beat(900, 350);

        /// <summary>赋予关键词爆发粒子。</summary>
        public static Beat KeywordBurst = new Beat(900, 350);

        /// <summary>诅咒 / 祝福牌库标记。</summary>
        public static Beat DeckMark = new Beat(900, 350);

        /// <summary>拼抢结果浮字。</summary>
        public static Beat Clash = new Beat(900, 350);

        /// <summary>运势掷骰浮字。</summary>
        public static Beat LuckRoll = new Beat(900, 350);

        /// <summary>阶段播报（HUD 阶段格）。</summary>
        public static Beat PhaseAnnounce = new Beat(900, 350);

        /// <summary>抽卡飞入（卡堆脉冲 + 扇区起点武装）。</summary>
        public static Beat DrawFlyIn = new Beat(900, 350);

        /// <summary>放地入池短闪。</summary>
        public static Beat LandPulse = new Beat(900, 350);

        /// <summary>离场微拖尾（弃牌 / 牌库弃置 / 除外）。</summary>
        public static Beat Depart = new Beat(900, 350);

        /// <summary>值浮字（不占视觉门的统一浮字入口）。</summary>
        public static Beat ValueFloat = new Beat(900, 350);

        /// <summary>效果发动演出（场上单位发动 / 触发效果）。</summary>
        public static Beat Activate = new Beat(900, 350);

        // ======================================== 查表 ========================================

        /// <summary>演出指令 → 表行（拷贝）。false = 该指令没有行（DeathHold 预持票；以及日后新增进枚举却忘了
        /// 入表的指令——BattlePacingVerifier 的覆盖断言会拦）。</summary>
        public static bool TryRowOf(BattleFxKind kind, out Beat row)
        {
            switch (kind)
            {
                case BattleFxKind.Damage: row = Damage; return true;
                case BattleFxKind.Heal: row = Heal; return true;
                case BattleFxKind.Flight: row = Flight; return true;
                case BattleFxKind.Death: row = Death; return true;
                case BattleFxKind.Arrival: row = Arrival; return true;
                case BattleFxKind.Paid: row = Paid; return true;
                case BattleFxKind.Fatigue: row = Fatigue; return true;
                case BattleFxKind.CounterFloat: row = CounterFloat; return true;
                case BattleFxKind.CounterBurst: row = CounterBurst; return true;
                case BattleFxKind.KeywordBurst: row = KeywordBurst; return true;
                case BattleFxKind.DeckMark: row = DeckMark; return true;
                case BattleFxKind.Clash: row = Clash; return true;
                case BattleFxKind.LuckRoll: row = LuckRoll; return true;
                case BattleFxKind.PhaseAnnounce: row = PhaseAnnounce; return true;
                case BattleFxKind.DrawFlyIn: row = DrawFlyIn; return true;
                case BattleFxKind.LandPulse: row = LandPulse; return true;
                case BattleFxKind.Depart: row = Depart; return true;
                case BattleFxKind.ValueFloat: row = ValueFloat; return true;
                case BattleFxKind.Activate: row = Activate; return true;
                default: row = default; return false; // DeathHold / 未入表的新指令
            }
        }

        /// <summary>帧后节拍（毫秒，已乘全局倍率）——播放器每帧「等演出收束」之后停这么久。
        /// fast=取快列（回放 / 联机），否则取本地实时列。live=LiveData：轮外已即时演出的 OutOfBand 指令本帧不重播、
        /// 不计入（与 LiveStageSink.ExecuteFxAsync 跳过 OutOfBand 同口径）；回放 / 联机剧本全量执行，全计入。</summary>
        public static int BeatMsOf(BattleFrame f, bool fast, bool live)
        {
            if (f == null) return 0;
            if (f.IsAttack)
            {
                Beat row = Attack;
                return ScaleMs(fast ? row.FastMs : row.LiveMs);
            }
            // 非攻击步：有计入的演出指令 = 其中最大的一行（Empty 不兜底——否则把某一行调得比 Empty 短会失效）；
            // 一条都没有 = Empty 行
            int best = MaxOf(f.PreOps, fast, live);
            int ops = MaxOf(f.Ops, fast, live);
            if (ops > best) best = ops;
            if (best == int.MinValue)
            {
                Beat empty = Empty;
                best = fast ? empty.FastMs : empty.LiveMs;
            }
            return ScaleMs(best);
        }

        /// <summary>一组演出指令里所选列的最大值（跳过空指令 / 无行指令 / live 下的 OutOfBand）；没有计入的指令 = int.MinValue。</summary>
        private static int MaxOf(List<BattleFxOp> ops, bool fast, bool live)
        {
            int best = int.MinValue;
            if (ops == null) return best;
            for (int i = 0; i < ops.Count; i++)
            {
                BattleFxOp op = ops[i];
                if (op == null || (live && op.OutOfBand)) continue;
                Beat row;
                if (!TryRowOf(op.Kind, out row)) continue;
                int v = fast ? row.FastMs : row.LiveMs;
                if (v > best) best = v;
            }
            return best;
        }

        /// <summary>节拍乘全局倍率（四舍五入到毫秒，下限 0）。本表对外的节拍读数一律经此口。</summary>
        public static int ScaleMs(int ms)
        {
            if (ms <= 0 || Scale <= 0f) return 0;
            return Scale == 1f ? ms : Mathf.Max(0, Mathf.RoundToInt(ms * Scale));
        }

        /// <summary>全表读数（热调后读回 / 验证器报告用）：全局项 + 各行两列（括号内 = 已乘倍率的实际毫秒）。</summary>
        public static string Describe()
        {
            var sb = new StringBuilder();
            sb.Append("倍率 ").Append(Scale.ToString("0.###"))
              .Append("｜导拍 本地 ").Append(ScaleMs(LeadMs)).Append("ms / 联机 ").Append(ScaleMs(NetLeadMs)).Append("ms")
              .Append("｜联机积压阈值 ").Append(NetBacklogSkip)
              .Append("｜链消散 ").Append(ScaleMs(DissolveLingerMs)).Append("ms");
            sb.AppendLine();
            sb.AppendLine("行             本地实时        快列");
            AppendRow(sb, "Empty", Empty);
            AppendRow(sb, "Attack", Attack);
            foreach (BattleFxKind kind in Enum.GetValues(typeof(BattleFxKind)))
            {
                Beat row;
                if (TryRowOf(kind, out row)) AppendRow(sb, kind.ToString(), row);
                else sb.AppendLine(kind.ToString().PadRight(14) + "（无行——不参与节拍）");
            }
            return sb.ToString();
        }

        private static void AppendRow(StringBuilder sb, string name, Beat row)
        {
            sb.Append(name.PadRight(14))
              .Append(ScaleMs(row.LiveMs).ToString().PadLeft(6)).Append(" (").Append(row.LiveMs).Append(")")
              .Append("    ")
              .Append(ScaleMs(row.FastMs).ToString().PadLeft(6)).Append(" (").Append(row.FastMs).Append(")")
              .AppendLine();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;

namespace TideSim
{
    internal sealed class SimOptions
    {
        public int Games = 20;
        public int Seed = 20261104;
        public int MaxTurns = 200;
        public string Matchup = "all";
        public bool Detail;
        public bool Quiet;
        public bool MatchLog;   // 导出与 Unity 窗口同源的 MatchLog_*.md，用于逐行对账
        /// <summary>固定排序（2026-11-15）：按卡组 JSON 的排列发牌，不做洗牌——
        /// 用来复现「固定起手」下的指定操作序列。</summary>
        public bool LockDeckOrder;

        /// <summary>绿=通用 AI 诊断臂（2026-12-07 生存实验）：关闭英雄技能「牺牲」的自动发动，
        /// 用来分离「通用 AI 不会铺场」与「通用 AI 用牺牲自毁」。只被 --green-general-survival 读取。</summary>
        public bool NoGreenHeroSkill;

        public static SimOptions Parse(string[] args)
        {
            var o = new SimOptions();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--games" && i + 1 < args.Length) o.Games = int.Parse(args[++i]);
                else if (a == "--seed" && i + 1 < args.Length) o.Seed = int.Parse(args[++i]);
                else if (a == "--max-turns" && i + 1 < args.Length) o.MaxTurns = int.Parse(args[++i]);
                else if (a == "--matchup" && i + 1 < args.Length) o.Matchup = args[++i];
                else if (a == "--detail") o.Detail = true;
                else if (a == "--quiet") o.Quiet = true;
                else if (a == "--match-log") o.MatchLog = true;
                else if (a == "--lock-order") o.LockDeckOrder = true;
                // A 方案上限实验（2026-12-02）：固定段起点整段改走 GreenOptionExecutor
                else if (a == "--green-opt") CardCore.AI.GreenRampStrategy.UseOptionExecutor = true;
                else if (a == "--no-green-skill") o.NoGreenHeroSkill = true;
            }
            return o;
        }
    }

    internal static class Program
    {
        private static int Main(string[] args)
        {
            try { Console.OutputEncoding = System.Text.Encoding.UTF8; }
            catch { /* console 不支持 UTF8 时按默认编码继续 */ }

            if (args.Length > 0 && (args[0] == "-h" || args[0] == "--help" || args[0] == "help"))
            {
                Usage();
                return 0;
            }

            // 场景回归（2026-11-04）：AI 策略闸门断言，不跑对局
            if (args.Length > 0 && args[0] == "--scenario")
                return ScenarioCheck.Run();

            // 新旧红策略 A/B（2026-11-30 红预组改版验收）：同卡组先后手各半，收尾行为签名计数
            if (args.Length > 0 && args[0] == "--red-lethal-ab")
            {
                var ab = SimOptions.Parse(args);
                return RedLethalAbCheck.Run(ab.Games, ab.Seed, ab.MaxTurns, ab.Detail);
            }

            // 绿预组「通用脚本 AI」生存实验（2026-12-07 用户委托）：绿座位不用 GreenRamp、
            // 改用 AiStrategy.General（SimpleAI 默认通用启发），红座位仍用 RedAggro；
            // 只测绿方先手/后手的存活回合 Tx，不测胜率。实现见 GreenGeneralSurvival.cs。
            if (args.Length > 0 && args[0] == "--green-general-survival")
            {
                var gs = SimOptions.Parse(args);
                return GreenGeneralSurvival.Run(gs);
            }

            // 蓝策略闸（2026-11-30 蓝预组 v4「5 地/5 费硬门槛 + 纯充盈保命」）：8 项固定盘面直调判定口
            if (args.Length > 0 && args[0] == "--blue-winter-check")
                return BlueWinterStrategyCheck.Run();

            // 新旧蓝策略 A/B（2026-11-30 蓝预组 v4 验收）：同卡组先后手各半，寒冬/充盈/潮痕碑读数计数
            if (args.Length > 0 && args[0] == "--blue-winter-ab")
            {
                var blueAb = SimOptions.Parse(args);
                return BlueWinterAbCheck.Run(blueAb.Games, blueAb.Seed, blueAb.MaxTurns, blueAb.Detail);
            }

            // 召唤落位专项探针（2026-11-20 计划 §7-5/6/8）：LAE 计划行/特征/折叠、Apply 逐只落位、
            // 默认计划 A/B、观测 v20 常量与数值——命令行可跑的自动化证据
            if (args.Length > 0 && args[0] == "--summon-placement-probe")
                return SummonPlacementProbe.Run();

            // 牺牲原子改版探针（2026-11-14 basics_10 修复验收）：域=候选声明 + handler 送墓入账
            if (args.Length > 0 && args[0] == "--sacrifice-probe")
                return SacrificeProbe.Run();

            // T7 暗影豹线探针（2026-11-15）：8/10 地盘面走完整一回合 → 牺牲 4/2 → 补地 → 豹落地
            if (args.Length > 0 && args[0] == "--panther-probe")
                return PantherLineProbe.Run();

            // 红套改版取证（2026-11-13）：己方仅 1 生物时两张直伤法术的连锁 + 代价只付一次
            if (args.Length > 0 && args[0] == "--chain-cast")
                return ChainCastCheck.Run();

            // 沃土「代价：一个敌方单位 +6 护甲」探针（2026-11-15 临时，验完删）
            if (args.Length > 0 && args[0] == "--bloom-cost-probe")
                return BloomCostProbe.Run();

            // 枯竭「全取」探针（2026-11-15 临时，验完删）：对手元素池一次抹光
            if (args.Length > 0 && args[0] == "--erase-all-probe")
                return EraseAllProbe.Run();

            // 查重/门预算/颜色锚数据层探针（2026-11-30 临时，验完删）
            if (args.Length > 0 && args[0] == "--dedupe-color-gate-probe")
                return DedupeColorGateProbe.Run();

            // 手牌上限基值 7 / 自己回合无上限（2026-11-18 规则改版验收）
            if (args.Length > 0 && args[0] == "--hand-overflow-probe")
                return HandOverflowProbe.Run();
            if (args.Length > 0 && args[0] == "--double-ko-probe")
                return DoubleKoProbe.Run(); // 双杀=平局（2026-12-23 P4）
            if (args.Length > 0 && args[0] == "--negate-window-probe")
                return NegateWindowProbe.Run(); // 两层无效·入栈时机拆分（2026-12-23 P3）

            // A0 逐张弃探针（2026-11-24 回到一期训练目标·阶段 A0 验收，临时——B1 后删）：
            // 模型座回合末 9/上限7 恰 2 个连续弃牌步 + 每步行集/特征/剩余张数断言
            if (args.Length > 0 && args[0] == "--a0-discard-probe")
                return A0DiscardProbe.Run();

            // A4 塑形单价探针（2026-11-24 回到一期训练目标·阶段 A4 验收，临时——B1 后删）：
            // 手牌 3 / 地牌 2 / 横置净 +1 / 第 8 张仍 +3 / Any 不溢价
            if (args.Length > 0 && args[0] == "--a4-shaping-probe")
                return A4ShapingProbe.Run();

            // 动作预测 S1 探针（2026-11-29）：CardPlayability 的 unmetMask/fixable 读数
            if (args.Length > 0 && args[0] == "--playability-probe")
                return PlayabilityProbe.Run();

            // 动作预测 S2 零漂移 A/B（2026-11-29）：21 局 obs+LAE+FillPlayability 开关两臂对拍
            if (args.Length > 0 && args[0] == "--playability-drift")
                return PlayabilityDriftProbe.Run();

            // 临时元素持有钳（2026-11-21 定案验收）：每类型钱包余额 ≤ 地牌上限，超发即弃
            if (args.Length > 0 && args[0] == "--wallet-clamp-probe")
                return WalletClampProbe.Run();

            // 蓝套可作地/产色探针（2026-11-18 基础运转验收）
            if (args.Length > 0 && args[0] == "--land-probe")
                return LandEligibilityProbe.Run();

            // --lethal-probe（残局求解器·阶段1）已于 2026-12-04 随该方向否决整删，见
            // docs/AI训练_错误方向与证据.md E18（不完全信息下仅凭场面判斩杀=把上界当结论）。

            // 绿预组数据探针（2026-11-15 临时，跑完删）：推导费 / 选择模式 / 效果推导价 / 指纹
            if (args.Length > 0 && args[0] == "--green-probe")
            {
                var ids = new string[args.Length - 1];
                System.Array.Copy(args, 1, ids, 0, ids.Length);
                return GreenDeckProbe.Run(ids);
            }

            // 数据指纹复算（2026-11-13 临时）：手工改效果数据后回填 JSON hash 列
            if (args.Length > 1 && args[0] == "--data-hash")
            {
                var ids = new string[args.Length - 1];
                System.Array.Copy(args, 1, ids, 0, ids.Length);
                return DataHashProbe.Run(ids);
            }

            // 卡组校验·效果组合合法性（2026-11-13）：代价×门奖励互斥（活体炸弹改版回归）
            if (args.Length > 0 && args[0] == "--deck-rule")
                return DeckRuleCheck.Run();

            // 临时探针（2026-11-10 双轨收尾·D 组，跑完删）：三池磁盘 costList vs 现推导对账
            if (args.Length > 0 && args[0] == "--cost-audit")
                return CostAuditProbe.Run();

            // 临时探针（2026-11-10 R4 收尾·端到端计价锚 8 红取证，跑完删）：复现验证器失败夹具现值
            if (args.Length > 0 && args[0] == "--price-anchor")
                return PriceAnchorProbe.Run();

            // 教学式固定盘面场景回归（2026-11-04；2026-11-13 红套削弱版：血偿/活体炸弹准入+斩杀排序+拆波）
            // 蓝·元素充盈（潮痕碑/深潭碑 触发·不触发·每回合封顶）+ 自由分支引擎主干 7 种（2026-11-06：
            // 倒计时/运势/拼抢/死亡计数/团结/附加诅咒/附加祝福）三套串跑，一次命令覆盖全部场景
            if (args.Length > 0 && args[0] == "--tutorial-scenario")
            {
                int red = TutorialScenarioCheck.Run();
                int blue = BlueFullnessScenarioCheck.Run();
                int free = FreeBranchScenarioCheck.Run();
                return red == 0 && blue == 0 && free == 0 ? 0 : 1;
            }

            // 旧关键词课归档回归（2026-11-09 建·2026-12-15 原教学二关键词课归档为 keyword_legacy）：
            // TutorialConfigKeywordLegacy.json 配置结构 + 11 段引擎断言（不随教学二装载）。
            // 独立参数（不并入 --tutorial-scenario 聚合）——段2 碾压「结界主目标直毁→
            // 邻格溅射落空」为已知引擎×文本不符（见 docs/教学一进阶·引擎不符清单.md），两条红
            // 待引擎补齐后转绿再并入聚合口。
            if (args.Length > 0 && args[0] == "--keyword-scenario")
                return KeywordTutorialCheck.Run();

            // 光环课回归（2026-12-13 建）：auto_effects 配置结构 + 光环引擎断言（连接光环/全局光环；2026-12-15
            // 自动效果课移出五课序列，配置与回归入口保留）。
            // 独立参数（不并入 --tutorial-scenario 聚合）——与 --keyword-scenario 同口径。
            if (args.Length > 0 && args[0] == "--aura-scenario")
                return AuraTutorialCheck.Run();

            // 教学表现层审计（2026-11-21 遮罩/高亮/暂停计划 v0.3 §7 静态验收）：四档 guide 的
            // mask/highlight/pause 三块——字段白名单/目标词表/单窗写法/暂停死锁规则。缺块=零报红。
            if (args.Length > 0 && args[0] == "--tutorial-guide-audit")
                return TutorialGuideAudit.Run();

            // 教学一延迟起跳回归（2026-12-01「掷币前无回合」定案）：deferStart 契约——NotStarted
            // 延迟期（无回合/无 GameStartEvent/发牌合法）→ 补跳回合 1/P1/Main + 配置守护
            //（startTurn=1、firstPlayer=P1、guide 含 dealOpening）。
            if (args.Length > 0 && args[0] == "--tutorial-deferred-start")
                return TutorialDeferredStartCheck.Run();

            // 狩猎探针（2026-11-14 删未横置闸+击杀重置；2026-11-15 目标改「生物∪角色比生命」）：
            // 横置强击/角色兜底/重置幂等/最低生命择敌/耐久体排除/角色参与比大小 六场景。
            if (args.Length > 0 && args[0] == "--hunt-reset")
                return HuntResetProbe.Run();

            // 冻地探针（2026-11-16 冻结扩展到地牌验收）：产轴收窄/候选解析/冻地执行/
            // 冻地不产色（付费规划跳过）/回合钩子（层>0 不恢复·回合末−1·归零恢复）
            if (args.Length > 0 && args[0] == "--freeze-land-probe")
                return 0; // FreezeLandProbe 已随 2026-11-30 2.5b NarrowByKinds 退役删除（探针目标消失）

            var options = SimOptions.Parse(args);
            if (options.Games <= 0) { Console.WriteLine("--games 必须 > 0"); return 2; }
            if (options.MaxTurns <= 0) { Console.WriteLine("--max-turns 必须 > 0"); return 2; }

            return DeckSim.Run(options);
        }

        private static void Usage()
        {
            Console.WriteLine("TideSim —— 三套预组无头对战模拟（当前 CardCore 规则）");
            Console.WriteLine();
            Console.WriteLine("用法：");
            Console.WriteLine("  TideSim [--games N=20] [--seed S=20261104] [--max-turns N=200]");
            Console.WriteLine("          [--matchup all|cross|mirror|red-blue|red-green|blue-green]");
            Console.WriteLine("          [--detail] [--quiet] [--match-log]");
            Console.WriteLine("  TideSim --scenario            场景回归（红快攻策略闸门直调断言）");
            Console.WriteLine("  TideSim --red-lethal-ab       新旧红策略 A/B（同卡组，先后手各 100；--games 200）");
            Console.WriteLine("  TideSim --green-general-survival 绿=通用 general vs 红=RedAggro 生存实验（只测绿存活回合 Tx）");
            Console.WriteLine("          [--no-green-skill] 诊断臂：关闭绿方英雄技能「牺牲」的自动发动");
            Console.WriteLine("  TideSim --blue-winter-check   蓝策略闸（2026-11-30 v4：5 地/5 费硬门槛 8 项判定断言）");
            Console.WriteLine("  TideSim --blue-winter-ab      新旧蓝策略 A/B（同卡组，先后手各 100；--games 200）");
            Console.WriteLine("  TideSim --tutorial-scenario   教学式固定盘面回归（红快攻7场景 + 蓝充盈9场景 + 自由分支10场景）");
            Console.WriteLine("  TideSim --keyword-scenario    旧关键词课归档回归（keyword_legacy 结构 + 11 段引擎断言）");
            Console.WriteLine("  TideSim --aura-scenario       光环课回归（auto_effects 结构 + 连接光环/全局光环引擎断言；配置保留）");
            Console.WriteLine("  TideSim --tutorial-guide-audit 教学表现层审计（四档 guide mask/highlight/pause 静态校验）");
            Console.WriteLine("  TideSim --tutorial-deferred-start 教学一延迟起跳回归（掷币前无回合·deferStart 契约+配置守护）");
            Console.WriteLine("  TideSim --hunt-reset          狩猎探针（生物∪角色比生命择敌 + 横置强击 + 击杀重置 + 幂等）");
            Console.WriteLine("  TideSim --wallet-clamp-probe  临时元素持有钳探针（每类型余额≤地牌上限·超发即弃·上限成长放行）");
            Console.WriteLine("  TideSim --chain-cast          连锁直伤探针（代价失败=效果无效 / 参照发动时快照 / 两张各付一次代价）");
            Console.WriteLine("  TideSim --deck-rule           卡组校验探针（代价×门奖励互斥；活体炸弹改版回归）");
            Console.WriteLine("  TideSim --data-hash <ids…>    数据内容指纹复算（手工改效果数据后回填 JSON hash 列）");
            Console.WriteLine("  TideSim --hand-overflow-probe 手牌上限探针（任意回合可超限·仅自己回合末选弃入墓·除外区不增）");
            Console.WriteLine("  TideSim --double-ko-probe     双杀=平局探针（SBA 双 ZeroLife/兜底双亡→Draw；单杀照旧判负；复生先于平局计数）");
            Console.WriteLine("  TideSim --negate-window-probe 两层无效探针（发动无效=发动窗/效果无效=结算窗；两者都费用照付；结算窗内可被反制）");
            Console.WriteLine();
            Console.WriteLine("口径：");
            Console.WriteLine("  · 策略显式绑定：赤红→RedAggro / 翠绿→GreenRamp / 深蓝→BlueControl");
            Console.WriteLine("  · 技能/衍生物：从预组 JSON 的 skillCardId/tokenBindings 传入 InitGame");
            Console.WriteLine("  · 每局独立 seed；换边轮替先手；P2 后手护甲=GameCore.SecondPlayerArmorBonus（+5 永久护甲）");
            Console.WriteLine("  · --detail 打印每回合手牌/出牌/技能/生命，用于和设计逐手对账");
            Console.WriteLine();
            Console.WriteLine("示例（先跑一局 dry-run）：");
            Console.WriteLine("  TideSim --games 1 --matchup red-blue --detail --seed 20261104");
        }
    }
}

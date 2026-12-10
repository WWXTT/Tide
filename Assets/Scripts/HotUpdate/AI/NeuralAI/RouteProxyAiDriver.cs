using System;
using CardCore;
using CardCore.AI;
using Cysharp.Threading.Tasks;

namespace SynergyUI
{
    /// <summary>
    /// 「M1–M3 全代打」复合回合驱动器（2026-12-10 用户定案：先出一版 M1 到 M3 全由脚本代打的，固定成果）。
    /// 包在模型驱动器（NeuralAiDriver）外面：AI 座每个自己回合开始时问一次共享判据
    /// <see cref="GreenPlan.RouteProxyDrives"/>——真 = 本回合交给带节奏的脚本 AI（SimpleAI + 卡组
    /// 自适配策略，与木桩难度 1「脚本」同一套代码、同一条 GreenRampStrategy 固定线）；假 = 交给
    /// 内层（模型），且**一局只交棒一次**（交棒后阿格洛斯离场也不回头——训练侧前缀重放本就是
    /// 一次性的，两边一致）。规则本体、总开关（TIDE_ROUTE_PROXY）、代打上限刻度都在 GreenPlan
    ///（训练侧 greenPrefixMode=4 读同一条），「代打到哪一回合」不会两边分叉。
    /// 非绿循环卡组（判据恒假）= 内层驱动器原样，与直接用 NeuralAiDriver 零差。
    ///
    /// 策略登记（响应窗/落点排序按玩家查表，AiStrategyRegistry）：开局登记口 BeginGame 由
    /// BattleController.WireAiResponseStrategy 在 InitGame 之后调用——循环卡组才把脚本策略登记给
    /// AI 座（与纯 SimpleAI 驱动同口径：人类回合里 AI 座的响应窗、脚本回合内的目标落点都走脚本
    /// 策略）；交棒给模型的同时解绑 = 纯 NeuralAiDriver 座的口径（查不到策略→内置守卫启发、
    /// 目标由模型自己拾取）。
    ///
    /// 新局判定不能靠 GameCore 引用：GameCore.Instance 是进程级单例（每局 Reset 不换实例），
    /// 所以已交棒位/登记位只在开局登记口清零（每个 StartNewGame 必到）；AI 座 Player 每局新建，
    /// TakeTurnAsync 里对不上号即兜底重走一遍开局登记。
    /// </summary>
    public sealed class RouteProxyAiDriver : IAiTurnDriver
    {
        private readonly IAiTurnDriver _inner;   // 模型驱动器
        private readonly SimpleAI _script;       // 代打用脚本 AI（带人机节奏）
        private Player _ai;                      // 本局 AI 座（引用即「哪一局」）
        private bool _handed;                    // 本局已交棒给模型
        private bool _scriptBound;               // 脚本策略当前登记在 _ai 名下

        /// <param name="inner">交棒后接手的模型驱动器（NeuralAiDriver）。</param>
        /// <param name="script">代打用的脚本 AI（BattleScreen.MakePacedAi(AiStrategy.AutoMatch(AI 卡组))）。</param>
        public RouteProxyAiDriver(IAiTurnDriver inner, SimpleAI script)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _script = script ?? throw new ArgumentNullException(nameof(script));
        }

        /// <summary>代打用的脚本 AI（策略 = 卡组自适配，与木桩难度 1 同源）。</summary>
        public SimpleAI Script => _script;

        /// <summary>本局是否已交棒给模型（读数用；新局清零）。</summary>
        public bool HandedOver => _handed;

        public async UniTask TakeTurnAsync(BattleController ctrl)
        {
            if (ctrl == null) return;
            var ai = ctrl.P2; // BattleScreen 只驱动 P2（同 SimpleAI/NeuralAiDriver 的装配约定）
            if (ai == null)
            {
                await _inner.TakeTurnAsync(ctrl);
                return;
            }
            // 开局登记口没走过（其它装配路径）时的兜底：AI 座换了就是新局
            if (!ReferenceEquals(_ai, ai)) BeginGame(ctrl.Core, ai);
            bool byScript = !_handed && GreenPlan.RouteProxyDrives(ctrl.Core, ai);
            if (!byScript)
            {
                _handed = true; // 一局只交棒一次
                UnbindScript();
            }
            if (byScript) await _script.TakeTurnAsync(ctrl);
            else await _inner.TakeTurnAsync(ctrl);
        }

        /// <summary>开局登记（BattleController.WireAiResponseStrategy 调，InitGame 之后）：上一局的
        /// 登记解掉、已交棒位清零；AI 卡组是循环卡组且总开关开，才把脚本策略登记到 AI 座名下。</summary>
        public void BeginGame(GameCore core, Player ai)
        {
            UnbindScript();
            _ai = ai;
            _handed = false;
            if (ai == null || core == null) return;
            if (GreenPlan.RouteProxyOn && GreenPlan.IsLoopDeck(core, ai))
            {
                AiStrategyRegistry.Bind(ai, _script.Strategy);
                _scriptBound = true;
            }
        }

        private void UnbindScript()
        {
            if (_scriptBound && _ai != null) AiStrategyRegistry.Unbind(_ai);
            _scriptBound = false;
        }
    }
}

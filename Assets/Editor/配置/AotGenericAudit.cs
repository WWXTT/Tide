// 热更管线（HybridCLR+YooAsset）解除期：由 TIDE_HYBRID_YOO 宏整体启停；恢复=开宏+HybridCLR enable+补包三步（见 查缺补漏.md「待办总账」第 1 条；编辑器菜单 Tools/热更/1-6）
#if TIDE_HYBRID_YOO
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tide.HotUpdateTools
{
    /// <summary>
    /// AOT 泛型缺口审计入口（2026-11-09 阶段C，«AOT泛型门禁_实施计划» §2C；2026-12-02 起引擎进程内化——
    /// 原外部工具 tools/AotAudit（net10.0 dotnet CLI）已迁为同仓 AotAuditEngine.cs，不再外调 dotnet 进程
    /// （无 PATH 依赖/无超时面，规则单源不变））：热更 DLL 里的值类型泛型实例化若在 AOT 侧未锚定，
    /// 真机 HybridCLR 首调即 MissingMethodException（2026-11-09 RunOnThreadPool&lt;bool&gt; 真机联机 100% 失败实录）。
    /// 对基线 Config/aot_generic_baseline.txt 对账：新增未处置 → LogError 清单+处置指引并拦打包
    /// （「真机才发现」前移到「打包前拦截」）。
    /// 命令行/CI 同口径：TideServer/verify.ps1 -WithAotAudit（Unity 批处理调 RunBatch）。
    /// 注：原「无 Unity 也能跑」性质随进程内化退役（CI 该步改为 Unity 批处理，与 -WithUnity 同轨）。
    /// </summary>
    public static class AotGenericAudit
    {
        private const string HotDllDir = "Assets/HotUpdateDlls";
        private const string Baseline = "Config/aot_generic_baseline.txt";
        private const string DraftBaseline = "Config/aot_generic_baseline.draft.txt"; // 6b 草稿落点；人工处置后替换 Baseline 签入
        private const string AnchorDir = "Assets/Scripts/Launch";
        private static readonly string Root = Directory.GetParent(Application.dataPath).FullName; // 仓库根（不依赖编辑器 cwd）

        [MenuItem("Tools/热更/6. AOT 缺口审计")]
        public static void RunFromMenu()
        {
            bool pass = Run();
            if (pass) Debug.Log("[AotAudit] 菜单审计通过（详见上方清单行）");
        }

        [MenuItem("Tools/热更/6b. AOT 基线草稿生成")]
        public static void EmitBaselineFromMenu()
        {
            // 原 CLI --emit-baseline 的编辑器等价入口：noise 自动归类、其余标 safe 待人工复核
            //（草稿不直接覆盖签入基线——处置是判断题，见引擎头注释）。
            if (!EnsureDlls()) return;
            var opt = NewOptions();
            opt.EmitBaselinePath = DraftBaseline;
            EmitLines(AotAuditEngine.Run(opt));
            Debug.Log($"[AotAudit] 草稿在 {DraftBaseline}——人工逐条处置（anchored/safe）后替换 {Baseline} 签入");
        }

        /// <summary>打包前置门禁（YooPackBuilder.BuildPlayerPackageCore 调用）。返回 true=通过；
        /// false=新增未处置条目或环境错误（已 LogError 清单与指引）。</summary>
        internal static bool RunGate() => Run();

        /// <summary>CI 批处理入口（verify.ps1 -WithAotAudit 经 Unity -executeMethod 调）。
        /// Unity 退出码不可靠——成败以日志汇总行「[AotAudit] batch-result: PASS|FAIL」为准（脚本按该 ASCII 标记解析）。</summary>
        public static void RunBatch()
        {
            bool pass = Run();
            Debug.Log($"[AotAudit] batch-result: {(pass ? "PASS" : "FAIL")}");
        }

        private static bool Run()
        {
            if (!EnsureDlls()) return false;
            var opt = NewOptions();
            opt.BaselinePath = Baseline;
            var res = AotAuditEngine.Run(opt);
            EmitLines(res);
            if (res.Exit == 2)
                Debug.LogError("[AotAudit] 环境错误（exit 2）：参数/基线格式问题——检查基线行格式（签名\\t处置\\t备注，处置须 anchored|safe|noise）");
            else if (res.Exit == 3)
                Debug.LogError("[AotAudit] 已拦截：热更 DLL 出现基线未处置的 AOT 泛型缺口（见上列[新增未处置]）——"
                    + "处置后更新基线 Config/aot_generic_baseline.txt 再出包（补锚点→anchored / 评估安全→safe 写理由 / 编译器生成名→noise）");
            return res.Pass;
        }

        private static bool EnsureDlls()
        {
            if (!Directory.Exists(HotDllDir) || Directory.GetFiles(HotDllDir, "*.dll.bytes").Length == 0)
            {
                Debug.LogError($"[AotAudit] {HotDllDir} 无热更 DLL——先跑 Tools/热更/4 编译拷贝");
                return false;
            }
            return true;
        }

        private static AotAuditOptions NewOptions() => new AotAuditOptions
        {
            Inputs = { HotDllDir },
            AnchorDir = AnchorDir,
            ProjectRoot = Root, // 仓库绝对根——菜单/门禁/批处理不依赖进程 cwd
        };

        private static void EmitLines(AotAuditResult res)
        {
            bool pass = res.Pass;
            foreach (var line in res.Out)
            {
                if (line.Length == 0) continue;
                if (pass || line.StartsWith("[AotAudit]")) Debug.Log("[AotAudit→] " + line);
                else Debug.LogError("[AotAudit→] " + line); // [新增未处置]/[处置指引] 等清单行以红色落 Console
            }
            foreach (var line in res.Err) Debug.LogError("[AotAudit][err] " + line);
        }
    }
}
#endif

using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SynergyUI
{
    /// <summary>
    /// 效果发动浮起扩张的观感参数（2026-12-13 用户定案：效果发动参考游戏王——卡牌本体高亮、放大 5%、
    /// 上浮；透明卡框从卡的边框出发、放大 20%、上浮更高，像棱镜一样折射卡本体的发光）。
    /// Play 中 execute_code 直改即时生效（例：SynergyUI.UnitActivateTuning.SpecUnitToWorld = 0.05f;），
    /// 满意后把值写回此处缺省（UnitBlobShadow 同口径）。
    ///
    /// **上浮量的单位口径（待用户确认）**：用户给的是「上浮世界高度 5 / 15」。当前战场尺度（格距 1.1、
    /// 脚下卡 0.55 宽、模型 1~2.5 高）下字面 5 / 15 世界单位 = 5 米 / 15 米，直接飞出画面；缺省按
    /// 1 规格单位 = SpecUnitToWorld（0.1）世界单位落地——卡本体 0.5、卡框 1.5。口径不同只改 SpecUnitToWorld。
    /// </summary>
    public static class UnitActivateTuning
    {
        /// <summary>总开关：false=效果发动不演出（该演出指令静默返回，步帧其余演出照常）。</summary>
        public static bool Enabled = true;

        // ---- 卡牌本体（=单位整体：模型站在卡上，模型+脚下卡一起上浮放大，不可分） ----
        /// <summary>规格单位 → 世界单位换算（见类注「单位口径」）。缺省 0.1。</summary>
        public static float SpecUnitToWorld = 0.1f;
        /// <summary>卡牌本体上浮（规格单位）。缺省 5（用户规格）。</summary>
        public static float CardLiftSpec = 5f;
        /// <summary>卡牌本体放大倍率。缺省 1.05（用户规格 +5%）。</summary>
        public static float CardScale = 1.05f;
        /// <summary>卡牌本体高亮——起手峰值 / 顶部停留期持续亮度（Tide/BattleActivateGlow 的 _Intensity）。缺省 2.6 / 1.4。</summary>
        public static float CardGlowFlash = 2.6f;
        public static float CardGlowSustain = 1.4f;

        // ---- 透明卡框（真 3D 玻璃轨：有厚度、真玻璃折射，Tide/BattleActivateGlass） ----
        /// <summary>卡框终点高度（规格单位）——自卡面静止面算起的**绝对高度**：比卡本体（5）更高。缺省 15（用户规格）。</summary>
        public static float FrameLiftSpec = 15f;
        /// <summary>卡框终点放大（相对卡面尺寸，从卡的边框出发=1）。缺省 1.20（用户规格 +20%）。</summary>
        public static float FrameScale = 1.20f;
        /// <summary>阶梯层数（参考图的嵌套多框）：各层终点 = 份额 ×（卡框上浮量 / 放大量），最外层=规格值。缺省 3。</summary>
        public static int FrameCount = 3;
        /// <summary>玻璃轨截面宽（世界单位）。缺省 0.03。</summary>
        public static float FrameBand = 0.03f;
        /// <summary>玻璃轨截面高=厚度（世界单位）。缺省 0.035。</summary>
        public static float FrameThickness = 0.035f;
        /// <summary>卡边框圆角半径（卡宽占比）。缺省 0.07。</summary>
        public static float FrameCornerShare = 0.07f;

        // ---- 节拍 ----
        /// <summary>上浮段时长（秒；缓出到位）。缺省 0.25。</summary>
        public static float RiseSeconds = 0.25f;
        /// <summary>卡框各层出发间隔（秒）。缺省 0.07。</summary>
        public static float FrameStaggerSeconds = 0.07f;
        /// <summary>卡框单层从卡边框飞到终点的时长（秒；缓出）。缺省 0.32。</summary>
        public static float FrameTravelSeconds = 0.32f;
        /// <summary>顶部最短停留（秒；另保底等卡框全部到位）：本帧其余演出更久则浮到它们收束为止。缺省 0.35。</summary>
        public static float HoldMinSeconds = 0.35f;
        /// <summary>顶部停留上限（秒）：防无关的在途演出挂死把单位钉在半空（超时照常落回）。缺省 3。</summary>
        public static float HoldMaxSeconds = 3f;
        /// <summary>卡框/卡面高亮淡出时长（秒）。缺省 0.25。</summary>
        public static float FadeSeconds = 0.25f;
        /// <summary>落回段时长（秒；缓入缓出）。缺省 0.3。</summary>
        public static float SettleSeconds = 0.3f;
        /// <summary>顶部停留期卡框反光/高亮的呼吸周期（秒）。缺省 1.1。</summary>
        public static float PulsePeriodSeconds = 1.1f;
    }

    public sealed partial class BattleFieldView
    {
        // ======================================== 效果发动：卡牌本体高亮上浮 + 透明卡框玻璃折射（2026-12-13 用户定案） ========================================
        //
        // 参考游戏王的效果发动（用户口径：卡牌本体高亮、放大 5%、上浮；透明卡框从卡的边框出发、放大 20%、
        // 上浮更高，像棱镜一样折射卡本体的发光）。卡牌本体=单位整体（模型站在卡上，模型+脚下卡一起
        // 上浮放大）；透明卡框=真 3D 的框（有厚度，Tide/BattleActivateGlass 真玻璃折射；手牌消散那边另有
        // 2D 伪高光版，不是同一件）。
        //
        // 数据指令 BattleFxKind.Activate——生产侧 LocalFilmSource.OnStepResolved 按步帧挂（栈对象=场上卡的
        // 主动/触发效果），执行侧=本文件；实时与回放同一指令同一实现。手牌打出的卡（整卡施放=入场演出管）、
        // 攻击/守卫宣言、角色技能、非场上卡的效果不产本指令。
        //
        // 节拍：上浮段（执行器 await——到位后才放行本帧后续演出指令；卡面高亮起手闪一下）→ 顶部停留
        //（卡框从卡的边框出发逐层飞到位；本帧其余演出在途则一直浮着，不低于最短停留）→ 落回段（卡框
        // 淡出上飘、卡面高亮收、单位落回并行）→ 归还视觉门。播放器等门归零才走帧间节拍——整段走完才进
        // 下一步（每个场上效果步比原先多出「上浮段 + 停留 + 落回段」的时长）。
        //
        // 依赖（缺件降级=只做上浮放大，告警一次不阻塞对局）：材质资产 BattleActivateGlass_Mat（正面）/ BattleActivateGlow_Card_Mat；
        // 背面材质 BattleActivateGlass_Back_Mat 缺=只画正面（少「透过玻璃看到远侧壁」的层次，不告警）。
        // 玻璃折射采样 URP 的 Opaque Texture（DbdURP.asset 的 Opaque Texture 须开——没开时卡框退成染色玻璃）。

        /// <summary>单位浮起状态（UnitVisual.Activate 惰性建）。位移走偏移记账——每帧只写增量，不写
        /// 绝对位姿：对账/死亡沉降中途改写 wrapper 位姿不被吞；缩放按倍率叠在 BaseScale 上。</summary>
        private sealed class ActivateFloat
        {
            public Vector3 Applied;    // 当前已写入 wrapper 的世界偏移（竖直）
            public float Mul = 1f;     // 当前已写入 wrapper 的缩放倍率
            public Vector3 BaseScale;  // 首次浮起前的 wrapper 本地缩放（战场常态恒 1）
            public int Version;        // 场次号：同一单位接连发动=新场接力，旧场发现易主即停手
        }

        /// <summary>一枚透明卡框（玻璃轨实例，挂单位 wrapper 下：随单位落回、随 wrapper 销毁）。</summary>
        private sealed class ActivateFrame
        {
            public Transform T;
            public MeshRenderer Rend;
            public MaterialPropertyBlock Mpb;
            public Vector3 BaseLocalPos;   // 卡面上方的出发位（外沿贴卡边框、贴着卡面）
            public Vector3 BaseLocalScale; // 出发时的本地缩放（=1：与卡面同吃 wrapper 缩放），放大倍率叠在其上
            public float Fraction;         // 阶梯份额 0..1：终点高度/放大 = 份额 × 卡框规格
            public float StartAt;          // 出发延迟（秒）
            public float HueOffset;        // 各层光谱错位
        }

        private const string GlassMatPath = "Assets/Art/Materials/BattleActivateGlass_Mat.asset";         // 正面材质（Cull Back）
        private const string GlassBackMatPath = "Assets/Art/Materials/BattleActivateGlass_Back_Mat.asset"; // 背面材质（Cull Front，先画）
        private const string CardGlowMatPath = "Assets/Art/Materials/BattleActivateGlow_Card_Mat.asset";
        private static Material _glassMat, _glassBackMat, _cardGlowMat; // 素材缓存（ResetStatics 清）
        private static bool _matTried, _matWarned;
        private static Mesh s_frameMesh;                      // 玻璃轨网格（尺寸参数变了重建；退出 Play 被 Unity 销毁=假空即重建）
        private static Vector4 s_frameMeshKey;                // 建网格时的参数（卡宽/卡高/截面宽/截面高）
        private static readonly MaterialPropertyBlock s_mpb = new MaterialPropertyBlock(); // 逐实例参数写入用的暂存块（不逐帧分配）

        /// <summary>域重载关闭（Enter Play Mode Options）防跨 Play 残留：静态缓存清位（同 BattleVfxFx 口径）。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetActivateStatics()
        {
            _glassMat = null;
            _glassBackMat = null;
            _cardGlowMat = null;
            _matTried = false;
            _matWarned = false;
            s_frameMesh = null;
            s_frameMeshKey = Vector4.zero;
        }

        /// <summary>效果发动演出（BattleFxKind.Activate 执行口）：Target=发动来源的场上单位。单位不在
        /// 视图/已死亡/开关关=静默返回。返回时机=上浮段到位（本帧后续演出指令此刻起在浮起状态下播）；
        /// 顶部停留+落回是 fire-and-forget 尾段，但视觉门由尾段持有到落回完毕（finally 归还）——
        /// 播放器 WaitVisualsIdleAsync 等得到整段走完。</summary>
        public async UniTask PlayActivateByRefAsync(BattleFxOp op)
        {
            var v = ResolveFxTarget(op?.Target)?.Unit;
            if (v == null || v.Wrapper == null || v.Dead || !UnitActivateTuning.Enabled) return;
            BeginVisual();
            bool handedOff = false; // 视觉门是否已移交尾段
            try
            {
                await ActivateRiseAsync(v);
                handedOff = true;
                ActivateHoldSettleAsync(v).Forget();
            }
            finally
            {
                if (!handedOff)
                {
                    // 上浮段没走完（异常）：兜底归位并自己还门
                    ActivateRestore(v);
                    EndVisual();
                }
            }
        }

        // ---------------------------------------------------------------- 素材

        /// <summary>材质资产就绪（首访加载；缺件告警一次，调用方降级为只做上浮）。背面玻璃材质可选：
        /// Art/ 目录按相对路径寻址（YooAsset ArtRuntime 组），走同一条 Load。</summary>
        private static bool ActivateMatsReady()
        {
            if (_matTried) return _glassMat != null && _cardGlowMat != null;
            _matTried = true;
            _glassMat = Tide.HotUpdate.HotUpdateAssets.Load<Material>("BattleActivateGlass", GlassMatPath, false);
            _glassBackMat = Tide.HotUpdate.HotUpdateAssets.Load<Material>("BattleActivateGlassBack", GlassBackMatPath, false);
            _cardGlowMat = Tide.HotUpdate.HotUpdateAssets.Load<Material>("BattleActivateCardGlow", CardGlowMatPath, false);
            if ((_glassMat == null || _cardGlowMat == null) && !_matWarned)
            {
                _matWarned = true;
                Debug.LogWarning("[ActivateFx] 缺材质资产 " + GlassMatPath + " / " + CardGlowMatPath
                                 + "——效果发动只做上浮放大，无透明卡框/卡面高亮");
            }
            return _glassMat != null && _cardGlowMat != null;
        }

        /// <summary>URP 是否开了 Opaque Texture（玻璃折射的采样来源）。HotUpdate 程序集不引用 URP 类型——
        /// 反射读管线资产的 supportsCameraOpaqueTexture；读不到按「有」处理（不拦演出）。</summary>
        private static bool SceneColorAvailable()
        {
            bool ok = true;
            try
            {
                var asset = GraphicsSettings.currentRenderPipeline;
                if (asset != null)
                {
                    var p = asset.GetType().GetProperty("supportsCameraOpaqueTexture");
                    if (p != null) ok = (bool)p.GetValue(asset, null);
                }
            }
            catch (Exception) { ok = true; }
            if (!ok && !_matWarned)
            {
                _matWarned = true;
                Debug.LogWarning("[ActivateFx] URP 资产未开 Opaque Texture（DbdURP.asset）——透明卡框退成染色玻璃，无玻璃折射");
            }
            return ok;
        }

        /// <summary>卡面在单位 wrapper 空间里的尺寸（宽×高）：取脚下卡背的实际缩放折算——面片是单位 Quad，
        /// lossyScale 即世界边长；wrapper 当前带着激活缩放时一并折掉。**不读 CardPlateMetrics.Width**：
        /// 该值建件时除以预制体烘焙缩放后直接覆盖了本地缩放（UnitCardPlate.ApplyVisual），实际渲染
        /// 边长≠它（2026-12-13 探针实测：Width=0.55 → 实渲 0.963）——卡框要贴的是实渲的卡边框。</summary>
        private static Vector2 ActivateCardSize(UnitVisual v)
        {
            Vector3 ls = v.CardPlate.transform.lossyScale, ws = v.Wrapper.lossyScale;
            return new Vector2(
                Mathf.Abs(ls.x) / Mathf.Max(1e-4f, Mathf.Abs(ws.x)),
                Mathf.Abs(ls.y) / Mathf.Max(1e-4f, Mathf.Abs(ws.y)));
        }

        /// <summary>玻璃轨网格：按卡面实渲尺寸/截面参数取或建（参数变了重建；旧网格销毁）。</summary>
        private static Mesh ActivateFrameMesh(Vector2 cardSize)
        {
            float w = Mathf.Max(0.05f, cardSize.x);
            float h = Mathf.Max(0.05f, cardSize.y);
            float band = Mathf.Clamp(UnitActivateTuning.FrameBand, 0.002f, w * 0.4f);
            float thick = Mathf.Clamp(UnitActivateTuning.FrameThickness, 0.002f, 1f);
            var key = new Vector4(w, h, band, thick);
            if (s_frameMesh != null && s_frameMeshKey == key) return s_frameMesh;
            if (s_frameMesh != null) Object.Destroy(s_frameMesh);
            s_frameMesh = BuildActivateFrameMesh(w, h, band, thick, w * Mathf.Clamp01(UnitActivateTuning.FrameCornerShare));
            s_frameMeshKey = key;
            return s_frameMesh;
        }

        // ---------------------------------------------------------------- 单位：上浮放大

        private static ActivateFloat FloatOf(UnitVisual v)
            => v.Activate ?? (v.Activate = new ActivateFloat { BaseScale = v.Wrapper.localScale });

        /// <summary>写当前高度/倍率（偏移记账：位置只加增量，缩放=基准×倍率）。wrapper 已销毁=无操作。</summary>
        private static void ActivateApply(UnitVisual v, ActivateFloat st, float height, float mul)
        {
            var w = v.Wrapper;
            if (w == null) return;
            w.position += Vector3.up * (height - st.Applied.y);
            st.Applied = Vector3.up * height;
            st.Mul = mul;
            w.localScale = Vector3.Scale(st.BaseScale, Vector3.one * mul);
        }

        /// <summary>瞬时归位（撤净偏移、缩放回基准）。从未浮起/wrapper 已销毁=无操作。</summary>
        private static void ActivateRestore(UnitVisual v)
        {
            if (v.Activate == null || v.Wrapper == null) return;
            ActivateApply(v, v.Activate, 0f, 1f);
        }

        /// <summary>卡牌本体（用户规格）的世界高度/放大：规格单位 × SpecUnitToWorld。</summary>
        private static float CardLiftWorld => Mathf.Max(0f, UnitActivateTuning.CardLiftSpec) * Mathf.Max(0f, UnitActivateTuning.SpecUnitToWorld);
        private static float FrameLiftWorld => Mathf.Max(0f, UnitActivateTuning.FrameLiftSpec) * Mathf.Max(0f, UnitActivateTuning.SpecUnitToWorld);

        /// <summary>上浮段：单位（模型+脚下卡）从当前高度/倍率缓出到卡牌本体规格（同一单位接连发动=从现状接力）；
        /// 脚下卡背切跟随（UnitCardPlate.SetFollow——卡随单位走）；卡面高亮起手闪到峰值再回落到持续亮度。
        /// 单位销毁/场次易主=提前返回。</summary>
        private async UniTask ActivateRiseAsync(UnitVisual v)
        {
            var st = FloatOf(v);
            int ver = ++st.Version;
            float h0 = st.Applied.y, s0 = st.Mul;
            float lift = CardLiftWorld;
            float scale = Mathf.Max(0.01f, UnitActivateTuning.CardScale);
            float dur = Mathf.Max(0.01f, UnitActivateTuning.RiseSeconds);
            float flash = Mathf.Max(0.01f, UnitActivateTuning.CardGlowFlash);
            float sustain = Mathf.Max(0.01f, UnitActivateTuning.CardGlowSustain);
            var glow = ActivateGlowOf(v);
            float t0 = Time.realtimeSinceStartup;
            if (v.CardPlate != null) v.CardPlate.SetFollow(true);
            while (true)
            {
                float k = Mathf.Clamp01((Time.realtimeSinceStartup - t0) / dur);
                float e = 1f - (1f - k) * (1f - k); // 缓出：弹起后减速停顶
                ActivateApply(v, st, Mathf.Lerp(h0, lift, e), Mathf.Lerp(s0, scale, e));
                SetActivateGlow(glow, k, Mathf.Lerp(flash, sustain, e));
                if (k >= 1f || v.Wrapper == null || st.Version != ver) return;
                await UniTask.Yield();
            }
        }

        /// <summary>尾段（fire-and-forget，自持视觉门到落回）：顶部停留（卡框逐层从卡的边框飞到位并呼吸）→
        /// 卡框淡出上飘 / 卡面高亮收 / 单位落回并行 → 收尾。停留时长=本帧其余演出在途期间（本演出自占
        /// 1 票，门计数&gt;1 即还有别人），不低于最短停留（另保底等卡框全部到位）、不超过上限。
        /// 单位中途销毁（本步效果送走自己/拆屏）=即刻收场。</summary>
        private async UniTaskVoid ActivateHoldSettleAsync(UnitVisual v)
        {
            var st = v.Activate;
            int ver = st != null ? st.Version : -1;
            var frames = new List<ActivateFrame>();
            var glow = ActivateGlowOf(v);
            try
            {
                // 透明卡框：从卡的边框出发（外沿贴卡边框、贴着卡面），阶梯上浮放大到卡框规格
                float travel = Mathf.Max(0f, FrameLiftWorld - CardLiftWorld); // 卡框终点比浮起的卡面再高这么多
                float frameTravel = Mathf.Max(0.02f, UnitActivateTuning.FrameTravelSeconds);
                float stagger = Mathf.Max(0f, UnitActivateTuning.FrameStaggerSeconds);
                SpawnActivateFrames(v, frames, travel, frameTravel, stagger);
                float settleDur = Mathf.Max(0.01f, UnitActivateTuning.SettleSeconds);
                float fadeDur = Mathf.Max(0.01f, UnitActivateTuning.FadeSeconds);

                float t0 = Time.realtimeSinceStartup;
                while (v.Wrapper != null && st.Version == ver)
                {
                    float t = Time.realtimeSinceStartup - t0;
                    float pulse = 0.85f + 0.15f * Mathf.Sin(t * (2f * Mathf.PI) / Mathf.Max(0.05f, UnitActivateTuning.PulsePeriodSeconds));
                    UpdateActivateFrames(frames, t, 1f, travel, frameTravel, pulse);
                    SetActivateGlow(glow, 1f, UnitActivateTuning.CardGlowSustain * pulse);
                    // 停留下限：最短停留，且至少等卡框全部飞到位再多看一拍
                    float holdMin = Mathf.Max(UnitActivateTuning.HoldMinSeconds, stagger * (frames.Count - 1) + frameTravel + 0.12f);
                    if (t >= UnitActivateTuning.HoldMaxSeconds) break;
                    if (t >= holdMin && _visualsInFlight <= 1) break;
                    await UniTask.Yield();
                }

                // 落回段：卡框淡出（边淡边再上飘一点）、卡面高亮收、单位落回——并行
                float held = Time.realtimeSinceStartup - t0;
                float h0 = st.Applied.y, s0 = st.Mul;
                float t1 = Time.realtimeSinceStartup;
                while (v.Wrapper != null && st.Version == ver)
                {
                    float el = Time.realtimeSinceStartup - t1;
                    float k = Mathf.Clamp01(el / settleDur);
                    float e = k * k * (3f - 2f * k); // 缓入缓出：软着陆
                    ActivateApply(v, st, h0 * (1f - e), Mathf.Lerp(s0, 1f, e));
                    float fade = 1f - Mathf.Clamp01(el / fadeDur);
                    UpdateActivateFrames(frames, held + el, fade, travel * 1.08f, frameTravel,
                        0.85f + 0.15f * Mathf.Sin((held + el) * (2f * Mathf.PI) / Mathf.Max(0.05f, UnitActivateTuning.PulsePeriodSeconds)));
                    SetActivateGlow(glow, fade, UnitActivateTuning.CardGlowSustain);
                    if (k >= 1f) break;
                    await UniTask.Yield();
                }
            }
            finally
            {
                DestroyActivateFrames(frames);
                if (glow != null) glow.enabled = false; // 卡面高亮收起（已随 wrapper 销毁=跳过）
                if (st.Version == ver)
                {
                    ActivateRestore(v); // 浮点残差/超时兜底归位（wrapper 已销毁=无操作）
                    if (v.CardPlate != null) v.CardPlate.SetFollow(false); // 脚下卡背回钉格
                }
                EndVisual();
            }
        }

        // ---------------------------------------------------------------- 卡面高亮

        /// <summary>取/建单位的卡面高亮覆盖片（材质缺=返 null：只做上浮不高亮）。</summary>
        private static Renderer ActivateGlowOf(UnitVisual v)
        {
            if (v.CardPlate == null || !ActivateMatsReady()) return null;
            return v.CardPlate.EnsureGlow(_cardGlowMat);
        }

        /// <summary>写卡面高亮的显隐与明暗（Tide/BattleActivateGlow 的 _Alpha/_Intensity，经 MPB）。</summary>
        private static void SetActivateGlow(Renderer glow, float alpha, float intensity)
        {
            if (glow == null) return;
            bool on = alpha > 0.001f;
            if (glow.enabled != on) glow.enabled = on;
            if (!on) return;
            glow.GetPropertyBlock(s_mpb);
            s_mpb.SetFloat("_Alpha", Mathf.Clamp01(alpha));
            s_mpb.SetFloat("_Intensity", Mathf.Max(0f, intensity));
            glow.SetPropertyBlock(s_mpb);
        }

        // ---------------------------------------------------------------- 透明卡框

        /// <summary>建卡框各层（玻璃轨实例，挂单位 wrapper 下）。出发位=卡面中心上方（外沿贴卡边框、贴着
        /// 卡面抬 2mm 防叠面），朝向=卡面朝向（横置的卡框跟着转）。材质/网格缺=不建（只做上浮）。</summary>
        private void SpawnActivateFrames(UnitVisual v, List<ActivateFrame> frames, float travel, float frameTravel, float stagger)
        {
            if (!ActivateMatsReady() || v.CardPlate == null || v.Wrapper == null) return;
            var mesh = ActivateFrameMesh(ActivateCardSize(v));
            if (mesh == null) return;
            Transform w = v.Wrapper, plate = v.CardPlate.transform;
            // 网格的 +Z 是卡的长边方向：对齐卡面本地 +Y 在水平面上的投影（卡面平贴无俯仰）
            Vector3 longAxis = plate.up;
            longAxis.y = 0f;
            Quaternion rot = Quaternion.LookRotation(longAxis.sqrMagnitude > 1e-8f ? longAxis.normalized : Vector3.forward, Vector3.up);
            Quaternion localRot = Quaternion.Inverse(w.rotation) * rot;
            Vector3 localPos = w.InverseTransformPoint(plate.position) + Vector3.up * (0.002f / Mathf.Max(1e-4f, w.lossyScale.y));
            // 卡框与卡面同吃 wrapper 缩放（基准本地缩放=1）：出发时外沿贴住「实渲的」卡边框（含激活放大），
            // 终点=实渲卡面 × (1 + 20% × 份额)；只有上浮量按世界距离折算（见 UpdateActivateFrames）
            Vector3 inv = Vector3.one;
            float hasScene = SceneColorAvailable() ? 1f : 0f;
            int n = Mathf.Max(1, UnitActivateTuning.FrameCount);
            for (int i = 0; i < n; i++)
            {
                var go = new GameObject("fx-activate-frame");
                go.transform.SetParent(w, false);
                go.transform.localPosition = localPos;
                go.transform.localRotation = localRot;
                go.transform.localScale = inv;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                // 两个子网格（同一份三角形）配背面/正面两个材质：本管线对多 pass shader 只画第一个 pass（见 shader
                // 头注），先背后正改由两个材质各自的单 pass + 渲染队列（背面 +58 先于正面 +60）保证。背面材质缺=只画正面。
                r.sharedMaterials = _glassBackMat != null ? new[] { _glassBackMat, _glassMat } : new[] { _glassMat };
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                var mpb = new MaterialPropertyBlock();
                mpb.SetFloat("_HasSceneColor", hasScene);
                mpb.SetFloat("_HueOffset", 0.11f * i); // 各层光谱错位
                mpb.SetFloat("_Alpha", 0f);
                r.SetPropertyBlock(mpb);
                r.enabled = false; // 到各自的出发时刻才显
                frames.Add(new ActivateFrame
                {
                    T = go.transform, Rend = r, Mpb = mpb,
                    BaseLocalPos = localPos, BaseLocalScale = inv,
                    Fraction = (i + 1f) / n,
                    StartAt = i * stagger,
                });
            }
        }

        /// <summary>卡框逐帧推进：t=停留期已过秒数；fade=整体淡入淡出系数（0=全透明）。每层到点才显，
        /// 从卡的边框缓出飞到自己的终点（份额 × 上浮量/放大量），淡出期多飘 8% 作余韵。</summary>
        private static void UpdateActivateFrames(List<ActivateFrame> frames, float t, float fade,
            float travel, float frameTravel, float pulse)
        {
            const float fadeIn = 0.06f;
            for (int i = 0; i < frames.Count; i++)
            {
                var f = frames[i];
                if (f.T == null) continue; // 随 wrapper 销毁
                float local = t - f.StartAt;
                if (local < 0f)
                {
                    if (f.Rend.enabled) f.Rend.enabled = false;
                    continue;
                }
                float k = Mathf.Clamp01(local / frameTravel);
                float e = 1f - (1f - k) * (1f - k); // 缓出
                float parentScaleY = f.T.parent != null ? Mathf.Max(1e-4f, Mathf.Abs(f.T.parent.lossyScale.y)) : 1f;
                f.T.localPosition = f.BaseLocalPos + Vector3.up * (travel * f.Fraction * e / parentScaleY);
                f.T.localScale = Vector3.Scale(f.BaseLocalScale, Vector3.one * (1f + (UnitActivateTuning.FrameScale - 1f) * f.Fraction * e));
                float alpha = fade * Mathf.Clamp01(local / fadeIn);
                bool on = alpha > 0.001f;
                if (f.Rend.enabled != on) f.Rend.enabled = on;
                if (!on) continue;
                f.Mpb.SetFloat("_Alpha", alpha);
                f.Mpb.SetFloat("_Intensity", pulse);
                f.Rend.SetPropertyBlock(f.Mpb);
            }
        }

        private static void DestroyActivateFrames(List<ActivateFrame> frames)
        {
            for (int i = 0; i < frames.Count; i++)
            {
                var f = frames[i];
                if (f.T == null) continue;
                if (Application.isPlaying) Object.Destroy(f.T.gameObject);
                else Object.DestroyImmediate(f.T.gameObject);
            }
            frames.Clear();
        }

        // ---------------------------------------------------------------- 玻璃轨网格

        private const int FrameArcSegments = 6;     // 每个圆角的弧段数
        private const int FrameEdgeSegments = 2;    // 每条直边的段数
        private const int FrameProfileSegments = 6; // 截面（半椭圆）段数

        /// <summary>透明卡框网格：沿圆角矩形卡边框扫掠的半椭圆截面玻璃轨（XZ 平放、Y 向上，单位=世界
        /// 单位）。外沿贴卡边框（半宽 w/2、半高 h/2、圆角 cornerR），截面宽 band、高 thick；法线=椭圆
        /// 法线（连续，硬边不出折角）——真玻璃 shader（Tide/BattleActivateGlass）靠它算折射/菲涅耳/高光。
        /// 底面敞开（贴着卡面看不见）；两端沿轮廓闭合无需端盖。uv.x=沿边框周向 0..1（光谱铺开用）。
        /// 同一份三角形铺成两个子网格：材质槽 0=背面材质（Cull Front）、槽 1=正面材质（Cull Back）——
        /// 先背后正的实心玻璃层次（绕序=Unity 正面口径：从法线一侧看顺时针，与内置 Quad 同向，2026-12-13 普查 384/384）。</summary>
        private static Mesh BuildActivateFrameMesh(float w, float h, float band, float thick, float cornerR)
        {
            // ① 外轮廓采样：点 / 外法线 / 累计长度（圆角矩形：4 段圆弧 + 4 条直边）
            float a = w * 0.5f, b = h * 0.5f;
            float r = Mathf.Clamp(cornerR, 0f, Mathf.Min(a, b) - 1e-4f);
            float cx = a - r, cz = b - r; // 四个圆角圆心的半距
            var centers = new[]
            {
                new Vector2(cx, cz), new Vector2(-cx, cz), new Vector2(-cx, -cz), new Vector2(cx, -cz),
            };
            int samples = 4 * (FrameArcSegments + FrameEdgeSegments);
            var pts = new Vector2[samples + 1];   // 末位=闭合重复首采样（uv 接缝）
            var nrm = new Vector2[samples + 1];
            var cum = new float[samples + 1];
            int n = 0;
            for (int c = 0; c < 4; c++)
            {
                for (int k = 0; k < FrameArcSegments; k++)
                {
                    float rad = (c * 90f + 90f * k / FrameArcSegments) * Mathf.Deg2Rad;
                    var d = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
                    pts[n] = centers[c] + d * r;
                    nrm[n] = d;
                    n++;
                }
                // 本圆角收尾处到下一圆角起点之间的直边
                float endRad = (c + 1) * 90f * Mathf.Deg2Rad;
                var nd = new Vector2(Mathf.Cos(endRad), Mathf.Sin(endRad));
                Vector2 from = centers[c] + nd * r;
                Vector2 to = centers[(c + 1) % 4] + nd * r;
                for (int j = 0; j < FrameEdgeSegments; j++)
                {
                    pts[n] = Vector2.Lerp(from, to, (float)j / FrameEdgeSegments);
                    nrm[n] = nd;
                    n++;
                }
            }
            pts[samples] = pts[0];
            nrm[samples] = nrm[0];
            for (int i = 1; i <= samples; i++) cum[i] = cum[i - 1] + Vector2.Distance(pts[i - 1], pts[i]);
            float total = Mathf.Max(1e-6f, cum[samples]);

            // ② 沿轮廓扫掠半椭圆截面：φ=0 外沿（法线朝外水平）→ π/2 顶（朝上）→ π 内沿（朝内水平）
            int rows = FrameProfileSegments + 1, cols = samples + 1;
            var verts = new Vector3[rows * cols];
            var norms = new Vector3[verts.Length];
            var uvs = new Vector2[verts.Length];
            float halfBand = Mathf.Max(1e-5f, band * 0.5f);
            float hgt = Mathf.Max(1e-5f, thick);
            for (int i = 0; i < cols; i++)
            {
                Vector2 p = pts[i], d = nrm[i];
                float u = cum[i] / total;
                for (int k = 0; k < rows; k++)
                {
                    float phi = Mathf.PI * k / FrameProfileSegments;
                    float cos = Mathf.Cos(phi), sin = Mathf.Sin(phi);
                    float across = halfBand * cos - halfBand; // 相对外沿：0=外沿，-band=内沿
                    int idx = i * rows + k;
                    verts[idx] = new Vector3(p.x + d.x * across, hgt * sin, p.y + d.y * across);
                    norms[idx] = new Vector3(d.x * cos / halfBand, sin / hgt, d.y * cos / halfBand).normalized;
                    uvs[idx] = new Vector2(u, (float)k / FrameProfileSegments);
                }
            }

            // ③ 三角面：绕序按「几何法向与顶点法线同向」定（Unity 正面=从法线一侧看顺时针）；退化面跳过
            var tris = new List<int>(samples * FrameProfileSegments * 6);
            for (int i = 0; i < samples; i++)
                for (int k = 0; k < FrameProfileSegments; k++)
                {
                    int a0 = i * rows + k, b0 = a0 + 1, c0 = a0 + rows, d0 = c0 + 1; // (i,k) (i,k+1) (i+1,k) (i+1,k+1)
                    PushFrameTri(tris, verts, norms, a0, b0, c0);
                    PushFrameTri(tris, verts, norms, b0, d0, c0);
                }

            var mesh = new Mesh { name = "BattleActivateFrame" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 2; // 槽 0=背面材质、槽 1=正面材质（同一份三角形，见方法注）
            mesh.SetTriangles(tris, 0);
            mesh.SetTriangles(tris, 1);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void PushFrameTri(List<int> tris, Vector3[] verts, Vector3[] norms, int v0, int v1, int v2)
        {
            var geo = Vector3.Cross(verts[v1] - verts[v0], verts[v2] - verts[v0]);
            if (geo.sqrMagnitude < 1e-14f) return; // 退化（尖角处重合点）
            bool front = Vector3.Dot(geo, norms[v0] + norms[v1] + norms[v2]) > 0f;
            tris.Add(v0);
            tris.Add(front ? v1 : v2);
            tris.Add(front ? v2 : v1);
        }
    }
}

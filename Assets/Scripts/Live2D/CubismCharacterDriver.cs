/**
 * Live2D 立绘驱动：Idle（鼠标跟随 + 呼吸微动）+ 动作播放（CubismMotionController / OW 模式）+ 口型 + 表情。
 *
 * 范围说明：只做立绘表现层，不做摄像头追踪，也不做骨骼动画重定向
 * （骨骼重定向见 docs/Live2D接入说明_2026-12.md 的「未来拓展」，尚未实现）。
 *
 * Idle 的组成：
 *   1. 头部/眼珠/身体按「鼠标（或点击位置）相对角色屏幕锚点的偏移」跟随，归一化到 -1~1；
 *   2. 叠加一个极小幅度、双频不同步的漂移，保证参数始终在动——物理（physics3.json）以参数为输入，
 *      参数完全静止时弹簧会收敛到静止，之后再动会有一下迟滞，所以保留这点微动；
 *   3. 呼吸走 ParamBreath；
 *   4. 整只立绘再做一层 Transform 级晃动（位移 + 微转），按屏幕高度比例给幅度。
 *
 * 相机（2026-12-03 修复）：不能用 Camera.main 一条路——它要求相机的 Tag 是 MainCamera，
 * 本项目两个场景的相机都是 Untagged，导致 Camera.main == null、鼠标跟随恒为 0。
 * 现在走 ResolveCamera()：Camera.main → 渲染到屏幕且深度最高的已启用相机 → 场景任意相机，
 * 并且每帧在 null 时重试一次（相机可能晚于本组件创建）。
 *
 * 参数命名（2026-12-03 实测，重要）：
 *   模型按 rig 分两类。Cubism 标准直驱模型（奶蛙）把头部角度写在 ParamAngleX/Y/Z 上；
 *   VTube Studio 系模型（重音テト、猫娘）把 ParamAngleX/Y/Z 当成**物理输出**，
 *   physics3.json 用 ParamAngleXIN/YIN/ZIN 作输入、每帧把结果写回 ParamAngleX/Y/Z。
 *   因此本组件对同一通道按「*IN 优先、标准名兜底」两个 ID 都写一遍：
 *   物理接管时 IN 生效（X/Y/Z 的写入会被物理覆盖，无害），没有物理时标准名直驱生效。
 *   实测（Cubism Core 遍历顶点）：重音テト写 ParamAngleX 的形变是 0.017 单位/30°，
 *   但物理每帧会用 ParamAngleXIN(=0) 把它盖掉，所以只写标准名时画面完全不动。
 *
 * 时序：LateUpdate + 执行顺序 -50，早于 CubismUpdateController（默认 0）的 LateUpdate，
 * 保证参数在物理求值和 Cubism Core 重算顶点之前写入；动作播放期间本组件让出参数控制权。
 *
 * 事件动画里的「笑」（2026-12-09 变身演出：奶蛙捧腹大笑）：与点头/摇头同级，一次性、由对话层触发、
 * 不进待机。PlayLaugh 在已绑定的配音音源上播 clip，播放期间按音源响度包络让 ParamAngleY 与
 * ParamBodyAngleY 上下晃动（每个「哈」向前/向下一次），播完自动回正并发 LaughFinished——
 * 换回本体（Live2DFormSwitcher）靠这个通知。算法见 TickLaugh / FollowLaughRhythm。
 */

using System.Collections.Generic;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Framework.Expression;
using Live2D.Cubism.Framework.Motion;
using Live2D.Cubism.Framework.MotionFade;
using Live2D.Cubism.Framework.MouthMovement;
using UnityEngine;

namespace Tide.Live2D
{
    /// <summary>
    /// 单个 Live2D 立绘的统一驱动入口：Idle（鼠标跟随）、动作、口型、表情。
    /// 挂在模型根节点（<see cref="CubismModel"/> 所在物体）上。
    /// </summary>
    [DefaultExecutionOrder(-50)]
    [DisallowMultipleComponent]
    public sealed class CubismCharacterDriver : MonoBehaviour
    {
        /// <summary>
        /// 一次性事件动作。点头/摇头属于"对话里的回应"，由调用方（对话/剧情）触发，
        /// 不参与待机自动播放——肢体语言太强，放进 idle 会显得角色一直在点头。
        /// </summary>
        public enum GestureKind
        {
            None = 0,

            /// <summary>点头：pitch 先下后回正。</summary>
            Nod = 1,

            /// <summary>摇头：yaw 左右一个来回。</summary>
            ShakeHead = 2,
        }

        #region Serialized

        [Header("引用（留空自动在自身查找）")]
        [SerializeField]
        private CubismModel _model;

        [SerializeField]
        private CubismMotionController _motionController;

        [SerializeField]
        private CubismExpressionController _expressionController;

        [SerializeField]
        private CubismMouthController _mouthController;

        [Header("动作（OW 模式）")]
        /// <summary>按名播放时使用的剪辑表。CubismMotionController 不暴露内部剪辑列表，只能在这里登记。</summary>
        [SerializeField]
        private AnimationClip[] _motionClips;

        [Header("Idle：鼠标跟随")]
        [SerializeField]
        private bool _enableLook = true;

        /// <summary>取屏幕坐标用的相机，留空用 Camera.main。</summary>
        [SerializeField]
        private Camera _camera;

        /// <summary>角色的屏幕锚点，留空用本节点位置（建议指向头部附近，跟随手感更准）。</summary>
        [SerializeField]
        private Transform _anchor;

        /// <summary>指针偏移多少（以屏幕高度为 1）算“满偏”。0.5 表示离锚点半个屏高就到最大转角。</summary>
        [SerializeField, Range(0.1f, 2f)]
        private float _lookRadius = 0.5f;

        /// <summary>满偏时头部左右转多少度（yaw）。重音テト 的 ParamAngleX 量程 ±30，这里取满量程。</summary>
        [SerializeField, Range(0f, 45f)]
        private float _headYawDegrees = 30f;

        /// <summary>满偏时头部俯仰多少度（pitch）。量程 ±30，取 22 留出与摆动叠加的余量。</summary>
        [SerializeField, Range(0f, 45f)]
        private float _headPitchDegrees = 22f;

        /// <summary>满偏时头部侧倾多少度（跟随左右移动时的轻微歪头）。</summary>
        [SerializeField, Range(0f, 20f)]
        private float _headRollDegrees = 8f;

        /// <summary>满偏时身体倾斜多少度。</summary>
        [SerializeField, Range(0f, 20f)]
        private float _bodyLeanDegrees = 6f;

        /// <summary>满偏时眼珠偏移（参数范围 -1~1）。</summary>
        [SerializeField, Range(0f, 1.5f)]
        private float _eyeTracking = 0.8f;

        /// <summary>叠加的微动幅度（归一化单位），保证参数不静止、物理不“睡着”。</summary>
        [SerializeField, Range(0f, 0.3f)]
        private float _idleDrift = 0.04f;

        [Header("Idle：头部三轴摆动（物理主控）")]
        /// <summary>
        /// 头部 X 轴摆幅（度）。该角度在 physics3.json 里带动 20+ 条链（头发/帽子/领结/衣服），
        /// 是整只立绘"活起来"的主杠杆。注意实际写入的是 ParamAngleXIN（物理输入），
        /// 见文件头「参数命名」；量程 ±30，6° 只占 20%，实测几乎看不出，所以默认给到 9°。
        /// </summary>
        [SerializeField, Range(0f, 20f)]
        private float _idleSwayXDegrees = 9f;

        /// <summary>头部 Y 轴摆幅（度）。量程 ±30。</summary>
        [SerializeField, Range(0f, 20f)]
        private float _idleSwayYDegrees = 5.5f;

        /// <summary>
        /// 头部 Z 轴摆幅（度），负责"歪头"的层次感。
        /// ParamAngleZ 量程只有 ±10，是三个轴里单位角度最"看得见"的一个，给到 4.5°。
        /// </summary>
        [SerializeField, Range(0f, 20f)]
        private float _idleSwayZDegrees = 4.5f;

        /// <summary>X 轴摆动周期（秒）。三个轴周期互不相同，避免同相后看起来像整体平移。</summary>
        [SerializeField, Range(1f, 20f)]
        private float _swayPeriodX = 4.6f;

        [SerializeField, Range(1f, 20f)]
        private float _swayPeriodY = 6.1f;

        [SerializeField, Range(1f, 20f)]
        private float _swayPeriodZ = 5.3f;

        [Header("Idle：呼吸")]
        [SerializeField]
        private bool _enableBreath = true;

        /// <summary>
        /// 呼吸是否作为叠加层与动作并行。
        /// true：每帧都写 ParamBreath，动作播放期间也照常呼吸（等价于一条只带该通道的叠加层）；
        /// false：只在没有动作时呼吸。
        /// 注意：若某个动作本身也 key 了 ParamBreath，本组件在帧末写入会覆盖它。
        /// </summary>
        [SerializeField]
        private bool _breathAlways = true;

        /// <summary>
        /// 呼吸时躯干上下起伏的幅度（ParamBodyAngleY 的度数）。
        /// ParamBreath 在本模型里是物理输入，驱动头发/衣服/手/尾巴共 15 条链；本体不绑它，单拉几乎看不见。
        /// 但 ParamBodyAngleY 在重音テト/猫娘 上都是物理**输出**，本组件写入会被覆盖——
        /// 这两个模型的可见呼吸靠 ParamBreath 带动的物理链 + 整体位移（<see cref="_breathVisualRoot"/>），
        /// 本字段只在躯干角直驱的模型上有效。
        /// </summary>
        [SerializeField, Range(0f, 10f)]
        private float _breathBodyDegrees = 1.5f;

        /// <summary>
        /// 可选：呼吸时整体上下位移的视觉根节点（留空则不做位移）。
        /// 2D 立绘里"整体轻微起伏"是最直观的呼吸暗示，比任何参数形变都明显。
        /// </summary>
        [SerializeField]
        private Transform _breathVisualRoot;

        /// <summary>视觉根节点的上下位移幅度（世界单位），与 <see cref="_breathVisualRoot"/> 配套。</summary>
        [SerializeField, Range(0f, 0.5f)]
        private float _breathLift = 0.03f;

        [SerializeField, Range(0f, 1f)]
        private float _breathDepth = 0.5f;

        /// <summary>呼吸周期（秒）。</summary>
        [SerializeField, Range(1f, 10f)]
        private float _breathPeriod = 3.8f;

        [Header("Idle：整体晃动（Transform 级）")]
        /// <summary>
        /// 是否让整只立绘做轻微的整体位移 + 微转。
        /// 这两类模型的头部角度满量程也只有画布高的 4~5%（见 docs/Live2D接入说明_2026-12.md §3），
        /// 光靠参数形变很难看出"在动"，整体位移是立绘 idle 里最直观的一层。关掉则只剩参数形变。
        /// </summary>
        [SerializeField]
        private bool _enableFigureSway = true;

        /// <summary>
        /// 整体摆幅（占屏幕高度的比例）。0.012 在 1080p 下约 13 px。
        /// 横向 = (0.6×摆动 + 0.8×跟随) × 该值；纵向 = (0.5×呼吸 + 0.3×跟随) × 该值。
        /// 按屏幕比例给，换分辨率/换相机距离都不用重调。
        /// </summary>
        [SerializeField, Range(0f, 0.08f)]
        private float _figureSwayRatio = 0.012f;

        [Header("事件动作：点头 / 摇头（一次性，由对话调用）")]
        /// <summary>
        /// 点头幅度（度）。一次性事件，<see cref="Nod"/> 触发；写 `ParamAngleY*`，物理链会跟着晃。
        /// 默认参数是"普通对话"的强度，不是待机的一部分。
        /// </summary>
        [SerializeField, Range(0f, 30f)]
        private float _nodDegrees = 9f;

        /// <summary>点头时长（秒）。</summary>
        [SerializeField, Range(0.2f, 1.5f)]
        private float _nodSeconds = 0.5f;

        /// <summary>摇头幅度（度）。一次性事件，<see cref="ShakeHead"/> 触发；写 `ParamAngleX*`。</summary>
        [SerializeField, Range(0f, 30f)]
        private float _shakeHeadDegrees = 11f;

        /// <summary>摇头时长（秒）。</summary>
        [SerializeField, Range(0.3f, 2f)]
        private float _shakeHeadSeconds = 0.75f;

        [Header("事件动作：笑（按配音节奏上下晃动，PlayLaugh 触发）")]
        /// <summary>
        /// 笑的时候「角度 Y」（ParamAngleY）晃动的下限/上限（度）。2026-12-09 用户定案 -12~12；
        /// 参数量程 ±30，写之前仍会按各参数自身范围钳制。
        /// </summary>
        [SerializeField, Range(-30f, 30f)]
        private float _laughHeadMin = -12f;

        [SerializeField, Range(-30f, 30f)]
        private float _laughHeadMax = 12f;

        /// <summary>
        /// 笑的时候「身体 Y」（ParamBodyAngleY，前后俯仰）晃动的下限/上限（度）。
        /// 2026-12-09 用户定案 -3~10：整体略前倾（捧腹），每个「哈」再往前一下。参数量程 ±10。
        /// </summary>
        [SerializeField, Range(-10f, 10f)]
        private float _laughBodyMin = -3f;

        [SerializeField, Range(-10f, 10f)]
        private float _laughBodyMax = 10f;

        /// <summary>
        /// 取音源末尾多长一段采样算响度（秒）。太短（&lt;10ms）只覆盖一两个基音周期、响度会抖；
        /// 太长会把「哈」与「哈」之间的起伏抹平。实际缓冲区取最接近的 2 的幂（GetOutputData 的要求）。
        /// </summary>
        [SerializeField, Range(0.005f, 0.1f)]
        private float _laughWindowSeconds = 0.0213f;

        /// <summary>快包络时间常数（秒）：跟得上单个「哈」的起落（实测笑声约 5.6 次/秒）。</summary>
        [SerializeField, Range(0.005f, 0.1f)]
        private float _laughFastSeconds = 0.02f;

        /// <summary>慢基准时间常数（秒）：比「哈」的间隔长得多，代表这一段的整体响度。</summary>
        [SerializeField, Range(0.05f, 1f)]
        private float _laughSlowSeconds = 0.2f;

        /// <summary>慢基准低于该 RMS 视为静音（没有笑声），晃动幅度归零、停在范围中点。</summary>
        [SerializeField, Range(0f, 0.5f)]
        private float _laughGateRms = 0.03f;

        /// <summary>慢基准达到该 RMS 算「足够响」，晃动幅度给满。两条笑声实测整体 RMS 中位 0.17~0.28。</summary>
        [SerializeField, Range(0.01f, 1f)]
        private float _laughFullRms = 0.2f;

        /// <summary>
        /// 节奏增益：快包络相对慢基准的起伏比例 × 该值 = 摆到 0.5±0.5 的哪一段。
        /// 2026-12-09 用 12.19s 奶蛙笑声离线标定：2.0 时映射信号铺满全范围、两端各约 10% 时间顶格。
        /// </summary>
        [SerializeField, Range(0.5f, 8f)]
        private float _laughRhythmGain = 2f;

        /// <summary>
        /// 兜底节奏（次/秒）：配音在播但一直读不到输出数据（无音频设备/输出被禁用）时，
        /// 超过 <see cref="_laughNoDataSeconds"/> 仍无数据就改按这个固定频率晃，保证演出不至于完全不动。
        /// </summary>
        [SerializeField, Range(1f, 12f)]
        private float _laughFallbackRate = 5.6f;

        /// <summary>读不到输出数据的判定时间（秒）。要长于配音开头的静音（当前笑声开头 0.23s）。</summary>
        [SerializeField, Range(0.1f, 2f)]
        private float _laughNoDataSeconds = 0.5f;

        /// <summary>播完后先在这么长时间内回正到范围中点，再发 <see cref="LaughFinished"/>。</summary>
        [SerializeField, Range(0f, 1f)]
        private float _laughTailSeconds = 0.2f;

        [Header("Idle：眨眼")]
        /// <summary>
        /// 是否自动眨眼。写 ParamEyeLOpen/ROpen（0 闭 ~ 1 开），两条曲线同步。
        /// 注意：参数能不能看见取决于 moc3 —— 官方示例（Mao/Ren 等）有闭眼形变；猫娘 的 98 个参数里
        /// 眼睛参数没有任何顶点/不透明度 keyform（实测），所以对它开眨眼是空操作。
        /// </summary>
        [SerializeField]
        private bool _enableBlink = true;

        /// <summary>两次眨眼的最小间隔（秒）。</summary>
        [SerializeField, Range(0.5f, 15f)]
        private float _blinkIntervalMin = 2.2f;

        /// <summary>两次眨眼的最大间隔（秒）。</summary>
        [SerializeField, Range(0.5f, 15f)]
        private float _blinkIntervalMax = 5.5f;

        /// <summary>闭眼用时（秒）。</summary>
        [SerializeField, Range(0.03f, 0.4f)]
        private float _blinkCloseSeconds = 0.09f;

        /// <summary>闭眼保持时间（秒）。0 就是纯三角波。</summary>
        [SerializeField, Range(0f, 0.3f)]
        private float _blinkHoldSeconds = 0.03f;

        /// <summary>睁眼用时（秒）。睁眼通常比闭眼慢一点，看起来才不"弹"。</summary>
        [SerializeField, Range(0.03f, 0.5f)]
        private float _blinkOpenSeconds = 0.16f;

        /// <summary>连眨（double blink）的概率。真实眨眼有相当比例是连眨两下。</summary>
        [SerializeField, Range(0f, 0.6f)]
        private float _blinkDoubleChance = 0.15f;

        [Header("Idle：猫耳")]
        /// <summary>
        /// 是否给耳朵加一层独立摆动。写 Ear_Position 这类参数（猫娘 = <c>Paramwarwz</c>），
        /// 物理链（<c>Paramear12</c>）会跟着甩出余韵。参数不存在则静默跳过。
        /// 参数表见 <see cref="EarParameterIds"/>。
        /// </summary>
        [SerializeField]
        private bool _enableEarMotion = true;

        /// <summary>
        /// 耳朵摆动的频率倍数（相对头部摆动的 <see cref="_swayPeriodX"/>）。
        /// 1.2 = 快 20%，周期 = `_swayPeriodX / 1.2`；三者不同周期才不会同拍。
        /// </summary>
        [SerializeField, Range(0.1f, 5f)]
        private float _earFrequencyScale = 1.2f;

        /// <summary>耳朵摆动的相位偏移（0~1 个周期），和头部摆动、眨眼拉开相位。</summary>
        [SerializeField, Range(0f, 1f)]
        private float _earPhase = 0.35f;

        /// <summary>耳朵摆幅（直接写进参数的值；猫娘 Ear_Position 量程 ±1）。</summary>
        [SerializeField, Range(0f, 1f)]
        private float _earSwayAmount = 0.3f;

        /// <summary>
        /// 眨眼过程中耳朵幅度的保留比例（0 = 完全停住）。
        /// 用"眨眼时压住耳朵"来保证两个动作错开，不会在闭眼那 0.3s 里耳朵同时在甩。
        /// </summary>
        [SerializeField, Range(0f, 1f)]
        private float _earAmountWhileBlinking = 0.25f;

        [Header("表情别名（对话里用语义名，避免写 Param/Param2）")]
        /// <summary>
        /// 别名表：左边是对话代码里用的名字（如「害羞」），右边是 model3.json 里 Expressions 的 Name
        /// （猫娘 的 Toggle_1/2/3 分别是 Param / Param2 / Param3）。留空则 <see cref="SetExpression(string)"/>
        /// 只认原始名。改表情内容要改 <c>expressions/*.exp3.json</c> 再重导，改生成的 .exp3.asset 会被覆盖。
        /// </summary>
        [SerializeField]
        private ExpressionAlias[] _expressionAliases = new ExpressionAlias[0];

        [Header("动作自动播放（_motionClips 非空时生效）")]
        /// <summary>
        /// 是否自动播放 <see cref="_motionClips"/> 里的动作。剪辑表为空时什么都不做。
        /// 官方示例 prefab（Mao/Ren/Natori…）本身没挂 CubismMotionController、Animator 也没 controller，
        /// 所以单单拖进场景是不会动的；打开这个开关后由驱动器补组件并隔一段时间随机播一条。
        /// </summary>
        [SerializeField]
        private bool _autoPlayMotion = true;

        /// <summary>两次自动动作之间的间隔（秒）。动作播放期间不计时。</summary>
        [SerializeField, Range(1f, 120f)]
        private float _autoPlayInterval = 9f;

        [Header("平滑")]
        /// <summary>参数向目标值收敛速度（1/秒）。</summary>
        [SerializeField, Range(1f, 60f)]
        private float _sharpness = 18f;

        /// <summary>口型收敛速度（1/秒）。</summary>
        [SerializeField, Range(1f, 60f)]
        private float _mouthSharpness = 30f;

        [Header("口型")]
        /// <summary>
        /// 说话音源。赋值后按输出 RMS 自动驱动口型；留空则只能手动 SetMouthOpening。
        /// 2026-12-09 起也是「笑」的音源：<see cref="PlayLaugh"/> 在它上面播 clip 并取响度包络当节奏。
        /// </summary>
        [SerializeField]
        private AudioSource _voiceSource;

        /// <summary>
        /// 未指定 <see cref="_voiceSource"/> 时，按名字自动找配音源（每 0.5s 重试一次）。
        /// 教学配音是运行期懒创建的（BattleTutorialDirector 第一次播解说时建 tutorial-voice），
        /// 没法在 Inspector 里提前指，所以用名字兜住。
        /// </summary>
        [SerializeField]
        private bool _autoBindVoiceSource = true;

        /// <summary>自动绑定的音源名（GameObject 名包含该串即可）。</summary>
        [SerializeField]
        private string _voiceSourceName = "tutorial-voice";

        /// <summary>
        /// 把 <see cref="CubismMouthController"/> 的混合模式强制改成 Override。
        /// 原因：SDK 默认是 Multiply（猫娘/Mao 的 prefab 都是 `BlendMode: 2`），而 Multiply 的实现是
        /// `Value *= (1 + (v-1)*w)`——基底 `ParamMouthOpenY` 为 0 时乘多少还是 0，口型永远是闭的。
        /// 改成 Override 后 `MouthOpening` 就是"绝对张开度"（0 闭 ~ 1 开）。
        /// 代价：动作/表情里 K 的嘴部曲线会被本组件每帧覆盖；要保留动作的嘴就关掉这个开关。
        /// </summary>
        [SerializeField]
        private bool _mouthBlendOverride = true;

        [SerializeField, Range(0f, 40f)]
        private float _voiceSensitivity = 12f;

        #endregion Serialized

        #region Runtime

        /// <summary>
        /// 头部 yaw 的写入目标。先写「*IN」（VTube Studio 系模型的物理输入），再写标准名。
        /// 两个都写：物理接管时 IN 驱动整条链（头 + 头发/帽子/领结/衣服 25 条链），
        /// 没有物理的模型只有标准名，直驱生效。详见文件头「参数命名」。
        /// </summary>
        private static readonly string[] YawParameterIds = { "ParamAngleXIN", "ParamAngleX" };

        /// <summary>头部 pitch 的写入目标，规则同 <see cref="YawParameterIds"/>。</summary>
        private static readonly string[] PitchParameterIds = { "ParamAngleYIN", "ParamAngleY" };

        /// <summary>头部 roll 的写入目标，规则同 <see cref="YawParameterIds"/>。</summary>
        private static readonly string[] RollParameterIds = { "ParamAngleZIN", "ParamAngleZ" };

        /// <summary>身体侧倾的写入目标，规则同 <see cref="YawParameterIds"/>。</summary>
        private static readonly string[] BodyLeanParameterIds = { "ParamBodyAngleXIN", "ParamBodyAngleX" };

        /// <summary>呼吸躯干起伏的写入目标，规则同 <see cref="YawParameterIds"/>。</summary>
        private static readonly string[] BreathBodyParameterIds = { "ParamBodyAngleYIN", "ParamBodyAngleY" };

        /// <summary>耳朵摆动的写入目标（存在的才写）。猫娘 = <c>Paramwarwz</c>（cdi3 名 Ear_Position）。</summary>
        private static readonly string[] EarParameterIds = { "Paramwarwz", "ParamEarL", "ParamEarR" };

        /// <summary>表情别名：对话代码里用 <see cref="Alias"/>，实际指向 model3.json 里 Expressions 的 <see cref="Expression"/>。</summary>
        [System.Serializable]
        private struct ExpressionAlias
        {
            public string Alias;
            public string Expression;
        }

        private readonly Dictionary<string, CubismParameter> _parameters = new Dictionary<string, CubismParameter>();
        private readonly float[] _voiceSamples = new float[256];

        private float _idleTime;
        private float _mouthTarget = 1f;
        private float _mouthCurrent = 1f;

        /// <summary>呼吸位移用的视觉根节点原始高度，运行期间以此为零点，避免累积漂移。</summary>
        private float _breathRootBaseY;

        /// <summary>
        /// 上一帧施加的整体晃动位移（世界向量）。算指针偏移时从锚点位置里扣掉它，
        /// 否则晃动会反过来改变指针偏移，形成自反馈（锚点默认就是被晃动的模型根节点）。
        /// </summary>
        private Vector3 _figureOffset;

        /// <summary>整体晃动的零点（世界坐标/旋转），Awake 时缓存，每帧在此基础上叠加偏移。</summary>
        private Vector3 _figureBasePosition;
        private Quaternion _figureBaseRotation;

        /// <summary>当前是否已经把晃动写进 Transform（用于关掉晃动时复位）。</summary>
        private bool _figureApplied;

        /// <summary>上一帧算出的归一化指针（-1~1），供整体晃动复用，避免重复采样。</summary>
        private Vector2 _poseLook;

        /// <summary>眨眼状态：&lt;0 表示睁眼等待中，&gt;=0 表示正在眨（已用时间，秒）。</summary>
        private float _blinkElapsed = -1f;

        /// <summary>距离下一次眨眼还有多久（秒）。</summary>
        private float _blinkNextIn;

        /// <summary>连眨时剩余的补眨次数。</summary>
        private int _blinkRepeats;

        /// <summary>自动播放动作的倒计时（秒）。</summary>
        private float _autoPlayTimer;

        /// <summary>配音源自动绑定的重试倒计时（秒）。</summary>
        private float _voiceBindCooldown;

        /// <summary>当前正在播的一次性事件动作。</summary>
        private GestureKind _gestureKind = GestureKind.None;

        /// <summary>当前事件动作已进行的时间（秒）。</summary>
        private float _gestureElapsed;

        /// <summary>本帧事件动作附加到 yaw / pitch 的角度（度）。</summary>
        private float _gestureYaw;
        private float _gesturePitch;

        /// <summary>起播宽限（秒）：这之内即使 isPlaying 还没翻上来也按「在播」处理（同 AmyVoicePlayer）。</summary>
        private const float LaughStartGraceSeconds = 0.1f;

        /// <summary>慢基准低于该值时用它做分母，避免静音段除零放大。</summary>
        private const float LaughMinReference = 0.02f;

        /// <summary>是否正在笑（PlayLaugh 起，到自然播完回正止）。</summary>
        private bool _laughing;

        /// <summary>笑的响度采样缓冲（2 的幂，长度由 _laughWindowSeconds 与输出采样率定）。</summary>
        private float[] _laughSamples;

        /// <summary>快包络 / 慢基准（RMS）。</summary>
        private float _laughFast;
        private float _laughSlow;

        /// <summary>节奏信号 0~1：0 = 范围下限，1 = 范围上限，0.5 = 中点（静止）。</summary>
        private float _laughK;

        /// <summary>本次笑的起播时刻（unscaled）与已进行时间（秒）。</summary>
        private float _laughStartedAt;
        private float _laughElapsed;

        /// <summary>回正阶段已用时间（秒）与回正起点（节奏信号）。</summary>
        private float _laughTailElapsed;
        private float _laughTailFromK;

        /// <summary>本次笑是否读到过输出数据（没有则启用兜底节奏）。</summary>
        private bool _laughHasData;

        #endregion Runtime

        #region Lifecycle

        private void Awake()
        {
            if (_model == null)
            {
                _model = GetComponent<CubismModel>();
            }

            if (_model == null)
            {
                Debug.LogError("[CubismCharacterDriver] 找不到 CubismModel，组件已禁用。", this);
                enabled = false;
                return;
            }

            if (_motionController == null)
            {
                _motionController = GetComponent<CubismMotionController>();
            }

            if (_expressionController == null)
            {
                _expressionController = GetComponent<CubismExpressionController>();
            }

            if (_mouthController == null)
            {
                _mouthController = GetComponent<CubismMouthController>();
            }

            if (_mouthController != null && _mouthBlendOverride)
            {
                // Multiply + 基底 0 = 永远闭着（见字段注释）。改成 Override，并把初值拉到"闭"。
                _mouthController.BlendMode = CubismParameterBlendMode.Override;
                _mouthTarget = 0f;
                _mouthCurrent = 0f;
            }

            if (_camera == null)
            {
                _camera = ResolveCamera();

                if (_camera == null)
                {
                    // 别再静默失败：这个项目的相机是 Untagged，Camera.main 为 null 过一次。
                    Debug.LogWarning("[CubismCharacterDriver] 场景里找不到可用相机，鼠标跟随会一直是 0。"
                        + "请在 Inspector 里直接指定 _camera，或给相机打 MainCamera 标签。", this);
                }
            }

            if (_anchor == null)
            {
                _anchor = transform;
            }

            // 整体晃动的零点。之后每帧都在这个基础上叠偏移，不做累加。
            _figureBasePosition = transform.position;
            _figureBaseRotation = transform.rotation;

            // 第一次眨眼也走随机间隔，避免进场景就眨一下。
            _blinkNextIn = Random.Range(_blinkIntervalMin, Mathf.Max(_blinkIntervalMin, _blinkIntervalMax));

            if (_breathVisualRoot != null)
            {
                _breathRootBaseY = _breathVisualRoot.localPosition.y;
            }

            foreach (var parameter in _model.Parameters)
            {
                if (!string.IsNullOrEmpty(parameter.Id))
                {
                    _parameters[parameter.Id] = parameter;
                }
            }

            // OW 模式与动画控制器互斥：Animator 有 controller 时会和 CubismMotionController 抢参数。
            var animator = GetComponent<Animator>();

            if (animator != null && animator.runtimeAnimatorController != null)
            {
                Debug.LogWarning("[CubismCharacterDriver] 检测到 Animator 已挂 AnimatorController，"
                    + "会与 CubismMotionController 争用参数；使用 OW 模式时请把 controller 置空。", this);
            }
        }

        private void Start()
        {
            // 进场 1 秒后再来第一个自动动作，避免一进场景就摆姿势。
            _autoPlayTimer = 1f;

            if (_autoPlayMotion && HasMotionClips())
            {
                EnsureMotionController();
            }
        }

        private void LateUpdate()
        {
            var deltaTime = Time.deltaTime;
            _idleTime += deltaTime;

            // 相机可能比本组件晚创建（或运行时才实例化），这里每帧兜底重试一次，避免永久失效。
            if (_camera == null)
            {
                _camera = ResolveCamera();
            }

            var weight = 1f - Mathf.Exp(-_sharpness * deltaTime);

            // 笑的包络跟随逐帧推进（与是否在播动作无关）；结果 _laughK 由 ApplyPose 写进参数。
            TickLaugh(deltaTime);

            // 动作播放期间参数归动作所有，本组件不写，避免互相覆盖。
            var motionPlaying = _motionController != null && _motionController.IsPlayingAnimation(0);

            if (!motionPlaying)
            {
                TickGesture(deltaTime);
                ApplyPose(weight);
                ApplyBlink(deltaTime);
                ApplyEar(weight);
            }
            else
            {
                // 动作里通常也 K 了眼睛，播放期间不抢；结束后重新计时，避免"动作一结束就猛眨"。
                _blinkElapsed = -1f;
                _blinkNextIn = Random.Range(_blinkIntervalMin, Mathf.Max(_blinkIntervalMin, _blinkIntervalMax));
            }

            // 呼吸是独立叠加层，动作播放期间也持续写入；动作不驱动 ParamBreath 时即可并行生效。
            if (_enableBreath && (_breathAlways || !motionPlaying))
            {
                ApplyBreath(weight);
            }

            // 整体晃动与姿态同生命周期：动作播放期间让位，避免与动作的位移动画冲突。
            if (!motionPlaying)
            {
                ApplyFigureSway();

                if (_autoPlayMotion && HasMotionClips())
                {
                    _autoPlayTimer -= deltaTime;

                    if (_autoPlayTimer <= 0f)
                    {
                        PlayRandomMotion();
                    }
                }
            }

            ApplyMouth(deltaTime);
        }

        #endregion Lifecycle

        #region Public API

        /// <summary>
        /// 播放动作。走 <see cref="CubismMotionController"/>，需要 prefab 处于 Original Workflow 导入模式。
        /// </summary>
        /// <param name="clip">.motion3.json 导入得到的 AnimationClip。</param>
        /// <param name="isLoop">是否循环。常驻动作（idle 类）传 true。</param>
        /// <param name="layerIndex">目标层，默认 0。</param>
        /// <param name="priority">优先级。常驻用 PriorityIdle，交互动作（点击反应）用 PriorityNormal。</param>
        public void PlayMotion(AnimationClip clip, bool isLoop = false, int layerIndex = 0, int priority = CubismMotionPriority.PriorityNormal)
        {
            if (_motionController == null || clip == null)
            {
                return;
            }

            _motionController.PlayAnimation(clip, layerIndex, priority, isLoop);
        }

        /// <summary>
        /// 按剪辑名播放（名字取自 <see cref="_motionClips"/> 里登记的动画名）。找不到返回 false。
        /// </summary>
        public bool PlayMotion(string clipName, bool isLoop = false, int layerIndex = 0, int priority = CubismMotionPriority.PriorityNormal)
        {
            var clip = FindClip(clipName);

            if (clip == null)
            {
                Debug.LogWarning("[CubismCharacterDriver] 找不到动作剪辑：" + clipName, this);
                return false;
            }

            PlayMotion(clip, isLoop, layerIndex, priority);
            return true;
        }

        /// <summary>layer 0 上是否有动作在播。</summary>
        public bool IsPlayingMotion()
        {
            return _motionController != null && _motionController.IsPlayingAnimation(0);
        }

        /// <summary>停止所有动作，参数立刻交回 Idle。</summary>
        public void StopMotion()
        {
            if (_motionController != null)
            {
                _motionController.StopAllAnimation();
            }
        }

        /// <summary>
        /// 重新采样整体晃动的零点与朝向（2026-12-08 主场景双模式改版）：
        /// 立绘被场景导演挂到 Main Camera 下并指定局部坐标后调用。Awake 里缓存的
        /// <c>_figureBasePosition/_figureBaseRotation</c> 不会随运行时改父/改位自动更新，
        /// 不调用这一口的话 LateUpdate 的 <see cref="ApplyFigureSway"/> 会每帧把模型写回旧世界位。
        /// 只动晃动零点，不重建口型/表情/物理状态。
        /// </summary>
        public void RebaseSwayOrigin()
        {
            if (_anchor == null)
            {
                _anchor = transform;
            }
            _figureBasePosition = transform.position;
            _figureBaseRotation = transform.rotation;
            _figureOffset = Vector3.zero;
        }

        /// <summary>
        /// 口型目标（0 闭合 ~ 1 全开）。有 <see cref="_voiceSource"/> 时无需手动调用。
        /// </summary>
        public void SetMouthOpening(float opening)
        {
            _mouthTarget = Mathf.Clamp01(opening);
        }

        /// <summary>
        /// 绑定说话音源（2026-12-08 主界面对话配音）：赋值后按该源输出 RMS 自动驱动口型。
        /// 保留 <see cref="_autoBindVoiceSource"/> 开关：显式源存活期间按名自动绑定会让位
        /// （<see cref="TryBindVoiceSource"/> 见 _voiceSource 非空直接返回）；主菜单销毁后
        /// 源变 null，教学配音的 <c>tutorial-voice</c> 还能照常自动接上。
        /// </summary>
        public void SetVoiceSource(AudioSource source)
        {
            _voiceSource = source;
            _mouthTarget = 0f;
        }

        /// <summary>
        /// 切换表情。<paramref name="expressionName"/> 为 .exp3 资产名（可带或不带 .exp3 后缀）；
        /// 传 null 或空串表示清除表情。
        /// </summary>
        public bool SetExpression(string expressionName)
        {
            if (_expressionController == null || _expressionController.ExpressionsList == null)
            {
                return false;
            }

            if (string.IsNullOrEmpty(expressionName))
            {
                _expressionController.CurrentExpressionIndex = -1;
                return true;
            }

            // 先过别名表：对话代码写「害羞」，这里翻成 model3.json 里的 Param。
            var targetName = ResolveExpressionName(expressionName);
            var expressions = _expressionController.ExpressionsList.CubismExpressionObjects;

            for (var i = 0; i < expressions.Length; i++)
            {
                var candidate = expressions[i];

                if (candidate == null)
                {
                    continue;
                }

                // 导入后的表情资产名是「9.exp3」这种形式，两种写法都接受。
                if (candidate.name == targetName || candidate.name == targetName + ".exp3")
                {
                    _expressionController.CurrentExpressionIndex = i;
                    return true;
                }
            }

            Debug.LogWarning("[CubismCharacterDriver] 找不到表情：" + expressionName
                + (targetName != expressionName ? "（别名解析为 " + targetName + "）" : string.Empty), this);
            return false;
        }

        /// <summary>
        /// 点头（一次性事件动作）。调用级别等同 <see cref="SetExpression"/>：由对话/剧情在台词节点上触发，
        /// 不参与待机。参数是 <see cref="_nodDegrees"/> / <see cref="_nodSeconds"/>。
        /// </summary>
        public void Nod()
        {
            PlayGesture(GestureKind.Nod);
        }

        /// <summary>摇头（一次性事件动作），参数是 <see cref="_shakeHeadDegrees"/> / <see cref="_shakeHeadSeconds"/>。</summary>
        public void ShakeHead()
        {
            PlayGesture(GestureKind.ShakeHead);
        }

        /// <summary>播放一次性事件动作；正在播的会被替换。传 <see cref="GestureKind.None"/> 等于取消。</summary>
        public void PlayGesture(GestureKind kind)
        {
            _gestureKind = kind;
            _gestureElapsed = 0f;
        }

        /// <summary>是否正在播一次性事件动作（对话层可以用它排时序，避免台词和动作抢）。</summary>
        public bool IsGesturePlaying
        {
            get { return _gestureKind != GestureKind.None; }
        }

        /// <summary>是否正在笑（<see cref="PlayLaugh"/> 起，到自然播完回正止）。</summary>
        public bool IsLaughing
        {
            get { return _laughing; }
        }

        /// <summary>
        /// 笑自然播完并回正后触发（每次 PlayLaugh 至多一次）。换回本体（<c>Live2DFormSwitcher</c>）
        /// 靠它知道何时收场；被 <see cref="StopLaugh"/> 打断时不发。
        /// </summary>
        public event System.Action LaughFinished;

        /// <summary>
        /// 播一段「笑」（2026-12-09 变身演出：奶蛙捧腹大笑）。在 <see cref="_voiceSource"/> 上播 clip，
        /// 播放期间按音源响度包络让 ParamAngleY 在 <see cref="_laughHeadMin"/>~<see cref="_laughHeadMax"/>、
        /// ParamBodyAngleY 在 <see cref="_laughBodyMin"/>~<see cref="_laughBodyMax"/> 之间上下晃动；
        /// 播完先在 <see cref="_laughTailSeconds"/> 内回正到范围中点，再发 <see cref="LaughFinished"/>。
        /// 调用级别等同 <see cref="Nod"/>：一次性事件，不进待机。音源未绑定或 clip 为空返回 false。
        /// </summary>
        public bool PlayLaugh(AudioClip clip)
        {
            if (_voiceSource == null || clip == null)
            {
                Debug.LogWarning("[CubismCharacterDriver] PlayLaugh 缺音源或配音（_voiceSource 未绑定？）", this);
                return false;
            }

            PlayGesture(GestureKind.None); // 点头/摇头与笑写同一批参数，让位

            _voiceSource.clip = clip;
            _voiceSource.ignoreListenerPause = true; // 该属性不进序列化，只能运行时写；与对话配音同口径（暂停期也继续）
            _voiceSource.Play();
            _laughing = true;
            _laughStartedAt = Time.unscaledTime;
            _laughElapsed = 0f;
            _laughTailElapsed = 0f;
            _laughTailFromK = 0.5f;
            _laughFast = 0f;
            _laughSlow = 0f;
            _laughK = 0.5f; // 从范围中点起：快/慢包络从 0 爬升的那零点几秒里先不动，响度起来后开始晃
            _laughHasData = false;
            return true;
        }

        /// <summary>停笑并停声（打断，不发 <see cref="LaughFinished"/>）；没在笑时空操作，不碰正在播的普通配音。</summary>
        public void StopLaugh()
        {
            if (!_laughing)
            {
                return;
            }

            _laughing = false;

            if (_voiceSource != null && _voiceSource.isPlaying)
            {
                _voiceSource.Stop();
            }
        }

        #endregion Public API

        #region Internals

        /// <summary>
        /// 姿态：头部三轴的「idle 摆动 + 鼠标跟随」合并后一次写入。
        /// 三轴是 physics3.json 的主输入（分别带动 20+ 条链），所以头一动，
        /// 头发、帽子、领结、袖子、衣服会被物理链自然带起来。
        /// 写法见 <see cref="WriteAll"/>：*IN 与标准名都写，兼容两类 rig。
        /// 另外叠加 <see cref="TickGesture"/> 算出的点头/摇头分量（<see cref="_gestureYaw"/> / <see cref="_gesturePitch"/>）。
        /// </summary>
        private void ApplyPose(float weight)
        {
            var look = _enableLook ? GetPointerNormalized() : Vector2.zero;

            // 双频不同步的微动：幅度很小，但足以让物理弹簧保持“活着”的状态。
            var drift = new Vector2(
                Mathf.Sin(_idleTime * 1.13f) * _idleDrift,
                Mathf.Sin(_idleTime * 0.87f) * _idleDrift);

            var x = Mathf.Clamp(look.x + drift.x, -1f, 1f);
            var y = Mathf.Clamp(look.y + drift.y, -1f, 1f);

            // 整体晃动复用同一份归一化指针，保证头和身体不会各跟各的。
            _poseLook = new Vector2(x, y);

            // 三轴各用一个独立周期，相位错开，避免看起来像整体平移。
            var swayX = Mathf.Sin(_idleTime * Mathf.PI * 2f / _swayPeriodX) * _idleSwayXDegrees;
            var swayY = Mathf.Sin(_idleTime * Mathf.PI * 2f / _swayPeriodY + 1.1f) * _idleSwayYDegrees;
            var swayZ = Mathf.Sin(_idleTime * Mathf.PI * 2f / _swayPeriodZ + 2.3f) * _idleSwayZDegrees;

            WriteAll(YawParameterIds, swayX + x * _headYawDegrees + _gestureYaw, weight);

            // 笑进行中：俯仰角归笑所有（待机摆动/鼠标跟随/点头都让位），且不再过 _sharpness 平滑——
            // 包络跟随自带时间常数，再平滑一次会把每秒 5~6 次的晃动吃掉近一半。
            WriteAll(PitchParameterIds,
                _laughing ? Mathf.Lerp(_laughHeadMin, _laughHeadMax, _laughK)
                          : swayY + y * _headPitchDegrees + _gesturePitch,
                _laughing ? 1f : weight);
            WriteAll(RollParameterIds, swayZ + x * _headRollDegrees, weight);

            // 身体只做头部摆动的弱跟随：物理在 BodyXINF → ParamBodyAngleX 这条链上还会再叠一次，
            // 幅度给大了只会显得腰折。重音テト 的 ParamBodyAngleX 是物理输出，这里的写入会被物理覆盖，
            // 真正的身体跟随由 ParamAngleXIN 经 physics 算出（无害，留着兼容直驱模型）。
            WriteAll(BodyLeanParameterIds, swayX * 0.25f + x * _bodyLeanDegrees, weight);

            // 笑进行中：身体前后俯仰同样归笑所有（ApplyBreath 里对同一参数的呼吸写入让位）。
            if (_laughing)
            {
                WriteAll(BreathBodyParameterIds, Mathf.Lerp(_laughBodyMin, _laughBodyMax, _laughK), 1f);
            }

            // 眼珠只跟指针，不跟着摆动，否则视线会显得涣散。
            Write("ParamEyeBallX", x * _eyeTracking, weight);
            Write("ParamEyeBallY", y * _eyeTracking, weight);
        }

        /// <summary>
        /// 一次性事件动作：点头 / 摇头。只由 <see cref="Nod"/> / <see cref="ShakeHead"/> 触发，
        /// 待机不会自己播（2026-12-04：肢体语言太强，从 idle 里摘出来）。
        /// 结果存 <see cref="_gestureYaw"/> / <see cref="_gesturePitch"/>，由 <see cref="ApplyPose"/> 叠加到头部参数。
        /// 首尾值都是 0，所以进出都不会跳。
        /// </summary>
        private void TickGesture(float deltaTime)
        {
            _gestureYaw = 0f;
            _gesturePitch = 0f;

            if (_gestureKind == GestureKind.None)
            {
                return;
            }

            _gestureElapsed += deltaTime;

            var duration = _gestureKind == GestureKind.Nod ? _nodSeconds : _shakeHeadSeconds;

            if (duration <= 0.01f)
            {
                _gestureKind = GestureKind.None;

                return;
            }

            var progress = _gestureElapsed / duration;

            if (progress >= 1f)
            {
                _gestureKind = GestureKind.None;

                return;
            }

            switch (_gestureKind)
            {
                case GestureKind.Nod:
                    // sin(πt)：0 → 下到 -_nodDegrees → 回 0，一次干净的点头。
                    _gesturePitch = -Mathf.Sin(Mathf.PI * progress) * _nodDegrees;
                    break;

                case GestureKind.ShakeHead:
                {
                    // 一个完整来回（左→右→回中），二次衰减收尾，别像机械摆。
                    var envelope = 1f - progress;
                    envelope *= envelope;

                    _gestureYaw = Mathf.Sin(Mathf.PI * 2f * progress) * _shakeHeadDegrees * envelope;
                    break;
                }
            }
        }

        /// <summary>
        /// 笑的逐帧推进：读 <see cref="_voiceSource"/> 的输出包络得到节奏信号 <see cref="_laughK"/>（0~1），
        /// 播完后回正并发 <see cref="LaughFinished"/>。参数值由 <see cref="ApplyPose"/> 写进
        /// ParamAngleY / ParamBodyAngleY（这两路在笑期间归笑所有）。
        /// </summary>
        private void TickLaugh(float deltaTime)
        {
            if (!_laughing)
            {
                return;
            }

            _laughElapsed += deltaTime;

            // 音源被销毁（对话面板销毁等）按「已播完」处理；起播首帧 isPlaying 可能还没翻上来，给宽限。
            bool audible = _voiceSource != null
                && (_voiceSource.isPlaying || Time.unscaledTime - _laughStartedAt < LaughStartGraceSeconds);

            if (audible)
            {
                _laughTailElapsed = 0f;
                _laughTailFromK = _laughK;
                _laughK = FollowLaughRhythm(deltaTime);
                return;
            }

            // 播完：先回正到范围中点，再通知（换回本体时不会停在弯腰姿势上）
            _laughTailElapsed += deltaTime;
            var progress = Mathf.Clamp01(_laughTailElapsed / Mathf.Max(0.01f, _laughTailSeconds));
            _laughK = Mathf.Lerp(_laughTailFromK, 0.5f, Mathf.SmoothStep(0f, 1f, progress));

            if (progress >= 1f)
            {
                _laughing = false;
                LaughFinished?.Invoke();
            }
        }

        /// <summary>
        /// 节奏信号：快包络（<see cref="_laughFastSeconds"/>）减慢基准（<see cref="_laughSlowSeconds"/>）
        /// ＝这一下相对整体响度的起伏；起伏 × <see cref="_laughRhythmGain"/> 摆到 0.5±0.5，
        /// 再乘整体响度（慢基准低于 <see cref="_laughGateRms"/> 的静音段不动）。
        ///
        /// 为什么不直接把快包络映射到范围：笑声整体很响、平均电平高，直接映射会一直顶在上限附近、
        /// 看不出「哈—哈—哈」；减掉慢基准后剩下的才是每个「哈」的起落。
        /// 参数取值是 2026-12-09 用 12.19s 奶蛙笑声离线标定的（60fps、末尾 21ms 采样求 RMS）：
        /// 映射信号铺满 0~1、每秒晃 5.6 次与笑声一致。
        /// </summary>
        private float FollowLaughRhythm(float deltaTime)
        {
            EnsureLaughBuffer();
            _voiceSource.GetOutputData(_laughSamples, 0);

            var sum = 0f;

            for (var i = 0; i < _laughSamples.Length; i++)
            {
                sum += _laughSamples[i] * _laughSamples[i];
            }

            var rms = Mathf.Sqrt(sum / _laughSamples.Length);

            if (rms > 0.0005f)
            {
                _laughHasData = true;
            }
            else if (!_laughHasData && _laughElapsed > _laughNoDataSeconds)
            {
                // 一直读不到输出数据：按固定频率晃，至少是个「在笑」的样子
                return 0.5f + 0.5f * Mathf.Sin(Mathf.PI * 2f * _laughFallbackRate * _laughElapsed);
            }

            var fastWeight = 1f - Mathf.Exp(-deltaTime / Mathf.Max(0.001f, _laughFastSeconds));
            var slowWeight = 1f - Mathf.Exp(-deltaTime / Mathf.Max(0.001f, _laughSlowSeconds));
            _laughFast += (rms - _laughFast) * fastWeight;
            _laughSlow += (rms - _laughSlow) * slowWeight;

            var loud = Mathf.InverseLerp(_laughGateRms, Mathf.Max(_laughGateRms + 0.001f, _laughFullRms), _laughSlow);
            var rhythm = (_laughFast - _laughSlow) / Mathf.Max(_laughSlow, LaughMinReference) * _laughRhythmGain;

            return 0.5f + Mathf.Clamp(rhythm, -0.5f, 0.5f) * loud;
        }

        /// <summary>按需建响度采样缓冲：长度 = 输出采样率 × <see cref="_laughWindowSeconds"/> 取最近的 2 的幂。</summary>
        private void EnsureLaughBuffer()
        {
            if (_laughSamples != null)
            {
                return;
            }

            var sampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            var wanted = Mathf.RoundToInt(sampleRate * Mathf.Max(0.001f, _laughWindowSeconds));
            var length = Mathf.Clamp(Mathf.ClosestPowerOfTwo(wanted), 256, 4096);
            _laughSamples = new float[length];
        }

        /// <summary>
        /// 眨眼：闭 → 保持 → 睁，两段用 SmoothStep 起止，避免硬切。
        /// 间隔随机、约 15% 概率连眨两下；写完立刻生效（weight = 1），不跟着 _sharpness 慢慢收敛，
        /// 否则 90 ms 的闭眼会被平滑吃掉一半。
        /// 只写 ParamEyeLOpen/ROpen：参数在 moc3 里没有 keyform 的模型（猫娘）会静默无效。
        /// </summary>
        private void ApplyBlink(float deltaTime)
        {
            if (!_enableBlink)
            {
                // 关掉时把停在半闭状态的眼睛复位，避免"关开关时正好闭到一半"。
                if (_blinkElapsed >= 0f)
                {
                    _blinkElapsed = -1f;
                    Write("ParamEyeLOpen", 1f, 1f);
                    Write("ParamEyeROpen", 1f, 1f);
                }

                return;
            }

            var openness = 1f;

            if (_blinkElapsed < 0f)
            {
                _blinkNextIn -= deltaTime;

                if (_blinkNextIn <= 0f)
                {
                    StartBlink();
                }
            }
            else
            {
                var close = Mathf.Max(0.01f, _blinkCloseSeconds);
                var hold = Mathf.Max(0f, _blinkHoldSeconds);
                var open = Mathf.Max(0.01f, _blinkOpenSeconds);
                var total = close + hold + open;

                _blinkElapsed += deltaTime;

                if (_blinkElapsed >= total)
                {
                    if (_blinkRepeats > 0)
                    {
                        // 连眨：睁开后停 0.1 s 再闭一次，中间真的有"睁开"这一帧，看起来才像两下。
                        _blinkRepeats--;

                        if (_blinkRepeats == 0)
                        {
                            _blinkElapsed = -1f;
                            _blinkNextIn = 0.1f;
                        }
                    }
                    else
                    {
                        _blinkElapsed = -1f;
                        _blinkNextIn = Random.Range(_blinkIntervalMin, Mathf.Max(_blinkIntervalMin, _blinkIntervalMax));
                    }
                }
                else if (_blinkElapsed < close)
                {
                    openness = 1f - Mathf.SmoothStep(0f, 1f, _blinkElapsed / close);
                }
                else if (_blinkElapsed < close + hold)
                {
                    openness = 0f;
                }
                else
                {
                    openness = Mathf.SmoothStep(0f, 1f, (_blinkElapsed - close - hold) / open);
                }
            }

            Write("ParamEyeLOpen", openness, 1f);
            Write("ParamEyeROpen", openness, 1f);
        }

        /// <summary>开始一次眨眼；按 <see cref="_blinkDoubleChance"/> 决定要不要再来一下。</summary>
        private void StartBlink()
        {
            _blinkElapsed = 0f;
            _blinkRepeats = Random.value < _blinkDoubleChance ? 1 : 0;
        }

        /// <summary>
        /// 猫耳摆动：独立一条正弦，周期 = <c>_swayPeriodX / _earFrequencyScale</c>，相位由 <c>_earPhase</c> 拉开，
        /// 所以和头部三轴、眨眼都不是同一拍。眨眼期间幅度乘 <c>_earAmountWhileBlinking</c>，保证两个动作错开。
        /// 写的是 Ear_Position（猫娘 Paramwarwz）；物理链 Paramear12 会跟着甩出余韵。
        /// </summary>
        private void ApplyEar(float weight)
        {
            if (!_enableEarMotion)
            {
                return;
            }

            var frequencyScale = Mathf.Max(0.1f, _earFrequencyScale);
            var period = Mathf.Max(0.2f, _swayPeriodX / frequencyScale);
            var phase = Mathf.PI * 2f * (_idleTime / period + _earPhase);
            var scale = _blinkElapsed >= 0f ? _earAmountWhileBlinking : 1f;
            var value = Mathf.Sin(phase) * _earSwayAmount * scale;

            WriteAll(EarParameterIds, value, weight);
        }

        /// <summary>剪辑表里是否有可播的剪辑（跳过 null 洞）。</summary>
        private bool HasMotionClips()
        {
            if (_motionClips == null)
            {
                return false;
            }

            for (var i = 0; i < _motionClips.Length; i++)
            {
                if (_motionClips[i] != null)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 保证有 CubismMotionController。官方示例 prefab（Mao/Ren/Natori…）本身不挂这个组件，
        /// Animator 也没有 controller，所以直接拖进场景是静止的——这里按需补一个。
        /// 它要求同物体上有 CubismFadeController 且设了 fadeMotionList（OW 导入的 prefab 都有）。
        /// </summary>
        private void EnsureMotionController()
        {
            if (_motionController != null)
            {
                return;
            }

            _motionController = GetComponent<CubismMotionController>();

            if (_motionController != null)
            {
                return;
            }

            // CubismMotionController.OnEnable 会直接解引用 CubismFadeController（没判空），
            // 缺这个组件直接 AddComponent 会抛 NRE，所以先检查。
            if (GetComponent<CubismFadeController>() == null)
            {
                Debug.LogWarning("[CubismCharacterDriver] 这个 prefab 没有 CubismFadeController，"
                    + "无法自动补 CubismMotionController，动作不会播放。", this);
                return;
            }

            _motionController = gameObject.AddComponent<CubismMotionController>();
        }

        /// <summary>从剪辑表里随机挑一条播（不循环），并把倒计时重置。</summary>
        private void PlayRandomMotion()
        {
            EnsureMotionController();

            if (_motionController == null || _motionClips == null || _motionClips.Length == 0)
            {
                return;
            }

            var clip = _motionClips[Random.Range(0, _motionClips.Length)];

            if (clip == null)
            {
                _autoPlayTimer = 1f;

                return;
            }

            _motionController.PlayAnimation(clip, 0, CubismMotionPriority.PriorityIdle, false);
            _autoPlayTimer = _autoPlayInterval;
        }

        /// <summary>
        /// 取指针位置并归一化：以角色在屏幕上的锚点为原点，<see cref="_lookRadius"/> 个屏高为满偏。
        /// 越界钳制到 -1~1（鼠标移出窗口时不至于把参数顶到边界外）。
        /// 锚点位置要扣掉上一帧施加的整体晃动（<see cref="_figureOffset"/>）：锚点默认就是被晃动的模型根节点，
        /// 不扣的话晃动会改变指针偏移，形成自反馈。
        /// </summary>
        private Vector2 GetPointerNormalized()
        {
            if (_camera == null)
            {
                return Vector2.zero;
            }

            // 项目 Active Input Handling 为旧 Input Manager，这里走 UnityEngine.Input；
            // 将来切到新 Input System 时把这一行换成 Pointer.current.position.ReadValue()。
            var pointer = (Vector2)Input.mousePosition;
            var anchor = (Vector2)_camera.WorldToScreenPoint(_anchor.position - _figureOffset);

            var radius = Mathf.Max(1f, Screen.height * _lookRadius);
            var offset = (pointer - anchor) / radius;

            return new Vector2(Mathf.Clamp(offset.x, -1f, 1f), Mathf.Clamp(offset.y, -1f, 1f));
        }

        /// <summary>
        /// 找一台可用的相机。不能只用 <c>Camera.main</c>：它依赖相机 GameObject 的 Tag 是 MainCamera，
        /// 本项目两个场景的相机都是 Untagged（2026-12-03 排查，跟随恒为 0 的根因）。
        /// 顺序：Camera.main → 渲染到屏幕且深度最高的已启用相机 → 场景里任意相机。
        /// </summary>
        private Camera ResolveCamera()
        {
            var main = Camera.main;

            if (main != null)
            {
                return main;
            }

            var best = default(Camera);

            foreach (var candidate in Camera.allCameras)
            {
                if (candidate == null || candidate.targetTexture != null || !candidate.isActiveAndEnabled)
                {
                    continue;
                }

                if (best == null || candidate.depth > best.depth)
                {
                    best = candidate;
                }
            }

            if (best != null)
            {
                return best;
            }

            return FindAnyObjectByType<Camera>(FindObjectsInactive.Include);
        }

        /// <summary>
        /// 世界坐标 1 个「屏幕高度」对应多少世界单位（在给定点的深度上）。
        /// 用来把 <see cref="_figureSwayRatio"/> 这种按屏幕比例给的摆幅换算成世界位移。
        /// </summary>
        private float GetWorldPerScreenHeight(Vector3 worldPosition)
        {
            if (_camera == null)
            {
                return 0f;
            }

            var cameraTransform = _camera.transform;

            if (_camera.orthographic)
            {
                return _camera.orthographicSize * 2f;
            }

            var distance = Vector3.Dot(worldPosition - cameraTransform.position, cameraTransform.forward);
            distance = Mathf.Max(distance, 0.01f);

            return 2f * distance * Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
        }

        /// <summary>
        /// 整体晃动：在 <see cref="_figureBasePosition"/> 的基础上叠横向/纵向位移与一点点绕视线轴的微转。
        /// 不累加——每帧都从零点重新算，避免长期漂移；也不写 transform.localPosition，
        /// 因为模型可能被挂在相机或 UI 节点下，世界坐标写法与父节点无关。
        /// </summary>
        private void ApplyFigureSway()
        {
            if (!_enableFigureSway || _camera == null)
            {
                RestoreFigure();

                return;
            }

            var worldPerHeight = GetWorldPerScreenHeight(_figureBasePosition);

            if (worldPerHeight <= 0f)
            {
                RestoreFigure();

                return;
            }

            var x = _poseLook.x;
            var y = _poseLook.y;

            var swayX = Mathf.Sin(_idleTime * Mathf.PI * 2f / _swayPeriodX);
            var breath = Mathf.Sin(_idleTime * Mathf.PI * 2f / _breathPeriod);

            // 横向：六成来自 idle 摆动、四成来自鼠标跟随；纵向：五成呼吸、三成跟随。
            var dx = (0.6f * swayX + 0.8f * x) * _figureSwayRatio * worldPerHeight;
            var dy = (0.5f * breath + 0.3f * y) * _figureSwayRatio * worldPerHeight;

            var cameraTransform = _camera.transform;

            // 只做位移，不做 Z 旋转：整体旋转物理链看不见，左右摇晃改由 ParamAngle* 的甩头驱动。
            _figureOffset = cameraTransform.right * dx + cameraTransform.up * dy;
            transform.position = _figureBasePosition + _figureOffset;
            transform.rotation = _figureBaseRotation;

            _figureApplied = true;
        }

        /// <summary>关掉整体晃动 / 没有相机时，把模型放回零点，避免停在偏移状态。</summary>
        private void RestoreFigure()
        {
            _figureOffset = Vector3.zero;

            if (!_figureApplied)
            {
                return;
            }

            transform.position = _figureBasePosition;
            transform.rotation = _figureBaseRotation;
            _figureApplied = false;
        }

        /// <summary>
        /// 呼吸：ParamBreath（物理输入，带动头发/衣服/手/尾巴共 15 条链）+ ParamBodyAngleY（躯干起伏）+ 可选的整体上下位移。
        /// 注意：重音テト 与猫娘的 ParamBodyAngleY 是物理**输出**（由 ParamBodyYINF 算出），
        /// 本组件在 -50 写入后会被物理覆盖，所以这两个模型的可见呼吸来自 ParamBreath 带动的物理链，
        /// 以及 <see cref="_breathVisualRoot"/> 的整体位移；躯干角度只在直驱模型上有效。
        /// </summary>
        private void ApplyBreath(float weight)
        {
            var phase = (Mathf.Sin(_idleTime * Mathf.PI * 2f / _breathPeriod) + 1f) * 0.5f;

            Write("ParamBreath", phase * _breathDepth, weight);

            // 笑进行中 ParamBodyAngleY 由 ApplyPose 写（本方法在其后执行，不再写同一参数免得盖掉）。
            if (!_laughing)
            {
                WriteAll(BreathBodyParameterIds, (phase - 0.5f) * 2f * _breathBodyDegrees, weight);
            }

            if (_breathVisualRoot != null)
            {
                var localPosition = _breathVisualRoot.localPosition;
                localPosition.y = _breathRootBaseY + (phase - 0.5f) * 2f * _breathLift;
                _breathVisualRoot.localPosition = localPosition;
            }
        }

        /// <summary>
        /// 口型：优先取音源 RMS，否则用 SetMouthOpening 的目标值；平滑后写进 CubismMouthController。
        /// 该组件以 Multiply 混合到 ParamMouthOpenY，1 表示不改变原值。
        /// </summary>
        private void ApplyMouth(float deltaTime)
        {
            if (_mouthController == null)
            {
                return;
            }

            TryBindVoiceSource(deltaTime);

            if (_voiceSource != null && _voiceSource.isPlaying)
            {
                _voiceSource.GetOutputData(_voiceSamples, 0);

                var sum = 0f;

                for (var i = 0; i < _voiceSamples.Length; i++)
                {
                    sum += _voiceSamples[i] * _voiceSamples[i];
                }

                var rms = Mathf.Sqrt(sum / _voiceSamples.Length);
                _mouthTarget = Mathf.Clamp01(rms * _voiceSensitivity);
            }

            _mouthCurrent = Mathf.Lerp(_mouthCurrent, _mouthTarget, 1f - Mathf.Exp(-_mouthSharpness * deltaTime));
            _mouthController.MouthOpening = Mathf.Clamp01(_mouthCurrent);
            
            // 同时控制左右宽度 ParamMouthForm，与 Mouth_Open 同步
            Write("ParamMouthForm", Mathf.Clamp01(_mouthCurrent), 1f);
        }

        /// <summary>
        /// 按名字兜底绑定配音源：教学配音是 <c>BattleTutorialDirector</c> 第一次播解说时才创建的
        /// （GO 名 <c>tutorial-voice</c>），Inspector 里指不到，所以每 0.5s 扫一次。
        /// 找到一次就停；之后即使被销毁也不重找（避免每帧扫场景）。
        /// </summary>
        private void TryBindVoiceSource(float deltaTime)
        {
            if (_voiceSource != null || !_autoBindVoiceSource || string.IsNullOrEmpty(_voiceSourceName))
            {
                return;
            }

            _voiceBindCooldown -= deltaTime;

            if (_voiceBindCooldown > 0f)
            {
                return;
            }

            _voiceBindCooldown = 0.5f;

            var sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);

            for (var i = 0; i < sources.Length; i++)
            {
                var candidate = sources[i];

                if (candidate != null && candidate.name.Contains(_voiceSourceName))
                {
                    _voiceSource = candidate;

                    return;
                }
            }
        }

        /// <summary>把对话里用的语义名翻成 model3.json 里 Expressions 的 Name；没有别名就原样返回。</summary>
        private string ResolveExpressionName(string expressionName)
        {
            if (_expressionAliases == null)
            {
                return expressionName;
            }

            for (var i = 0; i < _expressionAliases.Length; i++)
            {
                var alias = _expressionAliases[i];

                if (!string.IsNullOrEmpty(alias.Alias)
                    && string.Equals(alias.Alias, expressionName, System.StringComparison.OrdinalIgnoreCase))
                {
                    return alias.Expression;
                }
            }

            return expressionName;
        }

        /// <summary>按剪辑名在登记表里查找。</summary>
        private AnimationClip FindClip(string clipName)
        {
            if (_motionClips == null)
            {
                return null;
            }

            foreach (var clip in _motionClips)
            {
                if (clip != null && clip.name == clipName)
                {
                    return clip;
                }
            }

            return null;
        }

        /// <summary>
        /// 按参数 ID 平滑写入并钳制到参数自身范围；参数不存在则静默跳过。
        /// </summary>
        private void Write(string parameterId, float target, float weight)
        {
            if (!_parameters.TryGetValue(parameterId, out var parameter) || parameter == null)
            {
                return;
            }

            target = Mathf.Clamp(target, parameter.MinimumValue, parameter.MaximumValue);
            parameter.Value = Mathf.Lerp(parameter.Value, target, weight);
        }

        /// <summary>
        /// 对同一通道的多个候选参数各写一次（存在的才写）。
        /// 用途：VTube Studio 系模型（重音テト/猫娘）的 ParamAngleX/Y/Z 是物理**输出**，
        /// 物理每帧用 ParamAngle*IN 重算并覆盖；直驱模型（奶蛙）只有标准名。
        /// 两个都写即可同时兼容：物理会覆盖掉标准名的值（无害），IN 才是真正驱动整条链的输入。
        /// </summary>
        private void WriteAll(string[] parameterIds, float target, float weight)
        {
            for (var i = 0; i < parameterIds.Length; i++)
            {
                Write(parameterIds[i], target, weight);
            }
        }

        #endregion Internals
    }
}

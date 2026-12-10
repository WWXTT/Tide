"""
Tide Gymnasium 环境：通过 TCP socket 与 Unity 编辑器桥接。

优点：
- Unity 只启动一次（手动打开编辑器）
- 实时日志在 Unity Console
- 调试方便
- 连接快速

使用流程：
1. 打开 Unity 编辑器，加载 Tide 项目
2. 菜单：Tools > AI > 启动训练服务器 (TCP 9999)
3. 运行 Python 训练脚本
"""

import json
import random
import socket
import numpy as np
import gymnasium as gym
from gymnasium import spaces

from tide_features import (
    N_CARD_FEATURES,
    N_GLOBAL_FEATURES,
    N_ACTION_FEATURES,
    MAX_CARDS,
    MAX_ACTIONS,
    LAYOUT_VERSION,
    N_CARD_POOL,
    N_EFFECT_TYPES,
    pad_or_truncate_actions,
)
from model_pool import MODEL_POOL_MODES, sample_model_pool

# v3 布局握手期望值（契约 docs/action_space_v3_contract.md 第 7 节）：
# Unity reset 回显 layoutVersion/dims，与此处逐值断言——布局漂移在这里响亮失败，
# 而不是等到 obs reshape 时炸出一个难查的形状错误（2026-09-14 N_GLOBAL 事故教训）。
# P-1（2026-11-19 稳定下标）：池尺寸入握手——C# 派生池与本侧 embedding 表同代对账。
EXPECTED_DIMS = {
    "nCard": N_CARD_FEATURES,
    "nGlobal": N_GLOBAL_FEATURES,
    "nAction": N_ACTION_FEATURES,
    "maxActions": MAX_ACTIONS,
    "maxCards": MAX_CARDS,  # v3 新增入握手（卡槽总数；旧 Unity 回显缺该键也判不匹配）
    "cardPoolSize": N_CARD_POOL,
    "typePoolSize": N_EFFECT_TYPES,
}


def _assert_layout(info):
    """断言 Unity 侧回显的布局与本侧常量一致。不匹配立即抛错并指出两侧实际值。"""
    version = info.get("layoutVersion")
    if version != LAYOUT_VERSION:
        raise RuntimeError(
            f"布局版本不匹配：Unity layoutVersion={version}，Python LAYOUT_VERSION={LAYOUT_VERSION}。"
            f"两侧代码不同代——先对齐 docs/action_space_v3_contract.md 再跑。"
        )
    dims = info.get("dims") or {}
    for key, expected in EXPECTED_DIMS.items():
        actual = dims.get(key)
        if actual != expected:
            raise RuntimeError(
                f"维度不匹配 {key}: Unity={actual}，Python={expected}（layoutVersion={version}）。"
                f"检查 TideObservation.cs / tide_features.py 与契约的同步。"
            )


class TideEnvTcp(gym.Env):
    """
    Tide TCP 桥接环境（开发/调试推荐）。

    连接到 Unity 编辑器的 TCP 服务器（端口 9999）。
    """

    metadata = {"render_modes": []}

    def __init__(
        self,
        host: str = "localhost",
        port: int = 9999,
        max_steps: int = 2000,
        reward_lambda: float = 0.02,
        opponent: str = "selfplay",
        model_theme: str = "",
        model_doped: str = "",
        model_pool: str = "theme",
        picks_mode: str = "macro",
        chain_dims: int = 0,
        mask_shaping_lambda: float = 0.0,
        chain_reward_lambda: float = 0.0,
        hero_deadline_lambda: float = 0.0,
        green_prefix: int = 0,
        green_prefix_mode: int = 0,
        green_prefix_prob: float = 1.0,
        green_guide: int = 0,
        green_guide_prob: float = 1.0,
        opponent_theme: str = "",
    ):
        """
        Args:
            host: Unity TCP 服务器地址
            port: Unity TCP 服务器端口（默认 9999）
            max_steps: 单局最大步数
            reward_lambda: 兼容参数（塑形 λ 固定在 Unity 侧 TideHeadlessDriver.ShapingLambda）
            opponent: 对手位——"selfplay" 主题自对弈（主题整组 vs Cards 随机 30，双方模型驱动）/
                      "simpleai" 模型 vs 脚本主题卡组（SimpleAI+AutoMatch，对手回合 Unity 侧自动打，
                      obs/reward 恒为模型视角，info.theme=对手主题 key 供分主题统计）
            model_theme: vs 脚本口径下模型侧卡组固定该主题整组（red/green/blue，2026-10-30
                         红·快攻镜像训练口径；空=Cards 随机 30 保持旧行为。Unity 侧找不到主题
                         LogWarning 回落随机，info.modelTheme 回显实际命中 key 供断言）
            model_doped: 掺卡口径（2026-11-17 阶段二，AI训练说明 §0.1）：命中主题的模型侧/
                         指定侧卡组 = 整组每种 −1 张 + 训练池随机补足（红 30→25+5）；优先级高于
                         model_theme；空 = 旧行为零差。info.modelDoped 回显实际命中 key 供断言
            model_pool: 训练分布（v25 2026-12-04；**延后项，默认关闭**）：theme=旧行为（由
                         model_theme/model_doped 决定）；random=每局训练池随机 30；mixed=每局在
                         {随机 30, 掺卡红, 掺卡绿, 掺卡蓝} 四源均匀抽一。只改 reset 下发的卡组
                         口径，不动观测/动作布局；评估显式带 modelTheme 时本项不生效（仍用
                         三预组量极限强度）。与 model_theme/model_doped 互斥，训练脚本启动校验。
                         **启用前置=三预组达到 §1.2（红/蓝 ≥ 脚本+15pp、绿 parity）/ G4**
            picks_mode: 目标拾取行模式（v22 二期 S2a，reset 可按 "picksMode" 覆盖）：
                         "macro"=多步计划只产选项提交行（默认；[20]=1，选中后 OpenAndAutoComplete
                         按共享序一次选满提交）/ "step"=A6 逐步行（首步行+闸内拾取，现状口径）/
                         "both"=并存（仅诊断，摊薄 logits 不进训练）。info.picksMode 回显供断言
            chain_dims: Python 侧派生链进度维数（2026-11-28 密度+链进度实验；0=旧的 100 维口径）。
                         >0 时在 `_parse_obs` 末尾用 `chain_features.chain_dims` 追加同样维度——
                         C# 观测不变（LAYOUT_VERSION 不动），训练 shard 与评测必须同源。
            mask_shaping_lambda: 动作预测 S4（v23 2026-11-29 晚）mask 事件奖励 λ——0=关闭（默认，
                         旧行为零差）；>0 时每局随 reset 下发 maskShapingLambda + maskShapingSet=1，
                         Unity 侧按「解锁 +w / 打出 +w」逐事件加 λ·w（只增不减）。
            chain_reward_lambda: 链进度势能系数（P0 2026-11-29 恢复 S3-3；默认 0=关）——>0 时随
                         reset 下发 chainLambda + chainSet=1，Unity 侧 r += λ·ΔΦ_chain（per 座次、
                         只增不减；绿 T5 阿格洛斯判定跑用 0.1）。
            hero_deadline_lambda: 时限奖励系数（K1 2026-11-29；默认 0=关）——阿格洛斯真正落地
                         按全局回合刻度付款：≤5 全款（T5 = 先手全局 5 / 后手全局 6）/ 6 半价 /
                         ≥7 零，款=λ×卡价。>0 时随 reset 下发 heroDeadlineLambda + heroDeadlineSet=1。
            green_prefix: G2-a 前缀重放（2026-12-02 §5A.3 ①）：>0 时每局 reset 下发 greenPrefix，
                         Unity 侧在模型座=绿时先让脚本打到「Payoff 可完成态」再交棒模型
                         （上限=该值个模型回合）；0=关（旧行为零差）。
            green_prefix_mode: 前缀交棒档（G2-b 2026-12-03）：0=整段 Payoff 交模型选（G2-a）；
                         1=交棒前先由执行器跑 Payoff·Setup 的「归根前」段（沃土/精灵/献/精灵减费），
                         模型自己打 归根→重铺→阿格洛斯；2=T4 相位起手交棒（G2-c：脚本打完 T1–T3，
                         模型学 T4→兑现）；3=T5 定点交棒（G2-T5）；4=M1–M3 全代打（2026-12-10：脚本整线
                         打到阿格洛斯落地后的下一个自己回合才交棒，对全部对手主题生效，green_prefix 须 ≥7；
                         判据单源 GreenPlan.RouteProxyDrives，与游戏内 RouteProxyAiDriver 同一条）。
                         仅在 green_prefix>0 时随 reset 下发 greenPrefixMode；缺省 0=旧行为零差。
            green_prefix_prob: 前缀局占比（2026-12-03，默认 1.0=每局都带前缀）：1.0 以下每局
                         reset 前掷一次，未命中则本局按自然起局（greenPrefix 不下发）。用途=
                         混合课程——纯前缀训练会让入口/前期行为退化（20k 实测 M2 53.9→41.2%）。
            green_guide: P0 引导档（2026-12-04 §16；默认 0=关）：1=T5 窗口第一动作只露「沃土」行
                         （早期课程——随机初策略在「不打沃土不许献 + 沃土不可当土地烧」下只能空过）。
                         每局 reset 恒发 greenGuide；训练侧按 global_step 退火（train 的
                         --green-guide-steps），评估/脚本局不下发 = 0。
            green_guide_prob: 引导局占比（2026-12-05，默认 1.0=每局都引导）：<1 时每局 reset 前掷一次，
                         未命中本局 greenGuide=0（同 green_prefix_prob 的混合课程）。用途=解决
                         「单行引导 logprob≈0、被引导步没有策略梯度」——让一部分局在无引导下探索，
                         策略才能真正学会沃土/牺牲/归根，而不是只会被引导架着走。
            opponent_theme: 训练对手主题（red/green/blue，""=三主题随机，旧行为）——每局 reset
                         未显式带 theme 时用它（G2-a 判定跑固定红用）。
        """
        super().__init__()

        self.host = host
        self.port = port
        self.max_steps = max_steps
        self.reward_lambda = reward_lambda
        self.mask_shaping_lambda = mask_shaping_lambda
        self.chain_reward_lambda = chain_reward_lambda
        self.hero_deadline_lambda = hero_deadline_lambda
        self.green_prefix = int(green_prefix)
        self.green_prefix_mode = int(green_prefix_mode)
        self.green_prefix_prob = float(green_prefix_prob)
        # G2-T5（2026-12-04）：key 掩码过滤——>0 时训练循环在 reset 后检查 info.mGreenKeys，
        # 不满足 (mask & keys)==mask 就重开一局（换种子）；0=不过滤（旧行为）。
        # 掩码：1=归根在手 / 2=阿格洛斯在手 / 4=阿格洛斯在池或墓 / 8=小精灵在手 / 16=沃土在手
        #      / 32=池地 ≥6（2026-12-04 晚：交棒局面质量闸——沃土 6 费付不出的局不进训练）
        self.green_require_keys = 0
        # 2026-12-04 晚（用户口径「先后手是两套操作」）：后手（P2）单独一套前置条件。
        # 0 = 后手不设闸；与 green_require_keys（先手）按本局 info.modelSeat 二选一。
        self.green_require_keys_p2 = 0
        # P0 引导（2026-12-04 §16）：0=关 / 1=T5 窗口只露「沃土」首步（早期课程，训练侧按步退火）。
        # 每局 reset 恒发 greenGuide（含 0）——旧 Unity 忽略未知键 = 零行为差。
        self.green_guide = int(green_guide)
        self.green_guide_prob = float(green_guide_prob)
        self.opponent_theme = opponent_theme
        self.opponent = opponent
        # 连接句柄先置空：构造中途抛错（如非法 model_pool）时 __del__/close 仍可安全执行
        self.sock = None
        self.reader = None
        self.writer = None
        self.model_theme = model_theme
        self.model_doped = model_doped
        if model_pool not in MODEL_POOL_MODES:
            raise ValueError(f"[TideEnv] model_pool 非法 {model_pool!r}（可选 {MODEL_POOL_MODES}）")
        self.model_pool = model_pool
        # 训练分布累计（label -> reset 次数）——train_tide_complete 落 stats.modelPool；
        # 评估显式卡组（modelTheme/modelDoped 直发）不计入，避免评估污染训练分布读数
        self.model_pool_counts = {}
        self.picks_mode = picks_mode  # v22 二期 S2a：macro/step/both（reset 可按次覆盖）
        # 派生链进度维数（0=旧口径；>0 时 obs["global_"] 在解析后追加同样维数）
        self.chain_dims = int(chain_dims)
        self._last_model_theme = ""  # 最近一局实际下发的模型卡组主题（"all" 随机后的具体 key）
        self._last_model_doped = ""  # 最近一局实际下发的掺卡主题（v25；random30 为空）
        self._last_model_pool = ""   # 最近一局模型卡组来源标签（theme/random30/doped:*）

        self.step_count = 0
        # 最近一次 obs 的原始合法动作数（服务端上报、未截断）——audit_action_space 检测
        # MAX_ACTIONS 截断事件用；>MAX_ACTIONS 即发生截断（模型看不到尾部动作行）
        self.last_n_actions = 0

        # Observation space
        self.observation_space = spaces.Dict(
            {
                "cards_": spaces.Box(
                    low=0, high=999, shape=(MAX_CARDS, N_CARD_FEATURES), dtype=np.float32
                ),
                "global_": spaces.Box(
                    low=0, high=999, shape=(N_GLOBAL_FEATURES + self.chain_dims,), dtype=np.float32
                ),
                "actions_": spaces.Box(
                    low=0, high=999, shape=(MAX_ACTIONS, N_ACTION_FEATURES), dtype=np.float32
                ),
            }
        )

        # Action space
        self.action_space = spaces.Discrete(MAX_ACTIONS)

    def _connect(self):
        """连接到 Unity TCP 服务器。"""
        if self.sock is not None:
            return  # Already connected

        try:
            self.sock = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
            self.sock.connect((self.host, self.port))
            self.reader = self.sock.makefile('r', encoding='utf-8')
            self.writer = self.sock.makefile('w', encoding='utf-8')
            print(f"[TideEnvTcp] 已连接到 Unity @ {self.host}:{self.port}")
        except ConnectionRefusedError:
            raise RuntimeError(
                f"无法连接到 Unity TCP 服务器 @ {self.host}:{self.port}\n"
                f"请先在 Unity 编辑器中点击菜单：Tools > AI > 启动训练服务器 (TCP 9999)"
            )

    def _send_json(self, obj):
        """发送 JSON 到 Unity。"""
        if self.writer is None:
            raise RuntimeError("Not connected")
        line = json.dumps(obj, ensure_ascii=False)
        self.writer.write(line + "\n")
        self.writer.flush()

    def _read_json(self):
        """从 Unity 读取 JSON。"""
        if self.reader is None:
            raise RuntimeError("Not connected")
        line = self.reader.readline()
        if not line:
            raise EOFError("Unity 连接已关闭")
        return json.loads(line.strip())

    def _parse_obs(self, data):
        """解析 JSON obs → numpy dict。"""
        if not isinstance(data, dict):
            raise TypeError(f"Expected dict from Unity, got {type(data).__name__}")

        if "cards" not in data or "globals" not in data or "actions" not in data:
            raise ValueError(f"Missing required keys in obs. Got keys: {list(data.keys())}")

        cards = np.array(data["cards"], dtype=np.float32).reshape(MAX_CARDS, N_CARD_FEATURES)
        global_ = np.array(data["globals"], dtype=np.float32)
        if global_.shape[0] != N_GLOBAL_FEATURES:
            raise ValueError(
                f"global_ 维度 {global_.shape[0]} != {N_GLOBAL_FEATURES}（C# NGlobal 不同步？）"
            )
        actions = np.array(data["actions"], dtype=np.float32)  # (n, N_ACTION_FEATURES)

        # Pad/truncate actions
        n_actions = data.get("nActions", len(data["actions"]) // N_ACTION_FEATURES)
        self.last_n_actions = int(n_actions)
        actions = actions.reshape(-1, N_ACTION_FEATURES)[:n_actions]
        actions = pad_or_truncate_actions(actions, MAX_ACTIONS)

        # 派生链进度维（2026-11-28 密度+链进度实验）：C# 只发 100 维，追加维在此补算——
        # 训练 shard 用 chain_features.chain_dims 同一函数生成，两端口径一致才允许 eval。
        if self.chain_dims:
            import chain_features
            # 2026-11-29：第 4 维（兑现缺口）要读 global 的 g[58..63]；训练侧同参。
            dims = chain_features.chain_dims(cards[None, ...], global_[None, ...])[:, : self.chain_dims]
            global_ = np.concatenate([global_, dims[0]], axis=0).astype(np.float32)

        # 不携带任何掩码字段（2026-11-02 清理）：动作行 [0] 位即 valid 标志，
        # 编码器/导出图/消费脚本一律经 tide_features.action_valid_mask 自算
        # （旧 c_mask 从未实现恒全零、旧 a_mask 与 valid 位完全重复——都是死代码陷阱）
        return {
            "cards_": cards,
            "global_": global_,
            "actions_": actions,
            "h_actions_": None,
        }

    def reset(self, seed=None, options=None):
        """G2-T5（2026-12-04）：green_require_keys>0 时在 reset 内部换种子重试，直到
        info.mGreenKeys 满足掩码（最多 12 次；12 次都不中就兜底收下**最后一次重试**的那局）——对
        训练循环透明，不会产生零长度 episode（旧实现放在 rollout 层会污染 episode 统计与 rollout）。
        2026-12-04 修复：C# 协议字段是 mGreenKeys，旧代码读 greenKeys 恒 0 → 过滤空转。
        2026-12-04 晚：重试 8→12——加 32（池地 ≥8）后组合更严，8 次常凑不出 T5 局面。
        2026-12-04 深夜（用户口径：先后手是两套操作）：按本局 info.modelSeat 选**两套独立的闸**——
        先手读 green_require_keys、后手读 green_require_keys_p2（0 = 该座位不设闸，本局直接可用）。
        掩码的命中率决定重试的开销：某座位单次命中率 p 时，兜底概率 = (1-p)^12（p=0 则该座位每次
        reset 都白跑 12 局）——定掩码前先量 greenKeys 命中率（.ztmp/m3_xcheck.py）。"""
        req0 = int(getattr(self, "green_require_keys", 0) or 0)
        req1 = int(getattr(self, "green_require_keys_p2", 0) or 0)
        if req0 <= 0 and req1 <= 0:
            return self._reset_once(seed=seed, options=options)
        opts = dict(options or {})
        base = opts.get("seed")
        matched = False
        for k in range(12):
            o = dict(opts)
            if base is not None:
                o["seed"] = int(base) + k
            obs, info = self._reset_once(seed=seed, options=o)
            seat = int((info or {}).get("modelSeat", -1))
            req = req1 if seat == 1 else req0
            keys = int((info or {}).get("mGreenKeys") or 0)
            if req <= 0 or (keys & req) == req:
                matched = True
                break  # 该座位不设闸 / 掩码全中：本局可用
        if not matched:
            self.key_filter_fallbacks = int(getattr(self, "key_filter_fallbacks", 0)) + 1
        # 2026-12-10 修（M3 课程对拍时实测）：兜底返回**最后一次重试**的响应。旧实现返回「命中比例
        # 最高的那一次」的 (obs, info)，但引擎没有快照、未钉种子的随机局也不能重播——服务端实际停在
        # 最后一次重试的局面上，于是首步的观测/动作表与对局错位（实测：返回 info 说交棒在刻度 5，
        # 引擎那边已是另一局且已终局，首步直接 done）。要「最好的那局」只能重放，这里没有种子可重放。
        return obs, info

    def _reset_once(self, seed=None, options=None):
        """重置环境（开新局）。options={"opponent": ...} 可按次覆盖对手位
        （自对弈训练中途切 vs SimpleAI 评估用），缺省用 self.opponent；
        options={"theme": "red"} 指定 vs 脚本口径的对手主题（2026-09-22 临时：
        评估基准暂只认红，空/缺省=三主题随机，Unity 侧找不到回落随机）；
        options={"modelTheme": "red"} 按次覆盖模型侧卡组主题（2026-10-30 红·快攻镜像
        口径；空/缺省用 self.model_theme——仅 vs 脚本口径生效）。
        options={"modelSeat": 0|1} 钉模型座次（评估协议 v2，2026-11-22 配对终版：座位 24/24
        均分不再靠掷币凑）；options={"seed": N>0} 钉对局种子（DeckRng 抽样 + 引擎双随机流
        同种子重播——同种子同座次同卡组 = 逐局精确重播，配对评估前提）。两者服务端在
        info.modelSeat / info.seed 回显，本方法断言一致——对端 Unity 过旧静默忽略新字段时
        响亮失败（假配对比报错更糟）。
        塑形 λ 经 self.reward_lambda 每局显式下发（2026-11-02 修复：旧口径仅 λ>0 才发
        shapingLambda 字段，而 Unity 侧「缺省/0 用驱动默认 0.005」——λ=0 根本关不掉塑形。
        现在恒发 shapingSet=1 + shapingLambda（含 0），Unity 侧 0 = 关闭塑形只留终局 ±1；
        两侧代码须同版本——旧 Unity 不认识 shapingSet 会把 0 当缺省回落 0.005）。"""
        super().reset(seed=seed)

        # 连接（如果未连接）
        self._connect()

        # 发送 reset（opponent 决定对手位；shapingLambda 按局显式覆盖塑形 λ——0=关闭；
        # theme 钉死对手主题；modelTheme 钉死模型侧卡组主题——红镜像等固定口径训练）
        opponent = (options or {}).get("opponent") or self.opponent
        payload = {"op": "reset", "opponent": opponent}
        theme = (options or {}).get("theme") or self.opponent_theme
        if theme:
            payload["theme"] = theme
        opts = options or {}
        # v25（2026-12-04「身份通路去背卡」）：模型侧卡组来源。
        # 评估显式下发 modelTheme/modelDoped（evaluate_greedy 每次钉三预组）→ 直通，不走卡组池；
        # 训练自动 reset（无显式键）按 --model-pool 采样——theme=旧行为 / random=随机 30 /
        # mixed={随机 30, 掺卡红, 掺卡绿, 掺卡蓝} 均匀抽一。model_pool 只改"这局拿什么牌"，
        # 不动观测/动作布局与卡表。
        explicit_model_deck = ("modelTheme" in opts) or ("modelDoped" in opts)
        model_theme = opts.get("modelTheme") or self.model_theme
        # "all"（2026-11-17 一期课程·三套预组都要学）：每局从三预组随机抽一套作模型卡组，
        # 显式下发具体 key（不把 "all" 发到 Unity —— 那边只认 red/green/blue，未知 key 回落随机 30）。
        if model_theme == "all":
            model_theme = random.choice(("red", "green", "blue"))
        model_doped = opts.get("modelDoped") or self.model_doped
        if not explicit_model_deck and self.model_pool != "theme":
            pool_payload, pool_source = sample_model_pool(self.model_pool)
            model_theme = pool_payload.get("modelTheme", "")
            model_doped = pool_payload.get("modelDoped", "")
            self.model_pool_counts[pool_source] = self.model_pool_counts.get(pool_source, 0) + 1
        else:
            pool_source = "explicit" if explicit_model_deck else "theme"
        if model_theme:
            payload["modelTheme"] = model_theme
        if model_doped:
            payload["modelDoped"] = model_doped
        self._last_model_theme = model_theme or ""
        self._last_model_doped = model_doped or ""
        self._last_model_pool = pool_source
        # 评估协议 v2（2026-11-22）：modelSeat 钉座次（字符串下发——服务端 JsonUtility 缺省
        # int=0 会把老客户端误钉 P1，字符串缺省 null=掷币）；seed 钉对局种子（>0）
        seat_req = (options or {}).get("modelSeat")
        if seat_req is not None:
            payload["modelSeat"] = str(int(seat_req))
        seed_req = (options or {}).get("seed")
        if seed_req:
            payload["seed"] = int(seed_req)
        payload["shapingLambda"] = float(self.reward_lambda)
        payload["shapingSet"] = 1
        # 动作预测 S4（v23 2026-11-29 晚）：mask 事件奖励 λ——恒发 maskShapingSet=1（含 0=关闭），
        # 与 shapingSet 同口径；旧 Unity 不认识该键 = 忽略（驱动默认 0）→ 零行为差。
        payload["maskShapingLambda"] = float(self.mask_shaping_lambda)
        payload["maskShapingSet"] = 1
        # P0（2026-11-29）：链进度奖励系数——恒发 chainSet=1（含 0=关）；旧 Unity 忽略该键。
        payload["chainLambda"] = float(self.chain_reward_lambda)
        payload["chainSet"] = 1
        # K1（2026-11-29）：时限奖励系数——恒发 heroDeadlineSet=1（含 0=关）。
        payload["heroDeadlineLambda"] = float(self.hero_deadline_lambda)
        payload["heroDeadlineSet"] = 1
        # P0 引导（2026-12-04 §16）：0=关 / 1=T5 窗口「沃土」首步。恒发（含 0）——旧 Unity 忽略该键。
        # 2026-12-05：green_guide_prob<1 时每局掷一次——未命中本局按无引导（混合课程，给策略梯度）。
        guide = int(self.green_guide)
        gprob = float((options or {}).get("greenGuideProb") or self.green_guide_prob or 1.0)
        if not 0.0 < gprob <= 1.0:
            raise ValueError(f"[TideEnv] greenGuideProb 须在 (0,1]，得到 {gprob!r}")
        if guide > 0 and gprob < 1.0 and random.random() > gprob:
            guide = 0
        payload["greenGuide"] = guide
        # G2-a（2026-12-02 §5A.3 ①）：绿座位前缀重放——按次覆盖（options）> 构造值；0=不发（旧行为）。
        green_prefix = int((options or {}).get("greenPrefix") or self.green_prefix or 0)
        if green_prefix > 0:
            # 混合课程（2026-12-03）：每局掷一次——未命中按自然起局（不下发 greenPrefix），
            # 防止纯前缀训练把入口/前期行为练掉（20k 实测 M2 53.9→41.2%）。1.0=每局都带（旧行为）。
            prob = float((options or {}).get("greenPrefixProb") or self.green_prefix_prob or 1.0)
            if not 0.0 < prob <= 1.0:
                raise ValueError(f"[TideEnv] greenPrefixProb 须在 (0,1]，得到 {prob!r}")
            if prob < 1.0 and random.random() > prob:
                green_prefix = 0
        if green_prefix > 0:
            payload["greenPrefix"] = green_prefix
            # G2-b（2026-12-03）：交棒档 0=整段 Payoff 交模型 / 1=归根前交棒（Setup 由执行器代跑）；
            # 2=T4 起手 / 3=T5 定点 / 4=M1–M3 全代打（2026-12-10，与游戏内 RouteProxyAiDriver 同一判据）。
            # 非法值在此响亮失败（Unity 侧其它值按 0 走 = 静默换档）。
            mode = int((options or {}).get("greenPrefixMode") or self.green_prefix_mode or 0)
            if mode not in (0, 1, 2, 3, 4):
                raise ValueError(f"[TideEnv] greenPrefixMode 非法 {mode!r}"
                                 f"（0=G2-a / 1=G2-b / 2=G2-c / 3=T5 定点 / 4=M1–M3 全代打）")
            if mode > 0:
                payload["greenPrefixMode"] = mode
        # v22 二期 S2a：目标拾取行模式（macro=默认/step=A6 现状/both=诊断）——非法值在此响亮失败
        # （打到 Unity 才回落 = 整个 run 白跑错口径）
        picks = str((options or {}).get("picksMode") or self.picks_mode or "macro")
        if picks not in ("macro", "step", "both"):
            raise ValueError(f"[TideEnv] picksMode 非法 {picks!r}（可选 macro/step/both）")
        payload["picksMode"] = picks
        self._send_json(payload)

        # 读取初始 obs
        response = self._read_json()

        if not isinstance(response, dict):
            raise TypeError(f"Expected dict response, got {type(response).__name__}: {response}")

        if "obs" not in response:
            raise ValueError(f"Missing 'obs' in response. Keys: {list(response.keys())}")

        obs = self._parse_obs(response["obs"])
        info = response.get("info", {})
        # v2 布局握手：Unity 回显 layoutVersion/dims，与本侧常量逐值断言（响亮失败替代 reshape 炸）
        _assert_layout(info)

        # 评估协议 v2 断言（2026-11-22）：座次/种子回显必须与请求一致——不一致 = 对端是
        # 未升级的 Unity（静默忽略新字段），配对地基不成立，报清晰错误而非出假配对数据
        if seat_req is not None and int(info.get("modelSeat", -1)) != int(seat_req):
            raise RuntimeError(
                f"[TideEnv] modelSeat 请求 {seat_req} 未生效（info.modelSeat="
                f"{info.get('modelSeat')}）——Unity 侧 TideHeadlessServer 过旧不认该字段，先同步双仓 C#")
        if seed_req and int(info.get("seed", 0)) != int(seed_req):
            raise RuntimeError(
                f"[TideEnv] seed 请求 {seed_req} 未生效（info.seed={info.get('seed')}）——"
                f"Unity 侧 TideHeadlessServer 过旧不认该字段，先同步双仓 C#")
        # v22 二期 S2a：picksMode 回显断言——未回显/不一致 = 对端 Unity 过旧（v21），报清晰错误
        if str(info.get("picksMode", "") or "") != picks:
            raise RuntimeError(
                f"[TideEnv] picksMode={picks!r} 未生效（info.picksMode={info.get('picksMode')!r}）——"
                f"Unity 侧还是 v21（不认该字段），先同步 C# 再跑 v22 口径")
        # v25（2026-12-04）：模型卡组口径回显断言——请求了 modelTheme/modelDoped 却没生效
        # （老 Unity 不认该字段 / 主题缺失回落随机 30）会让训练分布静默跑成别的口径，读数全错，
        # 故与 modelSeat/seed 同待遇：响亮失败而不是继续跑。边界：
        #   ① 自对弈不吃 modelTheme（C# 自对弈=主题整组 vs 随机 30，只有 modelDoped 生效），
        #      训练 --model-theme all + 自对弈是合法旧口径——不能因回显空串误判；
        #   ② modelTheme 与 modelDoped 同发时掺卡优先（C# 清空 _modelTheme），只断言实际生效的那个。
        if (opponent != "selfplay" and "modelTheme" in payload and "modelDoped" not in payload
                and str(info.get("modelTheme", "") or "") != payload["modelTheme"]):
            raise RuntimeError(
                f"[TideEnv] modelTheme={payload['modelTheme']!r} 未生效（info.modelTheme="
                f"{info.get('modelTheme')!r}）——Unity 侧 BuildModelDeck 回落/过旧，先同步 C# 与主题卡组")
        if "modelDoped" in payload and str(info.get("modelDoped", "") or "") != payload["modelDoped"]:
            raise RuntimeError(
                f"[TideEnv] modelDoped={payload['modelDoped']!r} 未生效（info.modelDoped="
                f"{info.get('modelDoped')!r}）——Unity 侧 BuildDopedDeck 回落/过旧，先同步 C#")

        # 重置状态
        self.step_count = 0

        return obs, info

    def step(self, action):
        """执行动作。"""
        if self.sock is None:
            raise RuntimeError("Environment not connected. Call reset() first.")

        # 发送 step
        self._send_json({"op": "step", "action": int(action)})

        # 读取响应
        response = self._read_json()
        obs = self._parse_obs(response["obs"])
        done = response["done"]
        info = response.get("info", {})

        # reward 采用 Unity 权威值（actor-centric）：终局 ±1 归属「刚行动的一方」，
        # 非终局 λ·ΔΦ 势能塑形（λ 由 reset 协议下发，默认 0.005——2026-09-22 前固定 0.05
        # 且 Φ 含手牌，塑形累计曾淹没终局信号；2026-11-23 塑形口径 v2 起 Φ 恒含手牌
        #（includeHand:true），拖局抑制由 λ=0.005 承担，旧「剔除手牌」口径已废弃）。
        # 注意不能按 info.winner 的座次判符号——obs 视角随行动方轮换，座次判会反号。
        # info.toPlay = 下一决策点行动方座次（0/1，终局 -1）——自对弈 GAE 座次修正用。
        reward = float(response.get("reward", 0.0))

        # 平局（SimpleAI 崩溃等 winner 为空）：驱动侧 ReferenceEquals(null, me)=false 发了
        # -1，此处归零——平局按 0 回报计，不与超时/判负混在同一信号里（2026-09-29）
        if done and not str(info.get("winner", "") or ""):
            reward = 0.0

        self.step_count += 1

        # 超时判负
        if self.step_count >= self.max_steps and not done:
            done = True
            reward = -1.0
            info["timeout"] = True

        truncated = False

        return obs, reward, done, truncated, info

    def close(self):
        """关闭连接。"""
        if self.sock is not None:
            self.sock.close()
            self.sock = None
            self.reader = None
            self.writer = None

    def __del__(self):
        self.close()


def make_tide_env_tcp(**kwargs):
    """工厂函数（TCP 版本）。"""
    return TideEnvTcp(**kwargs)

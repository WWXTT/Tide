using System;

namespace SynergyUI.Dialogue
{
    /// <summary>
    /// 主界面对话树（2026-12-07 站长 Amy 入职问答）：**文本全在 Assets/Configs/MainDialogue.json**，
    /// 本类只做数据形状——对白、选项、分支跳转、配音、Live2D 反应都从配置读，代码不写死一句台词。
    ///
    /// 结构对应界面上的「Amy 提问 → 选项按钮 → Amy 作答」：
    ///   entry 指向起始行 id；每行 choices 的 next 指向下一行 id；
    ///   next 为空 = 关闭对话框（"没事了"这类出口）；choices 为空 = 自动补一个「（结束）」。
    ///   2026-12-08 增补：voice=该行配音；choicesFrom=答完一行后沿用另一行的未选选项；
    ///   once=选项选过一次后隐藏；requires=登录态条件；action=点击时执行的非跳转动作（复制群号）；
    ///   progress=按玩家进度选跳转目标（「我应该做什么」分支；分支可写 nexts 数组轮转多条回复）。
    ///   2026-12-09 增补：action=transform（变身形态 + 配音，播完换回本体），见 MainDialogueChoice.action。
    ///   2026-12-14 增补（分支回退，对应 docs/Amy台词.md）：once 选项问过即隐藏，答案行自动弹同一列表
    ///   剩下的选项；这一层只剩「结束」类选项（next 为空）时自动回到父级提问分支的剩余选项。
    ///   choicesFrom 不再是必需——栈自动回退已覆盖，只在要显式指定沿用哪一行时保留。
    ///
    /// 序列化走 TideJson（public 字段 + 数组，JsonUtility 同口径）；
    /// TideJson 对缺失字段回落字段默认值，所以旧配置加新字段不用迁移。
    /// </summary>
    [Serializable]
    public class MainDialogueTable
    {
        /// <summary>配置相对路径（TidePaths.DataPath 相对；YooAsset 地址=文件名 "MainDialogue"）。</summary>
        public const string ConfigRelativePath = "Configs/MainDialogue.json";

        /// <summary>起始行 id（空 = 用第一条）。</summary>
        public string entry;

        /// <summary>全部对话行。</summary>
        public MainDialogueLine[] lines;
    }

    /// <summary>一行对白：Amy 说什么、做什么动作、给哪些选项。</summary>
    [Serializable]
    public class MainDialogueLine
    {
        /// <summary>行 id（分支跳转用；必须唯一）。</summary>
        public string id;

        /// <summary>说话人显示名（空 = "Amy"）。</summary>
        public string speaker;

        /// <summary>正文（支持 \n 换行；整段一次性显示——2026-12-08 起打字机已退役）。</summary>
        public string text;

        /// <summary>配音文件名（Assets/Audio/Voice/Amy/ 下不含扩展名，如 amy_root；空 = 无配音，纯文字+口型归零）。</summary>
        public string voice;

        /// <summary>一次性 Live2D 动作：空/"none"=不做，"nod"=点头，"shake"=摇头（大小写不敏感）。</summary>
        public string gesture;

        /// <summary>表情名（对应 CubismExpressionController 的表达式；空 = 不改表情）。</summary>
        public string expression;

        /// <summary>选项列表；空 = 本行是答案行，选项按父级提问分支的剩余项自动回退，
        /// 树顶也问完时才补「（结束）」（点击即关闭）。</summary>
        public MainDialogueChoice[] choices;

        /// <summary>显式沿用哪一行的选项（空 = 用本行 choices 或由父级栈自动回退）。
        /// 2026-12-14 起分支回退是默认行为，本字段只在需要指定具体提问行时写；once 已选状态记在提问行上。</summary>
        public string choicesFrom;
    }

    /// <summary>一个选项按钮：显示文字 + 跳转到哪一行（空 = 关闭对话框）。</summary>
    [Serializable]
    public class MainDialogueChoice
    {
        /// <summary>按钮文案。</summary>
        public string label;

        /// <summary>跳转行 id；空 = 关闭对话框（「结束」类选项，不参与"这一层还有没有分支"的计数——
        /// 其它选项都问完时自动回父级，玩家点它才结束整段对话）。</summary>
        public string next;

        /// <summary>本次对话会话内选过一次后隐藏（同一行再次出现时不再显示；重新打开对话重置）。
        /// 想让一层问题按顺序问完回父级，就给这些选项加 once；可重复问的（如「我应该做什么」轮转回复）不加。</summary>
        public bool once;

        /// <summary>显示条件：空=总是显示；"loggedOut"=仅未登录；"loggedIn"=仅已登录（大小写不敏感）。</summary>
        public string requires;

        /// <summary>点击时先执行的动作（大小写不敏感）：空=只跳转；"copy"=把 actionValue 写入系统剪贴板；
        /// "transform"=立绘换到变身形态（奶蛙）并播放 actionValue 指定的配音，形态按笑声节奏晃动，
        /// 播完自动换回本体（2026-12-09「AI是什么？」；配音由立绘自己播，对话可以先关）。</summary>
        public string action;

        /// <summary>action 的入参：copy=要复制的文本（QQ 群号）；transform=配音文件名
        /// （Assets/Audio/Voice/Amy/ 下不含扩展名，如 奶龙大笑）。</summary>
        public string actionValue;

        /// <summary>按玩家进度选跳转目标（空=直接走 next）。按顺序取第一条 when 满足的分支；
        /// 都不满足时回落 next。用于「我应该做什么」这类同一问题按进度给不同回答的入口。</summary>
        public MainDialogueProgressCase[] progress;
    }

    /// <summary>按进度分支：when=条件名（tutorialEarly/tutorialGraduation/tutorialDone/neuralBeaten/always，
    /// 大小写不敏感），next=满足时跳转的行 id；nexts=轮转目标数组（非空时忽略 next，同一分支每命中
    /// 一次换下一个 id，循环取用——2026-12-08「全部通过」两条回复轮流用）。</summary>
    [Serializable]
    public class MainDialogueProgressCase
    {
        /// <summary>条件名；空/未知=不满足。</summary>
        public string when;

        /// <summary>满足时跳转行 id（空=跳过本分支；nexts 非空时本字段被忽略）。</summary>
        public string next;

        /// <summary>轮转跳转行 id 数组（非空=本分支启用轮转：第 1 次命中取 [0]、第 2 次取 [1]…
        /// 用完回卷；计数按数组内容为键、跨对话框开关累计，重启游戏清零）。</summary>
        public string[] nexts;
    }
}

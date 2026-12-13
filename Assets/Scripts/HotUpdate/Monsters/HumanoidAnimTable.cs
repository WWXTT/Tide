using System;
using System.Collections.Generic;
using CardCore;

namespace MonsterRig
{
    /// <summary>
    /// 人形战斗控制器状态表的一行（<see cref="HumanoidAnimTable"/>）：一个控制器状态 = 一段资源包片段。
    /// 状态名 = {Kind}_{Family}_{Variant}[_Femn|_Masc]：Kind=动作类别（Idle/Fidget/Attack/Guard/Hit/Death/Walk），
    /// Family=套（姿态族，待机与小动作按套绑定），Variant=同义动作的第几组。
    /// 受击/死亡的 Variant 末位字母 B/F/L/R 是方向（2026-12-13 定向受击/倒地）：运行时按它认「哪一侧挨打」
    ///（<see cref="HumanoidAnimTuning.BlowSideOf"/>——剑包受击的字母是击退方向、要取反，其余照字母），状态表本身不另存字段。
    /// </summary>
    [Serializable]
    public class HumanoidAnimStateRow
    {
        public string name = "";    // 控制器状态名 = 寻址键
        public string clip = "";    // 片段名（控制器里查得到才算有效——防表与控制器错位）
        public string family = "";  // 套：Sword / Gbl / Bow / Beast（待机与小动作起止姿态所属；攻击/防御/受击/死亡/走跑仅作盘点读数）
        public float len;           // 片段原长（秒）
        public float speed = 1f;    // 状态倍速（攻击按接触帧、死亡按目标时长烘）
        public float offset;        // 起始偏移（归一化；攻击=长前摇只留接触帧前一段）——驱动器起播时带入，控制器状态本身不烘
        public bool loop;
        public string style = "";   // ""=不分性别 / Femn / Masc（分性别片段只分给对应模型）
        public string pack = "";    // 来源资源包（SwordCombat / GoblinLocomotion / BowCombat / Creature=大型生物攻击包 / Composite=拼段）——只作盘点读数
    }

    [Serializable]
    public class HumanoidAnimTableRoot
    {
        public string controller = "";   // 对应控制器资产名（驱动器核对，防错挂别的控制器）
        /// <summary>攻击片段烘焙时用的命中提前量（秒，HumanoidAnimTuning.ImpactLeadSeconds）——
        /// 驱动器把它报给编舞器当命中等待，与状态倍速/起始偏移同批生成，保证对得上拍。</summary>
        public float impactLead;
        public string generatedNote = "";
        public List<HumanoidAnimStateRow> states = new List<HumanoidAnimStateRow>();
    }

    /// <summary>
    /// 人形战斗控制器状态表（2026-12-09）：Assets/Configs/HumanoidBattleAnim.json，编辑器工具
    /// HumanoidBattleAnimBuilder 重建控制器时同批写出——控制器 + 状态表是一对产物，不手改；
    /// 增减片段 = 改工具的归类表后重跑「重建战斗控制器」。
    ///
    /// 为什么要一张表：AnimatorController 是编辑器专属类型，运行时（热更程序集、真机）拿不到
    /// 状态列表；<see cref="HumanoidUnitAnimator"/> 按本表寻址（状态名 → Animator.StringToHash），
    /// 倍速/起始偏移/循环/性别随表下发。加载走配置文本收口 TidePaths.ReadConfigText
    /// （Configs 组 TextAsset，地址=文件名；编辑器直读源文件，重跑工具后 Reload 即生效）。
    /// 读不到只报一次告警：人形驱动不就绪，战场按既有口径回落。
    /// </summary>
    public static class HumanoidAnimTable
    {
        public const string ConfigRelativePath = "Configs/HumanoidBattleAnim.json";

        static HumanoidAnimTableRoot _root;
        static string _loadError;

        public static bool Loaded => _root != null;
        public static string LoadError => _loadError;

        /// <summary>全部状态行（生成顺序）；驱动器自行按名字前缀分组。空表=配置缺失。</summary>
        public static IReadOnlyList<HumanoidAnimStateRow> States
        {
            get
            {
                EnsureLoaded();
                return _root != null ? (IReadOnlyList<HumanoidAnimStateRow>)_root.states : Empty;
            }
        }

        /// <summary>控制器资产名（核对用）；配置缺失为空串。</summary>
        public static string ControllerName
        {
            get { EnsureLoaded(); return _root != null ? _root.controller ?? "" : ""; }
        }

        /// <summary>攻击片段烘焙时用的命中提前量（秒）；配置缺失为 0（调用方回落常量）。</summary>
        public static float ImpactLead
        {
            get { EnsureLoaded(); return _root != null ? _root.impactLead : 0f; }
        }

        static readonly HumanoidAnimStateRow[] Empty = new HumanoidAnimStateRow[0];

        /// <summary>重载（编辑器重跑生成工具后免重启；验证器亦用）。</summary>
        public static void Reload()
        {
            _root = null;
            _loadError = null;
            EnsureLoaded();
        }

        static void EnsureLoaded()
        {
            if (_root != null || _loadError != null) return; // 失败只报一次，不逐单位刷日志
            try
            {
                string raw = TidePaths.ReadConfigText(ConfigRelativePath);
                if (!string.IsNullOrEmpty(raw))
                {
                    var root = TideJson.FromJson<HumanoidAnimTableRoot>(raw);
                    if (root != null && root.states != null && root.states.Count > 0) _root = root;
                    else _loadError = "状态表为空（" + ConfigRelativePath + "）";
                }
                else _loadError = "状态表缺失（" + ConfigRelativePath + "，先跑菜单 Tools/Synty模型/人形战斗动画）";
            }
            catch (Exception ex)
            {
                _loadError = "状态表解析失败：" + ex.Message;
            }
            if (_loadError != null) UnityEngine.Debug.LogWarning("[HumanoidAnimTable] " + _loadError);
        }
    }
}

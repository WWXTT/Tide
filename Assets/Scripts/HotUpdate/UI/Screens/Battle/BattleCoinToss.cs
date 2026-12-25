using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 开场掷硬币演出（2026-10-19 掷币演出挪战场定案·方案B）。
    ///
    /// **硬币是预制体烘焙件**（2026-12-13 用户定案：常驻界面件烘进原预制体）：BattleMode.prefab/Opening/
    /// coin-toss——圆柱银边+上下双色圆盘三件（body / face-self / face-opp），各带材质资产
    /// Assets/Art/Materials/BattleCoin_Edge|Self|Opp.mat（URP Lit，分区格材质模板同源）；本类只取节点、
    /// 激活、定位、收起，不再运行时拼装网格与材质（旧 BuildCoin/MakeFaceDisc/SetBodyMaterial 整链退役）。
    /// 蓝面=我方先手/红面=对方先手（v3 对调），落定浮字明示。
    ///
    /// 结果先定后演（Random.value&lt;0.5 与旧 PreMatch 同源 50/50），自旋终角按结果钉死胜方面朝上
    /// （2026-10-26 定案：终态平躺落格 0.1 高、翻转 0/180、去 -32° 镜头微倾不朝向相机）；
    /// 落地装饰=Impact 爆点（金）+ world 浮字（BattleFieldView.FloatTextAsync 公开转发；浮字挂点=
    /// 同容器的烘焙空节点 coin-result-text）。
    /// 纯演出件：发生在引擎开局前，不接投影器/演出路由/视觉门；预制体三件均无 Collider（不扰棋盘射线）。
    /// 动画风格对齐 BattleBoardAssemble：realtimeSinceStartup 计时+缓动+终态钉死，skipRequested
    /// 跳过=直接落定终态（效果照发，结果不变）。
    /// 缺件降级：取不到烘焙硬币（回落装台没有 BattleMode 实例、预制体被改）=报错一次并直接返回结果，不演。
    /// </summary>
    public static class BattleCoinToss
    {
        private const string CoinNodeName = "coin-toss";           // BattleMode.prefab/Opening 下
        private const string ResultTextNodeName = "coin-result-text";
        private const string SelfFaceNodeName = "face-self";       // +Y 盘（我方先手面·v3 对调）
        private const string OppFaceNodeName = "face-opp";         // −Y 盘（对方先手面）

        private const float RestY = 0.1f;      // 落定高度（2026-10-26 用户定案：贴格面平躺，币厚 0.1）
        private const float ApexY = 3.3f;      // 抛起顶点
        private const float FlightSeconds = 1.35f;
        private const float BounceSeconds = 0.3f;
        private const float HoldSeconds = 1.0f; // 落定驻留（≥浮字 0.9s——浮字挂在硬币同级节点下，先于收起寿终）
        private const int SpinTurns = 4;        // 自旋整圈数（终角=整圈+按结果 0/180°，平躺无倾角）

        // 结果浮字配色=落定面的材质色（BattleCoin_Self/Opp.mat 的 _BaseColor，面与字同色单源——
        // 改材质即同步）；取不到面材质时回落下列常量（=建材质时的色值）
        private static readonly Color SelfFaceColor = new Color(0.30f, 0.55f, 1.00f);  // 蓝面=我方先手（2026-10-23 v3 对调）
        private static readonly Color OppFaceColor = new Color(0.92f, 0.28f, 0.24f);   // 红面=对方先手
        private static readonly Color ImpactGold = new Color(1f, 0.82f, 0.35f);

        /// <summary>掷币演出（~2.7s+驻留）：restPos=落定点（棋盘中心上方），返回 playerFirst
        ///（true=我方先手——蓝面朝上，v3 对调后口径）。forcedResult=联机局注入服务器权威结果
        ///（2026-10-28 先手前移定案；null=本地先定后演 50/50）。skipRequested 恒真=固定先后手模式
        /// 快进演出（飞行段瞬断、落定+结果浮字照发）。拆台/异常兜底/烘焙件缺失=不演直接返回结果。</summary>
        public static async UniTask<bool> PlayAsync(Vector3 restPos, Func<bool> skipRequested, bool? forcedResult = null)
        {
            bool playerFirst = forcedResult ?? UnityEngine.Random.value < 0.5f; // 结果先定后演（forced=网络局服务器权威）
            var rest = restPos + Vector3.up * RestY;
            Transform coin = AcquireCoin(); // 烘焙件：激活待用（缺件=null，直接返回结果）
            if (coin == null) return playerFirst;
            try
            {
                coin.transform.position = rest;
                float targetSpin = SpinTurns * 360f + (playerFirst ? 0f : 180f);
                float t0 = Time.realtimeSinceStartup;

                // ---- 飞行段：抛物线升降 + 绕世界 X 轴自旋（快起慢收） ----
                while (Time.realtimeSinceStartup - t0 < FlightSeconds)
                {
                    if (coin == null) return playerFirst; // 拆台
                    if (skipRequested != null && skipRequested()) break;
                    float k = (Time.realtimeSinceStartup - t0) / FlightSeconds;
                    float y = Mathf.Lerp(RestY, ApexY, 4f * k * (1f - k)); // 0→顶点→0 抛物线
                    float spin = targetSpin * (1f - Mathf.Pow(1f - k, 2.4f)); // easeOut：起始快终段慢
                    coin.transform.position = rest - Vector3.up * RestY + Vector3.up * y;
                    coin.transform.rotation = Quaternion.AngleAxis(spin, Vector3.right);
                    await UniTask.Yield();
                }

                // ---- 落定段：小弹跳 + 平躺落格（2026-10-26 用户定案：去 -32° 镜头微倾，
                // 终态=纯自旋角（按结果 0/180° 翻面）平躺格面，不朝向相机） ----
                var finalRot = Quaternion.AngleAxis(targetSpin, Vector3.right);
                t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < BounceSeconds)
                {
                    if (coin == null) return playerFirst; // 拆台
                    if (skipRequested != null && skipRequested()) break;
                    float k = (Time.realtimeSinceStartup - t0) / BounceSeconds;
                    float bounce = Mathf.Sin(k * Mathf.PI) * 0.35f; // 一次小弹跳
                    coin.transform.position = rest + Vector3.up * bounce;
                    coin.transform.rotation = finalRot;
                    await UniTask.Yield();
                }
                coin.transform.position = rest; // 终态钉死（消浮点残差）
                coin.transform.rotation = finalRot;

                // ---- 落地装饰：金爆点 + 结果浮字（先色后文：面已可读，浮字点题） ----
                BattleEffectFx.PlayImpact(rest - Vector3.up * 0.05f, ImpactGold); // 币底贴格面（2026-10-26 随 RestY 0.1 同步）
                // 浮字挂直立的烘焙挂点而非币体（2026-10-24 修复）：对方先手局币终态绕 X 翻转 180°，
                // 挂币体局部 (0,1.1,0) 会把字按到板面之下、且「上浮」随翻转朝地心（实测三连对方
                // 先手局结果字全埋地下）。挂点直立=世界系上浮；朝向归 StatsBillboard 恒看相机。
                // 浮字本体仍由 ShowFloatText 现建现毁（一次性演出件，0.9s 寿终自毁）；挂点常驻不销毁。
                var textHolder = coin.parent != null ? coin.parent.Find(ResultTextNodeName) : null;
                if (textHolder != null)
                {
                    textHolder.position = rest;
                    BattleFieldView.ShowFloatText(textHolder, 1.1f,
                        playerFirst ? "我方先手！" : $"对方先手·我方 +{CardCore.GameCore.SecondPlayerArmorBonus} 护甲",
                        FaceColorOf(coin, playerFirst ? SelfFaceNodeName : OppFaceNodeName,
                            playerFirst ? SelfFaceColor : OppFaceColor));
                }
                Debug.Log($"[BattleCoinToss] 掷币落定：playerFirst={playerFirst}（蓝面我方/红面对方·v3 对调）");
                t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < HoldSeconds)
                {
                    if (coin == null) break; // 提前拆台：浮字挂点随根同殁，直接收
                    await UniTask.Yield();
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[BattleCoinToss] 演出异常（兜底=直接返回结果）：{ex.Message}");
            }
            finally
            {
                if (coin != null) coin.gameObject.SetActive(false); // 收起（烘焙件随战场根每场重建，不销毁）
            }
            return playerFirst;
        }

        /// <summary>取烘焙硬币（BattleMode.prefab/Opening/coin-toss）并激活；缺件报错一次返回 null。</summary>
        private static Transform AcquireCoin()
        {
            var opening = BattleStageDirector.OpeningRoot;
            var coin = opening != null ? opening.Find(CoinNodeName) : null;
            if (coin == null)
            {
                Debug.LogError($"[BattleCoinToss] 战场预制体缺开场件 {BattleStageDirector.OpeningName}/{CoinNodeName}"
                    + $"（检查 BattleMode.prefab）——掷币不演，直接出结果");
                return null;
            }
            coin.gameObject.SetActive(true);
            return coin;
        }

        /// <summary>落定面的材质色（<c>_BaseColor</c>，与硬币面同色单源）；面节点/材质缺失回落 fallback。</summary>
        private static Color FaceColorOf(Transform coin, string faceName, Color fallback)
        {
            var face = coin.Find(faceName);
            var mat = face != null ? face.GetComponent<Renderer>()?.sharedMaterial : null;
            return mat != null && mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : fallback;
        }
    }
}

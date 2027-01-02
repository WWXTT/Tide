using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using SynergyUI; // CardDataPaths（TideServer 共享文件，见 csproj 显式条目）

namespace CardCore.Network
{
    /// <summary>
    /// 随机预组卡组（2026-10-28 开局流程改版「不选=随机卡组」定案，三方同源）：
    /// 联机服务器超时兜底（NetRoom.PumpDeckPickCountdown）/ 客户端随机档 / NetAiFiller AI 客人。
    /// 口径 = CardDataPaths.PresetDeckNames 三套主题预组（TutorialData 只读 json）随机抽一套整组
    /// （cardIds；skillCardId 已随 2026-12-25 定稿版移除角色技能系统删除）——预组卡全在教学表
    /// 合并索引内，但仍须按现行构筑规则通过 ValidateDeckSubmit。
    /// 主题预组全不可用时，从共享卡表选合规备用组。不会改写随包预组或为旧卡选择攻防方式。
    /// </summary>
    public static class NetPresetDecks
    {
        private static readonly Random Rng = new Random();
        private static readonly object RngLock = new object();

        /// <summary>随机抽一套合规预组。预组均不可用时，用通过同一提交校验的备用组。</summary>
        public static string[] RandomPreset()
        {
            var names = CardDataPaths.PresetDeckNames;
            if (names == null || names.Length == 0) return FallbackDeck();
            int start;
            lock (RngLock) { start = Rng.Next(names.Length); }
            for (int i = 0; i < names.Length; i++)
            {
                var ids = TryLoad(names[(start + i) % names.Length]);
                if (ids == null || ids.Length == 0) continue;
                var submit = new MsgDeckSubmit { CardIds = ids, Digest = NetMatchHandshake.ComputeDeckDigest(ids) };
                if (NetMatchHandshake.ValidateDeckSubmit(submit, out _)) return ids;
            }
            return FallbackDeck();
        }

        /// <summary>选牌超时、客户端和联机对手共享保底路径。先试玩家卡池，必要时使用合并卡池。</summary>
        public static string[] FallbackDeck()
        {
            string[] SelectDeck(IEnumerable<CardData> cards)
            {
                var ids = cards.Where(c => IsUsableCard(c) && !c.IsTokenTemplate && !string.IsNullOrEmpty(c.ID))
                    .Select(c => c.ID).Distinct().Take(GameCore.DeckMinCards).ToArray();
                if (ids.Length != GameCore.DeckMinCards) return null;
                var submit = new MsgDeckSubmit { CardIds = ids, Digest = NetMatchHandshake.ComputeDeckDigest(ids) };
                return NetMatchHandshake.ValidateDeckSubmit(submit, out _) ? ids : null;
            }

            return SelectDeck(CardCatalog.LoadPlayPool()) ?? SelectDeck(CardCatalog.LoadAll());
        }

        /// <summary>回环与填位用的基础卡池。旧卡仍可编辑，但不参与联机自动组牌。</summary>
        public static bool IsUsableCard(CardData card)
            => card != null && DeckCompositionValidator.CheckShape(card).Count == 0
               && DeckCompositionValidator.CheckEffectLegality(card).Count == 0;

        /// <summary>按名读取一套预组（文件缺失/损坏返回 null——不抛）。</summary>
        public static string[] TryLoad(string deckName)
        {
            try
            {
                string path = CardDataPaths.TutorialFileIn(deckName + ".json");
                if (!File.Exists(path)) return null;
                var j = JObject.Parse(File.ReadAllText(path));
                var cardIds = j["cardIds"] as JArray;
                if (cardIds == null || cardIds.Count == 0) return null;
                var ids = new List<string>(cardIds.Count);
                foreach (var t in cardIds)
                {
                    var id = (string)t;
                    if (!string.IsNullOrEmpty(id)) ids.Add(id);
                }
                return ids.ToArray();
            }
            catch (Exception)
            {
                return null; // 预组属随包只读资产——损坏按缺失处理（上层轮空/兜底）
            }
        }
    }
}

using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace CardCore
{
    /// <summary>
    /// 卡表紧凑发射（2026-10-13 对齐 EffectSlim.EmitCompact 按值省略定案）：
    /// {"cards":[…],"deckConfig":{…}} 只写偏离默认的增量列——读侧 TideJson/JsonUtility
    /// 缺字段落字段初始值（ParseCost(null)=全0费 / ParseCardtype 默认生物 / ParseFlags 默认
    /// None / linkAuras 与 payload 均有 null 守卫），旧全量文件共存互读。
    /// 发射器居 CardCore=TideServer 共享源编译（TideServer.csproj Include CardCore\**），无头往返可测。
    /// 生物恒写独立攻防布尔值和已选择的方式。关闭状态也保留。
    /// 发射口径：身份三件（id/cardName/supertype）恒写；illustration 非空必写——立绘名即
    /// 3D 模型检索键（MonsterModelResolver 同源：illustration=模型目录名精确命中档），
    /// 压缩不得丢失。payload/linkAuras 与 EffectSlim.EmitAtom/EmitLinkAura 同源共用
    /// （可见性 public 化即为此），口径升级单点同改。
    /// </summary>
    public static class CardConfigCompact
    {
        /// <summary>瘦格式紧凑落盘文本（缩进 JSON）。deckConfig 仅在偏离默认（copiesPerCard≠3）时写。</summary>
        public static string EmitCompact(List<CardConfigEntry> cards, DeckConfig deckConfig = null)
        {
            var arr = new JArray();
            if (cards != null)
                foreach (var c in cards)
                {
                    var o = EmitEntry(c);
                    if (o != null) arr.Add(o);
                }
            var root = new JObject { ["cards"] = arr }; // cards 恒写（空表也写）——LoadCardsFromText 直接 foreach，null 会 NRE
            if (deckConfig != null && deckConfig.copiesPerCard != 3)
                root["deckConfig"] = new JObject { ["copiesPerCard"] = deckConfig.copiesPerCard };
            return root.ToString(Newtonsoft.Json.Formatting.Indented);
        }

        private static JObject EmitEntry(CardConfigEntry c)
        {
            if (c == null || string.IsNullOrEmpty(c.id)) return null;
            var o = new JObject
            {
                ["id"] = c.id,
                ["cardName"] = c.cardName ?? "",
                ["supertype"] = string.IsNullOrEmpty(c.supertype) ? nameof(Cardtype.Creature) : c.supertype,
            };
            // 内容指纹（2026-11-05 ID 冻结配套）：id 与内容解耦后，去重/漂移检测靠这列。
            // 旧档缺列 = 不写（读侧 null），下次保存由 ToEntry 回填。
            if (!string.IsNullOrEmpty(c.hash)) o["hash"] = c.hash;
            if (!string.IsNullOrEmpty(c.illustration)) o["illustration"] = c.illustration;
            if (c.power != 0) o["power"] = c.power;
            if (c.life != 0) o["life"] = c.life;
            if (c.stamina != 0) o["stamina"] = c.stamina; // 体力（2026-12-25 定稿版）：0=未填省略
            if (HasCost(c.costList))
            {
                var cost = new JArray();
                foreach (var v in c.costList) cost.Add(v);
                o["costList"] = cost; // 全零费用省略——ParseCost(null)=空 ElementCost 同语义
            }
            if (c.keywords != null && c.keywords.Count > 0) o["keywords"] = new JArray(c.keywords);
            if (c.tags != null && c.tags.Count > 0) o["tags"] = new JArray(c.tags);
            // 测试/夹具四色地覆盖（2026-11-15）：仅测试素材卡有值；正常卡空表不写列。
            if (c.landColors != null && c.landColors.Count > 0) o["landColors"] = new JArray(c.landColors);
            if (c.effects != null && c.effects.Count > 0)
                o["effects"] = JArray.Parse(TideJson.ToJson(c.effects)); // 内嵌 PascalCase 全量（TestDecks 夹具 legacy 通道）
            // 旧箭头只读不写，局部光环固定覆盖六个相邻格。
            if (c.effectIds != null && c.effectIds.Count > 0) o["effectIds"] = new JArray(c.effectIds);
            if (c.linkAuras != null && c.linkAuras.Count > 0)
            {
                var auras = new JArray();
                foreach (var a in c.linkAuras)
                {
                    var la = EffectSlim.EmitLinkAura(a);
                    if (la != null) auras.Add(la);
                }
                if (auras.Count > 0) o["linkAuras"] = auras;
            }
            // 两项布尔值分别持久化，方式只在选择后写入。
            bool isCreature = string.IsNullOrEmpty(c.supertype)
                              || !Enum.TryParse<Cardtype>(c.supertype, out var st)
                              || st == Cardtype.Creature;
            if (isCreature)
            {
                o["attackAbility"] = c.attackAbility ?? false;
                o["guardAbility"] = c.guardAbility ?? false;
                if (!string.IsNullOrEmpty(c.attackStyle)) o["attackStyle"] = c.attackStyle;
                if (!string.IsNullOrEmpty(c.defenseStyle)) o["defenseStyle"] = c.defenseStyle;
            }
            if (c.speedBonus != 0) o["speedBonus"] = c.speedBonus;
            if (c.durability != 0) o["durability"] = c.durability;
            //（场地标记 isField 已随 2026-12-03 场地概念移除：不再发射/读取）
            //（卡级代价列 payloads/payload 发射已随 2026-11-08 代价效果级化整删——
            //  代价唯一形态=效果级 Costs，随 effectIds→Effects.json 通道走）
            return o;
        }

        private static bool HasCost(List<float> costList)
        {
            if (costList == null) return false;
            foreach (var v in costList)
                if (v != 0f) return true;
            return false;
        }
    }
}

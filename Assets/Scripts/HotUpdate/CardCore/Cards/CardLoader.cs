using System;
using System.Collections.Generic;
using System.IO;
using CardCore.Attribute;
using CardCore.Attribute.Handlers;
using System.Linq;

namespace CardCore
{
    // ======================================== JSON 数据结构 ========================================

    /// <summary>
    /// 关键词定义（运行时由原子效果表的 Grant* 条目合成，见 CardLoader.LoadKeywords）
    /// </summary>
    [Serializable]
    public class KeywordDefinition
    {
        public string id;
        public string nameZh;
        public string nameEn;
        public string color;
        public string description;
        public bool isPassive;
        public string atomicEffect;     // 被动授予的关键词原子效果（GrantXxx）
        public string triggerTiming;    // 触发式：TriggerTiming 枚举名，空=被动
        public string triggeredEffect;  // 触发时执行的原子效果（区别于 atomicEffect 的授予）
        public int value;               // 触发效果数值
        public int value2;              // 触发效果第二数值
        public string duration;         // DurationType 枚举名
        /// <summary>关键词档位 1..3（2026-12-26：读原子表行 Tags 的「1档/2档/3档」；0=未声明=不计属性预算）。</summary>
        public int tier;
        /// <summary>属性点轨道：'L'=最大生命（绿主色/生存类），'P'=攻击力（其余）。</summary>
        public char attributeStat;
    }

    /// <summary>
    /// 卡牌配置条目（JSON 中单张卡的数据）
    /// </summary>
    [Serializable]
    public class CardConfigEntry
    {
        /// <summary>卡牌稳定 ID（2026-11-05 冻结：一经分配永不改写；新卡缺省 = "C_"+内容指纹）。</summary>
        public string id;
        /// <summary>内容指纹（= ContentHasher.HashCard，不含 id 自身）——只用于去重与漂移检测，
        /// 不参与身份。旧档缺列 = null，下次保存回填。</summary>
        public string hash;
        public string cardName;
        public string supertype;
        public int power;
        public int life;
        /// <summary>体力（2026-12-25 定稿版）：0=未填（装载侧生物按卡面下限 1 补，非生物 0）。</summary>
        public int stamina;

        // 立绘名（2026-10-13 ACard 六区）：Assets/Art/Icons/{illustration}.png；
        // 空/缺省 = 预制体占位图（ACardView.TrySetArt 加载失败保持占位同口径）
        public string illustration;

        // 费用（2026-10-04 位置数组化；2026-10-28 P2 席位收缩）：下标=ManaType 枚举序号
        // [灰,红,蓝,绿,任意]（5 位；旧 6/7 位档由 ElementCost 构造器重排迁移）；
        // 旧 [{manaType,amount}] 对列表形态已随全表重推退役。
        public List<float> costList;
        public List<string> keywords;
        public List<string> tags;
        public List<CardEffectData> effects;

        /// <summary>测试/夹具专用四色地（2026-11-15 地牌改版）：仅测试开局素材卡使用；正常卡表不填。
        /// 值=ManaType 枚举序号（0灰/1红/2蓝/3绿），装载后写入 CardData.TestLandColors。</summary>
        public List<int> landColors;

        // 扩展字段（缺省 → 旧行为，向后兼容）
        public string arrows;      // 逗号分隔的 HexDirection Flags 名，如 "Up,LowerRight"

        // 效果引用（2026-09-14 效果引用化）：效果定义统一在 Tide/Effects.json（EffectsLibrary），
        // 卡表只存 id（ContentHasher.HashEffect 8 位 hex）。与内嵌 effects 双格式并存——
        // effectIds 非空优先（新格式）；TestDecks 旧夹具继续走内嵌。
        public List<string> effectIds;

        // 连接光环声明（三轨制 2026-09-09）：箭头指向格占据者享受的持续效果（stat/keyword 二选一）
        public List<LinkAuraData> linkAuras;

        // 系统动作资格位（2026-11-06 opt-in 改版）：攻/守默认不带，卡面声明才有——
        // 正向列（attackAbility/guardAbility），旧 noAttack/noGuard opt-out 列
        // 已随全表迁移退役（缺列=false=不带）。speedBonus 缺省 2（装载处迁移）；
        // surplusToDurability 已随拆分定案退役（残留列按未知字段忽略）
        public bool attackAbility;
        public bool guardAbility;
        public int speedBonus;

        // 建筑耐久（2026-09-24 定案：建筑=耐久体，被攻击每次仅损失 1 点，归零销毁；0=无）——生物不使用
        public int durability;

        //（场地标记 isField 已随 2026-12-03 场地概念移除：旧 JSON 残留键由 JsonUtility 忽略）

        //（卡级代价列 payload/payloads/costRows 已随 2026-11-08 代价效果级化整删——
        //  代价唯一形态=效果级 Costs（随效果列装载还原）；卡表不再落代价列，
        //  旧档残留键由 JsonUtility 忽略，卡级存量 0 条无迁移。）
    }

    // CostJsonEntry（{manaType, amount} 对）已删除（2026-10-04 费用位置数组化）：
    // costList 现为 float 位置数组（下标=ManaType 枚举序号）。

    /// <summary>
    /// 卡组配置
    /// </summary>
    [Serializable]
    public class DeckConfig
    {
        public int copiesPerCard = 3;
    }

    /// <summary>
    /// 测试卡牌配置包装
    /// </summary>
    [Serializable]
    public class TestCardsConfigWrapper
    {
        public List<CardConfigEntry> cards;
        public DeckConfig deckConfig;
    }

    // ======================================== 卡牌加载器 ========================================

    /// <summary>
    /// 卡牌加载器 - 从 JSON 配置构建 CardData 和测试卡组
    /// </summary>
    public static class CardLoader
    {
        private static Dictionary<string, KeywordDefinition> _keywordCache;

        /// <summary>
        /// 加载关键词定义 —— 关键词本身即原子效果（GrantXxx），不单独开表：
        /// 直接从原子效果表（AtomicEffectTable ← 原子表五分文件）的 Grant* 条目合成。
        /// 中文名/描述/颜色取自表内字段；id 取 GrantKeywordHandlerFactory 登记的运行时关键词 id
        /// （与写入 IHasKeywords 的字符串同源，如 GrantStealth → Stealth；GrantReborn 已于 2026-12-26 删除）。
        /// 2026-12-03 起关键词只由**卡面本体**（effectIds 直引 Grant 原子）与**连接光环 keyword 条目**
        /// 提供——效果层赋予通道已删；Grant 行仍留表作目录/计价/卡面直引。
        /// 未登记 Specs 的 Grant 行**跳过**（2026-10-08 坚韧指示物化：GrantToughness 行已非关键词——
        /// 防止退化拼出幽灵目录条目）；旧「去 Grant 前缀」兜底随之退役。
        /// 触发式关键词（triggerTiming）表内暂无来源，统一按被动处理。
        /// （2026-09-08 冲锋/突袭已去关键词化：GrantHaste/GrantRush 删除，改由登场效果表达。）
        /// </summary>
        public static Dictionary<string, KeywordDefinition> LoadKeywords()
        {
            if (_keywordCache != null) return _keywordCache;

            _keywordCache = new Dictionary<string, KeywordDefinition>();
            foreach (var atom in AtomicEffectTable.GetAll())
            {
                // EnumName = 英文枚举名（GrantXxx）；Grant 前缀 = 可作为关键词授予的原子
                if (atom == null || string.IsNullOrEmpty(atom.EnumName) || !atom.EnumName.StartsWith("Grant"))
                    continue;
                if (!Enum.TryParse<AtomicEffectType>(atom.EnumName, out var type))
                    continue;
                if (!GrantKeywordHandlerFactory.TryGetKeywordId(type, out var keywordId))
                    continue; // 未登记=非关键词族 Grant 行（如指示物化的坚韧），不进关键词目录

                // 关键词定义描述=**效果说明**（2026-11-07 关键词特判）：效果层关键词行 Description
                // 现为「赋予{target}X：<效果说明>」——关键词定义只要冒号后的效果说明，避免
                // {target} 字面进悬浮/光环库文案（卡面效果文本仍读行 Description 原文）。
                string keywordDesc = atom.Description ?? "";
                if (keywordDesc.StartsWith("赋予{target}"))
                {
                    int colon = keywordDesc.IndexOf('：');
                    if (colon >= 0) keywordDesc = keywordDesc.Substring(colon + 1);
                }
                // 2026-12-26 关键词系统改版：档位放 Tags（1档/2档/3档），属性点要求读 KeywordTier 配置表。
                // 缺档位不静默兜底——装载期点名（该关键词不计属性预算，直至补 Tag）。
                if (!Attribute.KeywordThreshold.TryParseTierTag(atom.Tags, out int keywordTier))
                {
                    keywordTier = 0;
                    TideLog.Error($"[CardLoader] 关键词行 {atom.HashId}（{atom.EnumName}）Tags 未声明唯一档位"
                                  + "（应为 1档/2档/3档之一）——该关键词不计属性点预算，补表后重载");
                }
                var primaryColor = ElementAffinities.GetAffinityForEffect(type).PrimaryColor;
                _keywordCache[keywordId] = new KeywordDefinition
                {
                    id = keywordId,
                    nameZh = atom.DisplayName,      // 中文短名（冲锋/突袭…）
                    nameEn = atom.EnumName,
                    color = primaryColor.ToString(), // 源自表 ManaList 主色（装载时并入 Tags 色名；旧 EffectColor 列已删）
                    description = keywordDesc,      // 效果说明（已去「赋予{target}X：」前缀）
                    isPassive = true,
                    atomicEffect = atom.EnumName,   // 被动授予的原子效果（GrantXxx）
                    tier = keywordTier,
                    // 绿主色=生存类 → 最大生命；红/蓝/灰（进攻/行动/干扰/规则类）→ 攻击力。
                    attributeStat = primaryColor == ManaType.Green ? 'L' : 'P',
                };
            }
            // 重型装甲（2026-12-26 三改）：建筑固定关键词——无 Grant 原子行（不占槽、不设门槛、不单独计价：
            // 建筑固定成本 BuildingArmorCost 2.5 灰已并入 CardCompositionCost 的身材价；不写 Keywords、不占属性预算）。
            _keywordCache[Attribute.KeywordRules.HeavyArmor] = new KeywordDefinition
            {
                id = Attribute.KeywordRules.HeavyArmor,
                nameZh = "重型装甲",
                nameEn = "HeavyArmor",
                color = "Gray",
                description = "所有战场建筑固定拥有：常规生物的即时普通攻击对其单次伤害钳制为 1；蓄力重击与效果伤害不受影响。",
                isPassive = true,
                atomicEffect = null,
                tier = 0,
                attributeStat = 'P',
            };
            return _keywordCache;
        }

        /// <summary>
        /// 获取已加载的关键词定义
        /// </summary>
        public static KeywordDefinition GetKeywordDefinition(string keywordId)
        {
            if (_keywordCache != null && _keywordCache.TryGetValue(keywordId, out var def))
                return def;
            return null;
        }

        /// <summary>
        /// 从 JSON 加载测试卡牌列表（2026-09-27 去 Unity 化：原 Resources.Load 直读 Assets/Resources 下同名 json）
        /// </summary>
        public static List<CardData> LoadCards(string jsonPath)
        {
            string path = Path.Combine(TidePaths.DataPath, "Resources", jsonPath + ".json");
            string jsonText = null;
            try
            {
                if (File.Exists(path)) jsonText = File.ReadAllText(path);
            }
            catch (Exception) { }
            if (jsonText == null)
            {
                TideLog.Warn($"[CardLoader] 卡牌配置未找到: {path}");
                return new List<CardData>();
            }

            var wrapper = TideJson.FromJson<TestCardsConfigWrapper>(jsonText);
            var result = new List<CardData>();

            foreach (var entry in wrapper.cards)
            {
                var cardData = CreateCardData(entry);
                result.Add(cardData);
            }

            // D≤C 超模校验已移除（2026-09-24 定案：效果层纯表累加、卡层只算减费，直判无意义）
            ValidateComboDomains(result);
            ValidateMountHosts(result);
            ValidateRandomParams(result);
            ValidateSpellShape(result);
            ValidateEnchantShape(result);
            ValidateCreatureShape(result);
            ValidateAtomParams(result);
            ValidateKeywordGrants(result);
            ValidateKeywordThresholds(result); // 2026-12-26：关键词档位属性点预算构筑期强制校验
            var g4Broken = ValidateCompositeAtoms(result); // G4 展开后校验：违规整卡剔除（不静默降级）
            g4Broken.UnionWith(ValidateValueBounds(result)); // §4.3 上界拒绝=整卡剔除（与 G4 同权·一次 RemoveAll）
            if (g4Broken.Count > 0) result.RemoveAll(c => g4Broken.Contains(c.ID));

            return result;
        }

        /// <summary>奇迹形态校验（2026-10-15 深夜三类卡改版；2026-11-05 充能系统动作化修订）：
        /// ① 主动效果 1..3（0=白板奇迹无意义；>3 超抉择上限）、总效果数 ≤4；
        /// ② 全部为主动（Activate_Active/Activate_Instant——响应式 Activate_Response 不算，
        ///    奇迹施放走整卡 ctst 通道没有响应发动口）。
        /// 内嵌抉择分支检查已删（2026-10-31 P12：kind==2 整链退役——奇迹模式=主动效果数）。
        ///（充能形态位已随 2026-11-05 充能系统动作化改版删除——充能不再是卡上效果，任意手牌卡可宣。）
        /// 可见不炸——坏卡点名。</summary>
        private static void ValidateSpellShape(List<CardData> cards)
        {
            foreach (var card in cards)
            {
                if (card == null) continue;
            // 2026-12-26：不可组合原子 → 独立奇迹规则（固定一个槽/2 速；无效原子宿主角逐保留）——非法形态点名拦截
            var uncombinableReason = EffectEligibility.UncombinableMiracleRejectReason(card);
            if (uncombinableReason != null)
                TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：{uncombinableReason}——构筑期拦截");
            if (card.Supertype != Cardtype.Spell || card.Effects == null) continue;
            // 2026-12-26：普通奇迹速度 = 3 − 槽位；不可组合原子独立奇迹固定 2 速 ——基础速度 BaseSpeed 必须 0
            foreach (var e0 in card.Effects)
                if (e0 != null && e0.BaseSpeed != 0)
                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：奇迹效果 {e0.Id} BaseSpeed={e0.BaseSpeed} 非法——奇迹速度=3−槽位（不可组合独立奇迹固定 2 速），基础速度必须 0——构筑期拦截");
                int count = card.Effects.Count;
                if (count < 1 || count > 4)
                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：奇迹须挂 1~4 个主动效果" +
                                  $"（现 {count} 个）——构筑期拦截");
                int activeCount = 0;
                foreach (var e in card.Effects)
                {
                    int t = e?.TriggerTiming ?? -1;
                    if (t != (int)TriggerTiming.Activate_Active && t != (int)TriggerTiming.Activate_Instant)
                        TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：奇迹效果 {e.Id} 须为主动" +
                                      "（主阶段/瞬间——奇迹只挂主动效果，自动/触发/响应档不收）——构筑期拦截");
                    else activeCount++;
                }
                if (activeCount < 1 || activeCount > 3)
                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：奇迹主动效果须 1~3 个" +
                                  $"（现 {activeCount}——施放时择一发动）——构筑期拦截");
            }
        }

        /// <summary>建筑形态校验（2026-12-26 关键词系统改版）：建筑**固定只有 1 个效果**——
        /// 1 个自动效果或 1 个光环效果（二选一，不能同时挂两个；重甲/重型装甲是固定关键词不占此项）。
        /// **主动效果全拒**；攻/守/体力/恢复体力（4 值——生物动作族）为生物专属 → Error 点名。
        /// 可见不炸——坏卡点名。</summary>
        private static void ValidateEnchantShape(List<CardData> cards)
        {
            foreach (var card in cards)
            {
                if (card?.Supertype != Cardtype.Enchantment) continue;
                int effectCount = card.Effects?.Count ?? 0;
                // 旧卡兼容：光环条目可能直接写在卡面 LinkAuras/箭头（无 Effects 条目）——计作 1 个光环效果。
                bool legacyCardAura = effectCount == 0
                                      && (card.ArrowDirections != HexDirection.None
                                          || (card.LinkAuras != null && card.LinkAuras.Count > 0));
                if (effectCount != 1 && !legacyCardAura)
                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：建筑固定只能有 1 个自动效果或 1 个光环效果（现 {effectCount} 个）——构筑期拦截");
                if (card.Effects == null) continue;
                foreach (var e in card.Effects)
                {
                    if (e == null) continue;
                    int t = e.TriggerTiming;
                    if (t == (int)TriggerTiming.Activate_Active || t == (int)TriggerTiming.Activate_Instant
                        || t == (int)TriggerTiming.Activate_Response)
                    {
                        TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：建筑效果 {e.Id} 为主动"
                                      + "（建筑只挂自动/光环，主动效果已退役）——构筑期拦截");
                        continue;
                    }
                    if (EffectEligibility.IsTapAnchoredTiming((TriggerTiming)t))
                        TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：建筑效果 {e.Id} 时机" +
                                      $"「{(TriggerTiming)t}」为攻/守/耗体/恢复体力族（4 值）——生物动作时机" +
                                      "（建筑不耗体、不宣言攻击，无从触发）——构筑期拦截");
                }
            }
        }

        /// <summary>生物形态校验（2026-12-26 关键词系统改版）：生物**不可挂光环效果**（连接/范围均拒），
        /// 主动效果至多 1 个（不含攻/守系统动作）、自动效果至多 1 个；主动仅允许速度 0（速度&gt;0 为奇迹专属）。
        /// 触发时机不设额外限制（一回合多次也可，每次触发耗体）。可见不炸——坏卡点名。</summary>
        private static void ValidateCreatureShape(List<CardData> cards)
        {
            foreach (var card in cards)
            {
                if (card?.Supertype != Cardtype.Creature) continue;
                bool hasAura = card.ArrowDirections != HexDirection.None
                               || (card.LinkAuras != null && card.LinkAuras.Count > 0);
                int activeCount = 0, autoCount = 0;
                foreach (var e in card.Effects ?? new List<CardEffectData>())
                {
                    if (e == null) continue;
                    int t = e.TriggerTiming;
                    if (EffectEligibility.IsAuraShape(e)) { hasAura = true; continue; }
                    if (t == (int)TriggerTiming.Activate_Active || t == (int)TriggerTiming.Activate_Instant
                        || t == (int)TriggerTiming.Activate_Response)
                    {
                        activeCount++;
                        if (e.BaseSpeed > 0)
                            TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：效果 {e.Id} 为速度"
                                          + $"{e.BaseSpeed} 主动——速度大于 0 的主动效果为奇迹专属（生物只能速度 0）");
                        continue; // 主动档无时机（现付）
                    }
                    autoCount++;
                }
                if (hasAura)
                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：生物不可挂光环效果（连接/范围均不再开放）——构筑期拦截");
                if (activeCount > 1)
                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：生物主动效果至多 1 个（现 {activeCount} 个）——构筑期拦截");
                if (autoCount > 1)
                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：生物自动效果至多 1 个（现 {autoCount} 个）——构筑期拦截");
            }
        }

        // 效果层关键词赋予通道删除（2026-12-03 定案）：扫描卡内效果（Steps/AtomicEffects/
        // 槽级 Branch.Then）与代价 payloads——命中关键词 Grant 行即 Error 点名。
        // 关键词唯一合法口=卡面本体（effectIds 直引 Grant，走 CreateCardData 的 Keywords 装载）
        // 与连接光环 keyword 条目；运行时转换器仍会剔除，本闸用于把直改 JSON/旧档问题暴露在装载期。
        private static void ValidateKeywordGrants(List<CardData> cards)
        {
            foreach (var card in cards)
            {
                if (card?.Effects == null) continue;
                foreach (var eff in card.Effects)
                {
                    if (eff == null) continue;
                    foreach (var entry in EnumerateAtomEntries(eff))
                        WarnKeywordGrantEntry(card, eff, entry);
                    if (eff.Costs == null) continue;
                    foreach (var cost in eff.Costs)
                    {
                        if (cost == null) continue;
                        WarnKeywordGrantEntry(card, eff, cost.payload);
                        if (cost.payloads == null) continue;
                        foreach (var entry in cost.payloads)
                            WarnKeywordGrantEntry(card, eff, entry);
                    }
                }
            }
        }

        /// <summary>关键词属性点预算·构筑期强制校验（2026-12-26 关键词系统改版）：卡面本体印刷的关键词
        /// 按原子表 Tags 的档位扣属性点（KeywordTier 配置表：暂定 1/3/6 点；绿主色扣最大生命、其余扣攻击），
        /// 每条轨道的点数和不得超过印刷属性——超支=Error 点名。旧「每词门槛 + 局内休眠」已退役。
        /// 潜行（指示物 GrantStealth，非关键词轨）的旧门槛另在 CreateCardData 里查；非生物卡不查。</summary>
        private static void ValidateKeywordThresholds(List<CardData> cards)
        {
            foreach (var card in cards)
            {
                if (card?.Supertype != Cardtype.Creature) continue;
                var err = Attribute.KeywordThreshold.BudgetError(card);
                if (err == null) continue;
                TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：{err}"
                              + $"（印刷 攻{card.Power ?? 0}/血{card.Life ?? 0}）——构筑期拦截");
            }
        }

        private static void WarnKeywordGrantEntry(CardData card, CardEffectData eff, AtomicEffectEntry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.refId)) return;
            var row = Attribute.AtomicEffectTable.GetByHashId(entry.refId);
            if (row == null || string.IsNullOrEmpty(row.EnumName)) return;
            if (!Enum.TryParse<AtomicEffectType>(row.EnumName, out var type)) return;
            if (!Attribute.Handlers.GrantKeywordHandlerFactory.TryGetKeywordId(type, out var keywordId)) return;
            TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}：效果层含关键词赋予原子 " +
                          $"{row.EnumName}（{keywordId}）——2026-12-03 定案只允许卡面本体/连接光环；转换期将剔除");
        }

        //（引擎时机归一 NormalizeEngineTiming 已随 2026-11-10 R4「自动三外层时机一致性」硬错删除退役——
        //  外层时机=引擎评估窗口由玩家声明，转换器 ConvertOne 顶部归一兜底不变。）

        /// <summary>
        /// 装载期参数校验（2026-10-31 阶段B 原子表「参数」列配套，可见不炸——坏行点名）：
        /// 参数≠None 的行，实例 str 为空 → Error 指出行名——取代运行时静默空转/计价退回默认档
        ///（GrantMorph/强夺 等 handler 的空转兜底、CostDerivation 的 str 空回落默认计价，
        /// 提前到装载期暴露；P9b 卡组期空槽绑定随之收口为装载错误）。
        /// CardRef 的 str 须在卡库解析到该卡 ID（本批卡 ids ∪ SummonTokenHandler.ResolveTemplate
        /// 注入的卡目录——与 ValidateMountHosts 同一解析器）。
        /// EffectRef（2026-11-06 附加诅咒/祝福载荷效果化）的 str 须在 EffectsLibrary 解析到条目
        /// 且通过载荷资格（EffectEligibility.CursePayloadRejectReason——主动∧极性匹配引擎行）。
        /// 引擎分支收口（2026-11-08 阶段3 立；**2026-11-10 R4 双通道修订**）：settle=Engine 的分支
        /// then/effectId 至少一个、effectId 须过奖励资格（R4 单谓词 BranchRewardRejectReason）→ Error；
        /// 代价门哨兵（CostGate）不得落 Steps → Error。引擎主干行 Param=None，不经行参数段。
        /// </summary>
        private static void ValidateAtomParams(List<CardData> cards)
        {
            var ids = new HashSet<string>();
            foreach (var c in cards)
                if (!string.IsNullOrEmpty(c?.ID)) ids.Add(c.ID);

            foreach (var card in cards)
            {
                if (card?.Effects == null) continue;
                foreach (var eff in card.Effects)
                {
                    if (eff == null) continue;
                    foreach (var atom in EnumerateAtomEntries(eff))
                    {
                        // 引擎分支收口（2026-11-10 用户定案重写；2026-12-26 死亡计数开关已整体清除——仅剩下列现役引擎）：
                        // · 自由分支引擎（倒计时/运势/拼抢/元素充盈/团结）：奖励=**单个原子**，
                        //   禁止 effectId/str 效果引用；原子行须可作奖励。
                        // · 附加诅咒/祝福：原子 Then（≤1）+ 主动·并列效果引用 双通道，至少一个；
                        //   引用须在效果库解析、主动发动、并列形状（无代价/无嵌套/无无域/≤2 原子）、极性匹配。
                        // 命中引擎闸即跳过下方通用段，防同因双报。
                        var branch = atom?.branch;
                        if (branch != null && branch.settle == (int)BranchSettleKind.Engine)
                        {
                            var eng = (BranchEngineKind)branch.engine;
                            var engZh = ComposerCatalog.EngineZhOf(eng);
                            bool hasThen = branch.then != null && branch.then.Count > 0;
                            var engFx = !string.IsNullOrEmpty(branch.effectId) ? branch.effectId : atom.str;
                            var engRow = Attribute.AtomicEffectTable.GetByHashId(atom?.refId); // 引擎主干行（附加诅咒/祝福载荷极性判据）
                            // v19（2026-11-20 绿套补盲 §2.3）引擎门槛 x 必填校验：观测参数块 [0] 须可解析出
                            // 数值门槛——显式 value>1 / engineParam>0 / Then·effectId 锚价推导三者全缺
                            // = x 不可见（与 CardIdentityService.EngineThresholdX 解析链同源），装载期点名。
                            if (atom.value <= 1 && branch.engineParam <= 0
                                && (branch.then == null || branch.then.Count == 0)
                                && string.IsNullOrEmpty(branch.effectId))
                                TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}：{engZh}分支"
                                              + "门槛 x 缺值（value/engineParam/Then·效果引用全缺——观测与计价都推不出 x）"
                                              + "——装载期报错（不拦截）");
                            if (ComposerCatalog.IsAtomOnlyEngine(eng))
                            {
                                // 2026-11-16：团结支持“奖励=效果引用（effectId）”，用于一次触发结算
                                // 多原子组合（战斗衍生物：回合结束全体攻+2 + 全体血+2，引用 D1A00016）。
                                bool unityEffectRef = eng == BranchEngineKind.Unity
                                                      && !string.IsNullOrEmpty(branch.effectId);
                                bool unityMultiAtom = eng == BranchEngineKind.Unity && branch.then != null && branch.then.Count > 1;
                                if (!hasThen && !unityEffectRef)
                                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}：{engZh}分支"
                                                  + "缺少奖励（原子/效果引用至少一个）——装载期报错（不拦截）");
                                else if (branch.then != null && branch.then.Count > 1 && !unityMultiAtom)
                                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}：{engZh}分支"
                                                  + $"携带 {branch.then.Count} 个原子奖励——除团结外只收单个原子——装载期报错（不拦截）");
                                else if (!string.IsNullOrEmpty(atom.str)
                                         || (!string.IsNullOrEmpty(branch.effectId) && eng != BranchEngineKind.Unity))
                                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}：{engZh}分支"
                                                  + "带效果引用（effectId/str）——除团结外只收原子——装载期报错（不拦截）");
                                else if (hasThen)
                                {
                                    var rewardRow = Attribute.AtomicEffectTable.GetByHashId(branch.then[0]?.refId);
                                    if (rewardRow == null)
                                        TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}：{engZh}分支"
                                                      + $"奖励原子 {branch.then[0]?.refId} 不在原子表——装载期报错（不拦截）");
                                    else if (!ComposerCatalog.CanBeRewardRow(rewardRow))
                                        TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}：{engZh}分支"
                                                      + $"奖励原子 {rewardRow.DisplayName} 无奖励资格（引擎行/范围光环/动态费用）——装载期报错（不拦截）");
                                    else
                                    {
                                        // 2026-11-10：引擎门槛 x 还要过引擎自身的机制上限（充盈差值/死亡计数
                                        // 满值=6）——奖励费×时机系数推过上限即条件永远不可达（死档）。
                                        int engineCap = ComposerCatalog.EngineThresholdCap(eng);
                                        if (engineCap > 0)
                                        {
                                            var rewardInst = CardEffectConverter.ConvertAtomForUI(branch.then[0]);
                                            if (rewardInst != null)
                                            {
                                                int x = CostDerivationService.EngineRewardThreshold(
                                                    new List<AtomicEffectInstance> { rewardInst },
                                                    (TriggerTiming)eff.TriggerTiming);
                                                if (x > engineCap)
                                                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}：{engZh}分支"
                                                                  + $"门槛 x={x} 超过引擎自身上限 {engineCap}——条件永远不可达（死档）"
                                                                  + "；请降奖励数值/换更便宜原子或换时机——装载期警告");
                                            }
                                        }
                                    }
                                }
                            }
                            else if (ComposerCatalog.IsCursePayloadEngine(eng))
                            {
                                if (!hasThen && string.IsNullOrEmpty(engFx))
                                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}：{engZh}分支"
                                                  + "缺少载荷（原子 / 主动·并列效果引用至少一个）——装载期报错（不拦截）");
                                if (branch.then != null && branch.then.Count > 1)
                                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}：{engZh}分支"
                                                  + $"载荷原子 {branch.then.Count} 个——只收单个原子（并列组合走效果引用）——装载期报错（不拦截）");
                                if (hasThen)
                                {
                                    var payloadCfg = Attribute.AtomicEffectTable.GetByHashId(branch.then[0]?.refId);
                                    if (payloadCfg == null)
                                        TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}：{engZh}分支"
                                                      + $"载荷原子 {branch.then[0]?.refId} 不在原子表——装载期报错（不拦截）");
                                    else
                                    {
                                        if (!ComposerCatalog.CanBeRewardRow(payloadCfg))
                                            TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}：{engZh}分支"
                                                          + $"载荷原子 {payloadCfg.DisplayName} 无奖励资格——装载期报错（不拦截）");
                                        bool wantPositive = eng == BranchEngineKind.BlessingOnDraw;
                                        bool positive = payloadCfg.Polarity >= 0.5f, negative = payloadCfg.Polarity <= -0.5f;
                                        if ((wantPositive && !positive) || (!wantPositive && !negative))
                                            TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}：{engZh}分支"
                                                          + $"载荷原子 {payloadCfg.DisplayName} 极性不匹配（祝福只收 +1 / 诅咒只收 −1）——装载期报错（不拦截）");
                                    }
                                }
                                if (!string.IsNullOrEmpty(engFx))
                                {
                                    var payloadData = EffectsLibrary.Resolve(engFx);
                                    if (payloadData == null)
                                        TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}：{engZh}分支"
                                                      + $"载荷效果 '{engFx}' 未能在效果库解析到条目 id——装载期报错（不拦截）");
                                    else
                                    {
                                        var curseReason = EffectEligibility.CursePayloadRejectReason(
                                            payloadData, engRow?.Polarity ?? 0f);
                                        var parallelReason = EffectEligibility.BranchRewardRejectReason(payloadData);
                                        var reason = curseReason ?? parallelReason;
                                        if (reason != null)
                                            TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}：{engZh}分支"
                                                          + $"载荷效果 '{engFx}' 不符合资格——{reason}（装载期报错（不拦截））");
                                    }
                                }
                            }
                        }
                        else if (branch != null && branch.settle == (int)BranchSettleKind.Gate
                                 && branch.gateId == ComposerCatalog.CostGateId)
                        {
                            // 代价门哨兵禁落盘（2026-11-10）：「支付代价」门分支是合成器编辑视图合成态
                            //（SynthesizeCostGateView），保存时 OnSave 剥除并回写 header.Costs——
                            // Steps 里出现即为直改 JSON/旧版半存档，装载期点名（运行时不消费该哨兵）。
                            TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}："
                                          + "代价门哨兵分支（CostGate）不得落盘——代价应存于效果 Costs 行"
                                          + "（合成器保存回写；直改 JSON 请把 payloads 写进 header.costs）——装载期报错（不拦截）");
                        }
                        else if (!string.IsNullOrEmpty(atom?.branch?.effectId))
                        {
                            // 分支奖励效果引用（2026-11-07 分支奖励效果化）：悬空/资格不符装载期点名
                            //（资格单源 EffectEligibility.BranchRewardRejectReason——与合成器保存闸同口径；
                            // 不依赖表行参数位，故置于行参数 continue 之前——普通原子主干（Param=None）
                            // 挂 Gate 载荷同样必查；Engine settle 分支走上方引擎闸，不入本段）
                            var rewardData = EffectsLibrary.Resolve(atom.branch.effectId);
                            if (rewardData == null)
                                TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}："
                                              + $"分支奖励效果 '{atom.branch.effectId}' 未能在效果库解析到条目 id——装载期报错（不拦截）");
                            else
                            {
                                var reason = EffectEligibility.BranchRewardRejectReason(rewardData);
                                if (reason != null)
                                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}："
                                                  + $"分支奖励效果 '{atom.branch.effectId}' 不符合奖励资格——{reason}（装载期报错（不拦截））");
                            }
                        }

                        var row = Attribute.AtomicEffectTable.GetByHashId(atom?.refId);
                        if (row == null || row.Param == Attribute.AtomicParamKind.None) continue;
                        //（2026-11-08 阶段3：引擎主干行 branch.then 旧手写兼容放行已删——then 非空
                        //  一律上方引擎闸 Error；带 str 的引擎主干照走下方 EffectRef 载荷校验。）
                        // 引擎主干行 effectId 直落主通道（str 空、载荷在 branch.effectId——阶段2迁移后
                        // 主形态）：参数已由上方引擎闸统一校验，行参数段不再按 str 空误伤。
                        if (ComposerCatalog.IsEngineTrunkRow(row)
                            && string.IsNullOrEmpty(atom.str)
                            && !string.IsNullOrEmpty(atom?.branch?.effectId))
                            continue;
                        if (string.IsNullOrEmpty(atom.str))
                        {
                            // 2026-11-15 训练池矩阵 P0-D4/P2：检索预置名置空（宣言断链防白付）、
                            // 强夺/窃取对账样板无预置——同引擎载荷夹具先例，教学/训练/对账夹具卡
                            // 降级 Info（结算期宣言反问兜底 + AI 闸拦白付）；玩家池仍 Error 拦截。
                            bool paramFixture = card.Tags != null
                                                && (card.Tags.Contains("教学") || card.Tags.Contains("训练池")
                                                    || card.Tags.Contains("对账样板"));
                            string msg = $"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}："
                                         + $"原子行「{row.DisplayName}」声明参数（{row.Param}）但实例字符串参数为空";
                            if (paramFixture) TideLog.Info(msg + "——夹具无预置（结算期宣言反问/AI 闸拦白付）");
                            else TideLog.Error(msg + "——装载期报错（不拦截）（不再静默空转/退回默认档）");
                            continue;
                        }
                        if (row.Param == Attribute.AtomicParamKind.CardRef
                            && !ids.Contains(atom.str)
                            && Attribute.Handlers.SummonTokenHandler.ResolveTemplate?.Invoke(atom.str) == null)
                            TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}："
                                          + $"原子行「{row.DisplayName}」的引用卡 '{atom.str}' 未能在卡库解析到该卡 ID"
                                          + "——装载期报错（不拦截）");
                        else if (row.Param == Attribute.AtomicParamKind.EffectRef)
                        {
                            var payloadData = EffectsLibrary.Resolve(atom.str);
                            if (payloadData == null)
                                TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}："
                                              + $"原子行「{row.DisplayName}」的载荷效果 '{atom.str}' 未能在效果库解析到条目 id"
                                              + "——装载期报错（不拦截）");
                            else
                            {
                                var reason = EffectEligibility.CursePayloadRejectReason(payloadData, row.Polarity)
                                             ?? EffectEligibility.BranchRewardRejectReason(payloadData);
                                if (reason != null)
                                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}："
                                                  + $"原子行「{row.DisplayName}」的载荷效果 '{atom.str}' 不符合附加诅咒/祝福"
                                                  + $"载荷资格——{reason}（装载期报错（不拦截））");
                            }
                        }
                    }
                }
            }
        }

        /// <summary>数值上界校验（步6 §4.3，2026-11-08 地基计划 G1；同日收口修复=拒绝落实为整卡剔除）：
        /// valueMax 声明档两查——
        /// ① valueMax &lt; value（名义锚）→ Error 点名 + **整卡剔除**（返回剔除集，与 G4 展开后校验
        ///   同权——违规整卡不可用，不静默降级；该原子不再做分布告警）；
        /// ② valueMax 超同类分布阈值 → Warn-only（不入剔除集；阈值 v1 硬编码，P2 再做统计口径）。
        /// valueMax=0=未声明（按值省略）不查；value 本身不动——定价仍按 Value 名义值。</summary>
        private static HashSet<string> ValidateValueBounds(List<CardData> cards)
        {
            var broken = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (var card in cards)
            {
                if (card?.Effects == null) continue;
                foreach (var eff in card.Effects)
                {
                    if (eff == null) continue;
                    foreach (var atom in EnumerateAtomEntries(eff))
                    {
                        if (atom == null || atom.valueMax <= 0) continue;
                        var row = Attribute.AtomicEffectTable.GetByHashId(atom.refId);
                        string atomZh = row != null ? $"「{row.DisplayName}」" : atom.refId;
                        if (atom.valueMax < atom.value)
                        {
                            TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id} 原子{atomZh}："
                                          + $"valueMax={atom.valueMax} 低于名义值 value={atom.value}"
                                          + "——静态上界声明矛盾，装载期拒绝（整卡剔除，与 G4 同权）");
                            broken.Add(card.ID);
                            continue;
                        }
                        int ceiling = ValueExprCeilingOf(atom.valueExpr);
                        if (ceiling > 0 && atom.valueMax > ceiling)
                            TideLog.Warn($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id} 原子{atomZh}："
                                         + $"ValueMax={atom.valueMax} 超出同类分布（{atom.valueExpr} 可达上限 {ceiling}）"
                                         + "——仅告警，不拦截。若确为设计意图请标注");
                    }
                }
            }
            return broken;
        }

        /// <summary>valueExpr 白名单叶子的可达上界（v1 硬编码；P2 换统计口径）。参照域现状恒为
        /// 己方战场:生物——攻/命参照级上限 9（虚空巨像 9/9 夹具同口径）；ref.cost 无 v1 消费者
        /// 暂同档。空/非白名单表达式=不设分布告警档（0）。</summary>
        private static int ValueExprCeilingOf(string expr)
        {
            switch (expr)
            {
                case "ref.power": return 9;
                case "ref.life": return 9;
                case "ref.cost": return 9;
                default: return 0;
            }
        }


        /// <summary>域段集（G4 域一致用）：复合域串按 ';' 切段去空白；空域 → null（不设闸）。</summary>
        private static HashSet<string> SegmentsOf(string domain)
        {
            if (string.IsNullOrEmpty(domain)) return null;
            var set = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (var s in domain.Split(';'))
            {
                var t = s.Trim();
                if (t.Length > 0) set.Add(t);
            }
            return set;
        }

        /// <summary>展开后校验（G4 2026-11-08 · 地基计划 §7 六条，落点=卡装载）——效果步引用词条
        ///（@ 前缀）时逐条把关，错误点名到 卡/效果/步/原子/约束：
        /// ① 位预算：展开后主干原子数 ≤2（直接原子+Σ词条 body；**仅对引用词条的效果生效**——纯直摆存量不扰）；
        /// ② 域一致：子原子行域 ⊆ 词条声明域（slot.domain 段集）；
        /// ③ 深度：body 引用词条 → 装包层拦（G3 ⑦）+词条表可用闸（表侧 '@' body 定义不入表）——
        ///    本口对表外定义按 ⑤ 断链口径收口；
        /// ④ 参数：Value 参在 [min,max]（声明范围才查）；必填 Str 参（无缺省）须有 usage.str 绑定；
        /// ⑤ 断链：词条定义缺失/不可用 → **整卡不可用**（返回剔除集——绝不静默装弱卡）；
        /// ⑥ 反模式：词条只允许出现在**效果顶层主干步**——代价行（costs.payload(s)）/分支奖励
        /// （branch.then）/词条步自带 branch/光环条目 effectRef 中的 @ 引用一律拒绝。
        /// 返回不可用卡 id 集（调用侧整卡剔除；六条同权——违规即整卡不可用，不静默降级）。</summary>
        private static HashSet<string> ValidateCompositeAtoms(List<CardData> cards)
        {
            var broken = new HashSet<string>(System.StringComparer.Ordinal);
            void Reject(CardData card, string what)
            {
                TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：{what}——装载期拒绝（G4 展开后校验）");
                broken.Add(card.ID);
            }

            foreach (var card in cards)
            {
                if (card?.Effects == null) continue;
                foreach (var eff in card.Effects)
                {
                    if (eff == null || string.IsNullOrEmpty(eff.Id)
                        || eff.Id.StartsWith("EFF_", StringComparison.Ordinal)) continue; // 内嵌遗留无库行
                    var dto = EffectsLibrary.Get(eff.Id);
                    if (dto?.steps == null) continue;

                    bool budgetOn = false;
                    int trunk = 0;
                    for (int i = 0; i < dto.steps.Count; i++)
                    {
                        var step = dto.steps[i];
                        if (step == null) continue;
                        if (step.kind == 0 && !string.IsNullOrEmpty(step.atom?.refId)
                            && step.atom.refId.StartsWith("@", StringComparison.Ordinal)) budgetOn = true;
                        if (step.kind != 0)
                        {
                            // 模式/条件嵌套位=非主干——@ 引用即反模式（词条只上顶层主干）
                            if (HasNestedComposite(step))
                                Reject(card, $"效果 {eff.Id} 步{i} 嵌套位（条件/抉择）引用词条（词条只允许顶层主干步）[G4-反模式]");
                            continue;
                        }
                        var atom = step.atom;
                        if (atom == null || string.IsNullOrEmpty(atom.refId)) continue;
                        var def = CompositeAtomTable.Get(atom.refId);
                        if (atom.refId.StartsWith("@", StringComparison.Ordinal) && def == null)
                        {
                            Reject(card, $"效果 {eff.Id} 步{i} 词条定义缺失或不可用: {atom.refId}（表外定义——整卡不可用）[G4-断链]");
                            continue;
                        }
                        if (def == null)
                        {
                            trunk++; // 直摆内置原子计 1 槽
                            if (atom.branch?.then != null)
                                foreach (var t in atom.branch.then)
                                    if (!string.IsNullOrEmpty(t?.refId) && t.refId.StartsWith("@", StringComparison.Ordinal))
                                        Reject(card, $"效果 {eff.Id} 步{i} 分支奖励引用词条 {t.refId}（词条只允许顶层主干步）[G4-反模式]");
                            continue;
                        }
                        // —— 词条步六查 ——
                        // branch 幻影感知：TideJson 反序列化物化 settle=0 幽灵分支（EffectSlim 同坑）——
                        // 只有非幻影 branch 才算「词条步携带分支载荷」。
                        if (atom.branch != null && !BranchEntryRules.IsPhantom(atom.branch))
                            Reject(card, $"效果 {eff.Id} 步{i} 词条步 {atom.refId} 携带 branch 载荷（分支与词条不组合）[G4-反模式]");
                        var slotSegs = SegmentsOf(def.slot?.domain);
                        for (int j = 0; j < (def.body?.Count ?? 0); j++)
                        {
                            var b = def.body[j];
                            if (b == null || string.IsNullOrEmpty(b.refId)) continue;
                            if (b.refId.StartsWith("@", StringComparison.Ordinal))
                            {
                                Reject(card, $"效果 {eff.Id} 步{i} 词条 {def.id} body[{j}] 引用词条 {b.refId}——深度恒 1 [G4-深度]");
                                continue;
                            }
                            var row = Attribute.AtomicEffectTable.GetByHashId(b.refId);
                            if (row == null)
                            {
                                Reject(card, $"效果 {eff.Id} 步{i} 词条 {def.id} body[{j}] 原子行缺表: {b.refId}——整卡不可用 [G4-断链]");
                                continue;
                            }
                            var rowSegs = SegmentsOf(row.Domain);
                            if (slotSegs != null && slotSegs.Count > 0 && rowSegs != null && !slotSegs.IsSupersetOf(rowSegs))
                                Reject(card, $"效果 {eff.Id} 步{i} 词条 {def.id} body[{j}]（{b.refId}）行域"
                                             + $"「{row.Domain}」⊄ 声明域「{def.slot?.domain}」[G4-域一致]");
                        }
                        foreach (var p in def.@params ?? new List<CompositeAtomParam>())
                        {
                            if (p == null || string.IsNullOrEmpty(p.key)) continue;
                            if (p.type == "Str")
                            {
                                if (string.IsNullOrEmpty(atom.str) && string.IsNullOrEmpty(p.defaultStr))
                                    Reject(card, $"效果 {eff.Id} 步{i} 词条 {def.id} 必填 Str 参 {{{p.key}}} 缺绑定（usage.str 与缺省均空）[G4-参数]");
                            }
                            else if (p.min > 1 || p.max > 0)
                            {
                                if (atom.value < p.min || (p.max > 0 && atom.value > p.max))
                                    Reject(card, $"效果 {eff.Id} 步{i} 词条 {def.id} 参数 {{{p.key}}}={atom.value} 超声明范围 [{p.min},{p.max}] [G4-参数]");
                            }
                        }
                        trunk += def.body?.Count ?? 0;
                    }
                    if (budgetOn && trunk > 2)
                        Reject(card, $"效果 {eff.Id} 展开后主干原子数 {trunk} > 2（直接+Σ词条 body——位预算守恒）[G4-位预算]");
                }
            }

            // ⑥ 反模式余两位：代价行与光环条目（效果 dto 原文层——展开/转换均不触碰这些位）
            foreach (var card in cards)
            {
                if (card?.Effects == null) continue;
                foreach (var eff in card.Effects)
                {
                    if (eff == null || string.IsNullOrEmpty(eff.Id)
                        || eff.Id.StartsWith("EFF_", StringComparison.Ordinal)) continue;
                    var dto = EffectsLibrary.Get(eff.Id);
                    if (dto == null) continue;
                    if (dto.costs != null)
                        foreach (var c in dto.costs)
                        {
                            if (c == null) continue;
                            if (!string.IsNullOrEmpty(c.payload?.refId) && c.payload.refId.StartsWith("@", StringComparison.Ordinal))
                                Reject(card, $"效果 {eff.Id} 代价行 payload 引用词条 {c.payload.refId}（词条不可作代价）[G4-反模式]");
                            foreach (var pl in c.payloads ?? new List<AtomicEffectEntry>())
                                if (!string.IsNullOrEmpty(pl?.refId) && pl.refId.StartsWith("@", StringComparison.Ordinal))
                                    Reject(card, $"效果 {eff.Id} 代价行 payloads 引用词条 {pl.refId}（词条不可作代价）[G4-反模式]");
                        }
                    if (dto.linkAuras != null)
                        foreach (var aura in dto.linkAuras)
                            if (!string.IsNullOrEmpty(aura?.effectRef) && aura.effectRef.StartsWith("@", StringComparison.Ordinal))
                                Reject(card, $"效果 {eff.Id} 光环条目 effectRef 引用词条 {aura.effectRef}（词条不可作光环载荷）[G4-反模式]");
                }
            }
            return broken;
        }

        /// <summary>StepRef 嵌套位（条件 then/els·抉择 steps）是否含 @ 引用（G4 反模式扫描）。</summary>
        private static bool HasNestedComposite(StepRef step)
        {
            bool Scan(List<AtomicEffectEntry> entries)
            {
                foreach (var e in entries ?? new List<AtomicEffectEntry>())
                    if (!string.IsNullOrEmpty(e?.refId) && e.refId.StartsWith("@", StringComparison.Ordinal)) return true;
                return false;
            }
            if (Scan(step.then) || Scan(step.els)) return true;
            foreach (var c in step.choices ?? new List<ChoiceRef>())
                foreach (var s in c?.steps ?? new List<StepRef>())
                    if (s != null && (Scan(s.then) || Scan(s.els)
                        || (!string.IsNullOrEmpty(s.atom?.refId) && s.atom.refId.StartsWith("@", StringComparison.Ordinal)))) return true;
            return false;
        }

        /// <summary>
        /// 构筑期装载宿主校验（2026-09-11 MountKinds 定案配套的硬约束，可见不炸——坏卡点名）：
        /// - 回响（MountKinds=1,5,6）：2026-09-13 定案生物和奇迹通用——宿主类型不限制；
        /// - 召唤衍生物：字符串参数（条目 ID）必须指向一张真实**生物/建筑**卡（非空、非自指、可解析且类型合法）。
        /// 后续 MountKinds 全面收紧时，通用装载位校验在此扩展。
        ///（微缩/放大宿主属性拦截已随两原子删除退役，2026-10-10。）
        /// </summary>
        private static void ValidateMountHosts(List<CardData> cards)
        {
            foreach (var card in cards)
            {
                if (card?.Effects == null) continue;
                foreach (var eff in card.Effects)
                {
                    foreach (var atom in EnumerateAtomEntries(eff))
                    {
                        var atomType = TypeOf(atom);
                        if (atom == null || atomType == null) continue;
                        // 守护（2026-10-07 仅可转换）：收为仅连接光环节点，不再作登场 Grant 原子
                        // ——宿主属性校验随之退役；建筑守护走耐久、生物守护走生命（伤害改写天然分叉）。
                        // 引用卡ID 校验（2026-10-13 定案；P9b 2026-10-29 空槽口径）：召唤衍生物
                        // （须生物）与变形赋予（须生物或建筑）共用 SummonTokenHandler.ResolveTemplate
                        // 解析器。空 str = 卡组期绑定槽（P9b——效果留空槽，卡组绑定，运行时按卡实例
                        // 解析），不再是装载错误；非空 str = 固定绑定（旧数据/教程），照旧校验自指/类型。
                        if (atomType == AtomicEffectType.SummonToken || atomType == AtomicEffectType.GrantMorph)
                        {
                            bool isMorphRef = atomType == AtomicEffectType.GrantMorph;
                            string kindZh = isMorphRef ? "变形赋予" : "召唤衍生物";
                            if (string.IsNullOrEmpty(atom.str))
                            {
                                // 卡组期绑定槽：无装载校验（绑定完整性在卡组保存口/联机握手拦截）
                            }
                            else if (atom.str == card.ID)
                            {
                                TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})："
                                             + $"{kindZh}自指（引用卡=宿主本身）——构筑期拦截");
                            }
                            else
                            {
                                var resolver = Attribute.Handlers.SummonTokenHandler.ResolveTemplate;
                                var template = resolver?.Invoke(atom.str);
                                // 2026-09-13 修复：resolver 返回裸 CardData（不实现 IHasSupertype），
                                // is 判定恒 false 会把正常模板误报为非生物——改属性直判（同 SummonTokenHandler）。
                                // 2026-11-18 用户定案：召唤模板放宽到生物/建筑（2026-12-03 场地概念移除后不再有场地卡）。
                                var tplSuper = template is IHasSupertype ht ? ht.Supertype : template?.Supertype;
                                if (template != null && tplSuper != Cardtype.Creature
                                         && tplSuper != Cardtype.Enchantment)
                                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})："
                                                 + $"引用卡 {atom.str} 不是生物/建筑卡——构筑期拦截");
                            }
                        }
                    }
                }
                // 自带关键词回响（printed）：2026-09-13 生物和奇迹通用——不再限制宿主类型

                // 2026-12-26 关键词系统改版：生物不可挂光环效果（连接/范围都拒）——ValidateCreatureShape 点名；
                // 建筑仍可挂自动或光环（固定 1 个，见 ValidateEnchantShape）。

                // 奇迹不驻场：连接光环/范围光环都不允许（2026-12-03：奇迹的唯一特殊=速度>0 主动）。
                if (card.Supertype == Cardtype.Spell
                    && (card.ArrowDirections != HexDirection.None
                        || (card.LinkAuras != null && card.LinkAuras.Count > 0)))
                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：奇迹不得挂光环"
                                  + "（光环只能挂建筑）——构筑期拦截");

                // 连接光环须有箭头（2026-09-13 坚韧光环定案：搭载连接光环必须声明箭头——
                // 无箭头光环永远无受益者，属数据错误；箭头数=光环受益面与计价乘数）。
                // 2026-12-26：生物已禁光环；本闸实际覆盖建筑；范围光环条目（scope>0）不需要箭头。
                if (card.Supertype != Cardtype.Spell
                    && card.LinkAuras != null && card.LinkAuras.Any(a => a != null && a.scope <= 0)
                    && card.ArrowDirections == HexDirection.None)
                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：声明了连接光环但未配箭头（arrows 为空）——构筑期拦截（生物/建筑同规）");

                // 光环关键词条目须可挂（2026-10-07 晚终版：关键词默认可−位 7 黑名单拉黑）：
                // 名单在表（现值：守护/再生/绝缘体）——与光环 live-query 持续语义冲突
                //（守护=固定护角色与光环 live-query 持续语义冲突；法术护盾 2026-10-09 指示物化退出关键词族，目录不收）
                if (card.LinkAuras != null)
                {
                    foreach (var aura in card.LinkAuras)
                    {
                        if (aura == null || string.IsNullOrEmpty(aura.keyword)) continue;
                        if (!ComposerCatalog.IsAuraMountableKeyword(aura.keyword))
                            TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：光环关键词「{aura.keyword}」"
                                         + "不可作光环（原子表 Grant 行标「不可作为连接光环」位 7 黑名单——"
                                         + "与光环 live-query 持续语义冲突）——构筑期拦截");
                    }
                    // 光环效果引用条目（2026-11-05 效果光环）：聚合后单点拦截=卡面直书+效果携带全覆盖
                    //（卡面直书悬空/资格不符已在装载口 Warn+剔除，此处兜效果层夹带——直改 Effects.json 等）；
                    // 资格口径 AuraGrantRejectReason 单源
                    foreach (var aura in card.LinkAuras)
                    {
                        if (aura == null || string.IsNullOrEmpty(aura.effectRef)) continue;
                        var eff = EffectsLibrary.Resolve(aura.effectRef);
                        var reject = eff == null
                            ? "引用不在效果库（悬空）"
                            : EffectEligibility.AuraGrantRejectReason(eff);
                        if (reject != null)
                            TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：光环效果引用「{aura.effectRef}」"
                                         + $"{reject}——构筑期拦截");
                    }
                }
            }
        }

        /// <summary>是否瞬间奇迹：奇迹超类 + 任一效果 Activate_Instant（瞬间奇迹底盘盈余同判据）。</summary>
        private static bool IsInstantSpell(CardData card)
            => card is IHasSupertype ht && ht.Supertype == Cardtype.Spell
               && card.Effects != null
               && card.Effects.Any(f => f.TriggerTiming == (int)TriggerTiming.Activate_Instant);

        /// <summary>原子引用 → 枚举（2026-09-14 彻底引用化：经表行解析；行缺失/枚举错名→null）。</summary>
        private static AtomicEffectType? TypeOf(AtomicEffectEntry a)
        {
            var row = Attribute.AtomicEffectTable.GetByHashId(a?.refId);
            return row != null && System.Enum.TryParse<AtomicEffectType>(row.EnumName, out var t)
                ? t : (AtomicEffectType?)null;
        }

        /// <summary>枚举效果内全部原子条目（Steps 含抉择/分支嵌套 + 扁平 AtomicEffects 兜底）。
        /// 2026-10-31 阶段C 起公开：卡牌合成保存闸（CardComposerScreen CardRef 拦截）与
        /// 装载校验共用同一嵌套枚举，避免两处口径漂移。</summary>
        public static IEnumerable<AtomicEffectEntry> EnumerateAtomEntries(CardEffectData eff)
        {
            if (eff.Steps != null)
            {
                foreach (var s in eff.Steps)
                    foreach (var a in EnumerateStepAtomEntries(s))
                        yield return a;
            }
            else if (eff.AtomicEffects != null)
            {
                foreach (var a in eff.AtomicEffects)
                    if (!string.IsNullOrEmpty(a?.refId)) yield return a;
            }
        }

        private static IEnumerable<AtomicEffectEntry> EnumerateStepAtomEntries(EffectStepData step)
        {
            if (step == null) yield break;
            if (!string.IsNullOrEmpty(step.atomic?.refId)) yield return step.atomic;
            // 槽级分支 Then 奖励（2026-10-09 全局唯一规则配套）：作者形态的奖励挂在 atomic.branch.then
            //——装载校验（宿主/查重）与 thenSteps 展开形态一并枚举
            if (step.atomic?.branch?.then != null)
                foreach (var r in step.atomic.branch.then)
                    if (!string.IsNullOrEmpty(r?.refId)) yield return r;
            if (step.choices != null)
                foreach (var c in step.choices)
                    if (c?.steps != null)
                        foreach (var s in c.steps)
                            foreach (var a in EnumerateStepAtomEntries(s))
                                yield return a;
            if (step.thenSteps != null)
                foreach (var a in step.thenSteps)
                    if (!string.IsNullOrEmpty(a?.refId)) yield return a;
            if (step.elseSteps != null)
                foreach (var a in step.elseSteps)
                    if (!string.IsNullOrEmpty(a?.refId)) yield return a;
        }

        /// <summary>
        /// 构筑期目标域校验（2026-09-10 目标域模型）：每效果的主序列原子域交集为空 → LogError
        /// （可见不炸——坏卡点名，装载不中断）。
        /// 同场校验组合上限：主序列原子 ≤ 2（2026-09-10 攻/守效果化定案——
        /// 三种合法组合形式：抉择 / 条件奖励(门) / 并列；超限告警不拦截）。
        /// 单范围域宽校验（2026-09-16 六值定案）：模式 0/1/2 要求组合域单一区域形状——
        /// 一个 {target} 只能从一个范围选择，多范围域须用 3/4/5。
        /// </summary>
        private static void ValidateComboDomains(List<CardData> cards)
        {
            foreach (var card in cards)
            {
                if (card?.Effects == null) continue;
                // 唯一分支限量（2026-11-29 定案）：一张卡最多 1 个「唯一」分支——卡组侧再按卡限量
                //（每卡组只能有一张卡带一个此分支）。此处只报错不整卡拒绝：旧档热更内容仍可载入对局，
                // 构筑侧（合成器保存闸/卡组校验）会拦。
                int uniqueBranches = ComposerCatalog.CountUniqueGateBranches(card);
                if (uniqueBranches > 1)
                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：挂了 {uniqueBranches} 个「唯一」分支"
                                  + "——一张卡最多 1 个（每卡组只允许一张卡带一个此分支的效果）");
                // 专一卡级兜底（2026-11-30 定案，同上「只报错不整卡拒绝」口径）：一张卡最多 1 个
                // 「专一」分支。旧「专一与其他分支不得混挂」报错已于 2026-12-13 随专一门改口径删除——
                // 卡可以这样写，只是这种卡所在的卡组恒不纯，对局里它的专一无效（BranchConditionEvaluator）。
                // 卡组级纯度（一种卡/他卡禁分支）不在此查。
                var devotionScan = ComposerCatalog.ScanDevotion(card);
                if (devotionScan.DevotionBranches > 1)
                    TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName})：挂了 {devotionScan.DevotionBranches} 个「专一」分支"
                                  + "——一张卡最多 1 个");
                foreach (var eff in card.Effects)
                {
                    if (eff == null) continue;
                    var def = CardEffectConverter.ConvertOne(eff, card.ID);
                    if (def == null) continue;

                    // 分支结构硬闸（2026-11-18）：一条效果自由/有限分支只能挂一个，且不能嵌套——
                    // 费用推导已报 Error；装载期同步拒绝整卡，防止坏数据进对局。
                    var branchHits = CardCore.CostDerivationService.BranchStructureViolations(def);
                    if (branchHits.Count > 0)
                    {
                        TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}："
                                      + string.Join("；", branchHits));
                        continue;
                    }

                    // 限重复规则（2026-10-09 全局唯一定案 → 2026-10-19 放开修订）：仅引擎主干/仪典行
                    //（ComposerCatalog.DuplicateRestricted——引擎状态按卡单台账/仪典运行时同名一槽）
                    // 同一原子在一个组合效果中只出现一次——主序列/抉择/Then 奖励均计入（合成期已拦，此处构筑期兜底）；
                    // 其余行放开可重复（逐原子独立解析/计价）
                    var seenRefIds = new HashSet<string>();
                    var dupRefIds = new HashSet<string>();
                    foreach (var a in EnumerateAtomEntries(eff))
                    {
                        if (string.IsNullOrEmpty(a?.refId) || seenRefIds.Add(a.refId)) continue;
                        if (ComposerCatalog.DuplicateRestricted(AtomicEffectTable.GetByHashId(a.refId)))
                            dupRefIds.Add(a.refId);
                    }
                    if (dupRefIds.Count > 0)
                        TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {def.Id}：重复效果 "
                                       + $"[{string.Join(",", dupRefIds)}]——引擎主干/仪典：一个组合效果中同一效果只能出现一次（并列与奖励均计入）");

                    // 场地区域装载告警已随 2026-12-03 场地概念移除（不再有场地词元）。

                    // 组合上限（2026-10-05 两槽定案）：主序列（Steps 优先，扁平兜底）主干原子计数 ≤ 2——
                    // 并列缩为两槽（Then 奖励/光环条目不计入），超限=构筑期拦截
                    var mainAtoms = def.Steps != null && def.Steps.Count > 0
                        ? CardEffectConverter.EnumerateMainSequenceAtoms(def.Steps, 0).ToList()
                        : def.Effects?.ToList() ?? new List<AtomicEffectInstance>();
                    int atomCount = mainAtoms.Count(a => a != null);
                    if (atomCount > 2)
                        TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {def.Id}："
                                       + $"主序列主干原子 {atomCount} 个超两槽上限 2（2026-10-05 并列定案；Then 奖励不计入）");
                    // 独立原子独占校验已删（2026-11-29 用户定案）：召唤衍生物=普通无域原子——
                    // 可组合/可作效果引用/可作奖励；无目标参数，故不可作代价。

                    // 效果级作用范围交集校验已删（2026-11-02「取消并列效果收缩作用域」定案——
                    // 2026-10-04 相同目标定案的收窄闸）：并列原子结算期各按自身域独立解析
                    //（PerAtomTargets——header 声明的共享单选旧数据仍走共享口径，但不再被
                    // 「作用范围须落在原子域交集内」拦截收窄）。合成器新数据 header 恒空，本闸原已不触。

                    // 单范围域宽校验（2026-09-16 六值定案核心）：一个 {target} 只能从一个范围选择——
                    // 模式 0/1/2（Single/Multiple/Whole）要求组合域恰为单一区域形状，违反=数据错误
                    //（converter 已覆写的强制 WholeUnion 不受影响；域空=无目标效果不在此列）。
                    // 逐原子目标制（2026-10-09）：组合域=并集仅作展示/预检，宽度不限——不在此校验。
                    // 2026-12-01 死路注记：卡表 def 全部经 ConvertOne→PrecomputeDomains 置
                    // PerAtomTargets=true，本分支对装载路径不可达——保留作未来共享单选口径的防御闸。
                    if (!def.PerAtomTargets && SelectionModeRules.IsSingleScope(def.SelectionMode))
                    {
                        // 域宽=SelectorShapeCount 区域形状计数（2026-11-30 2.5c 起=轴 selector 的
                        //（区域×侧别×类别）去重计数——docs/目标域契约.md §9 轴助手单源；
                        // 原「区级 kind 数/计划 §5.1」口径注释随 kinds 退场作废）。
                        var domCount = EffectDomainResolver.SelectorShapeCount(EffectDomainResolver.UnionAxisOf(def));
                        if (domCount > 1)
                        {
                            TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {def.Id}："
                                         + $"声明单范围模式 {def.SelectionMode}（共 {domCount} 个范围）——"
                                         + "一个 {{target}} 只能从一个范围选择，应改用多范围模式 3/4/5");
                        }
                    }

                    // 数量-模式矛盾（轻告警，按原始声明判——converter 兜底回填不触发）：
                    // 选一档显式声明非 1 的数量 / 全取档显式声明正数量，均属声明噪声。
                    if (!def.RandomTarget)
                    {
                        if (SelectionModeRules.IsPickOne(def.SelectionMode)
                            && eff.TargetCount != -2 && eff.TargetCount != 1)
                            TideLog.Warn($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {def.Id}："
                                           + $"选一档（{def.SelectionMode}）显式声明 TargetCount={eff.TargetCount}——数量以模式为准（1），多余声明被忽略");
                        if (SelectionModeRules.IsTakeAll(def.SelectionMode) && eff.TargetCount > 0)
                            TideLog.Warn($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {def.Id}："
                                           + $"全取档（{def.SelectionMode}）显式声明 TargetCount={eff.TargetCount}——全取不按数量，多余声明被忽略");
                    }

                    // 逐原子目标制（2026-10-09）：无 header 声明=各原子按自身域独立解析，交集断链退役——
                    // 改为单条效果作用域上限兜底：主序列原子极性过滤域**并集 ≤4 个不同区域形状**
                    //（合成器加入门的装载期兜底；无域原子不计数）。
                    if (def.PerAtomTargets)
                    {
                        // 并集宽度=逐原子轴 selector 的区域形状并集计数（2026-11-30 2.5b 起；
                        // 2.5c SelectorShapeCount=（区域×侧别×类别）形状计数——docs/目标域契约.md §9
                        // 轴助手单源；旧 TargetKinds/KindsOfAxis/「计划 §5.1」口径注释随 kinds 退场作废）
                        var unionShapes = new System.Collections.Generic.HashSet<string>();
                        foreach (var atom in mainAtoms)
                        {
                            if (atom == null || atom.Axis == null) continue;
                            foreach (var sel in atom.Axis.Selectors)
                            {
                                if (sel == null) continue;
                                if (sel.Region == TargetRegion.Self) { unionShapes.Add("self"); continue; }
                                var zn = TargetRegionRules.ZoneOf(sel.Region).ToString();
                                var sd = TargetRegionRules.SideOf(sel.Region).ToString();
                                if (TargetRegionRules.IsCharacter(sel.Region)) { unionShapes.Add("role-" + sd); continue; }
                                unionShapes.Add(zn + "-" + sd + "-bio");
                                if ((sel.Categories & TargetCategory.Enchantment) != 0)
                                    unionShapes.Add(zn + "-" + sd + "-ench");
                            }
                        }
                        if (unionShapes.Count > 4)
                            TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {def.Id}："
                                           + $"主序列原子作用域并集 {unionShapes.Count} 个超上限 4"
                                           + $"（{unionShapes.Count} 个作用形状）——逐原子目标制单条效果限 4 个作用范围");
                        continue;
                    }

                    // 共享口径（header 声明）域非空恒过；域空=全无目标原子（无断链可断——
                    // 旧「带域原子交集空=断链」拦截已随逐原子目标制退役：域不交的组合现按各原子自解析，合法）。
                    //（2026-11-30 2.5a：判空增原子轴并集——TargetDomain 读取退役）
                    if (!EffectDomainResolver.IsEmpty(EffectDomainResolver.UnionAxisOf(def))) continue;
                }
            }
        }

        /// <summary>
        /// 两个随机（2026-09-13 定案；2026-09-16 RandomTarget 移出枚举为正交标志）构筑校验：
        /// ① 数值随机幅度 ∉ [0,1] 告警（converter 会夹取，此处纯诊断）；
        /// ② RandomTarget 且动态数量(-1) 告警（随机需固定个数，动态数量配随机退化为全取）。
        /// </summary>
        private static void ValidateRandomParams(List<CardData> cards)
        {
            foreach (var card in cards)
            {
                if (card?.Effects == null) continue;
                foreach (var eff in card.Effects)
                {
                    if (eff == null) continue;

                    if (eff.RandomTarget != 0 && eff.TargetCount == -1)
                        TideLog.Warn($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id}："
                                       + "目标随机与任意数量(-1)互斥——随机抽取需固定个数，动态数量将退化为全取");

                    // 动态数量装载诊断（2026-11-14；转换器已归一，此处为直改 JSON 点名）：
                    // 仅主动效果、非召唤、随机/结算期选择互斥。
                    bool activatedEff = eff.TriggerTiming == (int)TriggerTiming.Activate_Active
                                        || eff.TriggerTiming == (int)TriggerTiming.Activate_Instant
                                        || eff.TriggerTiming == (int)TriggerTiming.Activate_Response;
                    void CheckDynamic(AtomicEffectEntry atom, string where)
                    {
                        if (atom == null || atom.count != AtomicEffectInstance.DynamicTargetCount) return;
                        if (!activatedEff)
                            TideLog.Warn($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id} 原子 {atom.refId}({where})："
                                           + "动态数量仅主动效果可用（触发式费用已入卡价）——装载会收为 1");
                        var drow = AtomicEffectTable.GetByHashId(atom.refId);
                        if (drow?.EnumName == nameof(AtomicEffectType.SummonToken))
                            TideLog.Warn($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id} 原子 {atom.refId}({where})："
                                           + "召唤数量由自身数量档承载——动态数量装载会收为 1");
                        if (atom.rand == 1)
                            TideLog.Warn($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id} 原子 {atom.refId}({where})："
                                           + "动态数量与目标随机互斥——装载会关闭随机");
                        if (atom.defer != 0)
                            TideLog.Warn($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id} 原子 {atom.refId}({where})："
                                           + "动态数量须在扣费前选目标——装载会收为预选");
                    }
                    foreach (var a in eff.AtomicEffects ?? new List<AtomicEffectEntry>()) CheckDynamic(a, "主序列");
                    foreach (var s in eff.Steps ?? new List<EffectStepData>()) CheckDynamic(s?.atomic, "步骤");

                    // 固有全域原子告警块已删（2026-09-21 退役——全域用 TargetKinds+全取档组合表达）

                    // 槽级分支载荷校验（2026-10-05 两槽定案；2026-10-07 奖励资格派生化）：
                    // Then 奖励须有派生奖励资格（CanBeRewardRow——非规则光环/门槛/引擎行/不可组合行）；
                    /// 引擎参数按 EngineParamRange 钳制口径诊断
                    void CheckBranchPayload(AtomicEffectEntry atom, string where)
                    {
                        var b = atom?.branch;
                        if (b == null) return;
                        if (b.then != null)
                        {
                            foreach (var r in b.then)
                            {
                                if (r == null) continue;
                                var row = Attribute.AtomicEffectTable.GetByHashId(r.refId);
                                if (!ComposerCatalog.CanBeRewardRow(row))
                                    TideLog.Warn($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id} 原子 {atom.refId}({where})："
                                                   + $"Then 奖励原子 {r.refId} 无派生奖励资格（不可组合/范围光环/引擎行不可作奖励）");
                                // 奖励位召唤（2026-11-20 定案，与卡合成保存闸 RewardSummonCapMessage 同口径）：
                                // ①数量恒 1——Max(1,·) 容忍旧档 value=0/1（运行时 SummonTokenHandler 同钳 1），
                                //   >1 仅 Warn（按 1 结算——直改数据兜底，作者侧已被 UI 禁存）；
                                // ②模板单只计价（SummonUnitPrice=推导费+2）≤ 分支奖励上限
                                //   （BranchRewardCapOf 单源；-1=无上限——附加诅咒/祝福载荷位不查 cap）。
                                if (row != null && row.EnumName == nameof(AtomicEffectType.SummonToken))
                                {
                                    if (Math.Max(1, r.value) != 1)
                                        TideLog.Warn($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id} 原子 {atom.refId}({where})："
                                                       + $"奖励位召唤数量 {r.value}（恒 1——2026-11-20 定案）——装载按 1 结算；要多个请放并列位");
                                    int summonCap = ComposerCatalog.BranchRewardCapOf(b);
                                    if (summonCap >= 0 && !string.IsNullOrEmpty(r.str))
                                    {
                                        var tpl = Attribute.Handlers.SummonTokenHandler.ResolveTemplate?.Invoke(r.str);
                                        if (tpl != null)
                                        {
                                            float unitPrice = CardCostService.SummonUnitPrice(tpl);
                                            if (unitPrice > summonCap)
                                                TideLog.Error($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id} 原子 {atom.refId}({where})："
                                                              + $"奖励位召唤模板 {r.str} 单只计价 {unitPrice:0.#}（推导费+2）"
                                                              + $"超出分支奖励上限 {summonCap}——装载期报错（不拦截）");
                                        }
                                    }
                                }
                            }
                        }
                        if ((BranchSettleKind)b.settle == BranchSettleKind.Engine)
                        {
                            // 2026-10-09 Self-balancing unification: derived threshold engines (Showdown/Death Count/Elemental Surge/Hand Position) read the Then anchor price derivation threshold —
                            // engineParam is dead data (carried along from old system), no longer participates in range diagnostics
                            var kind = (BranchEngineKind)b.engine;
                            if (!ComposerCatalog.IsDerivedThresholdEngine(kind))
                            {
                                ComposerCatalog.EngineParamRange(kind, out int min, out int max);
                                if (kind != BranchEngineKind.Countdown && (b.engineParam < min || b.engineParam > max))
                                    TideLog.Warn($"[CardLoader] Card {card.ID}({card.CardName}) Effect {eff.Id} Atom {atom.refId}({where})："
                                                   + $"Engine parameter x={b.engineParam} out of bounds [{min},{max}] (runtime clamped)");
                            }
                        }
                    }

                    // 属性价梯（2026-09-13 定案；2026-09-14 收缩：DurationValue/ForTurns 效果级退役——
                    // 固定回合只有 UntilEndOfTurn/UntilNextTurn 两档专档，无越界可查，此校验随之删除）

                    // 关键词赋予权限（2026-09-14 定案；2026-12-03 通道删除）：效果层不再承载关键词
                    // 授予——关键词只走卡面本体/连接光环，原「三分/持续档覆盖」校验整段退役。

                    void CheckAmplitude(AtomicEffectEntry atom, string where)
                    {
                        if (atom == null) return;
                        // 2026-12-26：amp 退化为随机开关（0=关/1=开）；区间走配置 RandomPercentMin/Max（默认 0%–200%）
                        if (atom.amp != 0f && atom.amp != 1f)
                            TideLog.Warn($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id} 原子 {atom.refId}({where})："
                                           + $"amp={atom.amp:0.###} 非随机开关值（0=关/1=开）——converter 归一为开");
                        // 挂载位校验（2026-10-07 黑名单翻转）：标「不可随机」的行开随机 → 告警
                        if (atom.amp > 0f)
                        {
                            var row = CardCore.Attribute.AtomicEffectTable.GetByHashId(atom.refId);
                            if (ComposerCatalog.HasMountBit(row, MountKind.NoRandom))
                                TideLog.Warn($"[CardLoader] 卡 {card.ID}({card.CardName}) 效果 {eff.Id} 原子 {atom.refId}({where})："
                                               + "开了数值随机但表标不可随机（MountKinds 含 NoRandom）");
                        }
                        CheckBranchPayload(atom, where);
                    }

                    if (eff.AtomicEffects != null)
                        foreach (var atom in eff.AtomicEffects) CheckAmplitude(atom, "主序列");
                    if (eff.Steps != null)
                        foreach (var step in eff.Steps)
                        {
                            if (step == null) continue;
                            CheckAmplitude(step.atomic, "步骤");
                            if (step.thenSteps != null) foreach (var a in step.thenSteps) CheckAmplitude(a, "then");
                            if (step.elseSteps != null) foreach (var a in step.elseSteps) CheckAmplitude(a, "else");
                        }
                }
            }
        }

        /// <summary>
        /// 直接从 JSON 文本加载卡牌（用于测试，不依赖 Resources）
        /// </summary>
        public static List<CardData> LoadCardsFromText(string jsonText)
        {
            var wrapper = TideJson.FromJson<TestCardsConfigWrapper>(jsonText);
            var result = new List<CardData>();

            foreach (var entry in wrapper.cards)
            {
                var cardData = CreateCardData(entry);
                result.Add(cardData);
            }

            // D≤C 超模校验已移除（2026-09-24 定案：效果层纯表累加、卡层只算减费，直判无意义）
            // ValidateMountKindsTable 已随 2026-10-05 两槽定案 MountKind 重排删除（主装载口同批已清）
            ValidateComboDomains(result);
            ValidateMountHosts(result);
            ValidateRandomParams(result);
            ValidateSpellShape(result);
            ValidateEnchantShape(result);
            ValidateCreatureShape(result);
            ValidateAtomParams(result);
            ValidateKeywordGrants(result);
            ValidateKeywordThresholds(result); // 2026-12-26：关键词档位属性点预算构筑期强制校验
            var g4Broken = ValidateCompositeAtoms(result); // G4 展开后校验：违规整卡剔除（不静默降级）
            g4Broken.UnionWith(ValidateValueBounds(result)); // §4.3 上界拒绝=整卡剔除（与 G4 同权·一次 RemoveAll）
            if (g4Broken.Count > 0) result.RemoveAll(c => g4Broken.Contains(c.ID));

            return result;
        }

        /// <summary>
        /// 将 CardData 列表转换为 CardWrapper 列表
        /// </summary>
        public static List<Card> ToCardInstances(List<CardData> cardsData)
        {
            var result = new List<Card>();
            foreach (var data in cardsData)
            {
                result.Add(new CardWrapper(data));
            }
            return result;
        }

        /// <summary>
        /// 构建测试卡组（每张卡 copiesPerCard 份）。
        /// 构筑规则（定案）：玩家卡组内卡牌不重复——每张卡是效果 ID 的唯一索引，
        /// 仅效果产生的衍生物可重复。copiesPerCard 默认 1；>1 仅测试脚手架用。
        /// </summary>
        public static List<Card> BuildTestDeck(string jsonPath, int copiesPerCard = 1)
        {
            var cardsData = LoadCards(jsonPath);
            return BuildDeck(cardsData, copiesPerCard);
        }

        /// <summary>
        /// 从文本构建测试卡组（用于测试；copiesPerCard 默认 1，见构筑规则定案）
        /// </summary>
        public static List<Card> BuildTestDeckFromText(string jsonText, int copiesPerCard = 1)
        {
            var cardsData = LoadCardsFromText(jsonText);
            return BuildDeck(cardsData, copiesPerCard);
        }

        /// <summary>
        /// 从 CardData 列表构建卡组（卡组不重复：copiesPerCard=1 为规则默认）。
        /// tokenBindings（P9b 2026-10-29）：卡组期衍生物槽绑定随装载盖到卡实例
        /// （DeckTokenSupport.Apply——效果序号→模板 ID）；null/空=无绑定（旧数据走原子 str 固定绑定）。
        /// </summary>
        public static List<Card> BuildDeck(List<CardData> cardsData, int copiesPerCard,
            List<SynergyUI.DeckTokenBinding> tokenBindings = null)
        {
            var deck = new List<Card>();
            foreach (var data in cardsData)
            {
                for (int i = 0; i < copiesPerCard; i++)
                {
                    deck.Add(new CardWrapper(data));
                }
            }
            SynergyUI.DeckTokenSupport.Apply(deck, tokenBindings);
            return deck;
        }

        // ======================================== 内部方法 ========================================

        /// <summary>触发式单一结果校验（2026-11-05 定案；用户裁定"未来也不开放"）：
        /// 触发式没有「宣言点」——模式选择无处发生。同一张卡上两条及以上触发式效果共用同一时机，
        /// 结算时必然**全部触发**（=「两样都给」），并不是玩家二选一；且各自独立计次、独立进计价，
        /// 作者按"二选一"定价的卡会静默变成超模卡。故装载期直接点名，不做静默容忍。
        /// 主动式（主阶段/瞬间/响应）不受限：出牌/发动本身就是宣言，选模式合法。</summary>
        private static void ValidateTriggeredSingleResult(string cardId, string cardName, List<CardEffectData> effects)
        {
            if (effects == null || effects.Count < 2) return;

            var byTiming = new Dictionary<int, List<CardEffectData>>();
            foreach (var fx in effects)
            {
                if (fx == null) continue;
                int t = fx.TriggerTiming;
                if (t == (int)TriggerTiming.Activate_Active
                    || t == (int)TriggerTiming.Activate_Instant
                    || t == (int)TriggerTiming.Activate_Response) continue; // 主动式：宣言期选模式，合法
                if (!byTiming.TryGetValue(t, out var list)) byTiming[t] = list = new List<CardEffectData>();
                list.Add(fx);
            }

            foreach (var kv in byTiming)
            {
                if (kv.Value.Count < 2) continue;
                var names = string.Join(" / ", kv.Value.Select(f =>
                    string.IsNullOrEmpty(f.DisplayName) ? (f.Id ?? "?") : f.DisplayName));
                TideLog.Error($"[CardLoader] 触发式多结果：{cardName}({cardId}) 在 {((TriggerTiming)kv.Key)} 挂了 " +
                              $"{kv.Value.Count} 条效果（{names}）——触发式无宣言点，结算会全部触发；" +
                              "请合并成单条效果，或改为主动式。");
            }
        }

        /// <summary>
        /// 从配置条目创建 CardData
        /// </summary>
        private static CardData CreateCardData(CardConfigEntry entry)
        {
            // 黑白关键词/费用份额已随 2026-10-28 P2 席位收缩退役（元素经济四色+万能货币）；
            // 旧档 costList 白/黑位非零由 ElementCost 构造器记 Error 丢弃。
            var cardData = new CardData
            {
                ID = entry.id,
                ConfigHash = entry.hash, // 内容指纹透传（ID 冻结配套）：联机摘要用，不参与身份
                CardName = entry.cardName,
                Supertype = ParseCardtype(entry.supertype),
                Illustration = entry.illustration,
                Power = entry.power,
                Life = entry.life,
                Stamina = entry.stamina > 0 ? entry.stamina : (int?)null,
                Cost = ParseCost(entry.costList),
                Keywords = entry.keywords ?? new List<string>(),
                Tags = entry.tags ?? new List<string>(),
                Effects = entry.effects ?? new List<CardEffectData>(),
                ArrowDirections = ParseFlags<HexDirection>(entry.arrows),
                // 测试/夹具四色地覆盖（2026-11-15）：只收 0..3（灰/红/蓝/绿），去重保序；正常卡表缺列=空。
                TestLandColors = entry.landColors != null
                    ? entry.landColors.Where(i => i >= 0 && i <= 3)
                        .Select(i => (ManaType)i).Distinct().ToList()
                    : new List<ManaType>(),
            };

            // 效果引用解析（2026-09-14；2026-09-24 关键词引用化）：effectIds 双路——
            // Effects.json 命中=组合效果；**原子表命中=本体关键词**（直接引用原子效果即关键词，
            // 引用组合效果中的赋予族=赋予关键词）。非 Grant 原子直接引用无语义，点名跳过。
            // legacy keywords 列兼容读取（迁移前数据/反查失败的引擎专用词），与原子引用合并去重。
            if (entry.effectIds != null && entry.effectIds.Count > 0)
            {
                var resolved = new List<CardEffectData>();
                foreach (var eid in entry.effectIds)
                {
                    // 关键词原子先判：关键词 id 不在 Effects.json，直接 EffectsLibrary.Resolve
                    // 会误报“效果引用缺失”（91535cec 等 14 个 Grant 关键词）。
                    var atom = AtomicEffectTable.GetByHashId(eid);
                    if (atom != null
                        && Enum.TryParse<AtomicEffectType>(atom.EnumName, out var kwType)
                        && GrantKeywordHandlerFactory.TryGetKeywordId(kwType, out var kwId))
                    {
                        if (!cardData.Keywords.Contains(kwId)) cardData.Keywords.Add(kwId);
                        continue;
                    }
                    // 潜行（GrantStealth 指示物原子 1b6a20e9，非关键词轨）属性门槛（2026-12-25 定稿版 1 档）：攻≥1
                    if (atom != null && atom.EnumName == nameof(AtomicEffectType.GrantStealth)
                        && cardData.Supertype == Cardtype.Creature && (cardData.Power ?? 0) < 1)
                        TideLog.Error($"[CardLoader] {entry.id}({entry.cardName})：潜行属性门槛未达（需 攻≥1，印刷 攻{cardData.Power ?? 0}）——构筑期拦截，局内该层休眠");

                    var effect = EffectsLibrary.Resolve(eid);
                    if (effect != null) { resolved.Add(effect); continue; }

                    if (atom == null)
                    {
                        TideLog.Warn($"[CardLoader] {entry.id}：effectIds 引用 {eid} 既不在效果库也不在原子表——跳过");
                        continue;
                    }
                    // 非 Grant 原子（已在上面排除关键词）不可作本体关键词。
                    TideLog.Warn($"[CardLoader] {entry.id}：原子 {atom.EnumName} 非 Grant 族——不可作本体关键词，跳过");
                }
                cardData.Effects = resolved;
                ValidateTriggeredSingleResult(entry.id, entry.cardName, cardData.Effects);
            }

            // 连接光环声明（三轨制）：无效条目（stat/keyword/effectRef 三空）装载期即丢弃；
            // effectRef 悬空/资格不符（EffectEligibility.AuraGrantRejectReason 单源）→ Warn+剔除
            // 该条目（effectIds 悬空同模式）；效果层夹带由聚合后校验闸拦截
            if (entry.linkAuras != null)
            {
                cardData.LinkAuras = new List<LinkAuraData>();
                foreach (var a in entry.linkAuras)
                {
                    if (a == null) continue;
                    if (string.IsNullOrEmpty(a.stat) && string.IsNullOrEmpty(a.keyword)
                        && string.IsNullOrEmpty(a.effectRef)) continue;
                    if (!string.IsNullOrEmpty(a.effectRef))
                    {
                        var eff = EffectsLibrary.Resolve(a.effectRef);
                        if (eff == null)
                        {
                            TideLog.Warn($"[CardLoader] {entry.id}：光环 effectRef 引用 {a.effectRef} 不在效果库——跳过该条目");
                            continue;
                        }
                        var reject = EffectEligibility.AuraGrantRejectReason(eff);
                        if (reject != null)
                        {
                            TideLog.Warn($"[CardLoader] {entry.id}：光环 effectRef 引用 {a.effectRef}（{eff.DisplayName}）{reject}——跳过该条目");
                            continue;
                        }
                    }
                    cardData.LinkAuras.Add(a);
                }
            }

            // 效果层光环聚合（2026-09-23 定案）：效果携带的箭头/光环条目并集入卡面
            //（与卡面直书值并集——兼容旧数据）；须在 EnsureCost 前完成（光环费/箭头累乘进计价）
            cardData.AggregateEffectAuras(false);

            // 系统动作资格位（2026-12-14 用户定案：攻/守是生物**固有**能力，不再可配置）：
            // 生物恒 true（两份存档里的 false 一律就地纠正，不再是「声明才有」）；
            // 非生物恒 false——旧档残留 true 静默剥离（不再记 Error，这是数据口径的既定收敛）。
            if (cardData.Supertype == Cardtype.Creature)
            {
                cardData.AttackAbility = true;
                cardData.GuardAbility = true;
            }
            else
            {
                if (entry.attackAbility || entry.guardAbility)
                    TideLog.Warn($"[CardLoader] {entry.id}：attackAbility/guardAbility 已收敛为生物固有（{cardData.Supertype} 上忽略）");
                cardData.AttackAbility = cardData.GuardAbility = false;
            }
            // speedBonus 字段退役只读不消费（奇迹速度=3−槽数动态算，KindSpeedBonusOf 单源）
            cardData.SpeedBonus = entry.speedBonus;

            // 建筑耐久（2026-09-24 定案）：战斗侧已实装（CounterRules.LoseDurability + 零坚韧 SBA，TideServer V9.c 全流程回归）——本行只做数据采集
            cardData.Durability = entry.durability;

            // 场地标记 isField 已随 2026-12-03 场地概念移除：旧数据该列忽略，卡按普通卡型装载。

            //（卡级代价装载（payloads/payload/costRows 列）已随 2026-11-08 代价效果级化整删——
            //  代价唯一形态=效果级 Costs，随效果列装载还原；卡级存量 0 条无迁移，
            //  旧档残留键由 JsonUtility 忽略。）

            // 统一计价兜底：costList 缺省 → 写入建议档位分布（幂等，非空不动）
            CardCostService.EnsureCost(cardData);

            return cardData;
        }

        /// <summary>
        /// 解析逗号分隔的 Flags 枚举串（缺省 → 默认值 0）
        /// </summary>
        private static T ParseFlags<T>(string raw) where T : struct, Enum
        {
            if (string.IsNullOrWhiteSpace(raw))
                return default;
            if (Enum.TryParse<T>(raw, out var result))
                return result;
            return default;
        }

        /// <summary>
        /// 解析卡牌类型
        /// </summary>
        private static Cardtype ParseCardtype(string typeStr)
        {
            if (Enum.TryParse<Cardtype>(typeStr, out var result))
                return result;
            return Cardtype.Creature;
        }

        /// <summary>
        /// 解析费用位置数组（null → 空 ElementCost；短补零/长截断由 ElementCost 构造统一处理）
        /// </summary>
        private static ElementCost ParseCost(List<float> costList)
        {
            return costList == null ? new ElementCost() : new ElementCost(costList.ToArray());
        }
    }
}

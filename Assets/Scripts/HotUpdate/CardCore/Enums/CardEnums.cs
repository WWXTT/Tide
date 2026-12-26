using System;
using System.Collections.Generic;

namespace CardCore
{
    /// <summary>
    /// 法力/元素类型。2026-12-25 定稿版：彩元素（任意/Any，旧序号 4）**彻底移除**——现行货币严格四位
    /// [灰,红,蓝,绿]（`ElementCost.Length`=4，位置数组下标=本枚举序号）。历史：2026-10-28 P2 白（旧 4）/
    /// 黑（旧 5）退役、Any 6→4；2026-12-23 D1 Any 退役为无生产者但留位；本次删成员——旧 5 位位置数组
    /// 读入只取前 4 位（ElementCost 构造器迁移分支），协议升 v22 新旧端互拒是预期。
    /// </summary>
    public enum ManaType
    {
        Gray = 0,
        Red = 1,
        Blue = 2,
        Green = 3,
        // Any=4 已删（2026-12-25 定稿版「彩元素彻底移除」；旧序号 4 不回收、不分配给新色）。
    }

    /// <summary>
    /// 效果速度
    /// </summary>
    public enum EffectSpeed
    {
        /// <summary>自由时点 - 可以随时发动</summary>
        自由时点 = 0,
        /// <summary>可选诱发 - 可选择是否发动</summary>
        可选诱发 = 1,
        /// <summary>强制诱发 - 必须发动</summary>
        强制诱发 = 2,
    }

    /// <summary>
    /// 卡牌超类型 —— 覆盖三游戏所有卡牌种类
    /// </summary>
    public enum Cardtype
    {
        /// <summary>生物 / 随从 / 怪兽</summary>
        Creature = 0,
        /// <summary>瞬间 / 巫术 / 奇迹 / 通常魔法</summary>
        Spell = 1,
        /// <summary>建筑 / 永续魔法 / 装备魔法</summary>
        Enchantment = 2,
        /// <summary>神器 / 武器</summary>
        Artifact = 3,
        /// <summary>地 / 元素源</summary>
        Land = 4,
        /// <summary>鹏洛客</summary>
        Planeswalker = 5,
        /// <summary>英雄卡 (HS)</summary>
        Hero = 6,
        /// <summary>地标 (HS)</summary>
        Location = 7,
        /// <summary>陷阱 (YGO)</summary>
        Trap = 8,
        // 场地魔法/领域（Field=9）已随 2026-12-03「不再需要场地这一概念」移除。
    }

    /// <summary>
    /// 来源游戏
    /// </summary>
    public enum SourceGame
    {
        Custom = 0,
        MTG = 1,
        Hearthstone = 2,
        YuGiOh = 3,
    }

    /// <summary>
    /// 稀有度
    /// </summary>
    public enum Rarity
    {
        Common = 0,      // 普通
        Uncommon = 1,    // 非普通
        Rare = 2,        // 稀有
        Epic = 3,        // 史诗
        Legendary = 4,   // 传奇
    }

    /// <summary>
    /// 战斗形态（YGO 攻击/守备表示）
    /// </summary>
    public enum BattlePosition
    {
        /// <summary>攻击表示</summary>
        Attack = 0,
        /// <summary>守备表示</summary>
        Defense = 1,
        /// <summary>里侧攻击（极少见）</summary>
        FaceDownAttack = 2,
        /// <summary>里侧守备</summary>
        FaceDownDefense = 3,
    }

    /// <summary>
    /// 六边形方向（用于链接系统）
    /// </summary>
    [Flags]
    public enum HexDirection
    {
        None = 0,
        Up = 1 << 0,
        Down = 1 << 1,
        UpperLeft = 1 << 2,
        UpperRight = 1 << 3,
        LowerLeft = 1 << 4,
        LowerRight = 1 << 5,
        All = Up | Down | UpperLeft | UpperRight | LowerLeft | LowerRight,
    }
}

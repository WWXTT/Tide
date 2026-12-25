using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// 手牌上限 / 回合末选弃 探针（2026-11-18 建probe验「7/回合方」口径；**2026-12-23 D3 改版重写**）：
    /// 规则口径 = 手牌上限基值 7（RuleHooks.DefaultHandLimit / ValueSystemConfig GameRules.DefaultHandLimit），
    /// **任意回合中无上限、无入手闸**（旧「非回合方到达上限后新卡改投除外区」已从 ZoneContainer.Add/Move 删除）；
    /// 只在该玩家**自己回合结束**时超出部分由玩家选弃入墓地（GameCore.EnforceHandLimitAsync，AI 座自动弃先头）。
    /// 用法：dotnet run --project TideSim -- --hand-overflow-probe
    /// </summary>
    internal static class HandOverflowProbe
    {
        private const string CardId = "C_F245F2F9"; // 小精灵（任意普通卡，仅用于搬移）
        private const int RngSeed = 20261118;
        private static int _fail;
        private static GameBoard.BoardState _board;

        private static void Assert(bool ok, string what)
        {
            Console.WriteLine($"    {(ok ? "✓" : "✗")} {what}");
            if (!ok) _fail++;
        }

        public static int Run()
        {
            CardCatalog.LoadAll();
            Console.WriteLine("【手牌上限 7 / 任意回合可超限·仅自己回合末选弃 探针（2026-12-23 D3）】");
            var core = Setup();
            try
            {
                // 回合方/非回合方按当前对局实际归属取（不硬编码先手是谁）
                var turnPlayer = core.TurnEngine.TurnPlayer;
                Assert(turnPlayer != null, "开局有回合方（TurnEngine.TurnPlayer 非空）");
                var foe = ReferenceEquals(turnPlayer, core.Player1) ? core.Player2 : core.Player1;
                Console.WriteLine($"    · 回合方 = {turnPlayer.Name}，非回合方 = {foe.Name}");
                var zm = core.ZoneManager;
                var foeContainer = zm.GetZoneContainer(foe);

                int limit = RuleHooks.GetHandLimit(foe);
                Assert(limit == 7, $"手牌上限基值 = 7（实际 {limit}）");
                int foeHand0 = zm.GetCards(foe, Zone.Hand).Count;
                int foeExile0 = zm.GetCards(foe, Zone.Exile).Count;
                int foeGrave0 = zm.GetCards(foe, Zone.Graveyard).Count;
                Console.WriteLine($"    · 非回合方开局手牌 {foeHand0} 张，除外区 {foeExile0} 张");

                // ① 回合方溢出：自己回合不限，连抽超上限全留手牌、零除外
                int ownHand0 = zm.GetCards(turnPlayer, Zone.Hand).Count;
                int ownOver = limit - ownHand0 + 3;
                int ownDrawn = 0;
                for (int i = 0; i < ownOver; i++)
                    if (zm.DrawCard(turnPlayer) != null) ownDrawn++;
                Assert(ownDrawn == ownOver, $"回合方连抽 {ownOver} 张全成功（实际 {ownDrawn}）");
                Assert(zm.GetCards(turnPlayer, Zone.Hand).Count == ownHand0 + ownOver,
                    $"回合方手牌 {ownHand0}+{ownOver} 全留手牌（实际 {zm.GetCards(turnPlayer, Zone.Hand).Count}）");
                Assert(zm.GetCards(turnPlayer, Zone.Exile).Count == 0, "回合方除外区 0");

                // ② 非回合方抽到上限再超 2 张：全部入手（旧口径此处改投除外区——已退役）
                int need = limit - foeHand0 + 2;
                int drawnOk = 0;
                Card lastDrawn = null;
                for (int i = 0; i < need; i++)
                {
                    lastDrawn = zm.DrawCard(foe);
                    if (lastDrawn != null) drawnOk++;
                }
                Assert(drawnOk == need, $"非回合方连抽 {need} 张全成功（实际成功 {drawnOk}）");
                Assert(zm.GetCards(foe, Zone.Hand).Count == limit + 2,
                    $"非回合方手牌 = {limit}+2（实际 {zm.GetCards(foe, Zone.Hand).Count}）——对手回合超限照常入手");
                Assert(zm.GetCards(foe, Zone.Exile).Count == foeExile0, $"除外区不增加（{foeExile0}）——无入手闸");
                Assert(lastDrawn != null && lastDrawn.GetZone() == Zone.Hand, $"超限抽牌落点 = 手牌（实际 {lastDrawn?.GetZone()}）");

                // ③ Add 路径（无源区新落位：衍生物/临时复制/偷取）同样无闸
                var fromDeck = (zm.GetCards(foe, Zone.Deck) ?? new List<Card>()).FirstOrDefault();
                Assert(fromDeck != null, "牌库还有卡可用于 Add 路径测试");
                if (fromDeck != null)
                {
                    foeContainer.Add(fromDeck, Zone.Hand);
                    Assert(fromDeck.GetZone() == Zone.Hand, $"Add 路径超限同样入手（落点 {fromDeck.GetZone()}）");
                    Assert(zm.GetCards(foe, Zone.Hand).Count == limit + 3, $"手牌 {limit}+3");
                }

                // ④ 自己回合结束选弃：非回合方轮到并结束自己的回合 → 超出部分弃入墓地（AI 座自动弃先头），除外区不动
                int foeHandBefore = zm.GetCards(foe, Zone.Hand).Count;
                core.TurnEngine.StartNewTurn(foe);  // 回合交给非回合方（其回合末才由它选弃；StartNewTurn=跳过档不发 TurnEndEvent）
                Assert(core.TurnEngine.EndTurn(), "非回合方主动结束回合（Main→End 阶段，发 TurnEndEvent → EnforceHandLimitAsync）");
                Assert(zm.GetCards(foe, Zone.Hand).Count == limit,
                    $"非回合方自己回合结束后手牌回到 {limit}（实际 {zm.GetCards(foe, Zone.Hand).Count}）");
                Assert(zm.GetCards(foe, Zone.Graveyard).Count == foeGrave0 + (foeHandBefore - limit),
                    $"超出 {foeHandBefore - limit} 张全部弃入墓地（可回收）");
                Assert(zm.GetCards(foe, Zone.Exile).Count == foeExile0, "全程除外区不增加（改投除外区口径已退役）");
            }
            finally { Teardown(); }

            Console.WriteLine();
            Console.WriteLine(_fail == 0 ? "手牌上限探针：通过" : $"手牌上限探针：失败 {_fail} 项");
            return _fail == 0 ? 0 : 1;
        }

        private static GameCore Setup()
        {
            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            var deck2 = new List<CardData>();
            // 双方各 30：回合方连抽 10 / 非回合方抽 10+Add 1，都得够抽不疲劳
            for (int i = 0; i < 30; i++) deck1.Add(CardCatalog.GetById(CardId));
            for (int i = 0; i < 30; i++) deck2.Add(CardCatalog.GetById(CardId));

            core.InitGame(deck1, deck2, copiesPerCard: 1, rngSeed: RngSeed, lockDeckOrder: true,
                skipOpeningDraw: true, deferStart: true, ai1: true, ai2: true);
            core.Player1.IsAI = true;
            core.Player2.IsAI = true;
            _board = new GameBoard.BoardState(core, core.Player1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat());
            _board.EnableAutoResync();
            CombatSystem.AdjacentResolver = _board.FlankNeighbors;
            CombatSystem.RoleAdjacentResolver = _board.FlankNeighborsOfRole;
            core.StartGame();
            return core;
        }

        private static void Teardown()
        {
            _board?.Dispose();
            _board = null;
            CombatSystem.AdjacentResolver = null;
            CombatSystem.RoleAdjacentResolver = null;
        }
    }
}

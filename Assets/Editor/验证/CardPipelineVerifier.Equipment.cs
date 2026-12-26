using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using GameBoard;
using CardCore.Attribute.Handlers;
using Cysharp.Threading.Tasks;

namespace CardCore.Editor
{
    public static partial class CardPipelineVerifier
    {
        // 2026-12-26：原 `TestEquipment` + `DirBetweenV` 定义在已删的 CardPipelineVerifier.Skills.cs（技能段整删时连带删除）——
        // 装备段仍然有效（LinkAura 箭头佩带），移回本文件；武器段注释同旧（已退役）。
        /// <summary>
        /// 装备端到端：佩带=箭头指向格占据者获 LinkAura 效果（认格不认主——对手占据照发）；空格=悬空。
        /// （原②③④⑤武器段：驱动/武器反伤/主动攻击闸门/转移——2026-10-07 武器系统退役，随实现一并删除。）
        /// </summary>
        private static void TestEquipment(GameCore core, Player p1, Player p2)
        {
            EnsureMainPhase(core, p1);

            // 棋盘搭桥（装备箭头依赖 LinkAuraSystem）
            GameBoard.LinkAuraSystem.Detach();
            var board = new GameBoard.BoardState(core, p1, p2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat());
            board.EnableAutoResync();
            GameBoard.LinkAuraSystem.Attach(board);

            // ---- 1. 佩带：箭头指向格占据者获 LinkAura 效果 ----
            var mirrorData = new CardData
            {
                ID = "VERIFY_EQUIP_MIRROR", CardName = "秘银护心镜", Supertype = Cardtype.Artifact,
                Cost = CostOf((ManaType.Gray, 3f)),
            };
            mirrorData.LinkAuras.Add(new LinkAuraData { keyword = Attribute.KeywordRules.Taunt });
            var mirror = new CardWrapper(mirrorData);
            mirror.SetController(p1);
            Assert(core.ZoneManager.TryAddToBattlefield(mirror, p1), "装备段：护心镜入场");

            var bearer = SpawnTier(core, p1, 3, 4);
            BoardDirection dirM = DirBetweenV(board, mirror, bearer);
            if (dirM != 0)
            {
                mirrorData.ArrowDirections = GameBoard.BoardMath.ArrowOf(dirM);
                board.Resync();
                GameBoard.LinkAuraSystem.InvalidateCache();
                // 帷幕光环佩带 → 占据者视为持有（HasAuraKeyword 口径；坚韾示例已随 2026-10-08 指示物化退役）
                Assert(bearer.HasKeyword(Attribute.KeywordRules.Taunt),
                       "装备佩带：箭头指向格占据者获佩带效果（护心镜 LinkAura 生效——光环期间视为持有）");
            }

            // ---- 2. 武器段（驱动/反伤/主动攻击/转移）已随武器系统退役删除（2026-10-07）----
            RetireCards(core, p1, bearer, mirror);

            // 段尾收口（2026-09-21 修复惯例）：排干防污染下段（速度记数器残留会挡 0 速宣言）。
            GameActions.DrainStack(core);
            core.StackEngine.Clear();
            core.SBAEngine.ClearHistory();

            GameBoard.LinkAuraSystem.Detach();
            board.Dispose();
        }

        private static BoardDirection DirBetweenV(GameBoard.BoardState board, Card from, Card to)
        {
            board.TryGetCell(from, out int fx, out int fz);
            board.TryGetCell(to, out int tx, out int tz);
            foreach (GameBoard.BoardDirection d in System.Enum.GetValues(typeof(GameBoard.BoardDirection)))
            {
                var (nx, nz) = GameBoard.BoardMath.Neighbor(fx, fz, d);
                if (nx == tx && nz == tz) return d;
            }
            return 0;
        }

        // ---- 面包屑（冻死定位）：AppendAllText 逐条即时落盘，Console 死循环下不渲染而它能留痕 ----
    }
}

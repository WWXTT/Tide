using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;
using SynergyUI;

namespace TideSim
{
    // 临时诊断（gy-tidesim-2）：相邻格距口径核对——用完即删。
    internal static class AdjDiag
    {
        public static int Run()
        {
            foreach (int z1 in new[] { 1, 2 })
                foreach (int x1 in new[] { 1, 2, 3, 4, 5 })
                {
                    var line = $"P1 ({x1},{z1}) → ";
                    foreach (int z2 in new[] { 4, 5 })
                        foreach (int x2 in new[] { 1, 2, 3, 4, 5, 6 })
                        {
                            int d = GameBoard.BoardMath.StepDistance(x1, z1, x2, z2);
                            if (d == 1) line += $"({x2},{z2}) ";
                        }
                    Console.WriteLine(line);
                }
            Console.WriteLine("P2 hero cell = " + string.Join(",", GameBoard.BoardLayout.CharacterCell(1)));
            Console.WriteLine("P1 hero cell = " + string.Join(",", GameBoard.BoardLayout.CharacterCell(0)));
            Console.WriteLine("P1 unit cells: " + string.Join(" ", GameBoard.BoardLayout.UnitCells(0).Select(c => $"({c.x},{c.z})")));
            Console.WriteLine("P2 unit cells: " + string.Join(" ", GameBoard.BoardLayout.UnitCells(1).Select(c => $"({c.x},{c.z})")));
            // 角色格相邻单位格
            foreach (int p in new[] { 0, 1 })
            {
                var (hx, hz) = GameBoard.BoardLayout.CharacterCell(p);
                var near = new List<string>();
                foreach (var c in GameBoard.BoardLayout.UnitCells(0).Concat(GameBoard.BoardLayout.UnitCells(1)))
                    if (GameBoard.BoardMath.StepDistance(hx, hz, c.x, c.z) == 1) near.Add($"({c.x},{c.z})");
                Console.WriteLine($"P{p + 1} hero ({hx},{hz}) adjacent unit cells: {string.Join(" ", near)}");
            }
            return 0;
        }
    }
}

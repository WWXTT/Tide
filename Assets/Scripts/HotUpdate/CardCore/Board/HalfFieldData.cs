using System;

namespace GameBoard
{
    /// <summary>每方两排作战区和一排资源区。</summary>
    [Serializable]
    public class HalfFieldData
    {
        public const int Width = BoardMath.Width; // 7（整幅盘宽——单一事实源随盘形自动跟随）
        public const int Height = 3;

        /// <summary>噪声种子（视觉高程扰动的复现凭据；拼场时随半场带入，见 HexMap 约定）</summary>
        public int Seed;

        public int[] Elevations = new int[Width * Height];
        public int[] Terrains = new int[Width * Height];

        public static HalfFieldData Flat() => new HalfFieldData();

        public int ElevationAt(int lx, int ly) => Elevations[ly * Width + lx];

        public int TerrainAt(int lx, int ly) => Terrains[ly * Width + lx];

        public void Set(int lx, int ly, int elevation, int terrain)
        {
            int i = ly * Width + lx;
            Elevations[i] = elevation;
            Terrains[i] = terrain;
        }

        /// <summary>本地行 0 为前排，另一座位按棋盘旋转。</summary>
        public static (int x, int z) ToBoard(int player, int lx, int ly)
        {
            return player == 0 ? (lx, BoardLayout.P1UnitFarZ - ly)
                : BoardLayout.MirrorSeat(lx, BoardLayout.P1UnitFarZ - ly);
        }
    }
    /// <summary>两方半场直接相接。</summary>
    /// </summary>
    public class ComposedField
    {
        public readonly int[] Elevations = new int[BoardMath.Width * BoardMath.Height];
        public readonly int[] Terrains = new int[BoardMath.Width * BoardMath.Height];

        public int ElevationAt(int x, int z) => Elevations[BoardMath.Index(x, z)];

        public int TerrainAt(int x, int z) => Terrains[BoardMath.Index(x, z)];

        /// <summary>拼合双方半场（各自带地形；P2 半场旋转 180° 拼入上半场）</summary>
        public static ComposedField Compose(HalfFieldData half1, HalfFieldData half2)
        {
            var field = new ComposedField();
            CopyHalf(field, half1 ?? HalfFieldData.Flat(), 0);
            CopyHalf(field, half2 ?? HalfFieldData.Flat(), 1);
            return field;
        }

        private static void CopyHalf(ComposedField field, HalfFieldData half, int player)
        {
            for (int ly = 0; ly < HalfFieldData.Height; ly++)
            {
                for (int lx = 0; lx < HalfFieldData.Width; lx++)
                {
                    var (x, z) = HalfFieldData.ToBoard(player, lx, ly);
                    int boardIndex = BoardMath.Index(x, z);
                    field.Elevations[boardIndex] = half.ElevationAt(lx, ly);
                    field.Terrains[boardIndex] = half.TerrainAt(lx, ly);
                }
            }
        }
    }
}

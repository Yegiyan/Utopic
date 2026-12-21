using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed class ClassicMap
{
    public const int TileSize = 8;
    public const int PixelSize = 5;
    private readonly bool[,] land;

    public bool TilePixel(Point tile, int x, int y) => land[tile.X * TileSize + x, tile.Y * TileSize + y];

    internal readonly record struct Terrain(Rectangle Bounds, Color[] Pixels)
    {
        public static Terrain FromMask(bool[,] mask, Rectangle area, Rectangle exclude = default)
        {
            var bounds = new Rectangle(area.X * PixelSize, area.Y * PixelSize,
                area.Width * PixelSize, area.Height * PixelSize);
            var colors = new Color[bounds.Width * bounds.Height];
            for (int y = area.Top; y < area.Bottom; y++)
            for (int x = area.Left; x < area.Right; x++)
            {
                if (!mask[x, y] || exclude.Contains(x, y)) continue;
                int start = (y - area.Top) * PixelSize * bounds.Width + (x - area.Left) * PixelSize;
                for (int row = 0; row < PixelSize; row++)
                    Array.Fill(colors, MatchScreen.Land, start + row * bounds.Width, PixelSize);
            }
            return new Terrain(bounds, colors);
        }

        public Texture2D CreateTexture(GraphicsDevice device)
        {
            var texture = new Texture2D(device, Bounds.Width, Bounds.Height);
            texture.SetData(Pixels);
            return texture;
        }
    }

    public Terrain Left { get; }
    public Terrain Right { get; }

    // Each byte is one row of an 8x8 tile, with the top-left pixel in the highest bit.
    private static ulong TileMask(char tile) => tile switch
    {
        '.' => 0,
        '#' => ulong.MaxValue,
        'A' => 0x0000387C1F3D7DFC,
        'B' => 0x070F3F1F3F1F3F7F,
        'C' => 0xB0F8F2FEFCF8FCFE,
        'E' => 0xFF7F3F3F1F3FFF7F,
        'F' => 0x4DDFFFFFFFFFC71F,
        'G' => 0xFFFFFFFFFFCFC783,
        'H' => 0x79FFFFFFFFFFFF7F,
        'I' => 0x84CFFFFFFFFFFFFF,
        'J' => 0xFFFFFDFCFEFFFFFE,
        'K' => 0xFFBFBF3F7FFFFD4C,
        'L' => 0xFFFEF8FCFCFCB800,
        'M' => 0x0F1F1F7FFF3F7FF6,
        'N' => 0x80E0F0FCFFDE8C00,
        'O' => 0x783C3C1C08080C00,
        _ => throw new ArgumentOutOfRangeException(nameof(tile))
    };

    public ClassicMap()
    {
        // IslandGenerator also samples shoreline tiles by their position in this layout.
        string[] layout =
        [
            ".A.......BC.A..A..",
            "B#C......E#FGHIJ..",
            "E#J......KL..K##C.",
            "KG#IC.........K##C",
            "..K##C.........E#J",
            "...E#GIC......MG#L",
            "..MGL.KGHFN.....O."
        ];
        land = new bool[layout[0].Length * TileSize, layout.Length * TileSize];
        for (int row = 0; row < layout.Length; row++)
        for (int col = 0; col < layout[row].Length; col++)
        {
            ulong mask = TileMask(layout[row][col]);
            for (int y = 0; y < TileSize; y++)
            for (int x = 0; x < TileSize; x++)
            {
                land[col * TileSize + x, row * TileSize + y] = (mask & (1UL << 63)) != 0;
                mask <<= 1;
            }
        }

        // The bounding boxes overlap, with open water between the two tips.
        Left = Terrain.FromMask(land, new Rectangle(0, 2, 88, 54), new Rectangle(72, 0, 16, 32));
        Right = Terrain.FromMask(land, new Rectangle(72, 0, 72, 55), new Rectangle(72, 32, 16, 24));
    }
}

using System;
using Microsoft.Xna.Framework;

namespace Utopic;

internal static class IslandGenerator
{
    private const int Tile = ClassicMap.TileSize;
    private const int North = 1, East = 2, South = 4, West = 8;

    // One or two islands occupy one row. Larger matches need room for a second row.
    public static Point TileLimit(int count) => count switch
    {
        1 => new(14, 9),
        2 => new(10, 8),
        _ => new(12, 5)
    };

    public static ClassicMap.Terrain Generate(ClassicMap map, Random random, int count, IslandShapeOptions options)
    {
        var tiles = BuildShape(random, TileLimit(count), options);
        int columns = tiles.GetLength(0), rows = tiles.GetLength(1);
        var mask = new bool[columns * Tile, rows * Tile];
        var shorePatterns = new int[columns, rows];
        bool Land(int x, int y) => (uint)x < columns && (uint)y < rows && tiles[x, y];
        for (int y = 0; y < rows; y++)
        for (int x = 0; x < columns; x++)
        {
            if (!tiles[x, y]) continue;
            int neighbors = (Land(x, y - 1) ? North : 0) | (Land(x + 1, y) ? East : 0)
                | (Land(x, y + 1) ? South : 0) | (Land(x - 1, y) ? West : 0);
            bool alternate = random.Next(2) == 0;
            float detail = random.NextSingle();
            int open = (North | East | South | West) ^ neighbors;
            if (open is North or East or South or West)
            {
                int pattern = ChooseShorePattern(shorePatterns, x, y, open, random);
                shorePatterns[x, y] = pattern;
                PaintShore(map, mask, x, y, open, pattern, alternate, detail, options.CoastRoughness);
            }
            else
                PaintTile(map, mask, x, y, neighbors, alternate, detail >= options.CoastRoughness);
        }
        return ClassicMap.Terrain.FromMask(mask, new Rectangle(0, 0, columns * Tile, rows * Tile));
    }

    private static bool[,] BuildShape(Random random, Point limit, IslandShapeOptions options)
    {
        static int Round(float value) => (int)MathF.Round(value);
        bool transpose = limit.Y >= 8 && random.Next(4) == 0;
        if (transpose) limit = new Point(limit.Y, limit.X);
        int tail = random.Next(2, 4);
        int width = Math.Clamp(Round(random.Next(6, 9) * options.Size) + tail, 5, limit.X);
        int height = Math.Clamp(Round(random.Next(6, 9) * options.Size), 4, limit.Y);
        int bend = random.Next(2, width - 1);
        int rise = height - 3;
        bool bay = random.Next(3) == 0;
        int middle = bay ? rise : random.Next(rise + 1);
        int end = bay ? random.Next(rise / 2 + 1) : rise;
        bool flipX = random.Next(2) == 0, flipY = random.Next(2) == 0;
        var tiles = transpose ? new bool[height, width] : new bool[width, height];
        void Fill(int x, int y)
        {
            if (flipX) x = width - 1 - x;
            if (flipY) y = height - 1 - y;
            if (transpose) tiles[y, x] = true;
            else tiles[x, y] = true;
        }

        // Run a staircase through two shoulders. Adjacent columns always share
        // at least one tile, even at a steep bend or a narrow peninsula.
        int previous = 1;
        float breadth = options.LandWidth * MathF.Sqrt(options.Size);
        int shoulder = random.Next(1, width / 2);
        var tops = new int[width];
        var bottoms = new int[width];
        for (int x = 0; x < width; x++)
        {
            int center = 1 + (x <= bend ? Round(middle * x / (float)bend)
                : Round(MathHelper.Lerp(middle, end, (float)(x - bend) / (width - 1 - bend))));
            bool headland = x >= width - tail && x > shoulder;
            float thickness = headland ? 1.5f : Math.Abs(x - shoulder) <= 1 ? 3.3f : 2.4f;
            int span = Math.Clamp((int)(thickness * breadth + random.NextSingle()), 1, height);
            int top = Math.Clamp(center - span / 2, 0, height - span);
            tops[x] = Math.Min(top, previous);
            bottoms[x] = Math.Max(top + span - 1, previous);
            previous = center;
            for (int y = tops[x]; y <= bottoms[x]; y++) Fill(x, y);
        }

        // Grow short, tile-wide spurs directly from the exposed shore.
        int lobes = Round(width * 0.45f * options.CoastalLobes);
        for (int i = 0; i < lobes; i++)
        {
            int x = random.Next(width);
            if ((random.Next(2) == 0 || bottoms[x] == height - 1) && tops[x] > 0)
                Fill(x, --tops[x]);
            else if (bottoms[x] < height - 1)
                Fill(x, ++bottoms[x]);
        }
        return tiles;
    }

    private static int ChooseShorePattern(int[,] patterns, int x, int y, int open, Random random)
    {
        // Look back along the coast. Mirrored versions count as the same pattern.
        int Previous(int distance)
        {
            if (open is North or South)
                return x >= distance ? patterns[x - distance, y] : 0;
            return y >= distance ? patterns[x, y - distance] : 0;
        }

        int last = Previous(1), secondLast = Previous(2);
        int pattern;
        do
        {
            pattern = random.Next(1, 5);
        } while (pattern == last || pattern == secondLast);
        return pattern;
    }

    private static void PaintShore(ClassicMap map, bool[,] mask, int x, int y, int open, int pattern,
        bool mirror, float detail, float roughness)
    {
        // Read each classic edge from the water inward so it can face any direction.
        const int last = Tile - 1;
        int inset = detail < roughness - 1 ? 1 : 0;
        for (int v = 0; v < Tile; v++)
        for (int u = 0; u < Tile; u++)
        {
            int along = open is North or South ? u : v;
            if (mirror) along = last - along;
            int depth = open switch { North => v, East => last - u, South => last - v, _ => u };
            depth -= inset;
            mask[x * Tile + u, y * Tile + v] = detail >= roughness || depth >= 0 && (pattern switch
            {
                1 => map.TilePixel(new Point(3, 3), along, depth),
                2 => map.TilePixel(new Point(2, 2), last - depth, along),
                3 => map.TilePixel(new Point(1, 3), along, last - depth),
                _ => map.TilePixel(new Point(0, 2), depth, along)
            });
        }
    }

    private static void PaintTile(ClassicMap map, bool[,] mask, int x, int y, int neighbors,
        bool alternate, bool solid)
    {
        // Coordinates in the restored classic map, in tiles. Each pattern has
        // solid connections towards its neighbors and detail on its open sides.
        Point source = neighbors switch
        {
            North => alternate ? new(1, 0) : new(16, 6),
            South => new(1, 0),
            West or East => new(10, 6),
            North | East => alternate ? new(2, 6) : new(0, 3),
            East | South => new(0, 1),
            South | West => new(2, 1),
            West | North => new(10, 2),
            North | South or East | West => alternate ? new(11, 1) : new(8, 6),
            _ => new(1, 1)
        };
        const int last = Tile - 1;
        for (int v = 0; v < Tile; v++)
        for (int u = 0; u < Tile; u++)
        {
            int sx = neighbors == East ? last - u : u;
            int sy = neighbors == North && alternate ? last - v : v;
            if (neighbors == (North | South)) (sx, sy) = (sy, sx);
            mask[x * Tile + u, y * Tile + v] = solid || map.TilePixel(source, sx, sy);
        }
    }
}

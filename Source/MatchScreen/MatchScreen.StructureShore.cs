using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MatchScreen
{
    // Work in whole island pixels, allowing growth beyond the original texture.
    private sealed class StructureShore : IDisposable
    {
        private const int Step = ClassicMap.PixelSize;
        private const int Reach = 4;
        private const int Border = Reach + 2;
        private readonly bool[,] land, grown;
        private readonly HashSet<Point> occupied = [];
        private readonly List<Rectangle> sand = [];
        private Texture2D outline;
        private Color[] outlinePixels;
        private bool outlineDirty = true;
        private IslandSurf coast;
        private bool coastDirty = true;

        public StructureShore(ClassicMap.Terrain terrain)
        {
            int width = terrain.Bounds.Width / Step, height = terrain.Bounds.Height / Step;
            land = new bool[width + 2 * Border, height + 2 * Border];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                land[x + Border, y + Border] = terrain.Pixels[(y * terrain.Bounds.Width + x) * Step].A != 0;
            grown = (bool[,])land.Clone();
        }

        public List<Rectangle> SandFor(ICollection<Point> cells)
        {
            if (occupied.SetEquals(cells)) return sand;
            occupied.Clear();
            occupied.UnionWith(cells);
            outlineDirty = coastDirty = true;
            sand.Clear();
            Array.Copy(land, grown, land.Length);
            foreach (Point cell in cells)
                Grow(cell);

            // Merge neighboring extensions into horizontal strips for SpriteBatch.
            bool IsSand(int x, int y) => !land[x, y] && (grown[x, y] || TrappedWater(x, y));
            int end = land.GetLength(0) - 1;
            for (int y = 1; y < land.GetLength(1) - 1; y++)
            for (int x = 1; x < end; x++)
            {
                if (!IsSand(x, y)) continue;
                int start = x;
                // Include filled water pockets in the outline as well as the sand.
                while (x < end && IsSand(x, y))
                {
                    grown[x, y] = true;
                    x++;
                }
                sand.Add(new Rectangle((start - Border) * Step, (y - Border) * Step, (x - start) * Step, Step));
            }
            return sand;
        }

        public void DrawRaisedCoast(SpriteBatch batch, Vector2 position, float scale, TimeSpan now)
        {
            if (coastDirty)
            {
                // Extend the silhouette down one island pixel so surf meets the foot of the shaded edge.
                coast ??= new IslandSurf(batch.GraphicsDevice, grown.GetLength(0), grown.GetLength(1));
                Color side = ShadedSide(Land);
                coast.Update((x, y) => grown[x, y] || (y > 0 && grown[x, y - 1]),
                    (x, y) => grown[x, y] ? Land : side);
                coastDirty = false;
            }
            coast.Draw(batch, position - new Vector2(Border * Step * scale), Step * scale, (float)now.TotalSeconds);
        }

        public void DrawOutline(SpriteBatch batch, Vector2 position, float scale, Color tint)
        {
            if (outlineDirty)
            {
                outline ??= new Texture2D(batch.GraphicsDevice, grown.GetLength(0) * Step, grown.GetLength(1) * Step);
                outlinePixels ??= new Color[outline.Width * outline.Height];
                FillOutline(outlinePixels);
                outline.SetData(outlinePixels);
                outlineDirty = false;
            }
            batch.Draw(outline, position, null, tint, 0, new Vector2(Border * Step), scale, SpriteEffects.None, 0);
        }

        private void FillOutline(Color[] pixels)
        {
            const int thickness = 2;
            int width = grown.GetLength(0) * Step;
            Array.Clear(pixels);

            // Draw only the exposed sides of each island pixel, inside the shore.
            for (int y = 1; y < grown.GetLength(1) - 1; y++)
            for (int x = 1; x < grown.GetLength(0) - 1; x++)
            {
                if (!grown[x, y]) continue;
                int left = x * Step, top = y * Step;
                if (!grown[x - 1, y]) Fill(left, top, thickness, Step);
                if (!grown[x + 1, y]) Fill(left + Step - thickness, top, thickness, Step);
                if (!grown[x, y - 1]) Fill(left, top, Step, thickness);
                if (!grown[x, y + 1]) Fill(left, top + Step - thickness, Step, thickness);
            }

            void Fill(int x, int y, int w, int h)
            {
                for (int row = y; row < y + h; row++)
                    Array.Fill(pixels, Color.White, row * width + x, w);
            }
        }

        public void Dispose()
        {
            outline?.Dispose();
            coast?.Dispose();
        }

        public IEnumerable<Rectangle> SandInCell(Point cell)
        {
            var bounds = new Rectangle(cell.X * GridSize, cell.Y * GridSize, GridSize, GridSize);
            foreach (Rectangle strip in sand)
            {
                // Strips are stored from top to bottom.
                if (strip.Top >= bounds.Bottom) yield break;
                if (strip.Intersects(bounds))
                    yield return Rectangle.Intersect(strip, bounds);
            }
        }

        private void Grow(Point cell)
        {
            Vector2 center = (cell.ToVector2() + new Vector2(0.5f)) * GridSize / Step;
            for (int y = (int)center.Y - Reach; y <= (int)center.Y + Reach; y++)
            for (int x = (int)center.X - Reach; x <= (int)center.X + Reach; x++)
            {
                int i = x + Border, j = y + Border;
                if (grown[i, j]) continue;

                // Vary the edge by position and widen it where it meets the original coast.
                // Only sample the original land so construction order cannot affect the shape.
                int neighbors = (land[i - 1, j] ? 1 : 0) + (land[i + 1, j] ? 1 : 0)
                    + (land[i, j - 1] ? 1 : 0) + (land[i, j + 1] ? 1 : 0);
                // A minimum radius of 3.2 covers even the corner pixels of an 18-unit cell.
                float radius = 3.5f + 0.3f * MathF.Sin(x * 1.7f + y * 1.3f) + 0.4f * neighbors;
                float distance = Vector2.Distance(center, new Vector2(x + 0.5f, y + 0.5f));
                if (distance <= MathF.Min(radius, Reach + 0.5f))
                    grown[i, j] = true;
            }
        }

        // Fill single-pixel pockets only when the new shore closed them.
        private bool TrappedWater(int x, int y) =>
            grown[x - 1, y] && grown[x + 1, y] && grown[x, y - 1] && grown[x, y + 1] &&
            !(land[x - 1, y] && land[x + 1, y] && land[x, y - 1] && land[x, y + 1]);
    }
}

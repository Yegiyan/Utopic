using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MainMenu
{
    private static readonly Color SunlitSand = new(218, 194, 139);
    private static readonly Color IslandSand = new(194, 170, 122);
    private static readonly Color ShadedSand = new(157, 130, 95);

    // All positions here are in original terrain pixels. Keeping the demo on
    // this grid makes placement and storm damage independent of window size.
    private sealed class HomeIsland : IDisposable
    {
        private const int BuildingSize = 6;
        private const float StormStart = 23, StormDuration = 10;
        public const float Cycle = 50;
        private static readonly UnitKind[] Buildings =
        [
            UnitKind.House, UnitKind.Crop, UnitKind.Crop, UnitKind.House, UnitKind.School,
            UnitKind.Factory, UnitKind.Crop, UnitKind.Hospital, UnitKind.House, UnitKind.Fort,
            UnitKind.Crop, UnitKind.Factory, UnitKind.House, UnitKind.Crop
        ];

        private readonly int width, height;
        private readonly IslandSurf island;
        private readonly Vector2[] sites;
        private readonly Vector2 eastTrack, westTrack;
        private readonly MapLife fish;
        private readonly bool[,] landCells;
        private Rectangle sea;
        private Vector2 origin;
        private float scale;

        public HomeIsland(GraphicsDevice device, ClassicMap map, Texture2D atlas)
        {
            var random = new Random();
            var terrain = IslandGenerator.Generate(map, random, 1, new IslandShapeOptions());
            width = terrain.Bounds.Width / ClassicMap.PixelSize;
            height = terrain.Bounds.Height / ClassicMap.PixelSize;
            const int cell = MatchScreen.GridSize;
            landCells = new bool[(terrain.Bounds.Width + cell - 1) / cell, (terrain.Bounds.Height + cell - 1) / cell];
            for (int y = 0; y < terrain.Bounds.Height; y++)
            for (int x = 0; x < terrain.Bounds.Width; x++)
                if (terrain.Pixels[y * terrain.Bounds.Width + x].A != 0)
                    landCells[x / cell, y / cell] = true;
            fish = new MapLife(atlas, (position, radius) => !MapLife.OverlapsLand(landCells,
                cell * scale / ClassicMap.PixelSize, position - origin, new Vector2(radius)));
            bool Land(int x, int y) => (uint)x < width && (uint)y < height &&
                terrain.Pixels[(y * terrain.Bounds.Width + x) * ClassicMap.PixelSize].A != 0;

            island = new IslandSurf(device, width, height);
            island.Update(Land, (x, y) => !Land(x, y - 1) ? SunlitSand : !Land(x, y + 1) ? ShadedSand : IslandSand);
            var plots = new List<Vector2>();
            for (int y = 4; y <= height - 3; y += 7)
            for (int x = 4; x <= width - 3; x += 7)
            {
                bool clear = true;
                for (int dy = -3; dy < 3 && clear; dy++)
                for (int dx = -3; dx < 3; dx++)
                    if (!Land(x + dx, y + dy)) { clear = false; break; }
                if (clear) plots.Add(new Vector2(x, y));
            }
            sites = plots.ToArray();
            random.Shuffle(sites);
            if (sites.Length > Buildings.Length) Array.Resize(ref sites, Buildings.Length);
            eastTrack = StormTrack(0.32f);
            westTrack = StormTrack(-0.32f);
        }

        // Pick a diagonal through the settlement, even on a narrow peninsula.
        private Vector2 StormTrack(float slope)
        {
            float intercept = width / 2f;
            int best = 0;
            foreach (Vector2 site in sites)
            {
                float start = site.X - slope * site.Y;
                int hits = 0;
                foreach (Vector2 other in sites)
                    if (MathF.Abs(other.X - (start + slope * other.Y)) < 9) hits++;
                if (hits <= best) continue;
                best = hits;
                intercept = start;
            }
            return new Vector2(intercept, slope);
        }

        public void AdvanceFish(float seconds)
        {
            while (seconds > 0)
            {
                float step = Math.Min(0.25f, seconds);
                fish.Update(step);
                seconds -= step;
            }
        }

        private void Layout(Rectangle bounds)
        {
            if (bounds == sea) return;
            bool first = sea.IsEmpty;
            sea = bounds;
            // Reserve the north and south lanes for the fishing boats and leave
            // room for the full hurricane sprite as it enters and exits.
            scale = Math.Min((sea.Width - 64f) / island.Width, (sea.Height - 210f) / island.Height);
            scale = Math.Min(scale, (sea.Height - 8f) / (height + 38));
            origin = sea.Center.ToVector2() - new Vector2(width, height) * (scale / 2);
            if (first)
            {
                fish.Start(new Random(), sea, fishCount: 2, pirateCount: 0, weatherCount: 0);
                AdvanceFish(6); // Let both schools swim in from the edges at launch.
            }
            else fish.Resize(sea);
        }

        public void Draw(SpriteBatch batch, Rectangle bounds, Texture2D icons, Texture2D atlas, float time, float demo,
            float renderScale)
        {
            Layout(bounds);
            island.Draw(batch, origin, scale, time);

            float phase = demo % Cycle;
            var track = demo % (Cycle * 2) < Cycle ? eastTrack : westTrack;
            const int margin = 10;
            float travel = height + 2 * margin;
            for (int i = 0; i < sites.Length; i++)
            {
                Vector2 site = sites[i];
                float built = i < 2 ? 1 : demo - (i - 2) * 1.25f;
                float hit = StormStart + (site.Y + margin) / travel * StormDuration;
                bool damaged = phase >= hit && MathF.Abs(site.X - (track.X + track.Y * site.Y)) < 9;
                if (damaged) built = phase - (35 + i * 0.95f);
                float progress = Math.Clamp(built * 3, 0, 1);
                if (damaged && phase < hit + 0.65f)
                    progress = 1 - (phase - hit) / 0.65f;
                if (progress <= 0) continue;
                Rectangle source = BuildWheel.UnitSprite(Buildings[i]);
                batch.DrawSprite(icons, source, origin + site * scale, new Vector2(scale * BuildingSize * progress),
                    Color.White * progress, renderScale);
            }

            fish.Draw(batch, MapLife.DrawLayer.Fish, renderScale);
            float storm = (phase - StormStart) / StormDuration;
            if (storm < 0 || storm >= 1) return;
            float y = storm * travel - margin;
            float x = Math.Clamp(track.X + track.Y * y, 4, width - 4);
            Vector2 eye = origin + new Vector2(x, y) * scale;
            float opacity = Math.Min(1, 12 * Math.Min(storm, 1 - storm));
            for (int trail = 2; trail >= 0; trail--)
            {
                Rectangle hurricane = MapLife.HurricaneSprite((int)(time * 6) - trail);
                Color tint = trail == 0 ? Color.White : new Color(172, 202, 239) * (0.65f / trail);
                batch.DrawSprite(atlas, hurricane, eye, new Vector2(scale * 17), tint * opacity, renderScale);
            }
        }

        public void Dispose() => island.Dispose();
    }
}

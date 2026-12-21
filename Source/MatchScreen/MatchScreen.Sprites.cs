using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MatchScreen
{
    private const float FishSpriteScale = 0.6875f;

    // Boats and pirates share two clear rows above the mast and one below the hull.
    private static Rectangle BoatBody(Rectangle source) => new(source.X, source.Y + 2, source.Width, 20);

    private void DrawReflections(SpriteBatch batch, float renderScale, float seconds)
    {
        const float waterlineOpacity = 0.44f;

        for (int i = 0; i < settlements.Length; i++)
        {
            foreach (var boat in settlements[i].Boats)
                Reflect(BuildWheel.UnitSprite(boat.Kind, i), boat.Position, TileSize,
                    BuildWheel.BoatEffects(boat.Kind, boat.FacesLeft));
            foreach (var (boat, breakup) in settlements[i].SinkingBoats)
            {
                Rectangle source = BuildWheel.UnitSprite(boat.Kind, i);
                var blocks = buildWheel.BreakupBlocks(raisedAtlas, source, boat: true);
                Reflect(source, boat.Position, TileSize, BuildWheel.BoatEffects(boat.Kind, boat.FacesLeft),
                    breakup.RemainingBlocks(blocks));
            }
        }

        foreach (var actor in life.Actors)
        {
            if (!actor.AtSea || (!actor.Spawned && actor.Breakup == null)) continue;
            var facing = actor.FacesLeft ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            if (actor.Kind == MapLife.Kind.Fish)
                ReflectFish(actor.CurrentSprite, actor.Position, actor.SpriteSize * FishSpriteScale, facing);
            else
                Reflect(actor.CurrentSprite, actor.Position, actor.SpriteSize, facing,
                    actor.Breakup == null ? default : actor.Breakup.RemainingBlocks(life.PirateBlocks));
        }

        void ReflectFish(Rectangle source, Vector2 center, float size, SpriteEffects facing)
        {
            // Mirror each four-row group just below its own shaded edge.
            const int rows = 4, edge = 2;
            Vector2 extent = source.Size.ToVector2() * (size / source.Height);
            Vector2 pixels = Vector2.Round(extent * renderScale);
            Vector2 corner = PixelArt.SpriteCorner(center, pixels, renderScale);
            float unit = pixels.Y / source.Height;
            float depth = MathF.Max(1, MathF.Round(2 * unit));
            float phase = seconds * 3 + center.X * 0.04f + center.Y * 0.08f;
            for (int y = 0; y + rows + edge <= source.Height; y += rows)
            {
                float ripple = MathF.Round(MathF.Sin(phase + y * 0.4f) * unit);
                var strip = new Rectangle(source.X, source.Y + y, source.Width, rows);
                var position = corner + new Vector2(ripple, MathF.Round((y + rows + edge) * unit));
                var scale = new Vector2(pixels.X / strip.Width, depth / rows);
                batch.Draw(atlas, position / renderScale, strip, Color.White * 0.20f,
                    0, Vector2.Zero, scale / renderScale, facing | SpriteEffects.FlipVertically, 0);
            }
        }

        void Reflect(Rectangle source, Vector2 center, float size, SpriteEffects facing,
            ReadOnlySpan<Rectangle> blocks = default)
        {
            Rectangle body = BoatBody(source);
            Vector2 pixels = Vector2.Round(new Vector2(size) * renderScale);
            Vector2 corner = PixelArt.SpriteCorner(center, pixels, renderScale);
            float waterline = corner.Y + MathF.Round(pixels.Y * (body.Bottom - source.Top) / source.Height);
            float phase = seconds * 3 + center.X * 0.04f + center.Y * 0.08f;

            // Fade and ripple the mirrored strips with distance from the waterline.
            const int bands = 5;
            float depth = pixels.Y * 0.5f;
            SpriteEffects mirror = facing | SpriteEffects.FlipVertically;
            for (int i = 0; i < bands; i++)
            {
                float top = MathF.Round(depth * i / bands);
                float bottom = MathF.Round(depth * (i + 1) / bands);
                if (bottom == top) continue;
                float ripple = MathF.Round(MathF.Sin(phase + i * 1.7f) * pixels.X * 0.016f * i);
                int first = body.Bottom - (i + 1) * body.Height / bands;
                int last = body.Bottom - i * body.Height / bands;
                var strip = new Rectangle(body.X, first, body.Width, last - first);
                var position = new Vector2(corner.X + ripple, waterline + top);
                var scale = new Vector2(pixels.X / strip.Width, (bottom - top) / strip.Height);
                Color tint = Color.White * (waterlineOpacity - 0.075f * i);
                if (blocks.IsEmpty)
                {
                    batch.Draw(raisedAtlas, position / renderScale, strip, tint, 0, Vector2.Zero,
                        scale / renderScale, mirror, 0);
                    continue;
                }

                // A block can cross ripple bands. Mirror each surviving portion within its band.
                foreach (var block in blocks)
                {
                    Rectangle piece = block;
                    piece.Offset(source.Location);
                    piece = Rectangle.Intersect(piece, strip);
                    if (piece.IsEmpty) continue;
                    int x = facing == SpriteEffects.FlipHorizontally ? strip.Right - piece.Right : piece.Left - strip.Left;
                    Vector2 offset = new Vector2(x, strip.Bottom - piece.Bottom) * scale;
                    batch.Draw(raisedAtlas, (position + offset) / renderScale, piece, tint, 0, Vector2.Zero,
                        scale / renderScale, mirror, 0);
                }
            }
        }
    }

    // Preserve the atlas coordinates so animation, mirroring and breakup use the
    // same source rectangles in either video mode.
    private static Texture2D CreateRaisedAtlas(Texture2D atlas)
    {
        int stride = atlas.Width;
        var original = new Color[stride * atlas.Height];
        atlas.GetData(original);
        BuildWheel.PrepareUnitPixels(original, stride);
        var pixels = new Color[original.Length];

        foreach (UnitKind kind in Enum.GetValues<UnitKind>())
        {
            if (Settlement.IsBoat(kind))
            {
                for (int i = 0; i < IslandColors.Length; i++)
                    RaiseBoat(BuildWheel.UnitSprite(kind, i));
            }
            else
            {
                // Leave a gap between neighboring buildings, with less height on crops.
                Raise(BuildWheel.UnitSprite(kind), depth: kind == UnitKind.Crop ? 1 : 2, faceHeight: 21, inset: 1);
            }
        }
        Raise(BuildWheel.RebelMask, depth: 2, faceHeight: 21, inset: 1);
        Color darkFace = new(42, 39, 48);
        RaiseBoat(MapLife.PirateSprite, blackFace: darkFace);
        for (int i = 0; i < MapLife.FishFrames; i++)
            Raise(MapLife.FishSprite(i), depth: 2);
        for (int i = 0; i < MapLife.CloudFrames; i++)
        {
            Raise(MapLife.RainSprite(i), depth: 2);
            Raise(MapLife.StormSprite(i), depth: 2, blackFace: darkFace);
        }
        for (int i = 0; i < MapLife.HurricaneFrames; i++)
            Raise(MapLife.HurricaneSprite(i), depth: 4, faceHeight: 60);

        var result = new Texture2D(atlas.GraphicsDevice, stride, atlas.Height);
        result.SetData(pixels);
        return result;

        void RaiseBoat(Rectangle source, Color? blackFace = null)
        {
            // Keep the hull inside the 20 rows used by the sinking animation.
            Raise(BoatBody(source), depth: 2, faceHeight: 18, blackFace: blackFace);
        }

        void Raise(Rectangle source, int depth, int? faceHeight = null, int inset = 0, Color? blackFace = null)
        {
            // Fish and clouds already have clear space below their last visible row.
            int width = source.Width - 2 * inset, height = faceHeight ?? source.Height;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int sx = source.X + (int)((x + 0.5f) * source.Width / width);
                int sy = source.Y + (int)((y + 0.5f) * source.Height / height);
                Color face = original[sy * stride + sx];
                if (face.A == 0) continue;
                Color side = ShadedSide(face);
                if (face == Color.Black) face = blackFace ?? new Color(52, 49, 60);
                int top = (source.Y + y) * stride + source.X + inset + x;
                pixels[top] = face;
                // Later rows cover the shading wherever the silhouette continues.
                for (int i = 1; i <= depth && y + i < source.Height; i++)
                    pixels[top + i * stride] = side;
            }
        }
    }
}

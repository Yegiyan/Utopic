using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

// Cache the whole tide cycle at the island's original pixel resolution.
internal sealed class IslandSurf : IDisposable
{
    private const int Frames = 10, Padding = 2;
    private readonly Texture2D texture;
    private readonly Color[] pixels;
    public int Width { get; }
    public int Height { get; }

    public IslandSurf(GraphicsDevice device, int width, int height)
    {
        Width = width + 2 * Padding;
        Height = height + 2 * Padding;
        texture = new Texture2D(device, Width, Height * Frames);
        pixels = new Color[Width * Height * Frames];
    }

    public void Update(Func<int, int, bool> land, Func<int, int, Color> sand)
    {
        int width = Width - 2 * Padding, height = Height - 2 * Padding;
        bool Land(int x, int y) => (uint)x < width && (uint)y < height && land(x, y);
        Array.Clear(pixels);
        for (int y = -1; y <= height; y++)
        for (int x = -1; x <= width; x++)
        {
            bool solid = Land(x, y);
            if (!solid && !Land(x - 1, y) && !Land(x + 1, y) && !Land(x, y - 1) && !Land(x, y + 1))
                continue;
            Color beach = solid ? sand(x, y) : Color.Transparent;
            int offset = (y + Padding) * Width + x + Padding;
            for (int frame = 0; frame < Frames; frame++)
            {
                if (!solid)
                {
                    float tide = MathF.Sin(frame * MathF.Tau / Frames + x * 0.28f + y * 0.19f);
                    beach = new Color(90, 159, 190) * (0.29f + 0.11f * tide);
                }
                pixels[offset + frame * Width * Height] = beach;
            }
        }
        texture.SetData(pixels);
    }

    public void Draw(SpriteBatch batch, Vector2 origin, float scale, float seconds)
    {
        int frame = (int)(seconds * 3) % Frames;
        batch.Draw(texture, origin - new Vector2(Padding * scale),
            new Rectangle(0, frame * Height, Width, Height),
            Color.White, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
    }

    public static void DrawGlints(SpriteBatch batch, Texture2D pixel, Rectangle water, float time, int glints)
    {
        // Short, staggered glints on the open water.
        for (int i = 0; i < glints; i++)
        {
            int x = water.Left + 10 + (i * 173 + i * i * 11) % (water.Width - 40);
            // Space rows by an irrational fraction of the height so a fixed pixel step
            // can't repeat on just a few rows in smaller map previews.
            float row = (0.5f + i * MathF.Sqrt(2f)) % 1f;
            int y = water.Top + 12 + (int)(row * (water.Height - 24));
            float crest = MathF.Sin(time * 1.7f + i * 4.1f);
            if (crest <= 0) continue;
            int length = 4 + 4 * (int)(crest * 4);
            batch.Draw(pixel, new Rectangle(x, y, length, 3), new Color(68, 114, 169) * (crest * 0.5f));
        }
    }

    public void Dispose() => texture.Dispose();
}

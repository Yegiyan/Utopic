using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed class SpriteBreakup
{
    private const float Duration = 3f;
    // Edges of the original pixel-art blocks in the scaled atlas sprites.
    private static readonly int[] Columns = [0, 3, 7, 10, 13, 16, 20, 23];
    private static readonly int[] LandRows = [0, 3, 7, 10, 13, 16, 20, 23];
    private static readonly int[] BoatRows = [2, 6, 9, 12, 15, 19, 22];
    private Rectangle[] blocks;
    private float elapsed;

    public bool Advance(float seconds)
    {
        elapsed += seconds;
        return elapsed >= Duration;
    }

    public static Rectangle[] ReadBlocks(Texture2D texture, Rectangle source, bool boat)
    {
        var colors = new Color[source.Width * source.Height];
        texture.GetData(0, source, colors, 0, colors.Length);
        int[] rows = boat ? BoatRows : LandRows;
        var visible = new List<Rectangle>();
        for (int row = 0; row < rows.Length - 1; row++)
        for (int column = 0; column < Columns.Length - 1; column++)
        {
            var block = new Rectangle(Columns[column], rows[row],
                Columns[column + 1] - Columns[column], rows[row + 1] - rows[row]);
            if (HasVisiblePixel(block)) visible.Add(block);
        }
        return visible.ToArray();

        bool HasVisiblePixel(Rectangle block)
        {
            for (int y = block.Top; y < block.Bottom; y++)
            for (int x = block.Left; x < block.Right; x++)
                if (colors[y * source.Width + x].A != 0) return true;
            return false;
        }
    }

    // The reflection and sprite share one shuffled order, whichever draws first.
    public ReadOnlySpan<Rectangle> RemainingBlocks(ReadOnlySpan<Rectangle> visibleBlocks)
    {
        if (blocks == null)
        {
            blocks = visibleBlocks.ToArray();
            Random.Shared.Shuffle(blocks);
        }
        int lost = (int)(elapsed * blocks.Length / Duration);
        return blocks.AsSpan(lost);
    }

    public void Draw(SpriteBatch batch, Texture2D texture, Rectangle source, ReadOnlySpan<Rectangle> visibleBlocks,
        Vector2 center, float size, bool facesLeft, Color? tint = null)
    {
        float scale = size / source.Width;
        Vector2 topLeft = center - source.Size.ToVector2() * (scale / 2);
        SpriteEffects flip = facesLeft ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
        foreach (Rectangle block in RemainingBlocks(visibleBlocks))
        {
            Vector2 offset = block.Location.ToVector2();
            if (facesLeft)
                offset.X = source.Width - block.Right;
            Rectangle piece = block;
            piece.Offset(source.Location);
            batch.Draw(texture, topLeft + offset * scale, piece, tint ?? Color.White, 0, Vector2.Zero, scale, flip, 0);
        }
    }
}

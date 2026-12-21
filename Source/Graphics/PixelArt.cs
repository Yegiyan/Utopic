using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal static class PixelArt
{
    // Round the extent once, then place the top left on the render grid.
    // Rounding opposite corners independently can turn a square into a
    // rectangle, or change its size as it moves between pixels.
    public static Vector2 SpriteCorner(Vector2 center, Vector2 pixels, float renderScale) =>
        Vector2.Floor(center * renderScale - pixels / 2 + new Vector2(0.5f));

    public static void DrawSprite(this SpriteBatch batch, Texture2D texture, Rectangle source,
        Vector2 center, Vector2 size, Color tint, float renderScale, SpriteEffects effects = SpriteEffects.None)
    {
        Vector2 pixels = Vector2.Round(size * renderScale);
        Vector2 corner = SpriteCorner(center, pixels, renderScale);
        batch.Draw(texture, corner / renderScale, source, tint, 0, Vector2.Zero,
            pixels / (source.Size.ToVector2() * renderScale), effects, 0);
    }
}

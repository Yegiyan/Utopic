using System;
using Microsoft.Xna.Framework;

namespace Utopic;

internal readonly record struct DisplayLayout(Point Resolution, Point SceneSize, Rectangle Output, float Scale)
{
    public int Width => Scale > 0 ? (int)MathF.Round(SceneSize.X / Scale) : 0;
    public int Top => (int)MathF.Round((SceneSize.Y - MatchScreen.Height * Scale) / 2);

    // At fractional scales (especially 3:2), pixel centers can fall exactly
    // between texels. Resolve ties consistently across both triangles of a quad.
    private float SampleOffset => Scale == MathF.Truncate(Scale) ? 0 : 1f / 128;
    public Matrix Transform => Matrix.CreateScale(Scale, Scale, 1) *
        Matrix.CreateTranslation(SampleOffset, Top + SampleOffset, 0);

    public static DisplayLayout Fit(Point display, Point? fullscreenResolution)
    {
        Point resolution = fullscreenResolution ?? display;
        if (display.X <= 0 || display.Y <= 0 || resolution.X <= 0 || resolution.Y <= 0)
            return default;

        // Letterbox extreme window shapes during resizing. Otherwise a one-pixel
        // high window could request a texture hundreds of thousands of pixels wide.
        Point size = new(Math.Min(resolution.X, 4 * resolution.Y), Math.Min(resolution.Y, 2 * resolution.X));

        double zoom = Math.Min((double)display.X / size.X, (double)display.Y / size.Y);
        int w = Math.Max(1, (int)Math.Round(size.X * zoom));
        int h = Math.Max(1, (int)Math.Round(size.Y * zoom));
        Rectangle output = new((display.X - w) / 2, (display.Y - h) / 2, w, h);

        // Snap sprites to real output pixels in windows and native fullscreen.
        // Only a different fullscreen resolution needs a separate render grid.
        double fit = Math.Min((double)size.X / MatchScreen.MinimumWidth, (double)size.Y / MatchScreen.Height);
        if (size == output.Size)
            return new DisplayLayout(resolution, size, output, (float)fit);

        int scale = (int)Math.Ceiling(fit);
        int width = (int)Math.Round(size.X / fit);
        Point scene = new(width * scale, (int)Math.Round(size.Y * scale / fit));
        return new DisplayLayout(resolution, scene, output, scale);
    }

    public Vector2 ToLayout(Vector2 point) => new(
        (point.X - Output.X) * SceneSize.X / Output.Width / Scale,
        ((point.Y - Output.Y) * SceneSize.Y / Output.Height - Top) / Scale);

    public Rectangle ToScene(Rectangle area)
    {
        // Round both edges with the same transform used to draw the map.
        float scale = Scale, offset = SampleOffset;
        int Edge(int value) => (int)MathF.Ceiling(value * scale + offset - 0.5f);
        int left = Edge(area.Left), top = Edge(area.Top);
        int right = area.Right == Width ? SceneSize.X : Edge(area.Right);
        return new Rectangle(left, top + Top, right - left, Edge(area.Bottom) - top);
    }
}

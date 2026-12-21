using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MainMenu
{
    private const int KeyRowHeight = 38;

    public static Rectangle PadKeyboardBounds(Screen screen, int width, int field, MatchOptions options, PadKeyboard keys)
    {
        if (width <= 0) return Rectangle.Empty;
        Rectangle input = screen switch
        {
            Screen.Network => NetworkBounds(width, field),
            Screen.BotOptions => BotSeedBounds(BotRow(width, field / BotFieldsPerRow(options), options), options),
            _ when LocalName(field) => LocalBounds(width, LocalPlayerIndex(field)).Name,
            _ when field == SeedIndex => SeedBounds(width),
            _ => LeftFooterBounds(width)
        };
        int w = keys.Columns(0) <= 4 ? 320 : 492;
        int h = keys.RowCount * KeyRowHeight + 46;
        int left = Math.Clamp(input.Center.X - w / 2, 8, width - w - 8);
        int top = input.Bottom + 2;
        if (top + h > MatchScreen.Height - 6) top = input.Top - h - 2;
        return new Rectangle(left, top, w, h);
    }

    public void DrawPadKeyboard(SpriteBatch batch, Rectangle panel, PadKeyboard keys)
    {
        DrawHomePlate(batch, panel, HomeAccent, PanelFill, HomeEdge);
        for (int row = 0; row < keys.RowCount; row++)
        {
            int count = keys.Columns(row);
            int span = panel.Width - 20;
            for (int column = 0; column < count; column++)
            {
                int left = column * span / count;
                int right = (column + 1) * span / count;
                Rectangle key = new(panel.Left + 12 + left, panel.Top + 10 + row * KeyRowHeight,
                    right - left - 4, KeyRowHeight - 2);
                bool selected = keys.Row == row && keys.Column == column;
                DrawMenuTab(batch, key, keys.Label(row, column), selected, selected, maxScale: 1.25f);
            }
        }
        const string hint = "A TYPE   X DEL   B CLOSE   START DONE";
        float scale = Math.Min(1f, (panel.Width - 24) / smallFont.MeasureString(hint).X);
        DrawCentered(batch, smallFont, hint, panel.Center.X, panel.Bottom - 30, HomeAccent, scale);
    }
}

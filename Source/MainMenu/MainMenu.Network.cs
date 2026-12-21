using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MainMenu
{
    public const int NetworkName = 0, HostGame = 1, NetworkAddress = 2, NetworkCode = 3, JoinGame = 4, NetworkBack = 5;

    private static Rectangle NetworkBounds(int width, int field)
    {
        int center = width / 2;
        return field switch
        {
            NetworkName => new(center - 286, 124, 572, 52),
            HostGame => new(center - 286, 186, 572, 56),
            NetworkAddress => new(center - 286, 344, 572, 52),
            NetworkCode => new(center - 286, 406, 572, 52),
            JoinGame => new(center - 286, 468, 572, 56),
            _ => new(center - 125, 627, 250, 56)
        };
    }

    public static int HitNetwork(int width, Vector2 pointer)
    {
        for (int i = 0; i <= NetworkBack; i++)
            if (NetworkBounds(width, i).Contains(pointer)) return i;
        return -1;
    }

    public void DrawNetwork(SpriteBatch batch, int width, Vector2 pointer, int focus, int editing, int caret,
        int anchor, bool showCaret, float time, string name, string address, string code, string status)
    {
        int center = width / 2;
        int highlight = focus >= 0 ? focus : HitNetwork(width, pointer);
        DrawSetupWater(batch, width, time, "NETWORK PLAY");
        DrawHomePanel(batch, new Rectangle(center - 310, 72, 620, 192), "LAN OR INTERNET");
        DrawHomePanel(batch, new Rectangle(center - 310, 282, 620, 278), "JOIN A MATCH");
        void Field(int id, string label, string text, string hint) =>
            DrawTextField(batch, NetworkBounds(width, id), pointer, highlight == id, label, text,
                editing == id ? caret : -1, anchor, showCaret, hint);
        Field(NetworkName, "YOUR NAME", name, "PLAYER");
        DrawHomeButton(batch, NetworkBounds(width, HostGame), MenuAction.Play, "HOST MATCH", true, highlight == HostGame);
        Field(NetworkAddress, "HOST ADDRESS", address, "IP or hostname, or paste the entire invite");
        Field(NetworkCode, "INVITE CODE", code, "From the host's lobby");
        DrawHomeButton(batch, NetworkBounds(width, JoinGame), null, "JOIN MATCH", true, highlight == JoinGame);
        NetworkLine(batch, status.Length == 0 ? "Each player needs their own computer and the same game version." : status,
            center, 583, status.Length == 0 ? HomeAccent : VictoryGold);
        DrawHomeButton(batch, NetworkBounds(width, NetworkBack), MenuAction.Back, "BACK", true, highlight == NetworkBack);
        DrawVersion(batch, width);
    }

    private void NetworkLine(SpriteBatch batch, string text, int center, int y, Color tint, float scale = 1f) =>
        DrawCentered(batch, smallFont, text, center, y, tint, Math.Min(scale, 596 / Math.Max(1, smallFont.MeasureString(text).X)));
}

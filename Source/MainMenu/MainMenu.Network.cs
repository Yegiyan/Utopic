using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MainMenu
{
    public const int NetworkName = 0, HostOnline = 1, HostLan = 2, NetworkAddress = 3, NetworkCode = 4,
        JoinGame = 5, NetworkBack = 6;

    private static Rectangle NetworkBounds(int width, int field)
    {
        int center = width / 2;
        return field switch
        {
            NetworkName => new(center - 286, 128, 572, 46),
            HostOnline => new(center - 286, 254, 280, 56),
            HostLan => new(center + 6, 254, 280, 56),
            NetworkAddress => new(center - 286, 390, 572, 52),
            NetworkCode => new(center - 286, 452, 572, 52),
            JoinGame => new(center - 286, 514, 572, 56),
            _ => new(center - 125, 636, 250, 56)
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
        DrawHomePanel(batch, new Rectangle(center - 310, 80, 620, 114), "USERNAME");
        DrawHomePanel(batch, new Rectangle(center - 310, 206, 620, 124), "HOST A MATCH");
        DrawHomePanel(batch, new Rectangle(center - 310, 342, 620, 248), "JOIN A MATCH");
        void Field(int id, string label, string text, string hint) =>
            DrawTextField(batch, NetworkBounds(width, id), pointer, highlight == id, label, text,
                editing == id ? caret : -1, anchor, showCaret, hint);
        Field(NetworkName, null, name, "Enter your name before hosting or joining");
        DrawHomeButton(batch, NetworkBounds(width, HostOnline), null, "HOST ONLINE", true, highlight == HostOnline);
        DrawHomeButton(batch, NetworkBounds(width, HostLan), null, "HOST LAN", true, highlight == HostLan);
        Field(NetworkAddress, "HOST ADDRESS", address, "IP or hostname, or paste the entire invite");
        Field(NetworkCode, "INVITE CODE", code, "From the host's lobby (case-sensitive)");
        DrawHomeButton(batch, NetworkBounds(width, JoinGame), null, "JOIN MATCH", true, highlight == JoinGame);
        string hint = highlight switch
        {
            HostOnline => "Requests a temporary router port with UPnP when you open the lobby.",
            HostLan => "For players on the same network. Leaves router settings alone.",
            _ => "Each player needs their own computer and the same game version."
        };
        NetworkLine(batch, status.Length == 0 ? hint : status,
            center, 606, status.Length == 0 ? HomeAccent : VictoryGold);
        DrawHomeButton(batch, NetworkBounds(width, NetworkBack), MenuAction.Back, "BACK", true, highlight == NetworkBack);
        DrawVersion(batch, width);
    }

    private void NetworkLine(SpriteBatch batch, string text, int center, int y, Color tint, float scale = 1f) =>
        DrawCentered(batch, smallFont, text, center, y, tint, Math.Min(scale, 596 / Math.Max(1, smallFont.MeasureString(text).X)));
}

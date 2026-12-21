using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MainMenu
{
    public const int LobbyBack = 0, FirstIsland = 1, RandomChoice = FirstIsland + GameBindings.PlayerCount,
        CopyOnline = RandomChoice + 1, CopyLan = CopyOnline + 1, LobbyMouse = CopyLan + 1,
        StartNetworkMatch = LobbyMouse + 1;

    private readonly struct LobbyLayout
    {
        public readonly Rectangle Players, Actions, Setup, Map, Back, Online, Lan, Start, MouseToggle;
        public int MutatorTop => Map.Bottom + 224;

        public LobbyLayout(int width, NetworkSession session)
        {
            var left = SetupColumn(width, false);
            Players = new Rectangle(left.X, left.Y, left.Width, 276);
            Actions = new Rectangle(left.X, Players.Bottom + 12, left.Width, left.Bottom - Players.Bottom - 12);
            Setup = SetupColumn(width, true);
            Setup.Height = SetupFooterTop + 56 - Setup.Top;
            Map = new Rectangle(Setup.X + PanelInset + 10, Setup.Top + 58, Setup.Width - 2 * PanelInset - 20, 140);
            int half = (left.Width - 12) / 2;
            Back = session.Room == null ? new Rectangle(width / 2 - 110, SetupFooterTop, 220, 56) :
                session.IsHost ? new Rectangle(left.X, SetupFooterTop, half, 56) :
                new Rectangle(left.Center.X - 110, SetupFooterTop, 220, 56);
            Start = new Rectangle(left.Right - half, SetupFooterTop, half, 56);
            int columns = session.Internet == null ? 2 : 3;
            int column = (left.Width - 2 * PanelInset + 8) / columns - 8;
            int x = left.Left + PanelInset;
            if (session.Internet != null)
            {
                Online = new Rectangle(x, Actions.Top + 128, column, 47);
                x = Online.Right + 8;
            }
            Lan = new Rectangle(x, Actions.Top + 128, column, 47);
            MouseToggle = session.IsHost ? new Rectangle(Lan.Right + 8, Lan.Top, column, Lan.Height) :
                new Rectangle(Actions.Center.X - 130, Lan.Top, 260, Lan.Height);
        }

        public Rectangle IslandButton(int index, int count)
        {
            int stride = (Actions.Width - 2 * PanelInset + 8) / (count + 1);
            return new Rectangle(Actions.Left + PanelInset + stride * index, Actions.Top + 49, stride - 8, 73);
        }

        public int HitTest(MatchScreen match, NetworkSession session, Vector2 pointer)
        {
            if (Back.Contains(pointer)) return LobbyBack;
            if (session.Phase != SessionPhase.Lobby) return -1;
            if (session.IsHost)
            {
                if (Online.Contains(pointer)) return CopyOnline;
                if (Lan.Contains(pointer)) return CopyLan;
                if (Start.Contains(pointer)) return StartNetworkMatch;
                if (MouseToggle.Contains(pointer)) return LobbyMouse;
            }

            var room = session.Room;
            if (room.Watching) return -1;
            if (IslandButton(room.IslandCount, room.IslandCount).Contains(pointer)) return RandomChoice;
            int island = match.PreviewIslandAt(room.Setup.Width, Map, session.Options, pointer);
            for (int i = 0; i < room.IslandCount; i++)
                if ((room.Available(i) || !session.IsHost && room.Island == i) &&
                    (island == i || IslandButton(i, room.IslandCount).Contains(pointer)))
                    return FirstIsland + i;
            return -1;
        }
    }

    public static int HitLobby(MatchScreen match, int width, NetworkSession session, Vector2 pointer) =>
        new LobbyLayout(width, session).HitTest(match, session, pointer);

    private void LobbyLine(SpriteBatch batch, Rectangle area, string text, int y, Color tint, float scale = 1f) =>
        DrawCentered(batch, smallFont, text, area.Center.X, y, tint,
            Math.Min(scale, area.Width / Math.Max(1, smallFont.MeasureString(text).X)));

    public void DrawLobby(SpriteBatch batch, MatchScreen match, int width, Vector2 pointer, int focus, float time,
        NetworkSession session, string status)
    {
        DrawSetupWater(batch, width, time, "NETWORK LOBBY");
        var layout = new LobbyLayout(width, session);
        int highlight = focus >= 0 ? focus : layout.HitTest(match, session, pointer);
        if (session.Room == null)
            DrawHeading(batch, "CONNECTING...", width / 2, 312, 1.5f);
        else
        {
            DrawLobbyPlayers(batch, layout.Players, session, status);
            DrawIslandChoices(batch, layout, session, highlight);
            DrawLobbySetup(batch, match, layout, session, pointer, time, highlight);
        }
        DrawHomeButton(batch, layout.Back, MenuAction.Back, session.Room == null ? "CANCEL" : "LEAVE LOBBY",
            true, highlight == LobbyBack);
    }

    private void DrawLobbyPlayers(SpriteBatch batch, Rectangle panel, NetworkSession session, string status)
    {
        DrawHomePanel(batch, panel, "PLAYERS");
        var room = session.Room;
        int stride = 180 / room.OccupiedRows, rowIndex = 0;
        for (int i = 0; i < room.Roster.Length; i++)
        {
            if (room.IsEmpty(i)) continue;
            var (name, island) = room.Roster[i];
            bool local = i == room.LocalSeat;
            bool observer = room.IsObserver(i);
            bool bot = !observer && room.Setup.Seats[i].Player < 0;
            Color tint = island >= 0 ? MatchScreen.IslandColor(island) : local ? VictoryGold : Muted;
            var row = new Rectangle(panel.Left + PanelInset, panel.Top + 49 + rowIndex++ * stride,
                panel.Width - 2 * PanelInset, stride - 5);
            batch.Draw(pixel, row, local ? new Color(48, 79, 156) : PanelFill);
            if (local) batch.Draw(pixel, new Rectangle(row.X, row.Y, 4, row.Height), VictoryGold);
            // Stack the role under the name when a full 15-character name would be squeezed.
            bool compact = row.Width < 450;
            int labelWidth = compact ? 108 : 110 + (row.Width - 450) / 4;
            var id = new Rectangle(row.Right - labelWidth, row.Y, labelWidth - 6, row.Height);
            int roleWidth = compact ? 0 : labelWidth;
            var player = new Rectangle(row.Left + 42, row.Y, id.Left - roleWidth - row.Left - 48, row.Height);
            var role = compact ? player : new Rectangle(id.X - roleWidth, row.Y, roleWidth - 6, row.Height);
            int y = row.Center.Y - 8;
            DrawPlayerFace(batch, player, tint, observer ? LocalRole.Observer : bot ? LocalRole.Bot : name == null ? LocalRole.Off : LocalRole.Player, false);
            LobbyLine(batch, player, name ?? "WAITING...", compact ? y - 8 : y, name == null ? Muted : Text);
            string label = i == room.HostSeat ? bot ? "HOST BOT" : "HOST" : bot ? "BOT" : observer ? "GUEST" : "PLAYER";
            LobbyLine(batch, role, local ? label + " (YOU)" : label, compact ? y + 9 : y, local ? VictoryGold : HomeAccent);
            string choice = island switch
            {
                Lobby.Observer => "OBSERVER",
                Lobby.RandomIsland => "RANDOM",
                Lobby.Unassigned => name == null ? "-" : "CHOOSING...",
                _ => $"ISLAND {island + 1}"
            };
            LobbyLine(batch, id, choice, y, tint);
        }

        string hint = session.Phase == SessionPhase.Loading ? "LOADING MATCH..." :
            session.IslandTaken ? "ISLAND TAKEN - CHOOSE ANOTHER" :
            !room.Watching && room.Island == Lobby.Unassigned ? "CHOOSE YOUR ISLAND" :
            !room.Full ? "WAITING FOR PLAYERS" : !room.Ready ? "WAITING FOR ISLAND CHOICES" :
            session.IsHost ? "ALL PLAYERS READY" : "WAITING FOR HOST TO START";
        panel.Inflate(-PanelInset, 0);
        LobbyLine(batch, panel, status.Length == 0 ? hint : status, panel.Bottom - 38, VictoryGold);
    }

    private void DrawIslandChoices(SpriteBatch batch, LobbyLayout layout, NetworkSession session, int highlight)
    {
        var room = session.Room;
        var panel = layout.Actions;
        DrawHomePanel(batch, panel, room.Watching ? "ISLANDS" : "CHOOSE ISLAND");
        for (int i = 0; i <= room.IslandCount; i++)
        {
            bool random = i == room.IslandCount;
            bool yours = room.Island == (random ? Lobby.RandomIsland : i);
            bool open = !room.Watching && (random || room.Available(i));
            bool focus = highlight == (random ? RandomChoice : FirstIsland + i) && (yours || open);
            Color tint = random ? HomeAccent : MatchScreen.IslandColor(i);
            var face = DrawHomePlate(batch, layout.IslandButton(i, room.IslandCount),
                focus ? Text : yours ? VictoryGold : open ? tint : PanelBorder,
                yours ? VictoryGold : focus ? new Color(51, 80, 156) : open ? HomeFace : PanelFill, PanelFill);
            int owner = room.Owner(i);
            string state = random ? "RANDOM" : yours ? "YOURS" : owner < 0 || room.IsEmpty(owner) ? "OPEN" :
                room.Setup.Seats[owner].Player == -1 ? room.Watching ? "BOT" : "SWAP" :
                owner == room.HostSeat ? "HOST" : "TAKEN";
            DrawCentered(batch, largeFont, random ? "?" : (i + 1).ToString(), face.Center.X, face.Center.Y - 24,
                yours ? PanelFill : tint);
            LobbyLine(batch, face, state, face.Center.Y + 7, yours ? PanelFill : open ? Text : Muted);
        }
        panel.Inflate(-PanelInset, 0);
        DrawLobbyMouseInput(batch, layout.MouseToggle, room.AllowMouseInput, session.IsHost, highlight == LobbyMouse);
        if (session.IsHost)
        {
            var online = session.Internet?.Current;
            if (online != null)
                DrawHomeButton(batch, layout.Online, null, "COPY ONLINE", online.Address != null, highlight == CopyOnline);
            DrawHomeButton(batch, layout.Lan, null, "COPY LAN", true, highlight == CopyLan, smallLabel: online != null);
            DrawHomeButton(batch, layout.Start, session.CanStart ? MenuAction.Play : null, "START MATCH",
                session.CanStart, session.CanStart && highlight == StartNetworkMatch);
            if (online != null)
                LobbyLine(batch, panel, online.Address == null ? online.Message : $"{online.Message}    {online.Address}",
                    panel.Top + 180, online.Address == null ? VictoryGold : HomeAccent);
            int y = panel.Top + (online == null ? 185 : 198);
            LobbyLine(batch, panel, $"LAN    {session.Address}", y, HomeAccent);
            LobbyLine(batch, panel, session.Code, y + 18, VictoryGold);
        }
        else
        {
            LobbyLine(batch, panel, room.Watching ? "You are observing this match." :
                "Pick an open island or swap with a bot.", panel.Top + 186, Text);
            if (!room.Watching) LobbyLine(batch, panel, "Select your choice again to release it.", panel.Top + 206, HomeAccent);
        }
    }

    private void DrawLobbyMouseInput(SpriteBatch batch, Rectangle bounds, bool enabled, bool host, bool focused)
    {
        focused &= host;
        var toggle = DrawHomePlate(batch, bounds, focused ? Text : host ? HomeEdge : PanelBorder,
            focused ? HomeFace : PanelFill, PanelFill);
        bool compact = toggle.Width < 210;
        var labelArea = new Rectangle(toggle.Left + 5, toggle.Top, toggle.Width - (compact ? 69 : 117), toggle.Height);
        LobbyLine(batch, labelArea, toggle.Width < 180 ? "MOUSE" : "MOUSE INPUT", toggle.Center.Y - 7,
            focused ? VictoryGold : host ? Text : Muted);
        DrawToggle(batch, toggle.Right - 58, toggle.Center.Y, enabled, showState: !compact);
    }

    private void DrawLobbySetup(SpriteBatch batch, MatchScreen match, LobbyLayout layout, NetworkSession session,
        Vector2 pointer, float time, int highlight)
    {
        var panel = layout.Setup;
        var room = session.Room;
        var options = session.Options;
        DrawHomePanel(batch, panel, "MATCH SETUP");
        var water = layout.Map;
        water.Inflate(10, 10);
        batch.Draw(pixel, water, PanelFill);
        water.Inflate(-4, -4);
        DrawWater(batch, water, time, 22);
        match.DrawPreview(batch, room.Setup.Width, layout.Map, options, room, highlight - FirstIsland);

        panel.Inflate(-PanelInset, 0);
        int columnWidth = (panel.Width - 8) / 2;
        Rectangle Cell(int col, int y, int h) => new(panel.Left + col * (columnWidth + 8), y, columnWidth, h);
        int seedY = layout.Map.Bottom + 21;
        LobbyLine(batch, Cell(0, seedY, 20), room.Setup.Classic ? "CLASSIC ISLANDS" : "GENERATED ISLANDS", seedY, HomeAccent);
        LobbyLine(batch, Cell(1, seedY, 20), "SEED  " + room.Setup.Seed, seedY, Text);

        void Setting(int col, int row, string label, string value, Color? color = null)
        {
            var bounds = Cell(col, seedY + 24 + row * 22, 20);
            batch.Draw(pixel, bounds, PanelFill);
            DrawLobbyPair(batch, bounds, label, value, Text, color ?? VictoryGold);
        }
        for (int i = MatchOptions.IslandCountIndex; i < MatchOptions.Count; i++)
        {
            string unit = i == MatchOptions.RoundLengthIndex ? " SEC" : i == MatchOptions.RoundCountIndex ?
                options.RoundCount == 1 ? " ROUND" : " ROUNDS" : "";
            string label = MatchOptions.Label(i);
            if (columnWidth < 218 && i == MatchOptions.RoundCountIndex) label = "TERM";
            Setting(0, i - MatchOptions.IslandCountIndex, label, options.DisplayValue(i) + unit);
        }
        for (int i = 0; i < IslandShapeOptions.Count; i++)
            Setting(1, i, IslandShapeOptions.Label(i), room.Setup.Classic ? "-" : options.IslandShape.DisplayValue(i));
        Setting(1, 4, "BOT SPEED", options.BotCount == 0 ? "-" : options.DecisionPace.ToString().ToUpperInvariant());
        for (int i = 0; i < options.BotCount; i++)
        {
            int slot = options.BotIsland(i);
            int island = room.Roster[slot].Island;
            var bot = room.Setup.Seats[slot];
            string strategy = bot.Strategy.ToString().ToUpperInvariant();
            string number = island == Lobby.RandomIsland ? "?" : (island + 1).ToString();
            Setting(1, i + 5, $"#{number}  {strategy}", $"SEED {bot.Seed}",
                island == Lobby.RandomIsland ? HomeAccent : MatchScreen.IslandColor(island));
        }

        int headerY = layout.MutatorTop;
        string description = "";
        for (int col = 0; col < 2; col++)
        {
            Color accent = col == 0 ? new Color(130, 245, 184) : new Color(255, 164, 143);
            LobbyLine(batch, Cell(col, headerY, 20), col == 0 ? "HELPFUL MUTATORS" : "HARMFUL MUTATORS", headerY, accent);
            int first = col == 0 ? 0 : MatchOptions.HelpfulCount;
            int end = col == 0 ? MatchOptions.HelpfulCount : options.Mutators.Length;
            for (int i = first; i < end; i++)
            {
                var rule = options.Mutators[i];
                var bounds = Cell(col, headerY + 22 + (i - first) * 18, 17);
                bool hovered = bounds.Contains(pointer);
                if (hovered) description = rule.Description;
                batch.Draw(pixel, bounds, hovered ? new Color(48, 79, 156) : PanelFill);
                DrawLobbyPair(batch, bounds, rule.Label, rule.Enabled ? "ON" : "OFF",
                    rule.Enabled || hovered ? Text : Muted, rule.Enabled ? accent : Muted);
            }
        }
        if (highlight == LobbyMouse)
            description = "Allow mouse controls for all players";
        else if (highlight == CopyOnline && session.Internet != null)
            description = session.Internet.Current switch
            {
                { Address: not null } => "Share this invite privately with players on other networks.",
                { Checking: true } => "Looking for a connection. You can already invite LAN players.",
                _ => $"Another player can host, or forward TCP {NetworkInvite.DefaultPort} manually."
            };
        else if (highlight == CopyLan)
            description = "Share this invite privately with players on your local network.";
        else if (highlight == RandomChoice)
            description = "Draw from open and bot islands at match start";
        if (description.Length > 0) LobbyLine(batch, panel, description, panel.Bottom - 30, Text);
    }

    private void DrawLobbyPair(SpriteBatch batch, Rectangle bounds, string label, string value, Color ink, Color accent)
    {
        float labelWidth = smallFont.MeasureString(label).X;
        float valueWidth = smallFont.MeasureString(value).X;
        float scale = Math.Min(1, (bounds.Width - 20) / (labelWidth + valueWidth));
        int y = bounds.Center.Y - (int)(7 * scale);
        batch.DrawString(smallFont, label, new Vector2(bounds.Left + 6, y), ink, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
        batch.DrawString(smallFont, value, new Vector2(bounds.Right - 6 - valueWidth * scale, y), accent,
            0, Vector2.Zero, scale, SpriteEffects.None, 0);
    }
}

using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MainMenu
{
    public static int FirstLocalField => StartIndex + 1;
    private const int FieldsPerPlayer = 4;
    public static int LocalPlayerIndex(int field) => (field - FirstLocalField) / FieldsPerPlayer;
    public static bool LocalFace(int field) => field >= FirstLocalField && (field - FirstLocalField) % FieldsPerPlayer == 0;
    public static bool LocalName(int field) => field >= FirstLocalField && (field - FirstLocalField) % FieldsPerPlayer == 1;
    public static bool LocalDropdown(int field) => field >= FirstLocalField && (field - FirstLocalField) % FieldsPerPlayer == 2;

    private readonly System.Collections.Generic.List<(string Label, int Value)> playerChoices = new();
    private int listPlayer, listCursor;
    public bool PlayerListOpen => playerChoices.Count > 0;

    public void OpenPlayerList(int player, MatchOptions options, PadInput[] pads)
    {
        listPlayer = player;
        playerChoices.Clear();
        if (options.Role(player) == LocalRole.Bot)
        {
            foreach (var strategy in Enum.GetValues<BotStrategy>())
                if (strategy != BotStrategy.Off)
                    playerChoices.Add((strategy.ToString().ToUpperInvariant(), (int)strategy));
            listCursor = (int)options.Strategy(options.IslandForPlayer(player));
        }
        else if (options.UsesControls(player) && options.Device(player) != MatchOptions.AnyInput)
        {
            for (int d = MatchOptions.Keyboard; d < pads.Length; d++)
                if (options.DeviceAvailable(player, d) &&
                    (d < GameBindings.PlayerCount || pads[d].Slot.HasValue || d == options.Device(player)))
                    playerChoices.Add((MatchOptions.DeviceLabel(d), d));
            listCursor = playerChoices.FindIndex(item => item.Value == options.Device(player));
        }
    }

    public void ClosePlayerList() => playerChoices.Clear();

    private Rectangle PlayerListItem(int width, int i)
    {
        Rectangle item = LocalBounds(width, listPlayer).Device;
        int top = item.Bottom;
        item.Height = Math.Min(item.Height, (700 - top) / playerChoices.Count);
        item.Y = top + i * item.Height;
        return item;
    }

    public void UpdatePlayerList(int width, Vector2 pointer, bool moved, bool clicked, int step, bool confirm, MatchOptions options)
    {
        if (clicked || moved)
        {
            int hover = -1;
            for (int i = 0; i < playerChoices.Count; i++)
                if (PlayerListItem(width, i).Contains(pointer)) hover = i;
            if (hover >= 0) listCursor = hover;
            else if (clicked) { ClosePlayerList(); return; }
        }
        listCursor = (listCursor + step + playerChoices.Count) % playerChoices.Count;
        if (!confirm && !clicked) return;
        int value = playerChoices[listCursor].Value;
        if (options.Role(listPlayer) == LocalRole.Bot) options.SetPersonality(listPlayer, (BotStrategy)value);
        else options.SetDevice(listPlayer, value);
        ClosePlayerList();
    }

    private void DrawPlayerList(SpriteBatch batch, int width)
    {
        for (int i = 0; i < playerChoices.Count; i++)
            DrawMenuTab(batch, PlayerListItem(width, i), playerChoices[i].Label, i == listCursor, false,
                maxScale: .85f, sideInset: 15);
    }

    private static int NextPlayerField(int index, int direction, MatchOptions options)
    {
        int end = FirstLocalField + FieldsPerPlayer * GameBindings.PlayerCount;
        if (index == MatchOptions.IslandCountIndex) index = end;
        while (true)
        {
            index += direction;
            if (index < FirstLocalField) return StartIndex;
            if (index >= end) return MatchOptions.IslandCountIndex;
            if (SelectablePlayerField(index, options)) return index;
        }
    }

    private static bool SelectablePlayerField(int index, MatchOptions options)
    {
        int p = LocalPlayerIndex(index);
        if (LocalFace(index)) return options.CanChangeRole(p);
        if (LocalName(index)) return options.ActivePlayer(p) && (!options.NetworkSetup || p == 0);
        if (LocalDropdown(index)) return options.Role(p) == LocalRole.Bot ||
            options.UsesControls(p) && options.Device(p) != MatchOptions.AnyInput;
        return options.IslandForPlayer(p) >= 0;
    }

    private static (Rectangle Name, Rectangle Device, Rectangle Island) LocalBounds(int width, int player)
    {
        Rectangle row = PlayerRow(width, player);
        int deviceWidth = Math.Clamp(row.Width / 4, 96, 128);
        Rectangle island = new(row.Right - 106, row.Top, 106, row.Height);
        Rectangle device = new(island.Left - 6 - deviceWidth, row.Top, deviceWidth, row.Height);
        int nameLeft = row.Left + FaceSize + 6;
        Rectangle name = new(nameLeft, row.Top, device.Left - nameLeft - 6, row.Height);
        return (name, device, island);
    }

    private static (int Index, int Direction) HitTestPlayers(int width, Vector2 pointer, MatchOptions options)
    {
        for (int p = 0; p < GameBindings.PlayerCount; p++)
        {
            int index = FirstLocalField + p * FieldsPerPlayer;
            var (name, device, island) = LocalBounds(width, p);
            if (FaceBounds(name).Contains(pointer) && SelectablePlayerField(index, options)) return (index, 1);
            if (options.Role(p) == LocalRole.Off) continue;
            if (name.Contains(pointer) && SelectablePlayerField(index + 1, options)) return (index + 1, 0);
            if (device.Contains(pointer) && SelectablePlayerField(index + 2, options)) return (index + 2, 1);
            if (SelectablePlayerField(index + 3, options) && island.Contains(pointer))
                return (index + 3, pointer.X < island.Center.X ? -1 : 1);
        }
        return (-1, 0);
    }

    public string InputProblem(MatchOptions options, PadInput[] pads)
    {
        if (!options.Multiplayer) return null;
        if (options.PlayerCount + options.BotCount == 0) return "ADD A PLAYER OR BOT";
        if (options.NetworkSetup) return options.HasRemoteSeat ? null : "ADD A REMOTE PLAYER OR OBSERVER";
        for (int p = 0; p < GameBindings.PlayerCount; p++)
        {
            int device = options.Device(p);
            if (device >= 0 && pads[device].Slot == null) return $"P{p + 1}  CONNECT GAMEPAD {device + 1}";
            if (device == MatchOptions.Keyboard && !options.AllowMouseInput && !Bindings.ReadyForMatch(p))
                return $"P{p + 1}  SET KEYS IN CONTROLS";
        }
        return null;
    }

    private const int FaceSize = 24;
    private static Rectangle FaceBounds(Rectangle name) =>
        new(name.Left - 6 - FaceSize, name.Center.Y - FaceSize / 2 - 3, FaceSize, FaceSize);

    private void DrawPlayerFace(SpriteBatch batch, Rectangle name, Color tint, LocalRole role, bool active, bool pressed = false)
    {
        Rectangle face = FaceBounds(name);
        void Block(int left, int top, int w, int h, Color color) =>
            batch.Draw(pixel, new Rectangle(face.X + left, face.Y + top, w, h), color);

        batch.Draw(pixel, face, pressed ? VictoryGold : active ? Text : role == LocalRole.Off ? HomeEdge : tint);
        Block(2, 2, FaceSize - 4, FaceSize - 4, active ? new Color(51, 80, 156) : PanelFill);
        if (role == LocalRole.Player)
        {
            // Stepped cheeks and a smile.
            Block(8, 4, 8, 16, tint);
            Block(6, 6, 12, 12, tint);
            Block(4, 8, 16, 8, tint);
            Block(8, 8, 2, 3, PanelFill);
            Block(14, 8, 2, 3, PanelFill);
            Block(7, 13, 2, 2, PanelFill);
            Block(15, 13, 2, 2, PanelFill);
            Block(9, 15, 6, 2, PanelFill);
        }
        else if (role == LocalRole.Bot)
        {
            // Antenna, earpieces, visor and grille.
            Block(10, 4, 4, 2, tint);
            Block(11, 6, 2, 2, tint);
            Block(3, 11, 18, 5, tint);
            Block(5, 8, 14, 11, tint);
            Block(7, 10, 10, 5, PanelFill);
            Block(8, 11, 2, 3, tint);
            Block(14, 11, 2, 3, tint);
            for (int i = 8; i <= 14; i += 3) Block(i, 16, 2, 2, PanelFill);
        }
        else if (role == LocalRole.Observer)
        {
            Block(4, 10, 16, 4, tint);
            Block(6, 8, 12, 8, tint);
            Block(9, 6, 6, 12, tint);
            Block(9, 9, 6, 6, PanelFill);
            Block(10, 10, 2, 2, Text);
        }
        else Block(8, 11, 8, 2, Muted);
    }

    private void DrawLocalPlayers(SpriteBatch batch, int width, MatchOptions options, Vector2 pointer,
        int focus, int pressedDirection, int editing, int caret, int anchor, bool showCaret, PadInput[] pads)
    {
        int highlight = PlayerListOpen ? FirstLocalField + listPlayer * FieldsPerPlayer + 2 :
            focus >= 0 ? focus : HitTestPlayers(width, pointer, options).Index;
        for (int p = 0; p < GameBindings.PlayerCount; p++)
        {
            var (name, device, island) = LocalBounds(width, p);
            int index = FirstLocalField + p * FieldsPerPlayer;
            LocalRole role = options.Role(p);
            int id = options.IslandForPlayer(p);
            Color tint = role == LocalRole.Off ? Muted : role == LocalRole.Observer ? HomeAccent :
                options.RandomAt(id) ? VictoryGold : MatchScreen.IslandColor(id);
            int y = name.Center.Y - 10;
            DrawPlayerFace(batch, name, tint, role, highlight == index, focus == index && pressedDirection != 0);
            if (role == LocalRole.Off)
            {
                bool enabled = options.CanChangeRole(p);
                DrawCentered(batch, smallFont, "CLOSED", name.Center.X, y, enabled ? Muted : PanelBorder);
                if (!enabled)
                {
                    batch.Draw(pixel, FaceBounds(name), PanelFill * 0.7f);
                    LobbyLine(batch, island, "NO ISLAND", y, PanelBorder);
                }
                continue;
            }
            string label = role == LocalRole.Bot ? options.Strategy(id).ToString().ToUpperInvariant() :
                options.NetworkSetup ? p == 0 ? "HOST" : "REMOTE" :
                MatchOptions.DeviceLabel(options.Device(p));
            bool locked = options.Device(p) == MatchOptions.AnyInput;
            DrawMenuTab(batch, device, label, false, highlight == index + 2, maxScale: .85f, sideInset: locked ? 4 : 15);
            if (!locked)
                for (int line = 0; line < 4; line++)
                    batch.Draw(pixel, new Rectangle(device.Right - 15 + line, device.Center.Y - 2 + line, 7 - 2 * line, 1), Text);
            if (role == LocalRole.Observer)
            {
                LobbyLine(batch, name, "OBSERVER", y, HomeAccent);
                LobbyLine(batch, island, "NO ISLAND", y, Muted);
                continue;
            }
            if (role == LocalRole.Bot)
                LobbyLine(batch, name, options.NetworkSetup && p == 0 ? "HOST BOT" : "BOT", y, Color.White);
            else if (options.NetworkSetup && p > 0)
                DrawCentered(batch, smallFont, "OPEN", name.Center.X, y, HomeAccent);
            else
            {
                bool edit = editing == index + 1;
                DrawTextField(batch, name, pointer, highlight == index + 1, null,
                    edit ? options.PlayerName(p) : options.DisplayPlayerName(p), edit ? caret : -1, anchor, showCaret);
            }
            if (highlight == index + 3) batch.Draw(pixel, island, new Color(51, 80, 156));
            DrawSteppers(batch, new Rectangle(island.Left, island.Top, island.Height, island.Height),
                new Rectangle(island.Right - island.Height, island.Top, island.Height, island.Height),
                pointer, focus == index + 3 ? pressedDirection : 0, arrows: true, arrowStep: 2);
            string number = options.IslandLabel(p);
            var digit = headingGlyphs[number[0]];
            int numberY = island.Center.Y - 4 - digit.Cropping.Y - digit.BoundsInTexture.Height / 2;
            DrawCentered(batch, largeFont, number, island.Center.X, numberY, tint);
        }

        Rectangle panel = SetupColumn(width, false);
        string problem = InputProblem(options, pads);
        string hint = "SELECT FACE FOR PLAYER / BOT / CLOSED";
        if (options.NetworkSetup)
            hint = highlight == FirstLocalField ? "HOST   PLAYER / BOT / OBSERVER" :
                LocalFace(highlight) && options.ObserverOnly(LocalPlayerIndex(highlight)) ?
                "NO FREE ISLAND   OBSERVER / CLOSED" : "REMOTE   PLAYER / BOT / OBSERVER / CLOSED";
        if (highlight >= FirstLocalField && !LocalFace(highlight) && !LocalDropdown(highlight) && !LocalName(highlight))
            hint = "? PICKS A RANDOM ISLAND AT MATCH START";
        if (LocalName(highlight)) hint = "SELECT NAME TO EDIT";
        if (LocalDropdown(highlight))
            hint = options.Role(LocalPlayerIndex(highlight)) == LocalRole.Bot ? "SELECT BOT PERSONALITY" : "SELECT INPUT DEVICE";
        if (problem != null) hint = problem;
        if (LocalName(editing)) hint = "ENTER TO FINISH";
        float scale = Math.Min(1f, (panel.Width - 2 * PanelInset) / smallFont.MeasureString(hint).X);
        DrawCentered(batch, smallFont, hint, panel.Center.X, panel.Top + PlayersHeight - 32,
            problem == null ? HomeAccent : VictoryGold, scale);
    }
}

using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal enum Screen { Menu, Play, Network, Lobby, Setup, Mutators, BotOptions, Match, About, Settings, HowToPlay, Paused, MatchResults, FinalMap, MatchHistory, Replay }
internal enum MenuAction
{
    Play, LocalPlay, NetworkPlay, About, Settings, Exit, Fullscreen, Back, Volume, HowToPlay, General, Units, Weather, Resume, LeaveMatch,
    Gamepad, GameplayVolume, WeatherVolume, InterfaceVolume, RoundOverVolume,
    Video, Audio, Controls, Resolution, RebelColors, IsometricIslands, Keyboard, Controller, ControlPlayer, BindKey, ResetKeys,
    ResultsScore, ResultsGold, ResultsCensus, ViewMap, ReturnToResults, MatchHistory, Update
}

internal sealed partial class MainMenu(Texture2D atlas, ClassicMap classicMap, SpriteFont largeFont, SpriteFont smallFont,
    GraphicsDevice device, GameSettings settings) : IDisposable
{
    private static readonly MenuAction[] HomeActions =
        [MenuAction.Play, MenuAction.HowToPlay, MenuAction.Settings, MenuAction.About, MenuAction.MatchHistory, MenuAction.Exit, MenuAction.Update];
    private static readonly MenuAction[] PlayActions = [MenuAction.LocalPlay, MenuAction.NetworkPlay, MenuAction.Back];
    private static readonly MenuAction[] PauseActions =
        [MenuAction.Resume, MenuAction.HowToPlay, MenuAction.Settings, MenuAction.LeaveMatch];
    private static readonly MenuAction[] GuideActions =
        [MenuAction.General, MenuAction.Units, MenuAction.Weather, MenuAction.Gamepad, MenuAction.Back];
    private static readonly MenuAction[] AboutActions = [MenuAction.Back];
    private static readonly MenuAction[] FinalMapActions = [MenuAction.ReturnToResults];
    private static readonly MenuAction[] SettingsTabs = [MenuAction.Video, MenuAction.Audio, MenuAction.Controls];
    private static readonly MenuAction[] VideoActions =
        [.. SettingsTabs, MenuAction.Resolution, MenuAction.Fullscreen, MenuAction.IsometricIslands,
            MenuAction.RebelColors, MenuAction.Back];
    private static MenuAction[] ControlActions(int count) =>
        [.. SettingsTabs, MenuAction.Keyboard, MenuAction.Controller,
            .. System.Linq.Enumerable.Repeat(MenuAction.ControlPlayer, GameBindings.PlayerCount),
            .. System.Linq.Enumerable.Repeat(MenuAction.BindKey, count),
            MenuAction.ResetKeys, MenuAction.Back];
    private static readonly MenuAction[] KeyboardActions = ControlActions(GameBindings.SlotCount);
    private static readonly MenuAction[] ControllerActions = ControlActions(PadBindings.SlotCount);
    private static readonly MenuAction[] AudioActions =
    [
        .. SettingsTabs, MenuAction.Volume, MenuAction.GameplayVolume, MenuAction.WeatherVolume,
        MenuAction.InterfaceVolume, MenuAction.RoundOverVolume, MenuAction.Back
    ];
    private static readonly Color Text = new(243, 242, 231);
    private static readonly Color Muted = new(174, 181, 208);
    private static readonly Color PanelBorder = new(74, 78, 136);
    private static readonly Color PanelFill = new(22, 24, 54);
    private readonly Texture2D pixel = CreatePixel(device);
    private readonly Texture2D homeTitle = CreateHomeTitle(device);
    private readonly HomeIsland homeIsland = new(device, classicMap, atlas);
    private readonly Texture2D unitIcons = BuildWheel.CreateUnitIcons(atlas);
    private readonly System.Collections.Generic.Dictionary<char, SpriteFont.Glyph> headingGlyphs = largeFont.GetGlyphs();

    public DisplayLayout Layout { get; set; }
    public GameUpdater Updates { get; } = new(Utopic.GameVersion);

    public ReadOnlySpan<MenuAction> Actions(Screen screen) => screen switch
    {
        Screen.Menu => Updates.Available ? HomeActions : HomeActions.AsSpan(..^1),
        Screen.Play => PlayActions,
        Screen.Paused => PauseActions,
        Screen.About => AboutActions,
        Screen.Settings => SettingsPage switch
        {
            MenuAction.Audio => AudioActions,
            MenuAction.Controls => EditingController ? ControllerActions : KeyboardActions,
            _ => VideoActions
        },
        Screen.HowToPlay => GuideActions,
        Screen.MatchResults => ResultsActions,
        Screen.FinalMap => FinalMapActions,
        _ => ReadOnlySpan<MenuAction>.Empty
    };

    private Rectangle ButtonBounds(int width, int index, Screen screen)
    {
        MenuAction action = Actions(screen)[index];
        if (UsesMenuControls(screen))
        {
            Rectangle column = MenuColumn(width);
            if (action is MenuAction.LocalPlay or MenuAction.NetworkPlay)
                return PlayRow(DetailPanel(column, screen), index);
            if (screen == Screen.Settings && action != MenuAction.Back)
                return SettingsBounds(DetailPanel(column, screen), index);
            if (screen == Screen.HowToPlay && action != MenuAction.Back)
                return GuideTab(DetailPanel(column, screen), index);
            int inset = Math.Min(column.Width / 20, (column.Width - 320) / 2);
            const int gap = 8, stride = MenuButtonHeight + gap;
            // Leave the original buttons in place when the background check finishes.
            int rows = MenuRoot == Screen.Menu ? HomeActions.Length - 1 : PauseActions.Length;
            int top = column.Center.Y - (rows * stride - gap) / 2;
            int y = action == MenuAction.Back ? DetailPanel(column, screen).Bottom + BackGap : top + index * stride;
            if (action == MenuAction.Update) y += 16;
            return new Rectangle(column.Left + inset, y, column.Width - 2 * inset, MenuButtonHeight);
        }
        if (screen == Screen.MatchResults)
            return ResultsButtonBounds(width, action);
        return new Rectangle(width - 224, 8, 200, 42); // Final map
    }

    public int HitTest(Screen screen, int width, Vector2 pointer)
    {
        if (IsDetailPage(screen) && DetailTravel < 1)
            return DetailTravel >= 0.5f && DetailBounds(width).Button.Contains(pointer) ? Actions(screen).Length - 1 : -1;
        if (screen == MenuRoot && detailProgress > 0)
        {
            // The returning button passes over other actions as the panel closes.
            var (panel, button) = DetailBounds(width);
            if (MenuButtonsHidden) return -1;
            if (button.Contains(pointer)) return DetailIndex;
            if (panel.Contains(pointer)) return -1;
        }

        for (int i = 0; i < Actions(screen).Length; i++)
            if (ButtonBounds(width, i, screen).Contains(pointer))
                return i;

        return -1;
    }

    private const int SetupFooterTop = 636;
    private const int TextFieldInset = 12;
    private const int PanelInset = 16;
    private const int ColumnGap = 20;

    private static Rectangle SetupColumn(int width, bool right)
    {
        int size = Math.Min(560, (width - 32 - ColumnGap) / 2);
        int x = width / 2 + (right ? ColumnGap / 2 : -size - ColumnGap / 2);
        return new Rectangle(x, 90, size, 532);
    }

    private const int PlayersHeight = 236;
    private const int RulesTop = 90 + PlayersHeight + 10;

    private static Rectangle PlayerRow(int width, int player)
    {
        Rectangle panel = SetupColumn(width, false);
        return new Rectangle(panel.Left + PanelInset, panel.Top + 50 + player * 37, panel.Width - 2 * PanelInset, 32);
    }

    private static Rectangle OptionBounds(int width, int index, bool multiplayer)
    {
        Rectangle panel = SetupColumn(width, false);
        int left = panel.Left + PanelInset, size = panel.Width - 2 * PanelInset;
        if (multiplayer)
        {
            if (index < MatchOptions.IslandCountIndex) return PlayerRow(width, index);
            if (index == MatchOptions.Count + 1) return LeftFooterBounds(width);
            return new Rectangle(left, RulesTop + 46 + (index - MatchOptions.IslandCountIndex) * 32, size, 30);
        }

        int row = index == MatchOptions.PlayerIslandIndex ? 0 : index - 1;
        return new Rectangle(left, 144 + row * 46, size, 42);
    }

    private static Rectangle IslandRow(int width, int top, int height)
    {
        Rectangle panel = SetupColumn(width, true);
        return new Rectangle(panel.Left + PanelInset, top, panel.Width - 2 * PanelInset, height);
    }

    private static Rectangle SliderBounds(int width, int index) => IslandRow(width, 417 + index * 47, 44);
    private static Rectangle GenerateBounds(int width)
    {
        Rectangle row = IslandRow(width, 144, 52);
        int size = Math.Min(158, row.Width / 3);
        return new Rectangle(row.Right - size, row.Top, size, row.Height);
    }

    private static Rectangle SeedBounds(int width)
    {
        Rectangle row = IslandRow(width, 144, 52);
        row.Width -= GenerateBounds(width).Width + 10;
        return row;
    }

    private static Rectangle PreviewBounds(int width) => IslandRow(width, 204, 202);
    private static Rectangle ClassicBounds(int width, int index)
    {
        Rectangle preview = PreviewBounds(width);
        return new Rectangle(preview.Right - 158, preview.Top + 10 + index * 40, 148, 36);
    }

    private static Rectangle BackBounds(int width)
    {
        Rectangle panel = SetupColumn(width, false);
        return new Rectangle(panel.Left, SetupFooterTop, Math.Min(184, panel.Width * 2 / 5), 56);
    }

    private static Rectangle LeftFooterBounds(int width)
    {
        int left = BackBounds(width).Right + 12;
        return new Rectangle(left, SetupFooterTop, SetupColumn(width, false).Right - left, 56);
    }

    private static Rectangle BotOptionsBounds(int width)
    {
        Rectangle panel = SetupColumn(width, true);
        return new Rectangle(panel.Left, SetupFooterTop, (panel.Width - 12) * 47 / 100, 56);
    }

    private static Rectangle StartBounds(int width)
    {
        int left = BotOptionsBounds(width).Right + 12;
        return new Rectangle(left, SetupFooterTop, SetupColumn(width, true).Right - left, 56);
    }

    private static Rectangle StepperBounds(Rectangle row, bool plus)
    {
        int size = Math.Min(row.Height, 40);
        int x = row.Right - (plus ? size : Math.Clamp(row.Width - 186, 156, 184));
        return new Rectangle(x, row.Center.Y - size / 2, size, size);
    }

    private static Rectangle MinusBounds(Rectangle row) => StepperBounds(row, false);
    private static Rectangle PlusBounds(Rectangle row) => StepperBounds(row, true);

    public static (AudioChannel Channel, string Label)? VolumeControl(MenuAction action) => action switch
    {
        MenuAction.Volume => (AudioChannel.Master, "MASTER VOLUME"),
        MenuAction.GameplayVolume => (AudioChannel.Gameplay, "GAMEPLAY SOUNDS"),
        MenuAction.WeatherVolume => (AudioChannel.Weather, "WEATHER SOUNDS"),
        MenuAction.InterfaceVolume => (AudioChannel.Interface, "UI SOUNDS"),
        MenuAction.RoundOverVolume => (AudioChannel.RoundOver, "ROUND OVER SOUND"),
        _ => null
    };

    private static Rectangle SliderTrack(Rectangle row) => new(row.Left + 12, row.Bottom - 16, row.Width - 24, 8);

    public static bool IsSliderTrackHovered(int width, int index, Vector2 pointer)
        => IsTrackHovered(SliderTrack(SliderBounds(width, index)), pointer);

    public bool IsVolumeTrackHovered(int width, int index, Vector2 pointer)
        => IsTrackHovered(SliderTrack(ButtonBounds(width, index, Screen.Settings)), pointer);

    private static bool IsTrackHovered(Rectangle track, Vector2 pointer)
    {
        track.Inflate(8, 5);
        return track.Contains(pointer);
    }

    public static float SliderPosition(int width, int index, float pointerX)
        => TrackPosition(SliderTrack(SliderBounds(width, index)), pointerX);

    public int VolumeAt(int width, int index, float pointerX)
        => (int)MathF.Round(100 * Math.Clamp(TrackPosition(SliderTrack(ButtonBounds(width, index, Screen.Settings)), pointerX), 0, 1));

    private static float TrackPosition(Rectangle track, float pointerX)
        => (pointerX - track.Left) / track.Width;

    public static int MouseInputIndex => MatchOptions.TotalCount;
    public static int MutatorsIndex => MouseInputIndex + 1;
    public static int SeedIndex => MutatorsIndex + 1;
    public static int GenerateIndex => SeedIndex + 1;
    public static int ClassicIndex => GenerateIndex + 1;
    public static int BackIndex => ClassicIndex + 2; // Solo play offers both classic islands.
    public static int PlayerNameIndex => BackIndex + 1;
    public static int BotOptionsIndex => PlayerNameIndex + 1;
    public static int StartIndex => BotOptionsIndex + 1;

    public static int NextSetupIndex(int selected, int direction, MatchOptions options)
    {
        // Visit the seed and visible preview buttons between the rules and the shape sliders.
        int lastPreview = GenerateIndex + options.ClassicButtonCount;
        if (options.Multiplayer)
        {
            if (selected >= FirstLocalField || selected == StartIndex && direction > 0 ||
                selected == MatchOptions.IslandCountIndex && direction < 0)
                return NextPlayerField(selected, direction, options);
            if (selected == BackIndex && direction > 0) return MutatorsIndex;
            if (selected == MutatorsIndex) return direction > 0 ? BotOptionsIndex : BackIndex;
            if (selected == BotOptionsIndex && direction < 0) return MutatorsIndex;
            if (selected == SeedIndex && direction < 0) return MatchOptions.Count - 1;
        }
        else
        {
            if (selected == MatchOptions.PlayerIslandIndex && direction > 0) return MatchOptions.IslandCountIndex;
            if (selected == MatchOptions.IslandCountIndex && direction < 0) return MatchOptions.PlayerIslandIndex;
        }
        if (direction > 0)
        {
            if (selected == MatchOptions.Count - 1)
                return options.Multiplayer ? SeedIndex : options.Observing ? MutatorsIndex : MouseInputIndex;
            if (selected == lastPreview) return options.UsesClassicIslands ? BackIndex : MatchOptions.Count;
            if (selected == MouseInputIndex - 1) return BackIndex;
        }
        else
        {
            if (selected == MouseInputIndex || selected == MutatorsIndex && options.Observing)
                return MatchOptions.Count - 1;
            if (selected == MatchOptions.Count) return lastPreview;
            if (selected == BackIndex) return options.UsesClassicIslands ? lastPreview : MouseInputIndex - 1;
        }
        return (selected + StartIndex + 1 + direction) % (StartIndex + 1);
    }

    public static (int Index, int Direction) HitTestSetup(int width, Vector2 pointer, MatchOptions options)
    {
        if (options.Multiplayer)
        {
            var hit = HitTestPlayers(width, pointer, options);
            if (hit.Index >= 0) return hit;
        }
        if (!options.Multiplayer && !options.Observing && OptionBounds(width, MatchOptions.Count, false).Contains(pointer))
            return (MouseInputIndex, 0);
        for (int i = options.Multiplayer ? MatchOptions.IslandCountIndex : 0; i < MatchOptions.Count; i++)
        {
            if (!options.Multiplayer && i == MatchOptions.SecondPlayerIslandIndex) continue;
            Rectangle row = OptionBounds(width, i, options.Multiplayer);
            if (row.Contains(pointer))
            {
                int direction = MinusBounds(row).Contains(pointer) ? -1 :
                    PlusBounds(row).Contains(pointer) ? 1 : 0;
                return (i, direction);
            }
        }

        if (OptionBounds(width, MatchOptions.Count + 1, options.Multiplayer).Contains(pointer))
            return (MutatorsIndex, 0);

        if (!options.UsesClassicIslands)
        {
            for (int i = 0; i < IslandShapeOptions.Count; i++)
                if (SliderBounds(width, i).Contains(pointer))
                    return (MatchOptions.Count + i, 0);
        }

        if (SeedBounds(width).Contains(pointer))
            return (SeedIndex, 0);
        if (GenerateBounds(width).Contains(pointer))
            return (GenerateIndex, 0);
        for (int i = 0; i < options.ClassicButtonCount; i++)
            if (ClassicBounds(width, i).Contains(pointer))
                return (ClassicIndex + i, 0);
        if (BackBounds(width).Contains(pointer))
            return (BackIndex, 0);
        if (!options.Multiplayer && LeftFooterBounds(width).Contains(pointer))
            return (PlayerNameIndex, 0);
        if (BotOptionsBounds(width).Contains(pointer))
            return (BotOptionsIndex, 0);
        if (StartBounds(width).Contains(pointer))
            return (StartIndex, 0);
        return (-1, 0);
    }

    private void DrawSetupWater(SpriteBatch batch, int width, float time, string title, int titleY = 45)
    {
        DrawWater(batch, HomePanel(width), time);
        int center = width / 2;
        const float scale = 1.5f;
        int offset = (int)(largeFont.MeasureString(title).X * scale / 2) + 52;
        batch.Draw(pixel, new Rectangle(center - offset, titleY - 23, 2 * offset, 48), HomeWater);
        DrawCentered(batch, largeFont, title, center + 5, titleY - 17, new Color(32, 32, 32), scale);
        DrawCentered(batch, largeFont, title, center + 3, titleY - 19, new Color(144, 144, 144), scale);
        DrawCentered(batch, largeFont, title, center, titleY - 22, Color.White, scale);
        for (int side = -1; side <= 1; side += 2)
        {
            int x = center + side * offset;
            int y = titleY + (int)MathF.Round(2 * MathF.Sin(time * 2 + side));
            for (int i = 0; i < 3; i++)
            {
                int wake = 22 - 6 * i;
                int drift = (int)(time * 12) % 12;
                batch.Draw(pixel, new Rectangle(x + side * (34 + i * 25 + drift) - wake / 2, y + 10 + i % 2 * 4,
                    wake, 3), HomeAccent * (0.8f - i * 0.2f));
            }
            DrawBoat(batch, side < 0 ? fishingBoat : MapLife.PirateSprite, new Vector2(x, y), side < 0, 1);
        }
    }

    private void DrawRuleIcon(SpriteBatch batch, int index, Point center, Color tint)
    {
        ReadOnlySpan<ushort> rows = index switch
        {
            MatchOptions.PlayerIslandIndex or MatchOptions.SecondPlayerIslandIndex => [0b011111000, 0b011111110, 0b011111110, 0b011000110, 0b010000000, 0b010000000, 0b111100000], // Flag
            MatchOptions.IslandCountIndex => [0b001011100, 0b011110010, 0b100101000, 0b000010000, 0b001111100, 0b011111110, 0b111111111], // Island
            3 => [0b000000000, 0b000111100, 0b101111110, 0b111111011, 0b101111110, 0b000111100, 0b000000000], // Fish
            4 => [0b001111100, 0b011111110, 0b110010011, 0b110010011, 0b011101110, 0b001111100, 0b001010100], // Pirate
            5 => [0b000111000, 0b001111100, 0b011111110, 0b111111111, 0b000000000, 0b001010100, 0b010101000], // Rain
            6 => [0b000111000, 0b001101100, 0b011010110, 0b011010110, 0b011010110, 0b001101100, 0b000111000], // Gold
            7 => [0b001000100, 0b111111111, 0b100000001, 0b111111111, 0b101010101, 0b100000001, 0b111111111], // Calendar
            8 => [0b001111100, 0b010010010, 0b100010001, 0b100011101, 0b100000001, 0b010000010, 0b001111100], // Clock
            _ => []
        };
        DrawPixelIcon(batch, rows, center, tint);
    }

    private void DrawSetupPreview(SpriteBatch batch, MatchScreen match, int width, Vector2 pointer, int focus,
        MatchOptions options, float time)
    {
        Rectangle preview = PreviewBounds(width);
        batch.Draw(pixel, preview, PanelFill);
        preview.Inflate(-4, -4);
        DrawWater(batch, preview, time, 22);
        Rectangle map = preview;
        map.Inflate(-8, -8);
        if (options.IslandCount == 1)
            map.Width = ClassicBounds(width, 0).Left - map.Left - 6;
        else if (options.ClassicButtonCount > 0)
        {
            int inset = ClassicBounds(width, 0).Bottom + 4 - map.Top;
            map.Y += inset;
            map.Height -= inset;
        }
        match.DrawPreview(batch, width, map, options);
        for (int i = 0; i < options.ClassicButtonCount; i++)
        {
            Rectangle bounds = ClassicBounds(width, i);
            DrawSetupKey(batch, bounds, options.ClassicButtonLabel(i), bounds.Contains(pointer) || focus == ClassicIndex + i);
        }
    }

    private void DrawSetupKey(SpriteBatch batch, Rectangle bounds, string label, bool active)
    {
        Rectangle face = DrawHomePlate(batch, bounds, active ? Text : HomeEdge,
            active ? new Color(51, 80, 156) : HomeFace, PanelFill);
        float scale = Math.Min(1.25f, (face.Width - 12) / smallFont.MeasureString(label).X);
        DrawCentered(batch, smallFont, label, face.Center.X, face.Center.Y - (int)(7 * scale),
            active ? VictoryGold : Text, scale);
    }

    public void DrawSetup(SpriteBatch batch, MatchScreen match, int width, Vector2 pointer, int focus, int pressedDirection,
        MatchOptions options, int editedField, int caret, int anchor, bool showCaret, float time, PadInput[] pads, bool hostOnline)
    {
        string title = options.NetworkSetup ? (hostOnline ? "HOST ONLINE" : "HOST LAN") :
            options.Multiplayer ? "LOCAL PLAY" : "MATCH SETUP";
        DrawSetupWater(batch, width, time, title);
        Rectangle rules = SetupColumn(width, false);
        if (options.Multiplayer)
        {
            DrawHomePanel(batch, new Rectangle(rules.X, rules.Y, rules.Width, PlayersHeight), "PLAYERS");
            rules.Height = rules.Bottom - RulesTop;
            rules.Y = RulesTop;
            DrawLocalPlayers(batch, width, options, pointer, focus, pressedDirection, editedField, caret, anchor, showCaret, pads);
        }
        DrawHomePanel(batch, rules, "MATCH RULES");
        DrawHomePanel(batch, SetupColumn(width, true), "ISLAND SHAPE");

        if (!options.Multiplayer)
        {
            Rectangle mouseRow = OptionBounds(width, MatchOptions.Count, false);
            if (options.Observing)
                DrawCentered(batch, smallFont, "SPECTATOR MOUSE ON", mouseRow.Center.X, mouseRow.Center.Y - 7, Muted);
            else
                DrawVideoToggle(batch, mouseRow, "MOUSE INPUT", options.AllowMouseInput,
                    focus >= 0 ? focus == MouseInputIndex : mouseRow.Contains(pointer));
        }

        for (int i = options.Multiplayer ? MatchOptions.IslandCountIndex : 0; i < MatchOptions.Count; i++)
        {
            if (!options.Multiplayer && i == MatchOptions.SecondPlayerIslandIndex) continue;
            Rectangle row = OptionBounds(width, i, options.Multiplayer);
            bool active = focus >= 0 ? i == focus : row.Contains(pointer);
            if (active)
                batch.Draw(pixel, row, new Color(51, 80, 156));
            if (i > 0 && !(options.Multiplayer && i == MatchOptions.IslandCountIndex))
            {
                int thickness = options.Multiplayer ? 1 : 2;
                batch.Draw(pixel, new Rectangle(row.X, row.Y - 2 * thickness, row.Width, thickness), HomeEdge * 0.35f);
            }
            int y = row.Center.Y - 2;
            DrawRuleIcon(batch, i, new Point(row.Left + 20, y), active ? VictoryGold : HomeAccent);
            Rectangle minus = MinusBounds(row);
            Rectangle plus = PlusBounds(row);
            bool player = i < MatchOptions.IslandCountIndex;
            string label = MatchOptions.Label(i);
            float scale = options.Multiplayer || row.Width < 410 ? 1f : 1.25f;
            scale = Math.Min(scale, (minus.Left - row.X - 48) / smallFont.MeasureString(label).X);
            batch.DrawString(smallFont, label, new Vector2(row.X + 44, y - (int)(7 * scale)),
                active ? VictoryGold : Text, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
            int valueX = (minus.Right + plus.Left) / 2;
            if (player && options.Observing)
            {
                var eye = new Point(valueX, y - 2);
                DrawPixelIcon(batch,
                    [0b000111000, 0b011111110, 0b111111111, 0b111111111, 0b111111111, 0b011111110, 0b000111000],
                    eye, Color.White);
                DrawPixelIcon(batch,
                    [0b000000000, 0b000111000, 0b001111100, 0b001111100, 0b001111100, 0b000111000, 0b000000000],
                    eye, Color.Silver);
                batch.Draw(pixel, new Rectangle(eye.X - 4, eye.Y - 4, 9, 9), new Color(32, 32, 32));
                batch.Draw(pixel, new Rectangle(eye.X - 4, eye.Y - 4, 3, 3), Color.White);
            }
            else
            {
                Color valueColor = player ? MatchScreen.IslandColor(options.IslandForPlayer(i)) : Text;
                string value = options.DisplayValue(i);
                float valueScale = Math.Min(options.Multiplayer ? 0.8f : 1, (plus.Left - minus.Right - 10) / largeFont.MeasureString(value).X);
                DrawCentered(batch, largeFont, value, valueX, y - 2 - (int)(13 * valueScale), valueColor, valueScale);
            }
            DrawSteppers(batch, minus, plus, pointer, focus == i ? pressedDirection : 0, arrows: player);
        }

        DrawSetupPreview(batch, match, width, pointer, focus, options, time);
        for (int i = 0; i < IslandShapeOptions.Count; i++)
        {
            Rectangle row = SliderBounds(width, i);
            bool active = !options.UsesClassicIslands &&
                (focus == MatchOptions.Count + i || IsSliderTrackHovered(width, i, pointer));
            DrawHomeSlider(batch, row, IslandShapeOptions.Label(i), options.IslandShape.Position(i),
                options.IslandShape.DisplayValue(i), active, markCenter: true,
                pressed: focus == MatchOptions.Count + i && pressedDirection != 0);
            if (options.UsesClassicIslands)
                batch.Draw(pixel, row, HomeFace * 0.58f);
        }

        bool editingSeed = editedField == SeedIndex;
        DrawTextField(batch, SeedBounds(width), pointer, focus == SeedIndex, "MAP SEED",
            editingSeed ? options.Seed : options.VisibleMapSeed, editingSeed ? caret : -1, anchor, showCaret,
            options.UsesClassicIslands && !editingSeed ? "CLASSIC" : "");
        if (!options.Multiplayer)
        {
            bool editingName = editedField == PlayerNameIndex;
            DrawTextField(batch, LeftFooterBounds(width), pointer, focus == PlayerNameIndex, "USERNAME",
                editingName ? options.PlayerName(0) : options.PlayerName(0).Trim(), editingName ? caret : -1, anchor, showCaret,
                MatchOptions.DefaultPlayerName);
        }
        Rectangle generate = GenerateBounds(width);
        DrawSetupKey(batch, generate, "GENERATE", generate.Contains(pointer) || focus == GenerateIndex);
        void ActionButton(Rectangle bounds, MenuAction? icon, string label, int index) =>
            DrawHomeButton(batch, bounds, icon, label, true, focus >= 0 ? focus == index : bounds.Contains(pointer));
        ActionButton(BackBounds(width), MenuAction.Back, "BACK", BackIndex);
        ActionButton(OptionBounds(width, MatchOptions.Count + 1, options.Multiplayer), null, "MATCH MUTATORS", MutatorsIndex);
        ActionButton(BotOptionsBounds(width), null, "BOT OPTIONS", BotOptionsIndex);
        ActionButton(StartBounds(width), MenuAction.Play, options.NetworkSetup ? "OPEN LOBBY" : "START MATCH", StartIndex);
        if (PlayerListOpen) DrawPlayerList(batch, width);
    }

    private static Rectangle MutatorBounds(int width, int index, int count)
    {
        if (index == count) return new Rectangle(width / 2 - 110, 648, 220, 52);
        int columnWidth = Math.Min(522, width / 2 - 26);
        bool left = index < MatchOptions.HelpfulCount;
        int row = left ? index : index - MatchOptions.HelpfulCount;
        return new Rectangle(width / 2 + (left ? -columnWidth - 10 : 10), 115 + row * 74, columnWidth, 70);
    }

    public static int HitTestMutators(int width, Vector2 pointer, int count)
    {
        for (int i = 0; i <= count; i++)
            if (MutatorBounds(width, i, count).Contains(pointer))
                return i;
        return -1;
    }

    public void DrawMutators(SpriteBatch batch, int width, Vector2 pointer, int focus, MatchOptions options, float time)
    {
        int count = options.Mutators.Length;
        int highlighted = focus >= 0 ? focus : HitTestMutators(width, pointer, count);
        DrawSetupWater(batch, width, time, "MATCH MUTATORS");
        void Heading(int first, string title, Color color)
        {
            Rectangle column = MutatorBounds(width, first, count);
            int rule = (column.Width - (int)largeFont.MeasureString(title).X) / 2 - 16;
            DrawCentered(batch, largeFont, title, column.Center.X, 78, color);
            batch.Draw(pixel, new Rectangle(column.Left, 91, rule, 3), color * 0.55f);
            batch.Draw(pixel, new Rectangle(column.Right - rule, 91, rule, 3), color * 0.55f);
        }
        Heading(0, "HELPFUL", new Color(130, 245, 184));
        Heading(MatchOptions.HelpfulCount, "HARMFUL", new Color(255, 164, 143));
        for (int i = 0; i < count; i++)
        {
            MatchOptions.Mutator mutator = options.Mutators[i];
            Rectangle bounds = MutatorBounds(width, i, count);
            bool active = highlighted == i;
            Rectangle face = DrawHomePlate(batch, bounds, active ? Text : HomeEdge,
                active ? new Color(51, 80, 156) : HomeFace, PanelFill);
            int x = face.Left + 12;
            float titleScale = Math.Min(0.85f, (face.Width - 125) / largeFont.MeasureString(mutator.Label).X);
            batch.DrawString(largeFont, mutator.Label, new Vector2(x, face.Top + 6), active ? VictoryGold : Text,
                0, Vector2.Zero, titleScale, SpriteEffects.None, 0);
            DrawToggle(batch, face.Right - 62, face.Top + 17, mutator.Enabled);
            float scale = Math.Min(1.25f, (face.Width - 24) / smallFont.MeasureString(mutator.Description).X);
            batch.DrawString(smallFont, mutator.Description, new Vector2(x, face.Top + 33), HomeAccent,
                0, Vector2.Zero, scale, SpriteEffects.None, 0);
        }
        DrawHomeButton(batch, MutatorBounds(width, count, count), MenuAction.Back, "BACK", true, highlighted == count, 1);
    }

    private static Rectangle BotPanel(int width, MatchOptions options)
    {
        int height = options.BotCount == 0 ? 230 : 180 + (options.BotCount + 1) * 78;
        return new Rectangle(width / 2 - 310, (MatchScreen.Height - height) / 2 + 15, 620, height);
    }

    private static int BotLeft(int width) => width / 2 - 280;
    private static Rectangle BotRow(int width, int row, MatchOptions options) =>
        new(BotLeft(width), BotPanel(width, options).Top + 70 + row * 78, 560, 48);
    // Only singleplayer needs a personality selector alongside the seed.
    public static int BotFieldsPerRow(MatchOptions options) => options.Multiplayer ? 1 : 2;
    public static int BotPaceIndex(MatchOptions options) => options.BotCount * BotFieldsPerRow(options);
    public static int BotBackIndex(MatchOptions options) => options.BotCount == 0 ? 0 : BotPaceIndex(options) + 1;
    public static bool IsBotSeed(int field, MatchOptions options) =>
        field >= 0 && field < BotPaceIndex(options) && field % BotFieldsPerRow(options) == 0;
    private static Rectangle BotSeedBounds(Rectangle row, MatchOptions options) =>
        new(row.Left, row.Top, options.Multiplayer ? row.Width : 300, 54);
    private static Rectangle BotBackBounds(int width, MatchOptions options) =>
        new(width / 2 - 110, BotPanel(width, options).Bottom - 77, 220, 52);

    public static (int Row, int Direction) HitTestBots(int width, Vector2 pointer, MatchOptions options)
    {
        for (int row = 0; options.BotCount > 0 && row <= options.BotCount; row++)
        {
            Rectangle bounds = BotRow(width, row, options);
            int field = row * BotFieldsPerRow(options);
            if (row < options.BotCount)
            {
                if (BotSeedBounds(bounds, options).Contains(pointer)) return (field, 0);
                if (options.Multiplayer || pointer.X < BotArrow(bounds, false).Left) continue;
                field++;
            }
            if (bounds.Contains(pointer))
                return (field, BotArrow(bounds, false).Contains(pointer) ? -1 : 1);
        }
        return (BotBackBounds(width, options).Contains(pointer) ? BotBackIndex(options) : -1, 0);
    }

    private static Rectangle BotArrow(Rectangle row, bool next) =>
        new(next ? row.Right - 46 : row.Right - 246, row.Y + 2, 42, row.Height - 4);

    public void DrawBotOptions(SpriteBatch batch, int width, Vector2 pointer, int focus, int pressedDirection,
        MatchOptions options, int editedField, int caret, int anchor, bool showCaret, float time)
    {
        int center = width / 2;
        Rectangle panel = BotPanel(width, options);
        DrawSetupWater(batch, width, time, "BOT OPTIONS", panel.Top - 45);
        DrawHomePanel(batch, panel, "STRATEGY SEEDS");
        if (options.BotCount == 0)
            DrawCentered(batch, smallFont, options.Multiplayer ? "Select a face in Match Setup to add a bot" :
                "Add a second island in Match Setup to play against a bot", center, panel.Top + 92, Text);
        for (int row = 0; options.BotCount > 0 && row <= options.BotCount; row++)
        {
            Rectangle bounds = BotRow(width, row, options);
            bool pace = row == options.BotCount;
            int field = row * BotFieldsPerRow(options);
            Rectangle left = BotArrow(bounds, false), right = BotArrow(bounds, true);
            string value;
            if (!pace)
            {
                int island = options.BotIsland(row);
                DrawTextField(batch, BotSeedBounds(bounds, options), pointer, focus == field,
                    $"BOT {row + 1} STRATEGY SEED", options.BotSeed(island),
                    editedField == field ? caret : -1, anchor, showCaret, "RANDOM (0-999)",
                    options.RandomAt(island) ? VictoryGold : MatchScreen.IslandColor(island));
                if (options.Multiplayer) continue;
                field++;
                value = options.Strategy(island).ToString();
                bounds = new Rectangle(left.Left, bounds.Top, bounds.Right - left.Left, bounds.Height);
            }
            else value = options.DecisionPace.ToString();
            bool active = focus >= 0 ? focus == field : bounds.Contains(pointer);
            batch.Draw(pixel, bounds, active ? new Color(51, 80, 156) : new Color(24, 38, 90));
            if (pace)
                batch.DrawString(smallFont, "DECISION SPEED", new Vector2(bounds.Left + 16, bounds.Y + 15), Text);
            DrawSteppers(batch, left, right, pointer, focus == field ? pressedDirection : 0, arrows: true);
            DrawCentered(batch, smallFont, value.ToUpperInvariant(), (left.Right + right.Left) / 2, bounds.Y + 15,
                active ? VictoryGold : Text);
            string description = pace ? "How often all bots make a purchase decision" : options.Strategy(options.BotIsland(row)) switch
            {
                BotStrategy.Passive => "Invests in housing, fishing and protection at home",
                BotStrategy.Aggressive => "Funds rebels and sends patrols after rival fishers",
                BotStrategy.Random => "Picks Balanced, Passive or Aggressive at match start",
                BotStrategy.Off => "Leaves this island without bot activity for the match",
                _ => "Builds a mixed economy and pressures a leading rival"
            };
            batch.DrawString(smallFont, description, new Vector2(BotLeft(width) + 4, bounds.Bottom + 6), Muted);
        }
        Rectangle back = BotBackBounds(width, options);
        DrawHomeButton(batch, back, MenuAction.Back, "BACK", true,
            back.Contains(pointer) || focus == BotBackIndex(options), 1);
    }

    private static Vector2 FieldTextOrigin(Rectangle bounds) => new(bounds.X + TextFieldInset, bounds.Y + 25);

    public int TextCaretAt(Screen screen, int width, int field, string text, float pointerX)
    {
        int fieldLeft = screen == Screen.BotOptions ? BotLeft(width) :
            field == SeedIndex ? SeedBounds(width).Left : LeftFooterBounds(width).Left;
        float localX = pointerX - (fieldLeft + TextFieldInset);
        if (screen == Screen.Network)
        {
            Rectangle bounds = NetworkBounds(width, field);
            localX = field == NetworkName ? (pointerX - NameStart(bounds)) / NameScale(bounds, text) :
                (pointerX - bounds.Left - TextFieldInset) / FieldScale(bounds, text);
        }
        if (screen == Screen.Setup && LocalName(field))
        {
            Rectangle name = LocalBounds(width, LocalPlayerIndex(field)).Name;
            localX = (pointerX - NameStart(name)) / NameScale(name, text);
        }
        float left = 0;
        for (int i = 0; i < text.Length; i++)
        {
            float right = smallFont.MeasureString(text[..(i + 1)]).X;
            if (localX < (left + right) / 2) return i;
            left = right;
        }
        return text.Length;
    }

    private static int NameStart(Rectangle bounds) => bounds.Left + 7 + (int)MathF.Round(bounds.Width * .05f);

    private float NameScale(Rectangle bounds, string text) =>
        Math.Min(1f, (bounds.Right - NameStart(bounds) - 7) / Math.Max(1, smallFont.MeasureString(text).X));

    private float FieldScale(Rectangle bounds, string text) =>
        Math.Min(1f, (bounds.Width - 2 * TextFieldInset) / Math.Max(1, smallFont.MeasureString(text).X));

    private void DrawTextField(SpriteBatch batch, Rectangle bounds, Vector2 pointer, bool focused, string label,
        string value, int caret, int anchor, bool showCaret, string placeholder = "", Color? labelColor = null)
    {
        bool active = bounds.Contains(pointer) || focused || caret >= 0;
        DrawHomePlate(batch, bounds, active ? Text : HomeEdge, PanelFill, MatchScreen.Background);
        Vector2 origin = label == null ? new Vector2(NameStart(bounds), bounds.Center.Y - 10) : FieldTextOrigin(bounds);
        float scale = label == null ? NameScale(bounds, value) : FieldScale(bounds, value);
        if (label != null)
            batch.DrawString(smallFont, label, new Vector2(origin.X, bounds.Y + 7), labelColor ?? (active ? VictoryGold : HomeAccent));
        int caretX = 0;
        if (caret >= 0)
        {
            caretX = (int)MathF.Round(origin.X + smallFont.MeasureString(value[..caret]).X * scale);
            int anchorX = (int)MathF.Round(origin.X + smallFont.MeasureString(value[..anchor]).X * scale);
            if (anchor != caret)
                batch.Draw(pixel, new Rectangle(Math.Min(caretX, anchorX), (int)origin.Y,
                    Math.Abs(caretX - anchorX), 13), new Color(70, 86, 158));
        }
        batch.DrawString(smallFont, value.Length == 0 ? placeholder : value, origin,
            value.Length == 0 ? Muted : Text, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
        if (caret >= 0 && showCaret)
            batch.Draw(pixel, new Rectangle(caretX, (int)origin.Y, 1, 13), Text);
    }


    private void DrawVersion(SpriteBatch batch, int width)
    {
        const string version = "Version " + Utopic.GameVersion;
        var corner = new Vector2(width - 12, MatchScreen.Height - 12);
        batch.DrawString(smallFont, version, corner - smallFont.MeasureString(version), Muted);
    }

    public void Draw(SpriteBatch batch, Screen screen, Vector2 pointer, int focus, int pressedDirection, bool fullscreen,
        GameAudio audio, MenuAction guidePage, NetworkSession network = null)
    {
        int width = Layout.Width;
        if (UsesMenuControls(screen))
        {
            if (MenuRoot == Screen.Paused)
                batch.Draw(pixel, HomePanel(width), MatchScreen.Background * 0.72f);
            else
                DrawHome(batch, HomePanel(width), MenuColumn(width));
            DrawMenuControls(batch, screen, width, pointer, focus, pressedDirection, fullscreen, audio, guidePage, network);
            if (MenuRoot == Screen.Menu)
                DrawVersion(batch, width);
            return;
        }

        if (screen == Screen.FinalMap)
        {
            Rectangle bounds = ButtonBounds(width, 0, screen);
            DrawHomeButton(batch, bounds, MenuAction.Back, "BACK TO RESULTS", true, bounds.Contains(pointer) || focus == 0);
        }
    }

    private void DrawPauseHeading(SpriteBatch batch, int width, float opacity, bool networked)
    {
        int center = width / 2;
        int top = ButtonBounds(width, 0, Screen.Paused).Top;
        DrawHeading(batch, networked ? "MATCH MENU" : "PAUSED", center, top - 87, networked ? 1.5f : 2f,
            depth: 5, opacity: opacity, faceColor: VictoryGold);
        if (networked)
            DrawCentered(batch, smallFont, "MATCH IN PROGRESS", center, top - 33, Text * opacity);
    }

    private void DrawHeading(SpriteBatch batch, string heading, int center, int y, float scale,
        SpriteFont font = null, int depth = 6, float opacity = 1f, Color? faceColor = null,
        Color? bevel = null, Color? shadow = null)
    {
        font ??= largeFont;
        DrawCentered(batch, font, heading, center + depth, y + depth * 3 / 2, (shadow ?? MatchScreen.Background) * opacity, scale);
        for (int offset = depth; offset > 0; offset--)
            DrawCentered(batch, font, heading, center + offset, y + offset, (bevel ?? new Color(59, 63, 123)) * opacity, scale);
        DrawCentered(batch, font, heading, center, y, (faceColor ?? Text) * opacity, scale);
    }


    private void DrawSteppers(SpriteBatch batch, Rectangle left, Rectangle right, Vector2 pointer,
        int pressedDirection, bool arrows, int arrowStep = 3)
    {
        DrawStepper(batch, left, arrows ? '<' : '-', left.Contains(pointer) || pressedDirection < 0, arrowStep);
        DrawStepper(batch, right, arrows ? '>' : '+', right.Contains(pointer) || pressedDirection > 0, arrowStep);
    }

    private void DrawStepper(SpriteBatch batch, Rectangle bounds, char symbol, bool highlighted, int arrowStep)
    {
        Rectangle face = DrawHomePlate(batch, bounds, highlighted ? Text : HomeEdge,
            highlighted ? new Color(51, 80, 156) : new Color(24, 38, 90), PanelFill);
        Point center = face.Center;
        Color color = highlighted ? VictoryGold : Text;
        if (symbol is '<' or '>')
        {
            int direction = symbol == '<' ? -1 : 1;
            for (int i = -2; i <= 2; i++)
                batch.Draw(pixel, new Rectangle(center.X + direction * (1 - Math.Abs(i)) * arrowStep - arrowStep,
                    center.Y + i * arrowStep - arrowStep / 2, 2 * arrowStep, arrowStep), color);
            return;
        }
        int stroke = bounds.Width / 10;
        int radius = 2 * stroke;
        batch.Draw(pixel, new Rectangle(center.X - radius, center.Y - stroke / 2, radius * 2, stroke), color);
        if (symbol == '+')
            batch.Draw(pixel, new Rectangle(center.X - stroke / 2, center.Y - radius, stroke, radius * 2), color);
    }

    private static void DrawCentered(SpriteBatch batch, SpriteFont font, string text, int x, int y,
        Color color, float scale = 1f)
    {
        float left = MathF.Round(x - font.MeasureString(text).X * scale / 2);
        batch.DrawString(font, text, new Vector2(left, y), color, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
    }

    private static Texture2D CreatePixel(GraphicsDevice device)
    {
        var texture = new Texture2D(device, 1, 1);
        texture.SetData(new[] { Color.White });
        return texture;
    }

    public void Dispose()
    {
        Updates.Dispose();
        homeIsland.Dispose();
        homeTitle.Dispose();
        unitIcons.Dispose();
        pixel.Dispose();
    }
}

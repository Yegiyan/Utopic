using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MainMenu
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(20);
    private readonly Rectangle fishingBoat = BuildWheel.UnitSprite(UnitKind.FishingBoat, Random.Shared.Next(4));
    private TimeSpan homeTime;
    private TimeSpan idleTime;
    public Screen MenuRoot { get; private set; } = Screen.Menu;
    private Screen detailPage = Screen.Settings;
    private float detailProgress;

    public static readonly Color HomeWater = Color.Lerp(MatchScreen.Water, MatchScreen.Background, 0.28f);
    private static readonly Color HomeEdge = new(100, 133, 216);
    private static readonly Color HomeFace = new(31, 48, 109);
    private static readonly Color HomeAccent = new(139, 207, 235);
    public static bool IsDetailPage(Screen screen) => screen is Screen.Play or Screen.About or Screen.Settings or Screen.HowToPlay;
    public static bool UsesMenuControls(Screen screen) => screen is Screen.Menu or Screen.Paused || IsDetailPage(screen);
    public static Rectangle HomePanel(int width) => new(0, 0, width, MatchScreen.Height);
    private Rectangle MenuColumn(int width) => MenuRoot == Screen.Paused
        ? new Rectangle(width / 2 - 216, 200, 432, 340)
        : new Rectangle(44 + Math.Clamp(width / 24, 24, 56), 244, Math.Clamp(width * 38 / 100, 320, 432), 340);

    public void ChangeMenuScreen(Screen previous, Screen next)
    {
        if (IsDetailPage(next))
        {
            if (previous is Screen.Setup or Screen.Network && next == Screen.Play)
                detailProgress = 1;
            else if (next != detailPage)
                detailProgress = 0;
            detailPage = next;
        }
        else if (next is Screen.Menu or Screen.Paused)
        {
            // Preserve progress on Back so the same button can retrace its path.
            MenuRoot = next;
        }
        else
        {
            MenuRoot = Screen.Menu;
            detailPage = Screen.Settings;
            detailProgress = 0;
            idleTime = TimeSpan.Zero;
        }
    }

    public void AdvanceMenu(TimeSpan elapsed, bool input, bool details)
    {
        homeTime += elapsed;
        // Run the same transition backwards on Back, even halfway through opening.
        const float duration = 0.256f;
        float step = (float)elapsed.TotalSeconds / duration;
        detailProgress = Math.Clamp(detailProgress + (details ? step : -step), 0, 1);
        if (MenuRoot == Screen.Paused) return;
        homeIsland.AdvanceFish((float)elapsed.TotalSeconds);
        // Once the settlement starts growing, hovering should not erase it.
        if (input && idleTime < IdleDelay)
            idleTime = TimeSpan.Zero;
        else
            idleTime += elapsed;
    }

    private void DrawHome(SpriteBatch batch, Rectangle water, Rectangle column)
    {
        float time = (float)homeTime.TotalSeconds;
        float demo = (float)(idleTime - IdleDelay).TotalSeconds;
        int letterSpacing = column.Width / TitleLength + 8;
        int seaLeft = column.Center.X + letterSpacing * TitleLength / 2 + 36;
        var sea = new Rectangle(seaLeft, water.Y, water.Right - seaLeft, water.Height);
        DrawWater(batch, water, time);
        homeIsland.Draw(batch, sea, unitIcons, atlas, time, demo, Layout.Scale);
        DrawBoats(batch, sea, time, demo % HomeIsland.Cycle);
        DrawRain(batch, sea, time);
        DrawHomeTitle(batch, column.Center.X + 12, letterSpacing, time);
    }

    private void DrawWater(SpriteBatch batch, Rectangle water, float time, int glints = 64)
    {
        batch.Draw(pixel, water, HomeWater);
        IslandSurf.DrawGlints(batch, pixel, water, time, glints);
    }

    private void DrawBoats(SpriteBatch batch, Rectangle sea, float time, float phase)
    {
        float angle = time * 0.24f - 0.6f;
        var north = new Vector2(sea.Center.X + (sea.Width / 2 - 55) * MathF.Sin(angle),
            sea.Top + 55 + 20 * MathF.Cos(angle));
        DrawBoat(batch, fishingBoat, north, MathF.Cos(angle) < 0, 1);

        // A second fishing boat sets out along the south coast. The faster
        // pirate catches it at 20 seconds, then sails on past the island.
        if (phase < 6 || phase > 28) return;
        float lane = sea.Bottom - 68;
        float intercept = sea.X + sea.Width * 0.36f;
        if (phase < 21)
        {
            float t = Math.Clamp((phase - 6) / 14, 0, 1);
            var fishing = new Vector2(MathHelper.Lerp(sea.Right - 56, intercept, t),
                lane - 26 * (1 - t) + 25 * MathF.Sin(t * MathF.PI));
            DrawBoat(batch, fishingBoat, fishing, true, Math.Clamp(Math.Min(phase - 6, 21 - phase), 0, 1));
        }
        if (phase >= 14)
        {
            float x = phase < 20 ? MathHelper.Lerp(sea.Right - 50, intercept, (phase - 14) / 6)
                : MathHelper.Lerp(intercept, sea.X + 50, (phase - 20) / 8);
            DrawBoat(batch, MapLife.PirateSprite, new Vector2(x, lane), true, Math.Min(1, Math.Min(phase - 14, 28 - phase)));
        }
    }

    private void DrawBoat(SpriteBatch batch, Rectangle sprite, Vector2 position, bool left, float opacity)
    {
        SpriteEffects flip = left ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
        batch.DrawSprite(atlas, sprite, position, new Vector2(30), Color.White * opacity, Layout.Scale, flip);
    }

    private void DrawRain(SpriteBatch batch, Rectangle water, float time)
    {
        float progress = time % 20 / 9;
        if (progress >= 1) return;
        float x = 0.22f + 0.56f * progress;
        if (time % 40 >= 20) x = 1 - x;
        float y = 0.24f + 0.44f * progress;
        float opacity = Math.Min(1, 6 * Math.Min(progress, 1 - progress));
        const int width = 72 * MapLife.CloudScale, height = 48 * MapLife.CloudScale;
        var center = new Vector2(water.X + x * water.Width, water.Y + y * water.Height);
        batch.DrawSprite(atlas, MapLife.RainSprite((int)(time * 9)), center, new Vector2(width, height),
            new Color(204, 216, 244) * opacity, Layout.Scale);
    }

    private const int LetterWidth = 8, LetterHeight = 9, TitleLength = 6;
    private const int Detail = 3, GlyphWidth = LetterWidth * Detail, GlyphHeight = LetterHeight * Detail;

    // Subdivide each block so small chips can cut through the rim without losing a whole stroke.
    private static Texture2D CreateHomeTitle(GraphicsDevice device)
    {
        ReadOnlySpan<byte> letters =
        [
            0xE7, 0xE7, 0xE7, 0xE7, 0xE7, 0xE7, 0xE7, 0xFF, 0x7E, // U
            0xFF, 0xFF, 0xFF, 0x3C, 0x3C, 0x3C, 0x3C, 0x3C, 0x3C, // T
            0x7E, 0xFF, 0xE7, 0xE7, 0xE7, 0xE7, 0xE7, 0xFF, 0x7E, // O
            0xFE, 0xFF, 0xE7, 0xE7, 0xE7, 0xFF, 0xFE, 0xE0, 0xE0, // P
            0xFF, 0xFF, 0x3C, 0x3C, 0x3C, 0x3C, 0x3C, 0xFF, 0xFF, // I
            0x7E, 0xFF, 0xE7, 0xE0, 0xE0, 0xE0, 0xE7, 0xFF, 0x7E  // C
        ];
        const int width = GlyphWidth * TitleLength;
        var pixels = new Color[width * GlyphHeight * 2];
        for (int i = 0; i < TitleLength; i++)
        for (int y = 0; y < GlyphHeight; y++)
        for (int x = 0; x < GlyphWidth; x++)
            if ((letters[i * LetterHeight + y / Detail] & (128 >> (x / Detail))) != 0)
                pixels[y * width + i * GlyphWidth + x] = Color.White;

        // Missing stone (x) and hairline cracks (#) stay attached to each moving letter.
        void Chip(int letter, int x, int y, params string[] rows)
        {
            for (int row = 0; row < rows.Length; row++)
            for (int col = 0; col < rows[row].Length; col++)
            {
                int p = (y + row) * width + letter * GlyphWidth + x + col;
                if (rows[row][col] == 'x') pixels[p] = Color.Transparent;
                if (rows[row][col] == '#' && pixels[p].A != 0) pixels[p] = new Color(172, 161, 154);
            }
        }

        Chip(0, 0, 8, "x", "xx##", "x  ##", "    #", "     ##"); // U
        Chip(0, 18, 3, "     #", "   ##", "  #", "  ##", " #", "#");
        Chip(1, 13, 0, "xxx", " x#", "  #", " ##", " #", "#");   // T
        Chip(1, 2, 5, "   #", "  #", " ##", "#");
        Chip(2, 20, 16, "   x", "  xx", " ##x", "#");           // O
        Chip(2, 5, 0, " #", "  #", "  ###", " #   #", "#");
        Chip(3, 0, 3, "x", "xx", "x");                          // P
        Chip(3, 18, 8, "    #x", "  ##", "   #", " ##", "#");
        Chip(3, 10, 16, "   #", "  ##", "  #", " #x", "xxx");
        Chip(4, 6, 10, "x", "xx#", "  ##", "   #");              // I
        Chip(4, 16, 2, "  #", " #", " ##", "#");
        Chip(5, 4, 0, "xx", " x");                               // C
        Chip(5, 12, 0, "   #", "  #", "  ##", " #  #", "#");
        Chip(5, 0, 17, "    ##", "   ##", "xx##", "xx", "x");

        // Keep the fine vines on the stone, including where the edges are chipped.
        void Grow(int letter, int x, int y, Color color)
        {
            if ((uint)x >= GlyphWidth || (uint)y >= GlyphHeight) return;
            int p = y * width + letter * GlyphWidth + x;
            if (pixels[p].A != 0) pixels[p + width * GlyphHeight] = color;
        }

        Color stem = new(42, 112, 62), leaf = new(80, 157, 64), tip = new(143, 199, 75);
        void Vine(int letter, params (int X, int Y)[] path)
        {
            var (x, y) = path[0];
            foreach (var (endX, endY) in path)
            {
                while (x != endX || y != endY)
                {
                    Grow(letter, x, y, stem);
                    x += Math.Sign(endX - x);
                    y += Math.Sign(endY - y);
                }
            }
            Grow(letter, x, y, leaf);
        }

        void Leaf(int letter, int x, int y, int side)
        {
            Grow(letter, x + side, y, stem);
            Grow(letter, x + side, y - 1, leaf);
            Grow(letter, x + 2 * side, y - 1, leaf);
            Grow(letter, x + 2 * side, y - 2, tip);
        }

        Vine(0, (9, 26), (5, 24), (1, 20), (1, 16), (4, 13));
        Vine(0, (5, 24), (7, 22), (7, 20));
        Vine(0, (14, 26), (18, 24), (21, 21), (20, 18));
        Vine(0, (20, 18), (17, 15), (17, 12), (19, 10));
        Leaf(0, 17, 14, 1);
        Leaf(0, 1, 18, 1);
        Leaf(0, 7, 21, -1);
        Leaf(0, 20, 22, -1);

        Vine(1, (8, 26), (9, 23), (7, 21), (7, 18));
        Vine(1, (11, 26), (15, 22), (16, 18), (13, 15), (13, 13));
        Vine(1, (15, 22), (13, 20), (13, 19));
        Vine(1, (7, 18), (10, 15), (10, 12));
        Leaf(1, 10, 14, -1);
        Leaf(1, 7, 20, 1);
        Leaf(1, 15, 17, 1);
        Leaf(1, 13, 20, -1);

        Vine(2, (12, 26), (8, 24), (4, 24), (2, 22), (2, 19), (6, 15));
        Vine(2, (8, 24), (5, 21), (5, 19));
        Vine(2, (16, 26), (19, 23), (22, 23), (23, 21));
        Vine(2, (19, 23), (16, 20), (16, 16), (18, 14));
        Leaf(2, 16, 18, 1);
        Leaf(2, 4, 17, -1);
        Leaf(2, 5, 21, 1);
        Leaf(2, 19, 23, -1);

        Vine(3, (1, 26), (3, 23), (2, 19), (2, 17), (5, 14), (5, 11));
        Vine(3, (7, 26), (6, 21), (8, 19), (10, 19));
        Vine(3, (2, 18), (0, 16));
        Vine(3, (5, 13), (2, 10), (2, 8));
        Leaf(3, 3, 11, -1);
        Leaf(3, 5, 15, 1);
        Leaf(3, 2, 21, 1);
        Leaf(3, 7, 20, -1);

        Vine(4, (1, 26), (4, 23), (8, 23), (10, 21), (9, 18));
        Vine(4, (21, 26), (17, 24), (14, 21), (14, 17), (16, 15));
        Vine(4, (17, 24), (20, 21));
        Vine(4, (14, 18), (12, 16), (12, 13));
        Leaf(4, 12, 14, 1);
        Leaf(4, 5, 23, -1);
        Leaf(4, 14, 19, -1);
        Leaf(4, 18, 23, 1);

        Vine(5, (10, 26), (6, 23), (4, 23), (2, 21));
        Vine(5, (13, 26), (16, 23), (20, 23), (22, 21), (22, 18));
        Vine(5, (16, 23), (14, 21));
        Vine(5, (6, 23), (7, 20), (7, 16), (4, 13), (4, 11));
        Leaf(5, 7, 18, -1);
        Leaf(5, 5, 14, 1);
        Leaf(5, 6, 23, 1);
        Leaf(5, 22, 21, -1);
        Leaf(5, 16, 23, 1);

        var texture = new Texture2D(device, width, 2 * GlyphHeight);
        texture.SetData(pixels);
        return texture;
    }

    // Damped spring released from rest, so the motion eases through each turn.
    private static float TitleSpring(float seconds)
    {
        if (seconds >= 1.5f) return 0;
        const float damping = 3.6f, frequency = 8f;
        float phase = frequency * seconds;
        return MathF.Exp(-damping * seconds) * (MathF.Cos(phase) + damping / frequency * MathF.Sin(phase));
    }

    private void DrawHomeTitle(SpriteBatch batch, int center, int spacing, float time)
    {
        float renderScale = Layout.Scale;
        const float letterDelay = 0.17f, shimmerRise = 0.18f;
        const float titleScale = 1.1f;
        // Keep the stone blocks square and leave room for both beveled edges.
        int block = (int)MathF.Round(((spacing + 2) / (LetterWidth + 2)) * titleScale);
        int width = LetterWidth * block;
        int height = LetterHeight * block;
        Vector2 size = new(width, height);
        int bevel = (block + 1) / 3;
        int depth = block - bevel;
        spacing = Math.Max((int)MathF.Round(spacing * titleScale), width + block + bevel + 3);
        Color cream = new(255, 241, 196);
        Color sand = Color.Lerp(SunlitSand, IslandSand, 0.2f);
        float sweep = (time + 6) % 10;
        for (int i = 0; i < TitleLength; i++)
        {
            float age = time * 1.25f - i * letterDelay;
            if (age < 0) break;
            float sincePeak = sweep - shimmerRise - i * 0.13f;
            float glint = Math.Max(0, 1 - MathF.Abs(sincePeak) / shimmerRise);
            float hop = sincePeak < 0 ? MathHelper.SmoothStep(0, 1, glint) : TitleSpring(sincePeak);
            int y = 131 - (height + depth) / 2 - (int)MathF.Round(50 * TitleSpring(age) + 10 * hop);
            int x = center + (i - TitleLength / 2) * spacing + (spacing - width - depth) / 2;
            // Snap every layer to the same pixel extent so the edges cannot
            // sample the neighboring letter or the vines below the stone.
            Vector2 position = new Vector2(x, y) + size / 2;
            var source = new Rectangle(i * GlyphWidth, 0, GlyphWidth, GlyphHeight);
            float opacity = Math.Min(1, age * 14);
            // Step both axes together for a 45-degree shadow and an upper-left highlight.
            for (int offset = block; offset > 0; offset--)
            {
                Color shade = offset > depth ? MatchScreen.Background : ShadedSand;
                batch.DrawSprite(homeTitle, source, position + new Vector2(offset), size, shade * opacity, renderScale);
            }
            Color face = Color.Lerp(sand, cream, glint * 0.75f);
            Color highlight = Color.Lerp(cream, Color.White, glint);
            batch.DrawSprite(homeTitle, source, position - new Vector2(bevel), size, highlight * opacity, renderScale);
            batch.DrawSprite(homeTitle, source, position, size, face * opacity, renderScale);
            source.Y = GlyphHeight;
            batch.DrawSprite(homeTitle, source, position, size, Color.White * opacity, renderScale);
        }
    }

    private const int MenuButtonHeight = 45, BackGap = 12;
    private Rectangle DetailPanel(Rectangle column, Screen page)
    {
        if (page == Screen.Play)
        {
            const int playHeight = 193;
            return new Rectangle(column.X, column.Center.Y - (playHeight + BackGap + MenuButtonHeight) / 2, column.Width, playHeight);
        }
        bool tall = page is Screen.HowToPlay or Screen.Settings;
        int height = tall ? 442 : 362;
        int top = MenuRoot == Screen.Paused
            ? (MatchScreen.Height - height - BackGap - MenuButtonHeight) / 2
            : tall ? 195 : 210;
        return new Rectangle(column.X, top, column.Width, height);
    }

    private const float MenuFadeEnd = 0.28f;
    private MenuAction DetailAction => detailPage switch
    {
        Screen.Play => MenuAction.Play,
        Screen.HowToPlay => MenuAction.HowToPlay,
        Screen.Settings => MenuAction.Settings,
        _ => MenuAction.About
    };

    private string HomeLabel(MenuAction action, bool? networkHost = null) => action switch
    {
        MenuAction.HowToPlay => "HOW TO PLAY",
        MenuAction.LeaveMatch => networkHost == false ? "LEAVE MATCH" : "END MATCH",
        MenuAction.MatchHistory => "MATCH HISTORY",
        MenuAction.Update => Updates.Label,
        _ => action.ToString().ToUpperInvariant()
    };
    public int DetailIndex => Array.IndexOf(MenuRoot == Screen.Paused ? PauseActions : HomeActions, DetailAction);
    private float DetailTravel => MathHelper.SmoothStep(0, 1, detailProgress / 0.85f);
    public bool MenuButtonsHidden => detailProgress >= MenuFadeEnd;

    private (Rectangle Panel, Rectangle Button) DetailBounds(int width)
    {
        Rectangle start = ButtonBounds(width, DetailIndex, MenuRoot);
        Rectangle panel = DetailPanel(MenuColumn(width), detailPage);
        Rectangle back = ButtonBounds(width, Actions(detailPage).Length - 1, detailPage);
        float travel = DetailTravel;
        int Slide(int from, int to) => (int)MathF.Round(MathHelper.Lerp(from, to, travel));

        // Both pieces start at the pressed key. The panel unfolds behind it.
        int inset = Slide(start.Left - panel.Left, 0);
        panel.Inflate(-inset, 0);
        panel.Y = Slide(start.Y, panel.Y);
        panel.Height = Slide(start.Height, panel.Height);
        back.Y = Slide(start.Y, back.Y);
        return (panel, back);
    }

    private void DrawMenuControls(SpriteBatch batch, Screen screen, int width, Vector2 pointer, int focus, int pressedDirection,
        bool fullscreen, GameAudio audio, MenuAction guidePage, NetworkSession network)
    {
        bool? networkHost = network?.IsHost;
        bool onMenu = screen == MenuRoot;
        var (panel, button) = DetailBounds(width);
        int highlighted = focus >= 0 ? focus : HitTest(screen, width, pointer);
        int origin = DetailIndex;
        if (!MenuButtonsHidden)
        {
            float fade = MathHelper.SmoothStep(0, 1, detailProgress / MenuFadeEnd);
            ReadOnlySpan<MenuAction> actions = Actions(MenuRoot);
            if (MenuRoot == Screen.Paused)
                DrawPauseHeading(batch, width, 1 - fade, networkHost.HasValue);
            for (int i = 0; i < actions.Length; i++)
            {
                if (i == origin) continue;
                MenuAction action = actions[i];
                Rectangle bounds = ButtonBounds(width, i, MenuRoot);
                bool enabled = !Updates.Busy || action == MenuAction.Update;
                DrawHomeButton(batch, bounds, action, HomeLabel(action, networkHost), enabled,
                    enabled && onMenu && i == highlighted, visibility: MenuRoot == Screen.Paused ? 1 - fade : 1);
                if (action == MenuAction.Update)
                    DrawCentered(batch, smallFont, Updates.Hint, bounds.Center.X, bounds.Bottom + 7, HomeAccent * (1 - fade),
                        Math.Min(1.15f, bounds.Width / smallFont.MeasureString(Updates.Hint).X));
                if (action == MenuAction.LeaveMatch && networkHost.HasValue && onMenu && i == highlighted)
                    DrawCentered(batch, smallFont, networkHost.Value ? "Ends the match for everyone" :
                        network.Room.Watching ? "Stop observing this match" : "A bot will take over your island", bounds.Center.X, bounds.Bottom + 12, VictoryGold * (1 - fade));
                if (MenuRoot == Screen.Menu && fade > 0) batch.Draw(pixel, bounds, HomeWater * fade);
            }
        }

        string title = HomeLabel(DetailAction);
        if (detailProgress > 0)
        {
            string heading = detailPage == Screen.Settings && SettingsSaveFailed ? "SAVE FAILED" : title;
            DrawHomePanel(batch, panel, heading, Reveal(0));
            if (detailPage == Screen.Play)
                DrawPlay(batch, panel, onMenu ? -1 : highlighted);
            else if (detailPage == Screen.Settings)
                DrawSettings(batch, panel, fullscreen, audio, onMenu ? -1 : highlighted, pressedDirection != 0);
            else if (detailPage == Screen.HowToPlay)
                DrawGuide(batch, panel, guidePage, onMenu ? -1 : highlighted);
            else
                DrawAbout(batch, panel);
        }
        int buttonIndex = onMenu ? origin : Actions(screen).Length - 1;
        bool active = !Updates.Busy && (focus >= 0 ? focus == buttonIndex : button.Contains(pointer));
        DrawHomeButton(batch, button, DetailAction, title, !Updates.Busy, active, DetailTravel);
    }

    private static Rectangle PlayRow(Rectangle panel, int index) =>
        new(panel.Left + 20, panel.Top + 65 + index * (MenuButtonHeight + 12), panel.Width - 40, MenuButtonHeight);

    private void DrawPlay(SpriteBatch batch, Rectangle panel, int highlighted)
    {
        DrawHomeButton(batch, PlayRow(panel, 0), null, "LOCAL PLAY", true, highlighted == 0, visibility: Reveal(100));
        DrawHomeButton(batch, PlayRow(panel, 1), null, "NETWORK PLAY", true, highlighted == 1, visibility: Reveal(170));
    }

    // Reveal each row only after the opening panel has room for it.
    private float Reveal(int offset) =>
        MathHelper.SmoothStep(0, 1, (detailProgress - MenuFadeEnd - offset * 0.0015f) / 0.22f);

    private void DrawHomePanel(SpriteBatch batch, Rectangle panel, string title, float heading = 1)
    {
        DrawHomePlate(batch, panel, HomeEdge, HomeFace, PanelFill);
        int center = panel.Center.X;
        if (heading <= 0) return;
        DrawCentered(batch, largeFont, title, center, panel.Top + 14, VictoryGold * heading);
        int rule = panel.Width / 2 - (int)largeFont.MeasureString(title).X / 2 - 40;
        batch.Draw(pixel, new Rectangle(panel.Left + 24, panel.Top + 26, rule, 3), HomeEdge * heading);
        batch.Draw(pixel, new Rectangle(panel.Right - 24 - rule, panel.Top + 26, rule, 3), HomeEdge * heading);
    }

    private void DrawAbout(SpriteBatch batch, Rectangle panel)
    {
        void Line(string text, int offset, Color tint, float scale)
        {
            float fit = Math.Min(scale, (panel.Width - 32) / smallFont.MeasureString(text).X);
            DrawCentered(batch, smallFont, text, panel.Center.X, panel.Top + offset, tint * Reveal(offset), fit);
        }

        void Credit(int top, string role, string name)
        {
            Line(role, top, HomeAccent, 1.25f);
            Line(name, top + 21, Text, 1.5f);
        }

        Credit(55, "CREATED BY", "Hike and Codex");
        Credit(110, "BASED ON UTOPIA (1981)", "Intellivision Productions, Inc.");
        Credit(165, "GRAPHICS AND DESIGN", "Don Daglow");
        Credit(220, "SOUND", "Russ Lieblick");
        Credit(275, "SPECIAL THANKS TO", "Geoff Ramsey and Burnie Burns");
        Line("for inspiring this recreation", 320, Text, 1.25f);
    }

    private void DrawVideoToggle(SpriteBatch batch, Rectangle row, string label, bool enabled, bool active, string shortcut = null)
    {
        Rectangle face = DrawHomePlate(batch, row, active ? Text : HomeEdge,
            active ? new Color(51, 80, 156) : new Color(24, 38, 90), PanelFill);
        int y = face.Center.Y;
        // Leave room for the ON/OFF text as well as the switch on narrow panels.
        float scale = Math.Min(1.25f, (row.Width - 128) / smallFont.MeasureString(label).X);
        batch.DrawString(smallFont, label, new Vector2(row.Left + 12, y - 7 * scale),
            active ? VictoryGold : Text, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
        if (shortcut != null) DrawCentered(batch, smallFont, shortcut, row.Left + 150, y - 7, HomeAccent);
        DrawToggle(batch, row.Right - 64, y, enabled);
    }

    private void DrawToggle(SpriteBatch batch, int x, int y, bool enabled, bool showState = true)
    {
        if (showState) DrawCentered(batch, smallFont, enabled ? "ON" : "OFF", x - 26, y - 9, Text, 1.25f);
        batch.Draw(pixel, new Rectangle(x, y - 10, 50, 20), PanelFill);
        batch.Draw(pixel, new Rectangle(x + 3, y - 7, 44, 14), enabled ? HomeAccent : PanelBorder);
        int knob = x + (enabled ? 28 : 3);
        batch.Draw(pixel, new Rectangle(knob, y - 8, 19, 16), enabled ? VictoryGold : Text);
        batch.Draw(pixel, new Rectangle(knob, y + 5, 19, 3), enabled ? ShadedSand : Muted);
    }

    private void DrawHomeSlider(SpriteBatch batch, Rectangle row, string label, float position, string value,
        bool active, bool markCenter = false, bool pressed = false)
    {
        Rectangle track = SliderTrack(row);
        const float scale = 1.25f;
        int valueX = track.Right - (int)MathF.Round(smallFont.MeasureString(value).X * scale);
        batch.DrawString(smallFont, label, new Vector2(track.Left, row.Top), active ? VictoryGold : Text,
            0, Vector2.Zero, scale, SpriteEffects.None, 0);
        batch.DrawString(smallFont, value, new Vector2(valueX, row.Top), active ? Text : HomeAccent,
            0, Vector2.Zero, scale, SpriteEffects.None, 0);

        int x = track.Left + (int)MathF.Round(track.Width * position);
        int y = track.Center.Y;
        Rectangle rim = track;
        rim.Inflate(3, 3);
        batch.Draw(pixel, rim, PanelFill);
        batch.Draw(pixel, track, PanelBorder);
        batch.Draw(pixel, new Rectangle(track.Left, track.Top, x - track.Left, track.Height),
            active ? VictoryGold : HomeAccent);
        for (int tick = 1; tick < 20; tick++)
            batch.Draw(pixel, new Rectangle(track.Left + tick * track.Width / 20, track.Top, 2, track.Height), PanelFill);
        if (markCenter)
            batch.Draw(pixel, new Rectangle(track.Center.X - 1, y - 7, 3, 14), Text);
        batch.Draw(pixel, new Rectangle(x - 8, y - 10, 16, 20), active ? Text : PanelFill);
        batch.Draw(pixel, new Rectangle(x - 5, y - 7, 10, 14), pressed ? Text : new Color(248, 194, 80));
        batch.Draw(pixel, new Rectangle(x - 5, y - 7, 10, 3), new Color(255, 235, 156));
        batch.Draw(pixel, new Rectangle(x - 5, y + 4, 10, 3), new Color(168, 101, 52));
    }

    private Rectangle DrawHomePlate(SpriteBatch batch, Rectangle bounds, Color edge, Color face, Color depth,
        float visibility = 1, Color? shadow = null)
    {
        // Stacked, stepped silhouettes give the keys the same depth as the title.
        void Plate(Rectangle r, Color tint)
        {
            tint *= visibility;
            batch.Draw(pixel, new Rectangle(r.X + 6, r.Y, r.Width - 12, r.Height), tint);
            batch.Draw(pixel, new Rectangle(r.X + 3, r.Y + 3, r.Width - 6, r.Height - 6), tint);
            batch.Draw(pixel, new Rectangle(r.X, r.Y + 6, r.Width, r.Height - 12), tint);
        }

        Plate(bounds, shadow ?? MatchScreen.Background);
        bounds.Height -= 4;
        Plate(bounds, depth);
        bounds.Height -= 3;
        Plate(bounds, edge);
        bounds.Inflate(-3, -3);
        Plate(bounds, face);
        return bounds;
    }

    private void DrawMenuTab(SpriteBatch batch, Rectangle tab, string label, bool current, bool active,
        float? maxScale = null, int sideInset = 2)
    {
        Color edge = active ? Text : current ? new Color(255, 235, 156) : HomeEdge;
        Color face = current ? new Color(248, 194, 80) : active ? new Color(51, 80, 156) : HomeFace;
        Rectangle inner = DrawHomePlate(batch, tab, edge, face, current ? new Color(168, 101, 52) : PanelFill);
        float scale = Math.Min(maxScale ?? (inner.Width < 96 ? 1f : 1.25f),
            (inner.Width - 2 * sideInset) / smallFont.MeasureString(label).X);
        DrawCentered(batch, smallFont, label, inner.Center.X, inner.Center.Y - (int)(7 * scale), current ? PanelFill : Text, scale);
    }

    private void DrawHomeButton(SpriteBatch batch, Rectangle bounds, MenuAction? action, string label, bool enabled,
        bool active, float back = 0, float visibility = 1, bool smallLabel = false)
    {
        float gold = enabled && action is (MenuAction.Play or MenuAction.Resume)
            ? 1 : MathHelper.SmoothStep(0, 1, (back - 0.25f) * 2);
        Color edge = active ? Text : Color.Lerp(enabled ? HomeEdge : PanelBorder, new Color(255, 235, 156), gold);
        if (action == MenuAction.Update && !active) edge = VictoryGold;
        Color blue = active ? new Color(51, 80, 156) : enabled ? HomeFace : new Color(33, 41, 83);
        Color yellow = new(248, 194, 80);
        Color face = Color.Lerp(blue, active ? Color.Lerp(yellow, edge, 0.28f) : yellow, gold);
        Color depth = Color.Lerp(PanelFill, new Color(168, 101, 52), gold);
        if (back >= 0.5f)
        {
            action = MenuAction.Back;
            label = "BACK";
        }
        float opacity = visibility * Math.Min(1, MathF.Abs(back - 0.5f) * 5);
        Color ink = Color.Lerp(enabled ? Text : Muted, PanelFill, gold) * opacity;
        Color icon = Color.Lerp(active ? VictoryGold : enabled ? HomeAccent : Muted, PanelFill, gold) * opacity;

        bounds = DrawHomePlate(batch, bounds, edge, face, depth, visibility);
        Point center = bounds.Center;
        bool compact = bounds.Width < 280;
        if (action.HasValue)
            DrawHomeIcon(batch, action.Value, new Point(bounds.Left + (compact ? 20 : 25), center.Y), icon);
        int available = bounds.Width - (!action.HasValue ? 24 : compact ? 52 : 92);
        int labelX = center.X + (compact && action.HasValue ? 14 : 0);
        float scale = Math.Min(1f, available / largeFont.MeasureString(label).X);
        if (smallLabel || compact && scale < 0.75f)
        {
            scale = Math.Min(1.25f, available / smallFont.MeasureString(label).X);
            DrawCentered(batch, smallFont, label, labelX, center.Y - (int)(7 * scale), ink, scale);
        }
        else
            DrawCentered(batch, largeFont, label, labelX, center.Y - (int)(13 * scale), ink, scale);
        if (active && !compact && action.HasValue)
        {
            for (int i = -2; i <= 2; i++)
                batch.Draw(pixel, new Rectangle(bounds.Right - 30 + 4 * Math.Abs(i), center.Y + i * 4 - 2, 8, 4), icon);
        }
    }

    private void DrawHomeIcon(SpriteBatch batch, MenuAction action, Point center, Color tint)
    {
        // Seven rows of nine pixels. Each set bit is one block of the icon.
        ReadOnlySpan<ushort> rows = action switch
        {
            MenuAction.Play or MenuAction.Resume => [0b001000000, 0b001110000, 0b001111100, 0b001111111, 0b001111100, 0b001110000, 0b001000000],
            MenuAction.Back => [0b000100000, 0b001100000, 0b011100000, 0b111111111, 0b011100000, 0b001100000, 0b000100000],
            MenuAction.HowToPlay => [0b011101110, 0b100010001, 0b100010001, 0b100010001, 0b100010001, 0b111010111, 0b000111000],
            MenuAction.Settings => [0b000111000, 0b010111010, 0b011101110, 0b111000111, 0b011101110, 0b010111010, 0b000111000],
            MenuAction.About => [0b000111000, 0b000000000, 0b001111000, 0b000111000, 0b000111000, 0b000111000, 0b001111100],
            MenuAction.MatchHistory => [0b000000110, 0b000000110, 0b000110110, 0b000110110, 0b110110110, 0b110110110, 0b110110110],
            MenuAction.Update => [0b000111000, 0b000111000, 0b011111110, 0b001111100, 0b000010000, 0b100000001, 0b111111111],
            MenuAction.Exit or MenuAction.LeaveMatch => [0b111100000, 0b100000100, 0b100000110, 0b101111111, 0b100000110, 0b100000100, 0b111100000],
            _ => []
        };
        DrawPixelIcon(batch, rows, center, tint);
    }

    private void DrawPixelIcon(SpriteBatch batch, ReadOnlySpan<ushort> rows, Point center, Color tint, int size = 3)
    {
        for (int y = 0; y < rows.Length; y++)
        for (int x = 0; x < 9; x++)
            if ((rows[y] & (256 >> x)) != 0)
                batch.Draw(pixel, new Rectangle(center.X - 9 * size / 2 + x * size,
                    center.Y - 7 * size / 2 + y * size, size, size), tint);
    }
}

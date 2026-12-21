using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MainMenu
{
    private static Rectangle TabBounds(Rectangle panel, int index, int count, int top = 46, int height = 38)
    {
        const int gap = 6;
        int stride = (panel.Width - 28 + gap) / count;
        return new Rectangle(panel.Left + 14 + index * stride, panel.Top + top, stride - gap, height);
    }

    private static Rectangle GuideTab(Rectangle panel, int index) => TabBounds(panel, index, GuideActions.Length - 1);

    public static int GuidePageIndex(MenuAction page) => Array.IndexOf(GuideActions, page);

    // Map the taller guide to the same reveal timing as the other menu panels.
    private float GuideOpacity(int offset) => Reveal(offset * 4 / 5);

    private void DrawGuide(SpriteBatch batch, Rectangle panel, MenuAction page, int highlighted)
    {
        float opacity = GuideOpacity(46);
        if (opacity <= 0) return;
        for (int i = 0; i < GuideActions.Length - 1; i++)
        {
            Rectangle tab = GuideTab(panel, i);
            DrawMenuTab(batch, tab, GuideActions[i].ToString().ToUpperInvariant(), page == GuideActions[i], i == highlighted);
            if (opacity < 1) batch.Draw(pixel, tab, HomeFace * (1 - opacity));
        }

        switch (page)
        {
            case MenuAction.Units: DrawGuideUnits(batch, panel); break;
            case MenuAction.Weather: DrawGuideWeather(batch, panel); break;
            case MenuAction.Gamepad: DrawGuideGamepad(batch, panel); break;
            default: DrawGuideGeneral(batch, panel); break;
        }
    }

    private void GuideLine(SpriteBatch batch, Rectangle panel, int offset, string text, bool heading = false)
    {
        float scale = heading ? 1.5f : panel.Width >= 392 ? 1.25f : 1f;
        scale = Math.Min(scale, (panel.Width - 28) / smallFont.MeasureString(text).X);
        DrawCentered(batch, smallFont, text, panel.Center.X, panel.Top + offset,
            (heading ? HomeAccent : Text) * GuideOpacity(offset), scale);
    }

    private void DrawGuideGeneral(SpriteBatch batch, Rectangle panel)
    {
        void Line(int y, string text, bool heading = false) => GuideLine(batch, panel, y, text, heading);

        Line(94, "GROW YOUR ISLAND", true);
        Line(118, "Feed and house your people");
        Line(136, "Grow the economy and improve");
        Line(154, "welfare to score each round");
        Line(172, "High scores limit unrest");

        Line(202, "BUILD", true);
        Line(226, $"Move with {Bindings.Primary(GameAction.Up)}, {Bindings.Primary(GameAction.Left)}, {Bindings.Primary(GameAction.Down)}, {Bindings.Primary(GameAction.Right)}");
        Line(244, $"Click or press {Bindings.Primary(GameAction.Select)}");
        Line(262, "Hold and drag for more tiles");
        Line(280, "Move to choose, select to buy");
        Line(298, $"P2 cancels with {Bindings.Hint(1, GameAction.Pause)}");

        Line(328, "BOATS AND MAP", true);
        Line(352, "Select a boat to steer it");
        Line(370, $"Right-click or {Bindings.Primary(GameAction.Select)} releases it");
        Line(388, $"Hold {Bindings.Primary(GameAction.Details)} for the grid, coasts,");
        Line(406, "harbors and fort coverage");
    }

    private void DrawGuideGamepad(SpriteBatch batch, Rectangle panel)
    {
        void Line(int y, string text, bool heading = false) => GuideLine(batch, panel, y, text, heading);
        string select = ControllerBindings.Hint(PadAction.Select);

        Line(94, "LOCAL PLAY", true);
        Line(116, "Left stick or D-pad to navigate");
        Line(132, "LT to decrease, RT to increase");
        Line(148, "A to select, B to focus Back");
        Line(164, "A or B on Back to return");
        Line(180, "START to launch or resume");
        Line(196, $"{ControllerBindings.Hint(PadAction.Pause)} to pause");

        Line(214, "BUILD", true);
        Line(236, $"Tap {select} on land or hold and drag");
        Line(256, "Use movement controls to choose");
        Line(276, $"{select} to buy, {ControllerBindings.Hint(PadAction.Cancel)} to cancel");

        Line(306, "BOATS AND MAP", true);
        Line(332, $"{select} to take or release a boat");
        Line(352, "Use movement controls to steer");
        Line(372, $"Hold {ControllerBindings.Hint(PadAction.HalfSpeed)} for half speed");
        Line(392, $"Hold {ControllerBindings.Hint(PadAction.Details)} for map details");
    }

    private void DrawGuideUnits(SpriteBatch batch, Rectangle panel)
    {
        void Unit(int index, UnitKind kind, string title, string first, string second)
        {
            int offset = 91 + index * 42;
            float opacity = GuideOpacity(offset);
            if (opacity <= 0) return;
            int x = panel.Left + 52, y = panel.Top + offset;
            int right = panel.Right - 16;
            bool boats = kind == UnitKind.FishingBoat;
            batch.DrawSprite(unitIcons, BuildWheel.UnitSprite(kind), new Vector2(panel.Left + 30.5f, y + 18.5f),
                new Vector2(25), Color.White * opacity, Layout.Scale);
            batch.DrawString(smallFont, title, new Vector2(x, y), HomeAccent * opacity);
            string price = boats ? $"{Settlement.Cost(kind)} / {Settlement.Cost(UnitKind.PatrolBoat)} GOLD"
                : $"{Settlement.Cost(kind)} GOLD";
            batch.DrawString(smallFont, price, new Vector2(right - smallFont.MeasureString(price).X, y),
                VictoryGold * opacity);
            batch.DrawString(smallFont, first, new Vector2(x, y + 13), Text * opacity);
            batch.DrawString(smallFont, second, new Vector2(x, y + 25), Text * opacity);
        }

        Unit(0, UnitKind.Crop, "CROPS", "Feed 500 for up to 3 rounds", "Rain earns extra gold");
        Unit(1, UnitKind.School, "SCHOOL", "Better welfare and factory", "output, fewer births");
        Unit(2, UnitKind.Factory, "FACTORY", "4 gold a round plus bonuses", "Raises mortality");
        Unit(3, UnitKind.Fort, "FORT", "Blocks rebels in 3 x 3 tiles", "Shields fishers from attack");
        Unit(4, UnitKind.House, "HOUSE", "Houses 500, raises fertility", "and your housing score");
        Unit(5, UnitKind.Hospital, "HOSPITAL", "Better welfare and output", "More births, fewer deaths");
        Unit(6, UnitKind.Rebel, "REBEL", "Unrest sparks raids that hit", "buildings and lower scores");
        Unit(7, UnitKind.FishingBoat, "FISHING / PT", "Fishers earn gold and food", "PT boats fight pirates");
    }

    private void DrawGuideWeather(SpriteBatch batch, Rectangle panel)
    {
        float time = (float)homeTime.TotalSeconds;
        int frame = (int)(time * 8.8f);
        int interval = MatchScreen.WeatherDamageIntervalSeconds;
        void Entry(int offset, Rectangle sprite, string title, string first, string second, string third = null)
        {
            int center = panel.Center.X, y = panel.Top + offset;
            float opacity = GuideOpacity(offset);
            int gap = (int)(smallFont.MeasureString(title).X * 0.75f) + 14;
            batch.DrawSprite(atlas, sprite, new Vector2(center - gap - 18, y + 9), new Vector2(36, 34),
                Color.White * opacity, Layout.Scale);
            batch.DrawSprite(atlas, sprite, new Vector2(center + gap + 18, y + 9), new Vector2(36, 34),
                Color.White * opacity, Layout.Scale, SpriteEffects.FlipHorizontally);
            DrawCentered(batch, smallFont, title, center, y, HomeAccent * opacity, 1.5f);
            GuideLine(batch, panel, offset + 32, first);
            GuideLine(batch, panel, offset + 52, second);
            if (third != null) GuideLine(batch, panel, offset + 72, third);
        }

        Entry(111, MapLife.RainSprite(frame), "RAIN CLOUD",
            "Each crop under a rain cloud", "earns 1 gold per second");
        Entry(207, MapLife.StormSprite(frame), "TROPICAL STORM",
            $"Waters crops and has a {MatchScreen.StormDamagePercent}% chance",
            $"every {interval} seconds to destroy", "boats and buildings in its path");
        Entry(320, MapLife.HurricaneSprite((int)(time * 6)), "HURRICANE",
            "Pirates and steered boats sink", "on contact. Harbors are safe",
            $"Anchored boats and buildings risk {MatchScreen.HurricaneDamagePercent}% loss every {interval}s");
    }
}

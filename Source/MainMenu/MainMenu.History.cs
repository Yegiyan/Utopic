using System;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MainMenu
{
    // Row indices stay separate from the actions even when the list shrinks.
    public const int HistoryResults = MatchHistory.Limit, HistoryReplay = HistoryResults + 1,
        HistoryMutators = HistoryResults + 2, HistoryDelete = HistoryResults + 3,
        HistoryBack = HistoryResults + 4, HistoryConfirm = HistoryResults + 5, HistoryCancel = HistoryResults + 6;

    private ReplaySetup previewSetup;
    private MatchOptions historyPreview;
    private string[] historyPersonalities;

    private readonly struct HistoryLayout
    {
        public readonly Rectangle Panel, List, Details, Back;

        public HistoryLayout(int width)
        {
            int size = Math.Min(width - 32, 1140);
            Panel = new Rectangle((width - size) / 2, 84, size, 546);
            // Reserve room for all five player columns even at the minimum window width.
            int listWidth = Math.Min(size * 2 / 5, size - 510);
            List = new Rectangle(Panel.Left + 12, Panel.Top + 40, listWidth, 490);
            int left = List.Right + 24;
            Details = new Rectangle(left, Panel.Top, Panel.Right - 14 - left, Panel.Height);
            Back = new Rectangle(width / 2 - 108, 646, 216, 50);
        }

        public Rectangle Row(int index) => new(List.Left, List.Top + index * 49, List.Width, 46);

        public Rectangle Button(int action)
        {
            int slot = action switch
            {
                HistoryConfirm => 2,
                HistoryCancel => 3,
                _ => action - HistoryResults
            };
            int stride = (Details.Width + 8) / 4;
            return new Rectangle(Details.Left + slot * stride, Details.Top + 478, stride - 8, 48);
        }

        public int HitTest(Vector2 pointer, int count, bool confirming)
        {
            if (Back.Contains(pointer)) return HistoryBack;
            if (count == 0) return -1;
            if (confirming)
            {
                if (Button(HistoryConfirm).Contains(pointer)) return HistoryConfirm;
                if (Button(HistoryCancel).Contains(pointer)) return HistoryCancel;
                return -1;
            }
            for (int i = 0; i < count; i++)
                if (Row(i).Contains(pointer)) return i;
            for (int i = HistoryResults; i <= HistoryDelete; i++)
                if (Button(i).Contains(pointer)) return i;
            return -1;
        }
    }

    public static int HitTestHistory(int width, Vector2 pointer, int count, bool confirming) =>
        new HistoryLayout(width).HitTest(pointer, count, confirming);

    public void DrawHistory(SpriteBatch batch, MatchScreen match, int width, Vector2 pointer, int focus,
        MatchHistory history, int selection, bool confirming, bool showMutators, float time)
    {
        DrawSetupWater(batch, width, time, "MATCH HISTORY");
        var layout = new HistoryLayout(width);
        var panel = layout.Panel;
        DrawHomePlate(batch, panel, HomeEdge, HomeFace, PanelFill);
        int active = focus >= 0 ? focus : layout.HitTest(pointer, history.Count, confirming);
        if (history.Count == 0)
        {
            DrawHomeIcon(batch, MenuAction.MatchHistory, new Point(panel.Center.X, panel.Center.Y - 58), HomeAccent);
            DrawCentered(batch, largeFont, "NO MATCHES YET", panel.Center.X, panel.Center.Y - 20, VictoryGold);
            DrawCentered(batch, smallFont, "Your last 10 matches will appear here.", panel.Center.X, panel.Center.Y + 24, Text, 1.25f);
        }
        else
        {
            batch.Draw(pixel, new Rectangle(layout.List.Right + 11, panel.Top + 14, 2, 512), HomeEdge);
            int finishedX = layout.List.Left + layout.List.Width * 18 / 100;
            int durationX = layout.List.Left + layout.List.Width * 54 / 100;
            int versionX = layout.List.Left + layout.List.Width * 86 / 100;
            float scale = Math.Min(1f, layout.List.Width / 320f);
            DrawCentered(batch, smallFont, "FINISHED", finishedX, panel.Top + 14, HomeAccent, scale);
            DrawCentered(batch, smallFont, "TIME PLAYED", durationX, panel.Top + 14, HomeAccent, scale);
            DrawCentered(batch, smallFont, "VERSION", versionX, panel.Top + 14, HomeAccent, scale);
            for (int i = 0; i < history.Count; i++)
            {
                var entry = history[i];
                var row = layout.Row(i);
                bool current = selection == i;
                Color fill = current ? new Color(48, 79, 156) : active == i ? new Color(43, 66, 135)
                    : i % 2 == 0 ? PanelFill : new Color(23, 33, 75);
                batch.Draw(pixel, row, fill);
                if (current)
                    batch.Draw(pixel, new Rectangle(row.Left, row.Top, 4, row.Height), VictoryGold);
                var finished = entry.Ended.ToLocalTime();
                string date = finished.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                string clock = finished.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                string duration = TimeSpan.FromSeconds(entry.ElapsedSeconds).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
                DrawCentered(batch, smallFont, date, finishedX, row.Top + 6, current ? VictoryGold : Text, scale);
                DrawCentered(batch, smallFont, clock, finishedX, row.Top + 25, Muted, scale);
                DrawCentered(batch, smallFont, duration, durationX, row.Top + 6, Text, scale);
                DrawCentered(batch, smallFont, entry.EndedEarly ? "ENDED EARLY" : "COMPLETED", durationX,
                    row.Top + 25, entry.EndedEarly ? VictoryGold : Muted, scale);
                DrawCentered(batch, smallFont, entry.GameVersion ?? "-", versionX, row.Top + 15, Text, scale);
            }
            DrawHistoryDetails(batch, match, layout, history[selection], active, confirming, showMutators, time);
        }
        if (history.Message.Length > 0)
            DrawCentered(batch, smallFont, history.Message, width / 2, 631, VictoryGold);
        DrawHomeButton(batch, layout.Back, MenuAction.Back, "BACK", true, active == HistoryBack);
    }

    private void DrawHistoryDetails(SpriteBatch batch, MatchScreen match, HistoryLayout layout, ReplayHeader entry,
        int active, bool confirming, bool showMutators, float time)
    {
        var setup = entry.Setup;
        if (!ReferenceEquals(previewSetup, setup))
        {
            historyPreview = MatchOptions.FromReplay(setup);
            historyPersonalities = setup.Seats.Select((seat, i) =>
                seat.Player >= 0 || seat.Strategy == BotStrategy.Off ? null :
                MatchScreen.ResolveStrategy(seat.Strategy, seat.Seed, i).ToString().ToUpperInvariant()).ToArray();
            previewSetup = setup;
        }
        var area = layout.Details;
        if (showMutators)
            DrawHistoryMutators(batch, area, historyPreview);
        else
        {
            string mapName = setup.Classic ? MatchOptions.ClassicLabel(historyPreview.SoloClassicIsland) : "GENERATED ISLANDS";
            DrawCentered(batch, smallFont, mapName, area.Center.X, area.Top + 14, HomeAccent);
            var map = new Rectangle(area.Left, area.Top + 40, area.Width, 226);
            batch.Draw(pixel, map, PanelFill);
            map.Inflate(-4, -4);
            DrawWater(batch, map, time, 22);
            map.Inflate(-8, -8);
            match.DrawPreview(batch, setup.Width, map, historyPreview);

            int seedY = area.Top + 279;
            batch.DrawString(smallFont, "MAP SEED", new Vector2(area.Left + 10, seedY), HomeAccent);
            float seedWidth = smallFont.MeasureString(setup.Seed).X;
            batch.DrawString(smallFont, setup.Seed, new Vector2(area.Right - 10 - seedWidth, seedY), Text);
        }
        batch.Draw(pixel, new Rectangle(area.Left, area.Top + 305, area.Width, 2), HomeEdge);

        int islandX = area.Left + 10;
        int nameX = area.Left + area.Width / 6;
        int personalityX = area.Left + area.Width * 52 / 100;
        int botX = area.Left + area.Width * 77 / 100;
        int scoreX = area.Right - area.Width / 13;
        batch.DrawString(smallFont, "ISLAND", new Vector2(islandX, area.Top + 317), HomeAccent);
        batch.DrawString(smallFont, "PLAYERS", new Vector2(nameX, area.Top + 317), HomeAccent);
        DrawCentered(batch, smallFont, "BOT PERSONALITY", personalityX, area.Top + 317, HomeAccent);
        DrawCentered(batch, smallFont, "BOT SEED", botX, area.Top + 317, HomeAccent);
        DrawCentered(batch, smallFont, "SCORE", scoreX, area.Top + 317, HomeAccent);
        int best = entry.Islands.Max(island => island.Scores[^1]);
        for (int i = 0; i < entry.Islands.Length; i++)
        {
            var island = entry.Islands[i];
            string personality = historyPersonalities[i];
            bool bot = personality != null;
            int y = area.Top + 340 + i * 32;
            batch.Draw(pixel, new Rectangle(area.Left, y, area.Width, 30), i % 2 == 0 ? PanelFill : new Color(23, 33, 75));
            Color color = MatchScreen.IslandColor(i);
            batch.DrawString(smallFont, (i + 1).ToString(CultureInfo.InvariantCulture), new Vector2(islandX, y + 8), color);
            float nameWidth = personalityX - nameX - smallFont.MeasureString(personality ?? "-").X / 2 - 10;
            float scale = Math.Min(1f, nameWidth / smallFont.MeasureString(island.Name).X);
            batch.DrawString(smallFont, island.Name, new Vector2(nameX, y + 8), color,
                0, Vector2.Zero, scale, SpriteEffects.None, 0);
            DrawCentered(batch, smallFont, personality ?? "-", personalityX, y + 8, bot ? Text : Muted);
            DrawCentered(batch, smallFont, bot ? setup.Seats[i].Seed : "-", botX, y + 8, bot ? Text : Muted);
            int score = island.Scores[^1];
            DrawCentered(batch, smallFont, score.ToString(), scoreX, y + 8, score == best ? VictoryGold : Text);
        }

        void Button(int action, string label) =>
            DrawMenuTab(batch, layout.Button(action), label, false, active == action);
        if (confirming)
        {
            var prompt = Rectangle.Union(layout.Button(HistoryResults), layout.Button(HistoryReplay));
            DrawCentered(batch, smallFont, "DELETE MATCH?", prompt.Center.X, prompt.Center.Y - 10, VictoryGold);
            Button(HistoryConfirm, "DELETE");
            Button(HistoryCancel, "CANCEL");
        }
        else
        {
            Button(HistoryResults, "RESULTS");
            Button(HistoryReplay, "REPLAY");
            Button(HistoryMutators, showMutators ? "MAP" : "MUTATORS");
            Button(HistoryDelete, "DELETE");
        }
    }

    private void DrawHistoryMutators(SpriteBatch batch, Rectangle area, MatchOptions options)
    {
        DrawCentered(batch, smallFont, "MATCH MUTATORS", area.Center.X, area.Top + 14, HomeAccent);
        int width = (area.Width - 8) / 2;
        int left = area.Left, right = area.Right - width;
        void Setting(int x, int row, string label, int value)
        {
            int y = area.Top + 40 + row * 32;
            batch.Draw(pixel, new Rectangle(x, y, width, 30), PanelFill);
            batch.DrawString(smallFont, label, new Vector2(x + 10, y + 8), HomeAccent);
            string number = value.ToString(CultureInfo.InvariantCulture);
            float valueX = x + width - 10 - smallFont.MeasureString(number).X;
            batch.DrawString(smallFont, number, new Vector2(valueX, y + 8), VictoryGold);
        }
        Setting(left, 0, "WEATHER", options.WeatherCount);
        Setting(right, 0, "PIRATES", options.PirateCount);
        Setting(left, 1, "FISH", options.FishCount);
        Setting(right, 1, "STARTING GOLD", options.StartingGold);

        void Group(int x, string label, Color color, int start, int end)
        {
            int center = x + width / 2;
            DrawCentered(batch, smallFont, label, center, area.Top + 113, color);
            int y = area.Top + 136;
            for (int i = start; i < end; i++)
            {
                var mutator = options.Mutators[i];
                if (!mutator.Enabled) continue;
                batch.Draw(pixel, new Rectangle(x, y, width, 21), PanelFill);
                DrawCentered(batch, smallFont, mutator.Label, center, y + 4, Text);
                y += 23;
            }
            if (y == area.Top + 136) DrawCentered(batch, smallFont, "NONE", center, y + 4, Muted);
        }
        Group(left, "HELPFUL", new Color(130, 245, 184), 0, MatchOptions.HelpfulCount);
        Group(right, "HARMFUL", new Color(255, 164, 143), MatchOptions.HelpfulCount, options.Mutators.Length);
    }

    private static Rectangle ReplayButton(int width, int index) =>
        new(width / 2 - 76 + index * 78, 7, 74, 36);

    public static int HitTestReplay(int width, Vector2 pointer)
    {
        for (int i = 0; i < 3; i++)
            if (ReplayButton(width, i).Contains(pointer)) return i;
        return -1;
    }

    public void DrawReplay(SpriteBatch batch, int width, Vector2 pointer, float progress, bool paused, int speed, bool seeking)
    {
        int x = width / 2 - 150;
        int hover = HitTestReplay(width, pointer);
        DrawCentered(batch, smallFont, "REPLAY", x + 33, 15, VictoryGold);
        DrawMenuTab(batch, ReplayButton(width, 0), "BACK", false, hover == 0, 1);
        if (seeking)
            DrawCentered(batch, smallFont, "LOADING MAP", x + 227, 15, Text);
        else
        {
            DrawMenuTab(batch, ReplayButton(width, 1), paused ? "PLAY" : "PAUSE", paused, hover == 1, 1);
            DrawMenuTab(batch, ReplayButton(width, 2), $"{speed}X", false, hover == 2, 1);
        }
        batch.Draw(pixel, new Rectangle(x, 46, 300, 4), HomeEdge);
        batch.Draw(pixel, new Rectangle(x, 46, (int)(300 * progress), 4), VictoryGold);
    }
}

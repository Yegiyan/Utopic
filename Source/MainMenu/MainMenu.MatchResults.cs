using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MainMenu
{
    private static readonly MenuAction[] ResultsActions =
        [MenuAction.ResultsScore, MenuAction.ResultsGold, MenuAction.ResultsCensus, MenuAction.ViewMap, MenuAction.Back];

    private const int ScorePixel = 4;
    private const int ScoreAxisLabelOffset = 10;
    private const float GraphPlayerLabelScale = 0.65f;
    private static readonly Color VictoryGold = new(255, 222, 132);
    private static readonly Color ResultsEdge = new(62, 62, 62);
    private static readonly Color ResultsFace = new(18, 18, 18);
    private static readonly Color ResultsDepth = new(32, 32, 32);
    private static readonly Color ResultsAccent = new(202, 202, 202);

    private static Rectangle ResultsArea(int width)
    {
        int size = Math.Min(width - 32, 1160);
        return new Rectangle((width - size) / 2, 100, size, 526);
    }

    private static Rectangle ResultsChart(Rectangle area)
    {
        int awardsWidth = Math.Max(268, area.Width * 32 / 100);
        return new Rectangle(area.Left, 266, area.Width - awardsWidth - 20, area.Bottom - 266);
    }

    private static Rectangle ResultsButtonBounds(int width, MenuAction action)
    {
        Rectangle area = ResultsArea(width);
        const int y = 648, height = 48;
        int buttonWidth = Math.Min(222, area.Width / 4);
        if (action == MenuAction.Back)
            return new Rectangle(area.Left, y, buttonWidth, height);
        if (action == MenuAction.ViewMap)
            return new Rectangle(area.Right - buttonWidth, y, buttonWidth, height);

        const int gap = 8, metricHeight = 38;
        Rectangle chart = ResultsChart(area);
        int stride = Math.Min(116, (chart.Width - buttonWidth) / 3);
        int right = chart.Right - (MenuAction.ResultsCensus - action) * stride;
        return new Rectangle(right - (stride - gap), y + (height - metricHeight) / 2, stride - gap, metricHeight);
    }

    private void DrawResultsButtons(SpriteBatch batch, int width, Vector2 pointer, int focus, MatchResults results)
    {
        float opacity = results.ButtonsOpacity;
        if (opacity <= 0) return;
        for (int i = 0; i < ResultsActions.Length; i++)
        {
            MenuAction action = ResultsActions[i];
            Rectangle bounds = ResultsButtonBounds(width, action);
            bool active = focus >= 0 ? focus == i : bounds.Contains(pointer);
            bool current = action - MenuAction.ResultsScore == (int)results.Metric;
            Color edge = active ? Text : current ? Color.WhiteSmoke : new Color(99, 99, 99);
            Color fill = current ? new Color(224, 224, 224) : active ? new Color(66, 66, 66) : new Color(39, 39, 39);
            Rectangle face = DrawHomePlate(batch, bounds, edge, fill,
                current ? new Color(144, 144, 144) : ResultsFace, shadow: Color.Black);
            if (action is MenuAction.Back or MenuAction.ViewMap)
            {
                bool back = action == MenuAction.Back;
                if (back)
                    DrawHomeIcon(batch, action, new Point(face.Left + 20, face.Center.Y), active ? VictoryGold : ResultsAccent);
                DrawCentered(batch, largeFont, back ? "BACK" : "VIEW MAP", face.Center.X + (back ? 14 : 0),
                    face.Center.Y - 13, Text);
            }
            else
            {
                var metric = (ResultsMetric)(action - MenuAction.ResultsScore);
                DrawCentered(batch, smallFont, metric.ToString().ToUpperInvariant(), face.Center.X, face.Center.Y - 8,
                    current ? ResultsFace : Text, 1.25f);
            }
            if (opacity < 1) batch.Draw(pixel, bounds, Color.Black * (1 - opacity));
        }
    }

    public void DrawMatchResults(SpriteBatch batch, int width, Vector2 pointer, int focus, MatchResults results)
    {
        float titleOpacity = results.TitleOpacity;
        if (titleOpacity <= 0) return;

        const string title = "MATCH RESULTS";
        Rectangle area = ResultsArea(width);
        Rectangle chart = ResultsChart(area);
        int awardsLeft = chart.Right + 20;
        var awards = new Rectangle(awardsLeft, area.Top, area.Right - awardsLeft, area.Height);
        int awardsRule = (awards.Width - (int)largeFont.MeasureString("AWARDS").X) / 2 - 16;
        // Align the outer ends of both headings, even before the awards appear.
        int inset = awardsRule - (int)MathF.Round(awardsRule * 0.75f);
        DrawResultsHeader(batch, area, title, titleOpacity, inset);
        float graphOpacity = results.GraphOpacity;
        if (graphOpacity <= 0) return;

        // Center the replay until the winner is announced, then make room for the awards.
        float slide = results.GraphSlide;
        chart.X += (int)MathF.Round((area.Center.X - chart.Center.X) * (1 - slide));
        DrawStandings(batch, chart, results, graphOpacity);
        DrawResultsGraph(batch, chart, results, graphOpacity);
        if (results.AwardsHeadingOpacity > 0)
            DrawResultsStats(batch, awards, results, awardsRule, inset);
        DrawResultsButtons(batch, width, pointer, focus, results);
    }

    private void DrawStandings(SpriteBatch batch, Rectangle chart, MatchResults results, float graphOpacity)
    {
        int center = chart.Center.X;

        bool tied = results.WinnerCount > 1;
        string victoryMessage = results.PlayerCount == 1 ? "FINAL SCORE"
            : tied ? $"{results.WinnerCount} PLAYERS TIED" : "IS VICTORIOUS!";
        const int victoryMessageY = 167;
        const int legendNameY = 156, legendScoreY = 197;
        const float maxLegendNameScale = 0.8f, maxWinnerNameScale = 1.8f;
        int legendWidth = Math.Min(184, chart.Width / results.PlayerCount);
        int legendLeft = center - results.PlayerCount * legendWidth / 2;
        float winnerTransition = results.WinnerTransition;
        float loserOpacity = 1f - winnerTransition;
        for (int player = 0; player < results.PlayerCount; player++)
        {
            bool winner = player == results.Winner;
            if (!winner && loserOpacity <= 0f) continue;

            int labelCenter = legendLeft + player * legendWidth + legendWidth / 2;
            float movement = winner ? winnerTransition : 0f;
            int x = (int)MathF.Round(MathHelper.Lerp(labelCenter, center, movement));
            string name = results.PlayerName(player);
            string winnerTitle = tied && winner ? "TIE GAME" : name;
            bool showingTie = tied && winner && movement > 0f;
            string title = showingTie ? winnerTitle : name;
            float titleWidth = largeFont.MeasureString(title).X;
            float legendNameScale = Math.Min(maxLegendNameScale, (legendWidth - 10) / titleWidth);
            float winnerNameScale = Math.Min(maxWinnerNameScale, (chart.Width - 32) / largeFont.MeasureString(winnerTitle).X);
            var nameBounds = ResultsTextBoundsY(winnerTitle);
            float winnerNameY = 132 - (nameBounds.Top + nameBounds.Bottom) * winnerNameScale / 2;
            float scale = MathHelper.Lerp(legendNameScale, winnerNameScale, movement);
            Color color = (showingTie ? Text : results.PlayerColor(player)) * (graphOpacity * (winner ? 1f : loserOpacity));
            float left = MathF.Round(x - titleWidth * scale / 2);
            float legendY = legendNameY + largeFont.LineSpacing * (maxLegendNameScale - legendNameScale) / 2;
            float y = MathF.Round(MathHelper.Lerp(legendY, winnerNameY, movement));
            batch.DrawString(largeFont, title, new Vector2(left, y), color * (winner ? results.WinnerOpacity : 1f),
                0, Vector2.Zero, scale, SpriteEffects.None, 0);
            string score = ((int)MathF.Round(results.ScoreAt(player, results.ScoreProgress))).ToString();
            float scoreScale = winner ? results.WinnerScoreScale : 1f;
            int scoreY = legendScoreY;
            if (winner && movement > 0)
            {
                var scoreBounds = ResultsTextBoundsY(score);
                float scoreCenter = (scoreBounds.Top + scoreBounds.Bottom) / 2;
                const float finalCenter = 230;
                scoreY = (int)MathF.Round(MathHelper.Lerp(legendScoreY + scoreCenter, finalCenter, movement) -
                    scoreCenter * scoreScale);
            }
            DrawCentered(batch, largeFont, score, x, scoreY, color, scoreScale);
        }

        int visibleCharacters = (int)(results.VictoryRevealProgress * victoryMessage.Length);
        if (visibleCharacters > 0)
        {
            float left = MathF.Round(center - largeFont.MeasureString(victoryMessage).X / 2);
            batch.DrawString(largeFont, victoryMessage[..visibleCharacters], new Vector2(left, victoryMessageY), VictoryGold);
            float glow = MathHelper.SmoothStep(0, 1, results.VictoryRevealProgress);
            for (int side = -1; side <= 1; side += 2)
            {
                int x = center + side * (center - (int)left + 34);
                for (int i = -2; i <= 2; i++)
                {
                    int radius = 2 - Math.Abs(i);
                    batch.Draw(pixel, new Rectangle(x - 2 - radius * 3, victoryMessageY + 14 + 3 * i,
                        4 + radius * 6, 3), VictoryGold * glow);
                }
            }
        }
    }

    private void DrawResultsDividers(SpriteBatch batch, Rectangle bounds, int y, int available, int inset, float opacity)
    {
        int length = available - inset;
        if (length <= 0) return;
        batch.Draw(pixel, new Rectangle(bounds.Left + inset, y, length, 3), ResultsEdge * opacity);
        batch.Draw(pixel, new Rectangle(bounds.Right - available, y, length, 3), ResultsEdge * opacity);
    }

    private void DrawResultsHeader(SpriteBatch batch, Rectangle area, string title, float opacity, int inset)
    {
        int center = area.Center.X;
        float textWidth = largeFont.MeasureString(title).X;
        float scale = Math.Min(2f, (area.Width - 168) / textWidth);
        int offset = (int)(textWidth * scale / 2) + 50;
        DrawHeading(batch, title, center, 54 - (int)(15 * scale), scale, depth: 5, opacity: opacity,
            faceColor: VictoryGold, bevel: ResultsEdge, shadow: Color.Black);
        for (int side = -1; side <= 1; side += 2)
            DrawTrophy(batch, center + side * offset, 54, opacity);
        int rule = area.Width / 2 - offset - 36;
        if (rule > 12) DrawResultsDividers(batch, area, 54, rule, inset, opacity);
    }

    private void DrawTrophy(SpriteBatch batch, int x, int y, float opacity)
    {
        ReadOnlySpan<ushort> cup =
        [
            0b0011111111100, 0b1111111111111, 0b1011111111101, 0b1011111111101,
            0b0111111111110, 0b0001111111000, 0b0000111110000, 0b0000011100000,
            0b0000001000000, 0b0000011100000, 0b0001111111000
        ];
        for (int row = 0; row < cup.Length; row++)
        for (int col = 0; col < 13; col++)
        {
            if ((cup[row] & (1 << (12 - col))) == 0) continue;
            Color tint = row == 0 || (col == 3 && row < 5) ? new Color(255, 244, 196)
                : col >= 9 || row is 7 or 10 ? new Color(196, 124, 49) : new Color(248, 194, 80);
            batch.Draw(pixel, new Rectangle(x - 19 + col * 3, y - 16 + row * 3, 3, 3), tint * opacity);
        }
    }

    private (float Top, float Bottom) ResultsTextBoundsY(string text)
    {
        int top = int.MaxValue, bottom = int.MinValue;
        foreach (char letter in text)
        {
            if (letter == ' ') continue;
            var glyph = headingGlyphs[letter];
            top = Math.Min(top, glyph.Cropping.Y);
            bottom = Math.Max(bottom, glyph.Cropping.Y + glyph.BoundsInTexture.Height);
        }
        return (top, bottom);
    }

    private void DrawResultsStats(SpriteBatch batch, Rectangle area, MatchResults results, int awardsRule, int inset)
    {
        const int headerHeight = 44, panelHeight = 106, gap = 5;
        int height = headerHeight + 4 * panelHeight + 3 * gap;
        var bounds = new Rectangle(area.Left, area.Bottom - height, area.Width, height);
        float headingOpacity = results.AwardsHeadingOpacity;
        DrawCentered(batch, largeFont, "AWARDS", bounds.Center.X, bounds.Top + 4, VictoryGold * headingOpacity);
        DrawResultsDividers(batch, bounds, bounds.Top + 19, awardsRule, inset, headingOpacity);
        if (headingOpacity < 1) return;

        int panelIndex = 0;
        Rectangle PanelBounds(int index) => new(bounds.Left, bounds.Top + headerHeight + index * (panelHeight + gap),
            bounds.Width, panelHeight);

        Point DrawAwardPanel(string title, int player, string detail)
        {
            Rectangle panel = PanelBounds(panelIndex++);
            Rectangle face = DrawHomePlate(batch, panel, ResultsEdge, ResultsFace, ResultsDepth, shadow: Color.Black);
            int available = face.Width - 112;
            float titleScale = Math.Min(1.25f, available / smallFont.MeasureString(title).X);
            DrawCentered(batch, smallFont, title, face.Center.X, face.Top + 7, Text, titleScale);
            string name = results.PlayerName(player);
            Color color = results.PlayerColor(player);
            float scale = Math.Min(1, available / largeFont.MeasureString(name).X);
            SpriteFont font = scale < 0.55f ? smallFont : largeFont;
            if (font == smallFont) scale = Math.Min(1.25f, available / font.MeasureString(name).X);
            int y = face.Top + 32 + (int)MathF.Round((largeFont.LineSpacing - font.LineSpacing * scale) / 2);
            DrawCentered(batch, font, name, face.Center.X, y, color, scale);
            float detailScale = Math.Min(1.25f, available / smallFont.MeasureString(detail).X);
            DrawCentered(batch, smallFont, detail, face.Center.X, face.Top + 66, ResultsAccent, detailScale);
            return new Point(face.Left + 30, face.Center.Y);
        }

        foreach (var award in results.Awards)
        {
            Point center = DrawAwardPanel(award.Title, award.Player, award.Detail);
            DrawAwardIcon(batch, award.Kind, center);
        }
        // Fade each complete panel, including its icon.
        for (int i = 0; i < panelIndex; i++)
        {
            float opacity = results.AwardOpacity(i);
            if (opacity >= 1) continue;
            batch.Draw(pixel, PanelBounds(i), Color.Black * (1 - opacity));
        }
    }

    private void DrawAwardIcon(SpriteBatch batch, AwardKind kind, Point center)
    {
        void Icon(ReadOnlySpan<ushort> rows, Color color) => DrawPixelIcon(batch, rows, center, color, size: 4);
        switch (kind)
        {
            case AwardKind.BestRound:
                Icon([0b000010000, 0b000111000, 0b111111111, 0b011111110, 0b001111100, 0b001101100, 0b010000010], VictoryGold);
                break;
            case AwardKind.PeakPopulation:
                batch.Draw(pixel, new Rectangle(center.X - 16, center.Y + 2, 8, 12), new Color(255, 145, 102));
                batch.Draw(pixel, new Rectangle(center.X - 4, center.Y - 6, 8, 20), new Color(100, 184, 255));
                batch.Draw(pixel, new Rectangle(center.X + 8, center.Y - 14, 8, 28), new Color(91, 255, 181));
                break;
            case AwardKind.MostUnrest:
                Icon([0b001111100, 0b011111110, 0b110010011, 0b110010011, 0b011101110, 0b001111100, 0b001010100], Color.White);
                break;
            case AwardKind.PerfectStorm:
                Icon([0b000011110, 0b000111100, 0b001111000, 0b011111110, 0b000111100, 0b001110000, 0b011000000], new Color(205, 235, 255));
                break;
            case AwardKind.ModelSociety:
                Icon([0b011000110, 0b111101111, 0b111111111, 0b011111110, 0b001111100, 0b000111000, 0b000010000], new Color(104, 238, 161));
                break;
            case AwardKind.FleetAdmiral:
                Icon([0b000111000, 0b000101000, 0b001111100, 0b000010000, 0b100010001, 0b110010011, 0b011111110], Color.LightSkyBlue);
                break;
            case AwardKind.NavalWarfare:
                Icon([0b110000011, 0b011000110, 0b001101100, 0b000111000, 0b010111010, 0b001101100, 0b010000010], Color.Salmon);
                break;
            case AwardKind.TheComeback:
                Icon([0b000011111, 0b000000111, 0b000001101, 0b001011001, 0b011110000, 0b110100000, 0b100000000], Color.Turquoise);
                break;
            case AwardKind.SweatAndTears:
                Icon([0b101100110, 0b110011000, 0b101100110, 0b110011000, 0b100000000, 0b100000000, 0b100000000], Color.White);
                break;
            case AwardKind.LawAndOrder:
                Icon([0b000010000, 0b011111110, 0b011101110, 0b011000110, 0b011101110, 0b001111100, 0b000010000], VictoryGold);
                break;
        }
    }

    private void DrawResultsGraph(SpriteBatch batch, Rectangle chart, MatchResults results, float opacity)
    {
        DrawHomePlate(batch, chart, ResultsEdge, new Color(10, 10, 10), ResultsDepth, shadow: Color.Black);
        int gutter = Math.Clamp(chart.Width / 5, 136, 166);
        const int axisWidth = 76;
        int plotWidth = (chart.Width - axisWidth - gutter) / ScorePixel * ScorePixel;
        var graph = new Rectangle(chart.Left + axisWidth, chart.Top + 60, plotWidth, 236);
        const int divisions = 4;
        int tickIncrement = results.Metric switch
        {
            ResultsMetric.Gold => 10,
            ResultsMetric.Census => 100,
            _ => 50
        };
        int rounding = divisions * tickIncrement;
        int maximum = Math.Max(rounding, (results.GraphMaximum + rounding - 1) / rounding * rounding);
        Color grid = new(48, 48, 48);
        Color axisColor = Color.Silver;
        DrawHomeIcon(batch, MenuAction.MatchHistory, new Point(chart.Left + 32, chart.Top + 26), ResultsAccent);
        batch.DrawString(largeFont, results.Metric.ToString().ToUpperInvariant(),
            new Vector2(chart.Left + 58, chart.Top + 11), Text);

        static string FormatTime(int seconds) => $"{seconds / 60:00}:{seconds % 60:00}";
        string clock = FormatTime(results.MatchElapsedSeconds);
        const float clockScale = 1.5f;
        float endLabelOpacity = results.GraphEndTransition;
        float right = chart.Right - 20;
        if (results.EndedEarly)
        {
            string total = $"/ {FormatTime(results.MatchDurationSeconds)}";
            right -= smallFont.MeasureString(total).X + 8;
            batch.DrawString(smallFont, total, new Vector2(right + 8, chart.Top + 17), axisColor * endLabelOpacity);
        }
        float clockX = MathF.Round(right - smallFont.MeasureString(clock).X * clockScale);
        batch.DrawString(smallFont, clock, new Vector2(clockX, chart.Top + 15), Color.White,
            0, Vector2.Zero, clockScale, SpriteEffects.None, 0);

        for (int tick = 0; tick <= divisions; tick++)
        {
            int y = graph.Bottom - tick * graph.Height / divisions;
            string label = (tick * maximum / divisions).ToString();
            float x = graph.Left - 9 - smallFont.MeasureString(label).X;
            batch.DrawString(smallFont, label, new Vector2(x, y - 8), axisColor);
            batch.Draw(pixel, new Rectangle(graph.Left - 4, y, graph.Width + 5, 1), tick == 0 ? axisColor : grid);
        }

        int roundCount = results.RoundCount;
        int maxTicks = Math.Min(10, graph.Width / (roundCount >= 100 ? 40 : 30));
        int roundDivisions = Math.Min(roundCount, maxTicks);
        // Prefer evenly spaced round numbers, including on narrow screens.
        for (int n = roundDivisions; n >= 5; n--)
        {
            if (roundCount % n != 0) continue;
            roundDivisions = n;
            break;
        }
        int roundLabelY = graph.Bottom + ScoreAxisLabelOffset;
        for (int tick = 0; tick <= roundDivisions; tick++)
        {
            int round = tick * roundCount / roundDivisions;
            int x = graph.Left + round * graph.Width / roundCount;
            batch.Draw(pixel, new Rectangle(x, graph.Top, 1, graph.Height + 5), round == 0 ? axisColor : grid);
            DrawCentered(batch, smallFont, round.ToString(), x, roundLabelY, axisColor);
        }
        DrawCentered(batch, smallFont, "ROUND", graph.Center.X, roundLabelY + smallFont.LineSpacing + 5, axisColor);

        float progress = results.GraphProgress;
        float otherTraceOpacity = MathHelper.Lerp(1f, 0.65f, endLabelOpacity);
        int labelLeft = graph.Right + ScorePixel + 10;
        int maxLabelWidth = chart.Right - labelLeft - 12;
        Span<(int Player, int Y, float Value)> endpoints = stackalloc (int, int, float)[results.PlayerCount];
        for (int player = 0; player < results.PlayerCount; player++)
        {
            if (progress <= 0) continue;

            float traceOpacity = results.IsWinner(player) ? 1f : otherTraceOpacity;
            Color color = results.PlayerColor(player) * traceOpacity;
            int endY = DrawGraphTrace(batch, graph, results, player, maximum, progress, color);
            endpoints[player] = (player, endY, results.GraphValueAt(player, 1f));
        }
        if (endLabelOpacity > 0)
        {
            const int minSpacing = 17;
            // Different final values can round to the same row of pixels.
            endpoints.Sort(static (first, second) => first.Value == second.Value
                ? first.Player.CompareTo(second.Player)
                : second.Value.CompareTo(first.Value));
            int nextY = graph.Top;
            for (int i = 0; i < endpoints.Length; i++)
            {
                var (player, endY, _) = endpoints[i];
                Color color = results.PlayerColor(player) * endLabelOpacity;
                int labelY = Math.Clamp(endY, nextY, graph.Bottom + 1 - (endpoints.Length - 1 - i) * minSpacing);
                nextY = labelY + minSpacing;
                if (labelY != endY)
                {
                    int connectorX = graph.Right + ScorePixel;
                    batch.Draw(pixel, new Rectangle(connectorX, Math.Min(endY, labelY), 1, Math.Abs(labelY - endY) + 1), color);
                    batch.Draw(pixel, new Rectangle(connectorX + 1, labelY, 6, 1), color);
                }

                string label = results.PlayerName(player);
                float scale = Math.Min(GraphPlayerLabelScale, maxLabelWidth / largeFont.MeasureString(label).X);
                SpriteFont font = scale < 0.55f ? smallFont : largeFont;
                if (font == smallFont) scale = Math.Min(1f, maxLabelWidth / font.MeasureString(label).X);
                float y = MathF.Round(labelY - font.LineSpacing * scale / 2);
                batch.DrawString(font, label, new Vector2(labelLeft, y), color, 0, Vector2.Zero,
                    scale, SpriteEffects.None, 0);
            }
        }
        if (opacity < 1) batch.Draw(pixel, chart, Color.Black * (1 - opacity));
    }

    private int DrawGraphTrace(SpriteBatch batch, Rectangle graph, MatchResults results, int player, int maximum,
        float progress, Color color)
    {
        const int thickness = 3;
        int columns = Math.Max(graph.Width / ScorePixel, results.RoundCount);
        int rows = graph.Height / ScorePixel;
        int lastColumn = (int)MathF.Round(progress * columns);
        int previousY = graph.Bottom - (int)MathF.Round(results.GraphValueAt(player, 0f) * rows / maximum) * ScorePixel;
        for (int column = 0; column <= lastColumn; column++)
        {
            float time = column == lastColumn ? progress : (float)column / columns;
            int row = (int)MathF.Round(results.GraphValueAt(player, time) * rows / maximum);
            int x = graph.Left + column * graph.Width / columns;
            int stepWidth = column == columns ? ScorePixel : (column + 1) * graph.Width / columns - column * graph.Width / columns;
            int y = graph.Bottom - row * ScorePixel;
            if (y != previousY)
            {
                int connectorTop = y < previousY ? y + thickness : previousY;
                batch.Draw(pixel, new Rectangle(x, connectorTop, Math.Min(thickness, stepWidth), Math.Abs(y - previousY)), color);
            }
            batch.Draw(pixel, new Rectangle(x, y, stepWidth, thickness), color);
            previousY = y;
        }

        return previousY + thickness / 2;
    }
}

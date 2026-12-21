using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace Utopic;

internal sealed partial class MainMenu
{
    private readonly record struct Target(int Index, Rectangle Bounds, bool RightPanel = false);

    // Each panel wraps vertically. Move across a row before crossing the gap to the other panel.
    private static int MoveFocus(List<Target> targets, int selected, int horizontal, int vertical)
    {
        int current = targets.FindIndex(item => item.Index == selected);
        if (current < 0) return targets[0].Index;
        Target from = targets[current];
        Point origin = from.Bounds.Center;
        var best = (int.MaxValue, int.MaxValue, int.MaxValue);
        foreach (Target target in targets)
        {
            if (target.Index == from.Index) continue;
            Point delta = target.Bounds.Center - origin;
            bool samePanel = from.RightPanel == target.RightPanel;
            bool sameRow = target.Bounds.Top < from.Bounds.Bottom && from.Bounds.Top < target.Bounds.Bottom;
            (int, int, int) rank;
            if (horizontal != 0)
            {
                if (horizontal * delta.X <= 0 || samePanel && !sameRow) continue;
                rank = (samePanel ? 0 : 1, samePanel ? 0 : Math.Abs(delta.Y), Math.Abs(delta.X));
            }
            else
            {
                if (!samePanel || sameRow) continue;
                int distance = vertical * delta.Y;
                rank = (distance > 0 ? 0 : 1, distance, Math.Abs(delta.X));
            }
            if (rank.CompareTo(best) >= 0) continue;
            best = rank;
            selected = target.Index;
        }
        return selected;
    }

    public static int MoveSetupFocus(int width, int selected, int horizontal, int vertical, MatchOptions options)
    {
        List<Target> targets = new(40);
        if (options.Multiplayer)
        {
            // Use the same eligibility rules as keyboard navigation for locked and inactive seats.
            for (int i = NextPlayerField(StartIndex, 1, options); i >= FirstLocalField; i = NextPlayerField(i, 1, options))
            {
                var (name, device, island) = LocalBounds(width, LocalPlayerIndex(i));
                Rectangle bounds = LocalFace(i) ? FaceBounds(name) : LocalName(i) ? name : LocalDropdown(i) ? device : island;
                bounds.Y = name.Y;
                bounds.Height = name.Height;
                targets.Add(new(i, bounds));
            }
        }
        else
        {
            targets.Add(new(MatchOptions.PlayerIslandIndex, OptionBounds(width, MatchOptions.PlayerIslandIndex, false)));
            if (!options.Observing) targets.Add(new(MouseInputIndex, OptionBounds(width, MatchOptions.Count, false)));
            targets.Add(new(PlayerNameIndex, LeftFooterBounds(width)));
        }
        for (int i = MatchOptions.IslandCountIndex; i < MatchOptions.Count; i++)
            targets.Add(new(i, OptionBounds(width, i, options.Multiplayer)));
        targets.Add(new(MutatorsIndex, OptionBounds(width, MatchOptions.Count + 1, options.Multiplayer)));
        targets.Add(new(BackIndex, BackBounds(width)));

        targets.Add(new(SeedIndex, SeedBounds(width), true));
        targets.Add(new(GenerateIndex, GenerateBounds(width), true));
        for (int i = 0; i < options.ClassicButtonCount; i++)
            targets.Add(new(ClassicIndex + i, ClassicBounds(width, i), true));
        if (!options.UsesClassicIslands)
            for (int i = 0; i < IslandShapeOptions.Count; i++)
                targets.Add(new(MatchOptions.Count + i, SliderBounds(width, i), true));
        targets.Add(new(BotOptionsIndex, BotOptionsBounds(width), true));
        targets.Add(new(StartIndex, StartBounds(width), true));
        return MoveFocus(targets, selected, horizontal, vertical);
    }

    public static int MoveLobbyFocus(int width, int selected, int horizontal, int vertical, NetworkSession session)
    {
        var layout = new LobbyLayout(width, session);
        var room = session.Room;
        int count = room.IslandCount;
        List<Target> targets = new(count + 5) { new(LobbyBack, layout.Back) };
        if (!room.Watching)
        {
            for (int i = 0; i < count; i++)
                if (room.Available(i) || !session.IsHost && room.Island == i)
                    targets.Add(new(FirstIsland + i, layout.IslandButton(i, count)));
            targets.Add(new(RandomChoice, layout.IslandButton(count, count)));
        }
        if (session.IsHost)
        {
            if (session.Internet != null) targets.Add(new(CopyOnline, layout.Online));
            targets.Add(new(CopyLan, layout.Lan));
            if (session.CanStart) targets.Add(new(StartNetworkMatch, layout.Start));
            targets.Add(new(LobbyMouse, layout.MouseToggle));
        }
        return MoveFocus(targets, selected, horizontal, vertical);
    }

    public static int MoveBotFocus(int width, int selected, int horizontal, int vertical, MatchOptions options)
    {
        List<Target> targets = new(BotBackIndex(options) + 1);
        for (int i = 0; i < options.BotCount; i++)
        {
            Rectangle row = BotRow(width, i, options);
            int seed = i * BotFieldsPerRow(options);
            targets.Add(new(seed, BotSeedBounds(row, options)));
            if (!options.Multiplayer)
            {
                int left = BotArrow(row, false).Left;
                targets.Add(new(seed + 1, new Rectangle(left, row.Top, row.Right - left, row.Height)));
            }
        }
        if (options.BotCount > 0)
            targets.Add(new(BotPaceIndex(options), BotRow(width, options.BotCount, options)));
        targets.Add(new(BotBackIndex(options), BotBackBounds(width, options)));
        return MoveFocus(targets, selected, horizontal, vertical);
    }
}

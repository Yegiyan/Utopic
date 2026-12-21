using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace Utopic;

internal enum BuildKind { Farm, Housing, Workshop, School, Clinic, Harbor }
internal enum WeatherKind { Rain, Gale }

internal sealed class IslandMatch
{
    public const int Width = 28;
    public const int Height = 16;

    public static readonly Point[] Directions = [new(1, 0), new(0, 1), new(-1, 0), new(0, -1)];
    public static readonly (string Name, int Cost, string Detail)[] Catalog =
    [
        ("Farm", 12, "Feeds 70 people"),
        ("Housing", 22, "Houses 85 people"),
        ("Workshop", 30, "Earns 12 gold each round"),
        ("School", 26, "Raises services and output"),
        ("Clinic", 32, "Raises services and growth"),
        ("Harbor", 24, "Launches a fishing boat")
    ];

    private readonly Random random;
    private readonly int[,] land = new int[Width, Height];
    private readonly Building[,] buildings = new Building[Width, Height];
    private int tick;
    private readonly int fishCount;
    private readonly bool weatherEnabled;

    public IslandMatch(int rounds, int seconds, int startingGold, int fishCount, bool weatherEnabled, int seed)
    {
        Rounds = rounds;
        Seconds = seconds;
        this.fishCount = fishCount;
        this.weatherEnabled = weatherEnabled;
        random = new Random(seed);
        Players = [new("Juniper", new Point(6, 7), startingGold), new("Aster", new Point(21, 8), startingGold)];
        MakeIsland(0, Players[0].Cursor, 5.4, 5.65);
        MakeIsland(1, Players[1].Cursor, 5.65, 5.3);
        for (int i = 0; i < 2; i++)
        {
            buildings[Players[i].Cursor.X, Players[i].Cursor.Y] = new(BuildKind.Housing);
            SetNotice(i, "Build farms to feed your island.");
        }

        RefillFish();
        Remaining = Seconds;
    }

    public int Rounds { get; }
    public int Seconds { get; }
    public int Round { get; private set; } = 1;
    public double Remaining { get; private set; }
    public bool Reviewing { get; private set; }
    public bool Finished => Reviewing && Round == Rounds;
    public Player[] Players { get; }
    public List<Point> Fish { get; } = [];
    public Point? Weather { get; private set; }
    public WeatherKind WeatherType { get; private set; }

    public sealed class Player(string name, Point cursor, int gold)
    {
        public string Name { get; } = name;
        public Point Cursor { get; set; } = cursor;
        public int Gold { get; set; } = gold;
        public int Population { get; set; } = 125;
        public int Score { get; set; }
        public int Catch { get; set; }
        public Point? Boat { get; set; }
        public Point? BoatTarget { get; set; }
        public string Notice { get; set; } = "";
        public RoundResult Result { get; set; }
    }

    public sealed class Building(BuildKind kind)
    {
        public BuildKind Kind { get; } = kind;
        public int Wear { get; set; }
    }

    public readonly record struct IslandStats(int Food, int Homes, int Workshops, int Schools, int Clinics);
    public readonly record struct RoundResult(int Food, int Housing, int Economy, int Services, int Income, int Growth)
    {
        public int Points => Food + Housing + Economy + Services;
    }

    public static bool OnBoard(Point point) => point.X >= 0 && point.X < Width && point.Y >= 0 && point.Y < Height;
    public int Owner(Point point) => OnBoard(point) ? land[point.X, point.Y] - 1 : -1;
    public Building At(Point point) => OnBoard(point) ? buildings[point.X, point.Y] : null;

    private void MakeIsland(int index, Point center, double rx, double ry)
    {
        for (int y = 1; y < Height - 1; y++)
        for (int x = 1; x < Width - 1; x++)
        {
            double dx = (x - center.X) / rx;
            double dy = (y - center.Y) / ry;
            double edge = 1 + Math.Sin(y * 1.3 + index) * 0.19 + Math.Cos(x * 1.1 - y * 0.7) * 0.15;
            if (dx * dx + dy * dy < edge)
                land[x, y] = index + 1;
        }

        // Retain only land that connects to the island's starting settlement.
        var connected = new HashSet<Point> { center };
        var queue = new Queue<Point>();
        queue.Enqueue(center);
        while (queue.TryDequeue(out Point point))
        {
            foreach (Point direction in Directions)
            {
                Point next = point + direction;
                if (Owner(next) == index && connected.Add(next))
                    queue.Enqueue(next);
            }
        }

        foreach (Point point in Grid())
        {
            if (Owner(point) == index && !connected.Contains(point))
                land[point.X, point.Y] = 0;
        }
    }

    private static IEnumerable<Point> Grid()
    {
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
            yield return new Point(x, y);
    }

    public Point? Coast(Point point)
    {
        foreach (Point offset in Directions)
        {
            Point next = point + offset;
            if (OnBoard(next) && Owner(next) < 0)
                return next;
        }

        return null;
    }

    private string PlacementIssue(int index, BuildKind kind, Point point)
    {
        if (Owner(point) != index)
            return "Choose a tile on your island.";
        if (At(point) != null)
            return "That tile is already occupied.";
        if (kind == BuildKind.Harbor && Players[index].Boat != null)
            return "You already have a fishing boat.";
        if (kind == BuildKind.Harbor && Coast(point) == null)
            return "Harbors need a coastal tile.";
        if (Players[index].Gold < Catalog[(int)kind].Cost)
            return "The treasury is too low.";
        return null;
    }

    public bool Build(int index, BuildKind kind, Point point)
    {
        if (Reviewing)
            return false;
        string issue = PlacementIssue(index, kind, point);
        if (issue != null)
        {
            SetNotice(index, issue);
            return false;
        }

        Player player = Players[index];
        var (name, cost, _) = Catalog[(int)kind];
        player.Gold -= cost;
        buildings[point.X, point.Y] = new(kind);
        if (kind == BuildKind.Harbor)
            player.Boat = Coast(point);
        SetNotice(index, kind == BuildKind.Harbor ? "Boat launched. Select a water tile." : name + " built.");
        return true;
    }

    public void Sail(int index, Point target)
    {
        Player player = Players[index];
        if (Reviewing || !OnBoard(target))
            return;
        if (player.Boat == null)
        {
            SetNotice(index, "Build a harbor to launch a boat.");
            return;
        }
        if (Owner(target) >= 0)
        {
            SetNotice(index, "Choose open water for your boat.");
            return;
        }

        player.BoatTarget = target;
        SetNotice(index, "Fishing route set.");
    }

    private void SetNotice(int index, string notice) => Players[index].Notice = notice;

    public IslandStats GetStats(int index)
    {
        int food = Players[index].Boat != null ? 55 + Players[index].Catch * 10 : 0;
        int homes = 0, workshops = 0, schools = 0, clinics = 0;
        foreach (Point point in Grid())
        {
            if (Owner(point) != index)
                continue;
            switch (At(point)?.Kind)
            {
                case BuildKind.Farm: food += 70; break;
                case BuildKind.Housing: homes += 85; break;
                case BuildKind.Workshop: workshops++; break;
                case BuildKind.School: schools++; break;
                case BuildKind.Clinic: clinics++; break;
            }
        }

        return new(food, homes, workshops, schools, clinics);
    }

    private void RefillFish()
    {
        while (Fish.Count < fishCount)
        {
            Point candidate = new(random.Next(Width), random.Next(Height));
            if (Owner(candidate) < 0 && !Fish.Contains(candidate))
                Fish.Add(candidate);
        }
    }

    public void Advance(double seconds)
    {
        if (Reviewing)
            return;
        Remaining = Math.Max(0, Remaining - seconds);
        int elapsed = (int)(Seconds - Remaining);
        while (tick < elapsed)
        {
            tick++;
            Step();
        }

        if (Remaining == 0)
            ScoreRound();
    }

    private void Step()
    {
        if (weatherEnabled)
            StepWeather();
        for (int i = 0; i < Players.Length; i++)
            StepBoat(i);

        if (tick % 5 == 0)
            RefillFish();
    }

    private Dictionary<Point, Point> WaterRoutes(Point start)
    {
        var steps = new Dictionary<Point, Point> { [start] = start };
        var queue = new Queue<Point>();
        queue.Enqueue(start);
        while (queue.TryDequeue(out Point current))
        {
            foreach (Point offset in Directions)
            {
                Point next = current + offset;
                if (!OnBoard(next) || Owner(next) >= 0 || steps.ContainsKey(next))
                    continue;
                steps[next] = current == start ? next : steps[current];
                queue.Enqueue(next);
            }
        }
        return steps;
    }

    private void StepBoat(int index)
    {
        Player player = Players[index];
        if (player.Boat is not Point boat)
            return;

        if (player.BoatTarget is Point target)
        {
            var steps = WaterRoutes(boat);
            if (steps.TryGetValue(target, out Point next))
                player.Boat = boat = next;
            else
                SetNotice(index, "No water route reaches that tile.");
            if (boat == target || !steps.ContainsKey(target))
                player.BoatTarget = null;
        }

        if (Fish.Remove(boat))
        {
            player.Catch++;
            player.Gold += 6;
            SetNotice(index, "Fish landed. +6 gold and +10 food.");
        }
    }

    private void StepWeather()
    {
        if (Weather is Point cloud)
        {
            Point next = new(cloud.X + 1, Math.Clamp(cloud.Y + (tick % 3 == 0 ? 1 : 0), 0, Height - 1));
            Weather = OnBoard(next) ? next : null;
            if (Weather == null)
                return;

            for (int y = next.Y - 1; y <= next.Y + 1; y++)
            {
                Point point = new(next.X, y);
                int index = Owner(point);
                if (index < 0 || At(point) is not Building building)
                    continue;
                if (WeatherType == WeatherKind.Rain && building.Kind == BuildKind.Farm)
                    Players[index].Gold += 2;
                if (WeatherType == WeatherKind.Gale && building.Kind == BuildKind.Farm && random.Next(4) == 0)
                {
                    buildings[point.X, point.Y] = null;
                    SetNotice(index, "A gale damaged a farm.");
                }
            }
        }
        else if (tick % 9 == 3)
        {
            Weather = new Point(0, random.Next(2, Height - 4));
            WeatherType = random.Next(3) == 0 ? WeatherKind.Gale : WeatherKind.Rain;
        }
    }

    private void ScoreRound()
    {
        for (int i = 0; i < Players.Length; i++)
        {
            Player player = Players[i];
            IslandStats stats = GetStats(i);
            int production = stats.Workshops * (12 + Math.Min(8, stats.Schools * 2)) + player.Catch * 6;
            int income = 26 + production - player.Catch * 6;
            int foodPoints = Math.Min(30, stats.Food * 30 / player.Population);
            int housingPoints = Math.Min(30, stats.Homes * 30 / player.Population);
            int growth = Math.Min(foodPoints, housingPoints) / 4 + stats.Clinics * 3 - 3;
            player.Result = new(foodPoints, housingPoints, Math.Min(25, production),
                Math.Min(15, stats.Schools * 5 + stats.Clinics * 6), income, growth);
            player.Score += player.Result.Points;
            player.Gold += income;
            player.Population += growth;
        }

        Reviewing = true;
    }

    public void NextRound()
    {
        if (!Reviewing || Finished)
            return;
        Round++;
        Remaining = Seconds;
        tick = 0;
        Weather = null;
        Reviewing = false;
        foreach (Player player in Players)
            player.Catch = 0;
        foreach (Point point in Grid())
        {
            if (At(point) is { Kind: BuildKind.Farm } farm && ++farm.Wear >= 3)
            {
                buildings[point.X, point.Y] = null;
                SetNotice(Owner(point), "A farm expired after three renewals.");
            }
        }
        RefillFish();
    }
}

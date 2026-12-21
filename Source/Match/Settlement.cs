using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Utopic;

internal enum UnitKind { Crop, School, Factory, Fort, House, Hospital, PatrolBoat, FishingBoat, Rebel }

internal sealed class Settlement(bool[,] buildable, int startingGold, MatchRule rules = MatchRule.None, bool inactive = false)
{
    public MatchRule Rules => rules;
    public int FortProtectionRadius => rules.HasFlag(MatchRule.FortifiedCoasts) ? 2 : 1;
    public static readonly TimeSpan RebelFlashDuration = TimeSpan.FromSeconds(3);
    private readonly bool[,] terrain = buildable;
    private readonly List<(Point Cell, Color Tint, TimeSpan Remaining)> rebelFlashes = [];
    public IReadOnlyList<(Point Cell, Color Tint, TimeSpan Remaining)> RebelFlashes => rebelFlashes;
    public sealed class Structure(UnitKind kind)
    {
        public UnitKind Kind { get; } = kind;
        public Color? RebelSponsorColor { get; init; }
        public int Age;
    }

    public sealed class Boat(UnitKind kind, Vector2 position)
    {
        public int Id { get; init; }
        public UnitKind Kind { get; } = kind;
        public Vector2 Position = position;
        public bool FacesLeft;
    }

    public readonly Dictionary<Point, Structure> Buildings = [];
    public readonly List<Boat> Boats = [];
    public readonly List<(Point Cell, UnitKind Kind, SpriteBreakup Breakup, Color? RebelSponsorColor)> DestroyedStructures = [];
    public readonly List<(Boat Boat, SpriteBreakup Breakup)> SinkingBoats = [];
    public string Name { get; init; } = "";
    public Color AccentColor { get; init; } = Color.White;
    public Color CardColor { get; init; } = Color.Black;
    public (int Gold, int Census, int Score)? LastRound { get; private set; }
    public bool Inactive { get; } = inactive;
    public int Gold = inactive ? 0 : startingGold;
    public int PurchaseCount { get; private set; }
    private const int StartingPopulation = 1000;
    private int RoundStipend => rules.HasFlag(MatchRule.SelfSufficient) ? 0 : 10;
    private int roundStartCensus = StartingPopulation;
    private long incomeProgress, cropIncomeProgress;
    public float Population = inactive ? 0 : StartingPopulation, Fertility = 4, Mortality = 1.1f;
    public float RoundGDP, GDP, PreviousScore, Score;
    public int TotalRebels;
    public int PeakFleet, EnemyBoatsSunk, PiratesSunk, LongestPeace;
    private int peacefulRounds;
    private bool hadRebels;
    public int WeatherStructuresLost;

    public static int Cost(UnitKind kind) => kind switch
    {
        UnitKind.Crop => 3, UnitKind.School => 35, UnitKind.Factory or UnitKind.PatrolBoat => 40,
        UnitKind.Fort => 50, UnitKind.House => 60, UnitKind.Hospital => 75,
        UnitKind.FishingBoat => 25, UnitKind.Rebel => 30, _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static bool IsBoat(UnitKind kind) => kind is UnitKind.FishingBoat or UnitKind.PatrolBoat;

    public static int AffordableCount(UnitKind kind, int gold) => Math.Max(0, gold / Cost(kind));

    private bool IsBuildable(Point cell) =>
        (uint)cell.X < terrain.GetLength(0) && (uint)cell.Y < terrain.GetLength(1) && terrain[cell.X, cell.Y];

    public IEnumerable<Point> AvailableBuildCells() =>
        AvailableBuildCells(new Rectangle(0, 0, terrain.GetLength(0), terrain.GetLength(1)));

    public IEnumerable<Point> AvailableBuildCells(Rectangle selection, Point? start = null)
    {
        bool reverseX = start?.X == selection.Right - 1;
        bool reverseY = start?.Y == selection.Bottom - 1;
        for (int row = 0; row < selection.Height; row++)
        for (int column = 0; column < selection.Width; column++)
        {
            int x = reverseX ? selection.Right - 1 - column : selection.Left + column;
            int y = reverseY ? selection.Bottom - 1 - row : selection.Top + row;
            var cell = new Point(x, y);
            if (IsBuildable(cell) && !Buildings.ContainsKey(cell))
                yield return cell;
        }
    }

    public string PurchaseStructures(Rectangle selection, UnitKind kind, Point? start = null)
    {
        if (kind == UnitKind.Rebel || IsBoat(kind)) return "UNIT UNAVAILABLE";
        var available = AvailableBuildCells(selection, start);
        int affordable = AffordableCount(kind, Gold);
        if (affordable == 0) return available.Any() ? "NEED GOLD" : "TILE OCCUPIED";

        Point[] cells = available.Take(affordable).ToArray();
        if (cells.Length == 0) return "TILE OCCUPIED";

        foreach (Point cell in cells)
            Buildings.Add(cell, new(kind));
        SpendGold(Cost(kind) * cells.Length);
        return null;
    }

    private Point RandomCell(Random random) => new(random.Next(terrain.GetLength(0)), random.Next(terrain.GetLength(1)));

    public bool Protected(Point cell) => Buildings.Any(pair => pair.Value.Kind == UnitKind.Fort &&
        Math.Abs(pair.Key.X - cell.X) <= FortProtectionRadius &&
        Math.Abs(pair.Key.Y - cell.Y) <= FortProtectionRadius);

    public string Purchase(Point cell, UnitKind kind, Vector2? dock)
    {
        if (kind == UnitKind.Rebel) return "UNIT UNAVAILABLE";
        if (!IsBuildable(cell)) return "CHOOSE LAND";
        int cost = Cost(kind);
        if (Gold < cost) return "NEED GOLD";
        if (IsBoat(kind))
        {
            if (!dock.HasValue) return "DOCK BLOCKED";
            Boats.Add(new(kind, dock.Value) { Id = PurchaseCount + 1 });
            PeakFleet = Math.Max(PeakFleet, Boats.Count);
        }
        else
        {
            if (Buildings.ContainsKey(cell)) return "TILE OCCUPIED";
            Buildings.Add(cell, new(kind));
        }
        SpendGold(cost);
        return null;
    }

    private void SpendGold(int amount)
    {
        Gold -= amount;
        PurchaseCount++;
    }

    public void Earn(int amount)
    {
        Gold += amount;
        RoundGDP += amount;
    }

    public void CatchFish() => Earn(rules.HasFlag(MatchRule.BountifulSeas) ? 2 : 1);

    public void SinkPirate()
    {
        PiratesSunk++;
        if (rules.HasFlag(MatchRule.PirateBounties)) Earn(10);
    }

    public void AccrueCropIncome(TimeSpan elapsed, int wateredCrops)
    {
        // Each covered crop earns one gold per second. Combine time from all covered crops.
        cropIncomeProgress += elapsed.Ticks * wateredCrops;
        Earn((int)(cropIncomeProgress / TimeSpan.TicksPerSecond));
        cropIncomeProgress %= TimeSpan.TicksPerSecond;
    }

    // The governor and the live economy use the same income, census and score rules.
    internal readonly record struct Economy(int Factories, int Schools, int Hospitals, int Houses, int Crops, int Fishers)
    {
        public int Income => 4 * Factories + Fishers + Math.Min(30, (Schools + Hospitals) * Factories + Hospitals);
        public int Food => Crops + Fishers;
        public Economy Adding(UnitKind kind) => kind switch
        {
            UnitKind.Factory => this with { Factories = Factories + 1 },
            UnitKind.School => this with { Schools = Schools + 1 },
            UnitKind.Hospital => this with { Hospitals = Hospitals + 1 },
            UnitKind.House => this with { Houses = Houses + 1 },
            UnitKind.Crop => this with { Crops = Crops + 1 },
            UnitKind.FishingBoat => this with { Fishers = Fishers + 1 },
            _ => this
        };
    }

    public Economy MeasureEconomy()
    {
        int factories = 0, schools = 0, hospitals = 0, houses = 0, crops = 0, fishingBoats = 0;
        foreach (var building in Buildings.Values)
            switch (building.Kind)
            {
                case UnitKind.Factory: factories++; break;
                case UnitKind.School: schools++; break;
                case UnitKind.Hospital: hospitals++; break;
                case UnitKind.House: houses++; break;
                case UnitKind.Crop: crops++; break;
            }
        foreach (var boat in Boats)
            if (boat.Kind == UnitKind.FishingBoat) fishingBoats++;

        return new(factories, schools, hospitals, houses, crops, fishingBoats);
    }

    public void AccrueIncome(TimeSpan elapsed, TimeSpan roundLength)
    {
        if (Inactive) return;
        int incomePerRound = MeasureEconomy().Income;

        // Keep fractional gold in units of elapsed ticks so stable income pays out exactly.
        long roundTicks = roundLength.Ticks;
        incomeProgress += elapsed.Ticks * incomePerRound;
        Earn((int)(incomeProgress / roundTicks));
        incomeProgress %= roundTicks;
    }

    public string PurchaseRebel(Settlement opponent, Point cell)
    {
        if (opponent == this || opponent.Inactive) return "CHOOSE RIVAL LAND";
        if (!opponent.IsBuildable(cell)) return "CHOOSE LAND";
        if (opponent.Buildings.ContainsKey(cell)) return "TILE OCCUPIED";
        if (opponent.Protected(cell)) return "FORT PROTECTED";
        int cost = Cost(UnitKind.Rebel);
        if (Gold < cost) return "NEED GOLD";

        opponent.PlaceRebel(cell, this);
        SpendGold(cost);
        return null;
    }

    public void DestroyStructure(Point cell)
    {
        if (Buildings.Remove(cell, out var structure))
            DestroyedStructures.Add((cell, structure.Kind, new SpriteBreakup(), structure.RebelSponsorColor));
    }

    public void DestroyBoatAt(int index)
    {
        Boat boat = Boats[index];
        Boats.RemoveAt(index);
        if (rules.HasFlag(MatchRule.SalvageRights)) Gold += Cost(boat.Kind) / 2;
        SinkingBoats.Add((boat, new SpriteBreakup()));
    }

    public void UpdateDestructions(float seconds)
    {
        DestroyedStructures.RemoveAll(structure => structure.Breakup.Advance(seconds));
        SinkingBoats.RemoveAll(boat => boat.Breakup.Advance(seconds));
    }

    public void UpdateRebelFlashes(TimeSpan elapsed)
    {
        for (int i = rebelFlashes.Count - 1; i >= 0; i--)
        {
            var (cell, tint, remaining) = rebelFlashes[i];
            remaining -= elapsed;
            if (remaining <= TimeSpan.Zero)
                rebelFlashes.RemoveAt(i);
            else
                rebelFlashes[i] = (cell, tint, remaining);
        }
    }

    public (float Fertility, float Mortality, float Population, float Points) Forecast(Economy economy, float gdp)
    {
        var (f, s, h, a, c, b) = economy;
        float fertility = Math.Min(6.4f, Fertility + 0.3f * (c + h - s) + 0.1f * a);
        float mortality = Math.Clamp(Mortality + 0.1f * f - 0.3f * h, 0.2f, 6.4f);
        float population = Math.Clamp(Population + Population * (fertility / 100) - Population * (mortality / 100), 0, 9999);
        float perHundred = population / 100;
        float points = perHundred == 0 ? 0 : Math.Min(30, a * 500 / perHundred / 3)
            + Math.Min(30, gdp * 100 / perHundred / 12)
            + Math.Min(30, (b + c) * 500 / perHundred / 3);
        return (fertility, mortality, population, Math.Min(100, points + s + h));
    }

    public bool EndRound(Random random)
    {
        if (Inactive) return false;
        Gold += RoundStipend;
        int startingScore = (int)MathF.Ceiling(Score);
        float roundScore;
        (Fertility, Mortality, Population, roundScore) = Forecast(MeasureEconomy(), RoundGDP);

        // Stretch both the random expiry checks and the hard lifetime limit.
        int cropInterval = rules.HasFlag(MatchRule.FertileSoil) ? 2 : 1;
        foreach (var (cell, building) in Buildings)
            if (building.Kind == UnitKind.Crop && ++building.Age % cropInterval == 0 &&
                (building.Age >= 3 * cropInterval || random.NextSingle() < 0.25f))
                Buildings.Remove(cell);

        bool rebelDestroyedBuilding = ProcessRebels(roundScore, random);
        peacefulRounds = hadRebels ? 0 : peacefulRounds + 1;
        LongestPeace = Math.Max(LongestPeace, peacefulRounds);
        hadRebels = Buildings.Values.Any(building => building.Kind == UnitKind.Rebel);
        int census = (int)MathF.Ceiling(Population);
        Score += roundScore;
        LastRound = ((int)RoundGDP + RoundStipend, census - roundStartCensus, (int)MathF.Ceiling(Score) - startingScore);
        roundStartCensus = census;
        GDP += RoundGDP;
        RoundGDP = 0;
        PreviousScore = roundScore;
        return rebelDestroyedBuilding;
    }

    private bool GenerateRebel(Random random)
    {
        for (int i = 0; i < 500; i++)
        {
            Point cell = RandomCell(random);
            if (!terrain[cell.X, cell.Y] || Protected(cell) || Buildings.GetValueOrDefault(cell)?.Kind == UnitKind.Rebel)
                continue;
            return PlaceRebel(cell);
        }
        return false;
    }

    private bool PlaceRebel(Point cell, Settlement sponsor = null)
    {
        bool destroyedBuilding = Buildings.ContainsKey(cell);
        Buildings[cell] = new(UnitKind.Rebel)
        {
            RebelSponsorColor = sponsor == null ? null : Color.Lerp(sponsor.CardColor, sponsor.AccentColor, 0.5f)
        };
        rebelFlashes.RemoveAll(flash => flash.Cell == cell);
        rebelFlashes.Add((cell, sponsor?.AccentColor ?? Color.Black, RebelFlashDuration));
        TotalRebels++;
        hadRebels = true;
        return destroyedBuilding;
    }

    private bool ProcessRebels(float roundScore, Random random)
    {
        float change = roundScore - PreviousScore;
        bool destroyedBuilding = !rules.HasFlag(MatchRule.PeacefulPeople) &&
            (change < -10 || roundScore < 30) && GenerateRebel(random);
        float penaltyChance = rules.HasFlag(MatchRule.CivilUnrest) ? 0.98f : 0.49f;
        foreach (var (cell, building) in Buildings)
        {
            if (building.Kind != UnitKind.Rebel) continue;
            if (change > 10 || roundScore > 70)
            {
                DestroyStructure(cell);
                return destroyedBuilding;
            }
            if (random.NextSingle() < penaltyChance) Score -= random.Next(15);
        }
        Score = Math.Max(0, Score);
        return destroyedBuilding;
    }
}

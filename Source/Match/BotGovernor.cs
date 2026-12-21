using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Utopic;

internal sealed class BotGovernor(int island, BotStrategy strategy, string seed, Random random, float interval)
{
    public readonly record struct PurchaseOrder(int Island, Point Cell, UnitKind Kind)
    {
        public Point[] ExtraCrops { get; init; } = [];
    }

    private const float CropPatchChance = 0.25f;
    private enum BuildFocus { Farming, Fishing, Industry, Housing, Education, Defense }

    public string StrategyLabel { get; } = strategy.ToString().ToUpperInvariant();
    public string Seed { get; } = seed;
    public bool HuntsFishingBoats => strategy is BotStrategy.Aggressive or BotStrategy.Balanced;
    public Settlement.Boat RetaliationTarget { get; private set; }
    public bool BuyingForRetaliation;
    public Vector2 Cursor;
    public PurchaseOrder? PendingPurchase;
    public float BuildWait;
    public Settlement.Boat BoatTarget;
    public Settlement.Boat Helm;
    public float HelmCommitmentRemaining;
    public readonly Queue<Vector2> Route = new();
    public float NavigationDelay;
    public Point? IdleHover;
    public float IdleWait = 3f + island;
    public float PirateHuntRemaining;
    public readonly Random IdleRandom = new(island);
    private float purchaseDelay = 0.6f + random.NextSingle();
    private readonly BuildFocus usualFocus = (BuildFocus)random.Next(Enum.GetValues<BuildFocus>().Length);
    // Keep secondary preferences stable while the bot saves up or waits for a dock.
    private readonly int[] preferences = Array.ConvertAll(Enum.GetValues<UnitKind>(), _ => random.Next(-14, 15));
    private int lastRaidRound = -10;
    private int? raidTarget;
    private int raidDeadline;
    private readonly Dictionary<(Settlement.Boat Patrol, Settlement.Boat Fisher), bool> mercy = new();
    private const float FishingLossWindow = 60f;
    private const float FishingPause = 90f;
    private float recentFishingLoss, fishingPauseRemaining;

    public void UpdateFishingTimers(float seconds)
    {
        recentFishingLoss = Math.Max(0, recentFishingLoss - seconds);
        fishingPauseRemaining = Math.Max(0, fishingPauseRemaining - seconds);
    }

    public void RecordFishingLoss()
    {
        if (recentFishingLoss > 0 || fishingPauseRemaining > 0)
        {
            fishingPauseRemaining = FishingPause;
            if (PendingPurchase?.Kind == UnitKind.FishingBoat) PendingPurchase = null;
        }
        recentFishingLoss = FishingLossWindow;
    }

    public bool SparesFishingBoat(Settlement.Boat patrol, Settlement owner, Settlement.Boat fisher)
    {
        if (RetaliationTarget != null && owner.Boats.Contains(RetaliationTarget)) return false;

        // Course planning and every frame of contact share one 75% roll per pair.
        var pair = (patrol, fisher);
        if (mercy.TryGetValue(pair, out bool spare)) return spare;
        spare = random.Next(4) < 3;
        mercy.Add(pair, spare);
        return spare;
    }

    public void ForgetBoat(Settlement.Boat boat)
    {
        foreach (var pair in mercy.Keys)
            if (pair.Patrol == boat || pair.Fisher == boat) mercy.Remove(pair);
    }

    public void RetaliateAgainst(int rival, int round, Settlement.Boat attacker)
    {
        raidTarget = rival;
        raidDeadline = round + 1;
        if (attacker == null) return;
        RetaliationTarget = attacker;
        if (!BuyingForRetaliation) PendingPurchase = null;
        ReleaseHelm();
        purchaseDelay = interval;
    }

    public bool NeedsPatrolBoat(Settlement home) =>
        RetaliationTarget != null && !home.Boats.Exists(boat => boat.Kind == UnitKind.PatrolBoat);

    // Reserve enough to launch the counterattack as soon as the dock clears.
    public int PurchaseBudget(Settlement home) =>
        home.Gold - (NeedsPatrolBoat(home) ? Settlement.Cost(UnitKind.PatrolBoat) : 0);

    public void EndRetaliation()
    {
        RetaliationTarget = null;
        if (BuyingForRetaliation) PendingPurchase = null;
        BuyingForRetaliation = false;
        ReleaseHelm();
    }

    public bool ReadyToBuy(float seconds)
    {
        purchaseDelay -= seconds;
        if (purchaseDelay > 0) return false;
        purchaseDelay = interval;
        return true;
    }

    public void ReleaseHelm()
    {
        Helm = BoatTarget = null;
        HelmCommitmentRemaining = 0;
        Route.Clear();
        NavigationDelay = 0;
        PirateHuntRemaining = 0;
    }

    public PurchaseOrder? PlanPurchase(Settlement[] settlements, Rectangle land, bool dockFree, bool fishAvailable,
        bool rivalFishers, int round, int roundsLeft, Func<int, Point, bool> inStormPath = null)
    {
        var home = settlements[island];
        int budget = PurchaseBudget(home);
        if (budget < Settlement.Cost(UnitKind.Crop)) return null;
        var counts = new int[(int)UnitKind.Rebel + 1];
        foreach (var building in home.Buildings.Values) counts[(int)building.Kind]++;
        foreach (var boat in home.Boats) counts[(int)boat.Kind]++;
        int Count(UnitKind kind) => counts[(int)kind];

        int fishers = Count(UnitKind.FishingBoat), factories = Count(UnitKind.Factory);
        int houses = Count(UnitKind.House), schools = Count(UnitKind.School), hospitals = Count(UnitKind.Hospital);
        int food = fishers + Count(UnitKind.Crop);
        // Food and housing each cap at 30 points in the round's per-capita score.
        int target = Math.Max(1, (int)MathF.Ceiling(home.Population * 0.0018f));
        bool passive = strategy == BotStrategy.Passive, aggressive = strategy == BotStrategy.Aggressive;
        Point[] empty = home.AvailableBuildCells(land).ToArray();
        bool recovering = fishingPauseRemaining > 0;
        BuildFocus focus = recovering ? BuildFocus.Industry : usualFocus;
        int foodReserve = food == 0 && empty.Length > 0 ? Settlement.Cost(UnitKind.Crop) : 0;
        if (raidTarget is int attacker && round <= raidDeadline && round > lastRaidRound &&
            budget >= Settlement.Cost(UnitKind.Rebel) + foodReserve &&
            PlanRaid(settlements, aggressive, inStormPath, attacker) is PurchaseOrder response)
            return response;

        UnitKind choice = UnitKind.Crop;
        float best = float.NegativeInfinity;
        void Consider(UnitKind kind, float priority)
        {
            if (Settlement.IsBoat(kind) ? !dockFree : empty.Length == 0) return;
            // Establish a shore economy before expanding the fleet while land is available.
            if (Settlement.IsBoat(kind) && home.Boats.Count > 0 && houses + factories == 0 && empty.Length > 0) return;
            // A food shortage or the final round makes spending now preferable to saving.
            if ((roundsLeft == 1 || food < target && empty.Length > 0) && budget < Settlement.Cost(kind)) return;
            // When food runs out, keep enough gold for a crop after any other investment.
            if (foodReserve > 0 && kind != UnitKind.Crop && kind != UnitKind.FishingBoat &&
                budget - Settlement.Cost(kind) < foodReserve) return;
            priority += preferences[(int)kind];
            if (priority > best) (choice, best) = (kind, priority);
        }

        if (food < target)
        {
            float cropPriority = food == 0 ? 125 : 108;
            if (focus == BuildFocus.Farming) cropPriority += 12;
            Consider(UnitKind.Crop, recovering ? 180 : cropPriority);
        }
        if (RetaliationTarget == null && !recovering && fishAvailable &&
            (fishers == 0 || focus == BuildFocus.Fishing && food < target) && budget >= Settlement.Cost(UnitKind.FishingBoat))
            Consider(UnitKind.FishingBoat, focus == BuildFocus.Fishing ? 135 - 12 * fishers : passive ? 122 : 99);
        if (factories == 0 || factories < 6 && roundsLeft > 2)
        {
            float priority = factories == 0 ? (passive ? 98 : 114) : 88 - 7 * factories;
            if (focus == BuildFocus.Industry) priority += factories == 0 ? 34 : 10;
            Consider(UnitKind.Factory, priority);
        }
        if (houses < target)
        {
            float priority = houses == 0 ? (passive ? 117 : 101) : 87 - 3 * houses;
            if (focus == BuildFocus.Housing) priority += houses == 0 ? 32 : 12;
            Consider(UnitKind.House, priority);
        }
        if (focus == BuildFocus.Education && schools == 0)
            Consider(UnitKind.School, 132);
        else if (factories > 0 && schools < factories + 1)
            Consider(UnitKind.School, 73 - schools * 4 + (focus is BuildFocus.Industry or BuildFocus.Education ? 10 : 0));
        if (hospitals < factories && (home.Mortality > 1 || schools > 0))
            Consider(UnitKind.Hospital, 75 - hospitals * 6);
        if (Count(UnitKind.Fort) == 0)
        {
            if (focus == BuildFocus.Defense && houses + factories > 0)
                Consider(UnitKind.Fort, 120);
            else if (home.TotalRebels >= 2 && roundsLeft > 2 && houses + factories > 0)
                Consider(UnitKind.Fort, 110);
            else if (houses + factories >= 2)
                Consider(UnitKind.Fort, passive ? 91 : 72);
        }
        if (RetaliationTarget == null && rivalFishers && Count(UnitKind.PatrolBoat) == 0)
        {
            if (aggressive)
                Consider(UnitKind.PatrolBoat, 107);
            else if (strategy == BotStrategy.Balanced && food >= target)
                Consider(UnitKind.PatrolBoat, 82);
        }
        if (houses >= target && food >= target)
            Consider(UnitKind.School, 45); // Extra welfare continues to count after housing and food cap.

        bool canRaid = !passive && factories > 0 && food > 0 && round - lastRaidRound >= (aggressive ? 2 : 4);
        if (canRaid && budget >= Settlement.Cost(UnitKind.Rebel) + (aggressive ? 4 : 30) &&
            (aggressive || houses >= target) && PlanRaid(settlements, aggressive, inStormPath) is PurchaseOrder raid)
            return raid;
        if (float.IsNegativeInfinity(best) || budget < Settlement.Cost(choice)) return null;
        Point cell;
        if (Settlement.IsBoat(choice))
        {
            // The build wheel can launch from any buildable land cell, including occupied ones.
            cell = empty.Length > 0 ? empty[0] : home.Buildings.Keys.FirstOrDefault();
        }
        else
        {
            if (inStormPath != null)
                empty = empty.Where(candidate => !inStormPath(island, candidate)).ToArray();
            if (empty.Length == 0) return null;

            cell = empty.MaxBy(candidate =>
            {
                float value = random.NextSingle();
                if (choice == UnitKind.Fort)
                    foreach (var (nearby, structure) in home.Buildings)
                        if (Math.Abs(nearby.X - candidate.X) <= home.FortProtectionRadius &&
                            Math.Abs(nearby.Y - candidate.Y) <= home.FortProtectionRadius &&
                            structure.Kind != UnitKind.Rebel)
                            value += Settlement.Cost(structure.Kind);
                if (choice != UnitKind.Crop && home.Protected(candidate)) value += 5;
                return value;
            });
        }

        var order = new PurchaseOrder(island, cell, choice);
        if (choice != UnitKind.Crop) return order;
        int affordable = Settlement.AffordableCount(choice, budget);
        if (affordable < 2 || random.NextSingle() >= CropPatchChance) return order;

        int size = Math.Min(random.Next(2, 4), affordable);
        var neighbors = empty.Where(site => Math.Abs(site.X - cell.X) + Math.Abs(site.Y - cell.Y) == 1)
            .OrderBy(_ => random.Next()).Take(size - 1).ToArray();
        return order with { ExtraCrops = neighbors };
    }

    public void RecordRaid(int round, int? target = null)
    {
        lastRaidRound = round;
        if (target == raidTarget) raidTarget = null;
    }

    private PurchaseOrder? PlanRaid(Settlement[] settlements, bool aggressive, Func<int, Point, bool> inStormPath,
        int? retaliation = null)
    {
        var home = settlements[island];
        PurchaseOrder? order = null;
        float best = float.NegativeInfinity;
        for (int target = 0; target < settlements.Length; target++)
        {
            var rival = settlements[target];
            if (rival.Inactive) continue;
            if (rival == home) continue;
            if (retaliation.HasValue && target != retaliation) continue;
            if (!retaliation.HasValue && !aggressive && rival.Score <= home.Score) continue;
            Point asset = default;
            int assetValue = 0;
            foreach (var (cell, building) in rival.Buildings)
            {
                if (building.Kind == UnitKind.Rebel) continue;
                int cost = Settlement.Cost(building.Kind);
                if (cost < Settlement.Cost(UnitKind.Rebel) || cost <= assetValue || rival.Protected(cell)) continue;
                (asset, assetValue) = (cell, cost);
            }
            if (assetValue == 0 && !retaliation.HasValue) continue;

            float value = assetValue + Math.Clamp((rival.Score - home.Score) / 5, -20, 20);
            if (value <= best) continue;

            int nearest = int.MaxValue;
            foreach (Point site in rival.AvailableBuildCells())
            {
                int distance = assetValue == 0 ? 0 : Math.Abs(site.X - asset.X) + Math.Abs(site.Y - asset.Y);
                if (distance >= nearest || rival.Protected(site) || inStormPath?.Invoke(target, site) == true) continue;
                nearest = distance;
                best = value;
                order = new PurchaseOrder(target, site, UnitKind.Rebel);
            }
        }
        return order;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Utopic;

internal sealed partial class BotGovernor(int island, BotStrategy strategy, string seed, Random random, float interval)
{
    public readonly record struct PurchaseOrder(int Island, Point Cell, UnitKind Kind)
    {
        public Point[] ExtraCrops { get; init; } = [];
        public Point? InspectFirst { get; init; }
    }

    // Keep a recognizable temperament across economic decisions, navigation and disputes.
    private readonly float thrift = random.NextSingle();
    private readonly float ambition = random.NextSingle();
    private readonly float patience = random.NextSingle();
    private readonly float adaptability = random.NextSingle();
    private readonly float grudge = random.NextSingle();
    public float Caution { get; } = random.NextSingle();
    public float ReactionTime { get; } = 0.18f + random.NextSingle() * 0.23f;
    public float Aggression { get; } = strategy switch
    {
        BotStrategy.Aggressive => 0.6f + random.NextSingle() * 0.35f,
        BotStrategy.Balanced => 0.15f + random.NextSingle() * 0.3f,
        _ => 0
    };
    private readonly float[] hostility = new float[GameBindings.PlayerCount];
    private float pursuitRemaining;
    private float rebuilding;
    private UnitKind lostStructure;
    private readonly List<(Vector2 Position, float Remaining)> losses = [];
    private readonly Queue<Point> fishingGrounds = new();
    private readonly Dictionary<Settlement.Boat, (Vector2 Position, float Time, Vector2 Velocity)> sightings = [];
    private float elapsed;
    public float ThreatCheck;
    public bool FleetInDanger;

    private enum BuildFocus { Farming, Fishing, Industry, Housing, Education, Defense }

    public string StrategyLabel { get; } = strategy.ToString().ToUpperInvariant();
    public string Seed { get; } = seed;
    public bool HuntsFishingBoats => strategy is BotStrategy.Aggressive or BotStrategy.Balanced;
    public bool Overconfident => Aggression > 0.6f && Caution < 0.45f;

    // A greedy captain can miss the window for a clean escape while waiting for one more catch.
    public bool RisksLastCatch(float untilCatch) =>
        ambition > 0.65f && Caution < 0.55f && untilCatch <= 0.3f + ambition * 0.6f;

    public (Settlement.Boat Fisher, Vector2 Shelter, float Until)? Withdrawal;

    public void Withdraw(Settlement.Boat fisher, Vector2 shelter, float duration) =>
        Withdrawal = (fisher, shelter, elapsed + duration);

    public Settlement.Boat RetaliationTarget { get; private set; }
    public bool BuyingForRetaliation;
    public Vector2 Cursor;
    public PurchaseOrder? PendingPurchase;
    public float BuildWait;
    public float InspectionWait;
    public float Deliberation() => ReactionTime * (0.6f + patience * IdleRandom.NextSingle());
    public MapLife.Actor WatchedWeather;
    public float WatchStartAge;
    public float WatchUntilAge;
    public Settlement.Boat BoatTarget;
    public Settlement.Boat Helm;
    public float HelmCommitmentRemaining;
    public readonly Queue<Vector2> Route = new();
    public float NavigationDelay;
    public int PreviewCells;
    public (int Island, Point Cell)? IdleHover;
    public float IdleWait = 3f + island;
    public float PirateHuntRemaining;
    public readonly Random IdleRandom = new(random.Next());
    private float purchaseDelay = 0.6f + random.NextSingle();
    private readonly BuildFocus usualFocus = (BuildFocus)random.Next(Enum.GetValues<BuildFocus>().Length);
    // Keep secondary preferences stable while the bot saves up or waits for a dock.
    private readonly int[] preferences = Array.ConvertAll(Enum.GetValues<UnitKind>(), _ => random.Next(-14, 15));
    private int lastRaidRound = -10;
    private int? raidTarget;
    private int raidDeadline;
    private readonly Dictionary<(Settlement.Boat Patrol, Settlement.Boat Fisher), float> mercy = new();
    private const float FishingLossWindow = 60f;
    private const float FishingPause = 90f;
    private float recentFishingLoss, fishingPauseRemaining;

    public void UpdateTimers(float seconds)
    {
        elapsed += seconds;
        if (Withdrawal is { } retreat && elapsed >= retreat.Until) Withdrawal = null;
        if (RetaliationTarget != null && (pursuitRemaining -= seconds) <= 0) EndRetaliation();
        for (int i = 0; i < hostility.Length; i++)
            hostility[i] = Math.Max(0, hostility[i] - seconds / (45 + 135 * grudge));
        for (int i = losses.Count - 1; i >= 0; i--)
        {
            var loss = losses[i];
            if (loss.Remaining <= seconds) losses.RemoveAt(i);
            else losses[i] = (loss.Position, loss.Remaining - seconds);
        }
        rebuilding = Math.Max(0, rebuilding - seconds);
        recentFishingLoss = Math.Max(0, recentFishingLoss - seconds);
        fishingPauseRemaining = Math.Max(0, fishingPauseRemaining - seconds);
    }

    public void RecordDamage(UnitKind kind, Point cell)
    {
        if (kind == UnitKind.Rebel) return;
        if (rebuilding <= 0 || Settlement.Cost(kind) >= Settlement.Cost(lostStructure))
            lostStructure = kind;
        rebuilding = 10 + 20 * adaptability;
        purchaseDelay = Math.Min(purchaseDelay, ReactionTime);
        IdleHover = (island, cell);
        WatchedWeather = null;
    }

    public void Reconsider()
    {
        PendingPurchase = null;
        purchaseDelay = ReactionTime;
    }

    public void RecordReplacement(UnitKind kind)
    {
        if (kind == lostStructure) rebuilding = 0;
    }

    public void RecordFishingLoss(Vector2 position)
    {
        losses.Add((position, 30 + 45 * Caution));
        if (recentFishingLoss > 0 || fishingPauseRemaining > 0)
        {
            fishingPauseRemaining = FishingPause * (0.6f + adaptability);
            if (PendingPurchase?.Kind == UnitKind.FishingBoat) PendingPurchase = null;
        }
        recentFishingLoss = FishingLossWindow;
    }

    public float FishingRisk(Vector2 position)
    {
        float risk = 0;
        foreach (var loss in losses)
            risk += Math.Max(0, 1 - Vector2.Distance(loss.Position, position) / 150);
        return risk * (0.4f + Caution);
    }

    public void RecordCatch(Point cell)
    {
        // Keep the last few productive spots in island coordinates, which survive a resize.
        if (fishingGrounds.Count == 12) fishingGrounds.Dequeue();
        fishingGrounds.Enqueue(cell);
    }

    // Review visible fleets, development and published results once per census. A raid
    // or a sinking matters immediately, but a pattern takes several rounds to fade.
    private struct Rival
    {
        public float Fishing, Attacks, Raids, Momentum, IncomeGrowth;
        public int? Income;
        public int Factories, FactoriesLost;
    }

    private readonly Rival[] rivals = new Rival[GameBindings.PlayerCount];
    private float fishingCompetition, navalPressure, raidPressure;

    public void ReviewRound(Settlement[] settlements)
    {
        fishingCompetition = navalPressure = raidPressure = 0;
        for (int i = 0; i < settlements.Length; i++)
        {
            if (i == island || settlements[i].Inactive) continue;
            var other = settlements[i];
            var economy = other.MeasureEconomy();
            ref Rival rival = ref rivals[i];
            rival.Fishing = rival.Fishing * 0.65f + Math.Min(3, economy.Fishers) * 0.35f;
            rival.FactoriesLost = Math.Max(0, rival.Factories - economy.Factories);
            rival.Factories = economy.Factories;
            rival.Momentum = rival.Momentum * 0.65f +
                (other.PreviousScore - settlements[island].PreviousScore) * 0.35f;
            if (other.LastRound is { } result)
            {
                int growth = result.Gold - (rival.Income ?? result.Gold);
                rival.IncomeGrowth = 0.65f * rival.IncomeGrowth + 0.35f * growth;
                rival.Income = result.Gold;
            }
            rival.Attacks *= 0.7f;
            rival.Raids *= 0.7f;
            fishingCompetition = Math.Max(fishingCompetition, rival.Fishing);
            navalPressure = Math.Max(navalPressure, rival.Attacks);
            raidPressure = Math.Max(raidPressure, rival.Raids);
        }
    }

    public float CompetitionAt(Vector2 spot, Settlement[] settlements)
    {
        float penalty = 0;
        for (int i = 0; i < settlements.Length; i++)
        {
            if (i == island) continue;
            foreach (var boat in settlements[i].Boats)
            {
                float proximity = Math.Max(0, 1 - Vector2.Distance(boat.Position, spot) / 140);
                if (boat.Kind == UnitKind.PatrolBoat && !settlements[island].Rules.HasFlag(MatchRule.TradeTruce))
                    penalty += proximity * (0.5f + Caution + rivals[i].Attacks);
                else if (boat.Kind == UnitKind.FishingBoat)
                    penalty += proximity * rivals[i].Fishing * 0.2f * (1 - Aggression);
            }
        }
        return penalty;
    }

    public void ResizeMap(Func<Vector2, Vector2> remap)
    {
        sightings.Clear();
        Withdrawal = null;
        for (int i = 0; i < losses.Count; i++)
            losses[i] = (remap(losses[i].Position), losses[i].Remaining);
    }

    public void RememberThreat(int rival) => hostility[rival] = Math.Max(hostility[rival], 0.25f);

    public Vector2 Observe(Settlement.Boat boat)
    {
        Vector2 velocity = Vector2.Zero;
        if (sightings.TryGetValue(boat, out var last))
        {
            float age = elapsed - last.Time;
            if (age < 0.1f) return last.Velocity;
            if (age < 2) velocity = (boat.Position - last.Position) / age;
        }
        sightings[boat] = (boat.Position, elapsed, velocity);
        return velocity;
    }

    public bool SparesFishingBoat(Settlement.Boat patrol, int rival, Settlement.Boat fisher)
    {
        // Keep the same roll for navigation and collision. A new attack can change the decision.
        var pair = (patrol, fisher);
        if (!mercy.TryGetValue(pair, out float roll))
            mercy[pair] = roll = random.NextSingle();
        return roll >= Aggression + hostility[rival] * 0.6f;
    }

    public void ForgetBoat(Settlement.Boat boat)
    {
        sightings.Remove(boat);
        if (Withdrawal?.Fisher == boat) Withdrawal = null;
        foreach (var pair in mercy.Keys)
            if (pair.Patrol == boat || pair.Fisher == boat) mercy.Remove(pair);
    }

    public void RetaliateAgainst(int rival, int round, Settlement.Boat attacker, bool sponsoredRebel = false)
    {
        ref Rival history = ref rivals[rival];
        if (sponsoredRebel) history.Raids = Math.Min(3, history.Raids + 1);
        else history.Attacks = Math.Min(3, history.Attacks + 1);
        hostility[rival] = Math.Min(1.5f, hostility[rival] + 0.85f);
        raidTarget = rival;
        raidDeadline = round + 1 + (int)(grudge * 3);
        if (attacker == null)
        {
            purchaseDelay = Math.Min(purchaseDelay, ReactionTime);
            return;
        }
        pursuitRemaining = 5 + grudge * 10 + Aggression * 9;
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

    public bool ReadyToBuy(float seconds, bool urgent)
    {
        purchaseDelay -= seconds;
        if (urgent) purchaseDelay = Math.Min(purchaseDelay, ReactionTime);
        if (purchaseDelay > 0) return false;
        purchaseDelay = urgent ? ReactionTime : interval * (0.8f + random.NextSingle() * 0.4f);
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
            if (!retaliation.HasValue && !aggressive && rival.Score <= home.Score && hostility[target] < 0.5f) continue;
            // A prosperous rival can clear a lone rebel for free at the census.
            if (rival.PreviousScore > 70 && rivals[target].FactoriesLost == 0 &&
                (!retaliation.HasValue || grudge < 0.8f) && !rival.Buildings.Values.Any(b => b.Kind == UnitKind.Rebel))
                continue;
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

            // A rebel occupies a free tile. Prefer growing rivals who cannot readily clear it.
            float lead = Math.Clamp((rival.Score - home.Score) / 5, -20, 20);
            float momentum = Math.Clamp(rivals[target].Momentum / 2, -12, 12);
            float value = assetValue * 0.3f + lead + momentum + hostility[target] * (15 + 25 * grudge)
                + Math.Clamp(rivals[target].IncomeGrowth, 0, 10) * adaptability
                + Math.Min(2, rivals[target].FactoriesLost) * (4 + 6 * Aggression)
                + 5 * (rivals[target].Attacks + rivals[target].Raids)
                - (rival.PreviousScore > 70 ? 20 : 0);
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

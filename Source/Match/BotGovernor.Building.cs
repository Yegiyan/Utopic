using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Utopic;

internal sealed partial class BotGovernor
{
    public readonly record struct Situation(int Round, int RoundsLeft, float SecondsLeft, float RoundLength,
        bool DockFree, bool FishAvailable, bool Pirates, int RivalFishers, bool WeatherEnabled = true)
    {
        public bool Final => RoundsLeft == 1;
        public bool Urgent => Final && SecondsLeft <= 8;
    }

    private static readonly Point[] FieldDirections = [new(-1, 0), new(1, 0), new(0, -1), new(0, 1)];
    private Point? fortSite;

    private enum TownPlan { Rows, Districts, Compact, Scattered }
    private TownPlan Layout => usualFocus switch
    {
        BuildFocus.Farming => TownPlan.Rows,
        BuildFocus.Industry or BuildFocus.Education => TownPlan.Districts,
        BuildFocus.Defense => TownPlan.Compact,
        _ => Caution > 0.5f ? TownPlan.Scattered : TownPlan.Compact
    };

    public PurchaseOrder? PlanPurchase(Settlement[] settlements, Situation turn, Func<int, Point, bool> inStormPath,
        Func<Point, float> rainSeconds, Func<Point, Vector2> center)
    {
        var home = settlements[island];
        int budget = PurchaseBudget(home);
        if (budget < Settlement.Cost(UnitKind.Crop)) return null;
        var economy = home.MeasureEconomy();
        bool Rule(MatchRule rule) => home.Rules.HasFlag(rule);
        bool recovering = fishingPauseRemaining > 0;
        float seaRisk = Rule(MatchRule.TradeTruce) ? 0 : Math.Min(2, navalPressure) * (0.5f + adaptability);
        var focus = recovering ? BuildFocus.Industry : usualFocus;
        float fraction = turn.SecondsLeft / turn.RoundLength;
        var forecast = home.Forecast(economy, home.RoundGDP + economy.Income * fraction);
        int target = Math.Max(1, (int)MathF.Ceiling(forecast.Population * 0.0018f));
        int missing = Math.Max(0, target - economy.Food);
        int rebels = home.Buildings.Values.Count(b => b.Kind == UnitKind.Rebel);
        bool hasFort = home.Buildings.Values.Any(b => b.Kind == UnitKind.Fort);
        bool ahead = settlements.Any(s => s != home && !s.Inactive) &&
            settlements.All(s => s == home || s.Inactive || home.Score > s.Score + 25);
        bool behind = settlements.Any(s => s != home && !s.Inactive && s.Score > home.Score + 10);
        bool needsIncome = economy.Factories == 0 && economy.Fishers == 0;
        bool noStipend = Rule(MatchRule.SelfSufficient);
        bool dependsOnBoats = noStipend && economy.Factories == 0 && economy.Fishers > 0 && turn.RoundsLeft > 2;
        bool atRisk = Rule(MatchRule.HurricaneSeason) || recentFishingLoss > 0;
        int reserve = turn.Final ? 0 : (int)(thrift * (atRisk ? 20 : 8));
        int foodReserve = missing * Settlement.Cost(UnitKind.Crop);
        bool canSave = !turn.Final && (!noStipend || economy.Income > 0);

        float Travel(Point cell) => Vector2.Distance(Cursor, center(cell)) / MatchScreen.CursorSpeed;
        var empty = home.AvailableBuildCells().Where(p => (!turn.Final || Travel(p) + BuildWheel.OpeningSeconds < turn.SecondsLeft)
            && !inStormPath(island, p)).ToArray();
        var rain = empty.ToDictionary(p => p, rainSeconds);
        float bestRain = rain.Count == 0 ? 0 : rain.Values.Max();
        // Without a stipend, keep one last seed purchase for a field that can pay for itself.
        if (noStipend && !turn.Final && economy.Income == 0 && budget < Settlement.Cost(UnitKind.Crop) * 2 &&
            bestRain < Settlement.Cost(UnitKind.Crop)) return null;

        // With no stipend, spending the last launch or factory money can strand an island.
        bool bootstrap = noStipend && !turn.Final && economy.Income == 0 &&
            (empty.Length > 0 && budget >= Settlement.Cost(UnitKind.Factory) ||
             turn.DockFree && turn.FishAvailable && budget >= Settlement.Cost(UnitKind.FishingBoat) && !recovering);

        // Compare marginal score at the next census. Only count income still available this round.
        UnitKind choice = default;
        float best = float.NegativeInfinity;
        void Consider(UnitKind kind, float priority)
        {
            if (Settlement.IsBoat(kind) ? !turn.DockFree : empty.Length == 0) return;
            int cost = Settlement.Cost(kind);
            bool food = kind is UnitKind.Crop or UnitKind.FishingBoat;
            if (budget < cost)
            {
                if (!canSave || missing > 0 && empty.Length > 0 || Settlement.IsBoat(kind)) return;
                priority -= (1 - patience) * 20 * (cost - budget) / cost;
            }
            if (bootstrap && kind is not (UnitKind.FishingBoat or UnitKind.Factory)) return;
            if (!bootstrap && !food && empty.Length > 0 && missing > 0 && budget - cost < foodReserve) return;
            var next = economy.Adding(kind);
            float gdp = home.RoundGDP + next.Income * fraction;
            if (kind == UnitKind.Crop) gdp += Math.Min(bestRain, turn.SecondsLeft);
            float points = home.Forecast(next, gdp).Points;
            float gain = points - forecast.Points;
            if (turn.Final)
            {
                if (gain <= 0) return;
                priority = gain * 100 - cost * 0.05f;
            }
            else
            {
                priority += gain * (turn.SecondsLeft < 6 ? 4 : 2);
                priority += preferences[(int)kind] * 0.6f;
                if (rebuilding > 0 && kind == lostStructure) priority += 18 + 12 * adaptability;
                if (!food && budget - cost < reserve && !needsIncome) priority -= 8;
            }
            // Clearing a rebel or avoiding new unrest can be worth more than the raw score gain.
            bool clears = rebels > 0 && (points > 70 || points - home.PreviousScore > 10)
                && forecast.Points <= 70 && forecast.Points - home.PreviousScore <= 10;
            bool prevents = !Rule(MatchRule.PeacefulPeople) && points >= 30 && points >= home.PreviousScore - 10
                && (forecast.Points < 30 || forecast.Points < home.PreviousScore - 10);
            if (clears || prevents) priority += (Rule(MatchRule.CivilUnrest) ? 30 : 16) * (turn.Final ? 10 : 1);
            if (priority > best) (choice, best) = (kind, priority);
        }

        if (missing > 0 || bestRain >= 3 && economy.Crops < target + 3)
            Consider(UnitKind.Crop, (missing > 0 ? 102 : 48) + Math.Min(45, bestRain * 10)
                + (focus == BuildFocus.Farming ? 12 : 0) + (Rule(MatchRule.FertileSoil) ? 6 : 0) + 6 * seaRisk);
        bool richSeas = Rule(MatchRule.BountifulSeas) || Rule(MatchRule.TradeTruce);
        if (turn.FishAvailable && !recovering && (RetaliationTarget == null || bootstrap) &&
            (economy.Fishers == 0 || economy.Fishers < target && (richSeas || focus == BuildFocus.Fishing)))
        {
            float risk = 20 * seaRisk + (recentFishingLoss > 0 || turn.Pirates ? 12 * Caution : 0);
            if (Rule(MatchRule.SalvageRights)) risk *= 0.5f;
            Consider(UnitKind.FishingBoat, (needsIncome ? 114 : 75) + (richSeas ? 18 : 0)
                + (focus == BuildFocus.Fishing ? 20 : 0) - risk);
        }
        if (economy.Factories < 6 && (turn.RoundsLeft > 2 || economy.Factories == 0))
            Consider(UnitKind.Factory, (dependsOnBoats ? 142 : needsIncome ? 118 : 78 - 5 * economy.Factories)
                + (focus == BuildFocus.Industry ? 15 : 0) + (needsIncome && noStipend ? 30 : 0) + 8 * seaRisk);
        if (economy.Houses < target)
            Consider(UnitKind.House, (economy.Houses == 0 ? 82 : 65) + (focus == BuildFocus.Housing ? 12 : 0)
                + (economy.Factories > 0 && economy.Houses < 2 ? 15 : 0));
        if (!needsIncome || turn.Final || budget >= Settlement.Cost(UnitKind.Factory) + Settlement.Cost(UnitKind.School))
            Consider(UnitKind.School, 54 + (focus == BuildFocus.Education ? 12 : 0)
                + Math.Min(10, economy.Factories * 3) - Math.Min(24, economy.Schools * 3));
        if (economy.Hospitals < economy.Factories && (home.Mortality > 1 || economy.Schools > 0))
            Consider(UnitKind.Hospital, 58 + home.Mortality * 4 - economy.Hospitals * 6);
        if (!turn.Final && !hasFort && economy.Houses + economy.Factories >= 2)
        {
            float defense = 49 + (focus == BuildFocus.Defense ? 26 : 0) + (ahead ? 8 : 0);
            if (Rule(MatchRule.FortifiedCoasts)) defense += 12;
            if (Rule(MatchRule.PeacefulPeople)) defense -= 18;
            if (rebels > 0 || raidTarget.HasValue && turn.Round <= raidDeadline) defense += 24;
            defense += Math.Min(32, raidPressure * (12 + 12 * adaptability));
            Consider(UnitKind.Fort, defense);
        }

        bool bounty = turn.Pirates && Rule(MatchRule.PirateBounties);
        bool escort = turn.Pirates && economy.Fishers > 0 && recentFishingLoss > 0;
        if (!turn.Final && !needsIncome && RetaliationTarget == null &&
            (turn.RivalFishers > 0 && HuntsFishingBoats || bounty || escort) &&
            !home.Boats.Exists(boat => boat.Kind == UnitKind.PatrolBoat))
        {
            float patrol = 44 + Aggression * 24 + Math.Min(12, 4 * turn.RivalFishers);
            if (turn.RivalFishers > 0 && HuntsFishingBoats && economy.Houses >= target)
                patrol += Math.Min(22, fishingCompetition * (6 + 6 * adaptability));
            if (bounty || escort) patrol += 28;
            if (Rule(MatchRule.Privateers)) patrol -= 20 * Caution;
            Consider(UnitKind.PatrolBoat, patrol);
        }

        bool aggressive = strategy == BotStrategy.Aggressive;
        bool revenge = raidTarget.HasValue && turn.Round <= raidDeadline;
        // Break retaliatory loops if the island needs money for recovery or defense.
        int cooldown = revenge && grudge > 0.75f ? 1 : aggressive ? 2 : 4;
        bool canRaid = revenge || HuntsFishingBoats && !ahead && (aggressive || behind);
        // A vindictive governor may dip into savings to settle a score, once per provocation.
        int raidReserve = revenge && grudge > 0.8f && !turn.Final ? 0 :
            reserve + (!turn.Final && economy.Houses < target ? Settlement.Cost(UnitKind.House) : 0);
        if (canRaid && !turn.Urgent && !needsIncome && !dependsOnBoats && missing == 0 && economy.Houses > 0 &&
            (rebels == 0 || choice != UnitKind.Fort) &&
            turn.Round - lastRaidRound >= cooldown && budget >= Settlement.Cost(UnitKind.Rebel) + raidReserve &&
            (!turn.Final || best < 100) && (revenge || economy.Houses >= target || behind && ambition > 0.6f) &&
            PlanRaid(settlements, aggressive, inStormPath, revenge ? raidTarget : null) is PurchaseOrder raid)
            return raid;

        if (float.IsNegativeInfinity(best) || budget < Settlement.Cost(choice)) return null;
        if (Settlement.IsBoat(choice))
        {
            // Boats can launch from occupied land. Use the closest tile to avoid a trip across the island.
            Point launch = home.AvailableBuildCells().Concat(home.Buildings.Keys).MinBy(Travel);
            return new(island, launch, choice);
        }

        Point cell = SelectSite(home, choice, empty, rain, hasFort, turn, Travel, out Point? alternative);
        var order = new PurchaseOrder(island, cell, choice);
        if (alternative.HasValue && choice != UnitKind.Crop && !turn.Final && turn.SecondsLeft > 6 &&
            !recovering && rebuilding <= 0 && IdleRandom.NextSingle() < 0.1f + patience * 0.18f)
            order = order with { InspectFirst = alternative };
        if (choice != UnitKind.Crop || turn.Urgent) return order;
        int fieldBudget = noStipend && !turn.Final && economy.Income == 0 ? budget - Settlement.Cost(UnitKind.Crop) : budget;
        return PlanField(order, fieldBudget, missing, rain, focus);
    }

    private PurchaseOrder PlanField(PurchaseOrder order, int budget, int missing, Dictionary<Point, float> rain, BuildFocus focus)
    {
        Point cell = order.Cell;
        int affordable = Math.Min(3, Settlement.AffordableCount(UnitKind.Crop, budget));
        if (affordable < 2 || missing < 2 && rain[cell] < 3) return order;
        if (rain[cell] < 3 && random.NextSingle() > (focus == BuildFocus.Farming ? 0.8f : 0.4f)) return order;
        // Extend in a straight line so the cursor can drag the same selection a player would.
        Point[] patch = [];
        float bestYield = 0;
        foreach (Point direction in FieldDirections)
        {
            var line = new List<Point>(2);
            float harvest = Layout == TownPlan.Rows && direction.Y == 0 ? 0.5f : 0;
            Point next = cell;
            for (int i = 1; i < affordable; i++)
            {
                next += direction;
                if (!rain.TryGetValue(next, out float water) || i >= missing && water < 3) break;
                line.Add(next);
                harvest += 1 + water;
            }
            if (line.Count > 0 && harvest > bestYield) (patch, bestYield) = (line.ToArray(), harvest);
        }
        return order with { ExtraCrops = patch };
    }

    private Point SelectSite(Settlement home, UnitKind kind, Point[] empty, Dictionary<Point, float> rain,
        bool hasFort, Situation turn, Func<Point, float> travel, out Point? alternative)
    {
        alternative = null;
        int radius = home.FortProtectionRadius;
        static int Distance(Point a, Point b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        float Coverage(Point site)
        {
            float value = 0;
            foreach (var (cell, building) in home.Buildings)
                if (building.Kind != UnitKind.Rebel && Distance(site, cell) <= radius)
                    value += Settlement.Cost(building.Kind);
            foreach (var fishingSpot in fishingGrounds)
                if (Distance(site, fishingSpot) <= radius) value += 4;
            return value;
        }

        // Leave room for a fort in a dense neighborhood even before we can afford one.
        if (!hasFort && !turn.Final && (fortSite == null || !rain.ContainsKey(fortSite.Value)))
        {
            fortSite = empty.MaxBy(site =>
            {
                float value = Coverage(site);
                for (int x = site.X - radius; x <= site.X + radius; x++)
                for (int y = site.Y - radius; y <= site.Y + radius; y++)
                    if (rain.ContainsKey(new(x, y))) value += 2;
                return value;
            });
        }
        if (kind == UnitKind.Fort) return empty.MaxBy(p => Coverage(p) + (p == fortSite ? 1 : 0));

        bool crop = kind == UnitKind.Crop;
        bool spreadOut = !crop && turn.WeatherEnabled;
        float stormRisk = 2.5f + Caution + (home.Rules.HasFlag(MatchRule.HurricaneSeason) ? 2 : 0);
        float best = float.NegativeInfinity, second = float.NegativeInfinity;
        Point selected = default;
        foreach (Point site in empty)
        {
            float value = random.NextSingle() - travel(site) * (turn.Urgent ? 10 : 0.5f);
            if (crop) value += rain[site] * 12;
            if (!turn.Final && !hasFort && site == fortSite && empty.Length > 1) value -= 15;
            float exposure = 0, neighborhood = 0;
            foreach (var (cell, neighbor) in home.Buildings)
            {
                if (neighbor.Kind == UnitKind.Rebel) continue;
                // One storm can damage buildings roughly three tiles apart in the same tick.
                if (spreadOut && neighbor.Kind is not (UnitKind.Crop or UnitKind.Fort))
                {
                    int dx = site.X - cell.X, dy = site.Y - cell.Y;
                    exposure += Math.Max(0, 1 - (dx * dx + dy * dy) / 10f);
                }
                if (Distance(cell, site) != 1) continue;
                bool same = neighbor.Kind == kind;
                bool industrialEdge = (neighbor.Kind == UnitKind.Factory) != (kind == UnitKind.Factory);
                neighborhood += Layout switch
                {
                    TownPlan.Rows => same && cell.Y == site.Y ? 6 : same ? 1 : 0,
                    TownPlan.Districts => industrialEdge ? -5 : same ? 5 : 1,
                    TownPlan.Scattered when !crop && neighbor.Kind != UnitKind.Crop => -5,
                    _ => same ? 3 : 1
                };
                if (kind is UnitKind.School or UnitKind.Hospital && neighbor.Kind == UnitKind.House) neighborhood += 4;
            }
            // Keep pairs and small neighborhoods, but discount crowded sites even around a planned fort.
            if (!crop && (home.Protected(site) || !hasFort && fortSite is Point fort && Distance(site, fort) <= radius))
                neighborhood += Layout == TownPlan.Compact ? 14 : 8;
            value += neighborhood > 0 ? neighborhood / (1 + 0.25f * exposure) : neighborhood;
            value -= stormRisk * Math.Max(0, exposure - 0.5f);
            if (value > best)
            {
                if (float.IsFinite(best)) (alternative, second) = (selected, best);
                (selected, best) = (site, value);
            }
            else if (value > second) (alternative, second) = (site, value);
        }
        if (best - second > 2 || alternative is Point other && Distance(selected, other) > 4)
            alternative = null;
        return selected;
    }
}

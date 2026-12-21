using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MatchScreen
{
    private const float FishingPlanInterval = 0.5f;
    private const float SharedFishingPlanInterval = 0.35f;
    private const float FishingHoldLookahead = FishingPlanInterval + 0.25f;
    private const float HelmCommitmentSeconds = 5f;
    private const float PirateHuntChance = 0.25f;
    private const float PirateHuntDuration = 8f;
    private BotGovernor[] bots = [];
    private float botPurchaseInterval;

    private void StartBot(int island, BotStrategy strategy, string seed)
    {
        bots[island] = new BotGovernor(island, ResolveStrategy(strategy, seed, island), seed,
            CreateSeededRandom(seed + "/bot/" + island), botPurchaseInterval)
        {
            Cursor = IslandSpawnCenter(island)
        };
    }

    private void TakeOverIsland(int island)
    {
        // Retire the human helm and cursor without resetting the settlement or its fleet.
        var player = simulationIslands[island];
        player.RestoreHelm(default);
        player.Pointer = null;
        string seed = CreateSeededRandom(mapSeed + "/takeover/" + island).Next(1000)
            .ToString(System.Globalization.CultureInfo.InvariantCulture);
        StartBot(island, BotStrategy.Balanced, seed);
    }

    private void UpdateBots(float seconds)
    {
        for (int island = 0; island < bots.Length; island++)
        {
            var bot = bots[island];
            if (bot == null) continue;
            bot.UpdateTimers(seconds);
            bool urgent = round == roundCount && remaining.TotalSeconds <= 8;
            if (urgent && bot.RetaliationTarget != null) bot.EndRetaliation();
            if (bot.RetaliationTarget is { } attacker && !settlements.Any(owner => owner.Boats.Contains(attacker)))
                bot.EndRetaliation();

            var home = settlements[island];
            if (bot.NeedsPatrolBoat(home) && home.Rules.HasFlag(MatchRule.SelfSufficient) &&
                home.Gold < Settlement.Cost(UnitKind.PatrolBoat) + Settlement.Cost(UnitKind.FishingBoat) &&
                home.MeasureEconomy().Income == 0)
                bot.EndRetaliation();
            if ((bot.ThreatCheck -= seconds) <= 0)
            {
                bot.ThreatCheck = bot.ReactionTime;
                bot.FleetInDanger = FleetThreatened(island, bot);
                if (bot.FleetInDanger)
                {
                    bot.NavigationDelay = 0;
                    if (!bot.BuyingForRetaliation) bot.PendingPurchase = null;
                }
            }
            bool needsPatrol = bot.NeedsPatrolBoat(home);
            if (needsPatrol && !bot.BuyingForRetaliation &&
                home.Gold >= Settlement.Cost(UnitKind.PatrolBoat) && FreeDock(island).HasValue)
            {
                bot.BuyingForRetaliation = true;
                BeginBotPurchase(bot, new(island, islands[island].SpawnCell, UnitKind.PatrolBoat), true);
            }
            // Give the cursor time to reach the PT boat, even at the quickest decision pace.
            bool takingHelm = bot.RetaliationTarget != null && !needsPatrol && bot.Helm == null &&
                (bot.BoatTarget != null || bot.NavigationDelay <= 0);
            if (!bot.FleetInDanger && bot.PendingPurchase == null && !takingHelm && bot.ReadyToBuy(seconds, urgent))
            {
                int rivalFishers = tradeTruce ? 0 : settlements.Where(s => s != home)
                    .Sum(s => s.Boats.Count(b => b.Kind == UnitKind.FishingBoat));
                var turn = new BotGovernor.Situation(round, roundCount - round + 1, (float)remaining.TotalSeconds,
                    (float)roundLength.TotalSeconds, FreeDock(island).HasValue,
                    life.Actors.Any(a => a.Kind == MapLife.Kind.Fish),
                    life.Actors.Any(a => a.Kind == MapLife.Kind.Pirate), rivalFishers,
                    WeatherEnabled: life.Actors.Any(a => !a.AtSea));
                Vector2 Center(Point cell) => IslandCellCenter(island, cell);
                float Rain(Point cell)
                {
                    Vector2 position = Center(cell);
                    float arrival = Vector2.Distance(bot.Cursor, position) / CursorSpeed + BuildWheel.OpeningSeconds
                        + (urgent ? 0 : bot.ReactionTime);
                    return life.WeatherSeconds(MapLife.Kind.Rain, position, TileSize / 2, arrival, Math.Min(12, turn.SecondsLeft));
                }
                if (bot.PlanPurchase(settlements, turn, InStormPath, Rain, Center) is { } order)
                    BeginBotPurchase(bot, order, urgent);
            }
            if (bot.PendingPurchase is BotGovernor.PurchaseOrder purchase)
                UpdateBotPurchase(island, bot, purchase, seconds);
            else
            {
                UpdateBotSailing(island, bot, seconds);
                if (bot.BoatTarget == null)
                {
                    UpdateIdleBotCursor(island, bot, seconds);
                    continue;
                }
            }
            bot.IdleHover = null;
            bot.WatchedWeather = null;
            bot.IdleWait = 3f + island;
        }
    }

    internal void UpdateIdleBotCursor(int island, BotGovernor bot, float seconds)
    {
        if (bot.WatchedWeather is { } weather)
        {
            // Weather actors are reused when they leave the map. Never follow a respawn.
            if (weather.Spawned && weather.Age < bot.WatchUntilAge && weather.Age >= bot.WatchStartAge &&
                sea.Contains(weather.Position))
            {
                MoveBotCursor(bot, weather.Position, seconds);
                return;
            }
            bot.WatchedWeather = null;
        }
        if (bot.IdleHover is { } hover)
        {
            Vector2 destination = IslandCellCenter(hover.Island, hover.Cell);
            float unusedTime = MoveBotCursor(bot, destination, seconds);
            if (bot.Cursor == destination)
            {
                bot.IdleHover = null;
                bot.IdleWait -= unusedTime;
            }
            return;
        }
        if ((bot.IdleWait -= seconds) > 0) return;

        bot.IdleWait = 3f + bot.IdleRandom.NextSingle() * 5f;
        if (bot.RetaliationTarget == null && settlements[island].Boats is [{ Kind: UnitKind.PatrolBoat }] &&
            life.Actors.Any(actor => actor.Spawned && actor.Kind == MapLife.Kind.Pirate) &&
            bot.IdleRandom.NextSingle() < PirateHuntChance)
        {
            bot.PirateHuntRemaining = PirateHuntDuration;
            bot.NavigationDelay = 0;
            return;
        }

        if (bot.IdleRandom.NextSingle() < 0.35f)
        {
            var approaching = life.Actors.Where(a => a.Spawned && a.Kind is MapLife.Kind.Hurricane or MapLife.Kind.Storm
                && sea.Contains(a.Position) && Vector2.Dot(IslandSpawnCenter(island) - a.Position, MapLife.Velocity(a)) > 0)
                .MinBy(a => Vector2.DistanceSquared(bot.Cursor, a.Position));
            if (approaching != null)
            {
                bot.WatchedWeather = approaching;
                bot.WatchStartAge = approaching.Age;
                float travel = Vector2.Distance(bot.Cursor, approaching.Position) / CursorSpeed;
                bot.WatchUntilAge = approaching.Age + Math.Min(6, travel + 1 + bot.IdleRandom.NextSingle());
                return;
            }
            int rival = bot.IdleRandom.Next(settlements.Length);
            if (rival != island && settlements[rival].Buildings.Count > 0)
            {
                var buildings = settlements[rival].Buildings;
                bot.IdleHover = (rival, buildings.Keys.ElementAt(bot.IdleRandom.Next(buildings.Count)));
                return;
            }
        }
        Point center = GridCellAt(island, bot.Cursor);
        if (!CanBuildAt(island, center)) center = islands[island].SpawnCell;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            var candidate = center + new Point(bot.IdleRandom.Next(-4, 5), bot.IdleRandom.Next(-4, 5));
            if (candidate == center || !CanBuildAt(island, candidate)) continue;
            bot.IdleHover = (island, candidate);
            break;
        }
    }

    private static float MoveBotCursor(BotGovernor bot, Vector2 destination, float seconds)
    {
        Vector2 delta = destination - bot.Cursor;
        float travelTime = delta.Length() / CursorSpeed;
        if (seconds >= travelTime)
        {
            bot.Cursor = destination;
            return seconds - travelTime;
        }
        bot.Cursor += delta * (seconds / travelTime);
        return 0;
    }

    private bool InStormPath(int island, Point cell) =>
        life.InStormPath(IslandCellCenter(island, cell), TileSize / 2);

    private static void BeginBotPurchase(BotGovernor bot, BotGovernor.PurchaseOrder order, bool urgent)
    {
        bot.ReleaseHelm();
        bot.PendingPurchase = order;
        bot.PreviewCells = 0;
        bot.InspectionWait = order.InspectFirst.HasValue ? BuildWheel.OpeningSeconds + bot.Deliberation() : 0;
        bot.BuildWait = BuildWheel.OpeningSeconds + (urgent ? 0 : bot.Deliberation());
    }

    private string PurchaseRebel(int sponsor, int target, Point cell)
    {
        string error = settlements[sponsor].PurchaseRebel(settlements[target], cell);
        if (error == null) bots[target]?.RetaliateAgainst(sponsor, round, null, sponsoredRebel: true);
        return error;
    }

    internal bool AdvanceBotPreview(BotGovernor bot, BotGovernor.PurchaseOrder order, float seconds)
    {
        if (bot.InspectionWait > 0 && order.InspectFirst is Point candidate)
        {
            seconds = MoveBotCursor(bot, IslandCellCenter(order.Island, candidate), seconds);
            bot.InspectionWait -= seconds;
            if (bot.InspectionWait > 0) return false;
            seconds = -bot.InspectionWait;
        }
        // Drag through the planned field, then leave the entire selection visible before committing.
        while (bot.PreviewCells <= order.ExtraCrops.Length)
        {
            Point cell = bot.PreviewCells == 0 ? order.Cell : order.ExtraCrops[bot.PreviewCells - 1];
            Vector2 destination = IslandCellCenter(order.Island, cell);
            seconds = MoveBotCursor(bot, destination, seconds);
            if (bot.Cursor != destination) return false;
            bot.PreviewCells++;
        }
        bot.BuildWait -= seconds;
        return bot.BuildWait <= 0;
    }

    private void UpdateBotPurchase(int island, BotGovernor bot, BotGovernor.PurchaseOrder order, float seconds)
    {
        Settlement home = settlements[island];
        // A storm may have sunk the defending PT boat since this order was placed.
        if (!bot.BuyingForRetaliation && bot.PurchaseBudget(home) < Settlement.Cost(order.Kind))
        {
            bot.PendingPurchase = null;
            return;
        }
        if (!Settlement.IsBoat(order.Kind) && (settlements[order.Island].Buildings.ContainsKey(order.Cell)
            || order.Kind == UnitKind.Rebel && settlements[order.Island].Protected(order.Cell)
            || InStormPath(order.Island, order.Cell)))
        {
            bot.Reconsider();
            return;
        }
        if (bot.InspectionWait > 0 && order.InspectFirst is Point candidate &&
            (home.Buildings.ContainsKey(candidate) || InStormPath(island, candidate)))
            bot.InspectionWait = 0;
        if (!AdvanceBotPreview(bot, order, seconds)) return;

        bot.PendingPurchase = null;
        bot.BuyingForRetaliation = false;
        if (Settlement.IsBoat(order.Kind))
        {
            home.Purchase(order.Cell, order.Kind, FreeDock(island));
            return;
        }

        if (order.Kind == UnitKind.Rebel)
        {
            if (PurchaseRebel(island, order.Island, order.Cell) == null)
                bot.RecordRaid(round, order.Island);
            return;
        }

        if (home.Purchase(order.Cell, order.Kind, null) != null) return;
        bot.RecordReplacement(order.Kind);
        foreach (Point cell in order.ExtraCrops)
            if (bot.PurchaseBudget(home) >= Settlement.Cost(UnitKind.Crop) && !InStormPath(island, cell))
                home.Purchase(cell, UnitKind.Crop, null);
    }

    private void UpdateBotSailing(int island, BotGovernor bot, float seconds)
    {
        var fleet = settlements[island].Boats;
        if (bot.BoatTarget != null && !fleet.Contains(bot.BoatTarget))
            bot.ReleaseHelm();
        if (fleet.Count == 0) return;
        bool wasHunting = bot.PirateHuntRemaining > 0;
        bot.PirateHuntRemaining = Math.Max(0, bot.PirateHuntRemaining - seconds);
        bool huntEnded = wasHunting && bot.PirateHuntRemaining == 0;

        if (bot.Helm != null)
            bot.HelmCommitmentRemaining = Math.Max(0, bot.HelmCommitmentRemaining - seconds);

        // Check the rest of the fleet for threats even while the cursor is travelling.
        bool canReplan = fleet.Count > 1 || bot.BoatTarget == null || bot.Helm != null;
        if (huntEnded || (canReplan && (bot.NavigationDelay -= seconds) <= 0))
        {
            bot.NavigationDelay = PlanBotSailing(island, bot);
        }

        if (bot.Helm != bot.BoatTarget)
        {
            bot.Helm = null;
            var target = bot.BoatTarget;
            if (target != null)
            {
                MoveBotCursor(bot, target.Position, seconds);
                if (bot.Cursor == target.Position)
                {
                    bot.Helm = target;
                    bot.HelmCommitmentRemaining = HelmCommitmentSeconds;
                }
            }
            return;
        }
        if (bot.Helm is not Settlement.Boat boat) return;

        float sailingTime = seconds;
        while (bot.Route.TryPeek(out Vector2 waypoint) && sailingTime > 0)
        {
            Vector2 delta = waypoint - boat.Position;
            float travelTime = Math.Min(sailingTime, delta.Length() / BoatSpeed);
            SteerBoat(island, boat, delta, travelTime);
            if (bot.Helm == null || Vector2.DistanceSquared(waypoint, boat.Position) > 0.01f) break;
            bot.Route.Dequeue();
            sailingTime -= travelTime;
        }
        bot.Cursor = boat.Position;
    }

    private bool HurricaneApproaching(Vector2 position, float lookahead) =>
        life.WeatherSeconds(MapLife.Kind.Hurricane, position, BoatRadius + 12, 0, lookahead) > 0;

    private bool FleetThreatened(int island, BotGovernor bot)
    {
        foreach (var boat in settlements[island].Boats)
        {
            if (InDock(boat)) continue;
            if (HurricaneApproaching(boat.Position, 2 + bot.Caution)) return true;
            if (boat.Kind != UnitKind.FishingBoat || FortCoversBoat(island, boat)) continue;
            foreach (var actor in life.Actors)
            {
                if (!actor.Spawned || actor.Kind != MapLife.Kind.Pirate) continue;
                Vector2 offset = boat.Position - actor.Position;
                if (Vector2.Dot(offset, MapLife.Velocity(actor)) > 0 &&
                    offset.Length() < BoatRadius + actor.Radius + 40) return true;
            }
            if (tradeTruce) continue;
            for (int rival = 0; rival < settlements.Length; rival++)
            {
                if (rival == island) continue;
                foreach (var other in settlements[rival].Boats)
                {
                    if (other.Kind != UnitKind.PatrolBoat) continue;
                    Vector2 offset = boat.Position - other.Position;
                    if (offset.Length() < 2 * BoatRadius + BoatSpeed && Vector2.Dot(offset, bot.Observe(other)) > 0)
                    {
                        bot.RememberThreat(rival);
                        return true;
                    }
                }
            }
        }
        return false;
    }

    private Vector2 Intercept(Vector2 start, Vector2 target, Vector2 velocity)
    {
        float time = Math.Min(2.5f, Vector2.Distance(start, target) / BoatSpeed);
        Vector2 lead = target + velocity * time;
        return Navigable(lead) && ClearPassage(target, lead) ? lead : target;
    }

    private Vector2? NearbyHarbor(Vector2 position, float seconds)
    {
        Vector2? best = null;
        float distance = BoatSpeed * seconds;
        for (int i = 0; i < dockAreas.Length; i++)
        {
            if (DockCenter(i) is not Vector2 port) continue;
            float travel = Vector2.Distance(position, port);
            if (travel >= distance || !ClearPassage(position, port)) continue;
            best = port;
            distance = travel;
        }
        return best;
    }

    private float PlanBotSailing(int island, BotGovernor bot)
    {
        Vector2 previousHeading = Vector2.Zero;
        if (bot.Helm != null && bot.Route.TryPeek(out Vector2 next) && next != bot.Helm.Position)
            previousHeading = Vector2.Normalize(next - bot.Helm.Position);
        bot.Route.Clear();
        Settlement.Boat target = null;
        Vector2 destination = default;
        float best = float.NegativeInfinity;
        var hazards = new List<(Vector2 Position, Vector2 Velocity, float Radius)>();
        var home = settlements[island];
        var fleet = home.Boats;
        float planDelay = fleet.Count > 1 ? FishingPlanInterval : 1.25f;
        var committedBoat = bot.Helm == null || bot.HelmCommitmentRemaining > 0 ? bot.BoatTarget : null;
        bool lonePatrol = fleet is [{ Kind: UnitKind.PatrolBoat }];
        bool bounty = home.Rules.HasFlag(MatchRule.PirateBounties);
        bool huntingPirates = bot.PirateHuntRemaining > 0 || bounty;
        var escort = PlanEscort(island, bot);
        float lookahead = 2.5f + 2 * bot.Caution;
        bool needsPatrol = bot.NeedsPatrolBoat(home);
        Vector2? launch = needsPatrol && home.Gold >= Settlement.Cost(UnitKind.PatrolBoat)
            ? DockCenter(island) : null;
        for (int index = 0; index < fleet.Count; index++)
        {
            var boat = fleet[index];
            bool hurricane = HurricaneApproaching(boat.Position, lookahead);
            if (hurricane && InDock(boat))
            {
                planDelay = FishingPlanInterval;
                continue;
            }
            if (launch is Vector2 port && Overlaps(boat.Position, port, BoatRadius * 2))
            {
                // Move our own boat out of the launch area even if there are no fish to chase.
                foreach (Point direction in CardinalDirections)
                {
                    Vector2 clear = port + direction.ToVector2() * (BoatRadius * 2 + 2);
                    if (!ClearPassage(boat.Position, clear)) continue;
                    bot.Route.Enqueue(clear);
                    bot.BoatTarget = boat;
                    return 0.25f;
                }
            }
            hazards.Clear();
            Vector2 goal = boat.Position;
            float goalScore = float.NegativeInfinity;
            bool fishing = boat.Kind == UnitKind.FishingBoat;
            bool screening = boat == escort.Patrol && escort.Fisher != null;
            bool holdForCatch = fishing && bot.RisksLastCatch(FishingInterval - fishingClock)
                && life.Actors.Any(a => a.Spawned && a.Kind == MapLife.Kind.Fish &&
                    Overlaps(boat.Position, a.Position, a.Radius + BoatRadius));
            bool waiting = committedBoat != null && boat != committedBoat ||
                fishing && bot.RetaliationTarget != null && !needsPatrol;
            bool canShare = waiting && fishing && bot.Helm?.Kind == UnitKind.FishingBoat;
            bool onFish = false, canHoldPosition = false;
            if (fishing && (!waiting || canShare))
            {
                foreach (var school in life.Actors)
                {
                    if (!school.Spawned || school.Kind != MapLife.Kind.Fish) continue;
                    float reach = school.Radius + BoatRadius;
                    if (!Overlaps(boat.Position, school.Position, reach)) continue;
                    onFish = true;
                    // Allow an extra planning step to move the cursor to a waiting fisher.
                    float holdTime = FishingHoldLookahead + (canShare ? SharedFishingPlanInterval : 0);
                    Vector2 futureCenter = school.Position + MapLife.Velocity(school) * holdTime;
                    if (Overlaps(boat.Position, futureCenter, reach))
                    {
                        canHoldPosition = true;
                        planDelay = Math.Min(planDelay, FishingPlanInterval);
                        break;
                    }
                }
            }
            void SailTo(Vector2 point, float priority)
            {
                Vector2 offset = point - boat.Position;
                if (offset.LengthSquared() < 4) return;
                float score = priority - offset.Length() / Math.Max(sea.Width, sea.Height);
                if (score > goalScore) (goal, goalScore) = (point, score);
            }

            if (hurricane && NearbyHarbor(boat.Position, lookahead) is Vector2 haven)
            {
                SailTo(haven, 7);
                planDelay = bot.ReactionTime;
            }
            if (boat == escort.Fisher && !holdForCatch && escort.Retreat is Vector2 escape)
            {
                SailTo(escape, 5.7f);
                planDelay = bot.ReactionTime;
            }
            if (screening && escort.Station is Vector2 station && (escort.Urgent || !waiting))
            {
                SailTo(station, escort.Urgent ? 4.8f : 1.5f);
                planDelay = bot.ReactionTime;
            }
            foreach (var actor in life.Actors)
            {
                if (!actor.Spawned) continue;
                float clearance = actor.Radius + BoatRadius;
                if (actor.Kind == MapLife.Kind.Hurricane || fishing && actor.Kind == MapLife.Kind.Pirate &&
                    !holdForCatch && !ShelteredFromAttack(island, boat) &&
                    !(boat == escort.Fisher && escort.Patrol != null &&
                      Overlaps(boat.Position, escort.Patrol.Position, BoatRadius * 4)))
                {
                    Vector2 velocity = MapLife.Velocity(actor);
                    if (Vector2.Distance(boat.Position, actor.Position) < clearance + BoatSpeed + velocity.Length() + 25)
                        hazards.Add((actor.Position, velocity, clearance));
                }
                if (!fishing && actor.Kind == MapLife.Kind.Pirate)
                {
                    Vector2 velocity = MapLife.Velocity(actor);
                    bool defend = screening && Vector2.Distance(escort.Fisher.Position, actor.Position) < clearance + 100
                        && Vector2.Dot(escort.Fisher.Position - actor.Position, velocity) > 0;
                    bool hunt = huntingPirates || !lonePatrol && (!dangerousWaters || bot.Caution < 0.5f);
                    if (defend || !waiting && hunt && (!screening || bot.Overconfident || bounty && !escort.Urgent))
                    {
                        SailTo(Intercept(boat.Position, actor.Position, velocity), defend ? 4 : bounty ? 2.5f : 1);
                        planDelay = bot.ReactionTime;
                    }
                }
                if (waiting)
                {
                    if (!canShare || actor.Kind != MapLife.Kind.Fish ||
                        !CanShareSchool(bot.Helm, boat, actor, clearance)) continue;
                    planDelay = Math.Min(planDelay, SharedFishingPlanInterval);
                }
                if (fishing && !canHoldPosition && actor.Kind == MapLife.Kind.Fish &&
                    (!onFish || Overlaps(boat.Position, actor.Position, clearance)) &&
                    FishingSpot(actor, clearance, island, index, boat.Position) is Vector2 spot)
                {
                    // On a shared school, help the boat falling furthest behind first.
                    float priority = 2 - bot.FishingRisk(spot) - bot.CompetitionAt(spot, settlements);
                    if (priority <= 0 || HurricaneApproaching(spot, lookahead)) continue;
                    if (waiting)
                    {
                        Vector2 future = actor.Position + MapLife.Velocity(actor) * FishingHoldLookahead;
                        priority += 0.25f * Vector2.Distance(boat.Position, future) / clearance;
                    }
                    SailTo(spot, priority);
                }
            }
            for (int rival = 0; rival < settlements.Length; rival++)
            {
                if (rival == island) continue;
                foreach (var other in settlements[rival].Boats)
                {
                    Vector2 velocity = bot.Observe(other);
                    if (!tradeTruce && fishing && !ShelteredFromAttack(island, boat) && other.Kind == UnitKind.PatrolBoat &&
                        Vector2.Distance(other.Position, boat.Position) < BoatRadius * 2 + BoatSpeed * 2 + 25)
                        hazards.Add((other.Position, velocity, BoatRadius * 2 + 12 * bot.Caution));
                    if (!fishing && other.Kind == UnitKind.PatrolBoat && patrolBoatBehavior == PatrolBoatBehavior.Modern &&
                        bot.Overconfident && !waiting && Vector2.Distance(boat.Position, other.Position) < BoatSpeed * 1.5f)
                        SailTo(Intercept(boat.Position, other.Position, velocity), 3.5f);
                    if (waiting) continue;
                    if (!fishing && other == bot.RetaliationTarget)
                    {
                        SailTo(Intercept(boat.Position, other.Position, velocity), 5);
                        planDelay = 0.25f;
                    }
                    if (!tradeTruce && !fishing && bot.HuntsFishingBoats && other.Kind == UnitKind.FishingBoat &&
                        !ShelteredFromAttack(rival, other) && !bot.SparesFishingBoat(boat, rival, other) &&
                        CutOffFisher(boat.Position, rival, other, velocity) is Vector2 cutoff)
                        SailTo(cutoff, 3);
                }
            }
            if (hazards.Count > 0)
            {
                planDelay = 0.25f;
                if (DodgeCourse(boat.Position, goal, boat == bot.Helm ? previousHeading : Vector2.Zero, hazards) is Vector2 detour)
                {
                    goal = detour;
                    goalScore = Math.Max(goalScore, 6 - hazards.Min(h => Vector2.Distance(boat.Position, h.Position) - h.Radius) / BoatSpeed);
                    // Finish dodging when two boats are in similar danger.
                    if (boat == committedBoat) goalScore += 0.35f;
                }
            }
            if (goalScore > best) (target, destination, best) = (boat, goal, goalScore);
        }
        if (target != null) PlotCourse(target.Position, destination, bot.Route);
        if (bot.Helm == escort.Patrol && bot.Helm != null && bot.Route.Count == 0)
            bot.HelmCommitmentRemaining = 0;
        // A lone PT boat with no route lets the bot return to its idle decisions.
        if (bot.Route.Count == 0 && (lonePatrol || bot.Helm != null && InDock(bot.Helm))) bot.ReleaseHelm();
        // Stay at the helm while waiting for a new course.
        bot.BoatTarget = bot.Route.Count > 0 ? target : bot.Helm;
        return bot.BoatTarget?.Kind == UnitKind.FishingBoat ? Math.Min(planDelay, FishingPlanInterval) : planDelay;
    }

    private static bool CanShareSchool(Settlement.Boat helm, Settlement.Boat boat, MapLife.Actor school, float reach)
    {
        // Leave the current boat only once it can keep fishing unattended.
        Vector2 velocity = MapLife.Velocity(school);
        if (!Overlaps(helm.Position, school.Position, reach) ||
            !Overlaps(helm.Position, school.Position + velocity * FishingHoldLookahead, reach)) return false;

        // Include a boat that slipped off the back while another was being repositioned.
        return Overlaps(boat.Position, school.Position, reach) ||
            Overlaps(boat.Position, school.Position - velocity * FishingHoldLookahead, reach);
    }

    private Vector2? FishingSpot(MapLife.Actor school, float reach, int island, int index, Vector2 boatPosition)
    {
        Vector2 center = school.Position;
        float leadTime = Math.Min(1f, Vector2.Distance(center, boatPosition) / BoatSpeed + FishingPlanInterval / 2);
        Vector2 ahead = center + MapLife.Velocity(school) * leadTime;
        float bearing = island * MathHelper.PiOver2 + index * 2.4f;
        // Give boats slightly different targets inside the school. They can cross or overlap.
        Vector2 desired = ahead + new Vector2(MathF.Cos(bearing), MathF.Sin(bearing)) * (BoatRadius * 0.25f);
        bool CanFishAt(Vector2 point) => Overlaps(point, center, reach) && Navigable(point);
        Vector2 direct = ClampBoatDestination(desired);
        if (CanFishAt(direct)) return direct;

        Vector2? best = null;
        float bestError = float.PositiveInfinity;
        void Consider(Vector2 point)
        {
            float error = Vector2.DistanceSquared(point, desired);
            if (error < bestError && CanFishAt(point))
                (best, bestError) = (point, error);
        }
        Consider(ClampBoatDestination(ahead));
        Consider(ClampBoatDestination(center));
        for (int ring = 1; ring <= 4; ring++)
        for (int i = 0; i < 8; i++)
        {
            float angle = bearing + i * MathHelper.PiOver4;
            Consider(center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * (reach * 0.24f * ring));
        }
        return best;
    }

    private Vector2? DodgeCourse(Vector2 start, Vector2 goal, Vector2 previousHeading,
        List<(Vector2 Position, Vector2 Velocity, float Radius)> hazards)
    {
        Vector2 desired = goal - start;
        if (desired != Vector2.Zero) desired.Normalize();
        // Predict the closest approach over the next second, accounting for both velocities.
        float Risk(Vector2 velocity)
        {
            float risk = 0;
            foreach (var hazard in hazards)
            {
                Vector2 offset = start - hazard.Position;
                Vector2 relative = velocity - hazard.Velocity;
                float t = Math.Clamp(-Vector2.Dot(offset, relative) / Math.Max(1, relative.LengthSquared()), 0, 1);
                float gap = (offset + relative * t).Length() - hazard.Radius;
                float endGap = (offset + relative).Length() - hazard.Radius;
                risk += Math.Max(0, 25 - gap) + 0.6f * Math.Max(0, 45 - endGap);
            }
            return risk;
        }
        if (Risk(desired * BoatSpeed) == 0) return null;
        float bearing = MathF.Atan2(desired.Y, desired.X);
        Vector2 best = start;
        float bestScore = -Risk(Vector2.Zero);
        for (int i = 0; i < 24; i++)
        {
            float angle = bearing + i * MathF.Tau / 24;
            Vector2 heading = new(MathF.Cos(angle), MathF.Sin(angle));
            Vector2 waypoint = start + heading * (BoatSpeed * 0.5f);
            if (!ClearPassage(start, waypoint)) continue;
            float score = 12 * Vector2.Dot(heading, desired) + 4 * Vector2.Dot(heading, previousHeading)
                - Risk(heading * BoatSpeed);
            if (score > bestScore) (best, bestScore) = (waypoint, score);
        }
        return best;
    }

    private void DrawBotCursors(SpriteBatch batch, float renderScale, TimeSpan now)
    {
        if (Finished) return;
        for (int island = 0; island < bots.Length; island++)
        {
            BotGovernor bot = bots[island];
            if (bot == null || bot.Helm != null) continue;
            if (bot.PendingPurchase is BotGovernor.PurchaseOrder order && !Settlement.IsBoat(order.Kind))
            {
                void DrawPreviewCell(Point cell)
                {
                    if (order.ExtraCrops.Length > 0)
                        DrawCellHighlight(batch, islands[order.Island], origins[order.Island], cell, now, Color.White);
                    buildWheel.DrawUnit(batch, order.Kind, IslandCellCenter(order.Island, cell), TileSize, renderScale, preview: true);
                }

                if (bot.InspectionWait > 0 && order.InspectFirst is Point candidate &&
                    bot.Cursor == IslandCellCenter(order.Island, candidate))
                    DrawPreviewCell(candidate);
                if (bot.PreviewCells > 0)
                {
                    DrawPreviewCell(order.Cell);
                    for (int i = 1; i < bot.PreviewCells; i++) DrawPreviewCell(order.ExtraCrops[i - 1]);
                }
            }
            DrawCursor(batch, bot.Cursor, IslandColor(island), renderScale);
        }
    }

    private bool ClearPassage(Vector2 start, Vector2 end)
    {
        int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(start, end) / (TileSize / 2)));
        for (int i = 1; i <= steps; i++)
            if (!Navigable(Vector2.Lerp(start, end, (float)i / steps))) return false;
        return true;
    }

    private static readonly Point[] CardinalDirections = [new(0, -1), new(0, 1), new(-1, 0), new(1, 0)];

    private Vector2 ClampBoatDestination(Vector2 destination)
    {
        int r = BoatRadius;
        return Vector2.Clamp(destination, new Vector2(sea.Left + r, sea.Top + r),
            new Vector2(sea.Right - r - 1, sea.Bottom - r - 1));
    }

    private void PlotCourse(Vector2 start, Vector2 destination, Queue<Vector2> route)
    {
        destination = ClampBoatDestination(destination);
        if (ClearPassage(start, destination))
        {
            route.Enqueue(destination);
            return;
        }

        // Route around intervening islands. If the target is on shore or in a
        // separate lagoon, stop at the nearest water reachable from this boat.
        float stride = Math.Max(12, TileSize);
        Vector2 Position(Point node) => start + node.ToVector2() * stride;
        var frontier = new Queue<Point>();
        var parents = new Dictionary<Point, Point> { [Point.Zero] = Point.Zero };
        frontier.Enqueue(Point.Zero);
        Point nearest = Point.Zero;
        float distance = Vector2.DistanceSquared(start, destination);
        while (frontier.TryDequeue(out Point node))
        {
            Vector2 position = Position(node);
            float gap = Vector2.DistanceSquared(position, destination);
            if (gap < distance) (nearest, distance) = (node, gap);
            if (gap <= stride * stride * 2 && ClearPassage(position, destination))
            {
                nearest = node;
                break;
            }
            foreach (Point step in CardinalDirections)
            {
                Point next = node + step;
                if (parents.ContainsKey(next) || !ClearPassage(position, Position(next))) continue;
                parents.Add(next, node);
                frontier.Enqueue(next);
            }
        }
        var reverse = new Stack<Vector2>();
        if (ClearPassage(Position(nearest), destination)) reverse.Push(destination);
        for (Point node = nearest; node != Point.Zero; node = parents[node])
            reverse.Push(Position(node));
        foreach (Vector2 waypoint in reverse) route.Enqueue(waypoint);
    }
}

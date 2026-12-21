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
            bot.UpdateFishingTimers(seconds);
            if (bot.RetaliationTarget is { } attacker && !settlements.Any(owner => owner.Boats.Contains(attacker)))
                bot.EndRetaliation();

            var home = settlements[island];
            bool needsPatrol = bot.NeedsPatrolBoat(home);
            if (needsPatrol && !bot.BuyingForRetaliation &&
                home.Gold >= Settlement.Cost(UnitKind.PatrolBoat) && FreeDock(island).HasValue)
            {
                bot.ReleaseHelm();
                bot.BuyingForRetaliation = true;
                bot.PendingPurchase = new BotGovernor.PurchaseOrder(island, islands[island].SpawnCell, UnitKind.PatrolBoat);
                bot.BuildWait = BuildWheel.OpeningSeconds;
            }
            // Give the cursor time to reach the PT boat, even at the quickest decision pace.
            bool takingHelm = bot.RetaliationTarget != null && !needsPatrol && bot.Helm == null &&
                (bot.BoatTarget != null || bot.NavigationDelay <= 0);
            if (bot.PendingPurchase == null && !takingHelm && bot.ReadyToBuy(seconds))
            {
                var grid = islands[island].Buildable;
                bool rivalFishers = !tradeTruce && settlements.Any(owner => owner != settlements[island] &&
                    owner.Boats.Exists(boat => boat.Kind == UnitKind.FishingBoat));
                var order = bot.PlanPurchase(settlements, new Rectangle(0, 0, grid.GetLength(0), grid.GetLength(1)),
                    FreeDock(island).HasValue, life.Actors.Any(a => a.Kind == MapLife.Kind.Fish), rivalFishers,
                    round, roundCount - round + 1, InStormPath);
                if (order.HasValue)
                {
                    bot.ReleaseHelm();
                    bot.PendingPurchase = order;
                    bot.BuildWait = BuildWheel.OpeningSeconds;
                }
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
            bot.IdleWait = 3f + island;
        }
    }

    private void UpdateIdleBotCursor(int island, BotGovernor bot, float seconds)
    {
        if (bot.IdleHover is Point hover)
        {
            Vector2 destination = IslandCellCenter(island, hover);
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

        Point center = GridCellAt(island, bot.Cursor);
        if (!CanBuildAt(island, center)) center = islands[island].SpawnCell;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            var candidate = center + new Point(bot.IdleRandom.Next(-4, 5), bot.IdleRandom.Next(-4, 5));
            if (candidate == center || !CanBuildAt(island, candidate)) continue;
            bot.IdleHover = candidate;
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

    private void UpdateBotPurchase(int island, BotGovernor bot, BotGovernor.PurchaseOrder order, float seconds)
    {
        Settlement home = settlements[island];
        // A storm may have sunk the defending PT boat since this order was placed.
        if (!bot.BuyingForRetaliation && bot.PurchaseBudget(home) < Settlement.Cost(order.Kind))
        {
            bot.PendingPurchase = null;
            return;
        }
        Vector2 destination = IslandCellCenter(order.Island, order.Cell);
        bot.BuildWait -= MoveBotCursor(bot, destination, seconds);
        if (bot.BuildWait > 0) return;

        bot.PendingPurchase = null;
        bot.BuyingForRetaliation = false;
        if (Settlement.IsBoat(order.Kind))
        {
            home.Purchase(order.Cell, order.Kind, FreeDock(island));
            return;
        }

        // New weather may have spawned while the cursor was travelling.
        if (InStormPath(order.Island, order.Cell)) return;
        if (order.Kind == UnitKind.Rebel)
        {
            if (home.PurchaseRebel(settlements[order.Island], order.Cell) == null)
                bot.RecordRaid(round, order.Island);
            return;
        }

        if (home.Purchase(order.Cell, order.Kind, null) != null) return;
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
        bool huntingPirates = bot.PirateHuntRemaining > 0;
        bool needsPatrol = bot.NeedsPatrolBoat(home);
        Vector2? launch = needsPatrol && home.Gold >= Settlement.Cost(UnitKind.PatrolBoat)
            ? DockCenter(island) : null;
        for (int index = 0; index < fleet.Count; index++)
        {
            var boat = fleet[index];
            // A nearby threat can otherwise keep pulling the cursor back to a fleeing fisher.
            if (bot.RetaliationTarget != null && !needsPatrol && boat.Kind == UnitKind.FishingBoat) continue;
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
            bool waiting = committedBoat != null && boat != committedBoat;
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
                    float lookahead = FishingHoldLookahead + (canShare ? SharedFishingPlanInterval : 0);
                    Vector2 futureCenter = school.Position + MapLife.Velocity(school) * lookahead;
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

            foreach (var actor in life.Actors)
            {
                if (!actor.Spawned) continue;
                float clearance = actor.Radius + BoatRadius;
                if (actor.Kind == MapLife.Kind.Hurricane || fishing && actor.Kind == MapLife.Kind.Pirate)
                {
                    Vector2 velocity = MapLife.Velocity(actor);
                    if (Vector2.Distance(boat.Position, actor.Position) < clearance + BoatSpeed + velocity.Length() + 25)
                        hazards.Add((actor.Position, velocity, clearance));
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
                    float priority = 2;
                    if (waiting)
                    {
                        Vector2 future = actor.Position + MapLife.Velocity(actor) * FishingHoldLookahead;
                        priority += 0.25f * Vector2.Distance(boat.Position, future) / clearance;
                    }
                    SailTo(spot, priority);
                }
                if (!fishing && actor.Kind == MapLife.Kind.Pirate && (!lonePatrol || huntingPirates))
                {
                    SailTo(actor.Position, 1);
                    if (huntingPirates) planDelay = 0.25f;
                }
            }
            for (int rival = 0; rival < settlements.Length; rival++)
            {
                if (rival == island) continue;
                foreach (var other in settlements[rival].Boats)
                {
                    if (!tradeTruce && fishing && other.Kind == UnitKind.PatrolBoat &&
                        Vector2.Distance(other.Position, boat.Position) < BoatRadius * 2 + BoatSpeed + 25)
                        hazards.Add((other.Position, Vector2.Zero, BoatRadius * 2));
                    if (waiting) continue;
                    if (!fishing && other == bot.RetaliationTarget)
                    {
                        SailTo(other.Position, 5);
                        planDelay = 0.25f;
                    }
                    if (!tradeTruce && !fishing && bot.HuntsFishingBoats && other.Kind == UnitKind.FishingBoat &&
                        !ShelteredFromAttack(rival, other) && !bot.SparesFishingBoat(boat, settlements[rival], other))
                        SailTo(other.Position, 3);
                }
            }
            if (hazards.Count > 0)
            {
                planDelay = 0.25f;
                if (DodgeCourse(boat.Position, goal, boat == bot.Helm ? previousHeading : Vector2.Zero, hazards) is Vector2 detour)
                {
                    goal = detour;
                    goalScore = 6 - hazards.Min(h => Vector2.Distance(boat.Position, h.Position) - h.Radius) / BoatSpeed;
                    // Finish dodging when two boats are in similar danger.
                    if (boat == committedBoat) goalScore += 0.35f;
                }
            }
            if (goalScore > best) (target, destination, best) = (boat, goal, goalScore);
        }
        if (target != null) PlotCourse(target.Position, destination, bot.Route);
        // A lone PT boat with no route lets the bot return to its idle decisions.
        if (lonePatrol && bot.Route.Count == 0) bot.ReleaseHelm();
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

    private void DrawBotCursors(SpriteBatch batch, float renderScale)
    {
        if (Finished) return;
        for (int island = 0; island < bots.Length; island++)
        {
            BotGovernor bot = bots[island];
            if (bot == null || bot.Helm != null) continue;
            if (bot.PendingPurchase is BotGovernor.PurchaseOrder order && !Settlement.IsBoat(order.Kind) &&
                bot.Cursor == IslandCellCenter(order.Island, order.Cell))
            {
                buildWheel.DrawUnit(batch, order.Kind, bot.Cursor, TileSize, renderScale, preview: true);
                foreach (Point cell in order.ExtraCrops)
                    buildWheel.DrawUnit(batch, UnitKind.Crop, IslandCellCenter(island, cell), TileSize, renderScale, preview: true);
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

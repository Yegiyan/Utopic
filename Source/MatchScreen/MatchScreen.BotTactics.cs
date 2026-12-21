using System;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Utopic;

internal sealed partial class MatchScreen
{
    private readonly record struct EscortPlan(Settlement.Boat Fisher, Settlement.Boat Patrol,
        Vector2? Station, Vector2? Retreat, bool Urgent);

    // A patrol boat protects against pirates within four hull radii. An enemy PT
    // can still sink a fisher there, so in that case seek a harbor or coastal fort.
    private EscortPlan PlanEscort(int island, BotGovernor bot)
    {
        var fleet = settlements[island].Boats;
        if (bot.Withdrawal is { } withdrawal &&
            (ShelteredFromAttack(island, withdrawal.Fisher) ||
             Vector2.DistanceSquared(withdrawal.Fisher.Position, withdrawal.Shelter) < 4 ||
             HurricaneApproaching(withdrawal.Shelter, 2)))
            bot.Withdrawal = null;
        EscortPlan plan = default;
        float best = float.NegativeInfinity;
        foreach (var fisher in fleet)
        {
            if (fisher.Kind != UnitKind.FishingBoat || ShelteredFromAttack(island, fisher)) continue;
            Vector2 position = fisher.Position;
            Vector2 threat = default;
            bool hostilePatrol = false;
            bool closing = false;
            float closest = float.PositiveInfinity;
            void Consider(Vector2 origin, Vector2 velocity, bool patrol)
            {
                Vector2 offset = position - origin;
                float time = Math.Clamp(Vector2.Dot(offset, velocity) / Math.Max(1, velocity.LengthSquared()), 0, 4);
                float gap = (offset - velocity * time).Length() + 10 * time;
                if (gap >= closest) return;
                (closest, threat, hostilePatrol, closing) = (gap, origin, patrol, time > 0);
            }
            foreach (var actor in life.Actors)
                if (actor.Spawned && actor.Kind == MapLife.Kind.Pirate)
                    Consider(actor.Position, MapLife.Velocity(actor), false);
            if (!tradeTruce)
                for (int rival = 0; rival < settlements.Length; rival++)
                {
                    if (rival == island) continue;
                    foreach (var enemy in settlements[rival].Boats)
                        if (enemy.Kind == UnitKind.PatrolBoat)
                            Consider(enemy.Position, bot.Observe(enemy), true);
                }
            if (!float.IsFinite(closest)) continue;
            bool withdrawing = bot.Withdrawal?.Fisher == fisher;
            float warning = closing ? 20 + bot.Caution * 35 : 5;
            bool urgent = withdrawing || closest < BoatRadius * 2 + warning;
            var patrol = fleet.Where(b => b.Kind == UnitKind.PatrolBoat)
                .MinBy(b => Vector2.DistanceSquared(b.Position, position));
            if (!urgent && (patrol == null || closest > BoatSpeed * 4)) continue;
            float priority = (withdrawing ? 2000 : urgent ? 1000 : 0) - closest;
            if (priority <= best) continue;

            Vector2 direction = threat - position;
            if (direction.LengthSquared() < 1) continue;
            direction.Normalize();
            Vector2? station = null, retreat = null;
            if (patrol != null && (!hostilePatrol || patrolBoatBehavior == PatrolBoatBehavior.Modern))
            {
                // Screen the seaward side. Try either flank if the shoreline blocks the direct approach.
                Vector2 guard = GuardPosition(position, direction, BoatRadius, Navigable);
                if (Vector2.DistanceSquared(guard, patrol.Position) > BoatRadius * BoatRadius &&
                    !HurricaneApproaching(guard, 2))
                    station = guard;
            }
            bool covered = !hostilePatrol && patrol != null && Overlaps(position, patrol.Position, BoatRadius * 4);
            if (withdrawing && !covered && Vector2.Dot(bot.Withdrawal.Value.Shelter - position, direction) <= 0)
                retreat = bot.Withdrawal.Value.Shelter;
            else if (urgent && !covered)
            {
                retreat = Refuge(island, position, direction);
                float maxDetour = retreat is Vector2 refuge ? Vector2.Distance(position, refuge) : BoatSpeed * 3;
                if (!hostilePatrol && patrol != null && Vector2.Dot(patrol.Position - position, direction) < 0 &&
                    Vector2.Distance(position, patrol.Position) < maxDetour &&
                    ClearPassage(position, patrol.Position) && !HurricaneApproaching(patrol.Position, 2))
                    retreat = patrol.Position;
                if (retreat == null)
                {
                    Vector2 escape = position - direction * BoatSpeed;
                    if (ClearPassage(position, escape)) retreat = escape;
                }
            }
            plan = new(fisher, patrol, station, retreat, urgent);
            best = priority;
        }
        if (plan.Retreat is Vector2 destination &&
            (bot.Withdrawal?.Fisher != plan.Fisher || bot.Withdrawal?.Shelter != destination))
        {
            float duration = Vector2.Distance(plan.Fisher.Position, destination) / BoatSpeed;
            bot.Withdraw(plan.Fisher, destination, duration + 0.75f);
        }
        if (plan.Retreat == null) bot.Withdrawal = null;
        return plan;
    }

    internal static Vector2 GuardPosition(Vector2 fisher, Vector2 direction, float radius, Func<Vector2, bool> navigable)
    {
        Vector2 offset = direction * (radius * 2.5f);
        if (navigable(fisher + offset)) return fisher + offset;
        Vector2 flank = new(-offset.Y, offset.X);
        if (navigable(fisher + flank)) return fisher + flank;
        if (navigable(fisher - flank)) return fisher - flank;
        return fisher;
    }

    // Only consider shelter on a clear course. Stop at the edge of a fort's
    // coverage rather than plotting a route to its center on dry land.
    private Vector2? Refuge(int owner, Vector2 start, Vector2 threatDirection, bool predictingEscape = false)
    {
        Vector2? best = null;
        float distance = 4 * BoatSpeed;
        void Consider(Vector2 point)
        {
            Vector2 offset = point - start;
            float travel = offset.Length();
            if (travel >= distance || Vector2.Dot(offset, threatDirection) > travel * (predictingEscape ? -0.8f : 0.25f) ||
                !Navigable(point) || !ClearPassage(start, point) || HurricaneApproaching(point, 2)) return;
            best = point;
            distance = travel;
        }
        for (int i = 0; i < dockAreas.Length; i++)
            if (DockCenter(i) is Vector2 dock) Consider(dock);
        float reach = FortReach(owner) - 1;
        foreach (var (cell, building) in settlements[owner].Buildings)
        {
            if (building.Kind != UnitKind.Fort) continue;
            Vector2 center = IslandCellCenter(owner, cell);
            Consider(Vector2.Clamp(start, center - new Vector2(reach), center + new Vector2(reach)));
        }
        return best;
    }

    private Vector2? CutOffFisher(Vector2 start, int owner, Settlement.Boat fisher, Vector2 velocity)
    {
        Vector2 position = fisher.Position;
        float speed = velocity.Length();
        if (speed > 10 && Refuge(owner, position, -velocity / speed, predictingEscape: true) is Vector2 shelter)
        {
            Vector2 lane = shelter - position;
            float length = lane.Length();
            // Find the first point the patrol can reach before the fleeing boat enters cover.
            for (float travel = BoatRadius; travel < length; travel += BoatRadius)
            {
                Vector2 point = position + lane * (travel / length);
                if (DockAt(point, dockAreas) >= 0) break;
                if (CanIntercept(start, point, travel, speed, BoatSpeed, BoatRadius * 2) &&
                    ClearPassage(start, point)) return point;
            }
            return null;
        }
        return Intercept(start, position, velocity);
    }

    internal static bool CanIntercept(Vector2 start, Vector2 point, float travel, float speed, float patrolSpeed, float reach) =>
        Vector2.Distance(start, point) <= reach + patrolSpeed * travel / speed;
}

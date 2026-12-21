using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MatchScreen
{
    // Fixed classic docks in island-local terrain pixels.
    private static readonly Rectangle[] ClassicDockFootprints = [new(18, 171, 54, 36), new(306, 36, 54, 36)];

    private Settlement[] settlements;
    private bool tradeTruce;
    private bool dangerousWaters, legacyPirateCombat;
    private int rulesVersion = ReplayHeader.CurrentVersion;
    private bool LegacyHurricaneDamage => rulesVersion < 5;
    private Random simulationRandom;
    private PatrolBoatBehavior patrolBoatBehavior;
    private Random patrolBoatRandom;
    private Rectangle?[] dockFootprints;
    private Rectangle[] dockAreas = [];
    private Vector2? DockCenter(int island) => dockFootprints[island] is Rectangle footprint
        ? origins[island] + (footprint.Location.ToVector2() + footprint.Size.ToVector2() / 2) * scale
        : null;

    private Vector2? FreeDock(int island)
    {
        Vector2? dock = DockCenter(island);
        if (dock is Vector2 port && Array.Exists(settlements, owner =>
            owner.Boats.Exists(b => Overlaps(b.Position, port, BoatRadius * 2))))
            return null;
        return dock;
    }
    private double weatherClock;
    public const int WeatherDamageIntervalSeconds = 2;
    public const int StormDamagePercent = 10;
    public const int HurricaneDamagePercent = 50;
    private int secondsSinceWeatherDamageCheck;
    private const float FishingInterval = 3;
    private float fishingClock;
    private GameSound nextFishingSound = GameSound.Fish1;
    private int BoatRadius => Math.Max(4, (int)MathF.Ceiling(TileSize / 2));

    private bool Navigable(Vector2 point)
    {
        int r = BoatRadius;
        if (point.X < sea.Left + r || point.X >= sea.Right - r ||
            point.Y < sea.Top + r || point.Y >= sea.Bottom - r)
            return false;

        // The hull spans the sprite width and sits below its mast.
        Vector2 hullMin = point - new Vector2(r, r * 0.5f);
        Vector2 hullMax = point + new Vector2(r, r * 0.9f);
        for (int i = 0; i < islands.Length; i++)
        {
            var sums = islands[i].LandPixelSums;
            Vector2 min = (hullMin - origins[i]) / scale, max = (hullMax - origins[i]) / scale;
            int left = Math.Max(0, (int)MathF.Floor(min.X)), top = Math.Max(0, (int)MathF.Floor(min.Y));
            int right = Math.Min(sums.GetLength(0) - 1, (int)MathF.Ceiling(max.X));
            int bottom = Math.Min(sums.GetLength(1) - 1, (int)MathF.Ceiling(max.Y));
            if (left < right && top < bottom &&
                sums[right, bottom] - sums[left, bottom] - sums[right, top] + sums[left, top] > 0) return false;
        }
        return true;
    }

    private Vector2? NearestWater(Vector2 point)
    {
        if (Navigable(point)) return point;
        int stride = BoatRadius * 2;
        int limit = Math.Max(sea.Width, sea.Height) / stride + 2;
        for (int ring = 1; ring <= limit; ring++)
        for (int offset = -ring; offset < ring; offset++)
        {
            Vector2 delta = new(offset * stride, -ring * stride);
            for (int side = 0; side < 4; side++)
            {
                if (Navigable(point + delta)) return point + delta;
                delta = new(-delta.Y, delta.X);
            }
        }
        return null;
    }

    private void LayoutDocks()
    {
        dockAreas = new Rectangle[islands.Length];
        for (int island = 0; island < islands.Length; island++)
        {
            dockFootprints[island] = settlements[island].Inactive ? null : FindDockFootprint(island);
            if (dockFootprints[island] is Rectangle footprint)
                dockAreas[island] = DockBounds(island, footprint);
        }
    }

    private static int DockAt(Vector2 position, Rectangle[] areas)
    {
        for (int i = 0; i < areas.Length; i++)
            if (areas[i].Contains(position)) return i;
        return -1;
    }

    private bool InDock(Settlement.Boat boat) => DockAt(boat.Position, dockAreas) >= 0;

    private Rectangle? FindDockFootprint(int island)
    {
        if (classicIslands) return ClassicDockFootprints[soloClassicIsland ?? island];

        float cellSize = TileSize;
        Vector2 origin = origins[island];
        Vector2 spawn = IslandSpawnCenter(island);
        Point first = Vector2.Ceiling((sea.Location.ToVector2() - origin) / cellSize).ToPoint();
        Point end = Vector2.Floor((new Vector2(sea.Right, sea.Bottom) - origin) / cellSize).ToPoint();
        Rectangle? nearest = null;
        float nearestDistance = float.PositiveInfinity;
        for (int y = first.Y; y + 2 <= end.Y; y++)
        for (int x = first.X; x + 2 <= end.X; x++)
        for (int width = 2; width <= 3; width++)
        {
            int height = 6 / width;
            if (x + width > end.X || y + height > end.Y) continue;

            Vector2 halfSize = new Vector2(width, height) * (cellSize / 2);
            Vector2 center = origin + new Vector2(x, y) * cellSize + halfSize;
            float distance = Vector2.DistanceSquared(center, spawn);
            // The footprint may share its edges with land cells.
            if (distance >= nearestDistance || !IsOpenWater(center, halfSize - new Vector2(0.001f)) ||
                !Navigable(center)) continue;

            var footprint = new Rectangle(x * GridSize, y * GridSize, width * GridSize, height * GridSize);
            Rectangle area = DockBounds(island, footprint);
            if (Array.Exists(dockAreas, area.Intersects)) continue;

            nearest = footprint;
            nearestDistance = distance;
        }
        return nearest;
    }

    private static bool Overlaps(Vector2 a, Vector2 b, float radius) =>
        Vector2.DistanceSquared(a, b) <= radius * radius;

    private void ResizeBoats(Rectangle previous, Rectangle[] previousDocks)
    {
        Vector2 Remap(Vector2 p) => sea.Location.ToVector2() + (p - previous.Location.ToVector2())
            * sea.Size.ToVector2() / previous.Size.ToVector2();
        foreach (var owner in settlements)
        {
            foreach (var boat in owner.Boats)
            {
                int dock = DockAt(boat.Position, previousDocks);
                if (dock >= 0 && DockCenter(dock) is Vector2 center)
                {
                    Rectangle before = previousDocks[dock], after = dockAreas[dock];
                    Vector2 fraction = (boat.Position - before.Location.ToVector2()) / before.Size.ToVector2();
                    Vector2 position = after.Location.ToVector2() + fraction * after.Size.ToVector2();
                    boat.Position = after.Contains(position) && Navigable(position) ? position : center;
                    continue;
                }
                boat.Position = NearestWater(Remap(boat.Position)) ?? boat.Position;
            }
            foreach (var (boat, _) in owner.SinkingBoats)
                boat.Position = Remap(boat.Position);
        }
        foreach (var player in players)
            player.Cursor = player.SelectedBoat?.Position ?? Remap(player.Cursor);
        foreach (var bot in bots)
        {
            if (bot == null) continue;
            bot.Cursor = bot.Helm?.Position ?? Remap(bot.Cursor);
            bot.ResizeMap(Remap);
            bot.NavigationDelay = 0;
        }
    }

    private Rectangle BoatBounds(Vector2 position, int padding)
    {
        int radius = BoatRadius + padding;
        return new Rectangle((int)MathF.Round(position.X) - radius, (int)MathF.Round(position.Y) - radius,
            radius * 2, radius * 2);
    }

    private void DrawBoats(SpriteBatch batch, UnitKind kind, float renderScale)
    {
        for (int i = 0; i < settlements.Length; i++)
        foreach (var (boat, breakup) in settlements[i].SinkingBoats)
            if (boat.Kind == kind)
                buildWheel.DrawDestruction(batch, boat.Kind, boat.Position, TileSize, breakup, i, boat.FacesLeft);
        for (int i = 0; i < settlements.Length; i++)
        foreach (var boat in settlements[i].Boats)
            if (boat.Kind == kind)
                buildWheel.DrawBoat(batch, boat.Kind, boat.Position, TileSize, renderScale, i, boat.FacesLeft);
    }

    private void DrawBoatSelection(SpriteBatch batch, float renderScale)
    {
        foreach (var player in players)
            if (player.SelectedBoat is { } boat)
                DrawCursor(batch, boat.Position, IslandColor(player.Island), renderScale);
    }

    private void DrawCursor(SpriteBatch batch, Vector2 position, Color color, float renderScale)
    {
        // Build all four corners in whole pixels relative to the same snapped center.
        Vector2 center = Vector2.Round(position * renderScale) / renderScale;
        int Pixels(int units) => Math.Max(1, (int)MathF.Round(units * renderScale));
        int radius = Pixels(BoatRadius + 3);
        int length = Pixels(Math.Clamp(BoatRadius / 2, 3, 8));
        int thickness = Pixels(1);
        Color outlineColor = Color.Black * 0.85f;

        void DrawBar(Rectangle bar, Color tint) =>
            batch.Draw(pixel, center + bar.Location.ToVector2() / renderScale, null, tint,
                0, Vector2.Zero, bar.Size.ToVector2() / renderScale, SpriteEffects.None, 0);

        for (int corner = 0; corner < 4; corner++)
        {
            bool right = corner % 2 != 0;
            bool bottom = corner >= 2;
            int x = right ? radius : -radius;
            int y = bottom ? radius : -radius;
            var horizontal = new Rectangle(right ? x - length : x, bottom ? y - thickness : y, length, thickness);
            var vertical = new Rectangle(right ? x - thickness : x, bottom ? y - length : y, thickness, length);
            Rectangle horizontalOutline = horizontal, verticalOutline = vertical;
            horizontalOutline.Inflate(thickness, thickness);
            verticalOutline.Inflate(thickness, thickness);
            DrawBar(horizontalOutline, outlineColor);
            DrawBar(verticalOutline, outlineColor);
            DrawBar(horizontal, color);
            DrawBar(vertical, color);
        }
    }

    private const float BoatSpeed = 72;

    private Vector2 BoatStep(Vector2 position, Vector2 movement)
    {
        if (Navigable(position + movement)) return movement;
        if (movement.X == 0 || movement.Y == 0) return Vector2.Zero;

        // Slide along the coast, keeping the speed on the clear axis.
        var horizontal = new Vector2(movement.X, 0);
        var vertical = new Vector2(0, movement.Y);
        var (first, second) = MathF.Abs(movement.X) >= MathF.Abs(movement.Y)
            ? (horizontal, vertical) : (vertical, horizontal);
        if (Navigable(position + first)) return first;
        return Navigable(position + second) ? second : Vector2.Zero;
    }

    private void SteerBoat(int island, Settlement.Boat boat, Vector2 direction, float seconds)
    {
        if (boat == null || direction == Vector2.Zero) return;

        direction.Normalize();
        float travel = seconds * BoatSpeed;
        float maxStep = TileSize / 2;
        float startX = boat.Position.X;
        bool canCollide = patrolBoatBehavior == PatrolBoatBehavior.Modern && boat.Kind == UnitKind.PatrolBoat;
        while (travel > 0)
        {
            float step = Math.Min(travel, maxStep);
            Vector2 movement = BoatStep(boat.Position, direction * step);
            if (movement == Vector2.Zero) break;

            if (canCollide && FindPatrolBoatCollision(island, boat.Position, movement) is { } collision)
            {
                boat.Position += movement * collision.Fraction;
                var (movingBoatSinks, opponentSinks) = RollPatrolCombat();
                var opponent = settlements[collision.Island].Boats[collision.Index];
                if (opponentSinks)
                    SinkBoat(collision.Island, collision.Index, island, movingBoatSinks ? null : boat);
                if (movingBoatSinks)
                    SinkBoat(island, settlements[island].Boats.IndexOf(boat), collision.Island, opponentSinks ? null : opponent);
                playSound?.Invoke(GameSound.BoatDestroy);
                if (movingBoatSinks) break;

                travel -= step * collision.Fraction;
                continue;
            }

            boat.Position += movement;
            travel -= step;
        }

        if (boat.Position.X != startX)
            boat.FacesLeft = boat.Position.X < startX;
    }

    private (int Island, int Index, float Fraction)? FindPatrolBoatCollision(int island, Vector2 position,
        Vector2 movement)
    {
        float step = movement.Length();
        Vector2 direction = movement / step;
        float combinedRadius = BoatRadius * 2;
        float radiusSquared = combinedRadius * combinedRadius;
        float nearestDistance = step;
        (int Island, int Index, float Fraction)? nearest = null;
        for (int enemy = 0; enemy < settlements.Length; enemy++)
        {
            if (enemy == island) continue;
            var fleet = settlements[enemy].Boats;
            for (int i = 0; i < fleet.Count; i++)
            {
                var other = fleet[i];
                if (other.Kind != UnitKind.PatrolBoat) continue;

                Vector2 offset = other.Position - position;
                float distance = 0;
                if (offset.LengthSquared() > radiusSquared)
                {
                    // Find where this movement step first enters the other boat's collision radius.
                    float along = Vector2.Dot(offset, direction);
                    if (along <= 0 || along > nearestDistance + combinedRadius) continue;
                    float halfChordSquared = radiusSquared - (offset - direction * along).LengthSquared();
                    if (halfChordSquared < 0) continue;
                    distance = Math.Max(0, along - MathF.Sqrt(halfChordSquared));
                }
                if (distance > nearestDistance) continue;

                nearestDistance = distance;
                nearest = (enemy, i, distance / step);
            }
        }
        return nearest;
    }

    private void SinkBoat(int island, int index, int? rival = null, Settlement.Boat attacker = null)
    {
        var fleet = settlements[island];
        var boat = fleet.Boats[index];
        fleet.DestroyBoatAt(index);
        if (rival is int victor && victor != island) settlements[victor].EnemyBoatsSunk++;
        foreach (var governor in bots) governor?.ForgetBoat(boat);
        var player = islandPlayers[island];
        if (player?.SelectedBoat == boat) player.SelectedBoat = null;
        var helm = simulationIslands[island];
        if (helm?.SelectedBoat == boat) helm.SelectedBoat = null;
        var bot = bots[island];
        if (bot == null) return;
        if (bot.BoatTarget == boat) bot.ReleaseHelm();
        if (boat.Kind == UnitKind.FishingBoat) bot.RecordFishingLoss(boat.Position);
        if (rival is int enemy)
            bot.RetaliateAgainst(enemy, round, patrolBoatBehavior == PatrolBoatBehavior.Modern ? attacker : null);
    }

    private void UpdateDestructions(float seconds)
    {
        life.UpdateDestructions(seconds);
        foreach (var owner in settlements)
            owner.UpdateDestructions(seconds);
    }

    private void UpdateCropIncome(TimeSpan elapsed)
    {
        for (int owner = 0; owner < settlements.Length; owner++)
        {
            var settlement = settlements[owner];
            if (settlement.Buildings.Count == 0) continue;

            int wateredCrops = 0;
            foreach (var weather in life.Actors)
            {
                if (!weather.Spawned || weather.AtSea) continue;
                float reach = weather.Radius + TileSize / 2;
                foreach (var (cell, building) in settlement.Buildings)
                    if (building.Kind == UnitKind.Crop && Overlaps(weather.Position, IslandCellCenter(owner, cell), reach))
                        wateredCrops++;
            }
            if (wateredCrops > 0)
                settlement.AccrueCropIncome(elapsed, wateredCrops);
        }
    }

    private (bool FirstSinks, bool SecondSinks) RollPatrolCombat()
    {
        bool firstLoses = patrolBoatRandom.Next(2) == 0;
        bool bothSink = patrolBoatRandom.Next(2) == 0;
        return (firstLoses || bothSink, !firstLoses || bothSink);
    }

    private (bool PatrolSinks, bool PirateSinks) RollPirateCombat()
    {
        if (!dangerousWaters) return (false, true);
        // Version 1 replays used the two rolls from PT vs. PT combat.
        if (legacyPirateCombat) return RollPatrolCombat();
        return patrolBoatRandom.Next(100) switch
        {
            < 75 => (false, true),
            < 90 => (true, false),
            _ => (true, true)
        };
    }

    private bool EngagePatrolBoats(MapLife.Actor pirate)
    {
        bool engaged = false;
        for (int owner = 0; owner < settlements.Length; owner++)
        {
            var fleet = settlements[owner];
            for (int i = 0; i < fleet.Boats.Count; i++)
            {
                var boat = fleet.Boats[i];
                if (boat.Kind != UnitKind.PatrolBoat ||
                    !Overlaps(pirate.Position, boat.Position, pirate.Radius + BoatRadius)) continue;

                engaged = true;
                var (patrolSinks, pirateSinks) = RollPirateCombat();
                if (patrolSinks) SinkBoat(owner, i--);
                if (!pirateSinks) continue;
                fleet.SinkPirate();
                life.SinkPirate(pirate);
                return true;
            }
        }
        return engaged;
    }

    private bool SinkOverlappingPirates(MapLife.Actor weather)
    {
        bool destroyed = false;
        foreach (var pirate in life.Actors)
        {
            if (!pirate.Spawned || pirate.Kind != MapLife.Kind.Pirate ||
                !Overlaps(pirate.Position, weather.Position, pirate.Radius + weather.Radius)) continue;
            life.SinkPirate(pirate);
            destroyed = true;
        }
        return destroyed;
    }

    private void ApplyHurricaneContact(MapLife.Actor hurricane)
    {
        bool destroyed = SinkOverlappingPirates(hurricane);
        for (int owner = 0; owner < settlements.Length; owner++)
        {
            var boat = simulationIslands[owner]?.SelectedBoat ?? bots[owner]?.Helm;
            if (boat == null || InDock(boat) ||
                !Overlaps(boat.Position, hurricane.Position, hurricane.Radius + BoatRadius)) continue;
            int index = settlements[owner].Boats.IndexOf(boat);
            if (index < 0) continue;
            SinkBoat(owner, index);
            destroyed = true;
        }
        if (destroyed) playSound?.Invoke(GameSound.HurricaneDestroy);
    }

    private void UpdateInteractions(float seconds)
    {
        // Resolve contact before pirates can attack or fishing boats can catch fish.
        if (!LegacyHurricaneDamage)
            foreach (var actor in life.Actors)
                if (actor.Spawned && actor.Kind == MapLife.Kind.Hurricane)
                    ApplyHurricaneContact(actor);

        weatherClock += seconds;
        fishingClock += seconds;
        bool weatherTick = weatherClock >= 1, fishingTick = fishingClock >= FishingInterval;
        float roll = weatherTick ? simulationRandom.NextSingle() : 1;
        bool damageTick = false;
        if (weatherTick)
        {
            weatherClock -= 1;
            if (++secondsSinceWeatherDamageCheck == WeatherDamageIntervalSeconds)
            {
                damageTick = true;
                secondsSinceWeatherDamageCheck = 0;
            }
        }
        if (fishingTick) fishingClock = 0;
        bool caughtFish = false;
        bool boatSunk = false;
        foreach (var actor in life.Actors)
        {
            if (!actor.Spawned) continue;
            if (!actor.AtSea && weatherTick)
            {
                for (int i = 0; i < settlements.Length; i++)
                    ApplyWeather(actor, roll, i, damageTick);
                continue;
            }
            if (actor.Kind != MapLife.Kind.Pirate && !(actor.Kind == MapLife.Kind.Fish && fishingTick)) continue;
            if (actor.Kind == MapLife.Kind.Pirate && EngagePatrolBoats(actor))
            {
                boatSunk = true;
                if (!actor.Spawned) continue;
            }
            for (int owner = 0; owner < settlements.Length; owner++)
            for (int i = settlements[owner].Boats.Count - 1; i >= 0; i--)
            {
                var fleet = settlements[owner];
                var boat = fleet.Boats[i];
                if (boat.Kind != UnitKind.FishingBoat || !Overlaps(actor.Position, boat.Position, actor.Radius + BoatRadius)) continue;
                if (actor.Kind == MapLife.Kind.Fish)
                {
                    fleet.CatchFish();
                    bots[owner]?.RecordCatch(GridCellAt(owner, boat.Position));
                    caughtFish = true;
                }
                else if (!ShelteredFromAttack(owner, boat) && !fleet.Boats.Exists(b => b.Kind == UnitKind.PatrolBoat &&
                    Overlaps(b.Position, boat.Position, BoatRadius * 4)))
                {
                    SinkBoat(owner, i);
                    boatSunk = true;
                }
            }
        }
        if (caughtFish)
        {
            playSound?.Invoke(nextFishingSound);
            nextFishingSound = nextFishingSound == GameSound.Fish1 ? GameSound.Fish2 : GameSound.Fish1;
        }
        for (int owner = 0; !tradeTruce && owner < settlements.Length; owner++)
        {
            var fleet = settlements[owner].Boats;
            for (int i = fleet.Count - 1; i >= 0; i--)
            {
                var boat = fleet[i];
                if (boat.Kind != UnitKind.FishingBoat || ShelteredFromAttack(owner, boat)) continue;
                for (int enemy = 0; enemy < settlements.Length; enemy++)
                {
                    if (enemy == owner) continue;
                    var attacker = settlements[enemy].Boats.Find(b => b.Kind == UnitKind.PatrolBoat &&
                        Overlaps(b.Position, boat.Position, BoatRadius * 2) &&
                        bots[enemy]?.SparesFishingBoat(b, owner, boat) != true);
                    if (attacker == null) continue;
                    SinkBoat(owner, i, enemy, attacker);
                    boatSunk = true;
                    break;
                }
            }
        }
        if (boatSunk)
            playSound?.Invoke(GameSound.BoatDestroy);
    }

    private bool ShelteredFromAttack(int owner, Settlement.Boat boat) => InDock(boat) || FortCoversBoat(owner, boat);

    private float FortReach(int owner) => (settlements[owner].FortProtectionRadius + 0.5f) * TileSize + BoatRadius;

    private bool FortCoversBoat(int owner, Settlement.Boat boat)
    {
        float reach = FortReach(owner);
        foreach (var (cell, building) in settlements[owner].Buildings)
        {
            if (building.Kind != UnitKind.Fort) continue;
            Vector2 offset = boat.Position - IslandCellCenter(owner, cell);
            if (Math.Abs(offset.X) <= reach && Math.Abs(offset.Y) <= reach) return true;
        }
        return false;
    }

    private void ApplyWeather(MapLife.Actor weather, float roll, int owner, bool damageTick)
    {
        var settlement = settlements[owner];
        bool hurricane = weather.Kind == MapLife.Kind.Hurricane && damageTick;
        bool hurricaneDamage = hurricane && roll < HurricaneDamagePercent / 100f;
        bool damageStructures = rulesVersion < 6 ? hurricane && roll < 0.3f : hurricaneDamage;
        bool damageBoats = rulesVersion < 6 ? hurricane && roll < 0.1f : hurricaneDamage;
        bool stormDamage = weather.Kind == MapLife.Kind.Storm && damageTick && roll < StormDamagePercent / 100f;
        bool wateredCrops = false;
        bool destroyed = false;
        foreach (var (cell, building) in settlement.Buildings)
        {
            if (!Overlaps(weather.Position, IslandCellCenter(owner, cell), weather.Radius + TileSize / 2)) continue;
            wateredCrops |= building.Kind == UnitKind.Crop;
            if (stormDamage || damageStructures)
            {
                settlement.DestroyStructure(cell);
                bots[owner]?.RecordDamage(building.Kind, cell);
                if (building.Kind != UnitKind.Rebel)
                    settlement.WeatherStructuresLost++;
                settlement.Population = Math.Max(0, settlement.Population - simulationRandom.Next(102));
                destroyed = true;
            }
        }
        for (int i = settlement.Boats.Count - 1; i >= 0; i--)
        {
            var boat = settlement.Boats[i];
            if (!Overlaps(boat.Position, weather.Position, weather.Radius + BoatRadius) || InDock(boat)) continue;
            bool legacySteered = LegacyHurricaneDamage &&
                (boat == simulationIslands[owner]?.SelectedBoat || bots[owner]?.Helm == boat);
            if (stormDamage || damageBoats || (hurricane && legacySteered))
            {
                SinkBoat(owner, i);
                destroyed = true;
            }
        }
        if (stormDamage || (hurricane && LegacyHurricaneDamage))
            destroyed |= SinkOverlappingPirates(weather);
        if (wateredCrops)
            playSound?.Invoke(GameSound.RainCrops);
        if (destroyed)
            playSound?.Invoke(hurricane ? GameSound.HurricaneDestroy : GameSound.StormDestroy);
    }
}

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed class MapLife
{
    internal enum Kind { Fish, Pirate, Rain, Storm, Hurricane }
    internal enum DrawLayer { Fish, Pirates, Weather }
    internal readonly record struct PathPoint(Vector2 Position, float Age);

    internal static readonly Rectangle PirateSprite = new(193, 26, 23, 23);
    internal const int CloudScale = 2;
    private const float CloudSize = 51;
    private const float WeatherSpeedChangeLength = 240f;
    private const double PirateRespawnDelay = 5;

    internal sealed class Actor(Kind kind)
    {
        public Kind Kind = kind;
        public Vector2 Position;
        public float Heading, Age, Phase;
        public bool Spawned;
        public bool Destroyed;
        public SpriteBreakup Breakup;
        public double RespawnTimeRemaining;
        public float SizeScale = 1f;
        public IReadOnlyList<PathPoint> ProjectedPath;
        public Vector2 WeatherOrigin;
        public float LoopStart, LoopLength;
        public int LoopDirection;
        public float TurnStart, TurnRadius, TurnAngle;
        public float SpeedChangeStart, SpeedChange;

        public bool AtSea => Kind is Kind.Fish or Kind.Pirate;
        public bool FacesLeft => AtSea && MathF.Cos(Heading) < 0;
        public Rectangle CurrentSprite => Kind switch
        {
            Kind.Fish => FishSprite(Frame(2)),
            Kind.Pirate => PirateSprite,
            Kind.Rain => RainSprite(Frame(8.8f)),
            Kind.Storm => StormSprite(Frame(8.8f)),
            _ => HurricaneSprite(Frame(6))
        };
        private int Frame(float framesPerSecond) => (int)((Age + Phase) * framesPerSecond);

        private float BaseSpriteSize => Kind switch
        {
            Kind.Fish => 34,
            Kind.Pirate => 24.75f,
            Kind.Hurricane => 63,
            _ => CloudSize
        };
        // Scale the art independently of movement and interaction radii.
        public float SpriteSize => BaseSpriteSize * SizeScale * (Kind switch
        {
            Kind.Fish => 1.5f,
            Kind.Rain or Kind.Storm => CloudScale,
            _ => 1f
        });
        public int Radius => (int)MathF.Ceiling((Kind == Kind.Pirate ? 12 : BaseSpriteSize / 2f) * SizeScale);
        // All weather follows the same course regardless of its damage radius.
        public int TravelRadius => AtSea ? Radius : (int)MathF.Ceiling(CloudSize / 2f * SizeScale);
    }

    private readonly Func<Vector2, int, bool> openWater;
    private readonly Action<GameSound> playSound;
    private readonly List<Actor> actors = [];
    private readonly Texture2D atlas;
    public Texture2D RaisedAtlas { get; set; }
    private Rectangle[] pirateBlocks;
    private Rectangle[] raisedPirateBlocks;
    public ReadOnlySpan<Rectangle> PirateBlocks => RaisedAtlas == null
        ? pirateBlocks ??= SpriteBreakup.ReadBlocks(atlas, PirateSprite, boat: true)
        : raisedPirateBlocks ??= SpriteBreakup.ReadBlocks(RaisedAtlas, PirateSprite, boat: true);
    private Random random;
    private bool hurricaneSeason;
    private Rectangle sea;

    public MapLife(Texture2D atlas, Func<Vector2, int, bool> openWater, Action<GameSound> playSound = null)
    {
        this.atlas = atlas;
        this.openWater = openWater;
        this.playSound = playSound;
    }

    public void Start(Random rng, Rectangle bounds, MatchOptions options, float sizeScale = 1f) =>
        Start(rng, bounds, options.FishCount, options.PirateCount, options.WeatherCount, sizeScale,
            options.Rules.HasFlag(MatchRule.HurricaneSeason));

    public void Start(Random rng, Rectangle bounds, int fishCount, int pirateCount, int weatherCount, float sizeScale = 1f,
        bool hurricaneSeason = false)
    {
        this.hurricaneSeason = hurricaneSeason;
        random = rng;
        sea = bounds;
        actors.Clear();
        void Populate(Kind kind)
        {
            var actor = new Actor(kind) { SizeScale = sizeScale };
            Spawn(actor);
            actors.Add(actor);
            if (kind == Kind.Hurricane) playSound?.Invoke(GameSound.HurricaneSpawn);
        }

        for (int i = 0; i < fishCount; i++) Populate(Kind.Fish);
        for (int i = 0; i < pirateCount; i++) Populate(Kind.Pirate);
        for (int i = 0; i < weatherCount; i++) Populate(NextWeather());
    }

    internal static bool OverlapsLand(bool[,] land, float cell, Vector2 local, Vector2 halfSize)
    {
        int left = Math.Max(0, (int)MathF.Floor((local.X - halfSize.X) / cell));
        int top = Math.Max(0, (int)MathF.Floor((local.Y - halfSize.Y) / cell));
        int right = Math.Min(land.GetLength(0) - 1, (int)MathF.Floor((local.X + halfSize.X) / cell));
        int bottom = Math.Min(land.GetLength(1) - 1, (int)MathF.Floor((local.Y + halfSize.Y) / cell));
        for (int y = top; y <= bottom; y++)
        for (int x = left; x <= right; x++)
            if (land[x, y]) return true;
        return false;
    }

    private Kind NextWeather()
    {
        int roll = random.Next(100);
        if (roll < (hurricaneSeason ? 70 : 80)) return Kind.Rain;
        if (roll < (hurricaneSeason ? 90 : 98)) return Kind.Storm;
        return Kind.Hurricane;
    }

    private float Range(float low, float high) => MathHelper.Lerp(low, high, random.NextSingle());

    private void Spawn(Actor actor)
    {
        actor.ProjectedPath = null;
        int r = actor.TravelRadius;
        actor.Age = 0;
        actor.Phase = Range(0, MathF.Tau);
        actor.Spawned = true;
        if (!actor.AtSea)
        {
            SpawnWeather(actor, r);
            return;
        }

        int firstEdge = random.Next(3);
        // Try each entry edge until there is enough clearance from land.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var (origin, along, outward, length, heading) = ((firstEdge + attempt) % 3) switch
            {
                0 => (new Vector2(sea.Left + r, sea.Top + r), Vector2.UnitY, -Vector2.UnitX, sea.Height, 0f),
                1 => (new Vector2(sea.Right - r, sea.Top + r), Vector2.UnitY, Vector2.UnitX, sea.Height, MathF.PI),
                _ => (new Vector2(sea.Left + r, sea.Bottom - r), Vector2.UnitX, Vector2.UnitY, sea.Width, -MathHelper.PiOver2)
            };
            int span = length - 2 * r + 1;
            int start = random.Next(span);
            for (int offset = 0; offset < span; offset++)
            {
                Vector2 point = origin + along * ((start + offset) % span);
                if (!openWater(point, r)) continue;

                actor.Position = point + outward * (2 * r);
                actor.Heading = heading + Range(-0.6f, 0.6f);
                actor.Destroyed = false;
                return;
            }
        }

        actor.Spawned = false;
    }

    private void SpawnWeather(Actor actor, int radius)
    {
        float inset = Math.Min(160f, Math.Min(sea.Width, sea.Height) / 3f);
        actor.Position = actor.WeatherOrigin = new Vector2(Range(sea.Left + inset, sea.Right - inset), sea.Top - radius);
        actor.Heading = MathHelper.PiOver2 + Range(-0.35f, 0.35f);
        actor.LoopStart = radius + Range(100f, 155f);
        actor.LoopLength = random.NextSingle() < 0.10f ? Range(180f, 300f) : 0f;
        actor.LoopDirection = random.Next(2) == 0 ? -1 : 1;

        actor.TurnStart = actor.LoopStart + Range(55f, 120f);
        actor.TurnRadius = Range(85f, 135f);
        float turn = random.Next(10) switch
        {
            0 => MathF.PI,
            1 => -MathF.PI,
            2 or 3 => MathHelper.PiOver2,
            4 or 5 => -MathHelper.PiOver2,
            _ => 0f
        };
        actor.TurnAngle = turn + Range(-0.25f, 0.25f);

        actor.SpeedChange = random.Next(20) switch
        {
            < 5 => -0.95f,
            < 7 => 0.4f,
            _ => 0f
        };
        actor.SpeedChangeStart = actor.SpeedChange == 0 ? 0f : radius + Range(95f, 285f);
    }

    private bool WithinTravelBounds(Vector2 point, int radius) =>
        point.X >= sea.Left - radius && point.X <= sea.Right + radius &&
        point.Y >= sea.Top - radius && point.Y <= sea.Bottom + radius;

    public void SinkPirate(Actor pirate)
    {
        pirate.Spawned = false;
        pirate.Destroyed = true;
        pirate.Breakup = new SpriteBreakup();
    }

    public void Resize(Rectangle bounds, float sizeScale = 1f)
    {
        Rectangle previous = sea;
        sea = bounds;
        foreach (Actor actor in actors)
        {
            actor.ProjectedPath = null;
            actor.SizeScale = sizeScale;
            if (actor.Destroyed && actor.Breakup == null) continue;
            actor.Position = new Vector2(
                sea.X + (actor.Position.X - previous.X) * sea.Width / previous.Width,
                sea.Y + (actor.Position.Y - previous.Y) * sea.Height / previous.Height);
            if (actor.Destroyed) continue;
            if (!actor.Spawned || !WithinTravelBounds(actor.Position, actor.TravelRadius) ||
                (actor.AtSea && !openWater(actor.Position, actor.Radius)))
                Spawn(actor);
            else if (!actor.AtSea)
                actor.WeatherOrigin = actor.Position - WeatherOffset(actor, actor.Age);
        }
    }

    public void UpdateDestructions(float seconds)
    {
        foreach (Actor actor in actors)
            if (actor.Breakup != null && actor.Breakup.Advance(seconds))
            {
                actor.Breakup = null;
                actor.RespawnTimeRemaining = PirateRespawnDelay;
            }
    }

    private static float BaseSpeed(Kind kind) => kind switch
    {
        Kind.Fish => 12,
        Kind.Pirate => 25,
        _ => 19
    };

    private static Vector2 Direction(float heading) => new(MathF.Cos(heading), MathF.Sin(heading));

    private static Vector2 WeatherOffset(Actor actor, float age)
    {
        float distance = BaseSpeed(actor.Kind) * age;
        if (actor.SpeedChange != 0 && distance > actor.SpeedChangeStart)
        {
            // Integrate the eased speed change so the route is independent of the update rate.
            float progress = Math.Min(distance - actor.SpeedChangeStart, WeatherSpeedChangeLength);
            const float distancePerRadian = WeatherSpeedChangeLength / MathF.Tau;
            distance += 0.5f * actor.SpeedChange *
                (progress - distancePerRadian * MathF.Sin(progress / distancePerRadian));
        }
        float intoLoop = distance - actor.LoopStart;
        Vector2 course;
        if (intoLoop > 0 && intoLoop < actor.LoopLength)
        {
            float radius = actor.LoopLength / MathF.Tau;
            float angle = intoLoop / radius;
            course = new Vector2(actor.LoopStart + radius * MathF.Sin(angle),
                actor.LoopDirection * radius * (1 - MathF.Cos(angle)));
        }
        else
            course = WeatherTurn(actor, intoLoop > 0 ? distance - actor.LoopLength : distance);

        course.Y += 12f * (MathF.Sin(course.X / 55f + actor.Phase) - MathF.Sin(actor.Phase));
        Vector2 forward = Direction(actor.Heading);
        return forward * course.X + new Vector2(-forward.Y, forward.X) * course.Y;
    }

    private static Vector2 WeatherTurn(Actor actor, float distance)
    {
        if (distance <= actor.TurnStart || actor.TurnAngle == 0)
            return new Vector2(distance, 0);

        float intoTurn = distance - actor.TurnStart;
        float arcLength = MathF.Abs(actor.TurnAngle) * actor.TurnRadius;
        float turnSign = MathF.Sign(actor.TurnAngle);
        Vector2 direction = Direction(turnSign * Math.Min(intoTurn, arcLength) / actor.TurnRadius);
        var turn = new Vector2(actor.TurnStart + actor.TurnRadius * turnSign * direction.Y,
            actor.TurnRadius * turnSign * (1 - direction.X));
        return turn + direction * Math.Max(0, intoTurn - arcLength);
    }

    internal static Vector2 Velocity(Actor actor)
    {
        if (actor.AtSea) return Direction(actor.Heading) * BaseSpeed(actor.Kind);
        const float step = 1f / 60f;
        return (WeatherOffset(actor, actor.Age + step) - WeatherOffset(actor, actor.Age)) / step;
    }

    private static Vector2 NextPosition(Actor actor, Vector2 position, float age, float seconds) =>
        actor.AtSea ? position + Velocity(actor) * seconds : actor.WeatherOrigin + WeatherOffset(actor, age);

    // Keep the preview anchored until the course or map changes.
    internal IReadOnlyList<PathPoint> Path(Actor actor) =>
        actor.Spawned ? actor.ProjectedPath ??= ProjectPath(actor) : Array.Empty<PathPoint>();

    // Sample the same curved course shown by the path overlay. Ignore time spent moving the cursor.
    internal float WeatherSeconds(Kind kind, Vector2 center, float radius, float arrival, float horizon)
    {
        const float step = 0.5f;
        float seconds = 0;
        foreach (var actor in actors)
        {
            if (!actor.Spawned || actor.Kind != kind) continue;
            float reach = actor.Radius + radius;
            for (float t = arrival + step / 2; t < horizon; t += step)
            {
                Vector2 position = actor.WeatherOrigin + WeatherOffset(actor, actor.Age + t);
                if (!WithinTravelBounds(position, actor.TravelRadius)) break;
                if (Vector2.DistanceSquared(center, position) <= reach * reach) seconds += step;
            }
        }
        return seconds;
    }

    internal bool InStormPath(Vector2 center, float radius)
    {
        foreach (var actor in actors)
        {
            if (!actor.Spawned || actor.Kind is not (Kind.Storm or Kind.Hurricane)) continue;
            float reach = actor.Radius + radius;
            Vector2 start = actor.Position;
            if (Vector2.DistanceSquared(center, start) <= reach * reach) return true;

            // The cached path includes the trail behind the storm, even on loops.
            var path = Path(actor);
            for (int i = 0; i < path.Count; i++)
            {
                var (end, age) = path[i];
                if (age <= actor.Age) continue;
                Vector2 segment = end - start;
                float lengthSquared = segment.LengthSquared();
                if (lengthSquared == 0) continue;
                float t = Math.Clamp(Vector2.Dot(center - start, segment) / lengthSquared, 0, 1);
                if (Vector2.DistanceSquared(center, start + segment * t) <= reach * reach) return true;
                start = end;
            }
        }
        return false;
    }

    private List<PathPoint> ProjectPath(Actor actor)
    {
        Vector2 position = actor.Position;
        float age = actor.Age;
        var path = new List<PathPoint> { new(position, age) };
        const float step = 1f / 60f;
        int radius = actor.TravelRadius;
        float travelBudget = sea.Width + sea.Height + 4 * radius;
        // Allow for the approach, loop, turn, and speed variation before the final leg.
        if (!actor.AtSea)
            travelBudget += actor.TurnStart + actor.LoopLength + actor.TurnRadius * MathF.Abs(actor.TurnAngle)
                + WeatherSpeedChangeLength;
        int limit = (int)MathF.Ceiling(travelBudget / (BaseSpeed(actor.Kind) * step));
        for (int i = 1; i <= limit; i++)
        {
            float nextAge = actor.Age + i * step;
            Vector2 next = NextPosition(actor, position, nextAge, step);
            if (!WithinTravelBounds(next, radius) || (actor.AtSea && !openWater(next, radius)))
            {
                if (path[^1].Age != age)
                    path.Add(new(position, age));
                break;
            }
            position = next;
            age = nextAge;
            if (i % 6 == 0) path.Add(new(position, age));
        }
        return path;
    }

    public void Update(float seconds)
    {
        foreach (Actor actor in actors)
        {
            if (!actor.Spawned)
            {
                if (actor.Destroyed && actor.Breakup == null)
                {
                    actor.RespawnTimeRemaining = Math.Max(0, actor.RespawnTimeRemaining - seconds);
                    if (actor.RespawnTimeRemaining == 0)
                        Spawn(actor);
                }
                continue;
            }

            actor.Age += seconds;
            Vector2 next = NextPosition(actor, actor.Position, actor.Age, seconds);
            if (!WithinTravelBounds(next, actor.TravelRadius))
            {
                if (!actor.AtSea)
                    actor.Kind = NextWeather();
                Spawn(actor);
                if (actor.Kind == Kind.Hurricane) playSound?.Invoke(GameSound.HurricaneSpawn);
            }
            else if (actor.AtSea && !openWater(next, actor.Radius))
            {
                actor.Heading = Range(0, MathF.Tau);
                actor.ProjectedPath = null;
            }
            else
                actor.Position = next;
        }
    }

    public IEnumerable<Actor> Actors => actors;

    internal const int FishFrames = 4, CloudFrames = 10, HurricaneFrames = 6;
    internal static Rectangle FishSprite(int frame) => new(1 + frame % FishFrames * 40, 64, 32, 36);
    internal static Rectangle RainSprite(int frame) => new(238 + frame % CloudFrames * 69, 0, 54, 51);
    internal static Rectangle StormSprite(int frame) => new(238 + frame % CloudFrames * 69, 63, 54, 51);
    internal static Rectangle HurricaneSprite(int frame) => new(448 + frame % HurricaneFrames * 80, 128, 64, 64);

    public void Draw(SpriteBatch batch, DrawLayer layer, float renderScale,
        float spriteScale = 1f, float hurricaneMultiplier = 1f)
    {
        // Keep shadows beneath all the weather sprites when storms overlap.
        if (layer == DrawLayer.Weather && RaisedAtlas != null)
            DrawPass(batch, layer, renderScale, spriteScale, hurricaneMultiplier, shadows: true);
        DrawPass(batch, layer, renderScale, spriteScale, hurricaneMultiplier, shadows: false);
    }

    private void DrawPass(SpriteBatch batch, DrawLayer layer, float renderScale,
        float spriteScale, float hurricaneMultiplier, bool shadows)
    {
        Texture2D sprites = RaisedAtlas ?? atlas;
        foreach (Actor actor in actors)
        {
            DrawLayer actorLayer = actor.Kind switch
            {
                Kind.Fish => DrawLayer.Fish,
                Kind.Pirate => DrawLayer.Pirates,
                _ => DrawLayer.Weather
            };
            if (actorLayer != layer || (!actor.Spawned && actor.Breakup == null)) continue;

            bool facesLeft = actor.FacesLeft;
            float size = actor.SpriteSize * spriteScale;
            if (actor.Kind == Kind.Hurricane) size *= hurricaneMultiplier;
            if (actor.Breakup != null)
            {
                actor.Breakup.Draw(batch, sprites, PirateSprite, PirateBlocks, actor.Position, size, facesLeft);
                continue;
            }

            Rectangle source = actor.CurrentSprite;
            float scale = size / Math.Max(source.Width, source.Height);
            bool cloud = actor.Kind is Kind.Rain or Kind.Storm;
            float widthScale = cloud ? 1.5f : 1f;
            float opacity = 1;
            if (cloud)
            {
                // Fade wide clouds as they cross the map edge.
                float outsideX = Math.Max(sea.Left - actor.Position.X, actor.Position.X - sea.Right);
                float outsideY = Math.Max(sea.Top - actor.Position.Y, actor.Position.Y - sea.Bottom);
                opacity = Math.Clamp(1 - Math.Max(outsideX, outsideY) / actor.Radius, 0, 1);
            }
            Vector2 extent = source.Size.ToVector2() * new Vector2(scale * widthScale, scale);
            if (shadows)
            {
                Vector2 offset = extent * new Vector2(0.06f, cloud ? 0.25f : 0.12f);
                if (cloud)
                {
                    // Use the flat frame so the cloud's raised edge casts no extra shadow.
                    const int cloudRows = 16;
                    var drops = new Rectangle(source.X, source.Y + cloudRows, source.Width, source.Height - cloudRows);
                    Vector2 pixels = Vector2.Round(extent * renderScale);
                    Vector2 corner = PixelArt.SpriteCorner(actor.Position, pixels, renderScale);
                    Vector2 unit = pixels / source.Size.ToVector2();
                    Vector2 shift = Vector2.Round(new Vector2(2, 4) * unit);
                    Vector2 start = corner + new Vector2(0, cloudRows * unit.Y) + shift;
                    batch.Draw(atlas, start / renderScale, drops, Color.Black * (0.16f * opacity),
                        0, Vector2.Zero, unit / renderScale, SpriteEffects.None, 0);

                    source.Height = cloudRows;
                    extent.Y = source.Height * scale;
                }
                batch.DrawSprite(sprites, source, actor.Position + offset, extent,
                    Color.Black * (0.28f * opacity), renderScale);
                continue;
            }
            batch.DrawSprite(sprites, source, actor.Position, extent, Color.White * opacity, renderScale,
                facesLeft ? SpriteEffects.FlipHorizontally : SpriteEffects.None);
        }
    }
}

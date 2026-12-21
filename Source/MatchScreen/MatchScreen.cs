using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MatchScreen : IDisposable
{
    public const int MinimumWidth = 800;
    public const int Height = 720;
    public const float CursorSpeed = 230;
    public static readonly Color Background = new(14, 16, 29);

    private static readonly (Color Accent, Color Fill)[] IslandColors =
    [
        (new(149, 229, 121), new(25, 47, 41)),
        (new(255, 144, 135), new(58, 34, 44)),
        (new(118, 202, 255), new(26, 42, 60)),
        (new(240, 193, 93), new(58, 47, 32))
    ];

    private static readonly string[] CpuNames =
    [
        "ATLAS", "SOLON", "MAGNUS", "CYRUS", "NERO", "TITUS", "DARIUS", "LEONIDAS", "CAESAR", "AUGUSTUS",
        "TRAJAN", "HADRIAN", "CATO", "BRUTUS", "ROMULUS", "REMUS", "CLEON", "DRACO", "MIDAS", "HECTOR",
        "ARES", "ODIN", "THOR", "LOKI", "ZEUS", "APOLLO", "HERMES", "POSEIDON", "KRONOS", "HELIOS",
        "HORUS", "ANUBIS", "ISHTAR", "ATHENA", "HERA", "FREYA", "AVALON", "ARCADIA", "OLYMPIA", "SPARTA",
        "CORINTH", "RHODES", "DELOS", "CRETE", "NAXOS", "ITHACA", "SAMOS", "THERA", "TITAN", "TRITON",
        "OCEANUS", "PROTEUS", "NEPTUNE", "NEREUS", "AEOLUS", "BOREAS", "ZEPHYR", "NOTUS", "ORION", "SIRIUS",
        "NOVA", "VEGA", "ALTAIR", "POLARIS", "ZENITH", "APEX", "AXIOM", "NEXUS", "SARGON", "XERXES",
        "RAMSES", "ASHOKA", "HANNIBAL", "SCIPIO", "ATTILA", "GENGHIS", "KUBLAI", "SALADIN", "RURIK", "RAGNAR",
        "ALFRED", "ARTHUR", "ROLAND", "BALDWIN", "CORSAIR", "ADMIRAL", "REGENT", "CONSUL", "BARON", "SULTAN",
        "PHARAOH", "WARLORD", "MARINER", "CASTAWAY", "ARGONAUT", "SEAFARER", "SOLARA", "OCEANA", "AETHER", "ELYSIUM"
    ];

    internal static string[] ShuffleCpuNames()
    {
        var names = (string[])CpuNames.Clone();
        Random.Shared.Shuffle(names);
        return names;
    }

    private static readonly Color Text = new(243, 242, 231);
    private static readonly Color SecondaryText = new(174, 181, 208);
    private static readonly Color Gold = new(255, 222, 132);
    private static readonly Color GoldGainTint = new(255, 202, 40);
    internal static readonly Color Land = new(208, 191, 137);
    private static readonly Color IslandSideTint = new(158, 148, 136);
    internal static Color ShadedSide(Color face) => new(face.ToVector3() * IslandSideTint.ToVector3());
    private static readonly Color RebelHighlight = new(255, 104, 104);

    private const float SoloClassicMapScale = 0.65f;
    private readonly record struct Island(Texture2D Texture, Texture2D GridTexture, Texture2D LandMask,
        Rectangle Bounds, Vector2 Placement, bool[,] Buildable, bool[,] LandCells, int[,] LandPixelSums, Point SpawnCell,
        StructureShore Shore)
    {
        public void Dispose()
        {
            Texture?.Dispose();
            GridTexture?.Dispose();
            Shore.Dispose();
            LandMask?.Dispose();
        }
    }
    private Island[] islands = [];
    private readonly MapLife life;
    private readonly BuildWheel buildWheel;
    private readonly Action<GameSound> playSound;
    private readonly Vector2[] origins = new Vector2[4];
    private (Point Size, Point[] Positions) generatedLayout;
    private Rectangle sea;
    private float scale;
    private int layoutWidth;
    private const int margin = 24, gap = 10, panelHeight = 94, mapTop = 58, bottomMargin = 10;
    private const int MinSingleRowPanelWidth = 240;
    private (int Columns, int Width, int Top) panelLayout;
    private int ignoredStartPanel = -1;
    private static readonly TimeSpan GoldTickInterval = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan GoldBounceDuration = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan GoldPurchaseFlashDuration = TimeSpan.FromSeconds(0.5);
    private struct GoldCounter(int startingGold)
    {
        public int Displayed = startingGold, Balance = startingGold;
        public int PurchaseCount;
        public TimeSpan Elapsed, BounceRemaining, PurchaseFlashRemaining;
        public bool Shrinking, TiltRight;
    }
    private GoldCounter[] goldCounters = [];
    private int GameplayWidth => layoutWidth - 2 * margin;
    internal static readonly Color Water = new(38, 56, 192);
    private string mapSeed = "";
    private bool classicIslands;
    private int? soloClassicIsland;
    internal const int GridSize = 18; // Terrain pixels per side of a structure cell.
    private float TileSize => GridSize * scale;
    private const int MinimumIslandGap = 4; // Clear water tiles between shorelines.
    private const int GeneratedMapBorder = 2;
    private int roundCount, round;
    private IslandResult[] resultsHistory = [];
    private TimeSpan roundLength, remaining;
    private static readonly TimeSpan MaxSimulationStep = TimeSpan.FromSeconds(0.25);
    public bool Finished { get; private set; }
    public bool HasCompletedRound => round > 1 || remaining == TimeSpan.Zero;
    private (float Size, float Width, float Roughness, float Lobes) islandShape;
    private readonly SpriteFont largeFont;
    private readonly SpriteFont smallFont;
    private readonly SpriteFont hudLabelFont;
    private readonly Texture2D pixel;
    private readonly Texture2D atlas;
    private Texture2D raisedAtlas;
    private readonly ClassicMap classicMap;

    public MatchScreen(Texture2D atlas, ClassicMap classicMap, SpriteFont largeFont, SpriteFont smallFont, SpriteFont hudLabelFont,
        GraphicsDevice graphicsDevice, Action<GameSound> playSound)
    {
        this.classicMap = classicMap;
        this.atlas = atlas;
        this.playSound = playSound;
        life = new MapLife(atlas, IsOpenWater, playSound);
        this.largeFont = largeFont;
        this.smallFont = smallFont;
        this.hudLabelFont = hudLabelFont;
        pixel = new Texture2D(graphicsDevice, 1, 1);
        pixel.SetData(new[] { Color.White });
        buildWheel = new BuildWheel(atlas, pixel, smallFont);
    }

    // Run the same simulation and replay path without a graphics device in tests.
    internal MatchScreen(ClassicMap map)
    {
        classicMap = map;
        life = new MapLife(null, IsOpenWater);
    }

    public void Start(MatchOptions options, ReplaySetup setup, Vector2 startPointer, ReplayHeader replay = null,
        Lobby lobby = null)
    {
        Recording = replay == null ? new ReplayLog() : null;
        PrepareIslands(options);
        layoutWidth = 0;
        Layout(setup.Width);
        // START MATCH can leave the pointer over a player panel before the first frame.
        ignoredStartPanel = PlayerPanelAt(startPointer);
        life.Start(CreateSeededRandom(mapSeed + "/life"), sea, options, MapLifeSizeScale);
        StartPlayers(options, setup);
        simulationPlayers = players;
        simulationIslands = islandPlayers;
        Networked = lobby != null;
        if (Networked)
        {
            // The local pointer stays responsive while authoritative orders are in flight.
            players = [new LocalPlayer(this, lobby.Island, buildWheel, 0, MatchOptions.AnyInput)];
            if (!lobby.AllowMouseInput && buildWheel != null) BeginControllerCursor();
            islandPlayers = new LocalPlayer[islands.Length];
            if (!lobby.Watching) islandPlayers[lobby.Island] = players[0];
        }
        var names = replay == null && lobby == null ? ShuffleCpuNames() : null;
        var rules = options.Rules;
        tradeTruce = rules.HasFlag(MatchRule.TradeTruce);
        dangerousWaters = rules.HasFlag(MatchRule.Privateers);
        legacyPirateCombat = replay?.Version == 1;
        rulesVersion = replay?.Version ?? ReplayHeader.CurrentVersion;
        settlements = new Settlement[islands.Length];
        goldCounters = new GoldCounter[islands.Length];
        bots = new BotGovernor[islands.Length];
        botPurchaseInterval = options.DecisionPace switch
        {
            BotPace.Relaxed => 6, BotPace.Quick => 1.5f, _ => 3
        };
        for (int i = 0; i < settlements.Length; i++)
        {
            var seat = setup.Seats[i];
            int player = seat.Player;
            settlements[i] = new Settlement(islands[i].Buildable, options.StartingGold, rules, seat.IsEmpty)
            {
                Name = seat.IsEmpty ? "CLOSED" : lobby != null ? lobby.Roster[lobby.Owner(i)].Name :
                    replay?.Islands[i].Name ?? (player < 0 ? names[i] : options.DisplayPlayerName(player)),
                AccentColor = IslandColor(i),
                CardColor = IslandColors[i].Fill
            };
            goldCounters[i] = new GoldCounter(settlements[i].Gold);
            if (player < 0 && seat.Strategy != BotStrategy.Off)
                StartBot(i, seat.Strategy, seat.Seed);
        }
        dockFootprints = new Rectangle?[islands.Length];
        LayoutDocks();
        simulationRandom = CreateSeededRandom(mapSeed + "/economy");
        patrolBoatBehavior = options.PatrolBoats;
        patrolBoatRandom = CreateSeededRandom(mapSeed + "/pt-boats");
        weatherClock = fishingClock = 0;
        secondsSinceWeatherDamageCheck = 0;
        nextFishingSound = GameSound.Fish1;
        roundCount = options.RoundCount;
        round = 1;
        Finished = false;
        roundLength = TimeSpan.FromSeconds(options.RoundLengthSeconds);
        remaining = roundLength;
        resultsHistory = settlements.Select(owner => new IslandResult(new int[roundCount + 1],
            new int[roundCount + 1], new int[roundCount + 1], 0, 0, owner.Name)).ToArray();
        RecordRoundResults(0);
    }

    private void RecordRoundResults(int completedRound)
    {
        for (int island = 0; island < settlements.Length; island++)
        {
            var owner = settlements[island];
            var history = resultsHistory[island];
            history.Scores[completedRound] = (int)MathF.Ceiling(owner.Score);
            history.Gold[completedRound] = owner.Gold;
            history.Census[completedRound] = (int)MathF.Ceiling(owner.Population);
        }
    }

    // Leaving exactly at rollover should not add an empty round to the results.
    private int LastResultRound => remaining == roundLength && round > 1 ? round - 1 : round;

    public void Finish()
    {
        if (Finished) return;
        Finished = true;
        foreach (var player in players) player.SelectedBoat = null;
        RecordRoundResults(LastResultRound);
        playSound?.Invoke(GameSound.GameOver);
    }

    public ReplayHeader LoadResults(MatchResults results, ReplaySetup setup)
    {
        int elapsedSeconds = (int)((roundLength * round - remaining).TotalSeconds);
        int lastRound = LastResultRound;

        for (int island = 0; island < settlements.Length; island++)
        {
            var owner = settlements[island];
            var history = resultsHistory[island];
            resultsHistory[island] = history with
            {
                Scores = history.Scores[..(lastRound + 1)],
                Gold = history.Gold[..(lastRound + 1)],
                Census = history.Census[..(lastRound + 1)],
                TotalRebels = owner.TotalRebels,
                LongestPeace = owner.LongestPeace,
                PeakFleet = owner.PeakFleet,
                EnemyBoatsSunk = owner.EnemyBoatsSunk,
                PiratesSunk = owner.PiratesSunk,
                WeatherStructuresLost = owner.WeatherStructuresLost
            };
        }
        results.Start(resultsHistory, (int)roundLength.TotalSeconds, roundCount, elapsedSeconds, setup.Seats);
        return new ReplayHeader(ReplayHeader.CurrentVersion, DateTimeOffset.UtcNow, setup, resultsHistory,
            elapsedSeconds, Utopic.GameVersion);
    }

    private void PrepareIslands(MatchOptions options)
    {
        IslandShapeOptions shape = options.IslandShape;
        var shapeValues = (shape.Size, shape.LandWidth, shape.CoastRoughness, shape.CoastalLobes);
        string seed = options.MapSeed;
        bool useClassic = options.UsesClassicIslands;
        int? solo = options.SoloClassicIsland;
        if (options.IslandCount == islands.Length && classicIslands == useClassic &&
            soloClassicIsland == solo &&
            (useClassic || seed == mapSeed && islandShape == shapeValues))
        {
            mapSeed = seed;
            return;
        }

        foreach (Island island in islands)
            island.Dispose();

        mapSeed = seed;
        classicIslands = useClassic;
        soloClassicIsland = solo;
        islands = solo switch
        {
            0 => [CreateIsland(classicMap.Left)],
            1 => [CreateIsland(classicMap.Right)],
            _ when useClassic => [CreateIsland(classicMap.Left), CreateIsland(classicMap.Right)],
            _ => GenerateIslands(options.IslandCount, shape, seed)
        };
        islandShape = shapeValues;
        layoutWidth = 0;
    }

    public static Color IslandColor(int index) => IslandColors[index].Accent;

    private (Vector2 Origin, float Scale) PreviewLayout(int width, Rectangle bounds, MatchOptions options)
    {
        PrepareIslands(options);
        Layout(width);

        float previewScale = MathF.Min((float)bounds.Width / sea.Width, (float)bounds.Height / sea.Height);
        Vector2 origin = bounds.Center.ToVector2() - sea.Center.ToVector2() * previewScale;
        return (origin, previewScale);
    }

    public int PreviewIslandAt(int width, Rectangle bounds, MatchOptions options, Vector2 pointer)
    {
        if (!bounds.Contains(pointer)) return -1;
        var (origin, previewScale) = PreviewLayout(width, bounds, options);
        Vector2 position = (pointer - origin) / previewScale;
        for (int i = 0; i < islands.Length; i++)
        {
            Vector2 badge = origin + IslandSpawnCenter(i) * previewScale;
            if (Math.Abs(pointer.X - badge.X) <= 12 && Math.Abs(pointer.Y - badge.Y) <= 12) return i;
            Point cell = GridCellAt(i, position);
            var land = islands[i].LandCells;
            if ((uint)cell.X < land.GetLength(0) && (uint)cell.Y < land.GetLength(1) && land[cell.X, cell.Y]) return i;
        }
        return -1;
    }

    public void DrawPreview(SpriteBatch batch, int width, Rectangle bounds, MatchOptions options,
        Lobby lobby = null, int highlight = -1)
    {
        var (origin, previewScale) = PreviewLayout(width, bounds, options);
        for (int i = 0; i < islands.Length; i++)
        {
            Island island = islands[i];
            Vector2 position = origin + (origins[i] + island.Bounds.Location.ToVector2() * scale) * previewScale;
            batch.Draw(island.Texture, position + new Vector2(0, 3), island.Bounds, IslandSideTint, 0,
                Vector2.Zero, scale * previewScale, SpriteEffects.None, 0);
            batch.Draw(island.Texture, position, island.Bounds, Color.White, 0, Vector2.Zero,
                scale * previewScale, SpriteEffects.None, 0);
        }

        const float badgeScale = 1f;
        const float badgeSize = 18 * badgeScale;
        var badgeOrigin = new Vector2(0.5f);
        for (int i = 0; i < islands.Length; i++)
        {
            Vector2 center = Vector2.Round(origin + IslandSpawnCenter(i) * previewScale);
            Color color = IslandColor(i);
            bool selected = lobby == null ? options.PlayerAt(i) >= 0 && !options.RandomAt(i) :
                !lobby.Watching && (lobby.Available(i) || lobby.Island == i);
            if (lobby != null && (i == highlight || lobby.Island == i))
            {
                batch.Draw(pixel, center, null, i == highlight ? Text : Gold, 0, badgeOrigin, badgeSize + 8, SpriteEffects.None, 0);
                batch.Draw(pixel, center, null, Background, 0, badgeOrigin, badgeSize + 4, SpriteEffects.None, 0);
            }
            batch.Draw(pixel, center, null, color, 0, badgeOrigin, badgeSize, SpriteEffects.None, 0);
            if (!selected)
                batch.Draw(pixel, center, null, Background, 0, badgeOrigin, badgeSize - 2, SpriteEffects.None, 0);

            string label = (i + 1).ToString(CultureInfo.InvariantCulture);
            Vector2 labelPosition = center - smallFont.MeasureString(label) * (badgeScale / 2);
            Color labelColor = selected ? Background : i == 0 ? Color.White : color;
            batch.DrawString(smallFont, label, Vector2.Round(labelPosition), labelColor,
                0, Vector2.Zero, badgeScale, SpriteEffects.None, 0);
        }
    }

    public void UpdateRebelFlashes(TimeSpan elapsed)
    {
        foreach (var owner in settlements)
            owner.UpdateRebelFlashes(elapsed);
    }

    public void UpdateGoldCounters(TimeSpan elapsed)
    {
        for (int island = 0; island < goldCounters.Length; island++)
        {
            ref var counter = ref goldCounters[island];
            var settlement = settlements[island];
            if (counter.PurchaseCount != settlement.PurchaseCount)
            {
                counter.PurchaseCount = settlement.PurchaseCount;
                counter.PurchaseFlashRemaining = GoldPurchaseFlashDuration;
            }
            else if (counter.PurchaseFlashRemaining > TimeSpan.Zero)
                counter.PurchaseFlashRemaining -= elapsed;

            if (counter.BounceRemaining > TimeSpan.Zero)
                counter.BounceRemaining -= elapsed;

            int previousDisplayed = counter.Displayed;
            int balance = settlement.Gold;
            if (balance < counter.Balance)
                counter.Displayed = Math.Max(0, counter.Displayed - (counter.Balance - balance));
            counter.Balance = balance;

            if (counter.Displayed < balance)
            {
                counter.Elapsed += elapsed;
                if (counter.Elapsed >= GoldTickInterval)
                {
                    counter.Displayed++;
                    counter.Elapsed = TimeSpan.FromTicks(counter.Elapsed.Ticks % GoldTickInterval.Ticks);
                }
            }

            if (counter.Displayed == balance)
                counter.Elapsed = TimeSpan.Zero;

            if (counter.Displayed != previousDisplayed)
            {
                counter.BounceRemaining = GoldBounceDuration;
                counter.Shrinking = counter.Displayed < previousDisplayed;
                counter.TiltRight = !counter.TiltRight;
            }
        }
    }

    public void Update(TimeSpan elapsed, int width)
    {
        // Keep the last valid layout when the window is minimized.
        if (width > 0)
            LayoutMatch(width);

        while (elapsed > TimeSpan.Zero && !Finished)
        {
            TimeSpan step = elapsed < remaining ? elapsed : remaining;
            if (step > MaxSimulationStep) step = MaxSimulationStep;
            float seconds = (float)step.TotalSeconds;
            foreach (var owner in settlements)
                owner.AccrueIncome(step, roundLength);
            life.Update(seconds);
            UpdateCropIncome(step);
            UpdateDestructions(seconds);
            if (width > 0)
                foreach (var player in simulationPlayers) player.Steer(seconds);
            UpdateBots(seconds);
            UpdateInteractions(seconds);
            remaining -= step;
            elapsed -= step;
            if (remaining == TimeSpan.Zero)
            {
                bool rebelDamage = false;
                foreach (var owner in settlements)
                    rebelDamage |= owner.EndRound(simulationRandom);
                foreach (var bot in bots) bot?.ReviewRound(settlements);
                if (rebelDamage)
                    playSound?.Invoke(GameSound.RebelDestroy);
                if (round < roundCount)
                {
                    RecordRoundResults(round);
                    round++;
                    remaining = roundLength;
                    playSound?.Invoke(GameSound.RoundEnd);
                }
                else
                    Finish();
            }
        }
        if (elapsed > TimeSpan.Zero)
            UpdateDestructions((float)elapsed.TotalSeconds);
    }

    private bool IsOpenWater(Vector2 center, int radius) => IsOpenWater(center, new Vector2(radius));

    private bool IsOpenWater(Vector2 center, Vector2 halfSize)
    {
        for (int i = 0; i < islands.Length; i++)
            if (MapLife.OverlapsLand(islands[i].LandCells, TileSize, center - origins[i], halfSize))
                return false;
        return true;
    }

    private Island[] GenerateIslands(int islandCount, IslandShapeOptions options, string seed)
    {
        var generated = new Island[islandCount];
        for (int i = 0; i < generated.Length; i++)
        {
            var random = CreateSeededRandom(seed + "/island/" + i);
            var placement = new Vector2(random.NextSingle(), random.NextSingle());
            var terrain = IslandGenerator.Generate(classicMap, random, islandCount, options);
            generated[i] = CreateIsland(terrain, placement);
        }
        return generated;
    }

    private Island CreateIsland(ClassicMap.Terrain terrain, Vector2 placement = default)
    {
        Color[] colors = terrain.Pixels;
        int terrainWidth = terrain.Bounds.Width, terrainHeight = terrain.Bounds.Height;
        // A summed-area table keeps shoreline checks constant-time during route searches.
        var landPixelSums = new int[terrainWidth + 1, terrainHeight + 1];
        int left = terrainWidth, top = terrainHeight, right = 0, bottom = 0;
        for (int y = 0; y < terrainHeight; y++)
        for (int x = 0; x < terrainWidth; x++)
        {
            bool land = colors[y * terrainWidth + x].A != 0;
            landPixelSums[x + 1, y + 1] = landPixelSums[x, y + 1] + landPixelSums[x + 1, y]
                - landPixelSums[x, y] + (land ? 1 : 0);
            if (!land)
                continue;

            left = Math.Min(left, x);
            top = Math.Min(top, y);
            right = Math.Max(right, x + 1);
            bottom = Math.Max(bottom, y + 1);
        }

        var texture = pixel == null ? null : terrain.CreateTexture(pixel.GraphicsDevice);
        var gridTexture = pixel == null ? null : new Texture2D(pixel.GraphicsDevice, terrainWidth, terrainHeight);
        var gridColors = (Color[])colors.Clone();
        var maskColors = new Color[colors.Length];
        int padding = GridSize - 1;
        var buildable = new bool[(terrainWidth + padding) / GridSize, (terrainHeight + padding) / GridSize];
        var landCells = new bool[buildable.GetLength(0), buildable.GetLength(1)];
        int cellArea = GridSize * GridSize;
        Point spawnCell = default;
        int nearest = int.MaxValue;
        for (int cy = 0; cy < buildable.GetLength(1); cy++)
        for (int cx = 0; cx < buildable.GetLength(0); cx++)
        {
            int cellLeft = cx * GridSize, cellTop = cy * GridSize;
            int landPixels = 0;
            for (int dy = 0; dy < Math.Min(GridSize, terrainHeight - cellTop); dy++)
            for (int dx = 0; dx < Math.Min(GridSize, terrainWidth - cellLeft); dx++)
            {
                int index = (cellTop + dy) * terrainWidth + cellLeft + dx;
                if (colors[index].A == 0) continue;
                maskColors[index] = Color.White;
                landPixels++;
                if ((cx + cy) % 2 == 1)
                    gridColors[index] = new Color(204, 187, 133);
            }
            landCells[cx, cy] = landPixels > 0;
            buildable[cx, cy] = landPixels * 2 >= cellArea;
            int offsetX = cx - terrainWidth / (2 * GridSize);
            int offsetY = cy - terrainHeight / (2 * GridSize);
            int distance = offsetX * offsetX + offsetY * offsetY;
            if (landPixels == cellArea && distance < nearest)
            {
                nearest = distance;
                spawnCell = new Point(cx, cy);
            }
        }
        gridTexture?.SetData(gridColors);
        var landMask = pixel == null ? null : new Texture2D(pixel.GraphicsDevice, terrainWidth, terrainHeight);
        landMask?.SetData(maskColors);
        return new Island(texture, gridTexture, landMask, new Rectangle(left, top, right - left, bottom - top),
            placement, buildable, landCells, landPixelSums, spawnCell, new StructureShore(terrain));
    }

    internal static BotStrategy ResolveStrategy(BotStrategy strategy, string seed, int island)
    {
        if (strategy != BotStrategy.Random) return strategy;
        ReadOnlySpan<BotStrategy> styles = [BotStrategy.Balanced, BotStrategy.Passive, BotStrategy.Aggressive];
        return styles[CreateSeededRandom(seed + "/strategy/" + island).Next(styles.Length)];
    }

    private static Random CreateSeededRandom(string seed)
    {
        // A fixed hash keeps the same text seed reproducible across game launches.
        uint hash = 2166136261;
        foreach (char character in seed)
            hash = unchecked((hash ^ character) * 16777619);
        return new Random((int)(hash & int.MaxValue));
    }

    public bool CanBuildAt(int playerIndex, Point cell)
    {
        if ((uint)playerIndex >= islands.Length) return false;
        bool[,] buildable = islands[playerIndex].Buildable;
        if ((uint)cell.X >= buildable.GetLength(0) || (uint)cell.Y >= buildable.GetLength(1)) return false;
        return buildable[cell.X, cell.Y];
    }

    private bool ShowDetails(int island) =>
        players.Length == 1 || Finished ? players[0].Details : observerDetails || islandPlayers[island]?.Details == true;

    private bool ShouldShowIslandDetails(int island) =>
        !Finished && ShowDetails(island) && (observerDetails || islandPlayers[island] != null);

    public void DrawHud(SpriteBatch batch, int width, float renderScale,
        bool roundEndPlaying = false, bool finalMap = false, int devSpeed = 0, string speedHint = "", bool replay = false)
    {
        LayoutMatch(width);
        const string roundLabel = "ROUND", timeLabel = "TIME LEFT";
        const float preferredValueScale = 2.75f;
        float preferredLabelScale = preferredValueScale * smallFont.LineSpacing / hudLabelFont.LineSpacing;
        const int headerGap = 12, centerGap = 8;
        const string mapLabel = "MAP SEED";
        string mapValue = classicIslands ? MatchOptions.ClassicLabel(soloClassicIsland) : mapSeed;
        string devLabel = devSpeed > 0 ? $"DEV {devSpeed}X   {speedHint}" : "";
        if (devSpeed > 0 && smallFont.MeasureString(devLabel).X > width * 0.45f)
            devLabel = $"DEV {devSpeed}X";
        float seedLabelWidth = smallFont.MeasureString(mapLabel).X;
        float seedValueWidth = smallFont.MeasureString(mapValue).X;
        float centerWidth = replay ? 308 : devSpeed > 0
            ? Math.Max(smallFont.MeasureString(devLabel).X, smallFont.MeasureString("FISH   PIRATES   WEATHER").X)
            : Math.Max(seedLabelWidth, seedValueWidth);
        float roomPerSide = (width - centerWidth) / 2 - margin - centerGap - headerGap;

        float roundLabelWidth = hudLabelFont.MeasureString(roundLabel).X;
        float timeLabelWidth = hudLabelFont.MeasureString(timeLabel).X;
        string roundValue = $"{round} OF {roundCount}";
        float roundWidth = Math.Max(smallFont.MeasureString(roundValue).X, smallFont.MeasureString($"{roundCount} OF {roundCount}").X);
        int seconds = (int)Math.Ceiling(remaining.TotalSeconds);
        string time = $"{seconds / 60:00}:{seconds % 60:00}";
        float timeWidth = smallFont.MeasureString(time).X;
        float preferredWidth = Math.Max(roundLabelWidth * preferredLabelScale + roundWidth * preferredValueScale,
            timeLabelWidth * preferredLabelScale + timeWidth * preferredValueScale);
        // Both fonts use the same design with two and three texels per stroke.
        // Fit whole strokes on the render grid, keeping labels and values aligned.
        float headerScale = Math.Min(1f, roomPerSide / preferredWidth);
        float valueScale = MathF.Floor(preferredValueScale * headerScale * 2 * renderScale) / (2 * renderScale);
        float labelScale = valueScale * smallFont.LineSpacing / hudLabelFont.LineSpacing;
        float labelY = MathF.Floor((mapTop - hudLabelFont.LineSpacing * labelScale) / 2);
        float valueY = MathF.Floor((mapTop - smallFont.LineSpacing * valueScale) / 2);

        batch.DrawString(hudLabelFont, roundLabel, new Vector2(margin, labelY),
            SecondaryText, 0, Vector2.Zero, labelScale, SpriteEffects.None, 0);
        float roundX = margin + roundLabelWidth * labelScale + headerGap;
        batch.DrawString(smallFont, roundValue, new Vector2(roundX, valueY),
            Text, 0, Vector2.Zero, valueScale, SpriteEffects.None, 0);

        if (!finalMap)
        {
            float timeX = width - margin - timeWidth * valueScale;
            float timeLabelX = timeX - timeLabelWidth * labelScale - headerGap;
            batch.DrawString(hudLabelFont, timeLabel, new Vector2(timeLabelX, labelY),
                SecondaryText, 0, Vector2.Zero, labelScale, SpriteEffects.None, 0);
            batch.DrawString(smallFont, time, new Vector2(timeX, valueY),
                Text, 0, Vector2.Zero, valueScale, SpriteEffects.None, 0);
        }
        if (devSpeed > 0)
        {
            int y = (mapTop - 2 * smallFont.LineSpacing) / 2;
            float devX = MathF.Round((width - smallFont.MeasureString(devLabel).X) / 2);
            batch.DrawString(smallFont, devLabel, new Vector2(devX, y), Text);
            float x = (width - smallFont.MeasureString("FISH   PIRATES   WEATHER").X) / 2;
            void Legend(string label, Color color)
            {
                batch.DrawString(smallFont, label, new Vector2(MathF.Round(x), y + smallFont.LineSpacing), color);
                x += smallFont.MeasureString(label + "   ").X;
            }
            Legend("FISH", FishPath);
            Legend("PIRATES", PiratePath);
            Legend("WEATHER", WeatherPath);
        }
        else if (!replay)
        {
            float labelX = MathF.Round((width - seedLabelWidth) / 2);
            float valueX = MathF.Round((width - seedValueWidth) / 2);
            int seedY = (mapTop - 2 * smallFont.LineSpacing) / 2;
            batch.DrawString(smallFont, mapLabel, new Vector2(labelX, seedY), SecondaryText);
            batch.DrawString(smallFont, mapValue, new Vector2(valueX, seedY + smallFont.LineSpacing), Text);
        }

        var border = sea;
        border.Inflate(2, 2);
        batch.Draw(pixel, border, new Color(88, 91, 191));
        float openingFlash = OpeningFlash();
        int hoveredPanel = HoveredPlayerPanel(players[0].Pointer);
        for (int i = 0; i < islands.Length; i++)
            DrawPlayerPanel(batch, i, PlayerPanelBounds(i), renderScale, i == hoveredPanel, islandPlayers[i] != null ? openingFlash : 0,
                finalMap, roundEndPlaying, ShowDetails(i));
    }

    public void DrawMap(SpriteBatch batch, TimeSpan now,
        float renderScale, bool showPaths, bool rebelColors, bool isometricIslands)
    {
        if (isometricIslands) raisedAtlas ??= CreateRaisedAtlas(atlas);
        buildWheel.RaisedAtlas = life.RaisedAtlas = isometricIslands ? raisedAtlas : null;
        batch.Draw(pixel, sea, Water);
        if (isometricIslands)
        {
            IslandSurf.DrawGlints(batch, pixel, sea, (float)now.TotalSeconds, glints: 64);
            // Draw below the coast and terrain so reflections stay on the water.
            DrawReflections(batch, renderScale, (float)now.TotalSeconds);
        }
        float openingFlash = OpeningFlash();
        int hoveredPanel = HoveredPlayerPanel(players[0].Pointer);
        for (int i = 0; i < islands.Length; i++)
        {
            float outlineOpacity = islandPlayers[i] != null ? openingFlash : 0;
            if (ShowDetails(i) || (i == hoveredPanel && outlineOpacity <= 0))
                outlineOpacity = 1;
            DrawIsland(batch, i, renderScale, now, outlineOpacity, rebelColors, isometricIslands);
        }

        for (int i = 0; i < islands.Length; i++)
            DrawDock(batch, i, now, ShowDetails(i));
        DrawMapLife(batch, now, renderScale, showPaths);
    }

    public Rectangle MapBounds => sea;

    private static readonly Color FishPath = new(91, 255, 181);
    private static readonly Color PiratePath = new(255, 132, 94);
    private static readonly Color WeatherPath = new(255, 232, 109);

    private void DrawPaths(SpriteBatch batch)
    {
        const float dashFadeDistance = 8f;
        foreach (var actor in life.Actors)
        {
            if (!actor.Spawned) continue;
            Color color = actor.Kind switch
            {
                MapLife.Kind.Fish => FishPath,
                MapLife.Kind.Pirate => PiratePath,
                _ => WeatherPath
            };
            var path = life.Path(actor);
            float distance = 0;
            for (int i = 1; i < path.Count; i++)
            {
                var (point, age) = path[i];
                var previous = path[i - 1];
                Vector2 delta = point - previous.Position;
                float segmentLength = delta.Length();
                distance += segmentLength;
                if (distance < 12) continue;
                distance -= 12;

                // Use travel time so crossing an earlier part of a loop leaves later dashes visible.
                float distanceAhead = (age - actor.Age) * segmentLength / (age - previous.Age);
                float opacity = MathHelper.Clamp(distanceAhead / dashFadeDistance, 0f, 1f);
                if (opacity <= 0f) continue;

                float angle = MathF.Atan2(delta.Y, delta.X);
                batch.Draw(pixel, point, null, Background * (0.8f * opacity), angle, new Vector2(0.5f),
                    new Vector2(9, 3), SpriteEffects.None, 0);
                batch.Draw(pixel, point, null, color * opacity, angle, new Vector2(0.5f),
                    new Vector2(7, 1.5f), SpriteEffects.None, 0);
            }
        }
    }

    private void DrawMapLife(SpriteBatch batch, TimeSpan now, float renderScale, bool showPaths)
    {
        if (showPaths) DrawPaths(batch);
        life.Draw(batch, MapLife.DrawLayer.Fish, renderScale, spriteScale: FishSpriteScale);
        DrawBoats(batch, UnitKind.FishingBoat, renderScale);
        life.Draw(batch, MapLife.DrawLayer.Pirates, renderScale);
        DrawBoats(batch, UnitKind.PatrolBoat, renderScale);
        life.Draw(batch, MapLife.DrawLayer.Weather, renderScale, spriteScale: 0.5f, hurricaneMultiplier: 2.5f);
        DrawBotCursors(batch, renderScale, now);
        DrawFortProtectionOverlay(batch, now);
        DrawRemoteCursors(batch, renderScale);
        DrawBoatSelection(batch, renderScale);
    }

    public void DrawFinishFade(SpriteBatch batch, Rectangle viewport, float opacity) =>
        batch.Draw(pixel, viewport, Color.Black * opacity);

    private void LayoutMatch(int width)
    {
        if (layoutWidth == width) return;
        Rectangle previous = sea;
        Rectangle[] previousDocks = dockAreas;
        Layout(width, keepGeneratedLayout: true);
        LayoutDocks();
        life.Resize(sea, MapLifeSizeScale);
        ResizeBoats(previous, previousDocks);
    }

    // MapLife's sprite sizes and interaction radii were tuned for the classic pair at 1280 x 720.
    private const float ClassicReferenceTileSize = 23.6f;
    private float MapLifeSizeScale => TileSize / ClassicReferenceTileSize;

    private float FitClassicMap(Rectangle bounds) =>
        MathF.Min((float)(sea.Width - 48) / bounds.Width, (float)(sea.Height - 48) / bounds.Height);

    private void Layout(int width, bool keepGeneratedLayout = false)
    {
        if (layoutWidth == width) return;
        layoutWidth = width;
        int islandCount = islands.Length;
        int availableWidth = GameplayWidth;
        int singleRowWidth = (availableWidth - gap * (islandCount - 1)) / islandCount;
        bool stackPanels = islandCount == 4 && singleRowWidth < MinSingleRowPanelWidth;
        int panelColumns = stackPanels ? 2 : islandCount;
        int panelRows = (islandCount + panelColumns - 1) / panelColumns;
        int panelWidth = (availableWidth - gap * (panelColumns - 1)) / panelColumns;
        if (!stackPanels)
            panelWidth = Math.Min(360, panelWidth);
        int panelTop = Height - bottomMargin - panelHeight * panelRows - gap * (panelRows - 1);
        panelLayout = (panelColumns, panelWidth, panelTop);
        sea = new Rectangle(margin, mapTop, availableWidth, panelTop - gap - mapTop);
        sea.Inflate(-2, -2);

        if (islandCount == 1)
        {
            Rectangle bounds = islands[0].Bounds;
            if (soloClassicIsland.HasValue)
                scale = FitClassicMap(bounds) * SoloClassicMapScale;
            else
            {
                Point board = MinimumGeneratedBoardSize(1, 1);
                scale = MathF.Min((float)sea.Width / board.X, (float)sea.Height / board.Y) / GridSize;
            }
            Vector2 center = sea.Location.ToVector2() + sea.Size.ToVector2() / 2;
            origins[0] = center - (bounds.Location.ToVector2() + bounds.Size.ToVector2() / 2) * scale;
            return;
        }

        if (classicIslands)
        {
            Rectangle left = classicMap.Left.Bounds, right = classicMap.Right.Bounds;
            // Snap the lower island down to a full tile for four clear rows at the diagonal.
            left.Y = (left.Y + GridSize - 1) / GridSize * GridSize;
            Rectangle board = Rectangle.Union(left, right);
            board.Inflate(5 * GridSize, 0); // Leave water along both sides for boats.
            scale = FitClassicMap(board);
            Vector2 origin = Vector2.Round(sea.Center.ToVector2() - board.Center.ToVector2() * scale);
            origins[0] = origin + left.Location.ToVector2() * scale;
            origins[1] = origin + right.Location.ToVector2() * scale;
            return;
        }

        // Resize the original board during play so a window resize cannot reroll the map.
        if (!keepGeneratedLayout)
            generatedLayout = PlaceGeneratedIslands();
        var (size, positions) = generatedLayout;
        float tile = MathF.Min((float)sea.Width / size.X, (float)sea.Height / size.Y);
        scale = tile / GridSize;
        Vector2 start = sea.Location.ToVector2() + (sea.Size.ToVector2() - size.ToVector2() * tile) / 2;
        for (int i = 0; i < islands.Length; i++)
            origins[i] = start + positions[i].ToVector2() * tile;
    }

    private Point MinimumGeneratedBoardSize(int across, int down)
    {
        // Reserve space for the largest possible layout so the size slider changes land area.
        Point limit = IslandGenerator.TileLimit(islands.Length);
        const int tilePixels = ClassicMap.TileSize * ClassicMap.PixelSize;
        int Cells(int tiles, int count) => count * ((tiles * tilePixels + GridSize - 1) / GridSize)
            + 2 * GeneratedMapBorder + (count - 1) * MinimumIslandGap;
        return new Point(Cells(limit.X, across), Cells(limit.Y, down));
    }

    private (Point Size, Point[] Positions) PlaceGeneratedIslands()
    {
        const int border = GeneratedMapBorder;
        bool cardinalLayout = islands.Length == 4 && CreateSeededRandom(mapSeed + "/layout-variation").Next(4) == 0;
        Point minimum = MinimumGeneratedBoardSize(cardinalLayout ? 3 : 2, islands.Length <= 2 ? 1 : 2);
        float tile = MathF.Min((float)sea.Width / minimum.X, (float)sea.Height / minimum.Y);
        int columns = (int)MathF.Round(sea.Width / tile), rows = (int)MathF.Round(sea.Height / tile);
        var random = CreateSeededRandom(mapSeed + "/layout");
        var blocked = new bool[columns, rows];
        var positions = new Point[islands.Length];
        var footprints = new Rectangle[islands.Length];
        for (int i = 0; i < islands.Length; i++)
        {
            Rectangle bounds = islands[i].Bounds;
            int left = bounds.Left / GridSize, top = bounds.Top / GridSize;
            footprints[i] = new Rectangle(left, top,
                (bounds.Right - 1) / GridSize + 1 - left, (bounds.Bottom - 1) / GridSize + 1 - top);
        }

        if (cardinalLayout)
        {
            // Reserve a column for the north and south islands between the west and east islands.
            int[] order = [0, 1, 2, 3];
            random.Shuffle(order);
            for (int i = 0; i < order.Length; i++)
            {
                int index = order[i];
                Rectangle bounds = footprints[index];
                int x = i switch
                {
                    0 => border,
                    1 => columns - border - bounds.Width,
                    _ => (columns - bounds.Width) / 2
                };
                int y = i switch
                {
                    2 => border,
                    3 => rows - border - bounds.Height,
                    _ => (rows - bounds.Height) / 2
                };
                positions[index] = new Point(x, y) - bounds.Location;
            }
            return (new Point(columns, rows), positions);
        }

        bool TryPlace(int index, bool firstAttempt)
        {
            Island island = islands[index];
            Rectangle bounds = footprints[index];
            int choicesX = columns - 2 * border - bounds.Width + 1;
            int choicesY = rows - 2 * border - bounds.Height + 1;
            for (int sample = 0; sample < 64; sample++)
            {
                Vector2 location = firstAttempt && sample == 0 ? island.Placement
                    : new Vector2(random.NextSingle(), random.NextSingle());
                Point origin = new Point(border + (int)(location.X * choicesX),
                    border + (int)(location.Y * choicesY)) - bounds.Location;
                if (!TryReserveIsland(island.LandCells, bounds, origin, blocked)) continue;
                positions[index] = origin;
                return true;
            }
            return false;
        }

        // Restart if an early placement leaves no room for a later island.
        for (int attempt = 0; attempt < 32; attempt++)
        {
            Array.Clear(blocked);
            int placed = 0;
            while (placed < islands.Length && TryPlace(placed, attempt == 0)) placed++;
            if (placed == islands.Length) return (new Point(columns, rows), positions);
        }

        // Guaranteed fit for unusually crowded maps, including maximum-size islands.
        int[] corners = islands.Length <= 2 ? [0, 3] : [0, 1, 2, 3];
        random.Shuffle(corners);
        for (int i = 0; i < islands.Length; i++)
        {
            Rectangle bounds = footprints[i];
            positions[i] = new Point(corners[i] % 2 == 0 ? border : columns - border - bounds.Width,
                corners[i] < 2 ? border : rows - border - bounds.Height) - bounds.Location;
        }
        return (new Point(columns, rows), positions);
    }

    private static bool TryReserveIsland(bool[,] land, Rectangle bounds, Point origin, bool[,] blocked)
    {
        // Reserve water around land cells, including diagonals, so bays can still nest.
        for (int y = bounds.Top; y < bounds.Bottom; y++)
        for (int x = bounds.Left; x < bounds.Right; x++)
            if (land[x, y] && blocked[origin.X + x, origin.Y + y]) return false;

        for (int y = bounds.Top; y < bounds.Bottom; y++)
        for (int x = bounds.Left; x < bounds.Right; x++)
        {
            if (!land[x, y]) continue;
            int cx = origin.X + x, cy = origin.Y + y;
            int right = Math.Min(cx + MinimumIslandGap, blocked.GetLength(0) - 1);
            int bottom = Math.Min(cy + MinimumIslandGap, blocked.GetLength(1) - 1);
            for (int row = Math.Max(0, cy - MinimumIslandGap); row <= bottom; row++)
            for (int col = Math.Max(0, cx - MinimumIslandGap); col <= right; col++)
                blocked[col, row] = true;
        }
        return true;
    }

    private Vector2 IslandSpawnCenter(int index) =>
        IslandCellCenter(index, islands[index].SpawnCell);

    private Vector2 IslandCellCenter(int index, Point cell) =>
        origins[index] + (cell.ToVector2() + new Vector2(0.5f)) * TileSize;

    private void DrawIsland(SpriteBatch batch, int index, float renderScale, TimeSpan now, float outlineOpacity,
        bool rebelColors, bool isometricIslands)
    {
        Island island = islands[index];
        Vector2 position = origins[index];
        var player = islandPlayers[index];
        bool selectingBuildCells = !Finished && player?.IsSelectingBuildCells == true;
        bool showGrid = selectingBuildCells || ShouldShowIslandDetails(index);
        Settlement owner = settlements[index];

        // Draw beneath the terrain so only water changes and the build grid stays intact.
        var sand = island.Shore.SandFor(owner.Buildings.Keys);
        if (isometricIslands)
            island.Shore.DrawRaisedCoast(batch, position, scale, now);
        foreach (Rectangle area in sand)
            batch.Draw(pixel, position + area.Location.ToVector2() * scale, null, Land, 0, Vector2.Zero,
                area.Size.ToVector2() * scale, SpriteEffects.None, 0);

        Texture2D terrain = showGrid ? island.GridTexture : island.Texture;
        batch.Draw(terrain, position, null, Color.White, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
        foreach (var (cell, tint, remaining) in owner.RebelFlashes)
        {
            float age = (float)(Settlement.RebelFlashDuration - remaining).TotalSeconds;
            float fade = MathF.Min(1, (float)remaining.TotalSeconds * 5);
            float pulse = FlashPulse(age) * fade;
            Color flashColor = rebelColors ? tint : Color.Black;
            DrawCellTint(batch, island, position, cell, flashColor * (0.5f * pulse));
        }
        foreach (var (cell, kind, breakup, sponsor) in owner.DestroyedStructures)
            buildWheel.DrawDestruction(batch, kind, IslandCellCenter(index, cell), TileSize, breakup,
                rebelColor: isometricIslands && rebelColors ? sponsor : null);

        if (outlineOpacity > 0)
        {
            Color outline = Color.Lerp(IslandColor(index), Color.Black, 0.25f);
            island.Shore.DrawOutline(batch, position, scale, outline * outlineOpacity);
        }
        foreach (var (cell, structure) in owner.Buildings)
            buildWheel.DrawUnit(batch, structure.Kind, IslandCellCenter(index, cell), TileSize, renderScale,
                rebelColor: rebelColors ? structure.RebelSponsorColor : null);

        if (Finished || owner.Inactive) return;
        foreach (var rival in players)
        {
            if (rival == player || rival.Island < 0) continue;
            var wheel = rival.Wheel;
            Point? rebelCell = wheel.IsOpen && wheel.RebelIsland == index ? wheel.Target : HoveredBuildCell(index, rival.Pointer);
            if (rebelCell is Point target && !owner.RebelFlashes.Any(flash => flash.Cell == target))
                DrawCellHighlight(batch, island, position, target, now, RebelHighlight);
        }
        if (player == null) return;

        if (selectingBuildCells)
        {
            UnitKind? preview = player.BuildPreview(now);
            foreach (var (cell, affordable) in player.BuildCellPreview(preview))
            {
                DrawCellHighlight(batch, island, position, cell, now, affordable ? Color.White : Color.Red, affordable ? 1f : 0.75f);
                if (affordable && preview is UnitKind kind && !Settlement.IsBoat(kind))
                    buildWheel.DrawUnit(batch, kind, IslandCellCenter(index, cell), TileSize, renderScale, preview: true);
            }
        }
        else if (HoveredBuildCell(index, player.Pointer) is Point cell)
            DrawCellHighlight(batch, island, position, cell, now, Color.White);
    }

    private static float FlashPulse(float seconds) => 0.6f + 0.4f * MathF.Cos(seconds * MathF.Tau * 2);

    private float OpeningFlash()
    {
        const float flashSeconds = 3.5f;
        float elapsed = (float)(roundLength - remaining).TotalSeconds;
        return !Finished && round == 1 && elapsed < flashSeconds
            ? FlashPulse(elapsed) * MathF.Min(1, (flashSeconds - elapsed) * 5)
            : 0;
    }

    private void DrawDock(SpriteBatch batch, int island, TimeSpan now, bool controlHeld)
    {
        var player = islandPlayers[island];
        if (Finished || (!controlHeld && player == null) ||
            dockFootprints[island] is not Rectangle footprint) return;

        float visibility = 1;
        if (!controlHeld)
            visibility = player.IsSelectingBuildCells ? FlashPulse((float)(now - player.DockFlashStarted).TotalSeconds) : OpeningFlash();
        if (visibility <= 0) return;

        Rectangle bounds = dockAreas[island];
        Color color = IslandColor(island);
        batch.Draw(pixel, bounds, color * (visibility * 0.48f));
        Color lines = color * (visibility * 0.44f);
        for (int x = footprint.Left + GridSize; x < footprint.Right; x += GridSize)
            batch.Draw(pixel, new Rectangle(DockPoint(island, x, footprint.Top).X, bounds.Top, 1, bounds.Height), lines);
        for (int y = footprint.Top + GridSize; y < footprint.Bottom; y += GridSize)
            batch.Draw(pixel, new Rectangle(bounds.Left, DockPoint(island, footprint.Left, y).Y, bounds.Width, 1), lines);
    }

    private Point DockPoint(int island, int x, int y) =>
        Vector2.Round(origins[island] + new Vector2(x, y) * scale).ToPoint();

    private Rectangle DockBounds(int island, Rectangle footprint)
    {
        Point start = DockPoint(island, footprint.Left, footprint.Top);
        Point end = DockPoint(island, footprint.Right, footprint.Bottom);
        return new Rectangle(start, end - start);
    }

    private Point? HoveredBuildCell(int island, Vector2? pointer) =>
        !Finished && pointer is Vector2 cursor && sea.Contains(cursor) &&
        TryGetIslandCell(island, cursor, out Point cell) ? cell : null;

    private void DrawFortProtectionOverlay(SpriteBatch batch, TimeSpan now)
    {
        bool showAllForts = Array.Exists(players, viewer => viewer.Details);
        if (Finished && !showAllForts) return;

        for (int island = 0; island < islands.Length; island++)
        {
            var buildings = settlements[island].Buildings;
            var player = islandPlayers[island];
            bool selecting = !Finished && player?.IsSelectingBuildCells == true;
            var forts = buildings.Where(pair => pair.Value.Kind == UnitKind.Fort).Select(pair => pair.Key);
            if (selecting || showAllForts)
            {
                if (selecting && player.BuildPreview(now) == UnitKind.Fort)
                    forts = forts.Concat(player.BuildCellPreview(UnitKind.Fort).TakeWhile(cell => cell.Affordable).Select(cell => cell.Cell));
                DrawFortProtection(batch, island, forts, null);
                continue;
            }

            Point? drawn = null;
            foreach (var viewer in players)
            {
                if (HoveredBuildCell(island, viewer.Pointer) is not Point fort || drawn == fort ||
                    buildings.GetValueOrDefault(fort)?.Kind != UnitKind.Fort) continue;
                DrawFortProtection(batch, island, forts, fort);
                drawn = fort;
            }
        }
    }

    private void DrawFortProtection(SpriteBatch batch, int index, IEnumerable<Point> forts, Point? hoveredFort)
    {
        float cellSize = TileSize;
        Color color = IslandColor(index);
        foreach (var (start, end) in FortProtectionEdges(forts, hoveredFort, settlements[index].FortProtectionRadius))
        {
            Point first = Vector2.Round(origins[index] + start.ToVector2() * cellSize).ToPoint();
            Point last = Vector2.Round(origins[index] + end.ToVector2() * cellSize).ToPoint();
            batch.Draw(pixel, new Rectangle(first.X - 1, first.Y - 1, last.X - first.X + 2, last.Y - first.Y + 2),
                color);
        }
    }

    private static IEnumerable<(Point Start, Point End)> FortProtectionEdges(IEnumerable<Point> forts, Point? hoveredFort, int radius)
    {
        var covered = new HashSet<Point>();
        foreach (Point fort in forts)
            for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
                covered.Add(fort + new Point(x, y));

        if (hoveredFort is Point seed && covered.Remove(seed))
        {
            // When hovering a placed fort, outline the connected area around it.
            var connected = new HashSet<Point> { seed };
            var pending = new Queue<Point>();
            pending.Enqueue(seed);
            while (pending.TryDequeue(out Point cell))
                foreach (Point direction in CardinalDirections)
                {
                    Point neighbor = cell + direction;
                    if (!covered.Remove(neighbor)) continue;
                    connected.Add(neighbor);
                    pending.Enqueue(neighbor);
                }
            covered = connected;
        }

        // An edge belongs to the outline only when its neighbor is unprotected.
        Point right = new(1, 0), down = new(0, 1);
        foreach (Point cell in covered)
        {
            if (!covered.Contains(cell - down)) yield return (cell, cell + right);
            if (!covered.Contains(cell + down)) yield return (cell + down, cell + down + right);
            if (!covered.Contains(cell - right)) yield return (cell, cell + down);
            if (!covered.Contains(cell + right)) yield return (cell + right, cell + right + down);
        }
    }

    private void DrawCellHighlight(SpriteBatch batch, Island island, Vector2 origin, Point cell, TimeSpan now, Color tint,
        float strength = 1f)
    {
        Color glow = tint * (strength * (0.21f + 0.09f * (float)Math.Sin(now.TotalSeconds * 4)));
        DrawCellTint(batch, island, origin, cell, glow);
    }

    private void DrawCellTint(SpriteBatch batch, Island island, Vector2 origin, Point cell, Color tint)
    {
        int left = cell.X * GridSize;
        int top = cell.Y * GridSize;
        int width = Math.Min(GridSize, island.LandMask.Width - left);
        int height = Math.Min(GridSize, island.LandMask.Height - top);

        // The terrain mask covers the original land. Added sand can extend past its edges.
        batch.Draw(island.LandMask, origin + new Vector2(left, top) * scale, new Rectangle(left, top, width, height),
            tint, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
        foreach (Rectangle area in island.Shore.SandInCell(cell))
            batch.Draw(pixel, origin + area.Location.ToVector2() * scale, null, tint, 0, Vector2.Zero,
                area.Size.ToVector2() * scale, SpriteEffects.None, 0);
    }

    private Point GridCellAt(int index, Vector2 position) =>
        Vector2.Floor((position - origins[index]) / TileSize).ToPoint();

    private bool TryGetIslandCell(int index, Vector2 pointer, out Point cell)
    {
        cell = GridCellAt(index, pointer);
        return CanBuildAt(index, cell);
    }

    private int PlayerPanelAt(Vector2 pointer)
    {
        for (int i = 0; i < islands.Length; i++)
            if (PlayerPanelBounds(i).Contains(pointer)) return i;
        return -1;
    }

    private int HoveredPlayerPanel(Vector2? pointer)
    {
        if (pointer is not Vector2 cursor) return -1;
        int panel = PlayerPanelAt(cursor);
        if (panel == ignoredStartPanel) return -1;
        ignoredStartPanel = -1;
        return panel;
    }

    private Rectangle PlayerPanelBounds(int index)
    {
        var (columns, width, top) = panelLayout;
        int column = index % columns;
        int left = columns == 1 ? (layoutWidth - width) / 2
            : margin + column * (GameplayWidth - width) / (columns - 1);
        return new Rectangle(left, top + index / columns * (panelHeight + gap), width, panelHeight);
    }

    private void DrawPlayerPanel(SpriteBatch batch, int index, Rectangle bounds, float renderScale, bool hovered, float flash,
        bool finalMap, bool roundEndPlaying, bool controlHeld)
    {
        var (accent, fill) = IslandColors[index];
        if (flash > 0)
            fill = Color.Lerp(fill, accent, flash * 0.4f);
        if (hovered)
            fill = Color.Lerp(fill, Color.White, 0.07f);
        var settlement = settlements[index];
        const int statGap = 6;
        int inset = Math.Min(16, bounds.Width / 15);
        int x = bounds.X + inset;
        int y = bounds.Y;
        int contentWidth = bounds.Width - 2 * inset;
        int statWidth = (contentWidth - 2 * statGap) / 3;
        int column = statWidth + statGap;
        batch.Draw(pixel, bounds, fill);
        batch.Draw(pixel, new Rectangle(bounds.X, y, bounds.Width, 3), accent);
        if (settlement.Inactive)
        {
            DrawPanelText(batch, largeFont, "CLOSED", new Vector2(x, y + 6), contentWidth, SecondaryText);
            return;
        }
        int nameWidth = contentWidth;
        if (bots[index] is BotGovernor bot)
        {
            float strategyWidth = smallFont.MeasureString(bot.StrategyLabel).X;
            string seedLabel = simulationIslands[index] == null ? bot.Seed : "BOT " + bot.Seed;
            float seedWidth = smallFont.MeasureString(seedLabel).X;
            int right = x + contentWidth;
            int strategyY = y + 14 - smallFont.LineSpacing / 2;
            Color labelColor = Color.Lerp(Color.Black, accent, 0.55f);
            batch.DrawString(smallFont, bot.StrategyLabel, new Vector2(right - strategyWidth, strategyY), labelColor);
            batch.DrawString(smallFont, seedLabel, new Vector2(right - seedWidth, strategyY + smallFont.LineSpacing), labelColor);
            nameWidth -= (int)MathF.Ceiling(Math.Max(strategyWidth, seedWidth)) + 8;
        }
        DrawPanelText(batch, largeFont, settlement.Name, new Vector2(x, y + 6), nameWidth, accent);
        // A one-unit divider can fall entirely between pixels below 720p.
        batch.Draw(pixel, new Vector2(x, y + 40), null, Color.Lerp(fill, accent, 0.22f),
            0, Vector2.Zero, new Vector2(contentWidth, Math.Max(1, 1 / renderScale)), SpriteEffects.None, 0);
        var counter = goldCounters[index];
        // Keep at least one output pixel per texel where the panel permits.
        float digitScale = Math.Clamp(1 / renderScale, 0.75f, 1f);
        float purchaseFlash = finalMap ? 0 : (float)(counter.PurchaseFlashRemaining / GoldPurchaseFlashDuration);
        if (controlHeld && purchaseFlash <= 0 && settlement.LastRound is { } lastRound)
            DrawStat(batch, x, y, statWidth, digitScale, "GOLD", Gold, lastRound.Gold, signed: true);
        else
        {
            float bounce = finalMap ? 0 : Math.Max(0, (float)(counter.BounceRemaining / GoldBounceDuration));
            bounce *= bounce;
            float valueScale = MathHelper.Lerp(1f, counter.Shrinking ? 0.80f : 1.20f, bounce);
            float valueRotation = MathHelper.ToRadians(3f) * (counter.TiltRight ? bounce : -bounce);
            Color valueColor = Color.Lerp(Gold, GoldGainTint, counter.Shrinking ? 0 : bounce);
            valueColor = Color.Lerp(valueColor, Color.White, Math.Max(0, purchaseFlash));
            DrawStat(batch, x, y, statWidth, digitScale, "GOLD", valueColor,
                finalMap ? settlement.Gold : counter.Displayed, valueScale: valueScale, valueRotation: valueRotation);
        }

        if ((roundEndPlaying || controlHeld) && settlement.LastRound is { } changes)
        {
            Color censusColor = changes.Census < 0 ? new Color(255, 154, 154) : Color.White;
            DrawStat(batch, x + column, y, statWidth, digitScale, "SCORE", Color.White, changes.Score, signed: true);
            DrawStat(batch, x + column * 2, y, statWidth, digitScale, "CENSUS", censusColor, changes.Census, signed: true);
        }
        else
        {
            DrawStat(batch, x + column, y, statWidth, digitScale, "SCORE", Text, settlement.Score);
            DrawStat(batch, x + column * 2, y, statWidth, digitScale, "CENSUS", Text, settlement.Population);
        }
    }

    private void DrawStat(SpriteBatch batch, int x, int y, int width, float digitScale, string label, Color valueColor, float value,
        bool signed = false, float valueScale = 1f, float valueRotation = 0f)
    {
        DrawPanelText(batch, smallFont, label, new Vector2(x, y + 46), width, SecondaryText);
        value = MathF.Ceiling(value);
        if (signed && value != 0)
        {
            // Draw both signs at the same size. The large HUD font has no plus glyph.
            const int signWidth = 8, signThickness = 2, signGap = 3, signCenterY = 74;
            batch.Draw(pixel, new Rectangle(x, y + signCenterY - signThickness / 2, signWidth, signThickness), valueColor);
            if (value > 0)
                batch.Draw(pixel, new Rectangle(x + (signWidth - signThickness) / 2,
                    y + signCenterY - signWidth / 2, signThickness, signWidth), valueColor);
            x += signWidth + signGap;
            width -= signWidth + signGap;
            value = MathF.Abs(value);
        }
        string number = value.ToString("0", CultureInfo.InvariantCulture);
        DrawPanelText(batch, largeFont, number, new Vector2(x, y + 59), width, valueColor, maxScale: digitScale,
            scaleMultiplier: valueScale, rotation: valueRotation);
    }

    private static void DrawPanelText(SpriteBatch batch, SpriteFont font, string text, Vector2 position, int width,
        Color color, float maxScale = 1f, float scaleMultiplier = 1f, float rotation = 0f)
    {
        Vector2 size = font.MeasureString(text);
        float textScale = Math.Min(maxScale, width / size.X);
        position.Y += MathF.Round(font.LineSpacing * (1 - textScale) / 2);
        if (scaleMultiplier == 1f && rotation == 0f)
        {
            batch.DrawString(font, text, position, color, 0, Vector2.Zero, textScale, SpriteEffects.None, 0);
            return;
        }

        Vector2 center = size / 2;
        float rotatedWidth = size.X * MathF.Cos(rotation) + size.Y * MathF.Abs(MathF.Sin(rotation));
        float animatedScale = Math.Min(textScale * scaleMultiplier, width / rotatedWidth);
        batch.DrawString(font, text, position + center * textScale, color, rotation, center, animatedScale,
            SpriteEffects.None, 0);
    }

    public void Dispose()
    {
        foreach (Island island in islands)
            island.Dispose();

        buildWheel?.Dispose();
        foreach (var wheel in extraWheels) wheel?.Dispose();
        raisedAtlas?.Dispose();
        pixel?.Dispose();
    }
}

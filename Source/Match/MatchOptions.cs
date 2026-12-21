using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Utopic;

internal enum BotStrategy { Balanced, Passive, Aggressive, Random, Off }
internal enum LocalRole { Player, Bot, Observer, Off }
internal enum BotPace { Relaxed, Standard, Quick }
internal enum PatrolBoatBehavior { Original, Modern }

[Flags]
internal enum MatchRule
{
    None = 0, BountifulSeas = 1, FertileSoil = 2, PirateBounties = 4, PeacefulPeople = 8,
    FortifiedCoasts = 16, TradeTruce = 32, SalvageRights = 64, HurricaneSeason = 128,
    CivilUnrest = 256, SelfSufficient = 512, PatrolCombat = 1024, Privateers = 2048
}

internal sealed class MatchOptions
{
    private readonly record struct Option(string Label, int Default, int Minimum, int Maximum, int Step);

    private static readonly int BotStrategyCount = Enum.GetValues<BotStrategy>().Length;
    public const int PlayerIslandIndex = 0;
    public const int SecondPlayerIslandIndex = 1;
    public const int IslandCountIndex = 2;
    public const int RoundCountIndex = 7, RoundLengthIndex = 8;
    public bool Multiplayer { get; }
    public bool NetworkSetup { get; }
    public MatchOptions(bool multiplayer = false, bool networkSetup = false)
    {
        NetworkSetup = networkSetup;
        Multiplayer = multiplayer || networkSetup;
        if (networkSetup) roles[1] = LocalRole.Player;
    }
    // Nonnegative device values identify physical gamepad slots.
    public const int AnyInput = -3, Off = -2, Keyboard = -1;
    private readonly LocalRole[] roles = [LocalRole.Player, LocalRole.Bot, LocalRole.Off, LocalRole.Off];
    private readonly int[] devices = [Keyboard, Keyboard, Keyboard, Keyboard];
    private readonly int[] localIslands = [0, 1, -1, -1];
    // Keep the underlying slots unique so bot settings and controller profiles stay with their rows.
    private readonly bool[] randomIslands = new bool[GameBindings.PlayerCount];
    public const int RandomIsland = -2;
    private readonly string[] names = ["", "", "", ""];

    private int CountRole(LocalRole role)
    {
        int count = 0;
        foreach (var current in roles)
            if (current == role) count++;
        return count;
    }

    public int PlayerCount => Multiplayer ? CountRole(LocalRole.Player) : 1;
    public int ObserverCount => CountRole(LocalRole.Observer);
    public int InputCount => PlayerCount + ObserverCount;
    public bool ActivePlayer(int player) => Multiplayer ? roles[player] == LocalRole.Player : player == 0;
    public bool UsesControls(int player) => ActivePlayer(player) || roles[player] == LocalRole.Observer;
    private static bool Governs(LocalRole role) => role is LocalRole.Player or LocalRole.Bot;
    public LocalRole Role(int player) => roles[player];
    // Keep the chosen device for when another human joins.
    public int Device(int player) => !UsesControls(player) ? Off :
        Multiplayer && (NetworkSetup || InputCount == 1) ? AnyInput : devices[player];
    public static string DeviceLabel(int device) => device switch
    {
        AnyInput => "ANY INPUT", Off => "OFF", Keyboard => "KEYBOARD", int slot => $"GAMEPAD {slot + 1}"
    };

    public bool DeviceAvailable(int player, int device)
    {
        if (device < 0) return device == Keyboard && player < 2;
        for (int i = 0; i < devices.Length; i++)
            if (i != player && UsesControls(i) && devices[i] == device) return false;
        return true;
    }

    public void SetDevice(int player, int device)
    {
        if (UsesControls(player) && InputCount > 1 && DeviceAvailable(player, device)) devices[player] = device;
    }

    public bool CanChangeRole(int player) => Multiplayer && (NetworkSetup || player < IslandCount);
    public bool HasRemoteSeat => InputCount > (UsesControls(0) ? 1 : 0);
    public bool ObserverOnly(int player) => NetworkSetup && player != 0 && !Governs(roles[player]) &&
        PlayerCount + BotCount >= IslandCount;

    public void CycleRole(int player, int direction)
    {
        if (!CanChangeRole(player)) return;
        LocalRole[] cycle = !NetworkSetup ? [LocalRole.Player, LocalRole.Bot, LocalRole.Off] :
            player == 0 ? [LocalRole.Player, LocalRole.Bot, LocalRole.Observer] :
            ObserverOnly(player) ? [LocalRole.Observer, LocalRole.Off] :
            [LocalRole.Player, LocalRole.Bot, LocalRole.Observer, LocalRole.Off];
        int index = Array.IndexOf(cycle, roles[player]);
        var next = cycle[(index + direction + cycle.Length) % cycle.Length];
        // The host always has the option to take an island back from the last occupied row.
        if (player == 0 && roles[0] == LocalRole.Observer && Governs(next) && PlayerCount + BotCount == IslandCount)
            ReleaseLastIsland();
        SetRole(player, next);
    }

    private void ReleaseLastIsland()
    {
        int last = Array.FindLastIndex(roles, Governs);
        SetRole(last, NetworkSetup && roles[last] == LocalRole.Player ? LocalRole.Observer : LocalRole.Off);
    }

    private int FreeIsland()
    {
        for (int i = 0; i < IslandCount; i++)
            if (Array.IndexOf(localIslands, i) < 0) return i;
        throw new InvalidOperationException("No free island");
    }

    private void SetRole(int player, LocalRole role)
    {
        if (!Governs(role))
        {
            localIslands[player] = -1;
            randomIslands[player] = false;
        }
        else if (!Governs(roles[player])) localIslands[player] = FreeIsland();
        roles[player] = role;
        if (UsesControls(player) && !DeviceAvailable(player, devices[player]))
        {
            int device = Keyboard;
            while (!DeviceAvailable(player, device)) device++;
            devices[player] = device;
        }
    }

    private void ResizeIslands(int count)
    {
        values[IslandCountIndex] = count;
        if (NetworkSetup)
        {
            while (PlayerCount + BotCount > count) ReleaseLastIsland();
        }
        else
        {
            for (int p = count; p < roles.Length; p++) SetRole(p, LocalRole.Off);
        }
        for (int p = 0; p < roles.Length; p++)
            if (localIslands[p] >= count) localIslands[p] = FreeIsland();
    }

    public void CycleIsland(int player, int direction)
    {
        if (!Multiplayer || !Governs(roles[player])) return;
        int current = randomIslands[player] ? IslandCount : localIslands[player];
        int next = (current + IslandCount + 1 + direction) % (IslandCount + 1);
        randomIslands[player] = next == IslandCount;
        if (randomIslands[player]) return;
        int other = Array.IndexOf(localIslands, next);
        if (other >= 0) localIslands[other] = localIslands[player];
        localIslands[player] = next;
    }

    public bool RandomAt(int island)
    {
        int slot = Array.IndexOf(localIslands, island);
        return slot >= 0 && randomIslands[slot];
    }

    public string IslandLabel(int player) => randomIslands[player] ? "?" : (IslandForPlayer(player) + 1).ToString();

    public const int MaxPlayerNameLength = 15;
    public const string DefaultPlayerName = "PLAYER";

    private static readonly Option[] Options =
    [
        new("PLAYER ISLAND", 1, 0, 4, 1),
        new("PLAYER 2 ISLAND", 2, 1, 4, 1),
        new("ISLANDS", 2, 1, 4, 1),
        new("FISH", 2, 0, 10, 1),
        new("PIRATES", 2, 0, 10, 1),
        new("WEATHER", 2, 0, 10, 1),
        new("STARTING GOLD", 100, 0, 1000, 10),
        new("TERM OF OFFICE", 20, 1, 120, 1),
        new("TURN LENGTH", 60, 15, 600, 15)
    ];

    public sealed class Mutator(MatchRule rule, string label, string description, bool enabled = false)
    {
        public MatchRule Rule { get; } = rule;
        public string Label { get; } = label;
        public string Description { get; } = description;
        public bool Enabled { get; set; } = enabled;
    }

    public const int HelpfulCount = 7;
    public Mutator[] Mutators { get; } =
    [
        new(MatchRule.BountifulSeas, "BOUNTIFUL SEAS", "Fish catches earn double gold"),
        new(MatchRule.FertileSoil, "FERTILE SOIL", "Crops last twice as long"),
        new(MatchRule.PirateBounties, "PRIVATEERS", "Earn 10 gold per pirate sunk"),
        new(MatchRule.PeacefulPeople, "CIVILIZED SOCIETY", "Only rivals can send rebels"),
        new(MatchRule.FortifiedCoasts, "FORTIFICATIONS", "Forts protect a 5 x 5 area"),
        new(MatchRule.TradeTruce, "CEASE FIRE", "PT boats spare rival fishing boats"),
        new(MatchRule.SalvageRights, "SALVAGE RIGHTS", "Recover half the cost of sunk boats"),
        new(MatchRule.PatrolCombat, "WAR", "Colliding rival PT boats can sink", enabled: true),
        new(MatchRule.Privateers, "DANGEROUS WATERS", "Pirates have a chance to sink PT boats"),
        new(MatchRule.CivilUnrest, "GUERILLA WARFARE", "Rebels hit scores twice as often"),
        new(MatchRule.SelfSufficient, "SELF SUFFICIENT", "No 10 gold stipend each round"),
        new(MatchRule.HurricaneSeason, "HURRICANE SEASON", "Hurricanes appear much more often")
    ];

    public MatchRule Rules
    {
        get
        {
            MatchRule rules = MatchRule.None;
            foreach (var mutator in Mutators)
                if (mutator.Enabled) rules |= mutator.Rule;
            return rules;
        }
    }

    private readonly int[] values = Array.ConvertAll(Options, option => option.Default);
    private readonly BotStrategy[] strategies = new BotStrategy[Options[IslandCountIndex].Maximum];
    public BotPace DecisionPace { get; private set; } = BotPace.Standard;
    // Local personalities belong to rows, even when two islands are swapped.
    private int StrategyIndex(int island) => Multiplayer ? Array.IndexOf(localIslands, island) : island;
    public BotStrategy Strategy(int island)
    {
        int index = StrategyIndex(island);
        return index < 0 ? BotStrategy.Off : strategies[index];
    }
    public void SetPersonality(int player, BotStrategy strategy)
    {
        if (roles[player] == LocalRole.Bot && strategy != BotStrategy.Off) strategies[player] = strategy;
    }
    public int BotCount => Multiplayer ? CountRole(LocalRole.Bot) :
        Observing ? IslandCount : IslandCount - 1;
    public int BotIsland(int row)
    {
        for (int i = 0; i < IslandCount; i++)
            if (PlayerAt(i) < 0 && (!Multiplayer || StrategyIndex(i) >= 0) && row-- == 0) return i;
        throw new ArgumentOutOfRangeException(nameof(row));
    }

    public void CycleStrategy(int island, int direction)
    {
        int index = StrategyIndex(island);
        int count = Multiplayer ? BotStrategyCount - 1 : BotStrategyCount;
        strategies[index] = (BotStrategy)(((int)strategies[index] + direction % count + count) % count);
    }
    public void CyclePace(int direction) =>
        DecisionPace = (BotPace)(((int)DecisionPace + 3 + direction) % 3);
    public IslandShapeOptions IslandShape { get; } = new();
    private string generatedSeed = NewSeed();
    private string seed = "";
    private bool hasManualSeed;
    public string Seed
    {
        get => seed;
        set
        {
            seed = value;
            hasManualSeed = value.Length != 0;
        }
    }
    public string MapSeed => Seed.Length == 0 ? generatedSeed : Seed;
    public string VisibleMapSeed => UsesClassicIslands && !hasManualSeed ? "" : MapSeed;
    public void BeginMapSeedEdit() => seed = VisibleMapSeed;
    private readonly string[] botSeeds = new string[Options[IslandCountIndex].Maximum];
    public string BotSeed(int island) => botSeeds[StrategyIndex(island)] ?? "";
    public void SetBotSeed(int island, string value) => botSeeds[StrategyIndex(island)] = value;
    public string ResolveBotSeed(int island)
    {
        if (!int.TryParse(BotSeed(island), NumberStyles.None, CultureInfo.InvariantCulture, out int seed) || seed > 999)
            seed = Random.Shared.Next(1000);
        return seed.ToString(CultureInfo.InvariantCulture);
    }

    public ReplaySetup CaptureSetup(int width)
    {
        var seats = new ReplaySeat[IslandCount];
        for (int i = 0; i < seats.Length; i++)
        {
            int player = PlayerAt(i);
            seats[i] = player >= 0 ? new(player, BotStrategy.Off, "") :
                Multiplayer && StrategyIndex(i) < 0 ? ReplaySeat.Empty : new(-1, Strategy(i), ResolveBotSeed(i));
        }
        // Network choices remain editable in the lobby until the host starts the match.
        if (!NetworkSetup && Array.Exists(randomIslands, random => random))
        {
            var choices = new int[seats.Length];
            for (int i = 0; i < choices.Length; i++) choices[i] = RandomAt(i) ? RandomIsland : i;
            ResolveRandomIslands(seats, choices, Random.Shared);
            var assigned = new ReplaySeat[seats.Length];
            for (int i = 0; i < seats.Length; i++) assigned[choices[i]] = seats[i];
            seats = assigned;
        }
        var shape = new float[IslandShapeOptions.Count];
        for (int i = 0; i < shape.Length; i++) shape[i] = IslandShape.Position(i);
        return new ReplaySetup(Math.Max(width, MatchScreen.MinimumWidth), MapSeed, UsesClassicIslands,
            SoloClassicIsland ?? 0, shape, (int[])values.Clone(), Rules, DecisionPace, seats);
    }

    // Draw without replacement from all islands except those explicitly chosen by humans.
    // Preserve a numbered bot's island unless a random choice displaces it.
    public static void ResolveRandomIslands(ReplaySeat[] seats, int[] choices, Random random)
    {
        var pool = new List<int>(seats.Length);
        var movableSlots = new List<int>();
        for (int island = 0; island < seats.Length; island++)
        {
            int slot = Array.IndexOf(choices, island);
            if (slot >= 0 && seats[slot].Player < 0) movableSlots.Add(slot);
            if (slot < 0 || seats[slot].Player < 0) pool.Add(island);
        }
        for (int i = 0; i < seats.Length; i++)
        {
            if (choices[i] != RandomIsland) continue;
            int pick = random.Next(pool.Count);
            choices[i] = pool[pick];
            pool.RemoveAt(pick);
        }
        foreach (int slot in movableSlots)
            if (!pool.Remove(choices[slot])) choices[slot] = -1;
        foreach (int slot in movableSlots)
        {
            if (choices[slot] >= 0) continue;
            choices[slot] = pool[^1];
            pool.RemoveAt(pool.Count - 1);
        }
    }

    // Rebuild the recorded board without changing the next local match or requiring its controllers.
    public static MatchOptions FromReplay(ReplaySetup setup)
    {
        var result = new MatchOptions(multiplayer: true)
        {
            Seed = setup.Seed, generatedIslands = !setup.Classic, soloIsland = setup.Solo, DecisionPace = setup.Pace
        };
        if (setup.Values?.Length != Count || setup.Shape?.Length != IslandShapeOptions.Count ||
            setup.Seats?.Length != setup.Values[IslandCountIndex] || setup.Solo is < 0 or > 1 ||
            setup.Width is < MatchScreen.MinimumWidth or > 2880 || setup.Seed is not { Length: > 0 and <= 16 } ||
            Array.Exists(setup.Seed.ToCharArray(), c => c is < ' ' or > '~'))
            throw new InvalidDataException();
        for (int i = 0; i < Count; i++)
        {
            int value = setup.Values[i];
            if (value < Options[i].Minimum || value > Options[i].Maximum) throw new InvalidDataException();
            result.values[i] = value;
        }
        for (int i = 0; i < setup.Shape.Length; i++) result.IslandShape.SetPosition(i, setup.Shape[i]);
        foreach (var rule in result.Mutators) rule.Enabled = setup.Rules.HasFlag(rule.Rule);
        Array.Fill(result.roles, LocalRole.Off);
        Array.Fill(result.localIslands, -1);
        // Reserve human slots first to preserve the order of simultaneous moves.
        for (int i = 0; i < setup.Seats.Length; i++)
        {
            int p = setup.Seats[i].Player;
            if (p == -1 || setup.Seats[i] == ReplaySeat.Empty) continue;
            if ((uint)p >= result.roles.Length || result.roles[p] != LocalRole.Off) throw new InvalidDataException();
            result.roles[p] = LocalRole.Player;
            result.localIslands[p] = i;
        }
        for (int i = 0; i < setup.Seats.Length; i++)
        {
            var seat = setup.Seats[i];
            if (seat.Player != -1) continue;
            if (!Enum.IsDefined(seat.Strategy) || seat.Seed is not { Length: > 0 and <= 3 } ||
                !int.TryParse(seat.Seed, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                throw new InvalidDataException();
            int p = Array.IndexOf(result.roles, LocalRole.Off);
            result.roles[p] = LocalRole.Bot;
            result.localIslands[p] = i;
            result.strategies[p] = seat.Strategy;
            result.botSeeds[p] = seat.Seed;
        }
        return result;
    }
    public string PlayerName(int player) => names[player];
    public void SetPlayerName(int player, string value) =>
        names[player] = value[..Math.Min(value.Length, MaxPlayerNameLength)].ToUpperInvariant();
    public string DisplayPlayerName(int player) => !string.IsNullOrWhiteSpace(names[player])
        ? names[player].Trim() : Multiplayer ? $"PLAYER {player + 1}" : DefaultPlayerName;

    public void GenerateIslands()
    {
        if (UsesClassicIslands && hasManualSeed)
        {
            generatedIslands = true;
            return;
        }

        string previous = MapSeed;
        do
        {
            generatedSeed = NewSeed();
        } while (generatedSeed == previous);
        seed = generatedSeed;
        hasManualSeed = false;
        generatedIslands = true;
    }

    private static string NewSeed() =>
        Random.Shared.Next(100_000_000, 1_000_000_000).ToString(CultureInfo.InvariantCulture);

    public int IslandCount => values[IslandCountIndex];
    private bool generatedIslands;
    private int soloIsland;
    private int ClassicLayoutCount => IslandCount switch { 1 => 2, 2 => 1, _ => 0 };
    public bool UsesClassicIslands => !generatedIslands && ClassicLayoutCount > 0;
    public int? SoloClassicIsland => IslandCount == 1 && UsesClassicIslands ? soloIsland : null;
    public int ClassicButtonCount => SoloClassicIsland.HasValue ? 1 : generatedIslands ? ClassicLayoutCount : 0;

    public static string ClassicLabel(int? island) => island switch
    {
        null => "CLASSIC ISLANDS",
        0 => "CLASSIC ISLAND 1",
        _ => "CLASSIC ISLAND 2"
    };

    public string ClassicButtonLabel(int index) => ClassicLabel(IslandCount == 1 ? SoloClassicIsland ?? index : null);

    public void ActivateClassicButton(int index)
    {
        // The single button shows the active island and switches to the other one.
        if (IslandCount == 1) soloIsland = generatedIslands ? index : 1 - soloIsland;
        generatedIslands = false;
    }

    public int IslandForPlayer(int player) => Multiplayer ? localIslands[player] : values[PlayerIslandIndex] - 1;
    public int PlayerAt(int island)
    {
        for (int player = 0; player < GameBindings.PlayerCount; player++)
            if (ActivePlayer(player) && IslandForPlayer(player) == island) return player;
        return -1;
    }

    private bool mouseEnabled = true;
    public bool AllowMouseInput
    {
        get => Multiplayer ? InputCount <= 1 : Observing || mouseEnabled;
        set => mouseEnabled = value;
    }
    public bool Observing => Multiplayer ? InputCount == 0 : IslandForPlayer(0) < 0;
    public int FishCount => values[3];
    public int PirateCount => values[4];
    public int WeatherCount => values[5];
    public int StartingGold => values[6];
    public int RoundCount => values[RoundCountIndex];
    public int RoundLengthSeconds => values[RoundLengthIndex];
    public PatrolBoatBehavior PatrolBoats => Rules.HasFlag(MatchRule.PatrolCombat) ? PatrolBoatBehavior.Modern : PatrolBoatBehavior.Original;

    public static int Count => Options.Length;
    public static int TotalCount => Count + IslandShapeOptions.Count;
    public static string Label(int index) => Options[index].Label;
    public string DisplayValue(int index) => Multiplayer && index < IslandCountIndex
        ? IslandLabel(index) : values[index].ToString();
    public bool CanDecrease(int index) => index < Count || (!UsesClassicIslands && IslandShape.CanDecrease(index - Count));
    public bool CanIncrease(int index) => index < Count || (!UsesClassicIslands && IslandShape.CanIncrease(index - Count));

    public void Adjust(int index, int direction)
    {
        if (Multiplayer && index < IslandCountIndex)
        {
            CycleIsland(index, direction);
            return;
        }
        if (index >= Count)
        {
            if (!UsesClassicIslands) IslandShape.Adjust(index - Count, direction);
            return;
        }

        Option option = Options[index];
        bool islandCount = Multiplayer && index == IslandCountIndex;
        int minimum = option.Minimum;
        int maximum = index < IslandCountIndex ? IslandCount : option.Maximum;
        if (maximum < minimum) return;
        int choices = (maximum - minimum) / option.Step + 1;
        int previous = values[index];
        int current = (previous - minimum) / option.Step;
        int next = (current + direction % choices + choices) % choices;
        int target = minimum + next * option.Step;
        if (islandCount)
        {
            ResizeIslands(target);
            return;
        }
        values[index] = target;
        if (index == IslandCountIndex && IslandForPlayer(0) >= IslandCount)
            values[PlayerIslandIndex] = IslandCount;
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;

namespace Utopic;

internal readonly record struct ReplaySeat(int Player, BotStrategy Strategy, string Seed)
{
    public const int EmptyPlayer = -2;
    public static ReplaySeat Empty => new(EmptyPlayer, BotStrategy.Off, "");
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => Player == EmptyPlayer;
}
internal sealed record ReplaySetup(int Width, string Seed, bool Classic, int Solo, float[] Shape,
    int[] Values, MatchRule Rules, BotPace Pace, ReplaySeat[] Seats);
internal sealed record ReplayHeader(int Version, DateTimeOffset Ended, ReplaySetup Setup, IslandResult[] Islands,
    int ElapsedSeconds, string GameVersion = null)
{
    public const int CurrentVersion = 4;
    public bool EndedEarly => ElapsedSeconds < Setup.Values[MatchOptions.RoundCountIndex] * Setup.Values[MatchOptions.RoundLengthIndex];

    public MatchResults Results()
    {
        var results = new MatchResults();
        results.Start(Islands, Setup.Values[MatchOptions.RoundLengthIndex], Setup.Values[MatchOptions.RoundCountIndex], ElapsedSeconds, Setup.Seats);
        results.ShowCompleted();
        return results;
    }

    public void Validate()
    {
        if (Version is < 1 or > CurrentVersion || Setup == null || Islands is not { Length: >= 1 and <= 4 })
            throw new InvalidDataException();
        var options = MatchOptions.FromReplay(Setup);
        if (Array.TrueForAll(Setup.Seats, seat => seat.IsEmpty) || Islands.Length != options.IslandCount || ElapsedSeconds < 0 ||
            ElapsedSeconds > options.RoundCount * options.RoundLengthSeconds) throw new InvalidDataException();
        int samples = Islands[0]?.Scores?.Length ?? 0;
        if (samples < 2 || samples > options.RoundCount + 1 || ElapsedSeconds / options.RoundLengthSeconds >= samples)
            throw new InvalidDataException();
        foreach (var island in Islands)
            if (island?.Scores?.Length != samples || island.Gold?.Length != samples || island.Census?.Length != samples ||
                island.Name is not { Length: > 0 and <= 15 } || island.Name.Any(c => c is < ' ' or > '~'))
                throw new InvalidDataException();
    }
}

// A frame can contain multiple simulation steps when playing at increased speed.
// Identical frames share one run. Only changes at the helm and successful purchases need events.
internal readonly record struct ReplayStep(long Ticks, int BeforeWidth, int Width, int Steps);
internal readonly record struct ReplayRun(ReplayStep Step, int Count);
internal readonly record struct Helm(int Boat, Vector2 Movement, float Speed);
internal readonly record struct HelmChange(int Frame, int Island, Helm Helm);
internal readonly record struct BotTakeover(int Frame, int Island);
internal readonly record struct Order(int Frame, int Island, int Target, Point Cell, Rectangle Selection, UnitKind Kind);

internal sealed class ReplayLog
{
    public List<ReplayRun> Runs { get; init; } = [];
    public List<HelmChange> Steering { get; init; } = [];
    public List<BotTakeover> Takeovers { get; init; } = [];
    public List<Order> Orders { get; init; } = [];
    private readonly Helm[] helms = new Helm[4];
    public int Frames { get; private set; }

    public void Steer(int island, Helm helm)
    {
        if (helms[island] == helm) return;
        Steering.Add(new(Frames, island, helm));
        helms[island] = helm;
    }

    public void Advance(ReplayStep step)
    {
        if (Runs.Count != 0 && Runs[^1].Step == step)
            Runs[^1] = Runs[^1] with { Count = Runs[^1].Count + 1 };
        else Runs.Add(new(step, 1));
        Frames++;
    }

    public void Validate(ReplaySetup setup)
    {
        if (Runs == null || Steering == null || Orders == null || Takeovers == null) throw new InvalidDataException();
        long frames = 0;
        foreach (var run in Runs)
        {
            if (run.Count <= 0 || run.Step.Ticks is <= 0 or > TimeSpan.TicksPerSecond ||
                run.Step.BeforeWidth is < 800 or > 2880 || run.Step.Width != 0 && run.Step.Width is < 800 or > 2880 ||
                run.Step.Steps is < 1 or > 50) throw new InvalidDataException();
            frames += run.Count;
        }
        // A full 120-round match at 600 seconds per round runs for at most 20 hours.
        if (frames > 120L * 600 * 60 + 1) throw new InvalidDataException();
        Frames = (int)frames;
        bool Player(int i) => (uint)i < setup.Seats.Length && setup.Seats[i].Player >= 0;
        int[] humanUntil = new int[setup.Seats.Length];
        Array.Fill(humanUntil, Frames);
        int previous = 0;
        foreach (var change in Takeovers)
        {
            if (!Player(change.Island) || setup.Seats[change.Island].Player == 0 ||
                change.Frame < previous || change.Frame >= Frames || humanUntil[change.Island] != Frames)
                throw new InvalidDataException();
            humanUntil[change.Island] = change.Frame;
            previous = change.Frame;
        }
        foreach (var change in Steering)
            if (!Player(change.Island) || (uint)change.Frame >= humanUntil[change.Island] || change.Helm.Boat < 0 ||
                change.Helm.Speed is < 0 or > 2 || change.Helm.Movement.LengthSquared() > 3)
                throw new InvalidDataException();
        foreach (var order in Orders)
            if (!Player(order.Island) || (uint)order.Frame >= humanUntil[order.Island] || (uint)order.Target >= setup.Seats.Length ||
                !Enum.IsDefined(order.Kind) || order.Selection.Width is < 0 or > 256 || order.Selection.Height is < 0 or > 256)
                throw new InvalidDataException();
    }
}

internal sealed class MatchHistory
{
    public const int Limit = 10;
    private readonly string folder;
    private readonly List<(ReplayHeader Header, string Path)> entries = [];
    public int Count => entries.Count;
    public ReplayHeader this[int index] => entries[index].Header;
    public string Message { get; private set; } = "";
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, IgnoreReadOnlyProperties = true };

    public MatchHistory(string directory = null)
    {
        folder = directory ?? SettingsFile.PathFor("Replays");
        if (!Directory.Exists(folder)) return;
        try
        {
            foreach (var path in Directory.GetFiles(folder, "match-*.utreplay").OrderDescending(StringComparer.Ordinal))
            {
                if (entries.Count == Limit) break;
                try
                {
                    using var stream = File.OpenRead(path);
                    var header = ReadHeader(stream);
                    if (Path.GetFileName(path) == FileName(header)) entries.Add((header, path));
                }
                catch (Exception e) when (FileError(e)) { Message = "UNREADABLE MATCH SKIPPED"; }
            }
        }
        catch (Exception e) when (FileError(e)) { Message = "HISTORY UNAVAILABLE"; }
    }

    private static bool FileError(Exception e) =>
        e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException;

    // A short header lets the menu load scores and awards without decompressing gameplay.
    private static ReplayHeader ReadHeader(Stream stream)
    {
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        int length = reader.ReadInt32();
        if (length is <= 0 or > 65536 || length + 4 >= stream.Length) throw new InvalidDataException();
        var header = JsonSerializer.Deserialize<ReplayHeader>(reader.ReadBytes(length), Json) ?? throw new InvalidDataException();
        header.Validate();
        return header;
    }

    private static string FileName(ReplayHeader header) => $"match-{header.Ended.UtcTicks:D19}.utreplay";

    public void Add(ReplayHeader header, ReplayLog log)
    {
        string path = Path.Combine(folder, FileName(header));
        string temp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(folder);
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                byte[] data = JsonSerializer.SerializeToUtf8Bytes(header, Json);
                using var writer = new BinaryWriter(file, System.Text.Encoding.UTF8, leaveOpen: true);
                writer.Write(data.Length);
                writer.Write(data);
                using var compressed = new GZipStream(file, CompressionLevel.Fastest, leaveOpen: true);
                JsonSerializer.Serialize(compressed, log, Json);
            }
            File.Move(temp, path);
            Message = "";
            entries.Insert(0, (header, path));
            if (entries.Count > Limit)
            {
                string oldest = entries[^1].Path;
                entries.RemoveAt(Limit);
                try { File.Delete(oldest); }
                catch (Exception e) when (FileError(e)) { Message = "COULD NOT REMOVE OLDEST REPLAY"; }
            }
        }
        catch (Exception e) when (FileError(e)) { Message = "COULD NOT SAVE MATCH HISTORY"; }
    }

    public bool Delete(int index)
    {
        try
        {
            File.Delete(entries[index].Path);
            entries.RemoveAt(index);
            Message = "";
            return true;
        }
        catch (Exception e) when (FileError(e))
        {
            Message = "COULD NOT DELETE MATCH";
            return false;
        }
    }

    public ReplayLog Load(int index)
    {
        try
        {
            using var stream = File.OpenRead(entries[index].Path);
            var header = ReadHeader(stream);
            if (header.Ended != this[index].Ended) throw new InvalidDataException();
            using var compressed = new GZipStream(stream, CompressionMode.Decompress);
            var log = JsonSerializer.Deserialize<ReplayLog>(compressed, Json) ?? throw new InvalidDataException();
            log.Validate(this[index].Setup);
            return log;
        }
        catch (Exception e) when (FileError(e))
        {
            Message = "REPLAY UNAVAILABLE";
            return null;
        }
    }
}

using System;
using System.Buffers.Text;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework;

namespace Utopic;

// A room has its own certificate and private join token. The address can be
// replaced with a public IP / DNS name without changing the rest of the invite.
internal readonly record struct NetworkInvite(string Host, int Port, string Fingerprint, string Token)
{
    public const int DefaultPort = 27861;
    public const int MaxAddressLength = 259;
    public const int FingerprintLength = 24;
    public const int LegacyCodeLength = FingerprintLength + 12;
    public const int CodeLength = 24;

    // Encode all 12 fingerprint bytes and 6 token bytes without changing the TLS or Hello checks.
    public static string EncodeCode(string fingerprint, string token) =>
        Base64Url.EncodeToString(Convert.FromHexString(fingerprint + token));

    public static bool IsCodeCharacter(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';

    public static bool TryParse(string address, string code, out NetworkInvite invite)
    {
        invite = default;
        address = address.Trim();
        code = code.Trim();
        if (address.Length > MaxAddressLength || address.Any(c => c is < '!' or > '~')) return false;
        string hex;
        if (code.Length == CodeLength && code.All(IsCodeCharacter))
            hex = Convert.ToHexString(Base64Url.DecodeFromChars(code));
        else if (code.Length == LegacyCodeLength && code.All(char.IsAsciiHexDigit))
            hex = code.ToUpperInvariant();
        else return false;
        int port = DefaultPort;
        if (address.StartsWith('[') || address.Count(c => c == ':') == 1)
        {
            int split = address.LastIndexOf(':');
            if (split > address.LastIndexOf(']'))
            {
                if (!int.TryParse(address[(split + 1)..], out port) || port is < 1 or > 65535) return false;
                address = address[..split];
            }
        }
        if (address.StartsWith('[') && address.EndsWith(']')) address = address[1..^1];
        if (address.Length is 0 or > 253 || Uri.CheckHostName(address) == UriHostNameType.Unknown) return false;
        invite = new(address, port, hex[..FingerprintLength], hex[FingerprintLength..]);
        return true;
    }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Hello), "hello")]
[JsonDerivedType(typeof(Lobby), "lobby")]
[JsonDerivedType(typeof(IslandChoice), "island")]
[JsonDerivedType(typeof(Signal), "signal")]
[JsonDerivedType(typeof(Command), "command")]
[JsonDerivedType(typeof(NetworkFrame), "frame")]
internal abstract record NetworkMessage;

internal sealed record Hello(int Version, string Token, string Name) : NetworkMessage
{
    public const int Protocol = 8;
    public static bool ValidName(string name) => name is { Length: <= MatchOptions.MaxPlayerNameLength } &&
        name.All(c => c is >= ' ' and <= '~');
}

internal enum NetworkSignal { Heartbeat, Full, WrongVersion, WrongCode, Begin, Ready, Play, End, IslandTaken }
internal sealed record Signal(NetworkSignal Value) : NetworkMessage;
internal sealed record IslandChoice(int Island) : NetworkMessage;

// Each row corresponds to a seat in the host's original setup. Guests keep
// that row until they leave, even when they have no island or change islands.
internal readonly record struct LobbySeat(string Name, int Island);

internal sealed record Lobby(ReplaySetup Setup, LobbySeat[] Roster, int LocalSeat, bool AllowMouseInput = true, int HostSeat = 0) : NetworkMessage
{
    public const int Width = 1280;
    public const int Unassigned = -1;
    public const int RandomIsland = MatchOptions.RandomIsland;
    // The first rows correspond to map islands. Observers join after the island rows.
    public const int Observer = -3;
    public int IslandCount => Setup.Seats.Length;
    public bool IsObserver(int slot) => slot >= IslandCount;
    public int OccupiedRows => Roster.Length - Setup.Seats.Count(s => s.IsEmpty);
    public bool IsEmpty(int slot) => !IsObserver(slot) && Setup.Seats[slot].IsEmpty;
    public bool Watching => IsObserver(LocalSeat) || Setup.Seats[LocalSeat].Player < 0;
    public int Island => Watching ? Observer : Roster[LocalSeat].Island;
    public bool Full => Array.TrueForAll(Roster, seat => seat.Name != null);
    public bool Ready => Full && Array.TrueForAll(Roster, seat => seat.Island != Unassigned);
    public bool Assigned => Ready && Array.TrueForAll(Roster, seat => seat.Island != RandomIsland);
    public int Owner(int island)
    {
        if ((uint)island >= IslandCount) return -1;
        for (int i = 0; i < IslandCount; i++)
            if (Roster[i].Island == island) return i;
        return -1;
    }
    public bool Available(int island)
    {
        if ((uint)island >= IslandCount) return false;
        int owner = Owner(island);
        return owner < 0 || Setup.Seats[owner].Player < 0;
    }

    private int FirstOpen()
    {
        for (int i = 0; i < IslandCount; i++)
            if (Owner(i) < 0) return i;
        return Unassigned;
    }

    // Move the displaced bot or closed slot so the roster still covers the whole map.
    public Lobby Choose(int slot, int island)
    {
        if (IsObserver(slot) || Setup.Seats[slot].Player < 0) return null;
        var seat = Roster[slot];
        if (island == seat.Island) return this;
        if (island == Unassigned && Setup.Seats[slot].Player == 0) return null;
        if (island is not (Unassigned or RandomIsland) && !Available(island)) return null;
        var roster = (LobbySeat[])Roster.Clone();
        int displaced = Owner(island);
        if (displaced >= 0)
            roster[displaced] = roster[displaced] with { Island = seat.Island < 0 ? FirstOpen() : seat.Island };
        roster[slot] = seat with { Island = island };
        return this with { Roster = roster };
    }

    // The host draws without replacement at Start. Fixed human choices stay out of the pool.
    public Lobby ResolveRandom(Random random)
    {
        if (!Ready) throw new InvalidOperationException();
        var choices = Array.ConvertAll(Roster[..IslandCount], seat => seat.Island);
        MatchOptions.ResolveRandomIslands(Setup.Seats, choices, random);
        var roster = (LobbySeat[])Roster.Clone();
        for (int slot = 0; slot < IslandCount; slot++)
            roster[slot] = roster[slot] with { Island = choices[slot] };
        return this with { Roster = roster };
    }

    public MatchOptions Validate()
    {
        if (Setup?.Seats is not { Length: >= 1 and <= 4 } seats || Setup.Width != Width ||
            Setup.Classic && seats.Length > 2 || Setup.Seed == null || Setup.Shape == null ||
            Setup.Shape.Any(f => !float.IsFinite(f) || f < 0 || f > 1) ||
            !Enum.IsDefined(Setup.Pace) || Roster == null || Roster.Length < seats.Length ||
            OccupiedRows > GameBindings.PlayerCount ||
            (uint)LocalSeat >= Roster.Length || (uint)HostSeat >= Roster.Length ||
            Roster[LocalSeat].Name == null || Roster[HostSeat].Name == null || IsEmpty(HostSeat) ||
            LocalSeat != HostSeat && !IsObserver(LocalSeat) && seats[LocalSeat].Player < 0)
            throw new InvalidDataException();

        // Only a human host may own player zero. At least one guest seat must exist.
        bool humanHost = !IsObserver(HostSeat) && seats[HostSeat].Player == 0;
        int guests = seats.Count(s => s.Player > 0) + Roster.Length - IslandCount - (IsObserver(HostSeat) ? 1 : 0);
        if (seats.All(s => s.IsEmpty) || seats.Any(s => s.Player == 0) != humanHost || guests < 1)
            throw new InvalidDataException();
        for (int i = 0; i < Roster.Length; i++)
        {
            var (name, island) = Roster[i];
            if (name != null && (!Hello.ValidName(name) || string.IsNullOrWhiteSpace(name)))
                throw new InvalidDataException();
            if (IsObserver(i))
            {
                if (island != Observer) throw new InvalidDataException();
                continue;
            }
            if (IsEmpty(i) && island < 0) throw new InvalidDataException();
            bool valid = island switch
            {
                Unassigned => seats[i].Player > 0,
                RandomIsland => name != null,
                _ => name != null && Owner(island) == i
            };
            if (!valid) throw new InvalidDataException();
        }
        return MatchOptions.FromReplay(Setup);
    }

    public ReplaySetup AssignedSetup()
    {
        if (!Assigned) throw new InvalidOperationException();
        // Preserve each player's input slot and the order of simultaneous moves in replays.
        var seats = new ReplaySeat[IslandCount];
        for (int i = 0; i < seats.Length; i++) seats[Roster[i].Island] = Setup.Seats[i];
        return Setup with { Seats = seats };
    }
}

// Boat numbers are permanent within each fleet. A delayed command for a sunk
// boat must never pick up the next boat in the list.
internal sealed record Command(int Island, int Boat, Vector2 Movement, float Speed, Order? Purchase,
    Point? Cursor = null) : NetworkMessage
{
    public void Validate(ReplaySetup setup, int owner)
    {
        float distance = Movement.LengthSquared();
        if (Island != owner || (uint)Island >= setup.Seats.Length || setup.Seats[Island].Player < 0 ||
            Cursor is Point p && ((uint)p.X >= setup.Width || (uint)p.Y >= MatchScreen.Height) ||
            Boat < 0 || !float.IsFinite(distance) || distance > 2 ||
            Movement != Vector2.Zero && distance < 1e-10f || !float.IsFinite(Speed) || Speed is < 0 or > 1)
            throw new InvalidDataException();

        if (Purchase is not Order order) return;
        var rect = order.Selection;
        if (order.Island != owner || (uint)order.Target >= setup.Seats.Length ||
            !Enum.IsDefined(order.Kind) || (order.Kind == UnitKind.Rebel) != (order.Target != owner) ||
            (uint)order.Cell.X >= 64 || (uint)order.Cell.Y >= 64 ||
            (uint)rect.X >= 64 || (uint)rect.Y >= 64 || (uint)rect.Width > 64 || (uint)rect.Height > 64 ||
            order.Kind != UnitKind.Rebel && !rect.Contains(order.Cell))
            throw new InvalidDataException();
    }
}

internal sealed record NetworkFrame(int Number, Command[] Changes, uint? Checksum, int Takeovers = 0) : NetworkMessage
{
    public const int MaxGuestChanges = 5;
    public const int MaxChanges = 1 + (GameBindings.PlayerCount - 1) * MaxGuestChanges;
}

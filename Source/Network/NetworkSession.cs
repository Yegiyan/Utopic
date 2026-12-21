using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;

namespace Utopic;

internal enum SessionPhase { Connecting, Lobby, Loading, Playing, Finished, Failed }

internal sealed class NetworkSession : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly List<NetworkPeer> peers = [];
    private readonly List<Command> pending = [];
    private readonly bool[] randomSeats;
    private NetworkListener listener;
    private Task<NetworkPeer> connection;
    private Command lastInput;
    private int pendingTakeovers;
    private long lastHeartbeat = Stopwatch.GetTimestamp();
    private long phaseStarted = Stopwatch.GetTimestamp();

    public bool IsHost { get; }
    public string Address { get; }
    public InternetHosting Internet { get; }
    public string Code { get; }
    public Lobby Room { get; private set; }
    public ReplaySetup MatchSetup { get; private set; }
    public MatchOptions Options { get; private set; }
    public bool IslandTaken { get; private set; }
    public SessionPhase Phase { get; private set; }
    public string Error { get; private set; }
    public bool CanStart => IsHost && Phase == SessionPhase.Lobby && Room.Ready;

    public NetworkSession(MatchOptions options, int port = NetworkInvite.DefaultPort, bool online = false)
    {
        IsHost = true;
        var setup = options.CaptureSetup(Lobby.Width);
        var roster = new LobbySeat[setup.Seats.Length + options.ObserverCount];
        randomSeats = new bool[roster.Length];
        var bots = MatchScreen.ShuffleCpuNames();
        int host = options.Role(0) == LocalRole.Observer ? setup.Seats.Length : options.IslandForPlayer(0);
        for (int i = 0; i < roster.Length; i++)
        {
            if (i >= setup.Seats.Length)
            {
                roster[i] = new(i == host ? options.DisplayPlayerName(0) : null, Lobby.Observer);
                continue;
            }
            randomSeats[i] = options.RandomAt(i);
            int choice = randomSeats[i] ? Lobby.RandomIsland : i;
            roster[i] = setup.Seats[i].Player switch
            {
                ReplaySeat.EmptyPlayer => new("CLOSED", i),
                -1 => new(i == host ? options.DisplayPlayerName(0) : bots[i], choice),
                0 => new(options.DisplayPlayerName(0), choice),
                _ => new(null, Lobby.Unassigned)
            };
        }
        Room = new Lobby(setup, roster, host, HostSeat: host);
        Options = Room.Validate();
        listener = new NetworkListener(port);
        Code = listener.Code;
        var route = NetworkListener.LocalRoute();
        Address = $"{route.Address}:{listener.Port}";
        if (online) Internet = new InternetHosting(route.Address, route.Gateway, listener.Port);
        Phase = SessionPhase.Lobby;
    }

    public string Invite(bool online)
    {
        string endpoint = online ? Internet?.Current.Address : Address;
        return endpoint == null ? null : $"{endpoint}#{Code}";
    }

    public NetworkSession(NetworkInvite invite, string name)
    {
        connection = NetworkPeer.JoinAsync(invite, name, lifetime.Token);
    }

    public void Poll(MatchScreen match)
    {
        if (Phase is SessionPhase.Failed or SessionPhase.Finished) return;
        if (Phase is SessionPhase.Connecting or SessionPhase.Loading &&
            Stopwatch.GetElapsedTime(phaseStarted) > TimeSpan.FromSeconds(20))
        {
            Fail("CONNECTION TIMED OUT");
            return;
        }
        if (connection != null)
        {
            if (!connection.IsCompleted) return;
            try { peers.Add(connection.GetAwaiter().GetResult()); }
            catch (AuthenticationException) { Fail("CHECK THE INVITE CODE AND HOST"); }
            catch (Exception e) when (NetworkPeer.ConnectionError(e)) { Fail("CANNOT CONNECT - CHECK ADDRESS AND PORT"); }
            connection = null;
            if (Phase == SessionPhase.Failed) return;
        }

        if (listener != null)
        {
            if (listener.Closed) { Fail("COULD NOT LISTEN FOR PLAYERS"); return; }
            while (listener.TryAccept(out var peer)) Seat(peer);
        }
        if (Stopwatch.GetElapsedTime(lastHeartbeat) > TimeSpan.FromSeconds(2))
        {
            Broadcast(new Signal(NetworkSignal.Heartbeat));
            lastHeartbeat = Stopwatch.GetTimestamp();
        }

        for (int i = peers.Count - 1; i >= 0; i--)
        {
            var peer = peers[i];
            try
            {
                // Bound catch-up work so a stalled or malicious peer cannot hang Update.
                int limit = IsHost ? NetworkFrame.MaxGuestChanges : 16;
                for (int count = 0; count < limit && peer.TryRead(out var message); count++)
                {
                    if (IsHost) HandleGuest(peer, message);
                    else HandleHost(message, match);
                    if (Phase is SessionPhase.Failed or SessionPhase.Finished) return;
                }
                if (!peer.Closed) continue;
            }
            catch (InvalidDataException)
            {
                if (!IsHost) { Fail("INVALID MATCH DATA FROM HOST"); return; }
            }
            peer.Dispose();
            peers.RemoveAt(i);
            if (!IsHost)
            {
                Fail("LOST CONNECTION TO HOST");
                return;
            }
            if (Phase == SessionPhase.Lobby)
                SetSeat(peer.LobbySeat, new(null, Room.IsObserver(peer.LobbySeat) ? Lobby.Observer : Lobby.Unassigned));
            else
            {
                int island = Room.Roster[peer.LobbySeat].Island;
                if (island >= 0)
                {
                    pending.RemoveAll(command => command.Island == island);
                    pendingTakeovers |= 1 << island;
                }
                PlayWhenReady();
            }
        }
    }

    private void Seat(NetworkPeer peer)
    {
        int slot = Array.FindIndex(Room.Roster, seat => seat.Name == null);
        if (slot < 0)
        {
            peer.Send(new Signal(NetworkSignal.Full));
            peer.Dispose();
            return;
        }
        peer.LobbySeat = slot;
        peers.Add(peer);
        string name = peer.Name.Trim();
        if (name.Length == 0) name = Room.IsObserver(slot) ? "OBSERVER" : $"PLAYER {Room.Setup.Seats[slot].Player + 1}";
        SetSeat(slot, new(name, Room.IsObserver(slot) ? Lobby.Observer :
            randomSeats[slot] ? Lobby.RandomIsland : Lobby.Unassigned));
    }

    private void SetSeat(int slot, LobbySeat seat)
    {
        // A previous snapshot may still be waiting on the socket writer.
        var roster = (LobbySeat[])Room.Roster.Clone();
        roster[slot] = seat;
        Publish(Room with { Roster = roster });
    }

    private void Publish(Lobby room)
    {
        Room = room;
        foreach (var peer in peers) peer.Send(Room with { LocalSeat = peer.LobbySeat });
    }

    public void ToggleMouseInput()
    {
        if (IsHost && Phase == SessionPhase.Lobby)
            Publish(Room with { AllowMouseInput = !Room.AllowMouseInput });
    }

    public void ChooseIsland(int island)
    {
        if (Phase != SessionPhase.Lobby || Room.Watching || island == Room.Island) return;
        IslandTaken = false;
        if (IsHost)
        {
            if (Room.Choose(Room.LocalSeat, island) is Lobby room) Publish(room);
        }
        else if (island is Lobby.Unassigned or Lobby.RandomIsland || Room.Available(island))
            Broadcast(new IslandChoice(island));
    }

    private void AssignIsland(NetworkPeer peer, int island)
    {
        // Two clients can pick the same island before either sees the other's choice.
        var room = Room.Choose(peer.LobbySeat, island);
        if (room == null) peer.Send(new Signal(NetworkSignal.IslandTaken));
        else if (room != Room) Publish(room);
    }

    public void Start(MatchScreen match)
    {
        if (!CanStart) return;
        listener.Dispose();
        listener = null;
        // The final roster travels on the same ordered connection as Begin.
        if (!Room.Assigned) Publish(Room.ResolveRandom(Random.Shared));
        Broadcast(new Signal(NetworkSignal.Begin));
        Load(match);
    }

    private void Load(MatchScreen match)
    {
        Phase = SessionPhase.Loading;
        phaseStarted = Stopwatch.GetTimestamp();
        MatchSetup = Room.AssignedSetup();
        match.Start(MatchOptions.FromReplay(MatchSetup), MatchSetup, new Vector2(-1000), lobby: Room);
        if (!IsHost) Broadcast(new Signal(NetworkSignal.Ready));
    }

    private void PlayWhenReady()
    {
        if (Phase != SessionPhase.Loading || !peers.TrueForAll(p => p.Ready)) return;
        Phase = SessionPhase.Playing;
        Broadcast(new Signal(NetworkSignal.Play));
    }

    private void HandleGuest(NetworkPeer peer, NetworkMessage message)
    {
        switch (message)
        {
            case IslandChoice choice:
                // A request already in transit when the host starts cannot change the board.
                if (Phase == SessionPhase.Lobby) AssignIsland(peer, choice.Island);
                break;
            case Signal { Value: NetworkSignal.Ready } when Phase == SessionPhase.Loading:
                peer.Ready = true;
                PlayWhenReady();
                break;
            case Command command when Phase == SessionPhase.Playing:
                command.Validate(MatchSetup, Room.Roster[peer.LobbySeat].Island);
                pending.Add(command);
                break;
            default: throw new InvalidDataException();
        }
    }

    private void HandleHost(NetworkMessage message, MatchScreen match)
    {
        switch (message)
        {
            case Lobby lobby when Phase is SessionPhase.Connecting or SessionPhase.Lobby:
                Options = lobby.Validate();
                Room = lobby;
                IslandTaken = false;
                Phase = SessionPhase.Lobby;
                break;
            case Signal { Value: NetworkSignal.IslandTaken } when Phase == SessionPhase.Lobby:
                IslandTaken = true;
                break;
            case Signal { Value: NetworkSignal.Full }: Fail("LOBBY IS FULL"); break;
            case Signal { Value: NetworkSignal.WrongVersion }: Fail("GAME VERSIONS DO NOT MATCH"); break;
            case Signal { Value: NetworkSignal.WrongCode }: Fail("INCORRECT INVITE CODE"); break;
            case Signal { Value: NetworkSignal.Begin } when Phase == SessionPhase.Lobby && Room.Assigned:
                Load(match);
                break;
            case Signal { Value: NetworkSignal.Play } when Phase == SessionPhase.Loading:
                Phase = SessionPhase.Playing;
                break;
            case Signal { Value: NetworkSignal.End } when Phase == SessionPhase.Playing:
                Finish(match);
                break;
            case NetworkFrame frame when Phase == SessionPhase.Playing && frame.Number == match.Recording.Frames:
                if (match.AdvanceNetwork(MatchSetup, frame.Changes, frame.Takeovers) != frame.Checksum)
                    Fail("MATCH OUT OF SYNC - CHECK GAME VERSIONS");
                else if (match.Finished) Phase = SessionPhase.Finished;
                break;
            default: throw new InvalidDataException();
        }
    }

    public void EndMatch(MatchScreen match)
    {
        if (!IsHost || Phase != SessionPhase.Playing) return;
        Broadcast(new Signal(NetworkSignal.End));
        Finish(match);
    }

    private void Finish(MatchScreen match)
    {
        if (!match.HasCompletedRound) { Fail("MATCH ENDED BEFORE ROUND ONE FINISHED"); return; }
        match.Finish();
        Phase = SessionPhase.Finished;
    }

    public void Submit(Command command)
    {
        if (Phase != SessionPhase.Playing || Room.Watching || command == lastInput) return;
        command.Validate(MatchSetup, Room.Island);
        lastInput = command with { Purchase = null };
        if (IsHost) pending.Add(command);
        else Broadcast(command);
    }

    public void Tick(MatchScreen match)
    {
        if (Phase != SessionPhase.Playing || !IsHost) return;
        int number = match.Recording.Frames;
        var changes = pending.ToArray();
        pending.Clear();
        uint? checksum = match.AdvanceNetwork(MatchSetup, changes, pendingTakeovers);
        Broadcast(new NetworkFrame(number, changes, checksum, pendingTakeovers));
        pendingTakeovers = 0;
        if (match.Finished) Phase = SessionPhase.Finished;
    }

    private void Fail(string error)
    {
        Error = error;
        Phase = SessionPhase.Failed;
    }

    private void Broadcast(NetworkMessage message)
    {
        foreach (var peer in peers) peer.Send(message);
    }

    public void Dispose()
    {
        lifetime.Cancel();
        listener?.Dispose();
        Internet?.Dispose();
        foreach (var peer in peers) peer.Dispose();
        if (connection != null) _ = ClosePendingAsync(connection);
    }

    private static async Task ClosePendingAsync(Task<NetworkPeer> task)
    {
        try { (await task.ConfigureAwait(false)).Dispose(); }
        catch (Exception e) when (NetworkPeer.ConnectionError(e)) { }
    }
}

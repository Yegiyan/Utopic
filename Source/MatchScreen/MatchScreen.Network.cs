using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MatchScreen
{
    private bool Networked { get; set; }
    private static readonly TimeSpan NetworkStep = TimeSpan.FromTicks(166667);
    public TimeSpan NetworkTime => NetworkStep * Recording.Frames;

    public Command TakeCommand(bool active) => players[0].TakeCommand(active);

    private void DrawRemoteCursors(SpriteBatch batch, float renderScale)
    {
        if (!Networked || Finished) return;
        foreach (var player in simulationPlayers)
        {
            // The local player already has a live cursor. Never draw its delayed echo.
            if (player.Island < 0 || player.Island == players[0].Island) continue;
            Vector2? cursor = player.SelectedBoat?.Position ?? player.Pointer;
            if (cursor is Vector2 position && sea.Contains(position))
                DrawCursor(batch, position, IslandColor(player.Island), renderScale);
        }
    }

    // All machines execute the same tick in replay order. Only the host decides
    // which tick contains a command and how simultaneous purchases are ordered.
    public uint? AdvanceNetwork(ReplaySetup setup, Command[] changes, int takeovers = 0)
    {
        if (Finished || changes == null || changes.Length > NetworkFrame.MaxChanges ||
            takeovers >> setup.Seats.Length != 0) throw new InvalidDataException();
        // One bit per island, applied at the same frame on host, guests and replays.
        for (int i = 0; i < setup.Seats.Length; i++)
        {
            if ((takeovers & (1 << i)) == 0) continue;
            if (setup.Seats[i].Player <= 0 || bots[i] != null || i == players[0].Island)
                throw new InvalidDataException();
            TakeOverIsland(i);
            Recording.Takeovers.Add(new(Recording.Frames, i));
        }
        foreach (var change in changes)
        {
            if (change == null) throw new InvalidDataException();
            change.Validate(setup, change.Island);
            if (bots[change.Island] != null) throw new InvalidDataException();
            simulationIslands[change.Island].SetNetworkInput(change);
        }
        UpdateRebelFlashes(NetworkStep);
        RecordStep(NetworkStep, setup.Width, 1);
        Update(NetworkStep, setup.Width);
        if (!Finished)
        {
            foreach (var change in changes)
            {
                if (change.Purchase is not Order purchase) continue;
                var order = purchase with { Frame = Recording.Frames - 1 };
                string error = ApplyOrder(order);
                if (error == null) Recording.Orders.Add(order);
                else islandPlayers[change.Island]?.Wheel?.ShowRejection(order, error, NetworkTime);
            }
        }
        UpdateGoldCounters(NetworkStep);
        return Finished || Recording.Frames % 120 == 0 ? StateChecksum() : null;
    }

    // Compare gameplay state periodically. Cosmetic particles and local UI are independent.
    internal uint StateChecksum()
    {
        uint hash = 2166136261;
        void Add(int value) => hash = unchecked((hash ^ (uint)value) * 16777619);
        void Position(Vector2 p)
        {
            Add((int)MathF.Round(p.X));
            Add((int)MathF.Round(p.Y));
        }
        Add(round);
        foreach (var bot in bots) Add(bot == null ? 0 : 1);
        Add((int)remaining.TotalMilliseconds);
        foreach (var owner in settlements)
        {
            Add(owner.Gold);
            Add((int)MathF.Ceiling(owner.Score));
            Add((int)MathF.Ceiling(owner.Population));
            Add(owner.Buildings.Count);
            foreach (var (cell, building) in owner.Buildings)
            {
                Add(cell.X);
                Add(cell.Y);
                Add((int)building.Kind);
                Add(building.Age);
            }
            Add(owner.Boats.Count);
            foreach (var boat in owner.Boats)
            {
                Add(boat.Id);
                Add((int)boat.Kind);
                Position(boat.Position);
            }
        }
        foreach (var actor in life.Actors)
        {
            Add((int)actor.Kind);
            Position(actor.Position);
        }
        return hash;
    }
}

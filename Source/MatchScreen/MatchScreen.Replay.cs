using System;
using Microsoft.Xna.Framework;

namespace Utopic;

internal sealed partial class MatchScreen
{
    public ReplayLog Recording { get; private set; }
    public int LayoutWidth => layoutWidth;

    public void RecordStep(TimeSpan elapsed, int width, int steps)
    {
        foreach (var player in simulationPlayers)
            if (player.Island >= 0 && bots[player.Island] == null) Recording.Steer(player.Island, player.CurrentHelm);
        Recording.Advance(new ReplayStep(elapsed.Ticks, layoutWidth, width, steps));
    }

    private string ApplyOrder(Order order)
    {
        var owner = settlements[order.Island];
        bool boat = Settlement.IsBoat(order.Kind);
        string error = order.Kind == UnitKind.Rebel
            ? owner.PurchaseRebel(settlements[order.Target], order.Cell)
            : !boat && (order.Selection.Width > 1 || order.Selection.Height > 1)
                ? owner.PurchaseStructures(order.Selection, order.Kind, order.Cell)
                : owner.Purchase(order.Cell, order.Kind, boat ? FreeDock(order.Island) : null);
        if (!Networked || islandPlayers[order.Island] != null)
            playSound?.Invoke(error == null ? GameSound.Button : GameSound.Error);
        return error;
    }

    public sealed class Playback(MatchScreen match, ReplayLog log)
    {
        private int frame, run, repetition, steering, order, takeover;
        public TimeSpan Time { get; private set; }
        public float Progress => log.Frames == 0 ? 1 : (float)frame / log.Frames;
        public bool Complete => frame >= log.Frames || match.Finished;

        public void Advance(int frames)
        {
            while (frames-- > 0 && !Complete)
            {
                var current = log.Runs[run];
                var step = current.Step;
                var elapsed = TimeSpan.FromTicks(step.Ticks);
                Time += elapsed;
                match.UpdateRebelFlashes(elapsed);
                // A resize during a pause can change positions before the next simulation step.
                match.LayoutMatch(step.BeforeWidth);
                while (takeover < log.Takeovers.Count && log.Takeovers[takeover].Frame == frame)
                    match.TakeOverIsland(log.Takeovers[takeover++].Island);
                while (steering < log.Steering.Count && log.Steering[steering].Frame == frame)
                {
                    var change = log.Steering[steering++];
                    match.islandPlayers[change.Island].RestoreHelm(change.Helm);
                }
                for (int i = 0; i < step.Steps && !match.Finished; i++)
                    match.Update(elapsed, step.Width);
                // Live purchases are made by UpdatePointers after the simulation.
                while (order < log.Orders.Count && log.Orders[order].Frame == frame)
                    match.ApplyOrder(log.Orders[order++]);
                match.UpdateGoldCounters(elapsed);
                frame++;
                if (++repetition == current.Count)
                {
                    repetition = 0;
                    run++;
                }
            }
            if (Complete) match.Finish();
        }
    }
}

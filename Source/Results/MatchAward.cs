using System;
using System.Collections.Generic;
using System.Linq;

namespace Utopic;

internal enum AwardKind
{
    BestRound, PeakPopulation, MostUnrest, PerfectStorm, ModelSociety, FleetAdmiral,
    NavalWarfare, TheComeback, SweatAndTears, LawAndOrder
}

internal sealed record MatchAward(AwardKind Kind, int Player, string Title, string Detail)
{
    public static MatchAward[] Select(IslandResult[] islands, int rounds, int winner, int winnerCount)
    {
        var categories = new List<(double Priority, MatchAward[] Leaders)>();
        int[] players = Enumerable.Range(0, islands.Length).ToArray();

        // Compare proportional leads so population totals don't dwarf boat counts.
        void Rank(AwardKind kind, string title, Func<int, int> value, Func<int, int, string> detail,
            bool allowZero = false)
        {
            int[] values = players.Select(value).ToArray();
            int high = values.Max();
            if (high <= 0 && !allowZero) return;
            int second = values.OrderDescending().Skip(1).FirstOrDefault();
            double priority = (high - second) / (double)Math.Max(1, high);
            categories.Add((priority, players.Where(p => values[p] == high)
                .Select(p => new MatchAward(kind, p, title, detail(p, high))).ToArray()));
        }

        static string Count(int n, string noun) => $"{n} {noun}{(n == 1 ? "" : "S")}";
        if (players.Length > 1 && winnerCount == 1)
        {
            int[] scores = islands[winner].Scores;
            int margin = scores[^1] - islands.Select(i => i.Scores[^1]).OrderDescending().ElementAt(1);
            if (margin < 10)
                categories.Add((2, [new(AwardKind.SweatAndTears, winner, "SWEAT & TEARS", $"WON BY {Count(margin, "POINT")}")]));

            int deficit = 0;
            for (int r = 1; r < scores.Length - 1; r++)
                deficit = Math.Max(deficit, islands.Max(i => i.Scores[r]) - scores[r]);
            if (deficit > 0)
                categories.Add((1.5, [new(AwardKind.TheComeback, winner, "THE COMEBACK", $"FROM {Count(deficit, "POINT")} BEHIND")]));
        }

        if (rounds > 0)
        {
            int Gain(int p, int r) => islands[p].Scores[r] - islands[p].Scores[r - 1];
            int[] best = players.Select(p => Enumerable.Range(1, rounds).MaxBy(r => Gain(p, r))).ToArray();
            Rank(AwardKind.BestRound, "BEST ROUND", p => Gain(p, best[p]),
                (p, n) => $"ROUND {best[p]}  {n:+0;-0;0} POINTS", allowZero: true);
        }
        Rank(AwardKind.PeakPopulation, "PEAK POPULATION", p => islands[p].Census.Max(),
            (_, n) => $"{n:N0} PEOPLE", allowZero: true);
        Rank(AwardKind.ModelSociety, "MODEL SOCIETY", p => islands[p].LongestPeace,
            (_, n) => $"{Count(n, "ROUND")} WITHOUT REBELS");
        Rank(AwardKind.FleetAdmiral, "FLEET ADMIRAL", p => islands[p].PeakFleet,
            (_, n) => $"{Count(n, "BOAT")} AT ONCE");
        Rank(AwardKind.NavalWarfare, "NAVAL WARFARE", p => islands[p].EnemyBoatsSunk,
            (_, n) => $"{Count(n, "ENEMY BOAT")} SUNK");
        Rank(AwardKind.LawAndOrder, "LAW & ORDER", p => islands[p].PiratesSunk,
            (_, n) => $"{Count(n, "PIRATE")} SUNK");
        Rank(AwardKind.MostUnrest, "CIVIL UNREST", p => islands[p].TotalRebels,
            (_, n) => Count(n, "REBEL"));
        Rank(AwardKind.PerfectStorm, "PERFECT STORM", p => islands[p].WeatherStructuresLost,
            (_, n) => $"{Count(n, "STRUCTURE")} LOST");

        // Match categories to distinct leaders first. A tied leader can switch to
        // another eligible player to make room for a later category.
        var ranked = categories.OrderByDescending(c => c.Priority).ToArray();
        var assigned = new Dictionary<int, int>();
        bool Assign(int category, HashSet<int> visited)
        {
            foreach (var award in ranked[category].Leaders)
            {
                if (!visited.Add(award.Player)) continue;
                if (assigned.TryGetValue(award.Player, out int previous) && !Assign(previous, visited)) continue;
                assigned[award.Player] = category;
                return true;
            }
            return false;
        }

        for (int i = 0; i < ranked.Length && assigned.Count < 4; i++)
            Assign(i, []);
        var selected = assigned.Select(pair => ranked[pair.Value].Leaders.Single(a => a.Player == pair.Key)).ToList();
        for (int i = 0; i < ranked.Length && selected.Count < 4; i++)
        {
            if (assigned.ContainsValue(i)) continue;
            selected.Add(ranked[i].Leaders.MinBy(a => selected.Count(s => s.Player == a.Player)));
        }
        return selected.ToArray();
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Utopic;

internal enum ResultsMetric { Score, Gold, Census }
internal sealed record IslandResult(int[] Scores, int[] Gold, int[] Census, int TotalRebels, int WeatherStructuresLost,
    string Name, int LongestPeace = 0, int PeakFleet = 0, int EnemyBoatsSunk = 0, int PiratesSunk = 0);

internal sealed class MatchResults
{
    public const int DurationSeconds = 5;
    public const float FinalWinnerScoreScale = 1.6f;
    private static readonly TimeSpan MatchBlackHold = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan TitleFadeDuration = TimeSpan.FromMilliseconds(1170);
    private static readonly TimeSpan GraphFadeStart = TitleFadeDuration;
    private static readonly TimeSpan GraphFadeDuration = TimeSpan.FromMilliseconds(1053);
    private static readonly TimeSpan GraphStartDelay = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan GraphStart = GraphFadeStart + GraphFadeDuration + GraphStartDelay;
    private static readonly TimeSpan GraphDuration = TimeSpan.FromSeconds(DurationSeconds);
    private static readonly TimeSpan WinnerMoveStart = GraphStart + GraphDuration;
    private static readonly TimeSpan WinnerMoveDuration = TimeSpan.FromMilliseconds(900);
    private static readonly TimeSpan VictoryRevealDuration = TimeSpan.FromMilliseconds(2400);
    private static readonly TimeSpan VictoryRevealStart = WinnerMoveStart + WinnerMoveDuration;
    private static readonly TimeSpan SlideStart = VictoryRevealStart + VictoryRevealDuration;
    private static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(960);
    private static readonly TimeSpan AwardsHeadingStart = SlideStart + SlideDuration;
    private static readonly TimeSpan AwardFadeDuration = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan AwardsStart = AwardsHeadingStart + AwardFadeDuration;
    private TimeSpan ButtonsStart => AwardsStart + AwardFadeDuration * AwardCount;
    private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(1170);
    private TimeSpan AnimationDuration => ButtonsStart + FadeDuration;
    private const int WinnerFlashes = 3, ScorePulses = 2;
    private TimeSpan openingHold;
    private TimeSpan elapsed;
    private TimeSpan? graphReplayElapsed;
    private readonly HashSet<ResultsMetric> viewedMetrics = [];
    private IslandResult[] islands;
    private int[] islandIndices;
    public Color PlayerColor(int player) => MatchScreen.IslandColor(islandIndices[player]);
    private int[] sampleSeconds;

    public int PlayerCount => islands.Length;
    public int RoundCount => islands[0].Scores.Length - 1;
    public int MatchDurationSeconds { get; private set; }
    public bool EndedEarly => sampleSeconds[^1] < MatchDurationSeconds;
    public int MatchElapsedSeconds => (int)SampleAt(sampleSeconds, GraphProgress);
    public ResultsMetric Metric { get; private set; }
    public bool IsAnimating => elapsed < AnimationDuration || graphReplayElapsed.HasValue;
    public int GraphMaximum { get; private set; }
    public MatchAward[] Awards { get; private set; } = [];
    public int Winner { get; private set; }
    public int WinnerCount { get; private set; }
    public float TitleOpacity => ProgressSince(TimeSpan.Zero, TitleFadeDuration);
    public float GraphOpacity => ProgressSince(GraphFadeStart, GraphFadeDuration);
    public float ScoreProgress => ProgressSince(GraphStart, GraphDuration);
    public float GraphProgress => graphReplayElapsed is TimeSpan replay
        ? (float)Math.Min(replay / GraphDuration, 1d)
        : ScoreProgress;
    public float WinnerTransition => MathHelper.SmoothStep(0f, 1f, ProgressSince(WinnerMoveStart, WinnerMoveDuration));
    public float GraphEndTransition => graphReplayElapsed is TimeSpan replay
        ? MathHelper.SmoothStep(0f, 1f, (float)((replay - GraphDuration) / WinnerMoveDuration))
        : WinnerTransition;
    public float VictoryRevealProgress => ProgressSince(VictoryRevealStart, VictoryRevealDuration);
    public float GraphSlide => MathHelper.SmoothStep(0, 1, ProgressSince(SlideStart, SlideDuration));
    public int AwardCount => Awards.Length;
    public float AwardsHeadingOpacity => MathHelper.SmoothStep(0, 1, ProgressSince(AwardsHeadingStart, AwardFadeDuration));
    public float AwardOpacity(int index) => MathHelper.SmoothStep(0, 1,
        ProgressSince(AwardsStart + AwardFadeDuration * index, AwardFadeDuration));
    public float ButtonsOpacity => ProgressSince(ButtonsStart, FadeDuration);
    public float WinnerOpacity => 0.6f + 0.4f * MathF.Cos(VictoryRevealProgress * MathF.Tau * WinnerFlashes);

    private float ProgressSince(TimeSpan start, TimeSpan duration) =>
        (float)Math.Clamp((elapsed - start) / duration, 0d, 1d);

    public float WinnerScoreScale
    {
        get
        {
            const float growthStart = 0.75f;
            float progress = VictoryRevealProgress;
            float pulseProgress = Math.Min(progress / growthStart, 1f);
            float growthProgress = Math.Max(0f, (progress - growthStart) / (1f - growthStart));
            float pulse = 0.15f * (1f - MathF.Cos(pulseProgress * MathF.Tau * ScorePulses));
            return MathHelper.SmoothStep(1f, FinalWinnerScoreScale, growthProgress) + pulse;
        }
    }

    public void Start(IslandResult[] matchIslands, int secondsPerRound, int scheduledRounds, int elapsedSeconds, ReplaySeat[] seats)
    {
        islandIndices = Enumerable.Range(0, matchIslands.Length).Where(i => !seats[i].IsEmpty).ToArray();
        islands = islandIndices.Select(i => matchIslands[i]).ToArray();
        MatchDurationSeconds = scheduledRounds * secondsPerRound;
        // Keep the clock aligned with the graph even when the last round was cut short.
        sampleSeconds = new int[RoundCount + 1];
        for (int round = 1; round <= RoundCount; round++)
            sampleSeconds[round] = Math.Min(round * secondsPerRound, elapsedSeconds);
        openingHold = MatchBlackHold;
        elapsed = TimeSpan.Zero;
        graphReplayElapsed = null;
        viewedMetrics.Clear();
        viewedMetrics.Add(ResultsMetric.Score);
        SetGraphMetric(ResultsMetric.Score);
        Winner = 0;
        for (int player = 1; player < PlayerCount; player++)
            if (FinalScore(player) > FinalScore(Winner)) Winner = player;
        WinnerCount = islands.Count(island => island.Scores[^1] == FinalScore(Winner));
        Awards = MatchAward.Select(islands, elapsedSeconds / secondsPerRound, Winner, WinnerCount);
    }

    public void SelectMetric(ResultsMetric metric)
    {
        bool firstView = viewedMetrics.Add(metric);
        graphReplayElapsed = firstView || metric == Metric ? TimeSpan.Zero : null;
        SetGraphMetric(metric);
    }

    public void ShowCompleted()
    {
        openingHold = TimeSpan.Zero;
        elapsed = AnimationDuration;
        graphReplayElapsed = null;
    }

    private void SetGraphMetric(ResultsMetric metric)
    {
        Metric = metric;
        GraphMaximum = islands.Max(island => History(island, metric).Max());
    }

    public void Advance(TimeSpan step)
    {
        TimeSpan holdStep = step < openingHold ? step : openingHold;
        openingHold -= holdStep;
        step -= holdStep;
        elapsed = step >= AnimationDuration - elapsed ? AnimationDuration : elapsed + step;
        if (graphReplayElapsed is TimeSpan replay)
        {
            TimeSpan replayDuration = GraphDuration + WinnerMoveDuration;
            graphReplayElapsed = step >= replayDuration - replay ? null : replay + step;
        }
    }

    public int FinalScore(int player) => islands[player].Scores[^1];

    public bool IsWinner(int player) => FinalScore(player) == FinalScore(Winner);

    public string PlayerName(int player) => islands[player].Name;

    public float ScoreAt(int player, float progress) => SampleAt(islands[player].Scores, progress);

    public float GraphValueAt(int player, float progress) => SampleAt(History(islands[player], Metric), progress);

    private static int[] History(IslandResult island, ResultsMetric metric) => metric switch
    {
        ResultsMetric.Gold => island.Gold,
        ResultsMetric.Census => island.Census,
        _ => island.Scores
    };

    private static float SampleAt(int[] history, float progress)
    {
        float round = progress * (history.Length - 1);
        int previous = Math.Min((int)round, history.Length - 2);
        return MathHelper.Lerp(history[previous], history[previous + 1], round - previous);
    }
}

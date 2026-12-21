using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Utopic;

public partial class Utopic
{
    private readonly MatchHistory history = new();
    private ReplaySetup recordedSetup;
    private MatchScreen.Playback playback;
    private int historySelection = -1, replaySpeed;
    private bool replayPaused, seeking, confirmingDelete, showHistoryMutators;

    private void ShowHistory(int index)
    {
        Show(Screen.MatchHistory);
        confirmingDelete = false;
        showHistoryMutators = false;
        SelectHistoryRow(index);
    }

    private void SelectHistoryRow(int index)
    {
        historySelection = history.Count == 0 ? -1 : Math.Min(index, history.Count - 1);
        if (historySelection < 0) showHistoryMutators = false;
        selected = historySelection < 0 ? MainMenu.HistoryBack : historySelection;
    }

    private void CancelHistoryDelete()
    {
        confirmingDelete = false;
        selected = MainMenu.HistoryDelete;
    }

    private void UpdateHistory(KeyboardState keyboard, int width, Vector2 pointer, bool clicked)
    {
        if (clicked)
        {
            int hit = MainMenu.HitTestHistory(width, pointer, history.Count, confirmingDelete);
            if (hit < 0) return;
            selected = hit;
            if (hit < history.Count)
            {
                SelectHistoryRow(hit);
                audio.Play(GameSound.Button);
                return;
            }
        }
        else
        {
            int vertical = Pressed(keyboard, Keys.Up, Keys.W) ? -1 : Pressed(keyboard, Keys.Down, Keys.S) ? 1 : 0;
            int horizontal = Pressed(keyboard, Keys.Left, Keys.A) ? -1 : Pressed(keyboard, Keys.Right, Keys.D) ? 1 : 0;
            if (vertical != 0 || horizontal != 0)
            {
                showKeyboardFocus = true;
                MoveHistoryFocus(vertical, horizontal);
            }
            if (!Pressed(keyboard, Keys.Enter) && !Pressed(keyboard, Keys.Space)) return;
        }

        if (selected == MainMenu.HistoryBack)
        {
            HandleBack(false);
            return;
        }
        audio.Play(GameSound.Button);
        if (confirmingDelete)
        {
            if (selected == MainMenu.HistoryConfirm)
            {
                if (!history.Delete(historySelection)) audio.Play(GameSound.Error);
                confirmingDelete = false;
                SelectHistoryRow(historySelection);
            }
            else CancelHistoryDelete();
            return;
        }
        if (selected == MainMenu.HistoryMutators)
        {
            showHistoryMutators = !showHistoryMutators;
            return;
        }
        if (selected == MainMenu.HistoryDelete)
        {
            confirmingDelete = true;
            selected = MainMenu.HistoryCancel;
            return;
        }

        lastMatchScreen?.Dispose();
        lastMatchScreen = null;
        matchResults = history[historySelection].Results();
        if (selected == MainMenu.HistoryReplay) StartReplay(seekEnd: false);
        else Show(Screen.MatchResults);
    }

    private void MoveHistoryFocus(int vertical, int horizontal)
    {
        if (history.Count == 0) return;
        if (confirmingDelete)
        {
            if (horizontal != 0)
                selected = horizontal < 0 ? MainMenu.HistoryConfirm : MainMenu.HistoryCancel;
            return;
        }
        if (selected == MainMenu.HistoryBack)
        {
            if (vertical != 0) SelectHistoryRow(vertical > 0 ? 0 : history.Count - 1);
            else selected = horizontal > 0 ? MainMenu.HistoryResults : historySelection;
        }
        else if (selected < history.Count)
        {
            if (horizontal > 0) selected = MainMenu.HistoryResults;
            else if ((uint)(selected + vertical) >= history.Count) selected = MainMenu.HistoryBack;
            else SelectHistoryRow(selected + vertical);
        }
        else if (vertical != 0)
            selected = vertical > 0 ? MainMenu.HistoryBack : historySelection;
        else if (selected == MainMenu.HistoryResults && horizontal < 0)
            selected = historySelection;
        else
            selected = Math.Min(MainMenu.HistoryDelete, selected + horizontal);
    }

    private void ReturnToHistory()
    {
        lastMatchScreen?.Dispose();
        lastMatchScreen = null;
        playback = null;
        ShowHistory(historySelection);
    }

    private void StartReplay(bool seekEnd)
    {
        int index = historySelection;
        var log = history.Load(index);
        if (log == null)
        {
            ReturnToHistory();
            audio.Play(GameSound.Error);
            return;
        }
        var header = history[index];
        seeking = seekEnd;
        replayPaused = false;
        replaySpeed = 0;
        lastMatchScreen = CreateMatchScreen(replay: true);
        lastMatchScreen.Start(MatchOptions.FromReplay(header.Setup), header.Setup, Vector2.Zero, header);
        playback = new MatchScreen.Playback(lastMatchScreen, log);
        Show(Screen.Replay);
    }

    private void ReplaySound(GameSound sound)
    {
        if (!seeking && replaySpeed == 0) audio.Play(sound);
    }

    private void UpdateReplay(KeyboardState keyboard, int width, Vector2 pointer, bool clicked)
    {
        int hit = clicked ? MainMenu.HitTestReplay(width, pointer) : -1;
        if (hit == 0)
        {
            ReturnToHistory();
            return;
        }
        if (!seeking)
        {
            if (hit == 1 || Pressed(keyboard, Keys.Space) || Pressed(keyboard, Keys.Enter) || pad.Start && !previousPad.Start)
                replayPaused = !replayPaused;
            int direction = MenuDirection(keyboard);
            if (Pressed(keyboard, Keys.Left, Keys.A)) direction = -1;
            if (Pressed(keyboard, Keys.Right, Keys.D)) direction = 1;
            if (hit == 2) replaySpeed = (replaySpeed + 1) % SpeedSteps.Length;
            else replaySpeed = Math.Clamp(replaySpeed + direction, 0, SpeedSteps.Length - 1);
            if (replayPaused) return;
        }
        // Seeking to a historical final map stays interruptible, even in a long match.
        playback.Advance(seeking ? 600 : SpeedSteps[replaySpeed]);
        if (!playback.Complete) return;
        lastMatchTime = playback.Time;
        playback = null;
        Show(seeking ? Screen.FinalMap : Screen.MatchResults);
    }
}

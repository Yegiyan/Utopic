using System;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Utopic;

internal sealed class GameUpdater : IDisposable
{
    private readonly HttpClient client = new()
    {
        DefaultRequestHeaders = { { "User-Agent", "Utopic" } },
        MaxResponseContentBufferSize = 1024 * 1024
    };
    private CancellationTokenSource stop;
    private Task<GameUpdate> check;
    private GameUpdate update;
    private Task download;
    private volatile int percent;
    private bool cancelling;

    public bool Available => update != null;
    public bool Busy => download != null;
    public string Label => Busy ? $"UPDATING {percent}%" : $"UPDATE TO {update.DisplayVersion}";
    public string Hint { get; private set; } = Environment.GetCommandLineArgs() is [_, UpdateInstaller.Failed]
        ? "Update failed. Try again." : "Restarts Utopic";

    public GameUpdater(string version)
    {
        if (!UpdateInstaller.IsStandalone) return;
        stop = new(TimeSpan.FromSeconds(10));
        var token = stop.Token;
        check = Task.Run(() =>
        {
            UpdateInstaller.MoveLegacyBackup();
            return GameUpdate.CheckAsync(client, version, RuntimeInformation.RuntimeIdentifier, token);
        });
    }

    public void Begin()
    {
        if (!Available || Busy) return;
        percent = 0;
        cancelling = false;
        Hint = "Select again to cancel";
        stop = new(TimeSpan.FromMinutes(10));
        var token = stop.Token;
        download = Task.Run(() => UpdateInstaller.PrepareAsync(update, client, p => percent = p, token));
    }

    public void Cancel()
    {
        if (!Busy || cancelling) return;
        cancelling = true;
        Hint = "Cancelling...";
        stop.Cancel();
    }

    // Only publish changes to the menu on the game thread, between frames.
    public bool ReadyToRestart()
    {
        if (check is { IsCompleted: true })
        {
            if (check.IsCompletedSuccessfully) update = check.Result;
            else if (check.IsFaulted) System.Diagnostics.Debug.WriteLine(check.Exception);
            check = null;
            stop.Dispose();
            stop = null;
        }
        if (download is not { IsCompleted: true }) return false;
        if (download.IsCompletedSuccessfully) return true;
        Hint = download.Exception?.GetBaseException() switch
        {
            UnauthorizedAccessException => "Check game and backup permissions",
            InvalidDataException => "Verification failed. Try again.",
            _ when download.IsCanceled && cancelling => "Restarts Utopic",
            _ => "Update failed. Try again."
        };
        download = null;
        stop.Dispose();
        stop = null;
        return false;
    }

    public void Dispose()
    {
        stop?.Cancel();
        client.Dispose();
        if (Busy)
        {
            // Let cancellation remove an unfinished download when the window is closed.
            try { download.Wait(TimeSpan.FromSeconds(2)); }
            catch (AggregateException) { }
        }
        stop?.Dispose();
    }
}

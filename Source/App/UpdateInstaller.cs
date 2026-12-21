using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Utopic;

internal static class UpdateInstaller
{
    private const string BackupSuffix = ".utopic-previous";
    private const string Install = "--install-update";
    public const string Failed = "--update-failed";

    // A normal build might be running under dotnet, which must never be replaced.
#pragma warning disable IL3000 // An empty Location is how we detect a bundled assembly.
    public static bool IsStandalone => typeof(UpdateInstaller).Assembly.Location.Length == 0 &&
        Environment.ProcessPath is string path && !path.EndsWith(BackupSuffix, StringComparison.Ordinal);
#pragma warning restore IL3000

    public static async Task PrepareAsync(GameUpdate update, HttpClient client, Action<int> progress, CancellationToken stop)
    {
        string game = Environment.ProcessPath;
        string backup = game + BackupSuffix;
        string id = Guid.NewGuid().ToString("N");
        string staged = $"{game}.{id}.download";
        try
        {
            using (var file = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                await update.DownloadAsync(client, file, progress, stop);
            stop.ThrowIfCancellationRequested();
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(staged, File.GetUnixFileMode(game));

            // A running bundle may still load assemblies from its original path.
            // Run the installer from the recovery copy so the game can fully exit first.
            File.Copy(game, staged + BackupSuffix);
            File.Move(staged + BackupSuffix, backup, overwrite: true);
            stop.ThrowIfCancellationRequested();
            Start(backup, Install, Environment.ProcessId.ToString(), id, update.Sha256);
        }
        catch
        {
            CleanUp(staged);
            CleanUp(staged + BackupSuffix);
            throw;
        }
    }

    public static bool TryInstall(string[] args)
    {
        string backup = Environment.ProcessPath;
        if (args is not [Install, var pid, var id, var digest] ||
            backup?.EndsWith(BackupSuffix, StringComparison.Ordinal) != true ||
            !int.TryParse(pid, out int parentId) || !Guid.TryParseExact(id, "N", out _)) return false;

        // Derive both sibling paths locally. The command line cannot choose a destination.
        string game = backup[..^BackupSuffix.Length];
        string staged = $"{game}.{id}.download";
        try
        {
            try
            {
                using var parent = Process.GetProcessById(parentId);
                if (!parent.WaitForExit(30000)) return true;
            }
            catch (ArgumentException) { } // Already exited.

            // Another instance might have updated the game while we waited.
            if (Hash(game) != Hash(backup)) return true;
            if (!Hash(staged).Equals(digest, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
            File.Move(staged, game, overwrite: true);
            try
            {
                Start(game);
            }
            catch
            {
                File.Copy(backup, staged);
                File.Move(staged, game, overwrite: true);
                throw;
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or Win32Exception)
        {
            // Reopen the original game with a retry message if installation failed.
            try { Start(game, Failed); }
            catch (Exception retry) when (retry is IOException or UnauthorizedAccessException or Win32Exception)
            {
                return false; // The recovery copy can still run the game.
            }
        }
        finally { CleanUp(staged); }
        return true;
    }

    private static string Hash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    private static void Start(string file, params string[] args)
    {
        var info = new ProcessStartInfo(file) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(file) };
        foreach (string arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException("Could not start Utopic.");
    }

    private static void CleanUp(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

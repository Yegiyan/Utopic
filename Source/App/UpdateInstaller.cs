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
    private static readonly string BackupFolder = SettingsFile.PathFor("Backup");
    private const string LegacySuffix = ".utopic-previous";
    private const string Install = "--install-update";
    public const string Failed = "--update-failed";

    // A normal build might be running under dotnet, which must never be replaced.
#pragma warning disable IL3000 // An empty Location is how we detect a bundled assembly.
    public static bool IsStandalone => typeof(UpdateInstaller).Assembly.Location.Length == 0 &&
        Environment.ProcessPath is string path && !InBackupFolder(path) && !path.EndsWith(LegacySuffix, StringComparison.Ordinal);
#pragma warning restore IL3000

    private static bool InBackupFolder(string path) => string.Equals(Path.GetDirectoryName(path), BackupFolder,
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string BackupPath(string version)
    {
        string extension = OperatingSystem.IsWindows() ? ".exe" : "";
        return Path.Combine(BackupFolder, $"Utopic {version} ({DateTime.Now:yyyy-MM-dd HH-mm-ss-fff}){extension}");
    }

    public static void MoveLegacyBackup()
    {
        // The first update from the original updater leaves its own recovery copy behind.
        string previous = Environment.ProcessPath + LegacySuffix;
        if (!File.Exists(previous)) return;
        try
        {
            Directory.CreateDirectory(BackupFolder);
            File.Move(previous, BackupPath("previous"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The old installer may still be running. Retry on the next launch.
        }
    }

    public static async Task PrepareAsync(GameUpdate update, HttpClient client, Action<int> progress, CancellationToken stop)
    {
        string game = Environment.ProcessPath;
        string id = Guid.NewGuid().ToString("N");
        string staged = $"{game}.{id}.download";
        string pendingBackup = Path.Combine(BackupFolder, $"{id}.tmp");
        try
        {
            using (var file = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                await update.DownloadAsync(client, file, progress, stop);
            stop.ThrowIfCancellationRequested();
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(staged, File.GetUnixFileMode(game));

            // A running bundle may still load assemblies from its original path.
            // Run the installer from the recovery copy so the game can fully exit first.
            Directory.CreateDirectory(BackupFolder);
            string backup = BackupPath(Utopic.GameVersion);
            File.Copy(game, pendingBackup);
            stop.ThrowIfCancellationRequested();
            File.Move(pendingBackup, backup);
            Start(backup, Install, Environment.ProcessId.ToString(), id, update.Sha256, game);
        }
        catch
        {
            CleanUp(staged);
            CleanUp(pendingBackup);
            throw;
        }
    }

    public static bool TryInstall(string[] args)
    {
        string backup = Environment.ProcessPath;
        if (args is not [Install, var pid, var id, var digest, var game] ||
            !InBackupFolder(backup) || !Path.IsPathFullyQualified(game) || InBackupFolder(game) ||
            !int.TryParse(pid, out int parentId) || !Guid.TryParseExact(id, "N", out _)) return false;

        // The game can be on a different drive. Only replace the exact executable we backed up.
        string staged = null;
        try
        {
            try
            {
                using var parent = Process.GetProcessById(parentId);
                if (!parent.WaitForExit(30000)) return true;
            }
            catch (ArgumentException) { } // Already exited.

            if (Hash(game) != Hash(backup)) return true;
            staged = $"{game}.{id}.download";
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
            if (staged == null) return false;
            // Reopen the original game with a retry message if installation failed.
            try { Start(game, Failed); }
            catch (Exception retry) when (retry is IOException or UnauthorizedAccessException or Win32Exception)
            {
                return false; // The recovery copy can still run the game.
            }
        }
        finally { if (staged != null) CleanUp(staged); }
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

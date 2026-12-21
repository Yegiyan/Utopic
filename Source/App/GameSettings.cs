using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Xna.Framework;

namespace Utopic;

internal sealed class GameSettings
{
    private static readonly Point DefaultSize = new(1280, MatchScreen.Height);
    public Point WindowSize { get; set; } = DefaultSize;
    public Point? FullscreenResolution { get; set; }
    public bool Fullscreen { get; set; }
    public bool IsometricIslands { get; set; }
    public bool RebelColors { get; set; } = true;
    public Dictionary<AudioChannel, int> Volumes { get; set; } = [];

    public static GameSettings Load(string file = null)
    {
        var settings = SettingsFile.Read<GameSettings>(file ?? SettingsFile.PathFor("settings.json")) ?? new();
        // Never pass a malformed size from disk to the graphics device.
        static bool Valid(Point size) => size.X is >= 320 and <= 16384 && size.Y is >= 240 and <= 16384;
        if (!Valid(settings.WindowSize)) settings.WindowSize = DefaultSize;
        if (settings.FullscreenResolution is Point size && !Valid(size)) settings.FullscreenResolution = null;
        settings.Volumes ??= [];
        return settings;
    }

    public void ApplyAudio(GameAudio audio)
    {
        foreach (AudioChannel channel in Enum.GetValues<AudioChannel>())
            audio[channel] = Volumes.GetValueOrDefault(channel, GameAudio.DefaultVolume);
    }

    public bool Save(GameAudio audio, string file = null)
    {
        foreach (AudioChannel channel in Enum.GetValues<AudioChannel>())
            Volumes[channel] = audio[channel];
        return SettingsFile.Save(file ?? SettingsFile.PathFor("settings.json"), this);
    }
}

internal static class SettingsFile
{
    private static readonly string Folder = Path.Combine(SavedGames(), "Utopic");
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, WriteIndented = true };

    public static string PathFor(string name) => Path.Combine(Folder, name);

    private static string SavedGames()
    {
        // Respect a relocated Windows Saved Games folder.
        Guid savedGames = new("4C5C32FF-BB9D-43B0-B5B4-2D72E54EAAA4");
        if (OperatingSystem.IsWindows() && SHGetKnownFolderPath(in savedGames, 0, 0, out string path) == 0)
            return path;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games");
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(in Guid id, uint flags, nint token,
        [MarshalAs(UnmanagedType.LPWStr)] out string path);

    public static T Read<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static T[] ReadBindings<T>(string path, bool importLegacy)
    {
        if (!importLegacy || File.Exists(path)) return Read<T[]>(path);
        string legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Utopic", Path.GetFileName(path));
        var bindings = Read<T[]>(legacy);
        if (bindings != null) Save(path, bindings);
        return bindings;
    }

    public static bool Save<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, Json));
            File.Move(path + ".tmp", path, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}

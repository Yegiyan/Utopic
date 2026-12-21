using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework.Input;

namespace Utopic;

internal enum GameAction
{
    Up, Down, Left, Right, HalfSpeed, Select, Details, Pause, Fullscreen, DevMode,
    SpeedDown, SpeedUp
}

internal sealed class GameBindings
{
    private static readonly (string Label, Keys Player1, Keys Player2)[] Defaults =
    [
        ("MOVE UP", Keys.W, Keys.Up),
        ("MOVE DOWN", Keys.S, Keys.Down),
        ("MOVE LEFT", Keys.A, Keys.Left),
        ("MOVE RIGHT", Keys.D, Keys.Right),
        ("HALF SPEED (HOLD)", Keys.LeftAlt, Keys.RightAlt),
        ("SELECT / RELEASE", Keys.Space, Keys.Enter),
        ("MAP DETAILS", Keys.LeftControl, Keys.RightControl),
        ("PAUSE / CANCEL", Keys.Escape, Keys.Back),
        ("FULLSCREEN", Keys.F11, Keys.None),
        ("DEV MODE", Keys.Home, Keys.None),
        ("SPEED DOWN", Keys.OemMinus, Keys.None),
        ("SPEED UP", Keys.OemPlus, Keys.None)
    ];

    public const int PlayerCount = 4;
    public static int SlotCount => Defaults.Length * 2;
    public static string Label(int slot) => Defaults[slot / 2].Label;
    // Each player has a block of primary/alternate pairs, in GameAction order.
    private readonly Keys[] keys = new Keys[PlayerCount * SlotCount];
    private readonly string path;

    private static Keys DefaultKey(int player, int slot)
    {
        if (slot % 2 != 0)
            return player == 1 && slot / 2 == (int)GameAction.Pause ? Keys.Subtract : Keys.None;
        return player switch
        {
            0 => Defaults[slot / 2].Player1,
            1 => Defaults[slot / 2].Player2,
            _ => Keys.None
        };
    }

    public GameBindings(string file = null)
    {
        for (int i = 0; i < keys.Length; i++)
            keys[i] = DefaultKey(i / SlotCount, i % SlotCount);
        path = file ?? SettingsFile.PathFor("controls.json");
        var saved = SettingsFile.ReadBindings<Keys>(path, file == null);
        if (saved == null) return;
        if (saved.Length != keys.Length)
        {
            if (saved.Length is 24 or 28 or 30) LoadLegacy(saved);
            return;
        }
        var used = new HashSet<Keys>();
        for (int i = 0; i < saved.Length; i++)
        {
            if (saved[i] == Keys.None && !Required(i)) continue;
            if (saved[i] is Keys.None or Keys.NumPad0 || !Enum.IsDefined(saved[i]) || !used.Add(saved[i])) return;
        }
        saved.CopyTo(keys, 0);
    }

    private void LoadLegacy(Keys[] saved)
    {
        // Old pairs were P1/P2. The two oldest layouts also had five fixed-speed rows.
        var migrated = new Keys[keys.Length];
        var used = new HashSet<Keys>();
        int count = saved.Length == 24 ? saved.Length : saved.Length - 10;
        for (int i = 0; i < count; i++)
        {
            Keys key = saved[i];
            if ((key == Keys.None && i % 2 != 0) || key == Keys.NumPad0) continue;
            if (key == Keys.None || !Enum.IsDefined(key) || !used.Add(key)) return;
            int row = i / 2;
            if (saved.Length == 28 && row >= (int)GameAction.HalfSpeed) row++;
            migrated[i % 2 * SlotCount + row * 2] = key;
        }

        for (int i = 0; i < migrated.Length; i++)
        {
            if (migrated[i] != Keys.None) continue;
            Keys preferred = keys[i];
            if (preferred != Keys.None && used.Add(preferred)) migrated[i] = preferred;
            else if (Required(i))
                migrated[i] = new[] { Keys.LeftShift, Keys.RightShift }
                    .Concat(Enumerable.Range((int)Keys.A, 26).Select(k => (Keys)k)).First(used.Add);
        }
        migrated.CopyTo(keys, 0);
    }

    public string Reset(int player)
    {
        for (int slot = 0; slot < SlotCount; slot++)
        {
            Keys key = DefaultKey(player, slot);
            int other = key == Keys.None ? -1 : Array.IndexOf(keys, key);
            if (other >= 0 && other / SlotCount != player) return $"{Name(key)} IN USE BY P{other / SlotCount + 1}";
        }
        for (int slot = 0; slot < SlotCount; slot++)
            keys[player * SlotCount + slot] = DefaultKey(player, slot);
        return SettingsFile.Save(path, keys) ? "DEFAULTS RESTORED" : "CHANGED BUT NOT SAVED";
    }

    private static bool Required(int index) =>
        index % 2 == 0 && DefaultKey(index / SlotCount, index % SlotCount) != Keys.None;

    public string Bind(int player, int slot, Keys key)
    {
        if (key == Keys.NumPad0) return "NUM 0 IS ENTER";
        int index = player * SlotCount + slot;
        if (key == Keys.None && Required(index)) return "PRIMARY KEY REQUIRED";
        int other = key == Keys.None ? -1 : Array.IndexOf(keys, key);
        if (other == index) return "";
        if (other >= 0)
        {
            if (other / SlotCount != player) return $"IN USE BY P{other / SlotCount + 1}";
            if (keys[index] == Keys.None && Required(other)) return "IN USE BY " + Label(other % SlotCount);
            keys[other] = keys[index];
        }
        keys[index] = key;
        if (!SettingsFile.Save(path, keys)) return "CHANGED BUT NOT SAVED";
        return other >= 0 ? "SWAPPED WITH " + Label(other % SlotCount) : "";
    }

    public static bool IsDown(KeyboardState state, Keys key) =>
        state.IsKeyDown(key) || (key == Keys.Enter && state.IsKeyDown(Keys.NumPad0));

    public bool ReadyForMatch(int player)
    {
        ReadOnlySpan<GameAction> required = [GameAction.Up, GameAction.Down, GameAction.Left, GameAction.Right,
            GameAction.Select, GameAction.Pause];
        foreach (var action in required)
        {
            int slot = player * SlotCount + 2 * (int)action;
            if (keys[slot] == Keys.None && keys[slot + 1] == Keys.None) return false;
        }
        return true;
    }

    public bool Held(KeyboardState state, GameAction action, int? player = null, bool anyInput = false)
    {
        if (anyInput && player.HasValue)
            return Held(state, action) || (player.Value >= 2 && Held(state, action, player));
        // Solo and shared actions still accept either of the two active keyboard layouts.
        if (!player.HasValue) return Held(state, action, 0) || Held(state, action, 1);
        int slot = player.Value * SlotCount + (int)action * 2;
        return (keys[slot] != Keys.None && IsDown(state, keys[slot])) ||
            (keys[slot + 1] != Keys.None && IsDown(state, keys[slot + 1]));
    }

    public string Primary(GameAction action) => KeyName(0, (int)action * 2);
    public string Hint(int player, GameAction action)
    {
        int slot = (int)action * 2;
        string primary = KeyName(player, slot);
        return keys[player * SlotCount + slot + 1] == Keys.None ? primary : $"{primary} or {KeyName(player, slot + 1)}";
    }
    public string KeyName(int player, int slot) => Name(keys[player * SlotCount + slot]);
    private static string Name(Keys key) => key switch
    {
        Keys.None => "NONE",
        Keys.OemMinus => "-",
        Keys.OemPlus => "=",
        Keys.LeftControl => "L CTRL", Keys.RightControl => "R CTRL",
        Keys.LeftShift => "L SHIFT", Keys.RightShift => "R SHIFT",
        Keys.LeftAlt => "L ALT", Keys.RightAlt => "R ALT",
        Keys.Escape => "ESC",
        Keys.Back => "BACKSPACE",
        Keys.Subtract => "NUM -",
        >= Keys.D0 and <= Keys.D9 => (key - Keys.D0).ToString(),
        >= Keys.NumPad0 and <= Keys.NumPad9 => "NUM " + (key - Keys.NumPad0),
        _ => key.ToString().ToUpperInvariant()
    };

    public string SpeedHint => $"{Primary(GameAction.SpeedDown)} SLOWER   {Primary(GameAction.SpeedUp)} FASTER";
}

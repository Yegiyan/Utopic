using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework.Input;

namespace Utopic;

internal enum PadAction
{
    Up, Down, Left, Right, HalfSpeed, Select, Details, Cancel, Pause, Fullscreen, DevMode, SpeedDown, SpeedUp
}

internal sealed class PadBindings
{
    private static readonly (string Label, Buttons Primary, Buttons Alternate)[] Defaults =
    [
        ("MOVE UP", Buttons.LeftThumbstickUp, Buttons.DPadUp),
        ("MOVE DOWN", Buttons.LeftThumbstickDown, Buttons.DPadDown),
        ("MOVE LEFT", Buttons.LeftThumbstickLeft, Buttons.DPadLeft),
        ("MOVE RIGHT", Buttons.LeftThumbstickRight, Buttons.DPadRight),
        ("HALF SPEED (HOLD)", Buttons.LeftTrigger, Buttons.LeftShoulder),
        ("SELECT / RELEASE", Buttons.A, Buttons.None),
        ("MAP DETAILS", Buttons.RightShoulder, Buttons.Y),
        ("CANCEL", Buttons.B, Buttons.None),
        ("PAUSE", Buttons.Start, Buttons.Back),
        ("FULLSCREEN", Buttons.None, Buttons.None),
        ("DEV MODE", Buttons.None, Buttons.None),
        ("SPEED DOWN", Buttons.None, Buttons.None),
        ("SPEED UP", Buttons.None, Buttons.None)
    ];

    public static int SlotCount => Defaults.Length * 2;
    public static string Label(int slot) => Defaults[slot / 2].Label;
    private static readonly Buttons[] DefaultButtons = Defaults.SelectMany(d => new[] { d.Primary, d.Alternate }).ToArray();
    private readonly Buttons[] buttons = new Buttons[GameBindings.PlayerCount * SlotCount];
    private readonly string path;

    public PadBindings(string file = null)
    {
        for (int i = 0; i < buttons.Length; i += SlotCount)
            DefaultButtons.CopyTo(buttons, i);
        path = file ?? SettingsFile.PathFor("controller.json");
        var saved = SettingsFile.ReadBindings<Buttons>(path, file == null);
        // A single saved layout belongs to Player 1.
        if (saved == null || (saved.Length != SlotCount && saved.Length != buttons.Length)) return;
        var used = new HashSet<Buttons>();
        for (int i = 0; i < saved.Length; i++)
        {
            if (i % SlotCount == 0) used.Clear();
            if (saved[i] == Buttons.None && !Required(i % SlotCount)) continue;
            if (!PadInput.Supported.Contains(saved[i]) || !used.Add(saved[i])) return;
        }
        saved.CopyTo(buttons, 0);
    }

    private static bool Required(int slot) => slot % 2 == 0 && slot / 2 <= (int)PadAction.Pause;

    public string Reset(int player)
    {
        DefaultButtons.CopyTo(buttons, player * SlotCount);
        return SettingsFile.Save(path, buttons) ? "DEFAULTS RESTORED" : "CHANGED BUT NOT SAVED";
    }

    public string Bind(int player, int slot, Buttons button)
    {
        if (button == Buttons.None && Required(slot)) return "PRIMARY INPUT REQUIRED";
        int start = player * SlotCount;
        int index = start + slot;
        int other = button == Buttons.None ? -1 : Array.IndexOf(buttons, button, start, SlotCount);
        if (other == index) return "";
        if (other >= 0)
        {
            if (buttons[index] == Buttons.None && Required(other - start)) return "IN USE BY " + Label(other - start);
            buttons[other] = buttons[index];
        }
        buttons[index] = button;
        if (!SettingsFile.Save(path, buttons)) return "CHANGED BUT NOT SAVED";
        return other >= 0 ? "SWAPPED WITH " + Label(other - start) : "";
    }

    public bool Held(Buttons down, PadAction action, int player = 0)
    {
        int slot = player * SlotCount + (int)action * 2;
        return (down & (buttons[slot] | buttons[slot + 1])) != 0;
    }

    public float Tilt(PadInput pad, PadAction action, int player = 0)
    {
        int slot = player * SlotCount + (int)action * 2;
        return Math.Max(pad.Tilt(buttons[slot]), pad.Tilt(buttons[slot + 1]));
    }

    public string Hint(PadAction action, int player = 0)
    {
        int slot = (int)action * 2;
        string primary = Name(player, slot);
        return buttons[player * SlotCount + slot + 1] == Buttons.None ? primary : $"{primary} or {Name(player, slot + 1)}";
    }

    public string Name(int player, int slot) => ButtonName(buttons[player * SlotCount + slot]);
    private static string ButtonName(Buttons button) => button switch
    {
        Buttons.LeftTrigger => "LT", Buttons.RightTrigger => "RT",
        Buttons.LeftShoulder => "LB", Buttons.RightShoulder => "RB",
        Buttons.LeftStick => "LS CLICK", Buttons.RightStick => "RS CLICK",
        Buttons.LeftThumbstickUp => "LS UP", Buttons.RightThumbstickUp => "RS UP",
        Buttons.LeftThumbstickDown => "LS DOWN", Buttons.RightThumbstickDown => "RS DOWN",
        Buttons.LeftThumbstickLeft => "LS LEFT", Buttons.RightThumbstickLeft => "RS LEFT",
        Buttons.LeftThumbstickRight => "LS RIGHT", Buttons.RightThumbstickRight => "RS RIGHT",
        Buttons.DPadUp => "PAD UP", Buttons.DPadDown => "PAD DOWN",
        Buttons.DPadLeft => "PAD LEFT", Buttons.DPadRight => "PAD RIGHT",
        _ => button.ToString().ToUpperInvariant()
    };
}

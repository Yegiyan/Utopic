using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Utopic;

internal sealed partial class MainMenu
{
    public GameBindings Bindings { get; } = new();
    public PadBindings ControllerBindings { get; } = new();
    public bool EditingController { get; private set; }
    private int editingPlayer;
    private int BindingCount => EditingController ? PadBindings.SlotCount : GameBindings.SlotCount;
    private int FirstPlayerIndex => SettingsTabs.Length + 2;
    public int FirstBindingIndex => FirstPlayerIndex + GameBindings.PlayerCount;
    private int DeviceIndex => SettingsTabs.Length + (EditingController ? 1 : 0);

    public void SetBindingDevice(bool controller)
    {
        EditingController = controller;
        EndBinding();
    }

    public void SetBindingPlayer(int index)
    {
        editingPlayer = index - FirstPlayerIndex;
        EndBinding();
    }

    public int CycleControlTab(int index, int direction)
    {
        int first = index < FirstPlayerIndex ? SettingsTabs.Length : FirstPlayerIndex;
        int count = index < FirstPlayerIndex ? 2 : GameBindings.PlayerCount;
        return first + (index - first + count + direction) % count;
    }

    public int NextControl(int index, int direction)
    {
        int reset = FirstBindingIndex + BindingCount;
        if (index < SettingsTabs.Length) return direction > 0 ? DeviceIndex : reset + 1;
        if (index < FirstPlayerIndex) return direction > 0 ? FirstPlayerIndex + editingPlayer : SettingsTabs.Length - 1;
        if (index < FirstBindingIndex) return direction > 0 ? FirstBindingIndex : DeviceIndex;
        if (index < FirstBindingIndex + 2 && direction < 0) return FirstPlayerIndex + editingPlayer;
        if (index < reset) return Math.Min(index + 2 * direction, reset);
        if (index == reset && direction < 0) return reset - 2;
        return index == reset + 1 && direction > 0 ? SettingsTabs.Length - 1 : index + direction;
    }

    private int captureSlot = -1;
    public bool CapturingInput => captureSlot >= 0;
    private TimeSpan captureRemaining;
    private string bindingMessage = "";

    public void BeginBinding(int index)
    {
        captureSlot = index - FirstBindingIndex;
        captureRemaining = TimeSpan.FromSeconds(8);
        bindingMessage = "";
    }

    public void EndBinding(Keys? key = null)
    {
        bindingMessage = key.HasValue ? Bindings.Bind(editingPlayer, captureSlot, key.Value) : "";
        captureSlot = -1;
    }

    public void BindButton(Buttons button)
    {
        bindingMessage = ControllerBindings.Bind(editingPlayer, captureSlot, button);
        captureSlot = -1;
    }

    public void AdvanceCapture(TimeSpan elapsed)
    {
        captureRemaining -= elapsed;
        if (captureRemaining <= TimeSpan.Zero) EndBinding();
    }

    public void ResetBindings() => bindingMessage = EditingController
        ? ControllerBindings.Reset(editingPlayer) : Bindings.Reset(editingPlayer);

    private string BindingHint()
    {
        if (CapturingInput)
            return EditingController ? $"ESC / CLICK TO CANCEL ({Math.Ceiling(captureRemaining.TotalSeconds)}s)" : "ESC TO CANCEL";
        if (bindingMessage.Length > 0) return bindingMessage;
        return EditingController ? "A TO BIND   X / DEL TO CLEAR" : "ENTER TO BIND   DEL TO CLEAR";
    }

    private Rectangle ControlBounds(Rectangle panel, int index)
    {
        if (index < FirstPlayerIndex)
            return TabBounds(panel, index - SettingsTabs.Length, 2, 88, 29);
        if (index < FirstBindingIndex)
            return TabBounds(panel, index - FirstPlayerIndex, GameBindings.PlayerCount, 120, 28);
        int slot = index - FirstBindingIndex;
        if (slot == BindingCount)
            return new Rectangle(panel.Right - 108, panel.Top + 400, 94, 32);
        int stride = (panel.Width - 28) / 4;
        int height = EditingController ? 18 : 19;
        return new Rectangle(panel.Right - 14 - (2 - slot % 2) * stride + 2,
            panel.Top + 166 + slot / 2 * height, stride - 2, height - 2);
    }

    private void DrawControl(SpriteBatch batch, Rectangle panel, Rectangle row, int index, bool active, float opacity)
    {
        void Fit(string text, int left, int width, int y, Color color, bool centered = false)
        {
            float length = smallFont.MeasureString(text).X;
            float scale = Math.Min(1, width / length);
            int x = centered ? left + (int)((width - length * scale) / 2) : left;
            y += (int)MathF.Round(smallFont.LineSpacing * (1 - scale) / 2);
            batch.DrawString(smallFont, text, new Vector2(x, y), color, 0, Vector2.Zero,
                scale, SpriteEffects.None, 0);
        }

        if (index < FirstPlayerIndex)
        {
            DrawMenuTab(batch, row, index == SettingsTabs.Length ? "KEYBOARD" : "CONTROLLER", DeviceIndex == index, active);
            return;
        }
        if (index < FirstBindingIndex)
        {
            int player = index - FirstPlayerIndex;
            DrawMenuTab(batch, row, $"PLAYER {player + 1}", player == editingPlayer, active);
            return;
        }
        int slot = index - FirstBindingIndex;
        if (slot == BindingCount)
        {
            Fit(BindingHint(), panel.Left + 16, row.Left - panel.Left - 22, row.Center.Y - 8, HomeAccent * opacity);
            DrawMenuTab(batch, row, "RESET", false, active);
            return;
        }
        if (slot < 2)
        {
            if (slot == 0) Fit("ACTION", panel.Left + 16, row.Left - panel.Left - 20, row.Y - 18, HomeAccent * opacity);
            Fit(slot == 0 ? "PRIMARY" : "ALT", row.X, row.Width, row.Y - 18, HomeAccent * opacity, true);
        }
        int y = row.Center.Y - 8;
        if (slot % 2 == 0)
            Fit(EditingController ? PadBindings.Label(slot) : GameBindings.Label(slot), panel.Left + 16, row.Left - panel.Left - 20, y,
                Text * opacity);

        bool waiting = captureSlot == slot;
        Color fill = waiting ? VictoryGold : active ? new Color(51, 80, 156) : PanelFill;
        batch.Draw(pixel, row, fill);
        string name = EditingController ? ControllerBindings.Name(editingPlayer, slot) : Bindings.KeyName(editingPlayer, slot);
        if (waiting) name = EditingController ? "PRESS / TILT" : "PRESS KEY";
        Fit(name, row.Left + 3, row.Width - 6, y,
            waiting ? PanelFill : active ? VictoryGold : Text, true);
    }
}

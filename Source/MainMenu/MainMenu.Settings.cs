using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Utopic;

internal sealed partial class MainMenu
{
    public MenuAction SettingsPage { get; set; } = MenuAction.Video;
    public int CycleSettingsTab(int direction) =>
        (Array.IndexOf(SettingsTabs, SettingsPage) + SettingsTabs.Length + direction) % SettingsTabs.Length;

    public int MoveSettingsFocus(int index, int direction)
    {
        if (SettingsPage == MenuAction.Controls) return NextControl(index, direction);
        int back = Actions(Screen.Settings).Length - 1;
        if (index < SettingsTabs.Length) return direction > 0 ? SettingsTabs.Length : back;
        if (index == SettingsTabs.Length && direction < 0 || index == back && direction > 0)
            return Array.IndexOf(SettingsTabs, SettingsPage);
        return index + direction;
    }
    private Point Resolution => Layout.Resolution;
    public bool SettingsSaveFailed { get; set; }
    public int ResolutionIndex { get; private set; } = -1;
    public bool ResolutionOpen => ResolutionIndex >= 0;
    private static readonly (Point Size, string Ratio)[] Presets =
    [
        (new(800, 600), "4:3"),
        (new(1024, 768), "4:3"),
        (new(1152, 864), "4:3"),
        (new(1280, 720), "16:9"),
        (new(1280, 800), "16:10"),
        (new(1280, 960), "4:3"),
        (new(1280, 1024), "5:4"),
        (new(1366, 768), "16:9"),
        (new(1600, 900), "16:9"),
        (new(1600, 1200), "4:3"),
        (new(1600, 1280), "5:4"),
        (new(1920, 1080), "16:9"),
        (new(1920, 1200), "16:10"),
        (new(2560, 1440), "16:9"),
        (new(3840, 2160), "16:9")
    ];

    private (Point Size, string Ratio)[] resolutions = Presets;
    private Point nativeResolution;
    private int optionHeight;

    private Rectangle SettingsBounds(Rectangle panel, int index) =>
        index < SettingsTabs.Length ? TabBounds(panel, index, SettingsTabs.Length) :
        SettingsPage == MenuAction.Controls ? ControlBounds(panel, index) :
        new Rectangle(panel.Left + 16, panel.Top + 94 + (index - SettingsTabs.Length) *
            (SettingsPage == MenuAction.Audio ? 66 : 49), panel.Width - 32, 44);

    private Rectangle ResolutionOption(Rectangle row, int index) =>
        new(row.Left + 3, row.Bottom + 1 + index * optionHeight, row.Width - 6, optionHeight);

    public void RefreshNativeResolution()
    {
        var display = device.Adapter.CurrentDisplayMode;
        nativeResolution = DisplayResolution.Preferred(device.Adapter.DeviceName) ?? new Point(display.Width, display.Height);
    }

    public void OpenResolutions(bool fullscreen)
    {
        var display = device.Adapter.CurrentDisplayMode;
        BuildResolutionList(fullscreen, new Point(display.Width, display.Height));
    }

    private void BuildResolutionList(bool fullscreen, Point desktop)
    {
        resolutions = Array.FindAll(Presets, r => fullscreen || r.Size == nativeResolution ||
            (r.Size.X <= desktop.X && r.Size.Y <= desktop.Y));
        if (!Array.Exists(resolutions, r => r.Size == nativeResolution))
        {
            int w = nativeResolution.X, h = nativeResolution.Y;
            int a = w, b = h;
            while (b != 0) (a, b) = (b, a % b);
            resolutions = [.. resolutions, (nativeResolution, $"{w / a}:{h / a}")];
            Array.Sort(resolutions, (x, y) => x.Size.X != y.Size.X
                ? x.Size.X.CompareTo(y.Size.X) : x.Size.Y.CompareTo(y.Size.Y));
        }
        optionHeight = Math.Min(23, 240 / resolutions.Length);
        ResolutionIndex = Math.Max(0, Array.FindIndex(resolutions, r => r.Size == Resolution));
    }

    public void CloseResolutions() => ResolutionIndex = -1;
    public Point HighlightedResolution => resolutions[ResolutionIndex].Size;

    public void MoveResolution(int direction) =>
        ResolutionIndex = (ResolutionIndex + direction + resolutions.Length) % resolutions.Length;

    public bool HoverResolution(int width, Vector2 pointer)
    {
        Rectangle row = ButtonBounds(width, Array.IndexOf(VideoActions, MenuAction.Resolution), Screen.Settings);
        for (int i = 0; i < resolutions.Length; i++)
        {
            if (!ResolutionOption(row, i).Contains(pointer)) continue;
            ResolutionIndex = i;
            return true;
        }
        return false;
    }

    private void DrawSettings(SpriteBatch batch, Rectangle panel, bool fullscreen, GameAudio audio, int highlighted, bool adjusting)
    {
        var actions = Actions(Screen.Settings);
        for (int i = 0; i < actions.Length - 1; i++)
        {
            Rectangle row = SettingsBounds(panel, i);
            float opacity = GuideOpacity(row.Top - panel.Top);
            if (opacity <= 0) continue;
            bool active = i == highlighted;
            MenuAction action = actions[i];
            if (i < SettingsTabs.Length)
                DrawMenuTab(batch, row, action.ToString().ToUpperInvariant(), SettingsPage == action, active);
            else if (SettingsPage == MenuAction.Controls)
                DrawControl(batch, panel, row, i, active, opacity);
            else if (VolumeControl(action) is { } control)
                DrawHomeSlider(batch, row, control.Label, audio[control.Channel] / 100f,
                    $"{audio[control.Channel]}%", active, pressed: active && adjusting);
            else if (action == MenuAction.Resolution)
                DrawResolution(batch, row, active || ResolutionOpen);
            else if (ResolutionOpen) continue;
            else if (action == MenuAction.Fullscreen)
                DrawVideoToggle(batch, row, "FULLSCREEN", fullscreen, active, "F11");
            else if (action == MenuAction.RebelColors)
                DrawVideoToggle(batch, row, "REBEL COLORS", settings.RebelColors, active);
            else if (action == MenuAction.IsometricIslands)
                DrawVideoToggle(batch, row, "ISOMETRIC VIEW", settings.IsometricIslands, active);
            if (opacity < 1) batch.Draw(pixel, row, HomeFace * (1 - opacity));
        }
    }

    private void DrawResolution(SpriteBatch batch, Rectangle row, bool active)
    {
        string Label(Point size) => $"{size.X} x {size.Y}" + (size == nativeResolution ? " (Native)" : "");
        Rectangle face = DrawHomePlate(batch, row, active ? Text : HomeEdge,
            active ? new Color(51, 80, 156) : new Color(24, 38, 90), PanelFill);
        int y = face.Center.Y;
        batch.DrawString(smallFont, "RESOLUTION", new Vector2(row.Left + 12, y - 9),
            active ? VictoryGold : Text, 0, Vector2.Zero, 1.25f, SpriteEffects.None, 0);
        string value = Label(Resolution);
        float valueWidth = smallFont.MeasureString(value).X;
        float available = row.Width - 56 - smallFont.MeasureString("RESOLUTION").X * 1.25f;
        float scale = Math.Min(1, available / valueWidth);
        Vector2 position = Vector2.Round(new Vector2(row.Right - 36 - valueWidth * scale, y - 7 * scale));
        batch.DrawString(smallFont, value, position, Text, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
        for (int i = 0; i < 3; i++)
            batch.Draw(pixel, new Rectangle(row.Right - 25 + i * 2, y + (ResolutionOpen ? 1 - i : i - 1) * 3,
                10 - i * 4, 3), HomeAccent);

        if (!ResolutionOpen) return;
        batch.Draw(pixel, new Rectangle(row.Left, row.Bottom - 2, row.Width, resolutions.Length * optionHeight + 6), HomeEdge);
        for (int i = 0; i < resolutions.Length; i++)
        {
            var (size, ratio) = resolutions[i];
            Rectangle option = ResolutionOption(row, i);
            bool focused = ResolutionIndex == i;
            batch.Draw(pixel, option, focused ? new Color(51, 80, 156) : PanelFill);
            int top = option.Center.Y - 7;
            batch.DrawString(smallFont, Label(size), new Vector2(option.Left + 12, top),
                size == Resolution ? VictoryGold : Text);
            batch.DrawString(smallFont, ratio, new Vector2(option.Right - 12 - smallFont.MeasureString(ratio).X, top),
                focused ? Muted : new Color(139, 150, 185));
        }
    }
}

using System;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;

namespace Utopic;

internal static class DisplayResolution
{
    public static void CenterWindow(nint window)
    {
        const uint nearestMonitor = 2;
        nint monitor = MonitorFromWindow(window, nearestMonitor);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info) || !GetWindowRect(window, out var bounds)) return;

        // Center the outer frame on the monitor, keeping it clear of the taskbar when possible.
        static int Center(int start, int end, int workStart, int workEnd, int size) =>
            Math.Clamp(start + (end - start - size) / 2, workStart, Math.Max(workStart, workEnd - size));

        int x = Center(info.Screen.Left, info.Screen.Right, info.Work.Left, info.Work.Right, bounds.Right - bounds.Left);
        int y = Center(info.Screen.Top, info.Screen.Bottom, info.Work.Top, info.Work.Bottom, bounds.Bottom - bounds.Top);
        const uint noSize = 1, noZOrder = 4, noActivate = 16;
        SetWindowPos(window, 0, x, y, 0, 0, noSize | noZOrder | noActivate);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Screen, Work;
        public uint Flags;
    }
    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Rect bounds);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    // Query the monitor's preferred timing independently of the current desktop mode.
    public static Point? Preferred(string deviceName)
    {
        if (!OperatingSystem.IsWindows()) return null;
        const uint activePaths = 2;
        if (GetDisplayConfigBufferSizes(activePaths, out uint count, out uint modes) != 0) return null;
        var paths = new DisplayPath[count];
        if (QueryDisplayConfig(activePaths, ref count, paths, ref modes, new Mode[modes], 0) != 0) return null;
        for (int i = 0; i < count; i++)
        {
            var path = paths[i];
            if (count > 1)
            {
                var source = new SourceName { Header = new(1, Marshal.SizeOf<SourceName>(), path.Source) };
                if (GetSourceName(ref source) != 0 ||
                    !string.Equals(source.Name, deviceName, StringComparison.OrdinalIgnoreCase)) continue;
            }
            var preferred = new PreferredMode { Header = new(3, Marshal.SizeOf<PreferredMode>(), path.Target) };
            if (GetPreferredMode(ref preferred) == 0 && preferred.Width > 0 && preferred.Height > 0)
                return new Point(preferred.Width, preferred.Height);
        }
        return null;
    }

    // Only the endpoint IDs and preferred dimensions are needed from the Win32
    // DISPLAYCONFIG records. Reserve the full native sizes for the unused fields.
    [StructLayout(LayoutKind.Sequential)]
    private struct Endpoint { public uint AdapterLow, AdapterHigh, Id; }
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct DisplayPath
    {
        [FieldOffset(0)] public Endpoint Source;
        [FieldOffset(20)] public Endpoint Target;
    }
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct Mode { }
    [StructLayout(LayoutKind.Sequential)]
    private struct Header(int type, int size, Endpoint endpoint)
    {
        public int Type = type, Size = size;
        public Endpoint Endpoint = endpoint;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SourceName
    {
        public Header Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
    }
    [StructLayout(LayoutKind.Sequential, Size = 80)]
    private struct PreferredMode
    {
        public Header Header;
        public int Width, Height;
    }
    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint count, [Out] DisplayPath[] paths,
        ref uint modeCount, [Out] Mode[] modes, nint topology);
    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static extern int GetSourceName(ref SourceName source);
    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static extern int GetPreferredMode(ref PreferredMode mode);
}

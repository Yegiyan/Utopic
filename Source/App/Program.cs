using System;
using System.Runtime.InteropServices;

if (Utopic.UpdateInstaller.TryInstall(args)) return;

if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 15063))
{
    // A DLL launch inherits the host's DPI settings instead of Utopic.exe's manifest.
    var perMonitorV2 = new IntPtr(-4);
    if (!SetProcessDpiAwarenessContext(perMonitorV2))
        SetThreadDpiAwarenessContext(perMonitorV2);
}

using var game = new Utopic.Utopic();
game.Run();

[DllImport("user32.dll")]
static extern bool SetProcessDpiAwarenessContext(IntPtr context);

[DllImport("user32.dll")]
static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

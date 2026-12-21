using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Utopic;

internal static class ClipboardText
{
    private const uint UnicodeText = 13, MovableMemory = 2;
    private static readonly nint MessageOnlyWindow = -3;

    public static string Read()
    {
        if (!OperatingSystem.IsWindows()) return RunClipboardTool(null);
        if (!TryOpen(0)) return null;
        try
        {
            nint data = GetClipboardData(UnicodeText);
            if (data == 0) return null;
            nint text = GlobalLock(data);
            if (text == 0) return null;
            try { return Marshal.PtrToStringUni(text); }
            finally { GlobalUnlock(data); }
        }
        finally { CloseClipboard(); }
    }

    public static bool Write(string text)
    {
        if (!OperatingSystem.IsWindows())
        {
            return RunClipboardTool(text) != null;
        }

        // The rendering backend's window handle can be an opaque pointer instead of an HWND.
        nint window = GetActiveWindow();
        nint temporaryWindow = 0;
        if (window == 0)
            window = temporaryWindow = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 0, 0, MessageOnlyWindow, 0, 0, 0);

        try
        {
            return window != 0 && TryOpen(window) && WriteOpenClipboard(text);
        }
        finally
        {
            if (temporaryWindow != 0) DestroyWindow(temporaryWindow);
        }
    }

    private static bool WriteOpenClipboard(string text)
    {
        nint data = 0;
        try
        {
            char[] contents = (text + '\0').ToCharArray();
            data = GlobalAlloc(MovableMemory, (nuint)(contents.Length * sizeof(char)));
            if (data == 0) return false;
            nint destination = GlobalLock(data);
            if (destination == 0) return false;
            try { Marshal.Copy(contents, 0, destination, contents.Length); }
            finally { GlobalUnlock(data); }
            if (!EmptyClipboard() || SetClipboardData(UnicodeText, data) == 0)
                return false;
            data = 0; // Ownership transferred to the clipboard.
            return true;
        }
        finally
        {
            if (data != 0) GlobalFree(data);
            CloseClipboard();
        }
    }

    private static bool TryOpen(nint window)
    {
        if (OpenClipboard(window)) return true;
        for (int retry = 0; retry < 4; retry++)
        {
            Thread.Sleep(5);
            if (OpenClipboard(window)) return true;
        }
        return false;
    }

    private static string RunClipboardTool(string text)
    {
        bool paste = text == null;
        if (OperatingSystem.IsMacOS())
            return Run(paste ? "pbpaste" : "pbcopy", "", text);
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            string result = Run(paste ? "wl-paste" : "wl-copy", paste ? "--no-newline" : "", text);
            if (result != null) return result;
        }
        return Run("xclip", paste ? "-selection clipboard -out" : "-selection clipboard -in", text);
    }

    private static string Run(string tool, string arguments, string text)
    {
        bool paste = text == null;
        var options = new ProcessStartInfo(tool, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = !paste,
            RedirectStandardOutput = paste
        };
        try
        {
            using var process = Process.Start(options);
            var output = paste ? process.StandardOutput.ReadToEndAsync() : null;
            if (!paste)
            {
                process.StandardInput.Write(text);
                process.StandardInput.Close();
            }
            if (process.WaitForExit(500) && process.ExitCode == 0)
                return output == null ? "" : output.WaitAsync(TimeSpan.FromMilliseconds(500)).GetAwaiter().GetResult();
        }
        catch (Win32Exception) { }
        catch (System.IO.IOException) { }
        catch (TimeoutException) { }
        return null;
    }

    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint window);
    [DllImport("user32.dll")] private static extern nint GetActiveWindow();
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateWindowExW(uint extendedStyle, string className, string windowName,
        uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint memory);
    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint memory);
}

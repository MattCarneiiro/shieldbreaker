using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ShieldBreaker.Host;

/// <summary>
/// Reads which process owns the window in front on the PC's interactive desktop. Only a process name leaves this
/// class. Window titles can hold private text such as document names or messages, so the Host never reads them.
/// </summary>
internal static class ForegroundWindow
{
    /// <summary>
    /// The foreground process name without ".exe", or null when Windows reports no window in front
    /// or its process exited before it could be read.
    /// </summary>
    internal static string? ProcessName()
    {
        if (!OperatingSystem.IsWindows()) return null;
        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out uint id) == 0 || id is 0 or > int.MaxValue)
            return null;
        try
        {
            using var process = Process.GetProcessById((int)id);
            return process.ProcessName;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Process names on Windows ignore case, so "notepad" matches the Notepad process.</summary>
    internal static bool Matches(string? current, string name) =>
        current is not null && string.Equals(current, name, StringComparison.OrdinalIgnoreCase);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}

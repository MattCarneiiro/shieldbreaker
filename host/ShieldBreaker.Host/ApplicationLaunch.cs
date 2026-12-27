using System.ComponentModel;
using System.Diagnostics;

namespace ShieldBreaker.Host;

internal enum DesktopApplication
{
    Notepad,
    Calculator
}

internal static class ApplicationLaunch
{
    internal const string NotepadId = "app.notepad";
    internal const string CalculatorId = "app.calculator";

    internal static bool TryStart(DesktopApplication application) =>
        OperatingSystem.IsWindows() && TryStart(application, Environment.SystemDirectory, Start);

    internal static bool TryStart(DesktopApplication application, string systemDirectory, Func<ProcessStartInfo, bool> start)
    {
        string? executable = application switch
        {
            DesktopApplication.Notepad => "notepad.exe",
            DesktopApplication.Calculator => "calc.exe",
            _ => null
        };
        if (executable is null || !Path.IsPathFullyQualified(systemDirectory)) return false;

        var info = new ProcessStartInfo
        {
            FileName = Path.Combine(systemDirectory, executable),
            WorkingDirectory = systemDirectory,
            UseShellExecute = false
        };
        try
        {
            return start(info);
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    private static bool Start(ProcessStartInfo info)
    {
        using var process = Process.Start(info);
        return process is not null;
    }
}

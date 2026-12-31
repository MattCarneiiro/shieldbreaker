using System.Runtime.InteropServices;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Desktop;

internal static class Program
{
    private const string InstanceName = @"Local\ShieldBreaker.Desktop";

    [STAThread]
    private static void Main(string[] args)
    {
        bool background = args is [StartupSwitch.Background];
        // Windows lets a program in front only if the one that has the input allows it.
        using var instance = SingleInstance.Acquire(InstanceName, askToShow: !background,
            () => AllowSetForegroundWindow(-1));
        if (instance is null) return;
        ApplicationConfiguration.Initialize();
        // For the parts that Windows draws, such as scroll bars. A contrast theme still wins.
        Application.SetColorMode(SystemColorMode.Dark);
        var log = new LogBuffer();
        var host = new DesktopHost(DesktopEnvironment.ForWindows(), log);
        var startup = new StartupSwitch(new UserRunKey(), Environment.ProcessPath!);
        try
        {
            startup.Refresh();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or System.Security.SecurityException)
        {
            log.WriteLine("The entry that starts ShieldBreaker with Windows could not be checked.");
        }
        using var application = new TrayApplication(host, startup, log, instance, showWindow: !background);
        Application.Run(application);
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}

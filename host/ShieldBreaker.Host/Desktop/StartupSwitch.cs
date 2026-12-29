using System.Runtime.Versioning;
using Microsoft.Win32;

namespace ShieldBreaker.Host.Desktop;

/// <summary>The one entry of this program in the Run key of the current user.</summary>
internal interface IRunKey
{
    string? Read();
    void Write(string command);
    void Delete();
}

[SupportedOSPlatform("windows")]
internal sealed class UserRunKey : IRunKey
{
    private const string Path = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "ShieldBreaker";

    public string? Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Path);
        return key?.GetValue(Name) as string;
    }

    public void Write(string command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Path);
        key.SetValue(Name, command, RegistryValueKind.String);
    }

    public void Delete()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Path, writable: true);
        key?.DeleteValue(Name, throwOnMissingValue: false);
    }
}

/// <summary>Start with Windows. It is off until the owner turns it on, and it needs no administrator.</summary>
internal sealed class StartupSwitch(IRunKey key, string executable)
{
    /// <summary>The argument of a start at sign-in, which shows only the icon.</summary>
    internal const string Background = "--background";

    // Quoted, so that a space in the path can't start another program.
    internal string Command => $"\"{executable}\" {Background}";

    internal bool Enabled => key.Read() is not null;

    internal void Set(bool enabled)
    {
        if (enabled) key.Write(Command);
        else key.Delete();
    }

    /// <summary>Points an entry of an older folder at this program, after a new version was unpacked.</summary>
    internal void Refresh()
    {
        if (key.Read() is { } current && current != Command) key.Write(Command);
    }
}

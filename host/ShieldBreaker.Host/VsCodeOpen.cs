using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>
/// Opens the session's selected project in VS Code. The tablet sends no name, path or argument, and only the two
/// standard install locations are used, so nothing on PATH or in the project can stand in for the executable.
/// VS Code's Workspace Trust stays in charge of what the folder may run.
/// </summary>
internal sealed class VsCodeOpen(IReadOnlyList<string> executables, Func<string, bool> fileExists,
    Action<ProcessStartInfo> start) : IDevRequest
{
    private static readonly DevPermission Grant = new("vscode.open", "Open the selected project in VS Code.");

    public string Type => "vscode_open";
    public DevPermission? Permission => Grant;

    internal static VsCodeOpen CreateForWindows() => new(Locations(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)), File.Exists, Start);

    /// <summary>The per-user install first, then the system one. An unknown base folder is left out.</summary>
    internal static string[] Locations(string localAppData, string programFiles) =>
    [
        .. new[] { (localAppData, "Programs"), (programFiles, "") }
            .Where(location => Path.IsPathFullyQualified(location.Item1))
            .Select(location => Path.Combine(location.Item1, location.Item2, "Microsoft VS Code", "Code.exe"))
    ];

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project)
            return new("no_project", Log: "Tablet vscode_open: no project is selected.");
        if (executables.FirstOrDefault(fileExists) is not { } code)
            return new("vscode_unavailable", Log: "Tablet vscode_open: VS Code was not found.");
        try
        {
            start(StartInfo(code, project.Path));
        }
        catch (Exception error) when (error is Win32Exception or IOException or InvalidOperationException)
        {
            return new("failed", Log: $"Tablet vscode_open: Windows did not start VS Code for {project.Name}.");
        }
        return new("opened", new { project = project.Name }, $"Tablet vscode_open: opened {project.Name}.");
    }

    internal static ProcessStartInfo StartInfo(string code, string folder)
    {
        var info = new ProcessStartInfo(code) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(code)! };
        // A Host started from a VS Code terminal inherits variables that would change how the new process runs.
        foreach (var key in info.Environment.Keys.Where(key => key.StartsWith("VSCODE_", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("ELECTRON_RUN_AS_NODE", StringComparison.OrdinalIgnoreCase)).ToArray())
            info.Environment.Remove(key);
        // Without this, VS Code attaches to the Host console and writes log lines with local paths into it.
        info.Environment["ELECTRON_NO_ATTACH_CONSOLE"] = "1";
        info.ArgumentList.Add(folder);
        return info;
    }

    /// <summary>Starts VS Code and releases the handle without waiting for it.</summary>
    private static void Start(ProcessStartInfo info)
    {
        using var process = Process.Start(info) ?? throw new IOException("VS Code did not start.");
    }
}

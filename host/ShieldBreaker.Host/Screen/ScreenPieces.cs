namespace ShieldBreaker.Host;

/// <summary>
/// The IDs of the pieces. An action is <c>action:</c> with its ID, and a program is <c>program:</c> with its ID in
/// the list of programs. The tablet has the same fixed list in ScreenPieces.kt.
/// </summary>
internal static class ScreenPieces
{
    internal const string Action = "action:";
    internal const string Program = "program:";

    /// <summary>Lets the tablet open the programs on its screen, and no other one.</summary>
    internal static DevPermission OpenPermission { get; } = new("app.screen", "Open the programs that are on the screen.");

    /// <summary>Tools and live pieces. The names are those of the Windows program; the tablet has its own.</summary>
    internal static IReadOnlyList<ScreenOption> Fixed { get; } =
    [
        new("tool:volume", "Volume", "Sound", ["media.level"]),
        new("tool:input", "Mouse and keyboard", "This PC", ["input.keyboard", "input.mouse"]),
        new("tool:programs", "All programs", "Programs", ["app.open"]),
        new("tool:changes", "Review code", "Code", ["git.diff"]),
        new("tool:agents", "Agents", "Code", ["agent.approve", "agent.cancel", "agent.prompt", "agent.read"]),
        new("tool:project", "Project", "Code", []),
        new("tool:vscode", "Open project in VS Code", "Code", ["vscode.open"]),
        new("tool:tests", "Tests", "Code", ["test.run"]),
        new("tool:builds", "Builds", "Code", ["build.run"]),
        new("tool:tasks", "Tasks", "Code", ["task.run"]),
        new("tool:logs", "Output of the last run", "Code", ["log.read"]),
        new("tool:servers", "Local servers", "Code", []),
        new("tool:docker", "Docker", "Code", ["docker.control", "docker.read"]),
        new("tool:wsl", "WSL", "Code", ["wsl.open", "wsl.read"]),
        new("live:clock", "Clock", "Live", []),
        new("live:connection", "Connection", "Live", []),
        new("live:uptime", "Host uptime", "Live", []),
        new("live:pc", "State of the PC", "Live", ["pc.status"]),
    ];
}

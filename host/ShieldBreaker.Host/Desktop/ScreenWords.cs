using System.Globalization;

namespace ShieldBreaker.Host.Desktop;

/// <summary>What the editor says and draws about a piece.</summary>
internal static class ScreenWords
{
    private const string Programs = "Programs";

    /// <summary>The icon of design/shapes.json for a piece.</summary>
    internal static string Glyph(string id, string name) => id switch
    {
        "tool:volume" => "volume",
        "tool:input" => "mouse",
        "tool:programs" => "programs",
        "tool:changes" => "git",
        "tool:agents" => "agent",
        "tool:project" => "project",
        "tool:vscode" => "code",
        "tool:tests" => "test",
        "tool:builds" => "build",
        "tool:tasks" => "run",
        "tool:logs" => "log",
        "tool:servers" => "server",
        "tool:docker" => "docker",
        "tool:wsl" => "linux",
        "live:clock" => "clock",
        "live:connection" => "link",
        "live:uptime" => "refresh",
        "live:pc" => "status",
        "action:media.playpause" => "play",
        "action:media.next" => "next",
        "action:media.previous" => "previous",
        "action:media.mute" => "mute",
        "action:media.volumeup" => "volume_up",
        "action:media.volumedown" => "volume_down",
        "action:pc.lock" => "lock",
        "action:pc.desktop" => "desktop",
        "action:pc.taskview" => "taskview",
        "action:pc.screenshot" => "screenshot",
        "action:pc.sleep" => "sleep",
        "action:keyboard.find" => "find",
        "action:keyboard.selectall" => "check",
        "action:app.notepad" => "note",
        "action:app.calculator" => "calc",
        _ when id.StartsWith("action:open.", StringComparison.Ordinal) => "folder",
        _ when id.StartsWith("action:script.", StringComparison.Ordinal) => "script",
        _ when id.StartsWith("action:macro.", StringComparison.Ordinal) => "macro",
        _ when id.StartsWith(ScreenPieces.Program, StringComparison.Ordinal) =>
            name.Contains("Code", StringComparison.Ordinal) ? "code" : "programs",
        _ => "page"
    };

    /// <summary>
    /// What a piece allows, in plain words. A permission without a text here takes the description of the Host.
    /// </summary>
    internal static string Allows(IReadOnlyList<string> permissions, Func<string, string?> describe)
    {
        if (permissions.Count == 0) return "Needs no permission.";
        string[] words = [.. permissions.Select(id => Phrase(id) ?? describe(id)?.TrimEnd('.') ?? id).Distinct()];
        return "Allows: " + string.Join("; ", words.Select((text, i) => i == 0 ? text : Lower(text))) + ".";
    }

    /// <summary>
    /// True when one of the permissions can do damage or show private text. A program that the owner puts on the screen
    /// opens only itself, so it is not marked.
    /// </summary>
    internal static bool Risky(IReadOnlyList<string> permissions) =>
        permissions.Any(id => id != ScreenPieces.OpenPermission.Id && GrantRisk.Warning(id).Length > 0);

    private static string Lower(string text) =>
        text.Length > 1 && char.IsUpper(text[0]) && char.IsLower(text[1]) ? char.ToLowerInvariant(text[0]) + text[1..] : text;

    private static string? Phrase(string id) => id switch
    {
        "app.screen" => "Open this program",
        "app.open" => "Start any program of the Start menu",
        "media.level" => "Set the volume of the PC",
        "media.playpause" or "media.next" or "media.previous" or "media.mute" or "media.volumeup"
            or "media.volumedown" => "Press a media key",
        "input.mouse" => "Click in any program",
        "input.keyboard" => "Type in any program",
        "pc.lock" => "Lock this PC",
        "pc.sleep" => "Put this PC to sleep",
        "pc.screenshot" => "Save a picture of your screen",
        "pc.desktop" => "Show the desktop",
        "pc.taskview" => "Show all windows",
        "pc.status" => "Read processor, memory and disk",
        "keyboard.selectall" => "Press Ctrl+A",
        "keyboard.find" => "Press Ctrl+F",
        "app.notepad" => "Open Notepad",
        "app.calculator" => "Open Calculator",
        "git.diff" => "Show the content of your files",
        "vscode.open" => "Open a project in VS Code",
        "test.run" => "Run tests of a project",
        "build.run" => "Run builds of a project",
        "task.run" => "Run tasks of a project",
        "log.read" => "Show the output of your tasks",
        "docker.read" => "Show your containers",
        "docker.control" => "Start and stop containers",
        "wsl.read" => "Show your Linux systems",
        "wsl.open" => "Open a Linux terminal",
        "agent.read" => "Show conversations of agents",
        "agent.prompt" => "Give agents work",
        "agent.approve" => "Allow what an agent asks",
        "agent.cancel" => "Stop agents",
        _ => null
    };

    /// <summary>
    /// The pieces whose name or group has the text, without regard to case or accents, in groups. Programs come last,
    /// because there are many of them.
    /// </summary>
    internal static IReadOnlyList<IGrouping<string, ScreenOption>> Find(IReadOnlyList<ScreenOption> options, string text)
    {
        text = text.Trim();
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        bool Holds(string value) =>
            compare.IndexOf(value, text, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        return [.. options.Where(option => text.Length == 0 || Holds(option.Name) || Holds(option.Group))
            .GroupBy(option => option.Group)
            .OrderBy(group => group.Key == Programs ? 1 : 0)];
    }
}

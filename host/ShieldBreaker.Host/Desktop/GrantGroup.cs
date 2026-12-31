namespace ShieldBreaker.Host.Desktop;

/// <summary>
/// Where the window shows a grant. Related grants stay together, with an icon of design/shapes.json. A new kind of
/// grant is never hidden: it goes to the last group until it gets a place here.
/// </summary>
internal sealed record GrantGroup(string Title, string Glyph)
{
    private static readonly GrantGroup Media = new("Media", "control");
    private static readonly GrantGroup Apps = new("Apps and keys", "pc");
    private static readonly GrantGroup Input = new("Mouse and keyboard", "mouse");
    private static readonly GrantGroup Pc = new("This PC", "pc");
    private static readonly GrantGroup Files = new("Files, scripts and macros", "folder");
    private static readonly GrantGroup Projects = new("Projects", "project");
    private static readonly GrantGroup Agents = new("Agents", "agent");
    private static readonly GrantGroup Systems = new("Docker and WSL", "docker");
    private static readonly GrantGroup Other = new("Tests of the connection", "counter");

    /// <summary>The order in the window.</summary>
    internal static IReadOnlyList<GrantGroup> All { get; } = [Media, Input, Apps, Pc, Files, Projects, Agents, Systems, Other];

    internal static GrantGroup Of(string id) => id[..Math.Max(0, id.IndexOf('.'))] switch
    {
        "media" => Media,
        "keyboard" or "app" => Apps,
        "input" => Input,
        "pc" => Pc,
        "open" or "script" or "macro" => Files,
        "git" or "vscode" or "task" or "test" or "build" or "log" => Projects,
        "agent" => Agents,
        "docker" or "wsl" => Systems,
        _ => Other
    };
}

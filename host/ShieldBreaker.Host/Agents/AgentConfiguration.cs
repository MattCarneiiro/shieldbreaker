using System.Text.Json;

namespace ShieldBreaker.Host;

internal sealed record AgentConfiguration(IReadOnlyList<AgentDefinition> Agents, IReadOnlyList<string> Warnings)
{
    internal const int MaxAgents = 4;
    internal const int MaxConfigurationBytes = 16 * 1024;
    internal const string FileName = "agents.json";

    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false, MaxDepth = 3 };

    internal static string Wire(AgentKind kind) => kind switch
    {
        AgentKind.Codex => "codex",
        AgentKind.ClaudeCode => "claude_code",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal static string Wire(AgentAccess access) => access switch
    {
        AgentAccess.Read => "read",
        AgentAccess.Write => "write",
        _ => throw new ArgumentOutOfRangeException(nameof(access))
    };

    internal static string DefaultPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShieldBreaker", FileName);

    /// <summary>Checks the program. The hub repeats this before each start.</summary>
    internal static bool CheckProgram(string program, Func<string, bool> fileExists) =>
        TargetLaunch.Canonical(program) is not null &&
        Path.GetExtension(program).Equals(".exe", StringComparison.OrdinalIgnoreCase) && fileExists(program);

    /// <summary>Reads the owner's list once at startup. Problems skip entries but never stop the Host.</summary>
    internal static AgentConfiguration Load(string file, Func<string, bool> fileExists)
    {
        var agents = new List<AgentDefinition>();
        var warnings = new List<string>();
        try
        {
            if (!File.Exists(file)) return new(agents, warnings);
            if (new FileInfo(file).Length > MaxConfigurationBytes)
                return new(agents, ["Agents ignored: the file is larger than 16 KB."]);
            using var document = JsonDocument.Parse(TargetLaunch.ReadJson(file), Options);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2 ||
                !root.TryGetProperty("version", out var version) || version.GetRawText() != "1" ||
                !root.TryGetProperty("agents", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return new(agents, ["Agents ignored: expected version 1 and an agents list."]);
            }
            int position = 0;
            foreach (var entry in list.EnumerateArray())
            {
                position++;
                if (agents.Count == MaxAgents)
                {
                    warnings.Add($"Skipped agent {position}: at most {MaxAgents} agents are allowed.");
                    continue;
                }
                if (entry.ValueKind != JsonValueKind.Object || entry.EnumerateObject().Count() != 4 ||
                    Text(entry, "name") is not { } name || Text(entry, "kind") is not { } kindName ||
                    Text(entry, "program") is not { } program || Text(entry, "access") is not { } accessName)
                {
                    warnings.Add($"Skipped agent {position}: each entry needs only a name, kind, program and access.");
                    continue;
                }
                if (!WorkspaceRegistry.IsName(name))
                {
                    warnings.Add($"Skipped agent {position}: use a name of 1 to {WorkspaceRegistry.MaxNameLength} " +
                        "letters, digits, single spaces, dots, hyphens or underscores that starts with a letter or digit.");
                    continue;
                }
                if (agents.Any(agent => string.Equals(agent.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    warnings.Add($"Skipped agent {position}: an agent named {name} already exists.");
                    continue;
                }
                var kinds = Enum.GetValues<AgentKind>().Where(kind => Wire(kind) == kindName).ToArray();
                var accesses = Enum.GetValues<AgentAccess>().Where(access => Wire(access) == accessName).ToArray();
                if (kinds.Length != 1 || accesses.Length != 1)
                {
                    warnings.Add($"Skipped agent {name}: the kind must be " +
                        $"{string.Join(" or ", Enum.GetValues<AgentKind>().Select(Wire))}, and the access " +
                        $"{string.Join(" or ", Enum.GetValues<AgentAccess>().Select(Wire))}.");
                    continue;
                }
                if (!CheckProgram(program, fileExists))
                {
                    warnings.Add($"Skipped agent {name}: use an existing local .exe path.");
                    continue;
                }
                agents.Add(new(name, kinds[0], program, accesses[0]));
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException
            or InvalidOperationException)
        {
            agents.Clear();
            warnings.Add("Agents ignored: the file could not be read as JSON.");
        }
        return new(agents, warnings);
    }

    private static string? Text(JsonElement entry, string key) =>
        entry.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;
}

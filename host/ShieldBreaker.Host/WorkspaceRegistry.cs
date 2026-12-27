using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>A developer folder that the PC owner registered by name. The path never leaves the Host.</summary>
internal sealed record Workspace(string Name, string Path);

internal sealed record WorkspaceConfiguration(WorkspaceRegistry Registry, IReadOnlyList<string> Warnings);

/// <summary>
/// Holds the workspaces loaded at startup. Later developer features look a workspace up by name and check
/// its folder again before they use it, because the file system can change after the Host starts.
/// </summary>
internal sealed class WorkspaceRegistry
{
    internal const int MaxWorkspaces = 8;
    internal const int MaxNameLength = 32;
    internal const int MaxConfigurationBytes = 16 * 1024;
    internal const string FileName = "workspaces.json";

    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false, MaxDepth = 3 };

    internal static readonly WorkspaceRegistry Empty = new([]);

    private readonly IReadOnlyList<Workspace> workspaces;

    internal WorkspaceRegistry(IReadOnlyList<Workspace> workspaces) => this.workspaces = workspaces;

    /// <summary>Workspaces in the order of the configuration file.</summary>
    internal IReadOnlyList<Workspace> All => workspaces;

    /// <summary>Finds a workspace by its exact name, ignoring case. Returns null for an unknown name.</summary>
    internal Workspace? Find(string name) =>
        workspaces.FirstOrDefault(workspace => string.Equals(workspace.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Checks the folder again. Callers use this before every operation on a workspace.</summary>
    internal static bool IsAvailable(Workspace workspace, Func<string, bool> folderExists) =>
        CheckPath(workspace.Path, folderExists) is { } path &&
        string.Equals(path, workspace.Path, StringComparison.OrdinalIgnoreCase);

    internal static string DefaultPath() => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShieldBreaker", FileName);

    /// <summary>Reads the owner's list once at startup. Problems skip entries but never stop the Host.</summary>
    internal static WorkspaceConfiguration Load(string file, Func<string, bool> folderExists)
    {
        var warnings = new List<string>();
        var loaded = new List<Workspace>();
        try
        {
            if (!File.Exists(file)) return new(Empty, warnings);
            if (new FileInfo(file).Length > MaxConfigurationBytes)
                return new(Empty, ["Workspaces ignored: the file is larger than 16 KB."]);
            using var document = JsonDocument.Parse(TargetLaunch.ReadJson(file), Options);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2 ||
                !root.TryGetProperty("version", out var version) || version.GetRawText() != "1" ||
                !root.TryGetProperty("workspaces", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return new(Empty, ["Workspaces ignored: expected version 1 and a workspaces list."]);
            }
            int position = 0;
            foreach (var entry in list.EnumerateArray())
            {
                position++;
                if (loaded.Count == MaxWorkspaces)
                {
                    warnings.Add($"Skipped workspace {position}: at most {MaxWorkspaces} workspaces are allowed.");
                    continue;
                }
                if (entry.ValueKind != JsonValueKind.Object || entry.EnumerateObject().Count() != 2 ||
                    !entry.TryGetProperty("name", out var nameField) || nameField.ValueKind != JsonValueKind.String ||
                    !entry.TryGetProperty("path", out var pathField) || pathField.ValueKind != JsonValueKind.String)
                {
                    warnings.Add($"Skipped workspace {position}: each entry needs only a name and a path.");
                    continue;
                }
                string name = nameField.GetString()!;
                if (!IsName(name))
                {
                    warnings.Add($"Skipped workspace {position}: use a name of 1 to {MaxNameLength} letters, " +
                        "digits, single spaces, dots, hyphens or underscores that starts with a letter or digit.");
                    continue;
                }
                if (loaded.Any(workspace => string.Equals(workspace.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    warnings.Add($"Skipped workspace {position}: the name {name} is listed more than once.");
                    continue;
                }
                if (CheckPath(pathField.GetString()!, folderExists) is not { } path)
                {
                    warnings.Add($"Skipped workspace {name}: use an existing local folder that is not a drive root.");
                    continue;
                }
                if (loaded.Any(workspace => string.Equals(workspace.Path, path, StringComparison.OrdinalIgnoreCase)))
                {
                    warnings.Add($"Skipped workspace {name}: its folder is already registered.");
                    continue;
                }
                loaded.Add(new Workspace(name, path));
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException
            or InvalidOperationException)
        {
            loaded.Clear();
            warnings.Add("Workspaces ignored: the file could not be read as JSON.");
        }
        return new(new WorkspaceRegistry(loaded), warnings);
    }

    /// <summary>Accepts short display names that are safe to print and to send in a later protocol message.</summary>
    internal static bool IsName(string name) =>
        name.Length is >= 1 and <= MaxNameLength && char.IsLetterOrDigit(name[0]) && name[^1] != ' ' &&
        !name.Contains("  ", StringComparison.Ordinal) &&
        name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '.' or '-' or '_');

    /// <summary>
    /// Returns the folder without a trailing separator when the input is an absolute, local, canonical path
    /// to an existing folder below a drive root.
    /// </summary>
    internal static string? CheckPath(string path, Func<string, bool> folderExists)
    {
        if (TargetLaunch.Canonical(path) is not { } full) return null;
        string trimmed = System.IO.Path.TrimEndingDirectorySeparator(full);
        // A drive root would hand every later developer feature the whole drive.
        if (System.IO.Path.GetPathRoot(trimmed) is not { } driveRoot ||
            System.IO.Path.TrimEndingDirectorySeparator(driveRoot).Length >= trimmed.Length)
        {
            return null;
        }
        return folderExists(trimmed) ? trimmed : null;
    }
}

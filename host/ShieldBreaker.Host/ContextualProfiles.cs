using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

internal sealed record ProfileConfiguration(ContextualProfiles Profiles, IReadOnlyList<string> Warnings);

/// <summary>Maps Windows process names to the page names the owner elects to share.</summary>
internal sealed class ContextualProfiles(IReadOnlyDictionary<string, string> rules)
{
    internal const string FileName = "profiles.json";
    private const int MaxRules = 16;
    private const int MaxBytes = 8 * 1024;
    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false, MaxDepth = 3 };
    private static readonly Regex ProcessName = new(@"\A[A-Za-z0-9][A-Za-z0-9 ._-]{0,63}\z");
    private static readonly Regex ProfileName = new(@"\A[\p{L}\p{N}][\p{L}\p{M}\p{N} ._-]{0,31}\z");

    internal int Count => rules.Count;

    internal static string DefaultPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShieldBreaker", FileName);

    internal string? Resolve(Func<string?> foreground) =>
        rules.Count != 0 && foreground() is { } process && rules.TryGetValue(process, out var profile) ? profile : null;

    internal static ProfileConfiguration Load(string file)
    {
        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();
        try
        {
            if (!File.Exists(file)) return new(new(entries), warnings);
            if (new FileInfo(file).Length > MaxBytes) return Empty("Profiles ignored: configuration exceeds 8 KB.");
            using var document = JsonDocument.Parse(TargetLaunch.ReadJson(file), Options);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2 ||
                !root.TryGetProperty("version", out var version) || version.GetRawText() != "1" ||
                !root.TryGetProperty("profiles", out var profiles) || profiles.ValueKind != JsonValueKind.Array)
                return Empty("Profiles ignored: expected version 1 and a profiles list.");

            int position = 0;
            foreach (var item in profiles.EnumerateArray())
            {
                position++;
                if (entries.Count == MaxRules)
                {
                    warnings.Add("Remaining profiles ignored: at most 16 rules are allowed.");
                    break;
                }
                if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Count() != 2 ||
                    !item.TryGetProperty("process", out var processField) || processField.ValueKind != JsonValueKind.String ||
                    !item.TryGetProperty("profile", out var profileField) || profileField.ValueKind != JsonValueKind.String ||
                    processField.GetString() is not { } process || !ProcessName.IsMatch(process) ||
                    process.EndsWith(' ') || process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    profileField.GetString() is not { } profile || !ProfileName.IsMatch(profile) || profile.EndsWith(' '))
                {
                    warnings.Add($"Skipped profile rule {position}: invalid process or profile name.");
                    continue;
                }
                if (!entries.TryAdd(process, profile)) warnings.Add($"Skipped profile rule {position}: duplicate process.");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return Empty("Profiles ignored: configuration could not be read.");
        }
        return new(new(entries), warnings);
    }

    private static ProfileConfiguration Empty(string warning) =>
        new(new(new Dictionary<string, string>()), [warning]);
}

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShieldBreaker.Host;

/// <summary>One slot that the owner filled. The name is missing until the owner allows the slot.</summary>
internal sealed record SlotEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name);

/// <summary>What the tablet calls a slot: the file, folder or script without its path, or the name of the macro.</summary>
internal static class SlotNames
{
    internal const int Longest = 40;

    internal static string? Of(LaunchTarget target)
    {
        string path = target.Path.TrimEnd('\\', '/');
        string name = Path.GetFileName(path);
        // A whole drive has no name besides its letter.
        return Clean(name.Length > 0 ? name : path);
    }

    internal static string? Of(AuthorizedScript script) => Clean(Path.GetFileNameWithoutExtension(script.Path));

    internal static string? Of(Macro macro) => Clean(macro.Name ?? "");

    /// <summary>One line of at most 40 characters. Nothing in it can be invisible or turn the text around.</summary>
    private static string? Clean(string name)
    {
        var text = new StringBuilder();
        foreach (var rune in name.EnumerateRunes())
            if (!Rune.IsControl(rune) && rune.Value is not (0x061C or 0x200E or 0x200F or
                >= 0x2028 and <= 0x202E or >= 0x2066 and <= 0x2069))
                text.Append(rune.ToString());
        if (text.Length > Longest)
        {
            int end = char.IsHighSurrogate(text[Longest - 2]) ? Longest - 2 : Longest - 1;
            text.Length = end;
            text.Append('…');
        }
        string clean = text.ToString();
        return string.IsNullOrWhiteSpace(clean) ? null : clean;
    }
}

/// <summary>
/// Tells the tablet which slots the owner filled, so that it can name them and hide the others. The configuration is
/// the opt-in. A name can be private, so it goes only with a slot that the owner already allows. Never a path.
/// </summary>
internal sealed class SlotsListRequest : IDevRequest
{
    private readonly ActionRegistry actions;
    private readonly Dictionary<string, string?> names = new(StringComparer.Ordinal);

    internal SlotsListRequest(ActionRegistry actions, IEnumerable<LaunchTarget> targets,
        IEnumerable<AuthorizedScript> scripts, IEnumerable<Macro> macros)
    {
        this.actions = actions;
        foreach (var target in targets) names[TargetLaunch.Id(target.Slot)] = SlotNames.Of(target);
        foreach (var script in scripts) names[ScriptLaunch.Id(script.Slot)] = SlotNames.Of(script);
        foreach (var macro in macros) names[MacroLaunch.Id(macro.Slot)] = SlotNames.Of(macro);
    }

    public string Type => "slots_list";
    // Twelve names of 40 characters, even when each one needs six bytes.
    public int MaxReplyBytes => 4096;

    public DevReply Respond(JsonElement root, DevSession session) => new("ok", new
    {
        // The registry says which slots exist. A macro with an unknown action never got in.
        slots = actions.List().Where(action => names.ContainsKey(action.Id))
            .OrderBy(action => action.Id, StringComparer.Ordinal)
            .Select(action => new SlotEntry(action.Id, action.Allowed ? names[action.Id] : null))
            .ToArray()
    });
}

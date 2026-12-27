using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>One step of a macro: either an existing action ID or a pause.</summary>
internal sealed record MacroStep(string? Action, int DelayMs = 0)
{
    public override string ToString() => Action ?? $"wait {DelayMs} ms";
}

internal sealed record Macro(int Slot, IReadOnlyList<MacroStep> Steps)
{
    public IEnumerable<string> Actions => Steps.Where(step => step.Action is not null).Select(step => step.Action!);
    public bool Equals(Macro? other) => other is not null && Slot == other.Slot && Steps.SequenceEqual(other.Steps);
    public override int GetHashCode() => Slot;
}

internal sealed record MacroConfiguration(IReadOnlyList<Macro> Macros, IReadOnlyList<string> Warnings);

/// <summary>
/// Loads the owner's macros. A macro only chains actions the Host already defines. The tablet only names a slot.
/// </summary>
internal static class MacroLaunch
{
    internal const int Slots = 4;
    internal const int MaxSteps = 16;
    internal const int MinDelayMs = 50;
    internal const int MaxDelayMs = 10_000;
    internal const int MaxTotalDelayMs = 30_000;
    internal const int MaxConfigurationBytes = 16 * 1024;
    internal const string FileName = "macros.json";

    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false, MaxDepth = 5 };

    internal static string Id(int slot) => $"macro.slot{slot}";

    internal static bool IsId(string id) =>
        id.Length == 11 && id.StartsWith("macro.slot", StringComparison.Ordinal) && id[10] is >= '1' and <= '4';

    internal static string DefaultPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShieldBreaker", FileName);

    internal static string Describe(Macro macro) => "Run macro: " + string.Join(", ", macro.Steps);

    /// <summary>Reads the owner's list once at startup. Problems skip entries but never stop the Host.</summary>
    internal static MacroConfiguration Load(string file)
    {
        var warnings = new List<string>();
        var macros = new List<Macro>();
        try
        {
            if (!File.Exists(file)) return new(macros, warnings);
            if (new FileInfo(file).Length > MaxConfigurationBytes)
                return new(macros, ["Macros ignored: the file is larger than 16 KB."]);
            using var document = JsonDocument.Parse(TargetLaunch.ReadJson(file), Options);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2 ||
                !root.TryGetProperty("version", out var version) || version.GetRawText() != "1" ||
                !root.TryGetProperty("macros", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return new(macros, ["Macros ignored: expected version 1 and a macros list."]);
            }
            foreach (var entry in list.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object || entry.EnumerateObject().Count() != 2 ||
                    !entry.TryGetProperty("slot", out var slotField) || !slotField.TryGetInt32(out int slot) ||
                    slot is < 1 or > Slots || !entry.TryGetProperty("steps", out var stepsField) ||
                    stepsField.ValueKind != JsonValueKind.Array)
                {
                    warnings.Add("Skipped a macro: each entry needs only a slot from 1 to 4 and a steps list.");
                    continue;
                }
                if (macros.Any(macro => macro.Slot == slot))
                {
                    warnings.Add($"Skipped macro slot {slot}: it is listed more than once.");
                    continue;
                }
                if (ReadSteps(stepsField) is not { } steps)
                {
                    warnings.Add($"Skipped macro slot {slot}: use 1 to {MaxSteps} steps with at least one action, " +
                        $"each an action ID or a delayMs from {MinDelayMs} to {MaxDelayMs}, at most {MaxTotalDelayMs} ms in total.");
                    continue;
                }
                macros.Add(new Macro(slot, steps));
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException
            or InvalidOperationException)
        {
            macros.Clear();
            warnings.Add("Macros ignored: the file could not be read as JSON.");
        }
        return new(macros, warnings);
    }

    private static List<MacroStep>? ReadSteps(JsonElement list)
    {
        var steps = new List<MacroStep>();
        int totalDelay = 0;
        foreach (var item in list.EnumerateArray())
        {
            if (steps.Count == MaxSteps || item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Count() != 1)
                return null;
            if (item.TryGetProperty("action", out var action) && action.ValueKind == JsonValueKind.String &&
                action.GetString() is string id && Regex.IsMatch(id, @"\A[a-z][a-z0-9]*\.[a-z][a-z0-9]*\z") &&
                !id.StartsWith("macro.", StringComparison.Ordinal))
            {
                steps.Add(new MacroStep(id));
            }
            else if (item.TryGetProperty("delayMs", out var delay) && delay.TryGetInt32(out int ms) &&
                ms is >= MinDelayMs and <= MaxDelayMs && (totalDelay += ms) <= MaxTotalDelayMs)
            {
                steps.Add(new MacroStep(null, ms));
            }
            else
            {
                return null;
            }
        }
        return steps.Any(step => step.Action is not null) ? steps : null;
    }
}

/// <summary>
/// Runs one macro at a time in the background, because a reply must not wait for its pauses.
/// Every action step needs its own grant, checked before the start and again when the step runs.
/// </summary>
internal sealed class MacroRunner(Func<TimeSpan, Task> delay, Action<string> log)
{
    private readonly object gate = new();
    private ActionRegistry? registry;
    private int? running;

    internal static MacroRunner CreateDefault(TextWriter output) =>
        new(span => Task.Delay(span), line => output.WriteLine(line));

    internal void Attach(ActionRegistry actions) => registry = actions;

    internal int? Running
    {
        get { lock (gate) return running; }
    }

    internal ActionOutcome Start(Macro macro)
    {
        var actions = registry ?? throw new InvalidOperationException("Attach the registry first.");
        var blocked = macro.Actions.Distinct().Where(id => !actions.IsAllowed(id)).ToArray();
        if (blocked.Length > 0)
            return new ActionOutcome($"Macro slot {macro.Slot} needs grants: {string.Join(", ", blocked)}.", Succeeded: false);
        lock (gate)
        {
            if (running is int other)
                return new ActionOutcome($"Macro slot {other} is still running.", Succeeded: false);
            running = macro.Slot;
        }
        _ = Task.Run(() => Run(actions, macro));
        return new ActionOutcome($"Macro started: slot {macro.Slot} ({macro.Steps.Count} steps).");
    }

    private async Task Run(ActionRegistry actions, Macro macro)
    {
        try
        {
            for (int index = 0; index < macro.Steps.Count; index++)
            {
                var step = macro.Steps[index];
                if (step.Action is not { } id)
                {
                    await delay(TimeSpan.FromMilliseconds(step.DelayMs)).ConfigureAwait(false);
                    continue;
                }
                var outcome = actions.TryRun(id);
                if (outcome is null)
                {
                    log($"Macro slot {macro.Slot} stopped at step {index + 1} ({id}): blocked.");
                    return;
                }
                log($"Macro slot {macro.Slot} step {index + 1} ({id}): {outcome.Message}");
                if (!outcome.Succeeded)
                {
                    log($"Macro slot {macro.Slot} stopped at step {index + 1}.");
                    return;
                }
            }
            log($"Macro slot {macro.Slot} finished.");
        }
        catch (Exception error)
        {
            log($"Macro slot {macro.Slot} stopped: {error.GetType().Name}.");
        }
        finally
        {
            lock (gate) running = null;
        }
    }
}

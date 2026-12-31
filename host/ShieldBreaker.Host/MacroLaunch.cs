using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>A read-only check of local PC state that a conditional step evaluates when it is reached.</summary>
internal abstract record MacroCondition
{
    internal abstract bool Evaluate(MacroEnvironment environment);
}

/// <summary>True while a process with this name, without ".exe", is running.</summary>
internal sealed record ProcessRunning(string Name) : MacroCondition
{
    internal override bool Evaluate(MacroEnvironment environment) => environment.IsRunning(Name);
    public override string ToString() => $"{Name} is running";
}

/// <summary>True while this local file or folder exists.</summary>
internal sealed record PathExists(string Path) : MacroCondition
{
    internal override bool Evaluate(MacroEnvironment environment) => environment.Exists(Path);
    public override string ToString() => $"{Path} exists";
}

/// <summary>True from From until just before To in local time. A window may cross midnight.</summary>
internal sealed record TimeBetween(TimeOnly From, TimeOnly To) : MacroCondition
{
    internal override bool Evaluate(MacroEnvironment environment)
    {
        var now = environment.Now();
        return From <= To ? now >= From && now < To : now >= From || now < To;
    }

    public override string ToString() => $"time is from {From:HH\\:mm} to {To:HH\\:mm}";
}

/// <summary>True while a window of the process with this name, without ".exe", is in front on the PC.</summary>
internal sealed record ProcessInForeground(string Name) : MacroCondition
{
    internal override bool Evaluate(MacroEnvironment environment) =>
        ForegroundWindow.Matches(environment.Foreground?.Invoke(), Name);
    public override string ToString() => $"{Name} is in the foreground";
}

/// <summary>Local, read-only sources that conditions use. Tests replace them.</summary>
internal sealed record MacroEnvironment(Func<string, bool> IsRunning, Func<string, bool> Exists, Func<TimeOnly> Now,
    Func<string?>? Foreground = null)
{
    internal static MacroEnvironment System { get; } = new(name =>
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }, path => TargetLaunch.Canonical(path) is { } full && (File.Exists(full) || Directory.Exists(full)),
        () => TimeOnly.FromDateTime(DateTime.Now), ForegroundWindow.ProcessName);
}

/// <summary>One step of a macro: an existing action ID, a pause, or a condition with two plain branches.</summary>
internal sealed record MacroStep(string? Action, int DelayMs = 0, MacroCondition? If = null,
    IReadOnlyList<MacroStep>? Then = null, IReadOnlyList<MacroStep>? Else = null)
{
    internal IEnumerable<MacroStep> Children => (Then ?? []).Concat(Else ?? []);

    public override string ToString() => If is not null
        ? $"if {If} then [{string.Join(", ", Then!)}]" + (Else is { Count: > 0 } ? $" else [{string.Join(", ", Else)}]" : "")
        : Action ?? $"wait {DelayMs} ms";

    public bool Equals(MacroStep? other) => other is not null && Action == other.Action && DelayMs == other.DelayMs &&
        Equals(If, other.If) && (Then ?? []).SequenceEqual(other.Then ?? []) && (Else ?? []).SequenceEqual(other.Else ?? []);

    public override int GetHashCode() => HashCode.Combine(Action, DelayMs, If);
}

/// <summary>The name is only what the tablet shows. It is no part of the fingerprint, so naming keeps the grant.</summary>
internal sealed record Macro(int Slot, IReadOnlyList<MacroStep> Steps, string? Name = null)
{
    /// <summary>Every action in every branch, because grants are checked before the macro knows which branch runs.</summary>
    public IEnumerable<string> Actions => Steps.SelectMany(step => step.If is null ? [step] : step.Children)
        .Where(step => step.Action is not null).Select(step => step.Action!);

    public bool Equals(Macro? other) => other is not null && Slot == other.Slot && Name == other.Name &&
        Steps.SequenceEqual(other.Steps);
    public override int GetHashCode() => Slot;
}

internal sealed record MacroConfiguration(IReadOnlyList<Macro> Macros, IReadOnlyList<string> Warnings);

/// <summary>
/// Loads the owner's macros. A macro only chains actions the Host already defines. The tablet only names a slot.
/// </summary>
internal static class MacroLaunch
{
    internal const int Slots = 4;
    internal const int MaxNameLength = 32;
    internal const int MaxSteps = 16;
    internal const int MinDelayMs = 50;
    internal const int MaxDelayMs = 10_000;
    internal const int MaxTotalDelayMs = 30_000;
    internal const int MaxConfigurationBytes = 16 * 1024;
    internal const string FileName = "macros.json";

    // Deep enough that a too-nested macro is rejected by validation, not by the parser for the whole file.
    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false, MaxDepth = 16 };

    internal static string Id(int slot) => $"macro.slot{slot}";

    internal static bool IsId(string id) =>
        id.Length == 11 && id.StartsWith("macro.slot", StringComparison.Ordinal) && id[10] is >= '1' and <= '4';

    internal static string DefaultPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShieldBreaker", FileName);

    internal static string Describe(Macro macro) => "Run macro: " + string.Join(", ", macro.Steps);

    /// <summary>Covers every step in order, with each condition and both of its branches.</summary>
    internal static string Fingerprint(Macro macro) => GrantStore.Hash(Parts(macro.Steps));

    // A condition goes in as an object, so the hash has every property of its own type.
    private static object[] Parts(IReadOnlyList<MacroStep>? steps) => [.. (steps ?? []).Select(step =>
        step.If is { } condition
            ? new object?[] { "if", condition.GetType().Name, condition, Parts(step.Then), Parts(step.Else) }
            : [step.Action, step.DelayMs])];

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
                if (entry.ValueKind != JsonValueKind.Object || !ReadName(entry, out string? name) ||
                    entry.EnumerateObject().Count() != (name is null ? 2 : 3) ||
                    !entry.TryGetProperty("slot", out var slotField) || slotField.ValueKind != JsonValueKind.Number ||
                    !slotField.TryGetInt32(out int slot) ||
                    slot is < 1 or > Slots || !entry.TryGetProperty("steps", out var stepsField) ||
                    stepsField.ValueKind != JsonValueKind.Array)
                {
                    warnings.Add("Skipped a macro: each entry needs only a slot from 1 to 4, a steps list and, if you " +
                        $"like, a name of 1 to {MaxNameLength} characters.");
                    continue;
                }
                if (macros.Any(macro => macro.Slot == slot))
                {
                    warnings.Add($"Skipped macro slot {slot}: it is listed more than once.");
                    continue;
                }
                var budget = new Budget();
                if (ReadSteps(stepsField, budget, allowConditions: true) is not { Count: > 0 } steps ||
                    !new Macro(slot, steps).Actions.Any())
                {
                    warnings.Add($"Skipped macro slot {slot}: use 1 to {MaxSteps} steps with at least one action, " +
                        $"each an action ID, a delayMs from {MinDelayMs} to {MaxDelayMs} or one condition with plain " +
                        $"branches, at most {MaxTotalDelayMs} ms in total.");
                    continue;
                }
                macros.Add(new Macro(slot, steps, name));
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

    /// <summary>False for a name that can't be shown. Null when the entry has none.</summary>
    private static bool ReadName(JsonElement entry, out string? name)
    {
        name = null;
        if (!entry.TryGetProperty("name", out var field)) return true;
        if (field.ValueKind != JsonValueKind.String) return false;
        name = field.GetString()!;
        return name.Length <= MaxNameLength && !string.IsNullOrWhiteSpace(name) && !name.Any(char.IsControl);
    }

    /// <summary>Counts every step and pause in every branch, so the worst case stays inside the limits.</summary>
    private sealed class Budget
    {
        public int Steps;
        public int DelayMs;
    }

    private static List<MacroStep>? ReadSteps(JsonElement list, Budget budget, bool allowConditions)
    {
        var steps = new List<MacroStep>();
        foreach (var item in list.EnumerateArray())
        {
            if (++budget.Steps > MaxSteps || item.ValueKind != JsonValueKind.Object) return null;
            int fields = item.EnumerateObject().Count();
            if (fields == 1 && item.TryGetProperty("action", out var action) && action.ValueKind == JsonValueKind.String &&
                action.GetString() is string id && Regex.IsMatch(id, @"\A[a-z][a-z0-9]*\.[a-z][a-z0-9]*\z") &&
                !id.StartsWith("macro.", StringComparison.Ordinal))
            {
                steps.Add(new MacroStep(id));
            }
            else if (fields == 1 && item.TryGetProperty("delayMs", out var delay) &&
                delay.ValueKind == JsonValueKind.Number && delay.TryGetInt32(out int ms) &&
                ms is >= MinDelayMs and <= MaxDelayMs && (budget.DelayMs += ms) <= MaxTotalDelayMs)
            {
                steps.Add(new MacroStep(null, ms));
            }
            else if (allowConditions && fields is 2 or 3 && item.TryGetProperty("if", out var condition) &&
                item.TryGetProperty("then", out var then) && then.ValueKind == JsonValueKind.Array &&
                (fields == 2 || item.TryGetProperty("else", out _)) && ReadCondition(condition) is { } check &&
                ReadSteps(then, budget, allowConditions: false) is { Count: > 0 } thenSteps)
            {
                List<MacroStep>? elseSteps = [];
                if (item.TryGetProperty("else", out var otherwise) && (otherwise.ValueKind != JsonValueKind.Array ||
                    (elseSteps = ReadSteps(otherwise, budget, allowConditions: false)) is null))
                {
                    return null;
                }
                steps.Add(new MacroStep(null, If: check, Then: thenSteps, Else: elseSteps));
            }
            else
            {
                return null;
            }
        }
        return steps;
    }

    private static MacroCondition? ReadCondition(JsonElement condition)
    {
        if (condition.ValueKind != JsonValueKind.Object || condition.EnumerateObject().Count() != 1) return null;
        if (condition.TryGetProperty("running", out var running) && running.ValueKind == JsonValueKind.String &&
            running.GetString() is string name && IsProcessName(name))
        {
            return new ProcessRunning(name);
        }
        if (condition.TryGetProperty("foreground", out var foreground) &&
            foreground.ValueKind == JsonValueKind.String && foreground.GetString() is string front && IsProcessName(front))
        {
            return new ProcessInForeground(front);
        }
        if (condition.TryGetProperty("exists", out var exists) && exists.ValueKind == JsonValueKind.String &&
            exists.GetString() is string path && TargetLaunch.Canonical(path) is not null)
        {
            return new PathExists(path);
        }
        if (condition.TryGetProperty("between", out var between) && between.ValueKind == JsonValueKind.Array &&
            between.GetArrayLength() == 2 && Time(between[0]) is { } from && Time(between[1]) is { } to && from != to)
        {
            return new TimeBetween(from, to);
        }
        return null;

        static bool IsProcessName(string name) => Regex.IsMatch(name, @"\A[A-Za-z0-9][A-Za-z0-9 ._-]{0,63}\z") &&
            !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

        static TimeOnly? Time(JsonElement value) => value.ValueKind == JsonValueKind.String &&
            TimeOnly.TryParseExact(value.GetString(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None,
                out var time) ? time : null;
    }
}

/// <summary>
/// Runs one macro at a time in the background, because a reply must not wait for its pauses.
/// Every action step in every branch needs its own grant, checked before the start and again when the step runs.
/// </summary>
internal sealed class MacroRunner(Func<TimeSpan, Task> delay, Action<string> log, MacroEnvironment? environment = null)
{
    private readonly object gate = new();
    private readonly MacroEnvironment conditions = environment ?? MacroEnvironment.System;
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
            if (await RunSteps(actions, macro.Slot, macro.Steps, "").ConfigureAwait(false))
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

    /// <summary>Returns false when a step stopped the macro.</summary>
    private async Task<bool> RunSteps(ActionRegistry actions, int slot, IReadOnlyList<MacroStep> steps, string prefix)
    {
        for (int index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            string number = prefix + (index + 1);
            if (step.If is { } condition)
            {
                bool holds = condition.Evaluate(conditions);
                var branch = holds ? step.Then! : step.Else ?? [];
                log($"Macro slot {slot} step {number}: {condition} is {(holds ? "true" : "false")}, " +
                    (branch.Count == 0 ? "nothing to run." : $"running the {(holds ? "then" : "else")} branch."));
                if (!await RunSteps(actions, slot, branch, number + ".").ConfigureAwait(false)) return false;
                continue;
            }
            if (step.Action is not { } id)
            {
                await delay(TimeSpan.FromMilliseconds(step.DelayMs)).ConfigureAwait(false);
                continue;
            }
            var outcome = actions.TryRun(id);
            if (outcome is null)
            {
                log($"Macro slot {slot} stopped at step {number} ({id}): blocked.");
                return false;
            }
            log($"Macro slot {slot} step {number} ({id}): {outcome.Message}");
            if (!outcome.Succeeded)
            {
                log($"Macro slot {slot} stopped at step {number}.");
                return false;
            }
        }
        return true;
    }
}

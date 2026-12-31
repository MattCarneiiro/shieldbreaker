using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

internal sealed record ActionOutcome(string Message, long? CounterValue = null, bool Succeeded = true)
{
    public static ActionOutcome Counter(long value) => new($"Counter: {value}", value);
}

// A slot action also has a fingerprint of what it does, so that a saved grant ends when the slot changes.
internal sealed record ActionDefinition(string Id, string Description, Func<ActionOutcome> Run,
    string? Fingerprint = null);
internal sealed record ActionStatus(string Id, string Description, bool Allowed);

// Only the Host supplies definitions and callbacks. Only the console changes grants.
internal sealed class ActionRegistry
{
    private readonly Dictionary<string, ActionDefinition> catalog = new(StringComparer.Ordinal);
    private readonly HashSet<string> allowed = new(StringComparer.Ordinal);

    public ActionRegistry(params ActionDefinition[] definitions)
    {
        foreach (var definition in definitions)
        {
            string id = definition.Id;
            if (!Regex.IsMatch(id, @"\A[a-z][a-z0-9]*\.[a-z][a-z0-9]*\z") ||
                id.StartsWith("host.", StringComparison.Ordinal) ||
                id.StartsWith("action.", StringComparison.Ordinal) ||
                id.StartsWith("local.", StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(definition.Description) || definition.Run is null)
            {
                throw new ArgumentException("Invalid action definition.", nameof(definitions));
            }
            if (!catalog.TryAdd(id, definition))
            {
                throw new InvalidOperationException($"Duplicate action ID: {id}");
            }
        }
    }

    private readonly Lock gate = new();

    public IEnumerable<ActionStatus> List()
    {
        lock (gate)
            return catalog.Values.Select(entry =>
                new ActionStatus(entry.Id, entry.Description, allowed.Contains(entry.Id))).ToArray();
    }

    public string? Fingerprint(string id) => catalog.TryGetValue(id, out var entry) ? entry.Fingerprint : null;

    public bool SetAllowed(string id, bool enabled)
    {
        if (!catalog.ContainsKey(id)) return false;
        lock (gate)
        {
            if (enabled) allowed.Add(id);
            else allowed.Remove(id);
        }
        return true;
    }

    public bool IsAllowed(string id)
    {
        lock (gate) return allowed.Contains(id) && catalog.ContainsKey(id);
    }

    public string[] AllowedIds()
    {
        lock (gate) return allowed.Order(StringComparer.Ordinal).ToArray();
    }

    public ActionOutcome? TryRun(string id)
    {
        // Order revocation and execution together. Callbacks perform only short, bounded operations.
        lock (gate)
            return allowed.Contains(id) && catalog.TryGetValue(id, out var entry) ? entry.Run() : null;
    }

    public static ActionRegistry CreateDemo(Func<KeyboardShortcut, bool>? sendShortcut = null,
        Func<DesktopApplication, bool>? startApplication = null,
        IReadOnlyList<LaunchTarget>? targets = null, Func<LaunchTarget, bool>? openTarget = null,
        IReadOnlyList<AuthorizedScript>? scripts = null, Func<AuthorizedScript, ActionOutcome>? runScript = null,
        IReadOnlyList<Macro>? macros = null, MacroRunner? macroRunner = null, ICollection<string>? warnings = null,
        Func<MediaKey, bool>? sendMediaKey = null, Func<PcCommand, ActionOutcome>? runPcKey = null)
    {
        long count = 0;
        var definitions = new List<ActionDefinition>
        {
            new ActionDefinition("counter.increment", "Add one to the Host test counter.", () => ActionOutcome.Counter(++count)),
            new ActionDefinition("counter.reset", "Clear the Host test counter.", () =>
            {
                count = 0;
                return ActionOutcome.Counter(0);
            })
        };
        if (sendShortcut is not null)
        {
            definitions.Add(new ActionDefinition(KeyboardShortcuts.SelectAllId, "Send Ctrl+A to the foreground window.",
                () => Send(KeyboardShortcut.SelectAll, "Ctrl+A")));
            definitions.Add(new ActionDefinition(KeyboardShortcuts.FindId, "Send Ctrl+F to the foreground window.",
                () => Send(KeyboardShortcut.Find, "Ctrl+F")));
        }
        if (startApplication is not null)
        {
            definitions.Add(new ActionDefinition(ApplicationLaunch.NotepadId, "Open Windows Notepad.",
                () => Launch(DesktopApplication.Notepad, "Notepad")));
            definitions.Add(new ActionDefinition(ApplicationLaunch.CalculatorId, "Open Windows Calculator.",
                () => Launch(DesktopApplication.Calculator, "Calculator")));
        }
        if (sendMediaKey is not null)
        {
            // Defined before macros, so a macro may chain media keys.
            foreach (var media in MediaKeys.Catalog)
                definitions.Add(new ActionDefinition(media.Id, $"Send the {media.Label} media key to Windows.",
                    () => sendMediaKey(media.Key)
                        ? new ActionOutcome($"Sent {media.Label}.")
                        : new ActionOutcome($"Could not send {media.Label}.", Succeeded: false)));
        }
        if (runPcKey is not null)
        {
            // Defined before macros, so a macro may use them.
            foreach (var key in PcKeys.Catalog)
                definitions.Add(new ActionDefinition(key.Id, key.Description, () => runPcKey(key.Command)));
        }
        if (openTarget is not null)
        {
            // Only configured slots exist. A tap on an empty slot is reported as blocked.
            foreach (var target in targets ?? [])
            {
                string kind = target.Kind == TargetKind.Folder ? "folder" : "file";
                definitions.Add(new ActionDefinition(TargetLaunch.Id(target.Slot), $"Open {kind}: {target.Path}",
                    () => openTarget(target)
                        ? new ActionOutcome($"Open requested: slot {target.Slot} ({kind}).")
                        : new ActionOutcome($"Could not open slot {target.Slot} ({kind}).", Succeeded: false),
                    TargetLaunch.Fingerprint(target)));
            }
        }
        if (runScript is not null)
        {
            // Only pinned slots exist. A tap on an empty slot is reported as blocked.
            foreach (var script in scripts ?? [])
            {
                string kind = script.Kind == ScriptKind.PowerShell ? "PowerShell" : "batch";
                definitions.Add(new ActionDefinition(ScriptLaunch.Id(script.Slot), $"Run {kind} script: {script.Path}",
                    () => runScript(script), ScriptLaunch.Fingerprint(script)));
            }
        }
        if (macroRunner is not null)
        {
            // A macro may only chain actions defined above. Macros never call other macros.
            var known = definitions.Select(definition => definition.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var macro in macros ?? [])
            {
                var unknown = macro.Actions.Where(id => !known.Contains(id)).Distinct().ToArray();
                if (unknown.Length > 0)
                {
                    warnings?.Add($"Skipped macro slot {macro.Slot}: unknown actions {string.Join(", ", unknown)}.");
                    continue;
                }
                definitions.Add(new ActionDefinition(MacroLaunch.Id(macro.Slot), MacroLaunch.Describe(macro),
                    () => macroRunner.Start(macro), MacroLaunch.Fingerprint(macro)));
            }
        }
        var registry = new ActionRegistry(definitions.ToArray());
        macroRunner?.Attach(registry);
        return registry;

        ActionOutcome Send(KeyboardShortcut shortcut, string label) => sendShortcut!(shortcut)
            ? new ActionOutcome($"Sent {label}.")
            : new ActionOutcome($"Could not send {label}.", Succeeded: false);

        ActionOutcome Launch(DesktopApplication application, string label) => startApplication!(application)
            ? new ActionOutcome($"Launch requested: {label}.")
            : new ActionOutcome($"Could not start {label}.", Succeeded: false);
    }
}

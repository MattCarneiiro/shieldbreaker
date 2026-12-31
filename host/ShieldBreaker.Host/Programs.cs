using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>One entry of the Start menu as Windows gives it. Neither text leaves the PC.</summary>
internal sealed record StartEntry(string Identifier, string Name, string? Target);

/// <summary>What the list of programs needs from Windows. A test replaces all of it.</summary>
internal sealed record ProgramDevice(
    /// <summary>Every entry of shell:AppsFolder. It can take seconds, and it throws when Windows gives no list.</summary>
    Func<IReadOnlyList<StartEntry>> List,
    /// <summary>Starts the entry with this identifier. It can wait while Windows asks the person at the PC.</summary>
    Func<string, bool> Open)
{
    private const string Folder = "shell:AppsFolder";

    internal static ProgramDevice Windows { get; } = new(ListStartMenu, OpenEntry);

    private static IReadOnlyList<StartEntry> ListStartMenu()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var type = Type.GetTypeFromProgID("Shell.Application") ??
            throw new InvalidOperationException("The Windows shell is not available.");
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic folder = shell.NameSpace(Folder) ??
                throw new InvalidOperationException("The list of programs is not available.");
            var entries = new List<StartEntry>();
            foreach (dynamic item in folder.Items())
            {
                string? name = item.Name as string, identifier = item.Path as string;
                if (name is null || string.IsNullOrEmpty(identifier)) continue;
                entries.Add(new(identifier, name, item.ExtendedProperty("System.Link.TargetParsingPath") as string));
            }
            return entries;
        }
        finally
        {
            Marshal.FinalReleaseComObject((object)shell);
        }
    }

    /// <summary>The identifier comes from the list of this PC, never from the tablet.</summary>
    private static bool OpenEntry(string identifier)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var process = Process.Start(new ProcessStartInfo($@"{Folder}\{identifier}") { UseShellExecute = true });
            return true;
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            return false;
        }
    }
}

/// <summary>A program as the tablet may know it.</summary>
internal sealed record StartProgram(string Id, string Name, string Identifier);

/// <summary>Turns the entries of the Start menu into the programs that the tablet may list and open.</summary>
internal static partial class ProgramCatalogue
{
    internal const int LongestName = 64;
    internal const int Most = 2000;

    internal static IReadOnlyList<StartProgram> From(IEnumerable<StartEntry> entries, string? ownPath)
    {
        var kept = entries
            .Select(entry => (Entry: entry, Name: Clean(entry.Name)))
            .Where(item => item.Name.Length > 0 && item.Entry.Identifier.Length > 0 && IsProgram(item.Entry, item.Name, ownPath))
            .DistinctBy(item => item.Entry.Identifier, StringComparer.OrdinalIgnoreCase)
            // A fixed order, so that the same programs get the same numbers in every list.
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Entry.Identifier, StringComparer.Ordinal)
            .Take(Most)
            .ToList();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var programs = new List<StartProgram>(kept.Count);
        foreach (var (entry, name) in kept)
        {
            string shown = name;
            for (int copy = 2; !taken.Add(shown); copy++)
            {
                string number = $" ({copy.ToString(CultureInfo.InvariantCulture)})";
                shown = Cut(name, LongestName - number.Length) + number;
            }
            programs.Add(new(Id(entry.Identifier), shown, entry.Identifier));
        }
        return programs;
    }

    /// <summary>A short and stable name for the identifier of Windows. It tells nothing about the PC.</summary>
    internal static string Id(string identifier) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identifier)).AsSpan(0, 8));

    /// <summary>One line without control or invisible characters, cut between characters.</summary>
    private static string Clean(string name)
    {
        var text = new StringBuilder(name.Length);
        // Runes skip the half of a broken pair.
        foreach (var rune in name.EnumerateRunes())
        {
            if (rune == Rune.ReplacementChar) continue;
            if (Rune.IsWhiteSpace(rune))
            {
                if (text.Length > 0 && text[^1] != ' ') text.Append(' ');
            }
            else if (Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format))
                text.Append(rune.ToString());
        }
        return Cut(text.ToString().TrimEnd(), LongestName);
    }

    private static string Cut(string text, int length)
    {
        if (text.Length <= length) return text;
        if (char.IsHighSurrogate(text[length - 1])) length--;
        return text[..length].TrimEnd();
    }

    /// <summary>Leaves out web links, documents, help, uninstallers and this program.</summary>
    private static bool IsProgram(StartEntry entry, string name, string? ownPath)
    {
        if (HelpName().IsMatch(name) || UninstallName().IsMatch(name)) return false;
        if (name.Contains("ShieldBreaker", StringComparison.OrdinalIgnoreCase)) return false;
        // A target is a file, a link or nothing, as for a program of the Store. An identifier can be any of them too.
        foreach (string? place in new[] { entry.Target, entry.Identifier })
        {
            if (string.IsNullOrEmpty(place)) continue;
            if (WebLink().IsMatch(place)) return false;
            // The identifier of a Store program has dots but is not a file.
            int slash = place.LastIndexOfAny(['\\', '/']);
            if (slash < 0) continue;
            string file = place[(slash + 1)..];
            if (ownPath is not null && place.Equals(ownPath, StringComparison.OrdinalIgnoreCase)) return false;
            if (file.StartsWith("ShieldBreaker", StringComparison.OrdinalIgnoreCase)) return false;
            if (UninstallFile().IsMatch(file) || DocumentFile().IsMatch(file)) return false;
        }
        return true;
    }

    [GeneratedRegex(@"\b(uninstall|desinstalar)\b|^(desinstalador|desinstalação)\b|\bdesinstalação$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UninstallName();

    // Such a word at the end, or at the start with what it is about, so that a program such as a help desk stays.
    // A version in brackets can follow, as in "Module Docs (64-bit)".
    [GeneratedRegex(@"\b(help|ajuda|read ?me|leia-?me|manuals?|docs|documentation|documentação|release notes)( \([^)]*\))?$|" +
        @"^(help|ajuda|manual) (for|of|on|with|do|da|de|para|sobre)\b|" +
        @"^(read ?me|leia-?me|documentation|documentação|release notes)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HelpName();

    // Only the web. A game of a store app such as Steam is opened by a link of its own and stays.
    [GeneratedRegex(@"\A(https?|ftp|mailto):",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WebLink();

    [GeneratedRegex(@"\A(unins\d*|uninst|uninstall|uninstaller|msiexec)\.exe\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UninstallFile();

    [GeneratedRegex(@"\.(url|website|txt|rtf|pdf|html?|mht|chm|hlp|md|docx?|xlsx?|pptx?|odt|xml|json|ini|log|png|jpe?g)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DocumentFile();
}

internal enum ProgramsState { Loading, Ready, Failed }

/// <summary>The programs as they were last read.</summary>
internal sealed record ProgramList(IReadOnlyList<StartProgram> Programs, string Version);

/// <summary>
/// Keeps the list of programs in memory. Windows needs a while for it, so it is read on a thread of its own, and a
/// list that is older than five minutes is read again while the old one is still used.
/// </summary>
internal sealed class StartPrograms(ProgramDevice device, TimeProvider time, Action<string> log, string? ownPath = null)
{
    internal static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan AfterFailure = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan LongestStart = TimeSpan.FromSeconds(1);

    internal static readonly DevPermission Permission = new("app.open", "See and open the programs of the Start menu.");

    private readonly Lock gate = new();
    private ProgramList? list;
    private long read, failed;
    private bool loading, hasFailed;

    /// <summary>Raised on the reading thread when the list is there for the first time or has changed.</summary>
    internal event Action? Listed;

    /// <summary>The last list, and a new reading when it is old or missing.</summary>
    internal (ProgramsState State, ProgramList? List) Current(bool refresh)
    {
        lock (gate)
        {
            bool old = list is null || refresh && time.GetElapsedTime(read) >= Fresh;
            bool wait = hasFailed && time.GetElapsedTime(failed) < AfterFailure;
            if (old && !wait && !loading) Load();
            return list is not null ? (ProgramsState.Ready, list)
                : (loading ? ProgramsState.Loading : ProgramsState.Failed, null);
        }
    }

    /// <summary>The program of the current list with this id.</summary>
    internal StartProgram? Find(string id)
    {
        var (_, current) = Current(refresh: false);
        return current?.Programs.FirstOrDefault(program => program.Id == id);
    }

    /// <summary>
    /// True when Windows accepted the program, and also while it still waits, such as for the question of an
    /// administrator. A failure after that goes to the log only.
    /// </summary>
    internal bool Open(StartProgram program)
    {
        var start = Task.Run(() =>
        {
            try
            {
                return device.Open(program.Identifier);
            }
            catch (Exception error)
            {
                log($"Windows could not open {program.Name}: {error.GetType().Name}.");
                return false;
            }
        });
        if (start.Wait(LongestStart)) return start.Result;
        _ = start.ContinueWith(late =>
        {
            if (!late.Result) log($"Windows could not open {program.Name}.");
        }, TaskScheduler.Default);
        return true;
    }

    private void Load()
    {
        loading = true;
        var thread = new Thread(Read) { IsBackground = true, Name = "Programs" };
        // The shell expects a single threaded apartment.
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private void Read()
    {
        ProgramList? next = null;
        try
        {
            var programs = ProgramCatalogue.From(device.List(), ownPath);
            next = new(programs, ProgramCatalogue.Id(string.Join('\n',
                programs.Select(program => $"{program.Id} {program.Name}"))));
        }
        catch (Exception error)
        {
            // Any failure of the shell leaves the old list, and the next request after a pause tries again.
            log($"Could not read the Start menu: {error.GetType().Name}.");
        }
        bool changed;
        lock (gate)
        {
            changed = next is not null && next.Version != list?.Version;
            loading = false;
            hasFailed = next is null;
            if (next is null) failed = time.GetTimestamp();
            else
            {
                list = next;
                read = time.GetTimestamp();
            }
        }
        if (!changed) return;
        try
        {
            Listed?.Invoke();
        }
        catch (Exception error)
        {
            // An exception on this thread would end the program.
            log($"A change of the list of programs was not shown: {error.GetType().Name}.");
        }
    }
}

/// <summary>A page of the programs of the Start menu, from a position of the list.</summary>
internal sealed class ProgramsListHandler(StartPrograms programs) : IDevRequest
{
    // Enough for several screens, and far below the number of tries that a long list would need to fit.
    internal const int PageSize = 200;

    public string Type => "programs_list";
    public DevPermission? Permission => StartPrograms.Permission;
    public int MaxReplyBytes => DevRequests.ReplyLimit;

    public bool IsValid(JsonElement root, int extraFields) => extraFields == 1 && From(root) is not null;

    public DevReply Respond(JsonElement root, DevSession session)
    {
        int from = From(root)!.Value;
        // Later pages come from the list of the first one.
        var (state, list) = programs.Current(refresh: from == 0);
        if (list is null) return new(state == ProgramsState.Loading ? "loading" : "failed");
        DevReply Reply(StartProgram[] page) => new("ok", new
        {
            version = list.Version,
            total = list.Programs.Count,
            from,
            programs = page.Select(program => new { id = program.Id, name = program.Name })
        });
        var rest = list.Programs.Skip(from).Take(PageSize).ToArray();
        return Reply(DevRequests.Fit(Type, rest, MaxReplyBytes, Reply));
    }

    private static int? From(JsonElement root) =>
        InputPointerHandler.Text(root, "from") is { Length: >= 1 and <= 4 } text &&
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) &&
        value <= ProgramCatalogue.Most && value.ToString(CultureInfo.InvariantCulture) == text ? value : null;
}

/// <summary>Opens one program of the list. The log says its name.</summary>
internal sealed class ProgramsOpenHandler(StartPrograms programs, Func<bool> locked) : IDevRequest
{
    public string Type => "programs_open";
    public DevPermission? Permission => StartPrograms.Permission;

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && InputPointerHandler.Text(root, "id") is { Length: 16 } id && id.All(char.IsAsciiHexDigitLower);

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (programs.Find(InputPointerHandler.Text(root, "id")!) is not { } program)
            return new("unknown", Log: "Tablet asked for a program that is not in the list.");
        // The program would start behind the lock screen, where nobody sees it.
        if (locked()) return new("locked", Log: $"Tablet could not open {program.Name}. The PC is locked.");
        return programs.Open(program)
            ? new("opened", Log: $"Tablet opened {program.Name}.")
            : new("failed", Log: $"Tablet could not open {program.Name}.");
    }
}

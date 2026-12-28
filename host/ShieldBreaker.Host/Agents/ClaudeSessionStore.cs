using System.Globalization;
using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>
/// Remembers the Claude Code conversations that this Host opened, because Claude Code has no command that lists
/// them and the Host does not read its files. Only IDs, folders and times are stored, never what was written. A
/// disk problem loses the list and never stops an agent.
/// </summary>
internal sealed class ClaudeSessionStore(string file, TimeProvider? clock = null)
{
    internal const int MaxPerFolder = 10;
    internal const int MaxTotal = 80;
    internal const string FileName = "claude-sessions.json";
    private const int MaxFileBytes = 256 * 1024;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private sealed record Entry(string Id, string Folder, DateTimeOffset Updated);
    private sealed record Content(int Version, IReadOnlyList<Entry?> Sessions);

    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly Lock gate = new();

    internal static string DefaultPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShieldBreaker", FileName);

    /// <summary>Conversations of one project folder, newest first.</summary>
    internal IReadOnlyList<SavedAgentSession> List(string folder)
    {
        string key = Key(folder);
        lock (gate)
            return [.. (Load() ?? []).Where(entry => Key(entry.Folder).Equals(key, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(entry => entry.Updated).Take(MaxPerFolder)
                .Select(entry => new SavedAgentSession(entry.Id, Title(entry.Updated), entry.Updated))];
    }

    /// <summary>Adds a conversation, or marks a known one as just used.</summary>
    internal void Save(string id, string folder) => Change(entries =>
    {
        entries.RemoveAll(entry => entry.Id == id);
        entries.Insert(0, new(id, folder, time.GetUtcNow()));
        return true;
    });

    internal void Remove(string id) => Change(entries => entries.RemoveAll(entry => entry.Id == id) > 0);

    private void Change(Func<List<Entry>, bool> change)
    {
        lock (gate)
        {
            if (Load() is not { } entries || !change(entries)) return;
            Write([.. entries.GroupBy(entry => Key(entry.Folder), StringComparer.OrdinalIgnoreCase)
                .SelectMany(folder => folder.OrderByDescending(entry => entry.Updated).Take(MaxPerFolder))
                .OrderByDescending(entry => entry.Updated).Take(MaxTotal)]);
        }
    }

    /// <summary>
    /// An invalid file counts as empty and is replaced by the next write. Null means that the file could not be
    /// read right now, so it must not be replaced.
    /// </summary>
    private List<Entry>? Load()
    {
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > MaxFileBytes) return [];
            using var stream = File.OpenRead(file);
            var content = JsonSerializer.Deserialize<Content>(stream, Options);
            if (content is not { Version: 1, Sessions: { } sessions } || !sessions.All(IsValid)) return [];
            return [.. sessions.OfType<Entry>()];
        }
        catch (JsonException)
        {
            return [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Write(IReadOnlyList<Entry> entries)
    {
        string temporary = file + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(new Content(1, entries), Options));
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The list is a convenience. The agent goes on without it.
        }
    }

    private string Title(DateTimeOffset updated) => "Conversation of " + TimeZoneInfo
        .ConvertTime(updated, time.LocalTimeZone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static bool IsValid(Entry? entry) =>
        entry is { Folder.Length: > 0 } && Guid.TryParseExact(entry.Id, "D", out _);

    private static string Key(string folder) => Path.TrimEndingDirectorySeparator(folder);
}

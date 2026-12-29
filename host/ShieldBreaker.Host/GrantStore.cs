using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShieldBreaker.Host;

/// <summary>
/// Keeps the grants of the paired tablet in grants.json until the owner removes them. A slot grant also keeps a hash
/// of what the slot did, so it ends when the slot does something else. Only the Windows program calls this class:
/// the console Host neither reads nor writes the file.
/// </summary>
internal sealed class GrantStore
{
    internal const string FileName = "grants.json";
    internal const int MaxBytes = 16 * 1024;

    private sealed record Entry(string Id, string? Sha256);
    private sealed record Saved(string ClientPin, IReadOnlyList<Entry> Grants);

    private static readonly JsonDocumentOptions ReadOptions = new() { AllowDuplicateProperties = false, MaxDepth = 3 };
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    private readonly HostGrants grants;
    private readonly string folder;
    private readonly string path;
    private readonly string clientPin;
    private readonly Action<string> warn;
    private readonly Lock gate = new();

    // The grants that the file would allow at the next start.
    private Entry[] onDisk = [];

    private GrantStore(HostGrants grants, string folder, string clientPin, Action<string> warn)
    {
        this.grants = grants;
        this.folder = folder;
        path = Path.Combine(folder, FileName);
        this.clientPin = clientPin;
        this.warn = warn;
    }

    /// <summary>
    /// Allows the saved grants of this tablet, blocks every other one and then saves each change. Call it once for
    /// each Host, only when a tablet is paired and before the server starts:
    /// <c>GrantStore.Attach(services.Grants, folder, pairing.ClientPin, warn)</c>.
    /// warn gets sentences for the window. It can run on the thread that changes a grant.
    /// </summary>
    internal static void Attach(HostGrants grants, string folder, string clientPin, Action<string> warn)
    {
        if (!Pairing.ValidPin(clientPin)) throw new ArgumentException("Invalid client pin.", nameof(clientPin));
        var store = new GrantStore(grants, folder, clientPin, warn);
        store.Load();
        grants.Changed += store.Save;
    }

    /// <summary>The hash that a slot grant keeps. The parts must describe everything that the slot does.</summary>
    internal static string Hash(params object[] parts) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(parts)));

    private void Load()
    {
        Saved? saved = null;
        try
        {
            saved = Read();
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            // Nothing is saved yet.
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
            or InvalidDataException or InvalidOperationException)
        {
            warn("The saved grants could not be read, so everything is blocked. " +
                $"{FileName} is kept until a grant changes.");
        }
        if (saved is not null && saved.ClientPin != clientPin)
        {
            warn("The saved grants belong to another tablet, so everything is blocked.");
            saved = null;
        }

        var current = grants.List().ToDictionary(grant => grant.Id, grant => grants.Fingerprint(grant.Id),
            StringComparer.Ordinal);
        var entries = saved?.Grants ?? [];
        // An ID that no grant has is ignored here and leaves the file at the next change.
        var known = entries.Where(entry => current.ContainsKey(entry.Id)).ToArray();
        var ended = known.Where(entry => current[entry.Id] != entry.Sha256).ToArray();
        onDisk = [.. known.Except(ended)];
        grants.Restore(onDisk.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal));
        if (ended.Length == 0) return;

        // Remove them now. Otherwise a slot that is changed back would get its grant again.
        warn($"These grants ended, because the slot changed: {string.Join(", ", ended.Select(entry => entry.Id))}.");
        try
        {
            Write(entries.Except(ended));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            warn($"{FileName} could not be updated. A grant that ended comes back if its slot is changed back.");
        }
    }

    private Saved Read()
    {
        if (new FileInfo(path).Length > MaxBytes) throw new InvalidDataException("The file is too large.");
        using var document = JsonDocument.Parse(TargetLaunch.ReadJson(path), ReadOptions);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 3 ||
            !root.TryGetProperty("version", out var version) || version.GetRawText() != "1" ||
            !root.TryGetProperty("clientPin", out var pin) || pin.ValueKind != JsonValueKind.String ||
            !Pairing.ValidPin(pin.GetString()) ||
            !root.TryGetProperty("grants", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Expected version 1, a client pin and a grants list.");
        }
        var entries = new List<Entry>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException("A grant needs an ID.");
            }
            bool hashed = item.TryGetProperty("sha256", out var hash);
            if (item.EnumerateObject().Count() != (hashed ? 2 : 1) || hashed && hash.ValueKind != JsonValueKind.String ||
                entries.Any(entry => entry.Id == id.GetString()))
            {
                throw new InvalidDataException("A grant has only an ID and an optional hash, and is listed once.");
            }
            entries.Add(new Entry(id.GetString()!, hashed ? hash.GetString() : null));
        }
        return new Saved(pin.GetString()!, entries);
    }

    private void Save()
    {
        string? problem = null;
        lock (gate)
        {
            // Read inside the lock, so a later write never holds an older state.
            Entry[] allowed = [.. grants.List().Where(grant => grant.Allowed)
                .Select(grant => new Entry(grant.Id, grants.Fingerprint(grant.Id)))];
            try
            {
                Write(allowed);
                onDisk = allowed;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                problem = GiveUp(allowed);
            }
        }
        // Outside the lock, because a window may wait for its own thread here.
        if (problem is not null) warn(problem);
    }

    /// <summary>A file that still holds a removed grant would allow it again, so it must not stay.</summary>
    private string GiveUp(Entry[] allowed)
    {
        if (onDisk.All(allowed.Contains))
            return "The grants could not be saved. A new grant ends when the Host exits.";
        try
        {
            File.Delete(path);
            onDisk = [];
            return $"The grants could not be saved, so {FileName} was removed. Every grant is blocked at the next start.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return $"The grants could not be saved. A removed grant can come back at the next start. Delete {FileName}.";
        }
    }

    /// <summary>Writes a whole new file and then puts it in place, so a stop in between leaves the old file.</summary>
    private void Write(IEnumerable<Entry> entries)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(
            new { Version = 1, ClientPin = clientPin, Grants = entries.OrderBy(entry => entry.Id, StringComparer.Ordinal) },
            WriteOptions);
        Directory.CreateDirectory(folder);
        string temporary = path + ".tmp";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(json);
            file.Flush(flushToDisk: true);
        }
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temporary, path, overwrite: true);
                return;
            }
            // A virus scanner can hold the old file for a moment.
            catch (Exception error) when (attempt < 5 && error is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(20);
            }
        }
    }
}

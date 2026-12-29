using System.Text.Json;

namespace ShieldBreaker.Host.Desktop;

/// <summary>What the program remembers. Start with Windows lives only in the Run key.</summary>
internal sealed record DesktopPreferences(bool Wifi = false, string? Adb = null);

/// <summary>
/// Reads desktop.json as strictly as the other configuration files and replaces it in one step. A file that can't be
/// read counts as the defaults, so Wi-Fi stays off.
/// </summary>
internal sealed class PreferencesStore(string file)
{
    internal const string FileName = "desktop.json";
    private const int MaxBytes = 16 * 1024;
    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false, MaxDepth = 1 };

    internal (DesktopPreferences Preferences, string? Warning) Load()
    {
        const string ignored = "Program settings ignored: desktop.json is not valid. Wi-Fi is off.";
        try
        {
            if (!File.Exists(file)) return (new(), null);
            if (new FileInfo(file).Length > MaxBytes) return (new(), ignored);
            using var document = JsonDocument.Parse(TargetLaunch.ReadJson(file), Options);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 3 ||
                !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
                version.GetRawText() != "1" ||
                !root.TryGetProperty("wifi", out var wifi) ||
                wifi.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                !root.TryGetProperty("adb", out var adb) ||
                adb.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
            {
                return (new(), ignored);
            }
            return (new(wifi.GetBoolean(), adb.GetString()), null);
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException
            or InvalidOperationException)
        {
            return (new(), ignored);
        }
    }

    /// <summary>Returns false when Windows refused the write. The old file then stays whole.</summary>
    internal bool Save(DesktopPreferences preferences)
    {
        string temporary = file + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new { version = 1, wifi = preferences.Wifi, adb = preferences.Adb });
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, file, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

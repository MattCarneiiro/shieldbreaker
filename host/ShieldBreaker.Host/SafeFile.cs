namespace ShieldBreaker.Host;

/// <summary>Replaces a file in one step, so a stop in between leaves the old file whole.</summary>
internal static class SafeFile
{
    /// <summary>Writes the new content next to the file and returns the path of this temporary file.</summary>
    internal static string Prepare(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        using var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None);
        file.Write(content);
        file.Flush(flushToDisk: true);
        return temporary;
    }

    /// <summary>Puts the temporary file in place of the old one.</summary>
    internal static void Commit(string temporary, string path)
    {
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

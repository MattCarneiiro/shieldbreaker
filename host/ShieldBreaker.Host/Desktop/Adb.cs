using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace ShieldBreaker.Host.Desktop;

/// <summary>The end of one adb command. The text stays in the program, because it can hold a serial.</summary>
internal sealed record AdbResult(int ExitCode, string Output = "", string Error = "")
{
    /// <summary>adb did not answer in time.</summary>
    internal const int NoAnswer = -2;
    internal const int NotStarted = -1;
}

internal interface IAdb
{
    Task<AdbResult> Run(CancellationToken stop, params string[] arguments);
}

/// <summary>
/// Runs adb.exe without a window, with separate arguments and a time limit. The environment passes unchanged, so
/// ANDROID_ADB_SERVER_PORT applies when it is set.
/// </summary>
internal sealed class AdbProcess(string path, TimeSpan? timeLimit = null) : IAdb
{
    // The first command also starts the adb server, which takes a few seconds.
    private static readonly TimeSpan DefaultLimit = TimeSpan.FromSeconds(10);
    // That server can inherit the output pipes and hold them open for as long as it lives.
    private static readonly TimeSpan DrainLimit = TimeSpan.FromSeconds(1);
    private const int MaxOutputBytes = 64 * 1024;

    internal ProcessStartInfo StartInfo(IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(path) ?? ""
        };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        return info;
    }

    public async Task<AdbResult> Run(CancellationToken stop, params string[] arguments)
    {
        Process process;
        try
        {
            process = Process.Start(StartInfo(arguments)) ?? throw new InvalidOperationException("No process started.");
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or IOException)
        {
            return new(AdbResult.NotStarted);
        }
        using var owned = process;
        process.StandardInput.Close();
        var output = new MemoryStream();
        var failure = new MemoryStream();
        var reads = Task.WhenAll(Copy(process.StandardOutput.BaseStream, output),
            Copy(process.StandardError.BaseStream, failure));
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(stop);
        budget.CancelAfter(timeLimit ?? DefaultLimit);
        try
        {
            await process.WaitForExitAsync(budget.Token);
        }
        catch (OperationCanceledException)
        {
            // Only adb itself. The server that it may have started serves other programs too.
            try
            {
                process.Kill();
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException)
            {
                // It ended meanwhile.
            }
            stop.ThrowIfCancellationRequested();
            return new(AdbResult.NoAnswer);
        }
        await Task.WhenAny(reads, Task.Delay(DrainLimit, stop));
        return new(process.ExitCode, Text(output), Text(failure));
    }

    private static async Task Copy(Stream from, MemoryStream to)
    {
        var buffer = new byte[4096];
        try
        {
            int read;
            while ((read = await from.ReadAsync(buffer)) > 0)
                lock (to)
                    if (to.Length < MaxOutputBytes) to.Write(buffer, 0, read);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The process was released while a program that it left still held the pipe.
        }
    }

    private static string Text(MemoryStream stream)
    {
        lock (stream) return Encoding.UTF8.GetString(stream.ToArray());
    }
}

/// <summary>Where adb.exe is: the owner's choice, or else a folder of PATH. Always an absolute local path.</summary>
internal static class AdbLocation
{
    internal static bool IsUsable(string? path, Func<string, bool> fileExists) =>
        path is not null && Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal) &&
        Path.GetFileName(path).Equals("adb.exe", StringComparison.OrdinalIgnoreCase) && fileExists(path);

    internal static string? Find(string? chosen, string? pathVariable, Func<string, bool> fileExists)
    {
        if (IsUsable(chosen, fileExists)) return chosen;
        foreach (string entry in (pathVariable ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string folder = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(folder)) continue;
            string candidate = Path.Combine(folder, "adb.exe");
            if (IsUsable(candidate, fileExists)) return candidate;
        }
        return null;
    }
}

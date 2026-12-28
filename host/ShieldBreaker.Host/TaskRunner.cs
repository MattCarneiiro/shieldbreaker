using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace ShieldBreaker.Host;

internal enum RunState
{
    Running,
    Succeeded,
    Failed,
    TimedOut,
    Stopped
}

internal enum RunStart
{
    Started,
    Busy,
    Failed
}

/// <summary>The latest run. ExitCode is null unless the process exited by itself.</summary>
internal sealed record RunSnapshot(WorkspaceTask Command, RunState State, int? ExitCode, long Seconds);

/// <summary>
/// Part of the latest run's output. Id and Next say where the following part starts. Skipped means that older output
/// is missing before this part, and More that newer output is already waiting.
/// </summary>
internal sealed record OutputPart(RunSnapshot Run, long Id, long Next, byte[] Bytes, bool Skipped, bool More);

/// <summary>
/// Runs one configured command at a time for the whole Host, with no window and a closed standard input. It keeps
/// the end of the latest run's output in memory and never writes it anywhere.
/// </summary>
internal sealed class TaskRunner(string systemDirectory, Action<string> log, TimeSpan? timeLimit = null,
    TimeProvider? clock = null) : IDisposable
{
    internal const int MaxOutputBytes = 64 * 1024;
    internal static readonly TimeSpan DefaultTimeLimit = TimeSpan.FromMinutes(30);

    // A process left behind by a finished command can hold the output pipe open for as long as it lives.
    private static readonly TimeSpan DrainLimit = TimeSpan.FromSeconds(1);

    private readonly TimeSpan limit = timeLimit ?? DefaultTimeLimit;
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly Lock gate = new();
    private Run? latest;
    private long runs;
    private bool disposed;

    private sealed class Run(long id, WorkspaceTask command, ProcessTree tree, long startedAt)
    {
        internal readonly long Id = id;
        internal readonly WorkspaceTask Command = command;
        internal readonly ProcessTree Tree = tree;
        internal readonly long StartedAt = startedAt;
        internal readonly OutputTail Output = new(MaxOutputBytes);
        internal readonly CancellationTokenSource Stop = new();
        internal RunState State = RunState.Running;
        internal int? ExitCode;
        internal long Seconds;
        internal Task Completion = Task.CompletedTask;
    }

    internal RunSnapshot? Latest
    {
        get
        {
            lock (gate) return latest is null ? null : Snapshot(latest);
        }
    }

    private RunSnapshot Snapshot(Run run) => new(run.Command, run.State, run.ExitCode,
        run.State == RunState.Running ? Elapsed(run) : run.Seconds);

    /// <summary>Completes when the latest run has a result. Used to order shutdown and tests.</summary>
    internal Task Completion
    {
        get { lock (gate) return latest?.Completion ?? Task.CompletedTask; }
    }

    internal string Output()
    {
        lock (gate) return latest is null ? "" : Encoding.UTF8.GetString(latest.Output.ToArray());
    }

    /// <summary>
    /// Reads the output that follows a position. Another run or an unknown position starts near the end instead.
    /// Parts split between UTF-8 characters. Returns null when nothing has run.
    /// </summary>
    internal OutputPart? Read(long id, long position, int firstBytes, int maxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 4);
        lock (gate)
        {
            if (latest is null) return null;
            // The state is final only after the output is complete, so read it first.
            var run = Snapshot(latest);
            long total = latest.Output.Total;
            bool known = id == latest.Id && position >= 0 && position <= total;
            long wanted = known ? position : Math.Max(0, total - firstBytes);
            var (start, bytes) = latest.Output.Read(wanted, maxBytes);
            bool skipped = start > (known ? position : 0);
            int from = 0;
            if (skipped)
                while (from < Math.Min(3, bytes.Length) && (bytes[from] & 0xC0) == 0x80) from++;
            long next = start + bytes.Length;
            bool more = next < total;
            int end = bytes.Length;
            // Leave a character that is still being written, or that the limit cut, for the next part.
            if (more || run.State == RunState.Running) end -= Math.Min(IncompleteTail(bytes), end - from);
            return new(run, latest.Id, start + end, bytes[from..end], skipped, more);
        }
    }

    /// <summary>Counts the bytes of a UTF-8 character that has started but not ended.</summary>
    private static int IncompleteTail(ReadOnlySpan<byte> bytes)
    {
        for (int count = 1; count <= Math.Min(3, bytes.Length); count++)
        {
            byte value = bytes[^count];
            if ((value & 0xC0) == 0x80) continue;
            int length = value >= 0xF0 ? 4 : value >= 0xE0 ? 3 : value >= 0xC0 ? 2 : 1;
            return length > count ? count : 0;
        }
        return 0;
    }

    /// <summary>Checks the program again and starts it in the given folder. A failed start keeps the last result.</summary>
    internal RunStart Start(WorkspaceTask command, string folder)
    {
        lock (gate)
        {
            if (disposed) return RunStart.Failed;
            if (latest?.State == RunState.Running) return RunStart.Busy;
            Process? process = null;
            try
            {
                if (!Path.IsPathFullyQualified(systemDirectory) || !Directory.Exists(folder) ||
                    !TaskLaunch.CheckProgram(command.Program, command.Arguments, File.Exists)) return RunStart.Failed;
                process = Process.Start(TaskLaunch.StartInfo(command, folder, systemDirectory));
                if (process is null) return RunStart.Failed;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception
                or InvalidOperationException)
            {
                process?.Dispose();
                return RunStart.Failed;
            }
            var run = new Run(++runs, command, ProcessTree.Attach(process), time.GetTimestamp());
            latest = run;
            run.Completion = Task.Run(() => Watch(process, run));
            return RunStart.Started;
        }
    }

    /// <summary>Asks the running command to stop. Returns it, or null when nothing is running.</summary>
    internal WorkspaceTask? Stop()
    {
        lock (gate)
        {
            if (latest is not { State: RunState.Running } run) return null;
            run.Stop.Cancel();
            return run.Command;
        }
    }

    public void Dispose()
    {
        Task completion;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            if (latest is { State: RunState.Running } run)
            {
                run.Stop.Cancel();
                // Stop the tree here too, because the Host may exit before the watcher runs.
                run.Tree.Kill();
            }
            completion = latest?.Completion ?? Task.CompletedTask;
        }
        completion.Wait(TimeSpan.FromSeconds(5));
    }

    private async Task Watch(Process process, Run run)
    {
        var state = RunState.Stopped;
        int? exitCode = null;
        try
        {
            process.StandardInput.Close();
            var output = Task.WhenAll(Copy(process.StandardOutput.BaseStream, run.Output),
                Copy(process.StandardError.BaseStream, run.Output));
            bool byItself = true;
            using (var timeout = new CancellationTokenSource(limit, time))
            using (var either = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, run.Stop.Token))
            {
                try
                {
                    await process.WaitForExitAsync(either.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // After a stop, an exit is the Host's doing. At the time limit, the process may have just finished.
                    byItself = !run.Stop.IsCancellationRequested && process.HasExited;
                }
            }
            if (byItself)
            {
                exitCode = process.ExitCode;
                state = exitCode == 0 ? RunState.Succeeded : RunState.Failed;
            }
            else
            {
                state = run.Stop.IsCancellationRequested ? RunState.Stopped : RunState.TimedOut;
                run.Tree.Kill();
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            }
            await Task.WhenAny(output, Task.Delay(DrainLimit)).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or Win32Exception or InvalidOperationException
            or TimeoutException)
        {
            run.Tree.Kill();
        }
        finally
        {
            long seconds;
            lock (gate)
            {
                // Under the lock, so a Host exit never uses a job that is being closed.
                if (state is RunState.Succeeded or RunState.Failed) run.Tree.Release();
                else run.Tree.Dispose();
                seconds = run.Seconds = Elapsed(run);
                run.State = state;
                run.ExitCode = exitCode;
            }
            process.Dispose();
            log($"The {TaskLaunch.Wire(run.Command.Kind)} {run.Command.Name} in {run.Command.Workspace} " +
                $"{Describe(state, exitCode)} after {seconds} s.");
        }
    }

    internal static string Describe(RunState state, int? exitCode) => state switch
    {
        RunState.Running => "is running",
        RunState.Succeeded => "succeeded with exit code 0",
        RunState.Failed => $"failed with exit code {exitCode}",
        RunState.TimedOut => "timed out",
        RunState.Stopped => "was stopped",
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };

    private long Elapsed(Run run) => (long)time.GetElapsedTime(run.StartedAt).TotalSeconds;

    private static async Task Copy(Stream stream, OutputTail output)
    {
        using (stream)
        {
            var buffer = new byte[4096];
            try
            {
                while (await stream.ReadAsync(buffer).ConfigureAwait(false) is int count && count > 0)
                    output.Write(buffer.AsSpan(0, count));
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException)
            {
                // The process tree closed the pipe.
            }
        }
    }
}

/// <summary>Keeps the last bytes written to it.</summary>
internal sealed class OutputTail(int capacity)
{
    private readonly byte[] buffer = new byte[capacity];
    private readonly Lock gate = new();
    private int start;
    private int length;
    private long total;

    /// <summary>All bytes written so far, including the ones that are gone.</summary>
    internal long Total
    {
        get { lock (gate) return total; }
    }

    internal void Write(ReadOnlySpan<byte> data)
    {
        lock (gate)
        {
            total += data.Length;
            if (data.Length >= buffer.Length)
            {
                data[^buffer.Length..].CopyTo(buffer);
                start = 0;
                length = buffer.Length;
                return;
            }
            int end = (start + length) % buffer.Length;
            int first = Math.Min(data.Length, buffer.Length - end);
            data[..first].CopyTo(buffer.AsSpan(end));
            data[first..].CopyTo(buffer);
            start = (start + Math.Max(0, length + data.Length - buffer.Length)) % buffer.Length;
            length = Math.Min(buffer.Length, length + data.Length);
        }
    }

    internal byte[] ToArray() => Read(0, buffer.Length).Bytes;

    /// <summary>Reads from a position in everything written, or from the oldest byte still kept.</summary>
    internal (long Start, byte[] Bytes) Read(long position, int maxBytes)
    {
        lock (gate)
        {
            long oldest = total - length;
            long from = Math.Clamp(position, oldest, total);
            var copy = new byte[(int)Math.Min(maxBytes, total - from)];
            int at = (int)((start + (from - oldest)) % buffer.Length);
            int first = Math.Min(copy.Length, buffer.Length - at);
            buffer.AsSpan(at, first).CopyTo(copy);
            buffer.AsSpan(0, copy.Length - first).CopyTo(copy.AsSpan(first));
            return (from, copy);
        }
    }
}

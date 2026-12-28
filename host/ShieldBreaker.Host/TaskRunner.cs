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
    private bool disposed;

    private sealed class Run(WorkspaceTask command, ProcessTree tree, long startedAt)
    {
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
            lock (gate)
                return latest is null ? null : new(latest.Command, latest.State, latest.ExitCode,
                    latest.State == RunState.Running ? Elapsed(latest) : latest.Seconds);
        }
    }

    /// <summary>Completes when the latest run has a result. Used to order shutdown and tests.</summary>
    internal Task Completion
    {
        get { lock (gate) return latest?.Completion ?? Task.CompletedTask; }
    }

    internal string Output()
    {
        lock (gate) return latest is null ? "" : Encoding.UTF8.GetString(latest.Output.ToArray());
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
            var run = new Run(command, ProcessTree.Attach(process), time.GetTimestamp());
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
            using (var timeout = new CancellationTokenSource(limit))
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

    internal void Write(ReadOnlySpan<byte> data)
    {
        lock (gate)
        {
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

    internal byte[] ToArray()
    {
        lock (gate)
        {
            var copy = new byte[length];
            int first = Math.Min(length, buffer.Length - start);
            buffer.AsSpan(start, first).CopyTo(copy);
            buffer.AsSpan(0, length - first).CopyTo(copy.AsSpan(first));
            return copy;
        }
    }
}

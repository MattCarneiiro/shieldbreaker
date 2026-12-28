using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host.Tests;

/// <summary>Runs short-lived batch files from a temporary folder whose name contains a space.</summary>
public sealed class TaskRunnerTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("shield tasks ").FullName;
    private readonly List<string> log = [];

    public void Dispose()
    {
        // A killed process can hold its working folder for a moment.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (Exception error) when (attempt < 50 && error is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }

    private TaskRunner Runner(TimeProvider? clock = null) => new(Environment.SystemDirectory,
        line => { lock (log) log.Add(line); }, clock: clock);

    /// <summary>Holds the time limit of a run until the test lets it pass.</summary>
    private sealed class LimitClock : TimeProvider
    {
        private readonly TaskCompletionSource<Action> limit = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Assert.Equal(TaskRunner.DefaultTimeLimit, dueTime);
            limit.SetResult(() => callback(state));
            return new Idle();
        }

        internal async Task PassLimit() => (await limit.Task.WaitAsync(TimeSpan.FromSeconds(30)))();

        private sealed class Idle : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private WorkspaceTask Script(string name, string body, params string[] args)
    {
        string path = Path.Combine(folder, name + " script.cmd");
        File.WriteAllText(path, "@echo off\r\n" + body.ReplaceLineEndings("\r\n") + "\r\n");
        return new("Scratch", name, TaskKind.Task, path, args);
    }

    private static async Task<RunSnapshot> Finish(TaskRunner runner)
    {
        await runner.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        return runner.Latest!;
    }

    [Fact]
    public async Task PassesArgumentsWithSpacesToABatchFileWhosePathHasSpaces()
    {
        using var runner = Runner();
        var task = Script("echo", "echo first=[%~1] second=[%~2] third=[%~3] fourth=[%~4]\r\necho in=[%CD%]\r\necho to error 1>&2",
            "two words", "k=v", "", "(x) y");
        Assert.Equal(RunStart.Started, runner.Start(task, folder));
        var result = await Finish(runner);
        Assert.Equal((RunState.Succeeded, 0), (result.State, result.ExitCode));
        Assert.Contains("first=[two words] second=[k=v] third=[] fourth=[(x) y]", runner.Output());
        Assert.Contains($"in=[{folder}]", runner.Output(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("to error", runner.Output());
        Assert.Contains("echo in Scratch succeeded with exit code 0", Assert.Single(log));
    }

    [Fact]
    public async Task ReportsAFailingExitCodeAndClosesStandardInput()
    {
        using var runner = Runner();
        Assert.Equal(RunStart.Started, runner.Start(Script("fail", "set /p answer=\r\nexit /b 7"), folder));
        var result = await Finish(runner);
        Assert.Equal((RunState.Failed, 7), (result.State, result.ExitCode));
    }

    [Fact]
    public async Task RunsOneCommandAtATimeAndAStopKillsTheWholeTree()
    {
        using var runner = Runner();
        var tree = Tree();
        Assert.Equal(RunStart.Started, runner.Start(tree, folder));
        Assert.Equal(RunState.Running, runner.Latest!.State);
        Assert.Null(runner.Latest.ExitCode);
        Assert.Equal(RunStart.Busy, runner.Start(Script("other", "exit /b 0"), folder));
        Assert.Equal("tree", runner.Latest.Command.Name);
        await ChildStarted();
        Assert.Equal(tree, runner.Stop());
        var result = await Finish(runner);
        Assert.Equal((RunState.Stopped, null), (result.State, result.ExitCode));
        await ChildNeverFinishes();
        Assert.Null(runner.Stop());
    }

    [Fact]
    public async Task TheTimeLimitStopsTheTree()
    {
        // The limit passes only after the child has started, however busy the PC is.
        var clock = new LimitClock();
        using var runner = Runner(clock: clock);
        Assert.Equal(RunStart.Started, runner.Start(Tree(), folder));
        await ChildStarted();
        await clock.PassLimit();
        var result = await Finish(runner);
        Assert.Equal((RunState.TimedOut, null), (result.State, result.ExitCode));
        await ChildNeverFinishes();
    }

    [Fact]
    public async Task ExitingTheHostStopsTheTreeAndRefusesNewRuns()
    {
        using var runner = Runner();
        Assert.Equal(RunStart.Started, runner.Start(Tree(), folder));
        await ChildStarted();
        runner.Dispose();
        Assert.Equal(RunState.Stopped, runner.Latest!.State);
        Assert.Equal(RunStart.Failed, runner.Start(Script("late", "exit /b 0"), folder));
        await ChildNeverFinishes();
    }

    [Fact]
    public async Task AProcessLeftBehindDoesNotHoldTheRunOpen()
    {
        using var runner = Runner();
        Assert.Equal(RunStart.Started, runner.Start(Script("server", "start /b ping -n 6 127.0.0.1\r\nexit /b 0"), folder));
        var started = DateTime.UtcNow;
        var result = await Finish(runner);
        Assert.Equal(RunState.Succeeded, result.State);
        Assert.InRange(DateTime.UtcNow - started, TimeSpan.Zero, TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task KeepsOnlyTheEndOfTheOutput()
    {
        using var runner = Runner();
        Assert.Equal(RunStart.Started, runner.Start(Script("noisy",
            "echo FIRST-LINE\r\nfor /l %%i in (1,1,2500) do echo 0123456789012345678901234567890\r\necho LAST-LINE"), folder));
        await Finish(runner);
        string output = runner.Output();
        Assert.Equal(TaskRunner.MaxOutputBytes, output.Length);
        Assert.DoesNotContain("FIRST-LINE", output);
        Assert.EndsWith("LAST-LINE\r\n", output);
    }

    [Fact]
    public async Task RechecksTheProgramAndTheFolderAndKeepsTheLastResultWhenItCannotStart()
    {
        using var runner = Runner();
        var task = Script("once", "exit /b 0");
        Assert.Equal(RunStart.Started, runner.Start(task, folder));
        await Finish(runner);
        Assert.Equal(RunStart.Failed, runner.Start(task, Path.Combine(folder, "absent")));
        File.Delete(task.Program);
        Assert.Equal(RunStart.Failed, runner.Start(task, folder));
        string broken = Path.Combine(folder, "broken.exe");
        File.WriteAllText(broken, "not a program");
        Assert.Equal(RunStart.Failed, runner.Start(new("Scratch", "broken", TaskKind.Task, broken, []), folder));
        Assert.Equal(("once", RunState.Succeeded), (runner.Latest!.Command.Name, runner.Latest.State));
    }

    [Fact]
    public async Task ConsoleCommandsListShowOutputWithoutControlCharactersAndStop()
    {
        using var runner = Runner();
        var task = Script("colour", "echo \u001b[31mred\u0007", "a b");
        var console = new CommandDispatcher(new TaskCommands([task], runner));
        Assert.Equal($"Scratch / colour [task]: {task.Program} \"a b\"", console.Dispatch("task.list").Message);
        Assert.Equal("Nothing has run yet.", console.Dispatch("task.output").Message);
        Assert.Equal("Nothing is running.", console.Dispatch("task.stop").Message);
        runner.Start(task, folder);
        await Finish(runner);
        string output = console.Dispatch("task.output").Message!;
        Assert.StartsWith("Output of colour in Scratch, which succeeded with exit code 0, ", output);
        Assert.Contains("[31mred", output);
        Assert.DoesNotContain('\u001b', output);
        Assert.DoesNotContain('\u0007', output);
        Assert.Contains("Last run: colour in Scratch", console.Dispatch("task.list").Message);
        Assert.StartsWith("No tasks configured.", new CommandDispatcher(new TaskCommands([], runner))
            .Dispatch("task.list").Message);
    }

    [Fact]
    public void TheOutputTailWrapsAround()
    {
        var tail = new OutputTail(5);
        Assert.Empty(tail.ToArray());
        tail.Write("abc"u8);
        tail.Write("def"u8);
        Assert.Equal("bcdef"u8.ToArray(), tail.ToArray());
        tail.Write("gh"u8);
        Assert.Equal("defgh"u8.ToArray(), tail.ToArray());
        tail.Write("0123456789"u8);
        Assert.Equal("56789"u8.ToArray(), tail.ToArray());
        tail.Write("x"u8);
        Assert.Equal("6789x"u8.ToArray(), tail.ToArray());
        Assert.Equal(19, tail.Total);
        Assert.Equal((14L, "67"), Tail(0, 2));
        Assert.Equal((17L, "9x"), Tail(17, 9));
        Assert.Equal((19L, ""), Tail(19, 9));

        (long, string) Tail(long position, int maxBytes)
        {
            var (start, bytes) = tail.Read(position, maxBytes);
            return (start, System.Text.Encoding.ASCII.GetString(bytes));
        }
    }

    // A grandchild marks its start, then writes a second file after about three seconds unless it is stopped.
    private WorkspaceTask Tree()
    {
        string child = Path.Combine(folder, "child.cmd");
        File.WriteAllText(child, "@echo off\r\necho started> started.txt\r\nping -n 4 127.0.0.1 >nul\r\necho done> done.txt\r\n");
        return Script("tree", "start /b cmd /d /c .\\child.cmd\r\nping -n 30 127.0.0.1 >nul");
    }

    private async Task ChildStarted()
    {
        for (int attempt = 0; attempt < 100 && !File.Exists(Path.Combine(folder, "started.txt")); attempt++)
            await Task.Delay(50);
        Assert.True(File.Exists(Path.Combine(folder, "started.txt")));
    }

    private async Task ChildNeverFinishes()
    {
        await Task.Delay(TimeSpan.FromSeconds(4));
        Assert.False(File.Exists(Path.Combine(folder, "done.txt")));
    }
}

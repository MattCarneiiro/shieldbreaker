using System.Diagnostics;

namespace ShieldBreaker.Host.Tests.Security;

/// <summary>What the Host starts must be exactly what the owner listed.</summary>
public sealed class SecurityLaunchTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sb-security-" + Guid.NewGuid().ToString("N"));

    public SecurityLaunchTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Theory]
    [InlineData("a,b", "a")]
    [InlineData("a;b", "a")]
    [InlineData("a=b", "a")]
    [InlineData("My Scripts (old)", "My")]
    public void ABatchScriptRunsThePinnedFileAndNotOneNamedAfterPartOfItsPath(string folder, string decoy)
    {
        if (!OperatingSystem.IsWindows()) return;
        string marker = Path.Combine(root, "ran.txt");
        string pinned = Path.Combine(Directory.CreateDirectory(Path.Combine(root, folder)).FullName, "x.cmd");
        File.WriteAllText(pinned, $"@echo pinned> \"{marker}\"\r\n");
        File.WriteAllText(Path.Combine(root, decoy + ".cmd"), $"@echo decoy> \"{marker}\"\r\n");
        Assert.Equal(ScriptKind.Batch, ScriptLaunch.Check(pinned));

        var info = ScriptLaunch.StartInfo(new AuthorizedScript(1, pinned, new string('A', 64), ScriptKind.Batch),
            Environment.SystemDirectory);
        using var process = Process.Start(info)!;
        Assert.True(process.WaitForExit(20_000));

        Assert.Equal("pinned", File.ReadAllText(marker).Trim());
    }

    [Theory]
    [InlineData("a[1]")]
    [InlineData("a[b")]
    [InlineData("b]a")]
    public void APowerShellPathThatReadsAsAWildcardIsRefused(string folder)
    {
        // powershell.exe -File expands brackets, so a pinned a[1]\x.ps1 would run a1\x.ps1.
        Assert.Null(ScriptLaunch.Check(Path.Combine(root, folder, "x.ps1")));
        Assert.Equal(ScriptKind.Batch, ScriptLaunch.Check(Path.Combine(root, folder, "x.cmd")));
    }

    [Fact]
    public void GitIsNeverTakenFromARelativeEntryOfThePath()
    {
        File.WriteAllText(Path.Combine(root, OperatingSystem.IsWindows() ? "git.exe" : "git"), "");
        string relative = Path.GetRelativePath(Environment.CurrentDirectory, root);
        // From another drive there is no relative form, and then there is nothing to check.
        if (Path.IsPathFullyQualified(relative)) return;

        Assert.Null(GitStatus.FindExecutable(string.Join(Path.PathSeparator, ".", relative, "")));
        Assert.NotNull(GitStatus.FindExecutable(root));
    }

    [Fact]
    public void AFolderTargetCannotBeReplacedByAProgramNextToIt()
    {
        // Without the separator the shell prefers a sibling such as Projects.cmd over the folder.
        string folder = Directory.CreateDirectory(Path.Combine(root, "Projects")).FullName;
        File.WriteAllText(folder + ".cmd", "");
        var started = new List<string>();

        foreach (string path in new[] { folder, folder + "\\" })
        {
            Assert.True(TargetLaunch.TryOpen(new LaunchTarget(1, path, TargetKind.Folder), TargetLaunch.Probe, info =>
            {
                started.Add(info.FileName);
                return true;
            }));
        }

        Assert.Equal(new[] { folder + "\\", folder + "\\" }, started);
    }

    [Fact]
    public void AFileWithoutAnExtensionIsRefusedBecauseTheShellMayRunAProgramWithItsName()
    {
        string file = Path.Combine(root, "notes");
        File.WriteAllText(file, "text");

        Assert.Null(TargetLaunch.Check(file, TargetLaunch.Probe));
        Assert.False(TargetLaunch.TryOpen(new LaunchTarget(1, file, TargetKind.File), TargetLaunch.Probe,
            _ => throw new InvalidOperationException("Unexpected start")));
    }
}

using ShieldBreaker.Host.Toolkit;

namespace ShieldBreaker.Host.Tests.Toolkit;

public sealed class ToolkitCommandTests
{
    [Theory]
    [InlineData(@"C:\Apps\ShieldBreaker.Host.exe", @"'C:\Apps\ShieldBreaker.Host.exe'")]
    [InlineData(@"C:\My $apps\it's here\ShieldBreaker.Host.exe", @"'C:\My $apps\it''s here\ShieldBreaker.Host.exe'")]
    [InlineData("C:\\a\u2019b\\h.exe", "'C:\\a\u2019\u2019b\\h.exe'")]
    public void ThePathIsQuotedForPowerShell(string path, string quoted) =>
        Assert.Equal($"claude mcp add --scope user shieldbreaker '--' {quoted} --toolkit", ToolkitCommand.For(path));
}

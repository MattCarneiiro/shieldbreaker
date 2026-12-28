namespace ShieldBreaker.Host.Tests;

public sealed class AgentDiffTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("\n", "+")]
    [InlineData("a", "+a")]
    [InlineData("a\n", "+a")]
    [InlineData("a\n\n-b\n", "+a\n+\n+-b")]
    public void EveryLineOfAContentGetsASign(string content, string diff) =>
        Assert.Equal(diff, AgentDiff.Lines(content, '+'));

    [Theory]
    [InlineData("a", "b", "-a\n+b")]
    [InlineData("a\nb\nc", "a\nx\nc", " a\n-b\n+x\n c")]
    [InlineData("a\nc", "a\nb\nc", " a\n+b\n c")]
    [InlineData("a\nb\nc", "a\nc", " a\n-b\n c")]
    [InlineData("a\na", "a", " a\n-a")]
    [InlineData("", "a\nb", "+a\n+b")]
    [InlineData("a", "", "-a")]
    [InlineData("a", "a", " a")]
    public void OnlyTheReplacedLinesAreMarked(string before, string after, string diff) =>
        Assert.Equal(diff, AgentDiff.Replacement(before, after));

    [Fact]
    public void TheContentOfAnAddedOrDeletedFileGetsItsSigns()
    {
        Assert.Equal("+# Title\n+\n+- item\n++plus", FromCodex(AgentChangeKind.Added, "# Title\n\n- item\n+plus\n"));
        Assert.Equal("-- item\n--- other", FromCodex(AgentChangeKind.Deleted, "- item\n-- other\n"));
        // Content that only looks like a diff keeps every sign.
        Assert.Equal("+@@ -1 +1 @@\n+x", FromCodex(AgentChangeKind.Added, "@@ -1 +1 @@\nx"));
        Assert.Equal("+--- a/x\n++++ b/x\n+@@ -1 +1 @@", FromCodex(AgentChangeKind.Added,
            "--- a/x\n+++ b/x\n@@ -1 +1 @@"));
    }

    [Fact]
    public void ASignedDiffIsNotSignedAgain()
    {
        Assert.Equal("@@ -0,0 +1,2 @@\n+a\n+b", FromCodex(AgentChangeKind.Added, "@@ -0,0 +1,2 @@\n+a\n+b"));
        Assert.Equal("@@ -1,2 +0,0 @@\n-a\n-b", FromCodex(AgentChangeKind.Deleted, "@@ -1,2 +0,0 @@\n-a\n-b"));
        Assert.Equal("@@ -0,0 +1 @@\n+a", FromCodex(AgentChangeKind.Added,
            "--- /dev/null\n+++ C:\\Work\\Shield\\a\n@@ -0,0 +1 @@\n+a"));
    }

    [Fact]
    public void AnUpdateKeepsItsDiffWithoutFileNamesAndTheNewPath()
    {
        const string diff = "@@ -1 +1 @@\n-a\n+b\n";
        Assert.Equal(diff, FromCodex(AgentChangeKind.Modified, diff));
        Assert.Equal(diff, FromCodex(AgentChangeKind.Modified, "--- C:\\x\n+++ C:\\x\n" + diff));
        Assert.Equal(diff, FromCodex(AgentChangeKind.Modified, "diff --git a/x b/x\nindex 1..2\n" + diff));
        Assert.Equal(diff, AgentDiff.FromCodex(AgentChangeKind.Modified, diff + "\n\nMoved to: C:\\y", "C:\\y"));
        Assert.Equal("", AgentDiff.FromCodex(AgentChangeKind.Modified, "\n\nMoved to: C:\\y", "C:\\y"));
    }

    private static string FromCodex(AgentChangeKind kind, string diff) => AgentDiff.FromCodex(kind, diff, null);
}

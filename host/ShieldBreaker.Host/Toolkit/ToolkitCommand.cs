namespace ShieldBreaker.Host.Toolkit;

/// <summary>The command that adds the toolkit to Claude Code. The program only shows it and never runs it.</summary>
internal static class ToolkitCommand
{
    internal const string Program = "ShieldBreaker.Host.exe";

    /// <summary>For PowerShell and for every folder of the current user.</summary>
    internal static string For(string hostPath) =>
        // Quoted, because PowerShell drops a bare -- before a script such as claude.ps1.
        $"claude mcp add --scope user shieldbreaker '--' {Quote(hostPath)} --toolkit";

    // Inside single quotes PowerShell expands nothing, and doubles every character that it reads as such a quote.
    private static string Quote(string text)
    {
        foreach (char quote in "'\u2018\u2019\u201A\u201B") text = text.Replace($"{quote}", $"{quote}{quote}");
        return $"'{text}'";
    }
}

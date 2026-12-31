using System.Runtime.InteropServices;
using ShieldBreaker.Desktop.Look;
using ShieldBreaker.Host.Toolkit;

namespace ShieldBreaker.Desktop;

/// <summary>
/// The part of Settings about Claude: the command that adds the toolkit, and a button that copies it. The program
/// runs nothing and changes no settings of Claude.
/// </summary>
internal sealed class ClaudeSettings : TableLayoutPanel
{
    private readonly TextBox command = new()
    {
        ReadOnly = true, Multiline = true, WordWrap = true, AccessibleName = "Command that adds the toolkit",
        ScrollBars = ScrollBars.Vertical
    };
    private readonly Label result = Ui.Wrapping();

    internal ClaudeSettings()
    {
        Dock = DockStyle.Fill;
        BackColor = Color.Transparent;
        Margin = new(0);
        ColumnCount = 1;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AccessibleName = "Claude";

        string path = Path.Combine(AppContext.BaseDirectory, ToolkitCommand.Program);
        bool there = File.Exists(path);
        command.Text = ToolkitCommand.For(path);
        command.Font = Typeface.Mono(9);
        var frame = new FieldFrame(command, fills: true) { Dock = DockStyle.Fill };
        var copy = Ui.Command("&Copy", "Copy the command", Copy);
        copy.Anchor = AnchorStyles.Left;
        if (!there) result.Text = $"{ToolkitCommand.Program} is missing next to this program. Install ShieldBreaker again.";
        copy.Enabled = there;

        Add(Ui.Title("Let Claude set up the screen"));
        Add(Ui.Wrapping("Claude can then show on the tablet what you ask for, such as \"show only VS Code and the " +
            "code review\". To add the toolkit to Claude Code, run this command in PowerShell:"));
        Add(frame, height: 96);
        Add(copy);
        Add(result);
        Add(Ui.Wrapping("Placing a piece allows what it needs on this PC, the keyboard, the mouse and scripts too. " +
            "ShieldBreaker tells you about each change, and you can undo it. It works while this program runs.\n\n" +
            "To remove it, run: claude mcp remove --scope user shieldbreaker"));
        // Takes what is left, so that the rows stay together at the top.
        RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        RowCount++;
    }

    private void Add(Control control, int height = 0)
    {
        RowStyles.Add(height > 0 ? new RowStyle(SizeType.Absolute, height) : new RowStyle(SizeType.AutoSize));
        Controls.Add(control, 0, RowStyles.Count - 1);
        RowCount = RowStyles.Count;
    }

    // The scale of the window reaches the controls, and this one row of a fixed height follows it here.
    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        foreach (RowStyle row in RowStyles)
        {
            if (row.SizeType == SizeType.Absolute) row.Height *= factor.Height;
        }
    }

    private void Copy()
    {
        try
        {
            Clipboard.SetText(command.Text);
            Ui.Say(result, "Copied.");
        }
        catch (ExternalException)
        {
            Ui.Say(result, "Another program holds the clipboard. Try again, or select the command and copy it.");
        }
    }
}

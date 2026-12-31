using System.Windows.Forms.Automation;
using ShieldBreaker.Desktop.Look;

namespace ShieldBreaker.Desktop;

/// <summary>The controls that every window of the program builds in the same way.</summary>
internal static class Ui
{
    internal static Label Caption(string text) => new()
    {
        Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new(3, 6, 12, 3), BackColor = Color.Transparent
    };

    // Anchored on both sides, a label wraps inside its column instead of being cut.
    internal static Label Wrapping(string text = "") => new()
    {
        Text = text, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new(3, 6, 3, 3),
        BackColor = Color.Transparent,
        // These texts can hold a &, which would otherwise mark a key.
        UseMnemonic = false
    };

    /// <summary>The name of a part of a window.</summary>
    internal static Label Title(string text, float size = 13) => new()
    {
        Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new(3, 6, 3, 6), BackColor = Color.Transparent,
        Font = Typeface.Facet(size)
    };

    internal static Button Command(string text, string name, Action? click = null, string? glyph = null)
    {
        var button = new ShardButton(text, name, glyph);
        if (click is not null) button.Click += (_, _) => click();
        return button;
    }

    internal static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, BackColor = Color.Transparent, Margin = new(0)
        };
        row.Controls.AddRange(controls);
        return row;
    }

    /// <summary>One column. A control that fills takes the space that the others leave.</summary>
    internal static TableLayoutPanel Column(params (Control Control, bool Fills)[] rows)
    {
        var column = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows.Length, Margin = new(0), BackColor = Color.Transparent
        };
        column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < rows.Length; i++)
        {
            column.RowStyles.Add(rows[i].Fills ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            column.Controls.Add(rows[i].Control, 0, i);
        }
        return column;
    }

    /// <summary>Shows a result and lets a screen reader say it.</summary>
    internal static void Say(Label label, string text)
    {
        label.Text = text;
        label.AccessibilityObject.RaiseAutomationNotification(AutomationNotificationKind.ActionCompleted,
            AutomationNotificationProcessing.ImportantMostRecent, text);
    }

    internal static void Tell(IWin32Window owner, string text) => MessageDialog.Tell(owner, text);

    /// <summary>The safe answer is the default. The action names what a yes does.</summary>
    internal static bool Ask(IWin32Window? owner, string question, string action) => MessageDialog.Ask(owner, question, action);

    internal static string? PickFile(IWin32Window owner, string title, string filter, string current = "")
    {
        using var dialog = new OpenFileDialog
        {
            Title = title, Filter = filter, CheckFileExists = true, InitialDirectory = FolderOf(current),
            // Otherwise a shortcut is replaced by what it opens, which the owner did not see.
            DereferenceLinks = false
        };
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
    }

    internal static string? PickFolder(IWin32Window owner, string title, string current = "")
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = title, UseDescriptionForTitle = true, InitialDirectory = FolderOf(current)
        };
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.SelectedPath : null;
    }

    private static string FolderOf(string path)
    {
        try
        {
            string? folder = Path.IsPathFullyQualified(path) ? Path.GetDirectoryName(path) : null;
            return Directory.Exists(folder) ? folder : "";
        }
        catch (ArgumentException)
        {
            return "";
        }
    }
}

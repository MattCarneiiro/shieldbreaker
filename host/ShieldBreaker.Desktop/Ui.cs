using System.Windows.Forms.Automation;

namespace ShieldBreaker.Desktop;

/// <summary>The controls that every window of the program builds in the same way.</summary>
internal static class Ui
{
    internal static Label Caption(string text) => new()
    {
        Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new(3, 6, 3, 3)
    };

    // Anchored on both sides, a label wraps inside its column instead of being cut.
    internal static Label Wrapping(string text = "") => new()
    {
        Text = text, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new(3, 6, 3, 3),
        // These texts can hold a &, which would otherwise mark a key.
        UseMnemonic = false
    };

    internal static Button Command(string text, string name, Action? click = null)
    {
        var button = new Button { Text = text, AutoSize = true, AccessibleName = name };
        if (click is not null) button.Click += (_, _) => click();
        return button;
    }

    internal static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
        row.Controls.AddRange(controls);
        return row;
    }

    /// <summary>One column. A control that fills takes the space that the others leave.</summary>
    internal static TableLayoutPanel Column(params (Control Control, bool Fills)[] rows)
    {
        var column = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows.Length, Padding = new(8)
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

    internal static void Tell(IWin32Window owner, string text) =>
        MessageBox.Show(owner, text, "ShieldBreaker", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    /// <summary>The safe answer is the default.</summary>
    internal static bool Ask(IWin32Window owner, string question) =>
        MessageBox.Show(owner, question, "ShieldBreaker", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;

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

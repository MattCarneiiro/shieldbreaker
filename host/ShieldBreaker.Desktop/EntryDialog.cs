using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Desktop;

/// <summary>
/// Asks for the fields of one entry. OK runs the check: a wrong field gets the focus and its reason shows, and the
/// dialog stays open.
/// </summary>
internal sealed class EntryDialog : Form
{
    private readonly TableLayoutPanel fields = new()
    {
        Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true, Padding = new(8)
    };
    private readonly Dictionary<string, Control> inputs = new(StringComparer.Ordinal);
    private readonly Label problem = Ui.Wrapping();

    internal EntryDialog(string title)
    {
        SuspendLayout();
        Text = title;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(560, 200);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        // Text with the word Error, not only a color, says that something is wrong.
        problem.ForeColor = Color.Firebrick;
        if (SystemInformation.HighContrast) problem.ForeColor = SystemColors.WindowText;
        Controls.Add(fields);
    }

    internal TextBox AddText(string field, string value, string hint = "")
    {
        var input = new TextBox { Text = value, PlaceholderText = hint, Dock = DockStyle.Fill };
        Add(field, input);
        return input;
    }

    internal TextBox AddPath(string field, string value, Func<IWin32Window, string, string?> browse)
    {
        var input = new TextBox { Text = value, Dock = DockStyle.Fill };
        var button = Ui.Command("&Browse...", $"Choose the {field.ToLowerInvariant()}", () =>
        {
            if (browse(this, input.Text) is { } path) input.Text = path;
        });
        Add(field, input, button);
        return input;
    }

    internal TextBox AddLines(string field, string value)
    {
        var input = new TextBox
        {
            Text = value, Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, WordWrap = false,
            ScrollBars = ScrollBars.Both, Height = 96
        };
        Add(field, input);
        return input;
    }

    internal ComboBox AddChoice(string field, IEnumerable<string> choices, int selected)
    {
        var input = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        input.Items.AddRange([.. choices]);
        if (selected >= 0 && selected < input.Items.Count) input.SelectedIndex = selected;
        Add(field, input);
        return input;
    }

    internal void AddNote(string text)
    {
        var note = Ui.Wrapping(text);
        fields.Controls.Add(note, 1, fields.RowCount);
        fields.SetColumnSpan(note, 2);
        fields.RowCount++;
    }

    private void Add(string field, Control input, Control? button = null)
    {
        input.AccessibleName = field;
        inputs[field] = input;
        fields.Controls.Add(Ui.Caption(field), 0, fields.RowCount);
        fields.Controls.Add(input, 1, fields.RowCount);
        if (button is null) fields.SetColumnSpan(input, 2);
        else fields.Controls.Add(button, 2, fields.RowCount);
        fields.RowCount++;
    }

    /// <summary>Shows the dialog until the check returns null or the owner cancels.</summary>
    internal bool Run(IWin32Window owner, Func<FieldProblem?> check)
    {
        fields.Controls.Add(problem, 0, fields.RowCount);
        fields.SetColumnSpan(problem, 3);
        fields.RowCount++;
        var ok = Ui.Command("OK", "OK", () =>
        {
            if (check() is { } wrong)
            {
                Ui.Say(problem, $"Error in {wrong.Field}: {wrong.Text}");
                Fit();
                if (inputs.TryGetValue(wrong.Field, out var input)) input.Focus();
                return;
            }
            DialogResult = DialogResult.OK;
        });
        var cancel = Ui.Command("Cancel", "Cancel");
        cancel.DialogResult = DialogResult.Cancel;
        var buttons = Ui.Row(cancel, ok);
        buttons.FlowDirection = FlowDirection.RightToLeft;
        // Tab follows what the eye sees: OK, then Cancel.
        (ok.TabIndex, cancel.TabIndex) = (0, 1);
        fields.Controls.Add(buttons, 0, fields.RowCount);
        fields.SetColumnSpan(buttons, 3);
        fields.RowCount++;
        AcceptButton = ok;
        CancelButton = cancel;
        ResumeLayout(performLayout: true);
        Load += (_, _) => Fit();
        return ShowDialog(owner) == DialogResult.OK;
    }

    private void Fit() => ClientSize = new Size(ClientSize.Width,
        fields.GetPreferredSize(new Size(ClientSize.Width, 0)).Height);
}

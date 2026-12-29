namespace ShieldBreaker.Desktop;

/// <summary>
/// A list with its buttons. The rows come from the settings each time, so the list holds no state of its own. While
/// the file has an error, the list shows why and changes nothing.
/// </summary>
internal sealed class EntryList<T> : TableLayoutPanel where T : class
{
    private readonly ListView view = new()
    {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
        ShowItemToolTips = true, HeaderStyle = ColumnHeaderStyle.Nonclickable
    };
    private readonly Func<IEnumerable<T>> entries;
    private readonly Func<T, string[]> cells;
    private readonly int[] widths;
    private readonly List<(Button Button, Func<T?, bool> Usable)> buttons = [];
    private readonly FlowLayoutPanel row = Ui.Row();
    private readonly bool locked;
    private int columnDpi;

    internal EntryList(string caption, (string Title, int Width)[] columns, Func<IEnumerable<T>> entries,
        Func<T, string[]> cells, IReadOnlyList<string> problems, Action openFile)
    {
        this.entries = entries;
        this.cells = cells;
        widths = [.. columns.Select(column => column.Width)];
        locked = problems.Count > 0;
        Dock = DockStyle.Fill;
        ColumnCount = 1;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        view.AccessibleName = caption.Replace("&", "");
        foreach (var (title, _) in columns) view.Columns.Add(title);
        Add(Ui.Caption(caption), new RowStyle(SizeType.AutoSize));
        if (locked)
        {
            Add(Ui.Wrapping("The file has an error, so it can't be changed here. Correct it, then open the settings " +
                "again. " + string.Join(" ", problems.Take(3))), new RowStyle(SizeType.AutoSize));
            Add(Ui.Row(Ui.Command("Open &file", $"Open the file of {view.AccessibleName}", openFile)),
                new RowStyle(SizeType.AutoSize));
        }
        Add(view, new RowStyle(SizeType.Percent, 100));
        if (!locked) Add(row, new RowStyle(SizeType.AutoSize));
        view.SelectedIndexChanged += (_, _) => UpdateButtons();
        view.ItemActivate += (_, _) =>
        {
            // The first button that needs an entry is the usual one, and Enter or a double click uses it.
            var usual = buttons.FirstOrDefault(entry => !entry.Usable(null) && entry.Button.Enabled).Button;
            if (!locked) usual?.PerformClick();
        };
    }

    private T? Selected => view.SelectedItems is [ListViewItem item, ..] ? (T)item.Tag! : null;

    private void Add(Control control, RowStyle style)
    {
        RowStyles.Add(style);
        Controls.Add(control, 0, RowCount++);
    }

    /// <summary>A button that is always usable.</summary>
    internal EntryList<T> With(string text, string name, Action action) => With(text, name, _ => true, _ => action());

    /// <summary>A button for the selected entry.</summary>
    internal EntryList<T> WithSelected(string text, string name, Action<T> action, Func<T, bool>? usable = null) =>
        With(text, name, entry => entry is not null && (usable is null || usable(entry)), entry => action(entry!));

    private EntryList<T> With(string text, string name, Func<T?, bool> usable, Action<T?> action)
    {
        var button = Ui.Command(text, name, () => action(Selected));
        buttons.Add((button, usable));
        row.Controls.Add(button);
        UpdateButtons();
        return this;
    }

    private void UpdateButtons()
    {
        foreach (var (button, usable) in buttons) button.Enabled = usable(Selected);
    }

    internal void Render()
    {
        if (columnDpi != DeviceDpi)
        {
            columnDpi = DeviceDpi;
            for (int i = 0; i < widths.Length; i++) view.Columns[i].Width = LogicalToDeviceUnits(widths[i]);
        }
        int selected = view.SelectedIndices is [int index, ..] ? index : -1;
        view.BeginUpdate();
        view.Items.Clear();
        foreach (var entry in entries())
        {
            string[] texts = cells(entry);
            view.Items.Add(new ListViewItem(texts) { Tag = entry, ToolTipText = string.Join("\n", texts) });
        }
        view.EndUpdate();
        if (view.Items.Count > 0 && selected >= 0)
        {
            var item = view.Items[Math.Min(selected, view.Items.Count - 1)];
            item.Selected = item.Focused = true;
        }
        UpdateButtons();
    }
}

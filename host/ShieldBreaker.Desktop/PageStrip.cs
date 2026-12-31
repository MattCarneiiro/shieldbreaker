using System.Drawing.Drawing2D;
using ShieldBreaker.Desktop.Look;
using ShieldBreaker.Host;

namespace ShieldBreaker.Desktop;

/// <summary>The tabs of the pages above the tablet: choose, add, name, order and delete.</summary>
internal sealed class PageStrip : Panel
{
    private readonly List<PageTab> tabs = [];
    private readonly ShardButton add = new("", "Add a page", "plus") { AutoSize = false, TabIndex = 100 };
    private readonly ShellMenu menu = new();
    private readonly ToolTip tips = new();
    private string shown = "";
    private int current;
    private bool updating;

    internal event Action<int>? Chosen;
    internal event Action? Added;
    internal event Action<int>? Renaming;
    internal event Action<int, int>? Moved;
    internal event Action<int>? Deleted;

    internal PageStrip()
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = Color.Transparent;
        AccessibleName = "Pages";
        AccessibleRole = AccessibleRole.PageTabList;
        tips.SetToolTip(add, "Add a page");
        add.Click += (_, _) => Added?.Invoke();
        Controls.Add(add);
        Disposed += (_, _) =>
        {
            menu.Dispose();
            tips.Dispose();
        };
    }

    internal void Tell(IReadOnlyList<string> names, int selected, bool available, bool exists)
    {
        current = selected;
        add.Enabled = available && names.Count < ScreenLayout.MostPages;
        updating = true;
        string next = string.Join('\n', names);
        if (next != shown || tabs.Count != names.Count)
        {
            bool focus = tabs.Any(tab => tab.Focused);
            shown = next;
            SuspendLayout();
            while (tabs.Count > names.Count)
            {
                tabs[^1].Dispose();
                tabs.RemoveAt(tabs.Count - 1);
            }
            while (tabs.Count < names.Count) Make(tabs.Count);
            for (int i = 0; i < names.Count; i++)
            {
                tabs[i].Text = tabs[i].AccessibleName = names[i];
                tabs[i].AccessibleDescription = $"Page {i + 1} of {names.Count}";
            }
            ResumeLayout(performLayout: true);
            PerformLayout();
            if (focus && selected < tabs.Count) tabs[selected].Focus();
        }
        for (int i = 0; i < tabs.Count; i++)
        {
            tabs[i].Checked = i == selected;
            tabs[i].TabStop = i == selected;
            tabs[i].Enabled = available;
            // The empty page of an empty screen has nothing to order or delete yet.
            tabs[i].Real = exists;
        }
        updating = false;
        PerformLayout();
    }

    private void Make(int index)
    {
        var tab = new PageTab { TabIndex = index };
        tab.CheckedChanged += (_, _) =>
        {
            if (!updating && tab.Checked && index != current) Chosen?.Invoke(index);
        };
        tab.Rename += () => Renaming?.Invoke(index);
        tab.Step += step => Moved?.Invoke(index, step);
        tab.Delete += () =>
        {
            if (tab.Real) Deleted?.Invoke(index);
        };
        tab.Menu += at =>
        {
            foreach (ToolStripItem old in menu.Items.Cast<ToolStripItem>().ToArray()) old.Dispose();
            menu.Add("&Rename", "edit", () => Renaming?.Invoke(index));
            menu.Add("Move &left", "arrowleft", () => Moved?.Invoke(index, -1)).Enabled = tab.Real && index > 0;
            menu.Add("Move r&ight", "arrowright", () => Moved?.Invoke(index, 1)).Enabled =
                tab.Real && index < tabs.Count - 1;
            menu.Add("&Delete page", "remove", () => Deleted?.Invoke(index)).Enabled = tab.Real;
            menu.Show(tab, at);
        };
        tabs.Add(tab);
        Controls.Add(tab);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (add is null) return;
        int gap = this.Px(4), plus = this.Px(42), room = Width - plus - gap * (tabs.Count + 1);
        // Tabs take what their name needs, and share the room evenly when that is too much.
        int[] widths = [.. tabs.Select(tab => tab.Wanted)];
        if (widths.Sum() > room && tabs.Count > 0)
        {
            // The open page keeps its whole name, and the others share what is left.
            int open = tabs.Count - 1, left = room;
            if (current >= 0 && current < tabs.Count) left -= widths[current] = Math.Min(widths[current], room / 2);
            else open++;
            foreach (int i in Enumerable.Range(0, tabs.Count).Where(i => i != current).OrderBy(i => widths[i]))
            {
                widths[i] = Math.Min(widths[i], Math.Max(1, left / open--));
                left -= widths[i];
            }
        }
        int x = 0;
        for (int i = 0; i < tabs.Count; i++)
        {
            tabs[i].SetBounds(x, 0, widths[i], Height);
            x += widths[i] + gap;
        }
        add.SetBounds(x, 0, plus, Height);
    }

    private sealed class PageTab : RadioButton
    {
        private readonly Glass glass;

        internal event Action? Rename;
        internal event Action? Delete;
        internal event Action<int>? Step;
        internal event Action<Point>? Menu;
        internal bool Real;

        internal PageTab()
        {
            glass = new Glass(this, energy: .12f);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Opaque, false);
            BackColor = Color.Transparent;
            AccessibleRole = AccessibleRole.PageTab;
            Font = Typeface.Facet(9.75f);
            UseMnemonic = false;
            Touch.Bind(this, glass);
        }

        internal int Wanted => Math.Max(this.Px(64), TextRenderer.MeasureText(Text, Font, Size.Empty,
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + this.Px(34));

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            glass.Shape(Shard.Slanted(new(0, 0, Width - 1, Height - 1), -this.Px(4), -this.Px(4), this.Px(5)), new(Width, 0));
        }

        protected override void OnCheckedChanged(EventArgs e)
        {
            glass.Energy = Checked ? .6f : .12f;
            base.OnCheckedChanged(e);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right) Menu?.Invoke(e.Location);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.F2:
                    Rename?.Invoke();
                    return true;
                case Keys.Delete:
                    Delete?.Invoke();
                    return true;
                case Keys.Control | Keys.Left:
                    Step?.Invoke(-1);
                    return true;
                case Keys.Control | Keys.Right:
                    Step?.Invoke(1);
                    return true;
                case Keys.Apps or (Keys.Shift | Keys.F10):
                    Menu?.Invoke(new(0, Height));
                    return true;
                default:
                    return base.ProcessCmdKey(ref msg, keyData);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            glass.Draw(e.Graphics);
            var ink = !Enabled ? Palette.InkFaint : Checked ? Palette.Ink : Palette.InkSoft;
            if (Checked && Palette.Contrast)
            {
                using var fill = new SolidBrush(Rows.Selected);
                e.Graphics.FillRectangle(fill, this.Px(5), this.Px(5), Width - this.Px(10), Height - this.Px(10));
                ink = Rows.SelectedInk;
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, Rectangle.Inflate(ClientRectangle, -this.Px(10), 0), ink,
                Touch.Line | TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter);
            // A line as well as the brightness says which one is open.
            if (Checked && !Palette.Contrast)
            {
                e.Graphics.SmoothingMode = SmoothingMode.None;
                using var line = new SolidBrush(Palette.Light);
                e.Graphics.FillRectangle(line, Width * .25f, Height - this.Px(4), Width * .5f, this.Px(3));
            }
            if (Focused && ShowFocusCues) glass.DrawFocus(e.Graphics);
        }
    }
}

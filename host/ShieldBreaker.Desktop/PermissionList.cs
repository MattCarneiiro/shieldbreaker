using System.Drawing.Drawing2D;
using ShieldBreaker.Desktop.Look;
using ShieldBreaker.Host;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Desktop;

/// <summary>The permissions in groups, each with its switch. Tab goes to the next group and the arrows move inside one.</summary>
internal sealed class PermissionList : Panel
{
    private readonly Action<string, bool> change;
    private readonly Dictionary<string, ShardSwitch> switches = new(StringComparer.Ordinal);
    private readonly ToolTip tips = new();
    // Set while the list changes a switch itself, so that no change counts as the owner's.
    private bool updating;
    private const string Nothing = "The permissions show here when the tablet is paired. Until then the tablet can do nothing.";

    internal PermissionList(Action<string, bool> change)
    {
        this.change = change;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        // Only down. The rows always take the width that is left.
        HorizontalScroll.Maximum = 0;
        AutoScroll = false;
        VerticalScroll.Visible = false;
        AutoScroll = true;
        BackColor = Palette.Canvas;
        Padding = new(8);
        AccessibleName = "Permissions";
        AccessibleRole = AccessibleRole.List;
        Disposed += (_, _) => tips.Dispose();
    }

    internal void Render(IReadOnlyList<HostGrant> grants)
    {
        updating = true;
        try
        {
            if (!grants.Select(grant => $"{grant.Id} {grant.Description}").SequenceEqual(shown)) Build(grants);
            foreach (var grant in grants)
            {
                var item = switches[grant.Id];
                if (item.Checked != grant.Allowed) item.Checked = grant.Allowed;
            }
        }
        finally
        {
            updating = false;
        }
        foreach (Slab slab in Controls.OfType<Slab>()) slab.Count();
    }

    private string[] shown = [];

    private void Build(IReadOnlyList<HostGrant> grants)
    {
        shown = [.. grants.Select(grant => $"{grant.Id} {grant.Description}")];
        SuspendLayout();
        foreach (Control old in Controls.Cast<Control>().ToArray()) old.Dispose();
        switches.Clear();
        var groups = grants.GroupBy(grant => GrantGroup.Of(grant.Id)).ToDictionary(group => group.Key);
        foreach (var kind in GrantGroup.All)
        {
            if (!groups.TryGetValue(kind, out var group)) continue;
            var rows = group.Select(grant =>
            {
                string risk = GrantRisk.Warning(grant.Id), text = grant.Description.TrimEnd('.');
                var item = new ShardSwitch(text, risk, grant.Id) { Checked = grant.Allowed };
                item.CheckedChanged += (_, _) =>
                {
                    if (!updating) change(grant.Id, item.Checked);
                };
                tips.SetToolTip(item, grant.Id);
                return switches[grant.Id] = item;
            });
            Controls.Add(new Slab(kind, [.. rows]) { TabIndex = Controls.Count });
        }
        AccessibleDescription = switches.Count == 0 ? Nothing : null;
        ResumeLayout(performLayout: true);
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        int width = Math.Max(this.Px(100), Width - this.Px(16)), all = Controls.OfType<Slab>().Sum(slab => slab.HeightFor(width) + this.Px(10)) + this.Px(8);
        // The bar of the vertical scroll takes its room before the rows get theirs.
        int bar = all > Height ? SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi) : 0;
        width = Math.Max(this.Px(100), width - bar);
        int top = AutoScrollPosition.Y + this.Px(8);
        foreach (Slab slab in Controls.OfType<Slab>())
        {
            slab.Bounds = new(this.Px(8), top, width, slab.HeightFor(width));
            top = slab.Bottom + this.Px(10);
        }
        base.OnLayout(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (switches.Count > 0) return;
        const TextFormatFlags flags = TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix;
        var room = Rectangle.Inflate(ClientRectangle, -this.Px(40), 0);
        int size = this.Px(40), middle = Height / 2;
        Glyph.Draw(e.Graphics, "lock", new((Width - size) / 2f, middle - this.Px(64), size, size), Palette.InkSoft);
        TextRenderer.DrawText(e.Graphics, Nothing, Font, Rectangle.FromLTRB(room.Left, middle - this.Px(10), room.Right, Height),
            Palette.InkSoft, flags);
    }

    // Without it, a click on a switch scrolls the list so that the whole group fits.
    protected override Point ScrollToControl(Control active) =>
        active is Slab ? AutoScrollPosition : base.ScrollToControl(active);

    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        BackColor = Palette.Canvas;
    }

    /// <summary>One group on its own piece of the shell.</summary>
    private sealed class Slab : Panel
    {
        private const int Head = 46;
        private readonly GrantGroup group;
        private readonly ShardSwitch[] rows;
        private readonly Glass shell;
        private readonly Font title = Typeface.Facet(11.5f), small = Typeface.Body(9);
        private string count = "";

        internal Slab(GrantGroup group, ShardSwitch[] rows)
        {
            this.group = group;
            this.rows = rows;
            shell = new Glass(this, Material.Shell);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Palette.Canvas;
            AccessibleRole = AccessibleRole.Grouping;
            AccessibleName = group.Title;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                row.TabIndex = i;
                row.TabStop = i == 0;
                row.Enter += (_, _) =>
                {
                    foreach (var other in rows) other.TabStop = other == row;
                };
            }
            Controls.AddRange(rows);
            Disposed += (_, _) =>
            {
                shell.Dispose();
                title.Dispose();
                small.Dispose();
            };
        }

        internal int HeightFor(int width) => this.Px(Head) + rows.Sum(row => row.RowFor(width)) + this.Px(6);

        internal void Count()
        {
            string text = $"{rows.Count(row => row.Checked)} of {rows.Length}";
            if (text == count) return;
            count = text;
            AccessibleDescription = $"{text} allowed";
            Invalidate(new Rectangle(0, 0, Width, this.Px(Head)));
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            int top = this.Px(Head);
            foreach (var row in rows)
            {
                row.Bounds = new(0, top, Width, row.RowFor(Width));
                top = row.Bottom;
            }
            shell.Shape(Shard.Slanted(new(0, 0, Width - 1, Height - 1), 0, 0, this.Px(5)), new(Width, 0));
            base.OnLayout(e);
        }

        // The rows are transparent, so the piece belongs to the background.
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Palette.Canvas);
            shell.Draw(e.Graphics);
            using var line = new Pen(Palette.Contrast ? Palette.Edge : Palette.Fade(Color.White, .07f));
            foreach (var row in rows) e.Graphics.DrawLine(line, this.Px(16), row.Top, Width - this.Px(16), row.Top);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int size = this.Px(20), left = this.Px(16);
            Glyph.Draw(e.Graphics, group.Glyph, new(left, this.Px(13), size, size), Palette.Ink);
            var line = new Rectangle(left + size + this.Px(10), 0, Width - this.Px(140), this.Px(Head));
            TextRenderer.DrawText(e.Graphics, group.Title, title, line, Palette.Ink, Touch.Line);
            TextRenderer.DrawText(e.Graphics, count, small, new Rectangle(Width - this.Px(116), 0, this.Px(100), this.Px(Head)),
                Palette.InkSoft, Touch.Line | TextFormatFlags.Right);
        }
    }
}

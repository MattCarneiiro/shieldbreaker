using System.Media;
using System.Windows.Forms.Automation;

namespace ShieldBreaker.Desktop.Look;

/// <summary>A message or a question of the program. A question starts on the safe answer.</summary>
internal sealed class MessageDialog : ShellForm
{
    private MessageDialog(string text, string? action, bool centered)
    {
        Text = AccessibleName = "ShieldBreaker";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = centered ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
        TopMost = centered;
        ClientSize = new Size(460, 160);

        // The last part of a question is what the owner decides, so it stands out.
        string[] parts = text.Split("\n\n");
        var column = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Padding = new(20, 20, 20, 14), BackColor = Color.Transparent
        };
        column.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        column.Controls.Add(new Sign { Margin = new(0, 2, 16, 0) }, 0, 0);
        int row = 0;
        if (action is not null)
        {
            var question = Ui.Wrapping(parts[^1]);
            question.Font = Typeface.Facet(12);
            column.Controls.Add(question, 1, row++);
            parts = parts[..^1];
        }
        foreach (string part in parts)
        {
            var body = Ui.Wrapping(part);
            body.Font = Typeface.Body(10.25f);
            body.ForeColor = action is null ? Palette.Ink : Palette.InkSoft;
            column.Controls.Add(body, 1, row++);
        }
        var leave = Ui.Command(action is null ? "OK" : "Cancel", action is null ? "OK" : "Cancel");
        leave.DialogResult = DialogResult.Cancel;
        var buttons = Ui.Row(leave);
        buttons.FlowDirection = FlowDirection.RightToLeft;
        buttons.Margin = new(0, 12, 0, 0);
        if (action is not null)
        {
            var go = new ShardButton(action, action, tone: Tone.Heat) { DialogResult = DialogResult.Yes };
            buttons.Controls.Add(go);
            (go.TabIndex, leave.TabIndex) = (1, 0);
        }
        column.Controls.Add(buttons, 0, row);
        column.SetColumnSpan(buttons, 2);
        Controls.Add(column);
        AcceptButton = CancelButton = leave;
        ActiveControl = leave;
        ResumeLayout(performLayout: true);
        Load += (_, _) =>
        {
            ClientSize = new(ClientSize.Width, column.GetPreferredSize(new(ClientSize.Width, 0)).Height);
            if (centered) CenterToScreen();
            else CenterToParent();
        };
        Shown += (_, _) =>
        {
            SystemSounds.Exclamation.Play();
            // A screen reader says the title and the button by itself, but not the text.
            AccessibilityObject.RaiseAutomationNotification(AutomationNotificationKind.Other,
                AutomationNotificationProcessing.ImportantAll, text);
        };
    }

    internal static void Tell(IWin32Window? owner, string text)
    {
        using var dialog = new MessageDialog(text, null, owner is null);
        dialog.ShowDialog(owner);
    }

    /// <summary>True only when the owner chose the action. Enter and Escape both leave.</summary>
    internal static bool Ask(IWin32Window? owner, string question, string action)
    {
        using var dialog = new MessageDialog(question, action, owner is null);
        return dialog.ShowDialog(owner) == DialogResult.Yes;
    }

    private sealed class Sign : Control
    {
        internal Sign()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = Color.Transparent;
            Size = new(32, 32);
        }

        protected override void OnPaint(PaintEventArgs e) =>
            Glyph.Draw(e.Graphics, "warn", new(0, 0, Width, Height), Palette.Heat);
    }
}

/// <summary>The menu of the tray icon.</summary>
internal sealed class ShellMenu : ContextMenuStrip
{
    internal ShellMenu()
    {
        Font = Typeface.Body(10);
        ShowImageMargin = true;
        Renderer = new Painter();
        Padding = new(2, 4, 2, 4);
        BackColor = Palette.Shell;
    }

    internal ToolStripMenuItem Add(string text, string glyph, Action click)
    {
        var item = new ToolStripMenuItem(text, null, (_, _) => click()) { Tag = glyph, Padding = new(0, 5, 0, 5) };
        Items.Add(item);
        return item;
    }

    protected override void OnOpening(System.ComponentModel.CancelEventArgs e)
    {
        BackColor = Palette.Shell;
        base.OnOpening(e);
    }

    private sealed class Painter : ToolStripRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var back = new SolidBrush(Palette.Shell);
            e.Graphics.FillRectangle(back, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var edge = new Pen(Palette.Edge);
            e.Graphics.DrawRectangle(edge, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            int dp = Math.Max(1, e.ToolStrip!.DeviceDpi / 96);
            var row = new Rectangle(3 * dp, dp, e.Item.Width - 6 * dp, e.Item.Height - 2 * dp);
            using var back = new SolidBrush(Rows.Selected);
            e.Graphics.FillRectangle(back, row);
            using var mark = new SolidBrush(Palette.Light);
            e.Graphics.FillRectangle(mark, row.Left, row.Top, 3 * dp, row.Height);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var ink = Ink(e.Item);
            var line = new Rectangle(e.TextRectangle.Left, 0, e.TextRectangle.Width, e.Item.Height);
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, line, ink,
                e.TextFormat & ~TextFormatFlags.Bottom | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            if (e.Item.Tag is not string glyph) return;
            float size = 17 * e.ToolStrip!.DeviceDpi / 96f;
            Glyph.Draw(e.Graphics, glyph, new((e.TextRectangle.Left - size) / 2 + 1, (e.Item.Height - size) / 2, size, size), ink);
        }

        private static Color Ink(ToolStripItem item) =>
            !item.Enabled ? Palette.InkFaint : item.Selected ? Rows.SelectedInk : Palette.Ink;

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var line = new Pen(Palette.Edge);
            int y = e.Item.Height / 2;
            e.Graphics.DrawLine(line, 10, y, e.Item.Width - 10, y);
        }
    }
}

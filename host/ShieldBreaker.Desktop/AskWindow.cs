using System.Media;
using System.Windows.Forms.Automation;
using ShieldBreaker.Desktop.Look;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Desktop;

/// <summary>
/// The question of the tablet, near the clock. It shows above other windows without taking the focus, and it has no
/// default button, so the Enter or Space of somebody who types never allows. It is a window of this program, so the
/// tablet can't click or type in it.
/// </summary>
internal sealed class AskWindow : ShellForm
{
    private const string Heading = "The tablet asks for a permission";
    private const int TopmostStyle = 0x8, NoActivateStyle = 0x08000000;
    private const int MouseActivate = 0x21, MouseWithoutActivation = 3;

    // A click that was on its way when the window appeared must not allow.
    private readonly System.Windows.Forms.Timer arm = new() { Interval = 1000 };
    private readonly Action<bool> answer;
    private bool over;

    internal AskWindow(string id, string description, Action<bool> answer)
    {
        this.answer = answer;
        Text = "ShieldBreaker";
        AccessibleName = Heading;
        AccessibleRole = AccessibleRole.Dialog;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(448, 200);

        var column = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Padding = new(20, 16, 20, 14), BackColor = Color.Transparent
        };
        column.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        column.Controls.Add(new Sign(GrantGroup.Of(id).Glyph) { Margin = new(0, 8, 16, 0) }, 0, 0);
        string risk = GrantRisk.Warning(id);
        int row = 0;
        void Line(string text, Font font, Color ink)
        {
            var label = Ui.Wrapping(text);
            label.Font = font;
            label.ForeColor = ink;
            column.Controls.Add(label, 1, row++);
        }
        Line(Heading, Typeface.Facet(13), Palette.Ink);
        Line(description, Typeface.Body(11.25f), Palette.Ink);
        Line(id, Typeface.Mono(9), Palette.InkFaint);
        if (risk.Length > 0) Line(risk, Typeface.Body(10.25f), Palette.Heat);
        Line("Allow keeps the permission on until you turn it off in ShieldBreaker.", Typeface.Body(9.75f), Palette.InkSoft);

        var no = Command("Don't allow", Tone.Live);
        var yes = Command("Allow", risk.Length > 0 ? Tone.Heat : Tone.Live);
        no.Click += (_, _) => Reply(false);
        yes.Click += (_, _) => Reply(true);
        yes.Enabled = false;
        var buttons = Ui.Row(yes, no);
        buttons.FlowDirection = FlowDirection.RightToLeft;
        buttons.Margin = new(0, 12, 0, 0);
        column.Controls.Add(buttons, 0, row);
        column.SetColumnSpan(buttons, 2);
        Controls.Add(column);
        ResumeLayout(performLayout: true);

        Load += (_, _) =>
        {
            ClientSize = new(ClientSize.Width, column.GetPreferredSize(new(ClientSize.Width, 0)).Height);
            var area = SystemInformation.WorkingArea;
            Location = new(area.Right - Width - Px(12), area.Bottom - Height - Px(12));
        };
        arm.Tick += (_, _) =>
        {
            // A pointer that already rests there would allow with a click meant for something else, and a tablet with
            // the mouse can leave it there before it asks. The person has to move onto the button.
            if (yes.RectangleToScreen(yes.ClientRectangle).Contains(Cursor.Position))
            {
                arm.Interval = 200;
                return;
            }
            arm.Stop();
            yes.Enabled = true;
        };
        Shown += (_, _) =>
        {
            arm.Start();
            SystemSounds.Exclamation.Play();
            // The window has no focus, so a screen reader must be told.
            AccessibilityObject.RaiseAutomationNotification(AutomationNotificationKind.Other,
                AutomationNotificationProcessing.ImportantAll, $"{Heading}. {description}. {risk}");
        };
        FormClosing += (_, e) =>
        {
            // Closing the window is a no. A shutdown of Windows is not an answer.
            if (over || e.CloseReason != CloseReason.UserClosing) return;
            over = true;
            answer(false);
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var window = base.CreateParams;
            window.ExStyle |= TopmostStyle | NoActivateStyle;
            return window;
        }
    }

    protected override void WndProc(ref Message m)
    {
        // A click presses a button and leaves the focus where the person was typing.
        if (m.Msg == MouseActivate)
        {
            m.Result = MouseWithoutActivation;
            return;
        }
        base.WndProc(ref m);
    }

    // Should the window still get the keyboard, no key presses a button.
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Enter or Keys.Space || base.ProcessCmdKey(ref msg, keyData);

    /// <summary>The question ended by itself, so closing is no answer.</summary>
    internal void Dismiss()
    {
        over = true;
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) arm.Dispose();
        base.Dispose(disposing);
    }

    private void Reply(bool allow)
    {
        if (over) return;
        over = true;
        answer(allow);
        Close();
    }

    private static ShardButton Command(string text, Tone tone) => new(text, text, tone: tone) { TabStop = false };

    private sealed class Sign : Control
    {
        private readonly string glyph;

        internal Sign(string glyph)
        {
            this.glyph = glyph;
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = Color.Transparent;
            Size = new(36, 36);
        }

        protected override void OnPaint(PaintEventArgs e) =>
            Glyph.Draw(e.Graphics, glyph, new(0, 0, Width, Height), Palette.Light);
    }
}

using System.Drawing.Drawing2D;
using ShieldBreaker.Desktop.Look;

namespace ShieldBreaker.Desktop;

/// <summary>
/// The piece that follows the pointer. It is a small window of its own, which Windows moves without painting anything
/// below it again. It takes neither the focus nor a click.
/// </summary>
internal sealed class PieceGhost : Form
{
    private const int NoActivate = 0x08000000, Transparent = 0x20, ToolWindow = 0x80;
    private readonly Font name = Typeface.Facet(10.25f);
    private string text = "", glyph = "";
    private bool removing;

    internal PieceGhost()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        Opacity = .94;
        Disposed += (_, _) => name.Dispose();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= NoActivate | Transparent | ToolWindow;
            return parameters;
        }
    }

    internal void Carry(string name, string glyph, int dpi)
    {
        (text, this.glyph, removing) = (name, glyph, false);
        float scale = dpi / 96f;
        Size = new((int)(172 * scale), (int)(52 * scale));
        using var path = Outline().Path();
        var before = Region;
        Region = new Region(path);
        before?.Dispose();
        Invalidate();
    }

    /// <summary>Says that letting go here takes the piece off the tablet.</summary>
    internal void Warn(bool leaving)
    {
        if (removing == leaving) return;
        removing = leaving;
        Invalidate();
    }

    private Shard Outline() => Shard.Slanted(new(0, 0, Width - 1, Height - 1), Height * .16f, Height * .16f, Height * .1f);

    protected override void OnPaint(PaintEventArgs e)
    {
        var canvas = e.Graphics;
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        float dp = Height / 52f;
        var tint = removing ? Palette.Danger : Palette.Light;
        using var path = Outline().Path();
        using (var fill = new SolidBrush(Palette.Contrast ? Palette.Shell : Palette.Blend(Palette.ShellHigh, tint, .18f)))
            canvas.FillPath(fill, path);
        using (var edge = new Pen(tint, 3 * dp)) canvas.DrawPath(edge, path);
        Glyph.Draw(canvas, removing ? "remove" : glyph, new(16 * dp, 14 * dp, 24 * dp, 24 * dp), removing ? tint : Palette.Ink);
        TextRenderer.DrawText(canvas, removing ? "Remove" : text, name,
            Rectangle.FromLTRB((int)(48 * dp), 0, Width - (int)(10 * dp), Height), removing ? tint : Palette.Ink,
            Touch.Line | TextFormatFlags.NoPrefix);
    }
}

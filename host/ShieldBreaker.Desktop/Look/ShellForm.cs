using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ShieldBreaker.Desktop.Look;

/// <summary>A window of the program: one matte plate made of a few large planes, below a caption of the same color.</summary>
internal class ShellForm : Form
{
    private const int DarkMode = 20, BorderColor = 34, CaptionColor = 35, CaptionText = 36;
    private const int DefaultColor = -1;
    private static readonly Bitmap Grain = Noise();
    private Bitmap? plate;

    /// <summary>The layout waits, so that the DPI scales what a window adds. Its constructor ends with ResumeLayout.</summary>
    internal ShellForm()
    {
        SuspendLayout();
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = Typeface.Body(9.75f);
        Repaint();
    }

    /// <summary>Pixels for a length at 96 DPI.</summary>
    protected int Px(float length) => (int)MathF.Round(length * DeviceDpi / 96f);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        PaintCaption();
    }

    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        Repaint();
        if (IsHandleCreated) PaintCaption();
        Invalidate(invalidateChildren: true);
    }

    private void Repaint()
    {
        BackColor = Palette.ShellLow;
        ForeColor = Palette.Ink;
        plate?.Dispose();
        plate = null;
    }

    // Older versions of Windows ignore the attributes that they don't know.
    private void PaintCaption()
    {
        bool contrast = Palette.Contrast;
        Set(DarkMode, contrast ? 0 : 1);
        Set(CaptionColor, contrast ? DefaultColor : ColorTranslator.ToWin32(Palette.Canvas));
        Set(CaptionText, contrast ? DefaultColor : ColorTranslator.ToWin32(Palette.InkSoft));
        Set(BorderColor, contrast ? DefaultColor : ColorTranslator.ToWin32(Palette.Edge));
    }

    private void Set(int attribute, int value) => _ = DwmSetWindowAttribute(Handle, attribute, ref value, sizeof(int));

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (Palette.Contrast)
        {
            e.Graphics.Clear(BackColor);
            return;
        }
        if (ClientSize.Width < 1 || ClientSize.Height < 1) return;
        if (plate is null || plate.Size != ClientSize)
        {
            plate?.Dispose();
            plate = new Bitmap(ClientSize.Width, ClientSize.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using var canvas = Graphics.FromImage(plate);
            DrawPlate(canvas, ClientSize);
        }
        e.Graphics.DrawImage(plate, 0, 0, plate.Width, plate.Height);
    }

    private static void DrawPlate(Graphics canvas, Size size)
    {
        float w = size.Width, h = size.Height;
        using (var body = new LinearGradientBrush(new PointF(-1, -1), new PointF(w * .5f, h + 1), Palette.Shell, Palette.Canvas)
        {
            WrapMode = WrapMode.TileFlipXY,
            InterpolationColors = new ColorBlend
            {
                Colors = [Palette.Blend(Palette.Shell, Palette.ShellHigh, .25f), Palette.ShellLow, Palette.Canvas],
                Positions = [0, .45f, 1]
            }
        })
        {
            canvas.Clear(Palette.Canvas);
            canvas.FillRectangle(body, 0, 0, w, h);
        }
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        var strike = new PointF(w * .3f, h * .3f);
        void Plane(int alpha, Color color, params PointF[] corners)
        {
            using var brush = new SolidBrush(Color.FromArgb(alpha, color));
            canvas.FillPolygon(brush, [strike, .. corners]);
        }
        Plane(7, Color.White, new(w * .55f, 0), new(w, 0), new(w, h * .2f));
        Plane(36, Color.Black, new(w, h * .62f), new(w, h), new(w * .62f, h));
        Plane(5, Color.White, new(0, h * .55f), new(0, h), new(w * .2f, h));
        using var grain = new TextureBrush(Grain);
        canvas.SmoothingMode = SmoothingMode.None;
        canvas.FillRectangle(grain, 0, 0, w, h);
    }

    private static Bitmap Noise()
    {
        const int size = 96;
        var random = new Random(9);
        var noise = new Bitmap(size, size);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                noise.SetPixel(x, y, Color.FromArgb(random.Next(8), random.Next(2) == 0 ? Color.White : Color.Black));
        return noise;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) plate?.Dispose();
        base.Dispose(disposing);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}

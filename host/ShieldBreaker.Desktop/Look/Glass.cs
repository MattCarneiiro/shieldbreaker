using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace ShieldBreaker.Desktop.Look;

/// <summary>Shell is structure, or something that can't be used now. Glass can be clicked now.</summary>
internal enum Material { Shell, Sunken, Glass }

/// <summary>What the light of a piece says.</summary>
internal enum Tone { Live, Heat, Danger }

/// <summary>
/// Draws one shard, like the class with the same name on the tablet. The still picture is kept, so only the light of
/// a click or of the mouse is drawn again.
/// </summary>
internal sealed class Glass : IDisposable
{
    private const int FloodTime = 220;
    private const int ReleaseTime = 320;
    private const float FirstReach = .2f;

    private readonly Control owner;
    private Shard? outer, inner;
    private PointF strike;
    private Bitmap? picture;
    private bool pictureContrast;
    private IDisposable? pressing, hovering;
    private long since;
    private float press, reach, hover;
    private PointF touch;
    private Material material;
    private Tone tone;
    private float energy;

    internal Glass(Control owner, Material material = Material.Glass, Tone tone = Tone.Live, float energy = .5f)
    {
        this.owner = owner;
        this.material = material;
        this.tone = tone;
        this.energy = energy;
    }

    private float Dp => owner.DeviceDpi / 96f;

    internal Material Material { get => material; set => Change(ref material, value); }
    internal Tone Tone { get => tone; set => Change(ref tone, value); }

    /// <summary>How much light arrives, from 0 to 1.</summary>
    internal float Energy { get => energy; set => Change(ref energy, value); }

    internal bool Pressed => since != 0;

    private void Change<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Forget();
    }

    /// <summary>The light comes from the strike.</summary>
    internal void Shape(Shard shard, PointF strike)
    {
        outer = shard;
        inner = shard.Inset(2 * Dp);
        this.strike = strike;
        Forget();
    }

    private void Forget()
    {
        picture?.Dispose();
        picture = null;
        owner.Invalidate();
    }

    /// <summary>The button is down. The next frame already shows the light, so nothing waits for an animation.</summary>
    internal void Hold(PointF at)
    {
        since = Environment.TickCount64;
        pressing?.Dispose();
        touch = at;
        press = 1;
        bool moves = Motion.Allowed;
        reach = moves ? FirstReach : 1.05f;
        owner.Invalidate();
        owner.Update();
        if (moves) pressing = Motion.Run(FloodTime, t => { reach = FirstReach + (1.05f - FirstReach) * t; owner.Invalidate(); });
    }

    /// <summary>A short click still lets the light reach the edges.</summary>
    internal void Release()
    {
        if (since == 0) return;
        bool brief = Environment.TickCount64 - since < FloodTime;
        since = 0;
        pressing?.Dispose();
        float from = reach;
        bool moves = Motion.Allowed;
        pressing = Motion.Run(moves ? ReleaseTime + (brief ? 120 : 0) : 140, t =>
        {
            if (moves) reach = from + (1.15f - from) * t;
            press = moves ? 1 - t : t < 1 ? 1 : 0;
            owner.Invalidate();
        });
    }

    /// <summary>A key gives no position, so the light starts in the middle.</summary>
    internal void Tap()
    {
        if (outer is not { Box: var box }) return;
        Hold(new(box.X + box.Width / 2, box.Y + box.Height / 2));
        Release();
    }

    /// <summary>The mouse is over the piece, so it wakes up a little.</summary>
    internal void Hover(bool over)
    {
        hovering?.Dispose();
        float from = hover, to = over ? 1 : 0;
        if (!Motion.Allowed)
        {
            hover = to;
            owner.Invalidate();
            return;
        }
        hovering = Motion.Run(over ? 110 : 220, t => { hover = from + (to - from) * t; owner.Invalidate(); });
    }

    internal void Draw(Graphics canvas)
    {
        if (outer is null || inner is null || outer.Box.Width < 3 || outer.Box.Height < 3) return;
        if (picture is null || pictureContrast != Palette.Contrast)
        {
            picture?.Dispose();
            picture = Render(outer, inner);
            pictureContrast = Palette.Contrast;
        }
        canvas.DrawImage(picture, 0, 0, picture.Width, picture.Height);
        if (material != Material.Glass || press <= 0 && hover <= 0) return;
        var before = canvas.Save();
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = inner.Path();
        var color = Color(tone);
        if (hover > 0)
        {
            if (!Palette.Contrast)
                using (var veil = new SolidBrush(Palette.Fade(color, .09f * hover))) canvas.FillPath(veil, path);
            Stroke(canvas, path, Palette.Fade(color, .6f * hover), 1.6f);
        }
        if (press > 0)
        {
            if (!Palette.Contrast)
            {
                var core = tone == Tone.Live ? Palette.Core : color;
                float span = MathF.Sqrt(inner.Box.Width * inner.Box.Width + inner.Box.Height * inner.Box.Height) * reach;
                Pour(canvas, path, touch, span, [Palette.Fade(core, .85f * press), Palette.Fade(color, .5f * press),
                    Palette.Fade(color, .16f * press), Palette.Fade(color, 0)], [0, .3f, .72f, 1]);
            }
            Stroke(canvas, path, Palette.Fade(color, press), 2.5f);
        }
        canvas.Restore(before);
    }

    internal void DrawFocus(Graphics canvas)
    {
        if (outer is null) return;
        var before = canvas.SmoothingMode;
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = outer.Inset(4.5f * Dp).Path();
        Stroke(canvas, path, Palette.Canvas, 4.5f);
        Stroke(canvas, path, Palette.Ink, 2);
        canvas.SmoothingMode = before;
    }

    private static Color Color(Tone tone) => tone switch
    {
        Tone.Heat => Palette.Heat,
        Tone.Danger => Palette.Danger,
        _ => Palette.Light
    };

    private Bitmap Render(Shard whole, Shard shape)
    {
        var bitmap = new Bitmap((int)whole.Box.Right + 2, (int)whole.Box.Bottom + 2, PixelFormat.Format32bppPArgb);
        using var canvas = Graphics.FromImage(bitmap);
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        canvas.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var outside = whole.Path();
        using var inside = shape.Path();
        if (Palette.Contrast) Plain(canvas, inside);
        else if (material == Material.Glass) Lit(canvas, outside, inside, shape);
        else Matte(canvas, outside, inside, shape.Box);
        return bitmap;
    }

    /// <summary>A contrast theme has no gloss: only a surface and an edge.</summary>
    private void Plain(Graphics canvas, GraphicsPath inside)
    {
        using var fill = new SolidBrush(Palette.Shell);
        canvas.FillPath(fill, inside);
        Stroke(canvas, inside, material == Material.Glass ? Color(tone) : Palette.Edge, material == Material.Glass ? 2 : 1);
    }

    private void Matte(Graphics canvas, GraphicsPath outside, GraphicsPath inside, RectangleF b)
    {
        bool sunken = material == Material.Sunken;
        using (var seam = new SolidBrush(System.Drawing.Color.FromArgb(107, 0, 0, 0))) canvas.FillPath(seam, outside);
        using (var body = Line(new(b.Left, b.Top), new(b.Left + b.Width * .3f, b.Bottom), [0, 1],
            sunken ? Palette.Canvas : Palette.ShellHigh, sunken ? Palette.ShellLow : Palette.Shell))
            canvas.FillPath(body, inside);
        using (var shade = new SolidBrush(System.Drawing.Color.FromArgb(sunken ? 18 : 36, 0, 0, 0)))
            Facet(canvas, inside, b, .64f, left: false, shade);
        using var rim = Line(new(b.Left, b.Top), new(b.Left + b.Width * .2f, b.Bottom), [0, .3f, 1],
            White(sunken ? .06f : .26f), White(.07f), sunken ? White(.14f) : System.Drawing.Color.FromArgb(127, 0, 0, 0));
        Stroke(canvas, inside, rim, 1);
    }

    private void Lit(Graphics canvas, GraphicsPath outside, GraphicsPath inside, Shard shape)
    {
        var b = shape.Box;
        var middle = new PointF(b.X + b.Width / 2, b.Y + b.Height / 2);
        float distance = Math.Max(1, Shard.Distance(strike, middle));
        float ux = (strike.X - middle.X) / distance, uy = (strike.Y - middle.Y) / distance;
        float half = Math.Abs(ux) * b.Width / 2 + Math.Abs(uy) * b.Height / 2, n = energy;
        Color depth = Palette.Depth, light = Palette.Light;
        var tint = tone == Tone.Live ? Palette.Blend(depth, light, Math.Min(1, n * 1.25f)) : Color(tone);
        var hot = tone == Tone.Live ? Palette.Blend(light, Palette.Core, .45f) : tint;
        LinearGradientBrush Along(float[] stops, params Color[] colors) => Line(
            new(middle.X + ux * half, middle.Y + uy * half), new(middle.X - ux * half, middle.Y - uy * half), stops, colors);

        // The seam, then smoked glass, then the light that pours in from the broken side.
        using (var seam = new SolidBrush(System.Drawing.Color.FromArgb(0xE6, 3, 6, 5))) canvas.FillPath(seam, outside);
        using (var smoke = new SolidBrush(System.Drawing.Color.FromArgb(0x0A, 0x16, 0x13))) canvas.FillPath(smoke, inside);
        using (var body = Line(new(b.Left, b.Top), new(b.Left, b.Bottom), [0, 1],
            System.Drawing.Color.FromArgb(0x66, 0x31, 0x4A, 0x42), System.Drawing.Color.FromArgb(0x33, 0x10, 0x1C, 0x18)))
            canvas.FillPath(body, inside);
        using (var pour = Along([0, .16f, .42f, .8f, 1], Palette.Fade(tint, .5f * n), Palette.Fade(tint, .28f * n),
            Palette.Fade(Palette.Blend(tint, depth, .6f), .15f * n), Palette.Fade(depth, .05f * n), Palette.Fade(depth, .1f * n)))
            canvas.FillPath(pour, inside);
        Pour(canvas, inside, new(middle.X + ux * half * .9f, middle.Y + uy * half * .9f), Math.Min(b.Width, b.Height) * .6f,
            [Palette.Fade(hot, .34f * n), Palette.Fade(tint, .12f * n), Palette.Fade(tint, 0)], [0, .5f, 1]);
        using (var gloss = Line(new(b.Left, b.Top), new(b.Left + b.Width * .3f, b.Bottom), [0, .5f, 1],
            White(.15f), White(.05f), White(.015f)))
            Facet(canvas, inside, b, .55f, left: true, gloss);
        // The thickness: a thin inner bevel, a bright edge towards the strike and a white upper rim.
        using (var bevel = Along([0, .35f, 1], White(.26f * n), Palette.Fade(tint, .12f * n), Palette.Fade(tint, .05f)))
        using (var path = shape.Inset(3.5f * Dp).Path())
            Stroke(canvas, path, bevel, .5f);
        using (var edge = Along([0, .3f, .6f, 1], Palette.Fade(hot, Math.Min(.95f, 1.24f * n)), Palette.Fade(tint, .4f * n),
            Palette.Fade(depth, .08f), Palette.Fade(depth, .24f * n)))
            Stroke(canvas, inside, edge, 1.7f);
        using var rim = Line(new(b.Left, b.Top), new(b.Left + b.Width * .16f, b.Bottom), [0, .28f, .7f, 1],
            White(.5f), White(.1f), White(.02f), White(.12f));
        Stroke(canvas, inside, rim, 1);
    }

    private static Color White(float alpha) => Palette.Fade(System.Drawing.Color.White, alpha);

    /// <summary>One of the two planes that meet on a diagonal.</summary>
    private static void Facet(Graphics canvas, GraphicsPath inside, RectangleF b, float at, bool left, Brush brush)
    {
        float top = b.Left + b.Width * at + b.Height * .17f, bottom = b.Left + b.Width * at - b.Height * .17f;
        float far = left ? b.Left - 1 : b.Right + 1;
        canvas.SetClip(inside);
        PointF[] plane = [new(far, b.Top - 1), new(top, b.Top - 1), new(bottom, b.Bottom + 1), new(far, b.Bottom + 1)];
        canvas.FillPolygon(brush, plane);
        canvas.ResetClip();
    }

    /// <summary>A gradient that keeps its end colors beyond both points. GDI+ would start again there.</summary>
    private static LinearGradientBrush Line(PointF from, PointF to, float[] stops, params Color[] colors)
    {
        float dx = to.X - from.X, dy = to.Y - from.Y;
        if (Math.Abs(dx) + Math.Abs(dy) < 1) dy = 1;
        const float room = 1;
        var brush = new LinearGradientBrush(new PointF(from.X - dx * room, from.Y - dy * room),
            new PointF(from.X + dx * (1 + room), from.Y + dy * (1 + room)), colors[0], colors[^1])
        {
            InterpolationColors = new ColorBlend
            {
                Colors = [colors[0], .. colors, colors[^1]],
                Positions = [0, .. stops.Select(stop => (stop + room) / (1 + 2 * room)), 1]
            }
        };
        return brush;
    }

    private static void Pour(Graphics canvas, GraphicsPath inside, PointF middle, float reach, Color[] colors, float[] stops)
    {
        reach = Math.Max(1, reach);
        using var circle = new GraphicsPath();
        circle.AddEllipse(middle.X - reach, middle.Y - reach, reach * 2, reach * 2);
        // Its positions run from the edge to the middle.
        using var brush = new PathGradientBrush(circle)
        {
            CenterPoint = middle,
            InterpolationColors = new ColorBlend
            {
                Colors = [.. colors.Reverse()], Positions = [.. stops.Reverse().Select(stop => 1 - stop)]
            }
        };
        canvas.FillPath(brush, inside);
    }

    private void Stroke(Graphics canvas, GraphicsPath path, Color color, float width)
    {
        using var brush = new SolidBrush(color);
        Stroke(canvas, path, brush, width);
    }

    private void Stroke(Graphics canvas, GraphicsPath path, Brush brush, float width)
    {
        using var pen = new Pen(brush, width * Dp) { LineJoin = LineJoin.Round };
        canvas.DrawPath(pen, path);
    }

    public void Dispose()
    {
        pressing?.Dispose();
        hovering?.Dispose();
        picture?.Dispose();
        picture = null;
    }
}

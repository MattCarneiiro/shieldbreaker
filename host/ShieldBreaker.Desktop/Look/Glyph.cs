using System.Drawing.Drawing2D;
using System.Text.Json;

namespace ShieldBreaker.Desktop.Look;

/// <summary>The icons and the mark of design/shapes.json. Each one has a lit side and a side in the shade.</summary>
internal static class Glyph
{
    private sealed record Shape(PointF[][] Lit, PointF[][] Dim);

    private static readonly Dictionary<string, Shape> Shapes = [];
    private static readonly Dictionary<string, PointF[]> Mark = [];

    static Glyph()
    {
        using var file = Palette.Resource("shapes.json");
        using var json = JsonDocument.Parse(file);
        foreach (var glyph in json.RootElement.GetProperty("glyphs").EnumerateObject())
            Shapes[glyph.Name] = new(Polygons(glyph.Value.GetProperty("lit")), Polygons(glyph.Value.GetProperty("dim")));
        foreach (var part in json.RootElement.GetProperty("mark").EnumerateObject())
            if (part.Value.ValueKind == JsonValueKind.Array) Mark[part.Name] = Polygon(part.Value);
    }

    internal static void Draw(Graphics canvas, string name, RectangleF box, Color color)
    {
        if (!Shapes.TryGetValue(name, out var shape)) return;
        Paint(canvas, shape.Lit, box, 24, color);
        // A contrast theme allows no weak colors.
        Paint(canvas, shape.Dim, box, 24, Palette.Contrast ? color : Palette.Fade(color, .45f * color.A / 255f));
    }

    /// <summary>The broken shield. The light side takes other colors to say how the connection stands.</summary>
    internal static void DrawMark(Graphics canvas, RectangleF box, Color core, Color light, Color depth, float metal = 1)
    {
        PointF At(float x, float y) => new(box.X + x * box.Width / 64, box.Y + y * box.Height / 64);
        using (var brush = new LinearGradientBrush(At(6, 2), At(31, 58),
            Shade(Color.FromArgb(0xE9, 0xEF, 0xEB), metal), Shade(Color.FromArgb(0x8C, 0x98, 0x92), metal)))
            Paint(canvas, [Mark["metal"]], box, 64, brush);
        Paint(canvas, [Mark["metalShade"]], box, 64, Color.FromArgb(36, Color.Black));
        using (var brush = new LinearGradientBrush(At(36, 2), At(46, 64), core, depth))
        {
            brush.InterpolationColors = new ColorBlend { Colors = [core, light, depth], Positions = [0, .45f, 1] };
            Paint(canvas, [Mark["light"]], box, 64, brush);
        }
        Paint(canvas, [Mark["lightFacet"]], box, 64, Color.FromArgb(89, Color.White));
    }

    /// <summary>The mark without its light: the light side is only an outline.</summary>
    internal static void DrawMark(Graphics canvas, RectangleF box)
    {
        // Between the light and the dark task bar of Windows.
        var gray = Color.FromArgb(0x84, 0x90, 0x8A);
        Paint(canvas, [Mark["metal"]], box, 64, gray);
        using var pen = new Pen(gray, Math.Max(1, box.Width / 16)) { Alignment = PenAlignment.Inset };
        canvas.DrawPolygon(pen, [.. Mark["light"].Select(p => new PointF(box.X + p.X * box.Width / 64, box.Y + p.Y * box.Height / 64))]);
    }

    private static Color Shade(Color color, float strength) => Palette.Blend(Color.FromArgb(40, 46, 43), color, strength);

    private static void Paint(Graphics canvas, PointF[][] polygons, RectangleF box, float size, Color color)
    {
        using var brush = new SolidBrush(color);
        Paint(canvas, polygons, box, size, brush);
    }

    private static void Paint(Graphics canvas, PointF[][] polygons, RectangleF box, float size, Brush brush)
    {
        var before = canvas.SmoothingMode;
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var polygon in polygons)
            canvas.FillPolygon(brush, [.. polygon.Select(p =>
                new PointF(box.X + p.X * box.Width / size, box.Y + p.Y * box.Height / size))]);
        canvas.SmoothingMode = before;
    }

    private static PointF[][] Polygons(JsonElement list) => [.. list.EnumerateArray().Select(Polygon)];

    private static PointF[] Polygon(JsonElement points) =>
        [.. points.EnumerateArray().Select(p => new PointF(p[0].GetSingle(), p[1].GetSingle()))];
}

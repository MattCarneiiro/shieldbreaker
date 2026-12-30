using System.Drawing.Drawing2D;

namespace ShieldBreaker.Desktop.Look;

/// <summary>A piece of the broken shell: a clockwise polygon with its own radius at each corner, in pixels.</summary>
internal sealed class Shard
{
    private readonly PointF[] points;
    private readonly float[] radius;

    internal Shard(PointF[] points, float[] radius)
    {
        this.points = points;
        this.radius = radius;
        float left = points.Min(p => p.X), top = points.Min(p => p.Y);
        Box = new RectangleF(left, top, points.Max(p => p.X) - left, points.Max(p => p.Y) - top);
    }

    internal RectangleF Box { get; }

    internal static Shard Of(float radius, params PointF[] points) =>
        new(points, [.. points.Select(_ => radius)]);

    /// <summary>The rule of the system: rigid far from the strike, liquid close to it.</summary>
    internal static Shard Melted(PointF[] points, PointF strike, float reach, float least, float most) =>
        new(points, [.. points.Select(p =>
        {
            float near = Math.Max(0, 1 - Distance(p, strike) / reach);
            return least + (most - least) * near * near;
        })]);

    /// <summary>A plain piece whose sides lean. The leans are the offsets of the lower corners.</summary>
    internal static Shard Slanted(RectangleF box, float left, float right, float radius) => Of(radius,
        new(box.Left + Math.Max(0, -left), box.Top), new(box.Right - Math.Max(0, right), box.Top),
        new(box.Right - Math.Max(0, -right), box.Bottom), new(box.Left + Math.Max(0, left), box.Bottom));

    internal Shard Moved(float x, float y) => new([.. points.Select(p => new PointF(p.X + x, p.Y + y))], radius);

    /// <summary>Moves every side inwards by the same distance.</summary>
    internal Shard Inset(float distance)
    {
        int n = points.Length;
        var moved = new PointF[n];
        for (int i = 0; i < n; i++)
        {
            PointF p = points[i], a = points[(i + n - 1) % n], b = points[(i + 1) % n];
            float la = Math.Max(.01f, Distance(p, a)), lb = Math.Max(.01f, Distance(b, p));
            float ax = -(p.Y - a.Y) / la, ay = (p.X - a.X) / la;
            float mx = ax - (b.Y - p.Y) / lb, my = ay + (b.X - p.X) / lb;
            float q = Math.Max(.2f, mx * ax + my * ay);
            moved[i] = new(p.X + mx * distance / q, p.Y + my * distance / q);
        }
        return new(moved, radius);
    }

    internal GraphicsPath Path()
    {
        var path = new GraphicsPath();
        int n = points.Length;
        PointF first = default, last = default;
        for (int i = 0; i < n; i++)
        {
            PointF p = points[i], a = points[(i + n - 1) % n], b = points[(i + 1) % n];
            float la = Math.Max(.01f, Distance(p, a)), lb = Math.Max(.01f, Distance(b, p));
            float r = Math.Max(.1f, Math.Min(radius[i], Math.Min(la, lb) * .45f));
            var from = new PointF(p.X + (a.X - p.X) / la * r, p.Y + (a.Y - p.Y) / la * r);
            var to = new PointF(p.X + (b.X - p.X) / lb * r, p.Y + (b.Y - p.Y) / lb * r);
            if (i == 0) first = from;
            else path.AddLine(last, from);
            // GDI+ knows only cubic curves.
            path.AddBezier(from, Between(from, p), Between(to, p), to);
            last = to;
        }
        path.AddLine(last, first);
        path.CloseFigure();
        return path;
    }

    private static PointF Between(PointF end, PointF corner) =>
        new(end.X + (corner.X - end.X) * 2 / 3, end.Y + (corner.Y - end.Y) * 2 / 3);

    internal static float Distance(PointF a, PointF b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}

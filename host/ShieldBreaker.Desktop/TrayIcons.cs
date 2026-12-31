using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using ShieldBreaker.Desktop.Look;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Desktop;

/// <summary>
/// The mark of the program in three states. Its light side shines while the tablet is connected, is empty while the
/// Host waits, and is amber with a notch when the program needs the owner. The shape changes with the color, so the
/// color is not the only sign.
/// </summary>
internal sealed class TrayIcons : IDisposable
{
    private static readonly int[] Sizes = [16, 20, 24, 32, 40, 48, 64];
    private readonly Dictionary<TabletLink, Icon> icons = [];
    private readonly Dictionary<(TabletLink, int), Icon> small = [];

    /// <summary>For a window, with every size that Windows asks for.</summary>
    internal Icon For(TabletLink link)
    {
        var key = Key(link);
        if (!icons.TryGetValue(key, out var icon)) icons[key] = icon = Build(key);
        return icon;
    }

    /// <summary>For the notification area, in the size of its icons.</summary>
    internal Icon Small(TabletLink link)
    {
        var key = (Key(link), SystemInformation.SmallIconSize.Width);
        if (!small.TryGetValue(key, out var icon)) small[key] = icon = new Icon(For(link), SystemInformation.SmallIconSize);
        return icon;
    }

    // USB and Wi-Fi look the same. The text of the icon names the transport.
    private static TabletLink Key(TabletLink link) => link == TabletLink.Wifi ? TabletLink.Usb : link;

    /// <summary>An icon file with one PNG picture for each size.</summary>
    private static Icon Build(TabletLink link)
    {
        var pictures = Sizes.Select(size => Draw(link, size)).ToArray();
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write((short)0);
        writer.Write((short)1);
        writer.Write((short)pictures.Length);
        int offset = 6 + 16 * pictures.Length;
        for (int i = 0; i < pictures.Length; i++)
        {
            writer.Write((byte)Sizes[i]);
            writer.Write((byte)Sizes[i]);
            writer.Write((short)0);
            writer.Write((short)1);
            writer.Write((short)32);
            writer.Write(pictures[i].Length);
            writer.Write(offset);
            offset += pictures[i].Length;
        }
        foreach (byte[] picture in pictures) writer.Write(picture);
        writer.Flush();
        file.Position = 0;
        return new Icon(file, SystemInformation.IconSize);
    }

    private static byte[] Draw(TabletLink link, int size)
    {
        using var picture = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var canvas = Graphics.FromImage(picture))
        {
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            canvas.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Paint(canvas, link, size);
        }
        using var file = new MemoryStream();
        picture.Save(file, ImageFormat.Png);
        return file.ToArray();
    }

    private static void Paint(Graphics canvas, TabletLink link, float size)
    {
        var box = new RectangleF(0, 0, size, size);
        switch (link)
        {
            case TabletLink.Usb:
                Glyph.DrawMark(canvas, box, Palette.Fixed("core"), Palette.Fixed("light"), Palette.Fixed("depth"));
                break;
            case TabletLink.Waiting:
                Glyph.DrawMark(canvas, box);
                break;
            default:
                var heat = Palette.Fixed("heat");
                Glyph.DrawMark(canvas, box, Palette.Blend(heat, Color.White, .35f), heat, Palette.Blend(heat, Color.Black, .15f));
                // The notch, with a square that also shows at 16 pixels.
                float side = size * .4f;
                var corner = new RectangleF(size - side, size - side, side, side);
                canvas.CompositingMode = CompositingMode.SourceCopy;
                using (var clear = new SolidBrush(Color.Transparent))
                    canvas.FillRectangle(clear, RectangleF.Inflate(corner, size * .06f, size * .06f));
                canvas.CompositingMode = CompositingMode.SourceOver;
                using (var alert = new SolidBrush(heat)) canvas.FillRectangle(alert, corner);
                break;
        }
    }

    public void Dispose()
    {
        foreach (var icon in icons.Values.Concat(small.Values)) icon.Dispose();
        icons.Clear();
        small.Clear();
    }
}

using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Desktop;

/// <summary>
/// Draws the icon, so the program ships no image. The mark tells the state by its shape as well as its color: a full
/// dot while connected, a ring while waiting and a bar when the Host can't run.
/// </summary>
internal sealed class TrayIcons : IDisposable
{
    private readonly Dictionary<TabletLink, Icon> icons = new();

    internal Icon For(TabletLink link)
    {
        // USB and Wi-Fi look the same. The text of the icon names the transport.
        var key = link == TabletLink.Wifi ? TabletLink.Usb : link;
        if (!icons.TryGetValue(key, out var icon)) icons[key] = icon = Draw(key);
        return icon;
    }

    private static Icon Draw(TabletLink link)
    {
        using var picture = new Bitmap(32, 32);
        using (var canvas = Graphics.FromImage(picture))
        {
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            using var body = new SolidBrush(Color.FromArgb(32, 32, 32));
            canvas.FillEllipse(body, 0, 0, 31, 31);
            using var edge = new Pen(Color.White, 2);
            canvas.DrawEllipse(edge, 1, 1, 29, 29);
            switch (link)
            {
                case TabletLink.Usb:
                    using (var full = new SolidBrush(Color.FromArgb(118, 185, 0)))
                        canvas.FillEllipse(full, 8, 8, 16, 16);
                    break;
                case TabletLink.Waiting:
                    using (var ring = new Pen(Color.White, 4))
                        canvas.DrawEllipse(ring, 10, 10, 12, 12);
                    break;
                default:
                    using (var bar = new SolidBrush(Color.Orange))
                        canvas.FillRectangle(bar, 7, 13, 18, 6);
                    break;
            }
        }
        IntPtr handle = picture.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            // The copy owns its own handle.
            return (Icon)borrowed.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    public void Dispose()
    {
        foreach (var icon in icons.Values) icon.Dispose();
        icons.Clear();
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}

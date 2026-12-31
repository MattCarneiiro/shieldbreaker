using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace ShieldBreaker.Desktop.Look;

/// <summary>
/// The two typefaces: Facet, with cut corners like the shards, for titles and names, and the one of Windows for text
/// that is read. Facet travels inside the program, so nothing is installed.
/// </summary>
internal static class Typeface
{
    // The collection must live as long as its fonts.
    private static readonly PrivateFontCollection Collection = new();
    private static readonly FontFamily? Family = Load();

    /// <summary>Sizes are in points, which follow the DPI of the window by themselves.</summary>
    internal static Font Facet(float size) =>
        Family is null ? new Font("Segoe UI Semibold", size) : new Font(Family, size);

    internal static Font Body(float size) => new("Segoe UI", size);

    internal static Font Mono(float size) => new("Consolas", size);

    private static FontFamily? Load()
    {
        try
        {
            using var file = Palette.Resource("ShieldBreakerFacet.ttf");
            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            IntPtr memory = Marshal.AllocCoTaskMem(bytes.Length);
            Marshal.Copy(bytes, 0, memory, bytes.Length);
            // GDI draws the text of the controls and GDI+ measures some of it. Each has its own list of fonts.
            Collection.AddMemoryFont(memory, bytes.Length);
            uint count = 0;
            AddFontMemResourceEx(memory, (uint)bytes.Length, IntPtr.Zero, ref count);
            return Collection.Families is [var family, ..] ? family : null;
        }
        catch (Exception error) when (error is IOException or ExternalException or ArgumentException)
        {
            return null;
        }
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr AddFontMemResourceEx(IntPtr font, uint size, IntPtr reserved, ref uint count);
}

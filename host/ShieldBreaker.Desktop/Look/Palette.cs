using System.Text.Json;

namespace ShieldBreaker.Desktop.Look;

/// <summary>
/// The colors of the program. They come from design/tokens.json, which the tablet uses too. With a contrast theme of
/// Windows, every role becomes a color of that theme.
/// </summary>
internal static class Palette
{
    private static readonly Dictionary<string, Color> Tokens = Read();

    internal static bool Contrast => SystemInformation.HighContrast;

    internal static Color Canvas => Role("canvas", SystemColors.Window);
    internal static Color ShellLow => Role("shell_low", SystemColors.Window);
    internal static Color Shell => Role("shell", SystemColors.Window);
    internal static Color ShellHigh => Role("shell_high", SystemColors.Window);
    internal static Color Edge => Role("edge", SystemColors.WindowText);
    internal static Color Ink => Role("ink", SystemColors.WindowText);
    internal static Color InkSoft => Role("ink_soft", SystemColors.WindowText);
    internal static Color InkFaint => Role("ink_faint", SystemColors.GrayText);

    /// <summary>Live now.</summary>
    internal static Color Light => Role("light", SystemColors.Highlight);
    internal static Color Core => Role("core", SystemColors.Highlight);
    internal static Color Depth => Role("depth", SystemColors.Highlight);

    /// <summary>Waits for the owner, or carries a risk. A text always says it too.</summary>
    internal static Color Heat => Role("heat", SystemColors.WindowText);
    internal static Color Danger => Role("danger", SystemColors.WindowText);

    /// <summary>The colors of the pictures of the program, such as its icon, whatever the theme is.</summary>
    internal static Color Fixed(string role) => Tokens[role];

    internal static Color Fade(Color color, float alpha) =>
        Color.FromArgb((int)(Math.Clamp(alpha, 0f, 1f) * 255), color.R, color.G, color.B);

    internal static Color Blend(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    private static Color Role(string name, Color contrast) => Contrast ? contrast : Tokens[name];

    private static Dictionary<string, Color> Read()
    {
        using var file = Resource("tokens.json");
        using var json = JsonDocument.Parse(file);
        return json.RootElement.GetProperty("color").EnumerateObject()
            .ToDictionary(entry => entry.Name, entry => ColorTranslator.FromHtml(entry.Value.GetString()!));
    }

    internal static Stream Resource(string name) =>
        typeof(Palette).Assembly.GetManifestResourceStream(name)
        ?? throw new InvalidOperationException($"The program was built without {name}.");
}

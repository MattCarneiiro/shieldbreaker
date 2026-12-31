using System.Text.Json;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Host.Tests.Desktop;

/// <summary>The files in design/ that the app and the Windows program are drawn from, and the groups of the grants.</summary>
public sealed class DesignTests
{
    private static readonly JsonElement Colors = Read("tokens.json").GetProperty("color");
    private static readonly JsonElement Shapes = Read("shapes.json");

    [Theory]
    [InlineData("ink")]
    [InlineData("ink_soft")]
    [InlineData("heat")]
    [InlineData("danger")]
    [InlineData("light")]
    public void TextIsReadableOnEverySurface(string ink)
    {
        foreach (string surface in new[] { "canvas", "shell_low", "shell", "shell_high" })
            Assert.True(Contrast(ink, surface) >= 4.5, $"{ink} on {surface} has {Contrast(ink, surface):0.00}.");
    }

    [Fact]
    public void EveryGlyphStaysInItsBox()
    {
        foreach (var glyph in Shapes.GetProperty("glyphs").EnumerateObject())
        {
            var shapes = glyph.Value.EnumerateObject().SelectMany(part => part.Value.EnumerateArray()).ToArray();
            Assert.NotEmpty(shapes);
            Assert.All(shapes, shape => Assert.True(shape.GetArrayLength() >= 3, glyph.Name));
            Assert.All(shapes.SelectMany(shape => shape.EnumerateArray()).SelectMany(point => point.EnumerateArray()),
                value => Assert.InRange(value.GetDouble(), 0, 24));
        }
    }

    [Fact]
    public void EveryGroupOfGrantsHasAnIcon() =>
        Assert.All(GrantGroup.All, group => Assert.True(Shapes.GetProperty("glyphs").TryGetProperty(group.Glyph, out _)));

    [Theory]
    [InlineData("media.playpause", "Media")]
    [InlineData("media.level", "Media")]
    [InlineData("pc.lock", "This PC")]
    [InlineData("keyboard.find", "Apps and keys")]
    [InlineData("app.notepad", "Apps and keys")]
    [InlineData("app.screen", "Apps and keys")]
    [InlineData("open.slot1", "Files, scripts and macros")]
    [InlineData("script.slot1", "Files, scripts and macros")]
    [InlineData("macro.slot1", "Files, scripts and macros")]
    [InlineData("git.diff", "Projects")]
    [InlineData("vscode.open", "Projects")]
    [InlineData("task.run", "Projects")]
    [InlineData("log.read", "Projects")]
    [InlineData("agent.approve", "Agents")]
    [InlineData("docker.stop", "Docker and WSL")]
    [InlineData("wsl.stop", "Docker and WSL")]
    [InlineData("counter.increment", "Tests of the connection")]
    [InlineData("something.new", "Tests of the connection")]
    [InlineData("noprefix", "Tests of the connection")]
    public void AGrantIsNeverWithoutAGroup(string id, string title)
    {
        var group = GrantGroup.Of(id);
        Assert.Equal(title, group.Title);
        Assert.Contains(group, GrantGroup.All);
    }

    private static double Contrast(string a, string b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }

    private static double Luminance(string role)
    {
        int color = Convert.ToInt32(Colors.GetProperty(role).GetString()![1..], 16);
        double Part(int shift)
        {
            double value = (color >> shift & 255) / 255.0;
            return value <= .03928 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
        }
        return .2126 * Part(16) + .7152 * Part(8) + .0722 * Part(0);
    }

    private static JsonElement Read(string name)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "design", name))) folder = folder.Parent;
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder.FullName, "design", name)));
        return json.RootElement.Clone();
    }
}

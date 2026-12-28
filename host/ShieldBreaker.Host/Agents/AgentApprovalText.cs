using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>
/// Writes what a person approves. Text of the agent is indented or marked, so only the labels of the Host start a
/// line. Characters that a screen would hide or move are written as escapes, such as \u202E.
/// </summary>
internal static class AgentApprovalText
{
    internal const int MaxTitleChars = 200;

    private const string Indent = "    ";

    private static readonly JsonSerializerOptions Readable = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Keeps line feeds, tabs and spaces. Escaping escaped text changes nothing.</summary>
    internal static string Escape(string text)
    {
        var result = new StringBuilder(text.Length);
        for (int index = 0; index < text.Length;)
        {
            // Half a surrogate pair is no character.
            bool whole = Rune.TryGetRuneAt(text, index, out var rune);
            int length = whole ? rune.Utf16SequenceLength : 1;
            if (whole && Visible(rune)) result.Append(text, index, length);
            else
                for (int offset = 0; offset < length; offset++)
                    result.Append(CultureInfo.InvariantCulture, $"\\u{(int)text[index + offset]:X4}");
            index += length;
        }
        return result.ToString();
    }

    /// <summary>One short line. The detail holds everything, so a title may be cut.</summary>
    internal static string Title(string title)
    {
        string line = Escape(title).Replace('\n', ' ').Replace('\t', ' ');
        if (line.Length <= MaxTitleChars) return line;
        int length = char.IsHighSurrogate(line[MaxTitleChars - 1]) ? MaxTitleChars - 1 : MaxTitleChars;
        return line[..length] + "…";
    }

    internal static string Join(params IEnumerable<string?> parts) =>
        string.Join('\n', parts.Where(part => !string.IsNullOrEmpty(part)));

    internal static string Block(string label, string text) => $"{label}:\n{Marked(Indent, text)}";

    /// <summary>
    /// Text of a file, where CR LF line ends are normal. The label names them instead of an escape on every line. A
    /// carriage return on its own is still escaped later.
    /// </summary>
    internal static string FileText(string label, string text, string mark = Indent)
    {
        if (text.Contains("\r\n", StringComparison.Ordinal))
        {
            label += " (with CR LF line ends)";
            text = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        }
        return text.Length == 0 ? $"{label}: (empty)" : $"{label}:\n{Marked(mark, text)}";
    }

    internal static string Json(string label, JsonElement value) =>
        Block(label, JsonSerializer.Serialize(value, Readable));

    /// <summary>A path inside the project is relative to it. Every other path stays as the agent wrote it.</summary>
    internal static string ShortPath(string folder, string path)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path) || path.Contains("..", StringComparison.Ordinal)) return path;
            string relative = Path.GetRelativePath(folder, path);
            return Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal) ? path : relative;
        }
        catch (ArgumentException)
        {
            return path;
        }
    }

    private static string Marked(string mark, string text) =>
        mark + text.Replace("\n", "\n" + mark, StringComparison.Ordinal);

    private static bool Visible(Rune rune) => rune.Value switch
    {
        '\n' or '\t' or ' ' => true,
        // A screen shows nothing for these, although their category is not one of those below.
        0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or 0x2800 or 0x3164 or 0xFFA0 or 0xFFFC or 0x16FE4
            or 0x1D159 => false,
        >= 0x180B and <= 0x180F => false,
        >= 0xFE00 and <= 0xFE0F => false,
        >= 0xE0000 and <= 0xE0FFF => false,
        _ => Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.SpaceSeparator
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
    };
}

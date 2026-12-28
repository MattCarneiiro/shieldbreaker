using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>
/// Sends the output of the latest run in the selected project, one part per request. Output can hold paths or
/// secrets, so it needs its own grant. The tablet keeps the position, and the Host keeps nothing per connection.
/// </summary>
internal sealed partial class LogReadHandler(TaskRunner runner) : IDevRequest
{
    internal const int ReplyBytes = 8 * 1024;

    // A dialog that opens late starts this far from the end.
    internal const int FirstBytes = 16 * 1024;

    // Leaves room in the frame for the names, the result and the envelope.
    private const int TextBytes = 6 * 1024;

    public string Type => "logs_read";
    public DevPermission? Permission { get; } = new("log.read", "Read the output of the latest run in the selected project.");
    public int MaxReplyBytes => ReplyBytes;

    [GeneratedRegex(@"\A(0|[1-9][0-9]{0,17}):(0|[1-9][0-9]{0,17})\z")]
    private static partial Regex Cursor();

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && root.TryGetProperty("cursor", out var cursor) && cursor.ValueKind == JsonValueKind.String &&
        Cursor().IsMatch(cursor.GetString()!);

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return new("no_project");
        var cursor = root.GetProperty("cursor").GetString()!.Split(':');
        long run = long.Parse(cursor[0], CultureInfo.InvariantCulture);
        long position = long.Parse(cursor[1], CultureInfo.InvariantCulture);
        for (int limit = TextBytes; ; limit /= 2)
        {
            var part = runner.Read(run, position, FirstBytes, limit);
            if (part is null || part.Run.Command.Workspace != project.Name) return new("no_run");
            string text = Clean(Encoding.UTF8.GetString(part.Bytes));
            // Escapes and replaced bytes make the text at most three times longer. Send a shorter part instead.
            if (JsonSerializer.SerializeToUtf8Bytes(text, ProbeProtocol.DisplayReplyOptions).Length > TextBytes)
                continue;
            return new("ok", new
            {
                project = project.Name,
                run = TaskListHandler.Describe(part.Run),
                cursor = string.Create(CultureInfo.InvariantCulture, $"{part.Id}:{part.Next}"),
                text,
                skipped = part.Skipped,
                more = part.More
            }, run == part.Id ? "" : $"Tablet {Type}: reading {part.Run.Command.Name} in {project.Name}.");
        }
    }

    /// <summary>
    /// Keeps line breaks and tabs, and drops every other control character. A mark that changes the direction of
    /// text is shown as \uXXXX, so that a line reads in the order it is stored.
    /// </summary>
    internal static string Clean(string text)
    {
        var clean = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (c is '\u061C' or '\u200E' or '\u200F' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069'))
                clean.Append(@"\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            else if (c is '\n' or '\t' || !char.IsControl(c)) clean.Append(c);
        }
        return clean.ToString();
    }
}

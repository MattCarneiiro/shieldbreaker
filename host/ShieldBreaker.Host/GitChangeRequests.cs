using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>
/// The files of the latest list and the latest diff that was read. The tablet can ask only for these. The numbers never
/// repeat, so an old one finds nothing.
/// </summary>
internal sealed class GitListed
{
    internal static readonly DevPermission Permission =
        new("git.diff", "Read the uncommitted changes of the selected project, with file names and contents.");

    private readonly Dictionary<long, GitChange> changes = [];
    private Workspace? workspace;
    private long last;
    private (long Id, GitText Text)? open;

    /// <summary>Replaces the list and returns the number of each change, in the same order.</summary>
    internal long[] Replace(Workspace project, IReadOnlyList<GitChange> listed)
    {
        workspace = project;
        open = null;
        changes.Clear();
        foreach (var change in listed) changes.Add(++last, change);
        return [.. changes.Keys.Order()];
    }

    internal GitChange? Find(Workspace project, long id) => project == workspace ? changes.GetValueOrDefault(id) : null;

    /// <summary>The start of a diff is always read again. Its later parts come from the same text.</summary>
    internal GitText? Text(long id, long position, Func<GitText> read)
    {
        if (position == 0) open = (id, read());
        return open is { } kept && kept.Id == id ? kept.Text : null;
    }
}

/// <summary>Lists the changed files of the selected project, first the staged ones, without their diffs.</summary>
internal sealed class GitChangesHandler(IGitChanges git, GitListed listed) : IDevRequest
{
    internal const int ReplyBytes = 16 * 1024;

    public string Type => "git_changes";
    public DevPermission? Permission => GitListed.Permission;
    public int MaxReplyBytes => ReplyBytes;

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return new("no_project");
        var result = git.List(project);
        if (result.Status != "ok") return new(result.Status, Log: $"Tablet {Type}: {result.Status} in {project.Name}.");
        long[] ids = listed.Replace(project, result.Changes);

        DevReply Build((long Id, GitChange Change)[] kept) => new("ok", new
        {
            project = project.Name,
            changes = kept.Select(entry => new
            {
                id = entry.Id,
                path = Shown(entry.Change.Path, AgentChangesHandler.ListedPathChars),
                staged = entry.Change.Staged,
                kind = entry.Change.Kind,
                added = entry.Change.Added,
                removed = entry.Change.Removed,
                binary = entry.Change.Binary
            }).ToArray(),
            skipped = result.Skipped || kept.Length < result.Changes.Count
        }, $"Tablet {Type}: listing the changes of {project.Name}.");

        return Build(DevRequests.Fit(Type, [.. ids.Zip(result.Changes)], ReplyBytes, Build));
    }

    /// <summary>A path that is safe to show in one line. The file name at its end stays.</summary>
    internal static string Shown(string path, int limit) => AgentChanges.Middle(
        LogReadHandler.Clean(new string([.. path.Select(c => char.IsControl(c) ? '?' : c)])), limit);
}

/// <summary>Sends the diff of one listed file, one part per request. The path and the diff never reach the console.</summary>
internal sealed partial class GitChangeHandler(IGitChanges git, GitListed listed) : IDevRequest
{
    internal const int ReplyBytes = AgentChangeHandler.ReplyBytes;

    public string Type => "git_change";
    public DevPermission? Permission => GitListed.Permission;
    public int MaxReplyBytes => ReplyBytes;

    // Change and position in the text.
    [GeneratedRegex(@"\A([1-9][0-9]{0,17}):(0|[1-9][0-9]{0,17})\z")]
    private static partial Regex Change();

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && root.TryGetProperty("change", out var change) && change.ValueKind == JsonValueKind.String &&
        Change().IsMatch(change.GetString()!);

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return new("no_project");
        long[] numbers = [.. root.GetProperty("change").GetString()!.Split(':')
            .Select(part => long.Parse(part, CultureInfo.InvariantCulture))];
        if (listed.Find(project, numbers[0]) is not { } change ||
            listed.Text(numbers[0], numbers[1], () => git.Read(project, change)) is not { } diff) return new("gone");
        if (diff.Status != "ok") return new(diff.Status, Log: $"Tablet {Type}: {diff.Status} in {project.Name}.");
        if (numbers[1] > diff.Text.Length) return new("gone");
        string path = GitChangesHandler.Shown(change.Path, AgentChanges.MaxPathChars);
        int start = (int)numbers[1];
        int end = AgentChangeHandler.PartEnd(diff.Text, start,
            ReplyBytes - AgentChangeHandler.EnvelopeBytes - AgentChangeHandler.Bytes(path));
        return new("ok", new
        {
            path,
            text = diff.Text[start..end],
            next = end < diff.Text.Length ? end : (int?)null,
            truncated = diff.Truncated
        }, start == 0 ? $"Tablet {Type}: showing a change in {project.Name}." : "");
    }
}

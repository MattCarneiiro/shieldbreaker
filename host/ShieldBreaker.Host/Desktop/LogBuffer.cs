using System.Text;

namespace ShieldBreaker.Host.Desktop;

/// <summary>
/// The console of the program without a console. It keeps the latest lines in memory and writes nothing to disk.
/// Any thread may write.
/// </summary>
internal sealed class LogBuffer(TimeProvider? clock = null) : TextWriter
{
    internal const int MaxLines = 1000;
    internal const int MaxLineChars = 2000;

    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly Queue<string> lines = new();
    private readonly StringBuilder partial = new();
    private readonly Lock gate = new();
    private long version;

    public override Encoding Encoding => Encoding.UTF8;

    /// <summary>Grows with each new line, so a window redraws only after a change.</summary>
    internal long Version
    {
        get { lock (gate) return version; }
    }

    internal string[] Lines()
    {
        lock (gate) return [.. lines];
    }

    public override void Write(char value)
    {
        lock (gate) Append(value);
    }

    public override void Write(string? value)
    {
        lock (gate)
            foreach (char item in value ?? "") Append(item);
    }

    // One lock for the text and its end, so that two threads never share a line.
    public override void WriteLine(string? value)
    {
        lock (gate)
        {
            foreach (char item in value ?? "") Append(item);
            Append('\n');
        }
    }

    private void Append(char value)
    {
        if (value == '\r') return;
        if (value != '\n')
        {
            if (partial.Length < MaxLineChars) partial.Append(value);
            return;
        }
        if (lines.Count == MaxLines) lines.Dequeue();
        lines.Enqueue($"{time.GetLocalNow():HH:mm:ss}  {partial}");
        partial.Clear();
        version++;
    }
}

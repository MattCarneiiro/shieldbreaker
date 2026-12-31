using System.Runtime.InteropServices;
using System.Text.Json;
using Input = ShieldBreaker.Host.KeyboardShortcuts.Input;

namespace ShieldBreaker.Host;

/// <summary>What the mouse and the keyboard of the tablet need from Windows. A test replaces all of it.</summary>
internal sealed record InputDevice(
    Func<Input[], uint> Send,
    Func<ushort, bool> IsDown,
    /// <summary>The pointer is over a window of this program.</summary>
    Func<bool> PointerOnOwnWindow,
    /// <summary>A window of this program has the keyboard.</summary>
    Func<bool> OwnWindowInFront,
    /// <summary>The person at the PC locked it.</summary>
    Func<bool> Locked)
{
    internal static InputDevice Windows { get; } = new(
        inputs => OperatingSystem.IsWindows() ? SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) : 0,
        key => OperatingSystem.IsWindows() && (GetAsyncKeyState(key) & 0x8000) != 0,
        () => OperatingSystem.IsWindows() && GetCursorPos(out var point) && IsOwn(WindowFromPoint(point)),
        () => OperatingSystem.IsWindows() && IsOwn(GetForegroundWindow()),
        () => OperatingSystem.IsWindows() && IsLocked());

    /// <summary>Windows accepts input for the picture of the lock screen, so its answer alone would look like success.</summary>
    private static bool IsLocked()
    {
        const int currentSession = -1, sessionInfo = 25, flagsOffset = 16, locked = 0;
        if (!WTSQuerySessionInformation(IntPtr.Zero, currentSession, sessionInfo, out IntPtr buffer, out int size)) return false;
        try
        {
            return size >= flagsOffset + sizeof(int) && Marshal.ReadInt32(buffer) == 1 &&
                Marshal.ReadInt32(buffer, flagsOffset) == locked;
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    internal static bool IsOwn(IntPtr window)
    {
        if (window == IntPtr.Zero) return false;
        _ = GetWindowThreadProcessId(window, out uint process);
        return process == Environment.ProcessId;
    }

    [DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQuerySessionInformation(IntPtr server, int session, int kind, out IntPtr buffer, out int size);

    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    private static extern void WTSFreeMemory(IntPtr buffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr WindowFromPoint(Point point);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
}

/// <summary>
/// Moves the pointer, clicks, types and presses keys for the tablet. Nothing reaches the windows of this program, so
/// the tablet can't give itself a permission. While a question of the tablet waits for the person at the PC, it moves
/// and presses nothing at all, so it can't answer the question or move the pointer of that person onto a button.
/// A held button ends by itself, because the connection can end first.
/// </summary>
internal sealed class RemoteInput(InputDevice device, TimeProvider time, Func<bool>? asking = null) : IDisposable
{
    internal static readonly TimeSpan LongestHold = TimeSpan.FromSeconds(2);

    internal static readonly DevPermission Mouse = new("input.mouse", "Move the mouse, click and scroll.");
    internal static readonly DevPermission Keyboard = new("input.keyboard", "Type text and press keys.");

    private const uint Move = 0x0001, LeftDown = 0x0002, LeftUp = 0x0004, RightDown = 0x0008, RightUp = 0x0010, Wheel = 0x0800;
    private const uint Extended = 0x0001, KeyUp = 0x0002, Unicode = 0x0004;
    private const ushort Shift = 0x10, Control = 0x11, Alt = 0x12, Windows = 0x5B, RightWindows = 0x5C;

    /// <summary>A fixed catalogue. The last key of a chord is pressed while the others are down.</summary>
    internal static IReadOnlyDictionary<string, ushort[]> Keys { get; } = new Dictionary<string, ushort[]>(StringComparer.Ordinal)
    {
        ["enter"] = [0x0D],
        ["backspace"] = [0x08],
        ["delete"] = [0x2E],
        ["tab"] = [0x09],
        ["escape"] = [0x1B],
        ["left"] = [0x25],
        ["up"] = [0x26],
        ["right"] = [0x27],
        ["down"] = [0x28],
        ["start"] = [Windows],
        ["switch"] = [Alt, 0x09],
        ["copy"] = [Control, 'C'],
        ["cut"] = [Control, 'X'],
        ["paste"] = [Control, 'V'],
        ["undo"] = [Control, 'Z'],
        ["save"] = [Control, 'S']
    };

    private readonly Lock gate = new();
    private ITimer? hold;

    /// <summary>A button of the tablet is down on this PC.</summary>
    internal bool Holding
    {
        get { lock (gate) return hold is not null; }
    }

    internal string Point(string action, int x, int y)
    {
        lock (gate)
        {
            // Letting go stays possible. A held button is not kept down, so it ends by itself.
            if (action != "up" && asking?.Invoke() == true)
                return action == "move" && x == 0 && y == 0 ? "done" : "protected";
            // Every request of a tablet that is still there keeps the button down.
            hold?.Change(LongestHold, Timeout.InfiniteTimeSpan);
            if (action != "up" && device.Locked()) return "failed";
            if (action == "move") return x == 0 && y == 0 ? "done" : Sent([PointerInput(Move, x, y)]);
            if (action == "up")
            {
                Release();
                return "done";
            }
            if (device.PointerOnOwnWindow()) return "protected";
            switch (action)
            {
                case "scroll":
                    return y == 0 ? "done" : Sent([PointerInput(Wheel, data: y)]);
                case "click":
                    // A click while the button is down would end the drag of the user.
                    return hold is not null ? "failed" : Sent([PointerInput(LeftDown), PointerInput(LeftUp)]);
                case "rightclick":
                    return Sent([PointerInput(RightDown), PointerInput(RightUp)]);
                default:
                    if (hold is not null) return "done";
                    string status = Sent([PointerInput(LeftDown)]);
                    if (status == "done")
                        hold = time.CreateTimer(_ => { lock (gate) Release(); }, null, LongestHold, Timeout.InfiniteTimeSpan);
                    return status;
            }
        }
    }

    internal string Type(string text)
    {
        if (Refusal() is { } refusal) return refusal;
        var inputs = new List<Input>(text.Length * 2);
        foreach (char unit in text)
        {
            // Programs expect the real keys for these two.
            if (unit is '\n' or '\t')
            {
                ushort key = unit == '\n' ? (ushort)0x0D : (ushort)0x09;
                inputs.AddRange([Input.Key(key), Input.Key(key, KeyUp)]);
            }
            else inputs.AddRange([Character(unit, Unicode), Character(unit, Unicode | KeyUp)]);
        }
        return Sent([.. inputs]);
    }

    internal string Press(string key)
    {
        // Windows itself takes these two, and without them the tablet could not leave the window of this program.
        if (Refusal(leaves: key is "switch" or "start") is { } refusal) return refusal;
        return Chord(Keys[key]);
    }

    /// <summary>A shortcut that Windows itself takes, so it also works while a window of this program is in front.</summary>
    internal string Shell(params ushort[] chord) => Refusal(leaves: true) ?? Chord(chord);

    private string Chord(ushort[] chord)
    {
        if (chord.Any(device.IsDown)) return "failed";
        Input Up(ushort code) => Input.Key(code, KeyUp | Flags(code));
        Input[] down = [.. chord.Select(code => Input.Key(code, Flags(code)))];
        Input[] up = [.. chord.Reverse().Select(Up)];
        return Sent([.. down, .. up]);
    }

    /// <summary>A key that the person at the PC holds would turn the text into shortcuts.</summary>
    private string? Refusal(bool leaves = false) => device.Locked() ? "failed"
        : asking?.Invoke() == true || !leaves && device.OwnWindowInFront() ? "protected"
        : new[] { Shift, Control, Alt, Windows, RightWindows }.Any(device.IsDown) ? "failed" : null;

    private string Sent(Input[] inputs)
    {
        uint sent = device.Send(inputs);
        if (sent == inputs.Length) return "done";
        // Never leave a key or a button down after a part was accepted, and never send the rest later.
        if (sent > 0)
        {
            var open = new List<Input>();
            foreach (var input in inputs.Take((int)sent)) Track(open, input);
            if (open.Count > 0) device.Send([.. open.AsEnumerable().Reverse()]);
        }
        return "failed";
    }

    /// <summary>Keeps the releases that are still missing.</summary>
    private static void Track(List<Input> open, Input input)
    {
        if (input.Type != 0)
        {
            var key = input.Data.Keyboard;
            if ((key.Flags & KeyUp) == 0)
            {
                key.Flags |= KeyUp;
                input.Data.Keyboard = key;
                open.Add(input);
            }
            else open.RemoveAll(other => other.Data.Keyboard.VirtualKey == key.VirtualKey &&
                other.Data.Keyboard.ScanCode == key.ScanCode);
        }
        else if (input.Data.Mouse.Flags is LeftDown or RightDown) open.Add(PointerInput(input.Data.Mouse.Flags << 1));
        else if (input.Data.Mouse.Flags is LeftUp or RightUp) open.Clear();
    }

    private void Release()
    {
        if (hold is null) return;
        hold.Dispose();
        hold = null;
        device.Send([PointerInput(LeftUp)]);
    }

    private static uint Flags(ushort key) =>
        key is >= 0x25 and <= 0x28 or 0x2C or 0x2E or Windows ? Extended : 0;

    private static Input Character(char unit, uint flags) => new()
    {
        Type = 1,
        Data = new() { Keyboard = new() { ScanCode = unit, Flags = flags } }
    };

    private static Input PointerInput(uint flags, int x = 0, int y = 0, int data = 0) => new()
    {
        Type = 0,
        Data = new() { Mouse = new() { X = x, Y = y, Data = unchecked((uint)data), Flags = flags } }
    };

    public void Dispose()
    {
        lock (gate) Release();
    }
}

/// <summary>One movement, scroll or button of the tablet's mouse.</summary>
internal sealed class InputPointerHandler(RemoteInput input) : IDevRequest
{
    internal const int Farthest = 4096;

    public string Type => "input_pointer";
    public DevPermission? Permission => RemoteInput.Mouse;

    public bool IsValid(JsonElement root, int extraFields)
    {
        if (extraFields != 3 || Text(root, "action") is not { } action ||
            Distance(root, "x") is not { } x || Distance(root, "y") is not { } y) return false;
        return action switch
        {
            "move" => true,
            "scroll" => x == 0,
            "click" or "rightclick" or "down" or "up" => x == 0 && y == 0,
            _ => false
        };
    }

    // No line in the log. A finger sends many of these each second.
    public DevReply Respond(JsonElement root, DevSession session) =>
        new(input.Point(Text(root, "action")!, Distance(root, "x")!.Value, Distance(root, "y")!.Value));

    internal static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? Distance(JsonElement root, string name) =>
        Text(root, name) is { Length: <= 5 } text &&
        int.TryParse(text, System.Globalization.NumberStyles.AllowLeadingSign,
            System.Globalization.CultureInfo.InvariantCulture, out int value) &&
        value is >= -Farthest and <= Farthest &&
        value.ToString(System.Globalization.CultureInfo.InvariantCulture) == text ? value : null;
}

/// <summary>A short text for the window in front. The log says its length only.</summary>
internal sealed class InputTextHandler(RemoteInput input) : IDevRequest
{
    internal const int Longest = 200;

    public string Type => "input_text";
    public DevPermission? Permission => RemoteInput.Keyboard;

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && InputPointerHandler.Text(root, "text") is { Length: >= 1 and <= Longest } text &&
        !text.Any(unit => char.IsControl(unit) && unit is not ('\n' or '\t'));

    public DevReply Respond(JsonElement root, DevSession session)
    {
        string text = InputPointerHandler.Text(root, "text")!, status = input.Type(text);
        return new(status, Log: status == "done" ? $"Tablet typed {text.Length} characters." : "Tablet could not type.");
    }
}

/// <summary>One key or chord of the catalogue.</summary>
internal sealed class InputKeyHandler(RemoteInput input) : IDevRequest
{
    public string Type => "input_key";
    public DevPermission? Permission => RemoteInput.Keyboard;

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && InputPointerHandler.Text(root, "key") is { } key && RemoteInput.Keys.ContainsKey(key);

    public DevReply Respond(JsonElement root, DevSession session) =>
        new(input.Press(InputPointerHandler.Text(root, "key")!));
}

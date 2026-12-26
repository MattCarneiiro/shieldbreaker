using System.Runtime.InteropServices;

namespace ShieldBreaker.Host;

internal enum KeyboardShortcut : ushort
{
    SelectAll = 'A',
    Find = 'F'
}

internal static class KeyboardShortcuts
{
    internal const string SelectAllId = "keyboard.selectall";
    internal const string FindId = "keyboard.find";
    private const ushort Control = 0x11;
    private const uint KeyUp = 0x0002;
    private const uint KeyboardInput = 1;
    private static readonly int InputSize = Marshal.SizeOf<Input>();

    internal static bool TrySend(KeyboardShortcut shortcut)
    {
        if (!OperatingSystem.IsWindows() || GetForegroundWindow() == IntPtr.Zero) return false;
        return TrySend(shortcut, key => (GetAsyncKeyState(key) & 0x8000) != 0,
            inputs => SendInput((uint)inputs.Length, inputs, InputSize));
    }

    internal static bool TrySend(KeyboardShortcut shortcut, Func<ushort, bool> isDown, Func<Input[], uint> send)
    {
        if (shortcut is not (KeyboardShortcut.SelectAll or KeyboardShortcut.Find)) return false;
        ushort key = (ushort)shortcut;
        // Existing physical input can change the chord. Refuse instead of releasing the operator's keys.
        if (isDown(Control) || isDown(0x10) || isDown(0x12) || isDown(0x5B) || isDown(0x5C) || isDown(key))
            return false;

        var releaseKey = Input.Key(key, KeyUp);
        var releaseControl = Input.Key(Control, KeyUp);
        uint sent = send([Input.Key(Control), Input.Key(key), releaseKey, releaseControl]);
        if (sent == 4) return true;
        // Release only synthetic keys still held after a partial insertion. Never replay the chord.
        if (sent == 2) send([releaseKey, releaseControl]);
        else if (sent is 1 or 3) send([releaseControl]);
        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Input
    {
        public uint Type;
        public InputData Data;

        internal static Input Key(ushort key, uint flags = 0) => new()
        {
            Type = KeyboardInput,
            Data = new InputData { Keyboard = new KeyInput { VirtualKey = key, Flags = flags } }
        };
    }

    // INPUT needs the full native union size, including its larger mouse member.
    [StructLayout(LayoutKind.Explicit)]
    internal struct InputData
    {
        [FieldOffset(0)] public KeyInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput
    {
        public int X;
        public int Y;
        public uint Data;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();
}

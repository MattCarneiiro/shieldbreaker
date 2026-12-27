using System.Runtime.InteropServices;
using Input = ShieldBreaker.Host.KeyboardShortcuts.Input;

namespace ShieldBreaker.Host;

// Windows virtual-key codes for the media and volume keys.
internal enum MediaKey : ushort
{
    Mute = 0xAD,
    VolumeDown = 0xAE,
    VolumeUp = 0xAF,
    NextTrack = 0xB0,
    PreviousTrack = 0xB1,
    PlayPause = 0xB3
}

internal sealed record MediaAction(string Id, MediaKey Key, string Label);

internal static class MediaKeys
{
    internal const string PlayPauseId = "media.playpause";
    internal const string NextId = "media.next";
    internal const string PreviousId = "media.previous";
    internal const string MuteId = "media.mute";
    internal const string VolumeUpId = "media.volumeup";
    internal const string VolumeDownId = "media.volumedown";
    private const uint ExtendedKey = 0x0001;
    private const uint KeyUp = 0x0002;
    private static readonly int InputSize = Marshal.SizeOf<Input>();

    // A fixed catalog. The tablet sends only one of these IDs and never a key code.
    internal static IReadOnlyList<MediaAction> Catalog { get; } =
    [
        new(PlayPauseId, MediaKey.PlayPause, "Play/Pause"),
        new(NextId, MediaKey.NextTrack, "Next track"),
        new(PreviousId, MediaKey.PreviousTrack, "Previous track"),
        new(MuteId, MediaKey.Mute, "Mute toggle"),
        new(VolumeUpId, MediaKey.VolumeUp, "Volume up"),
        new(VolumeDownId, MediaKey.VolumeDown, "Volume down")
    ];

    internal static bool IsId(string id) => Catalog.Any(action => action.Id == id);

    internal static bool TrySend(MediaKey key)
    {
        if (!OperatingSystem.IsWindows()) return false;
        return TrySend(key, vk => (GetAsyncKeyState(vk) & 0x8000) != 0,
            inputs => SendInput((uint)inputs.Length, inputs, InputSize));
    }

    internal static bool TrySend(MediaKey key, Func<ushort, bool> isDown, Func<Input[], uint> send)
    {
        if (!Enum.IsDefined(key)) return false;
        ushort vk = (ushort)key;
        // A physically held media key would make the synthetic release end the operator's press.
        if (isDown(vk)) return false;

        // Media keys are extended keys. Windows routes them to the shell and media session, not the foreground app.
        var release = Input.Key(vk, ExtendedKey | KeyUp);
        uint sent = send([Input.Key(vk, ExtendedKey), release]);
        if (sent == 2) return true;
        // Release a synthetic key left down by a partial insertion. Never replay the press.
        if (sent == 1) send([release]);
        return false;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern short GetAsyncKeyState(int key);
}

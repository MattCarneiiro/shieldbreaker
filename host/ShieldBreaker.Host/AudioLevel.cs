using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>The volume of the default output of this PC. The level is from 0 to 100.</summary>
internal readonly record struct AudioVolume(int Level, bool Muted);

/// <summary>
/// Core Audio of Windows. It changes what is given on the default output device of the moment and then reads both
/// values. Null when there is no output device or Windows refuses.
/// </summary>
internal static class CoreAudio
{
    private const int Render = 0, Multimedia = 1, AllContexts = 23;

    internal static AudioVolume? Apply(int? level, bool? muted)
    {
        if (!OperatingSystem.IsWindows()) return null;
        object? enumerator = null, device = null, endpoint = null;
        try
        {
            enumerator = new DeviceEnumerator();
            if (((IDeviceEnumerator)enumerator).GetDefaultAudioEndpoint(Render, Multimedia, out var found) < 0) return null;
            device = found;
            var wanted = typeof(IEndpointVolume).GUID;
            if (found.Activate(ref wanted, AllContexts, IntPtr.Zero, out endpoint) < 0) return null;
            var volume = (IEndpointVolume)endpoint;
            var context = Guid.Empty;
            // A new level never ends the mute. Windows keeps the two apart, and so does the tablet.
            if (level is { } target && volume.SetMasterVolumeLevelScalar(target / 100f, ref context) < 0) return null;
            if (muted is { } silent && volume.SetMute(silent, ref context) < 0) return null;
            if (volume.GetMasterVolumeLevelScalar(out float scalar) < 0 || volume.GetMute(out bool off) < 0) return null;
            return new AudioVolume(Math.Clamp((int)Math.Round(scalar * 100), 0, 100), off);
        }
        catch (Exception error) when (error is COMException or InvalidCastException)
        {
            return null;
        }
        finally
        {
            foreach (var held in new[] { endpoint, device, enumerator })
                if (held is not null) Marshal.FinalReleaseComObject(held);
        }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class DeviceEnumerator;

    // The methods stand in the order of the Windows interfaces. The ones that are not called only keep that order.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        [PreserveSig] int Activate(ref Guid id, int context, IntPtr parameters,
            [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint channels);
        [PreserveSig] int SetMasterVolumeLevel(float decibels, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float decibels);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float decibels, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float decibels);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
}

/// <summary>What the two requests of the volume share.</summary>
internal static class AudioLevel
{
    internal static readonly DevPermission Permission = new("media.level", "See and set the volume of the PC.");

    internal static DevReply Reply(AudioVolume? now, string log = "") => now is { } volume
        ? new("ok", new { level = volume.Level, muted = volume.Muted }, log)
        : new("unavailable");
}

/// <summary>The level and the mute of the PC. The tablet asks often while it shows them, so there is no log line.</summary>
internal sealed class AudioStateRequest(Func<int?, bool?, AudioVolume?> device) : IDevRequest
{
    public string Type => "audio_state";

    public bool Repeats => true;
    public DevPermission? Permission => AudioLevel.Permission;

    public DevReply Respond(JsonElement root, DevSession session) => AudioLevel.Reply(device(null, null));
}

/// <summary>Sets the level or the mute, never both at once.</summary>
internal sealed class AudioSetRequest(Func<int?, bool?, AudioVolume?> device) : IDevRequest
{
    public string Type => "audio_set";
    public DevPermission? Permission => AudioLevel.Permission;

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && (Level(root) is not null || Muted(root) is not null);

    // A finger on the slider sends many levels, so only the mute has a log line.
    public DevReply Respond(JsonElement root, DevSession session)
    {
        bool? muted = Muted(root);
        return AudioLevel.Reply(device(Level(root), muted),
            muted is null ? "" : muted.Value ? "Tablet muted the PC." : "Tablet unmuted the PC.");
    }

    private static int? Level(JsonElement root) =>
        InputPointerHandler.Text(root, "level") is { Length: >= 1 and <= 3 } text &&
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value <= 100 &&
        value.ToString(CultureInfo.InvariantCulture) == text ? value : null;

    private static bool? Muted(JsonElement root) => InputPointerHandler.Text(root, "muted") switch
    {
        "true" => true,
        "false" => false,
        _ => null
    };
}

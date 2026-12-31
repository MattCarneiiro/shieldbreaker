using System.Runtime.InteropServices;
using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>
/// One look at the PC. The processor times are those of all cores together since Windows started, and the second one
/// holds the idle time. Memory and disk are in bytes, the uptime in seconds. Battery is null on a PC without one.
/// </summary>
internal sealed record PcReading(long IdleTime, long ProcessorTime, long MemoryUsed, long MemoryTotal, long DiskFree,
    long DiskTotal, long Uptime, int? Battery = null, bool Charging = false)
{
    /// <summary>Only reads. Null when Windows can't answer.</summary>
    internal static PcReading? FromWindows()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GetSystemTimes(out long idle, out long kernel, out long user) || !GlobalMemoryStatusEx(ref memory))
            return null;
        long free, total;
        try
        {
            // Only the disk of Windows.
            var disk = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            (free, total) = (disk.AvailableFreeSpace, disk.TotalSize);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
        var (battery, charging) = GetSystemPowerStatus(out var power)
            ? ReadBattery(power.BatteryFlag, power.BatteryLifePercent) : default;
        return new(idle, kernel + user, (long)(memory.TotalPhysical - memory.AvailablePhysical),
            (long)memory.TotalPhysical, free, total, Environment.TickCount64 / 1000, battery, charging);
    }

    /// <summary>The flag 128 says that there is no battery. It is also set in 255, which means unknown.</summary>
    internal static (int? Percent, bool Charging) ReadBattery(byte flag, byte percent) =>
        (flag & 128) != 0 || percent > 100 ? (null, false) : (percent, (flag & 8) != 0);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        internal uint Length;
        internal uint Load;
        internal ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual,
            AvailableVirtual, AvailableExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        internal byte AcLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        internal uint BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);
}

/// <summary>
/// How busy the PC is, in whole numbers. It names no program, PC or user, and nothing is logged. The processor is the
/// difference to an earlier reading, so a request never waits.
/// </summary>
internal sealed class PcStatusRequest(Func<PcReading?> read, TimeProvider time) : IDevRequest
{
    private static readonly TimeSpan Shortest = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);
    // The developer requests of a Host run one after the other.
    private (long Idle, long Processor, long At)? before;

    public string Type => "pc_status";

    public bool Repeats => true;

    public DevPermission? Permission { get; } = new("pc.status", "See how busy the PC is.");

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (read() is not { } now) return new("failed");
        var data = new Dictionary<string, object>();
        if (Processor(now) is { } cpu) data["cpu"] = cpu;
        data["memoryUsed"] = now.MemoryUsed >> 20;
        data["memoryTotal"] = now.MemoryTotal >> 20;
        data["diskFree"] = now.DiskFree >> 30;
        data["diskTotal"] = now.DiskTotal >> 30;
        data["uptime"] = now.Uptime;
        if (now.Battery is { } battery)
        {
            data["battery"] = battery;
            data["charging"] = now.Charging;
        }
        return new("ok", data);
    }

    /// <summary>Null for the first reading, and when the earlier one is too close or too old to say something.</summary>
    private int? Processor(PcReading now)
    {
        long at = time.GetTimestamp();
        TimeSpan? age = before is { } earlier ? time.GetElapsedTime(earlier.At, at) : null;
        // A reading that is too close stays, so that a later request can use it.
        if (age < Shortest) return null;
        var last = before;
        before = (now.IdleTime, now.ProcessorTime, at);
        if (last is not { } from || age > Longest) return null;
        long all = now.ProcessorTime - from.Processor, idle = now.IdleTime - from.Idle;
        return all <= 0 ? null : (int)Math.Clamp(Math.Round(100.0 * (all - idle) / all), 0, 100);
    }
}

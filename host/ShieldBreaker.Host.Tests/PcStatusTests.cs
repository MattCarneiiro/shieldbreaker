using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public sealed class PcStatusTests
{
    /// <summary>A PC whose readings and clock the test sets.</summary>
    private sealed class Pc : TimeProvider
    {
        internal PcReading? Reading = new(0, 0, 6L << 30, 16L << 30, 200L << 30, 931L << 30, 93784);
        private long ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;

        /// <summary>Time passes, and the processor does this much work and rest in it.</summary>
        internal void Pass(double seconds, long busy, long idle)
        {
            ticks += TimeSpan.FromSeconds(seconds).Ticks;
            Reading = Reading! with
            {
                IdleTime = Reading.IdleTime + idle,
                ProcessorTime = Reading.ProcessorTime + busy + idle
            };
        }
    }

    private readonly Pc pc = new();
    private readonly PcStatusRequest request;

    public PcStatusTests() => request = new(() => pc.Reading, pc);

    private JsonObject Data()
    {
        var reply = request.Respond(default, null!);
        Assert.Equal("ok", reply.Status);
        Assert.Empty(reply.Log);
        return JsonSerializer.SerializeToNode(reply.Data)!.AsObject();
    }

    private int? Cpu() => Data()["cpu"]?.GetValue<int>();

    [Fact]
    public void TheFirstReplyHasWholeNumbersAndNoProcessor()
    {
        Assert.Equal("""{"memoryUsed":6144,"memoryTotal":16384,"diskFree":200,"diskTotal":931,"uptime":93784}""",
            Data().ToJsonString());
    }

    [Fact]
    public void ABatteryAddsItsChargeAndWhetherItCharges()
    {
        pc.Reading = pc.Reading! with { Battery = 57, Charging = false };

        var data = Data();

        Assert.Equal(57, data["battery"]!.GetValue<int>());
        Assert.False(data["charging"]!.GetValue<bool>());
    }

    [Fact]
    public void TheProcessorIsTheDifferenceBetweenTwoReadings()
    {
        Assert.Null(Cpu());
        pc.Pass(3, busy: 300, idle: 100);
        Assert.Equal(75, Cpu());
        pc.Pass(3, busy: 0, idle: 400);
        Assert.Equal(0, Cpu());
        pc.Pass(3, busy: 400, idle: 0);
        Assert.Equal(100, Cpu());
    }

    [Fact]
    public void AReadingThatIsTooCloseStaysForALaterOne()
    {
        Data();
        pc.Pass(0.4, busy: 100, idle: 0);
        Assert.Null(Cpu());
        pc.Pass(0.1, busy: 0, idle: 100);
        // Both halves count, because the one in the middle did not replace the first.
        Assert.Equal(50, Cpu());
    }

    [Fact]
    public void AReadingThatIsTooOldSaysNothingAboutNow()
    {
        Data();
        pc.Pass(30.1, busy: 100, idle: 100);
        Assert.Null(Cpu());
        pc.Pass(30, busy: 100, idle: 300);
        Assert.Equal(25, Cpu());
    }

    [Fact]
    public void CountersThatDidNotMoveGiveNoProcessor()
    {
        Data();
        pc.Pass(3, busy: 0, idle: 0);
        Assert.Null(Cpu());
    }

    [Fact]
    public void SaysFailedWhenWindowsCannotAnswer()
    {
        pc.Reading = null;

        var reply = request.Respond(default, null!);

        Assert.Equal("failed", reply.Status);
        Assert.Null(reply.Data);
    }

    [Theory]
    [InlineData(0, 40, 40, false)]
    [InlineData(8, 40, 40, true)]
    [InlineData(1, 100, 100, false)]
    [InlineData(128, 255, null, false)]
    [InlineData(255, 255, null, false)]
    [InlineData(0, 255, null, false)]
    public void ReadsTheBatteryFlagsOfWindows(byte flag, byte percent, int? battery, bool charging) =>
        Assert.Equal((battery, charging), PcReading.ReadBattery(flag, percent));

    /// <summary>It only reads, so it can run anywhere. It finds a wrong call or structure.</summary>
    [Fact]
    public void WindowsAnswersWithValuesThatCanBeRight()
    {
        if (!OperatingSystem.IsWindows()) return;

        var reading = PcReading.FromWindows();

        Assert.NotNull(reading);
        Assert.True(reading.IdleTime > 0 && reading.IdleTime <= reading.ProcessorTime);
        Assert.InRange(reading.MemoryUsed, 1, reading.MemoryTotal);
        Assert.InRange(reading.MemoryTotal, 1L << 29, 1L << 44);
        Assert.InRange(reading.DiskFree, 0, reading.DiskTotal);
        Assert.InRange(reading.DiskTotal, 1L << 30, long.MaxValue);
        Assert.True(reading.Uptime > 0);
        if (reading.Battery is { } battery) Assert.InRange(battery, 0, 100);
    }
}

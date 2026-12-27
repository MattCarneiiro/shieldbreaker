using System.Runtime.InteropServices;

namespace ShieldBreaker.Host.Tests;

public class KeyboardShortcutTests
{
    [Theory]
    [InlineData(0x41)]
    [InlineData(0x46)]
    public void SendsOneCompleteChordInWin32Order(int key)
    {
        Assert.Equal(IntPtr.Size == 8 ? 40 : 28, Marshal.SizeOf<KeyboardShortcuts.Input>());
        var calls = new List<KeyboardShortcuts.Input[]>();
        Assert.True(KeyboardShortcuts.TrySend((KeyboardShortcut)key, _ => false, inputs =>
        {
            calls.Add(inputs);
            return (uint)inputs.Length;
        }));
        var chord = Assert.Single(calls);
        Assert.All(chord, input => Assert.Equal(1u, input.Type));
        Assert.Equal(new ushort[] { 0x11, (ushort)key, (ushort)key, 0x11 },
            chord.Select(input => input.Data.Keyboard.VirtualKey));
        Assert.Equal(new uint[] { 0, 0, 2, 2 }, chord.Select(input => input.Data.Keyboard.Flags));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 1)]
    public void PartialInsertionReleasesOnlySyntheticKeysWithoutRetrying(int count, int releases)
    {
        var calls = new List<KeyboardShortcuts.Input[]>();
        Assert.False(KeyboardShortcuts.TrySend(KeyboardShortcut.Find, _ => false, inputs =>
        {
            calls.Add(inputs);
            return calls.Count == 1 ? (uint)count : (uint)inputs.Length;
        }));
        Assert.Equal(releases == 0 ? 1 : 2, calls.Count);
        if (releases == 0) return;
        var cleanup = calls[1];
        Assert.Equal(releases, cleanup.Length);
        Assert.All(cleanup, input => Assert.Equal(2u, input.Data.Keyboard.Flags));
        Assert.Equal((ushort)0x11, cleanup[^1].Data.Keyboard.VirtualKey);
        if (releases == 2) Assert.Equal((ushort)'F', cleanup[0].Data.Keyboard.VirtualKey);
    }

    [Fact]
    public void HeldKeysAndUnsupportedChordsDoNotSendInput()
    {
        uint Unexpected(KeyboardShortcuts.Input[] _) => throw new InvalidOperationException("Sent input");
        foreach (ushort held in new ushort[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, 'F' })
            Assert.False(KeyboardShortcuts.TrySend(KeyboardShortcut.Find, key => key == held, Unexpected));
        Assert.False(KeyboardShortcuts.TrySend((KeyboardShortcut)'X', _ => false, Unexpected));
    }
}

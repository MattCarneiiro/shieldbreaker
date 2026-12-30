using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ShieldBreaker.Desktop.Look;

/// <summary>Short animations on the window's thread. A timer only runs while something moves.</summary>
internal static class Motion
{
    private const int GetClientAreaAnimation = 0x1042;

    /// <summary>False when the owner turned animations off in Windows.</summary>
    internal static bool Allowed
    {
        get
        {
            int enabled = 1;
            return !SystemParametersInfo(GetClientAreaAnimation, 0, ref enabled, 0) || enabled != 0;
        }
    }

    /// <summary>Calls update with 0 to 1, fast at first. Dispose stops it.</summary>
    internal static IDisposable Run(int milliseconds, Action<float> update)
    {
        var timer = new System.Windows.Forms.Timer { Interval = 15 };
        var clock = Stopwatch.StartNew();
        timer.Tick += (_, _) =>
        {
            float t = Math.Min(1, clock.ElapsedMilliseconds / (float)milliseconds);
            if (t >= 1) timer.Dispose();
            update(1 - MathF.Pow(1 - t, 3));
        };
        timer.Start();
        return timer;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(int action, int parameter, ref int value, int change);
}

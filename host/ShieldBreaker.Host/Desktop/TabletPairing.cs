using System.Security.Cryptography;
using System.Text.Json;

namespace ShieldBreaker.Host.Desktop;

/// <summary>
/// Exchanges the pins over the cable, with the steps and checks of scripts/Pair-USB.ps1. It replaces no pairing on
/// either side. Pins and serials stay out of every message.
/// </summary>
internal sealed class TabletPairing(IAdb adb, Func<bool> isPaired, Func<string, string> enroll)
{
    private const string Package = "io.github.mattcarneiiro.shieldbreaker";
    private const string ClientPin = "no_backup/sb-client.pin";
    private const string HostPin = "no_backup/sb-host.pin";
    private const string Empty = "EMPTY";

    /// <summary>Returns an empty text once both sides hold the pin of the other, or else what to do.</summary>
    internal async Task<string> Run(CancellationToken stop)
    {
        // Every step names the same device, so a tablet that is swapped meanwhile gets nothing.
        var (serial, problem) = await UsbBridge.Find(adb, stop);
        if (serial is null) return UsbBridge.Describe(problem);
        Task<AdbResult> Shell(string command) =>
            adb.Run(stop, "-s", serial, "shell", $"run-as {Package} {command}");

        var client = await Shell($"cat {ClientPin}");
        if (Lost(client) is { } clientLost) return clientLost;
        if (client.ExitCode != 0 || !Pairing.ValidPin(Line(client)))
        {
            return "The tablet is not ready. Open ShieldBreaker on it, tap Settings, Pair with the PC and Prepare, and " +
                "wait for Ready to pair.";
        }
        var saved = await Shell($"sh -c 'if test -e {HostPin}; then cat {HostPin}; else echo {Empty}; fi'");
        if (Lost(saved) is { } savedLost) return savedLost;
        if (saved.ExitCode != 0 || Line(saved) != Empty && !Pairing.ValidPin(Line(saved)))
            return "The saved pairing of the tablet could not be read. Connect the cable again and retry.";
        if (Line(saved) != Empty && !isPaired())
        {
            return "The tablet is already paired with a PC. On the tablet, tap Settings, Pair with the PC and " +
                "Forget, then Prepare, and try again.";
        }
        string pin;
        try
        {
            pin = enroll(Line(client));
        }
        catch (InvalidDataException)
        {
            return "This PC is paired with another tablet or with an older key of this one. Choose Forget first.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException
            or JsonException or FormatException)
        {
            return "The pairing record of this PC can't be used. Choose Forget and try again.";
        }
        if (!Pairing.ValidPin(pin)) throw new InvalidOperationException("The PC has no valid pin.");
        if (Line(saved) == Empty)
        {
            // set -C refuses to replace a pin that appeared meanwhile.
            var written = await Shell($"sh -c 'umask 077; set -C; echo {pin} > {HostPin}'");
            if (written.ExitCode != 0) return "The tablet did not save the pairing. Connect the cable again and retry.";
        }
        var actual = await Shell($"cat {HostPin}");
        if (actual.ExitCode != 0) return "The pairing could not be checked. Connect the cable again and retry.";
        return Line(actual) == pin ? ""
            : "The tablet is paired with another PC or an older key of this one. On the tablet, tap Settings, Pair " +
                "with the PC and Forget, then Prepare. Here, choose Forget and pair again.";
    }

    private static string Line(AdbResult result) => result.Output.TrimEnd('\r', '\n');

    /// <summary>The message for a cable that failed, or null when the answer comes from the tablet.</summary>
    private static string? Lost(AdbResult result)
    {
        if (result.ExitCode == 0) return null;
        var state = UsbBridge.Problem(result);
        return state == UsbState.Failed ? null : UsbBridge.Describe(state);
    }
}

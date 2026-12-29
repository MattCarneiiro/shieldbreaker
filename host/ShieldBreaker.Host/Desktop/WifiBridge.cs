using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ShieldBreaker.Host.Desktop;

/// <summary>The address to listen on, or null with the reason.</summary>
internal sealed record WifiChoice(IPAddress? Address, string Reason = "");

internal static class WifiAddress
{
    // Adapters of virtual machines and containers. One with a gateway carries a real network, such as an external
    // switch of Hyper-V, and counts.
    private static readonly string[] Virtual = ["Hyper-V", "vEthernet", "WSL", "Docker", "VirtualBox", "VMware"];

    /// <summary>
    /// A private IPv4 address of a cable or wireless adapter on a network that Windows marks as private. An adapter
    /// with a gateway comes first, then a cable.
    /// </summary>
    internal static WifiChoice Choose(IReadOnlyList<LanAdapter> adapters)
    {
        var local = adapters
            .Where(adapter => adapter.Up && IsCableOrWireless(adapter.Type) &&
                (adapter.HasGateway || !IsVirtual(adapter)))
            .SelectMany(adapter => adapter.Addresses.Where(ProbeServer.IsPrivateAddress)
                .Select(address => (adapter, address)))
            .ToList();
        var allowed = local.Where(entry => entry.adapter.Category == NetworkCategory.Private)
            .OrderByDescending(entry => entry.adapter.HasGateway)
            .ThenBy(entry => entry.adapter.Type == NetworkInterfaceType.Wireless80211)
            .ThenBy(entry => entry.address, StringComparer.Ordinal)
            .ToList();
        if (allowed.Count > 0) return new(IPAddress.Parse(allowed[0].address));
        if (local.Count == 0) return new(null, "No network with a private IPv4 address. Connect the PC to your network.");
        if (local.Any(entry => entry.adapter.Category == NetworkCategory.Public))
            return new(null, "Windows marks this network as public. Set it to private in Windows to use Wi-Fi.");
        if (local.Any(entry => entry.adapter.Category == NetworkCategory.Domain))
            return new(null, "This is a domain network. Wi-Fi works only on a network that Windows marks as private.");
        return new(null, "Windows did not say whether this network is private, so the PC does not listen on it.");
    }

    private static bool IsCableOrWireless(NetworkInterfaceType type) => type is NetworkInterfaceType.Ethernet
        or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT
        or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.Ethernet3Megabit
        or NetworkInterfaceType.Wireless80211;

    private static bool IsVirtual(LanAdapter adapter) => Virtual.Any(mark =>
        adapter.Description.Contains(mark, StringComparison.OrdinalIgnoreCase) ||
        adapter.Name.Contains(mark, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Keeps a listener on the chosen address while Wi-Fi is on. It follows a change of address and closes on a network
/// that is no longer private. It changes no firewall rule.
/// </summary>
internal sealed class WifiBridge(Func<IReadOnlyList<LanAdapter>> adapters, Func<IPAddress, IListener> listen)
{
    private volatile IListener? listener;
    private IPAddress? address;

    internal ConnectionState State => listener?.State ?? ConnectionState.Off;

    /// <summary>Returns what to show: the address, or why the PC does not listen.</summary>
    internal async Task<string> Check(bool enabled)
    {
        if (!enabled)
        {
            await Close();
            return "Off.";
        }
        WifiChoice choice;
        try
        {
            choice = WifiAddress.Choose(adapters());
        }
        catch (Exception)
        {
            // Without the answer of Windows, no network counts as private.
            choice = new(null, "Windows did not report its networks.");
        }
        if (choice.Address is null)
        {
            await Close();
            return choice.Reason;
        }
        if (!choice.Address.Equals(address))
        {
            await Close();
            try
            {
                listener = listen(choice.Address);
                address = choice.Address;
            }
            catch (SocketException error)
            {
                return error.SocketErrorCode == SocketError.AddressAlreadyInUse
                    ? "Another program uses port 38472 on this PC. Close it. The cable still works."
                    : $"Windows refused to listen on {choice.Address}: {error.SocketErrorCode}.";
            }
        }
        return $"Listening on {address}. Enter this address on the tablet.";
    }

    internal async Task Close()
    {
        var open = listener;
        listener = null;
        address = null;
        if (open is not null) await open.DisposeAsync();
    }
}

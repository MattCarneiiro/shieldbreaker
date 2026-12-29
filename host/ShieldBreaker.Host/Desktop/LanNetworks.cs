using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ShieldBreaker.Host.Desktop;

/// <summary>How Windows marks a network. The values of the first three are the ones of Windows.</summary>
internal enum NetworkCategory { Public = 0, Private = 1, Domain = 2, Unknown = 3 }

/// <summary>One network adapter of this PC with its IPv4 addresses.</summary>
internal sealed record LanAdapter(string Description, NetworkInterfaceType Type, bool Up, bool HasGateway,
    NetworkCategory Category, IReadOnlyList<string> Addresses, string Name = "");

/// <summary>Reads the adapters from Windows. It changes nothing.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsNetworks
{
    private static readonly Guid NetworkListManager = new("DCB00C01-570F-4A9B-8D69-199FDBA5723B");

    internal static IReadOnlyList<LanAdapter> Read()
    {
        var categories = Categories();
        return [.. NetworkInterface.GetAllNetworkInterfaces().Select(adapter =>
        {
            var properties = adapter.GetIPProperties();
            return new LanAdapter(adapter.Description, adapter.NetworkInterfaceType,
                adapter.OperationalStatus == OperationalStatus.Up,
                properties.GatewayAddresses.Any(gateway =>
                    gateway.Address.AddressFamily == AddressFamily.InterNetwork && !gateway.Address.Equals(IPAddress.Any)),
                Guid.TryParse(adapter.Id, out var id) && categories.TryGetValue(id, out var category)
                    ? category : NetworkCategory.Unknown,
                [.. properties.UnicastAddresses
                    .Where(address => address.Address.AddressFamily == AddressFamily.InterNetwork &&
                        address.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred)
                    .Select(address => address.Address.ToString())],
                adapter.Name);
        })];
    }

    /// <summary>The category of each connected adapter, from the Network List Manager of Windows.</summary>
    private static Dictionary<Guid, NetworkCategory> Categories()
    {
        var found = new Dictionary<Guid, NetworkCategory>();
        var manager = (INetworkListManager)Activator.CreateInstance(Type.GetTypeFromCLSID(NetworkListManager, true)!)!;
        try
        {
            var connections = manager.GetNetworkConnections();
            while (connections.Next(1, out var connection, out uint fetched) == 0 && fetched == 1 && connection is not null)
                found[connection.GetAdapterId()] = (NetworkCategory)connection.GetNetwork().GetCategory();
        }
        finally
        {
            Marshal.FinalReleaseComObject(manager);
        }
        return found;
    }

    // The members before the used ones only hold their places in the table of each interface.
    [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkListManager
    {
        void GetNetworks();
        void GetNetwork();
        IEnumNetworkConnections GetNetworkConnections();
    }

    [ComImport, Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IEnumNetworkConnections
    {
        void NewEnum();
        [PreserveSig]
        int Next(uint count, [MarshalAs(UnmanagedType.Interface)] out INetworkConnection? connection, out uint fetched);
    }

    [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkConnection
    {
        INetwork GetNetwork();
        void IsConnectedToInternet();
        void IsConnected();
        void GetConnectivity();
        void GetConnectionId();
        Guid GetAdapterId();
    }

    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetwork
    {
        void GetName();
        void SetName();
        void GetDescription();
        void SetDescription();
        void GetNetworkId();
        void GetDomainType();
        void GetNetworkConnections();
        void GetTimeCreatedAndConnected();
        void IsConnectedToInternet();
        void IsConnected();
        void GetConnectivity();
        int GetCategory();
    }
}

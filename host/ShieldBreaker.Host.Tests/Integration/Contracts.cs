using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests.Integration;

/// <summary>The examples of contracts/v1, copied next to the tests.</summary>
internal static class Contracts
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "contracts");

    /// <summary>The names of every example, without the schemas and the layout file that never reaches the Host.</summary>
    internal static string[] Messages() =>
    [
        .. Directory.GetFiles(Folder, "*.json").Select(file => Path.GetFileNameWithoutExtension(file))
            .Where(name => !name.EndsWith(".schema", StringComparison.Ordinal) && name != "deck_layout")
            .Order(StringComparer.Ordinal)
    ];

    internal static JsonObject Read(string name) =>
        JsonNode.Parse(File.ReadAllBytes(Path.Combine(Folder, name + ".json")))!.AsObject();
}

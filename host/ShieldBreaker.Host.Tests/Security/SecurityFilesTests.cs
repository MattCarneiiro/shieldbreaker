using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace ShieldBreaker.Host.Tests.Security;

/// <summary>What the Host keeps on disk, and what it repeats from the owner's files.</summary>
public sealed class SecurityFilesTests : IDisposable
{
    private const string Private = "private-marker";
    private readonly string root = Path.Combine(Path.GetTempPath(), "sb-security-" + Guid.NewGuid().ToString("N"));

    public SecurityFilesTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void SkippedEntriesAreReportedWithoutTheirPathsArgumentsOrContent()
    {
        string missing = Path.Combine(root, Private, "x.exe");
        var work = new WorkspaceRegistry([new Workspace("Work", root)]);
        var warnings = new List<string>();

        warnings.AddRange(ScriptLaunch.Load(Write(new
        {
            version = 1,
            scripts = new[] { new { slot = 1, path = Path.ChangeExtension(missing, ".ps1"), sha256 = new string('A', 64) } }
        })).Warnings);
        warnings.AddRange(TargetLaunch.Load(Write(new
        {
            version = 1, targets = new[] { new { slot = 1, path = missing } }
        }), TargetLaunch.Probe).Warnings);
        warnings.AddRange(TaskLaunch.Load(Write(new
        {
            version = 1,
            tasks = new[] { new { workspace = "Work", name = "Test", kind = "test", program = missing, args = new[] { Private } } }
        }), work, File.Exists).Warnings);
        warnings.AddRange(LocalServers.Load(Write(new
        {
            version = 1, servers = new[] { new { name = "Web", port = 8080, health = Private } }
        })).Warnings);

        Assert.Equal(4, warnings.Count);
        // A file that is not JSON may hold anything, so none of it is repeated.
        string broken = Path.Combine(root, "broken.json");
        File.WriteAllText(broken, "{\"" + Private);
        warnings.AddRange(ScriptLaunch.Load(broken).Warnings);
        warnings.AddRange(TargetLaunch.Load(broken, TargetLaunch.Probe).Warnings);
        warnings.AddRange(TaskLaunch.Load(broken, work, File.Exists).Warnings);
        warnings.AddRange(LocalServers.Load(broken).Warnings);

        Assert.Equal(8, warnings.Count);
        Assert.All(warnings, warning =>
        {
            Assert.DoesNotContain(Private, warning, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(root, warning, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void TheHostKeyCannotBeExportedAndThePairingFileHoldsOnlyPublicData()
    {
        if (!OperatingSystem.IsWindows()) return;
        // The key name comes from this folder, so it never touches the pairing of the user who runs the tests.
        var store = new PairingStore(root);
        try
        {
            using var pairing = store.Enroll(new string('A', 64));
            using var key = pairing.Certificate.GetRSAPrivateKey()!;

            Assert.ThrowsAny<CryptographicException>(() => key.ExportParameters(includePrivateParameters: true));
            Assert.ThrowsAny<CryptographicException>(() => key.ExportPkcs8PrivateKey());

            using var saved = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "pairing.json")));
            Assert.Equal(new[] { "Certificate", "ClientPin" },
                saved.RootElement.EnumerateObject().Select(property => property.Name));
            using var certificate = X509CertificateLoader.LoadCertificate(
                Convert.FromBase64String(saved.RootElement.GetProperty("Certificate").GetString()!));
            Assert.False(certificate.HasPrivateKey);
        }
        finally
        {
            store.Forget();
        }
    }

    private string Write(object value)
    {
        string file = Path.Combine(root, Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, JsonSerializer.Serialize(value));
        return file;
    }
}

using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace ShieldBreaker.Host;

internal sealed record Pairing(X509Certificate2 Certificate, string ClientPin) : IDisposable
{
    public void Dispose() => Certificate.Dispose();
    internal string HostPin => Certificate.GetCertHashString(HashAlgorithmName.SHA256);

    internal static bool ValidPin(string? value) =>
        value is { Length: 64 } && value.All(char.IsAsciiHexDigitUpper);

    internal bool Accepts(X509Certificate? peer)
    {
        if (peer is not X509Certificate2 cert || !ValidPin(ClientPin)) return false;
        var now = DateTime.UtcNow;
        return now >= cert.NotBefore.ToUniversalTime() && now <= cert.NotAfter.ToUniversalTime()
            && CryptographicOperations.FixedTimeEquals(
                cert.GetCertHash(HashAlgorithmName.SHA256), Convert.FromHexString(ClientPin));
    }
}

// Only the public certificate and the peer's pin go on disk. CNG owns the private key.
[SupportedOSPlatform("windows")]
internal sealed class PairingStore(string directory)
{
    private sealed record Entry(string Certificate, string ClientPin);
    private readonly string path = Path.Combine(directory, "pairing.json");
    private readonly string keyName = "ShieldBreaker.USB." + Convert.ToHexString(
        SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(directory))));

    internal Pairing Enroll(string? pin)
    {
        // Windows PowerShell sends a byte order mark before the pin when its console uses UTF-8.
        if (pin is ['\uFEFF', ..]) pin = pin[1..];
        if (!Pairing.ValidPin(pin)) throw new InvalidDataException("Invalid client pin.");
        if (File.Exists(path))
        {
            var current = Load();
            if (current.ClientPin == pin) return current;
            current.Dispose();
            throw new InvalidDataException("Another device is already paired.");
        }
        Directory.CreateDirectory(directory);
        var parameters = new CngKeyCreationParameters
        {
            Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider,
            ExportPolicy = CngExportPolicies.None,
            KeyUsage = CngKeyUsages.Signing,
            Parameters = { new CngProperty("Length", BitConverter.GetBytes(2048), CngPropertyOptions.None) }
        };
        using var key = CngKey.Create(CngAlgorithm.Rsa, keyName, parameters);
        try
        {
            using var rsa = new RSACng(key);
            var request = new CertificateRequest("CN=ShieldBreaker Host", rsa,
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
            var now = DateTimeOffset.UtcNow;
            using var certificate = request.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(2));
            var entry = new Entry(Convert.ToBase64String(certificate.RawData), pin!);
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            JsonSerializer.Serialize(file, entry);
            file.Flush(true);
        }
        catch
        {
            key.Delete();
            throw;
        }
        return Load();
    }

    internal Pairing Load()
    {
        var entry = JsonSerializer.Deserialize<Entry>(File.ReadAllBytes(path),
            new JsonSerializerOptions { AllowDuplicateProperties = false });
        if (entry?.Certificate is null || !Pairing.ValidPin(entry.ClientPin)) throw new InvalidDataException();
        using var certificate = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(entry.Certificate));
        using var key = CngKey.Open(keyName);
        using var rsa = new RSACng(key);
        return new Pairing(certificate.CopyWithPrivateKey(rsa), entry.ClientPin);
    }

    internal void Forget()
    {
        if (CngKey.Exists(keyName))
        {
            using var key = CngKey.Open(keyName);
            key.Delete();
        }
        File.Delete(path);
    }
}

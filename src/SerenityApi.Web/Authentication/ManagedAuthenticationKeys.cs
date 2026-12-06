using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml;
using System.Xml.Linq;

namespace SerenityApi.Authentication;

internal sealed class ManagedAuthenticationKeys : IDisposable
{
    private readonly List<X509Certificate2> certificates = [];
    private X509Certificate2[] signing = [];
    private X509Certificate2[] encryption = [];
    private X509Certificate2[] wrapping = [];
    private DirectoryInfo keyDirectory = null!;
    private string applicationName = null!;
    private bool allowCreateKeyRing;

    private ManagedAuthenticationKeys()
    {
    }

    internal static ManagedAuthenticationKeys Load(IConfigurationSection configuration)
    {
        var keys = new ManagedAuthenticationKeys();
        try
        {
            keys.signing = keys.LoadCertificates(configuration.GetSection("Signing"), X509KeyUsageFlags.DigitalSignature,
                requireLatestExpiry: true);
            keys.encryption = keys.LoadCertificates(configuration.GetSection("Encryption"), X509KeyUsageFlags.KeyEncipherment,
                requireLatestExpiry: true);
            var dataProtection = configuration.GetSection("DataProtection");
            var directory = dataProtection["Directory"];
            if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory) || !Directory.Exists(directory))
                throw InvalidSetting(dataProtection.GetSection("Directory"), "An existing absolute directory is required.");
            if (string.IsNullOrWhiteSpace(dataProtection["ApplicationName"]))
                throw InvalidSetting(dataProtection.GetSection("ApplicationName"), "An application name is required.");

            keys.keyDirectory = new DirectoryInfo(directory);
            keys.applicationName = dataProtection["ApplicationName"]!;
            var provision = dataProtection["AllowCreateKeyRing"];
            if (provision is not null && !bool.TryParse(provision, out keys.allowCreateKeyRing))
                throw InvalidSetting(dataProtection.GetSection("AllowCreateKeyRing"), "Use true or false.");
            keys.wrapping = keys.LoadCertificates(dataProtection.GetSection("Certificates"), X509KeyUsageFlags.KeyEncipherment,
                requireLatestExpiry: false);
            return keys;
        }
        catch
        {
            keys.Dispose();
            throw;
        }
    }

    internal void RegisterDataProtection(IServiceCollection services) => services.AddDataProtection()
        .SetApplicationName(applicationName)
        .PersistKeysToFileSystem(keyDirectory)
        .ProtectKeysWithCertificate(wrapping[0])
        .UnprotectKeysWithAnyCertificate(wrapping);

    internal void RegisterTokenCredentials(OpenIddictServerBuilder options)
    {
        foreach (var certificate in signing)
            options.AddSigningCertificate(certificate);
        foreach (var certificate in encryption)
            options.AddEncryptionCertificate(certificate);
    }

    internal bool ActiveCertificatesAreValid()
    {
        var now = DateTime.UtcNow;
        return IsValid(signing[0], now) && IsValid(encryption[0], now) && IsValid(wrapping[0], now);
    }

    internal void ValidateKeyRing(IServiceProvider services)
    {
        if (!ActiveCertificatesAreValid())
            throw new InvalidOperationException("An active authentication certificate is outside its validity period.");

        try
        {
            if (!Directory.Exists(keyDirectory.FullName))
                throw new InvalidOperationException("The configured Data Protection directory is unavailable.");

            var repository = services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository
                ?? throw new InvalidOperationException("The persistent Data Protection repository is unavailable.");
            XNamespace dataProtection = "http://schemas.asp.net/2015/03/dataProtection";
            var decryptor = typeof(EncryptedXmlDecryptor).FullName + ",";
            foreach (var storedKey in repository.GetAllElements().Where(element => element.Name == "key"))
            {
                var descriptor = storedKey.Element("descriptor");
                var wrapped = descriptor?.Descendants(dataProtection + "encryptedSecret").SingleOrDefault();
                if (((string?)wrapped?.Attribute("decryptorType"))?.StartsWith(decryptor, StringComparison.Ordinal) != true ||
                    descriptor!.Descendants().Any(element => (bool?)element.Attribute(dataProtection + "requiresEncryption") == true))
                    throw new InvalidOperationException("The persisted Data Protection key is not certificate-wrapped.");
            }

            var manager = services.GetRequiredService<IKeyManager>();
            var keys = manager.GetAllKeys();
            if (keys.Count == 0 && !allowCreateKeyRing)
                throw new InvalidOperationException("No persisted Data Protection keys were found.");
            foreach (var key in keys.Where(key => !key.IsRevoked))
            {
                if (key.CreateEncryptor() is null)
                    throw new InvalidOperationException("An existing Data Protection key is unusable.");
            }

            // Warm the default key. The first deployment can provision a ring; normal rotation
            // after that remains under ASP.NET Core Data Protection's key manager.
            var protector = services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Sapi.KeyRingCheck");
            var protectedValue = protector.Protect("key-ring-check");
            if (protector.Unprotect(protectedValue) != "key-ring-check" || manager.GetAllKeys().Count == 0)
                throw new InvalidOperationException("The Data Protection key ring verification failed.");
            allowCreateKeyRing = false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or CryptographicException or InvalidOperationException or XmlException)
        {
            throw new InvalidOperationException("The persistent Data Protection key ring is missing, inaccessible or unreadable.");
        }
    }

    private X509Certificate2[] LoadCertificates(IConfigurationSection configuration, X509KeyUsageFlags requiredUsage,
        bool requireLatestExpiry)
    {
        var entries = configuration.GetChildren().ToArray();
        if (entries.Length == 0 || entries.Where((entry, index) =>
            entry.Key != index.ToString(CultureInfo.InvariantCulture)).Any())
            throw InvalidSetting(configuration, "Configure a certificate list starting at index zero with no gaps.");

        var result = new X509Certificate2[entries.Length];
        var now = DateTime.UtcNow;
        for (var index = 0; index < entries.Length; index++)
        {
            var path = entries[index]["Path"];
            var password = entries[index]["Password"];
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || string.IsNullOrEmpty(password))
                throw InvalidSetting(configuration, "Each certificate requires an absolute PFX path and a password.");

            X509Certificate2 certificate;
            try
            {
                certificate = X509CertificateLoader.LoadPkcs12FromFile(path, password, X509KeyStorageFlags.EphemeralKeySet);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                or CryptographicException or ArgumentException)
            {
                throw InvalidSetting(configuration, "A configured PFX could not be loaded.");
            }
            certificates.Add(certificate);
            using var privateKey = certificate.GetRSAPrivateKey();
            var keyUsage = certificate.Extensions.OfType<X509KeyUsageExtension>().SingleOrDefault()?.KeyUsages;
            if (privateKey is null || privateKey.KeySize < 2048 || keyUsage is null ||
                !keyUsage.Value.HasFlag(requiredUsage))
                throw InvalidSetting(configuration, "Each certificate requires a private RSA key of at least 2048 bits and the configured key usage.");
            if (certificate.NotBefore.ToUniversalTime() > now || index == 0 && !IsValid(certificate, now))
                throw InvalidSetting(configuration, "The active certificate must be valid and overlap certificates must have reached their start dates.");

            var publicKey = certificate.PublicKey.ExportSubjectPublicKeyInfo();
            if (certificates.Take(certificates.Count - 1).Any(other => publicKey.AsSpan()
                .SequenceEqual(other.PublicKey.ExportSubjectPublicKeyInfo())))
                throw InvalidSetting(configuration, "Use distinct key pairs for each credential.");
            if (requireLatestExpiry && index > 0 && certificate.NotAfter >= result[0].NotAfter)
                throw InvalidSetting(configuration, "The active certificate at index zero must have the latest expiration.");

            result[index] = certificate;
        }
        return result;
    }

    private static bool IsValid(X509Certificate2 certificate, DateTime now) =>
        certificate.NotBefore.ToUniversalTime() <= now && now < certificate.NotAfter.ToUniversalTime();

    private static InvalidOperationException InvalidSetting(IConfigurationSection section, string message) =>
        new($"Invalid configuration for {section.Path}. {message}");

    public void Dispose()
    {
        foreach (var certificate in certificates)
            certificate.Dispose();
    }
}

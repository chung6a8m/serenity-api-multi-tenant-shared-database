using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using SerenityApi.Authentication;
using System.Text.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Xunit;

namespace SerenityApi.IntegrationTests;

public sealed class ManagedAuthenticationKeysTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("sapi-auth-keys-").FullName;
    private const string Purpose = "Sapi.Synthetic.Cookie";

    [Fact]
    public void MissingKeyConfigurationFailsBeforeServicesAreUsed()
    {
        var section = new ConfigurationBuilder().Build().GetSection("Authentication:Keys");
        var exception = Assert.Throws<InvalidOperationException>(() => ManagedAuthenticationKeys.Load(section));
        Assert.Contains("Authentication:Keys", exception.Message);
    }

    [Fact]
    public void OnlyTheConfiguredActiveAndOverlapCredentialsAreRegistered()
    {
        using var activeSigning = Certificate(X509KeyUsageFlags.DigitalSignature, 120);
        using var previousSigning = Certificate(X509KeyUsageFlags.DigitalSignature, 60);
        using var activeEncryption = Certificate(X509KeyUsageFlags.KeyEncipherment, 120);
        using var previousEncryption = Certificate(X509KeyUsageFlags.KeyEncipherment, 60);
        using var wrapping = Certificate(X509KeyUsageFlags.KeyEncipherment, 120);
        var settings = Settings(activeSigning, activeEncryption, wrapping);
        AddCertificate(settings, "Signing:1", previousSigning);
        AddCertificate(settings, "Encryption:1", previousEncryption);

        using var overlap = Load(settings);
        using var overlapServices = BuildServices(overlap);
        var server = overlapServices.GetRequiredService<IOptions<OpenIddictServerOptions>>().Value;
        Assert.Equal([activeSigning.Thumbprint, previousSigning.Thumbprint],
            server.SigningCredentials.Select(item => ((Microsoft.IdentityModel.Tokens.X509SecurityKey)item.Key).Certificate.Thumbprint));
        Assert.Equal([activeEncryption.Thumbprint, previousEncryption.Thumbprint],
            server.EncryptionCredentials.Select(item => ((Microsoft.IdentityModel.Tokens.X509SecurityKey)item.Key).Certificate.Thumbprint));

        settings.Remove("Authentication:Keys:Signing:1:Path");
        settings.Remove("Authentication:Keys:Signing:1:Password");
        settings.Remove("Authentication:Keys:Encryption:1:Path");
        settings.Remove("Authentication:Keys:Encryption:1:Password");
        using var retired = Load(settings);
        using var retiredServices = BuildServices(retired);
        server = retiredServices.GetRequiredService<IOptions<OpenIddictServerOptions>>().Value;
        Assert.Single(server.SigningCredentials);
        Assert.Single(server.EncryptionCredentials);
    }

    [Fact]
    public void InvalidOverlapOrderingCannotSelectTheWrongActiveKey()
    {
        using var activeSigning = Certificate(X509KeyUsageFlags.DigitalSignature, 60);
        using var previousSigning = Certificate(X509KeyUsageFlags.DigitalSignature, 120);
        using var encryption = Certificate(X509KeyUsageFlags.KeyEncipherment, 120);
        using var wrapping = Certificate(X509KeyUsageFlags.KeyEncipherment, 120);
        var settings = Settings(activeSigning, encryption, wrapping);
        AddCertificate(settings, "Signing:1", previousSigning);

        var exception = Assert.Throws<InvalidOperationException>(() => Load(settings));
        Assert.Contains("Authentication:Keys:Signing", exception.Message);
    }

    [Fact]
    public void MissingPersistentRingFailsUntilExplicitBootstrap()
    {
        using var signing = Certificate(X509KeyUsageFlags.DigitalSignature, 120);
        using var encryption = Certificate(X509KeyUsageFlags.KeyEncipherment, 120);
        using var wrapping = Certificate(X509KeyUsageFlags.KeyEncipherment, 120);
        using var keys = Load(Settings(signing, encryption, wrapping));
        using var services = BuildServices(keys);

        Assert.Throws<InvalidOperationException>(() => keys.ValidateKeyRing(services));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(root, "ring")));
    }

    [Fact]
    public void ExistingPlaintextRingIsRejectedByManagedHost()
    {
        using var signing = Certificate(X509KeyUsageFlags.DigitalSignature, 120);
        using var encryption = Certificate(X509KeyUsageFlags.KeyEncipherment, 120);
        using var wrapping = Certificate(X509KeyUsageFlags.KeyEncipherment, 120);
        var settings = Settings(signing, encryption, wrapping);
        var ring = new DirectoryInfo(Path.Combine(root, "ring"));
        var unwrapped = DataProtectionProvider.Create(ring);
        unwrapped.CreateProtector(Purpose).Protect("synthetic payload");
        var file = Assert.Single(ring.GetFiles("key-*.xml"));
        Assert.DoesNotContain(XDocument.Load(file.FullName).Descendants(),
            element => element.Name.LocalName == "encryptedSecret");
        using var keys = Load(settings);
        using var services = BuildServices(keys);

        Assert.Throws<InvalidOperationException>(() => keys.ValidateKeyRing(services));
    }

    [Fact]
    public void LiveInstanceDoesNotReprovisionAProvisionedRingAfterLoss()
    {
        using var signing = Certificate(X509KeyUsageFlags.DigitalSignature, 120);
        using var encryption = Certificate(X509KeyUsageFlags.KeyEncipherment, 120);
        using var wrapping = Certificate(X509KeyUsageFlags.KeyEncipherment, 120);
        var settings = Settings(signing, encryption, wrapping);
        settings["Authentication:Keys:DataProtection:AllowCreateKeyRing"] = "true";
        using var keys = Load(settings);
        using var services = BuildServices(keys);
        keys.ValidateKeyRing(services);
        var manager = services.GetRequiredService<IKeyManager>();
        manager.RevokeKey(Assert.Single(manager.GetAllKeys()).KeyId);
        File.Delete(Assert.Single(Directory.EnumerateFiles(Path.Combine(root, "ring"), "key-*.xml")));

        Assert.Throws<InvalidOperationException>(() => keys.ValidateKeyRing(services));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(root, "ring"), "key-*.xml"));
    }

    [Fact]
    public void RestartReadsEncryptedRingUsingRetainedWrappingCertificate()
    {
        using var signing = Certificate(X509KeyUsageFlags.DigitalSignature, 120);
        using var encryption = Certificate(X509KeyUsageFlags.KeyEncipherment, 120);
        using var oldWrapping = Certificate(X509KeyUsageFlags.KeyEncipherment, 60);
        using var newWrapping = Certificate(X509KeyUsageFlags.KeyEncipherment, 120);
        var settings = Settings(signing, encryption, oldWrapping);
        settings["Authentication:Keys:DataProtection:AllowCreateKeyRing"] = "true";

        string protectedCookie;
        using (var originalKeys = Load(settings))
        using (var originalServices = BuildServices(originalKeys))
        {
            originalKeys.ValidateKeyRing(originalServices);
            protectedCookie = originalServices.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector(Purpose).Protect("synthetic payload");
        }

        var storedKey = Assert.Single(Directory.EnumerateFiles(Path.Combine(root, "ring"), "key-*.xml"));
        Assert.Contains(XDocument.Load(storedKey).Descendants(),
            element => element.Name.LocalName == "encryptedSecret");

        settings.Remove("Authentication:Keys:DataProtection:AllowCreateKeyRing");
        AddCertificate(settings, "DataProtection:Certificates:0", newWrapping);
        AddCertificate(settings, "DataProtection:Certificates:1", oldWrapping);
        using (var overlap = Load(settings))
        using (var overlapServices = BuildServices(overlap))
        {
            overlap.ValidateKeyRing(overlapServices);
            Assert.Equal("synthetic payload", overlapServices.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector(Purpose).Unprotect(protectedCookie));
        }

        settings.Remove("Authentication:Keys:DataProtection:Certificates:1:Path");
        settings.Remove("Authentication:Keys:DataProtection:Certificates:1:Password");
        using var incomplete = Load(settings);
        using var incompleteServices = BuildServices(incomplete);
        Assert.Throws<InvalidOperationException>(() => incomplete.ValidateKeyRing(incompleteServices));
    }

    [Fact]
    public async Task ManagedProfileRejectsOtherClientsAtBothProtocolEndpoints()
    {
        using var signing = Certificate(X509KeyUsageFlags.DigitalSignature, 120);
        using var encryption = Certificate(X509KeyUsageFlags.KeyEncipherment, 120);
        using var wrapping = Certificate(X509KeyUsageFlags.KeyEncipherment, 120);
        using var keys = Load(Settings(signing, encryption, wrapping));
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddProofAuthentication(keys, enableProofClient: false);
        await using var app = builder.Build();
        app.UseAuthentication();
        await app.StartAsync(cancellationToken);
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://localhost");

        using var authorize = await client.GetAsync(
            $"/connect/authorize?client_id={ProofAuthentication.WebProbeClientId}&response_type=code", cancellationToken);
        Assert.Null(authorize.Headers.Location);
        Assert.Contains("unauthorized_client", await authorize.Content.ReadAsStringAsync(cancellationToken));

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = ProofAuthentication.WebProbeClientId,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = "synthetic"
        });
        using var token = await client.PostAsync("/connect/token", form, cancellationToken);
        using var error = JsonDocument.Parse(await token.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal("invalid_client", error.RootElement.GetProperty("error").GetString());
    }

    private Dictionary<string, string?> Settings(X509Certificate2 signing, X509Certificate2 encryption,
        X509Certificate2 wrapping)
    {
        var directory = Directory.CreateDirectory(Path.Combine(root, "ring")).FullName;
        var settings = new Dictionary<string, string?>
        {
            ["Authentication:Keys:DataProtection:Directory"] = directory,
            ["Authentication:Keys:DataProtection:ApplicationName"] = "sapi-key-test"
        };
        AddCertificate(settings, "Signing:0", signing);
        AddCertificate(settings, "Encryption:0", encryption);
        AddCertificate(settings, "DataProtection:Certificates:0", wrapping);
        return settings;
    }

    private void AddCertificate(Dictionary<string, string?> settings, string name, X509Certificate2 certificate)
    {
        var path = Path.Combine(root, certificate.Thumbprint + ".pfx");
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, password));
        settings[$"Authentication:Keys:{name}:Path"] = path;
        settings[$"Authentication:Keys:{name}:Password"] = password;
    }

    private static X509Certificate2 Certificate(X509KeyUsageFlags usage, int remainingDays)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=SAPI synthetic", rsa, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, critical: true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(remainingDays));
    }

    private static ManagedAuthenticationKeys Load(Dictionary<string, string?> settings) =>
        ManagedAuthenticationKeys.Load(new ConfigurationBuilder().AddInMemoryCollection(settings).Build()
            .GetSection("Authentication:Keys"));

    private static ServiceProvider BuildServices(ManagedAuthenticationKeys keys)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddProofAuthentication(keys, enableProofClient: false);
        return services.BuildServiceProvider();
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}

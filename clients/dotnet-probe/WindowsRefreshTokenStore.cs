using System.Security.Cryptography;
using System.Text;
using SerenityApi.Sdk;

namespace SerenityApi.DotnetProbe;

internal sealed class WindowsRefreshTokenStore : IDisposable
{
    private readonly string directory;
    private readonly ClientProfile profile;
    private readonly string subjectPath;
    private readonly FileStream lease;
    internal string? SelectedSubject { get; private set; }

    private WindowsRefreshTokenStore(string directory, ClientProfile profile)
    {
        this.directory = directory;
        this.profile = profile;
        Directory.CreateDirectory(directory);
        var name = Convert.ToHexString(Hash("SerenityApi selected subject\n" + profile.SessionPartition("vault")));
        subjectPath = Path.Combine(directory, name + ".subject");
        // Keep the file entry so every process opens the same cross-process lease.
        lease = new FileStream(Path.Combine(directory, name + ".lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
    }

    internal static WindowsRefreshTokenStore Open(string directory, ClientProfile profile)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The persistent refresh vault requires Windows DPAPI.");
        return new(directory, profile);
    }

    internal string? Read()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException();
        byte[] protectedData;
        byte[] entropy;
        try
        {
            var subject = File.ReadAllText(subjectPath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(subject))
                throw new CryptographicException("The selected session subject is invalid.");
            SelectedSubject = subject;
            var storage = Storage(subject);
            entropy = storage.Entropy;
            var tokenPath = storage.Path;
            protectedData = File.ReadAllBytes(tokenPath);
        }
        catch (FileNotFoundException)
        {
            return null;
        }

        var plaintext = ProtectedData.Unprotect(protectedData, entropy, DataProtectionScope.CurrentUser);
        try
        {
            return Encoding.UTF8.GetString(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    internal void Save(string refreshToken, string? subject = null)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException();
        SelectedSubject = subject ?? SelectedSubject ?? throw new InvalidOperationException("A verified subject is required.");
        var (tokenPath, entropy) = Storage(SelectedSubject);
        var plaintext = Encoding.UTF8.GetBytes(refreshToken);
        var temporaryPath = tokenPath + ".replacement";
        try
        {
            var ciphertext = ProtectedData.Protect(plaintext, entropy, DataProtectionScope.CurrentUser);
            using (var file = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                file.Write(ciphertext);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporaryPath, tokenPath, overwrite: true);
            File.WriteAllText(subjectPath + ".replacement", SelectedSubject, Encoding.UTF8);
            File.Move(subjectPath + ".replacement", subjectPath, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            File.Delete(temporaryPath);
            File.Delete(subjectPath + ".replacement");
        }
    }

    internal void Clear()
    {
        File.Delete(subjectPath);
        File.Delete(subjectPath + ".replacement");
        if (SelectedSubject is { } subject)
        {
            var (tokenPath, _) = Storage(subject);
            File.Delete(tokenPath);
            File.Delete(tokenPath + ".replacement");
        }
    }

    private (string Path, byte[] Entropy) Storage(string subject)
    {
        var entropy = Hash("SerenityApi refresh token\n" + profile.SessionPartition(subject));
        return (Path.Combine(directory, Convert.ToHexString(entropy) + ".dpapi"), entropy);
    }

    private static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    public void Dispose() => lease.Dispose();
}

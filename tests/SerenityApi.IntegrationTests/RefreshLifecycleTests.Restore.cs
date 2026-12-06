using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class RefreshLifecycleTests
{
    [Fact(Explicit = true)]
    public async Task RestoredSnapshotRequiresOfflineInvalidationBeforeReopeningTraffic()
    {
        fixture.Clock.Reset();
        var user = await CreateUser(fixture, "restore-synthetic", allowRead: true);
        var proofId = Guid.NewGuid().ToString("N");
        var target = "SapiRestore_" + proofId;
        using var rsa = RSA.Create(2048);
        var certificateRequest = new CertificateRequest("CN=synthetic cookie key wrapping", rsa,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var now = DateTimeOffset.UtcNow;
        using var certificate = certificateRequest.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
        var connectionBuilder = new SqlConnectionStringBuilder(fixture.ConnectionString) { InitialCatalog = "master" };
        await using var master = new SqlConnection(connectionBuilder.ConnectionString);
        await master.OpenAsync(Cancellation);
        connectionBuilder.InitialCatalog = target;
        var targetConnection = connectionBuilder.ConnectionString;
        var dataPath = await Scalar<string>(master, "SELECT CONVERT(nvarchar(4000), SERVERPROPERTY('InstanceDefaultDataPath'))");
        Assert.True(Directory.Exists(dataPath), "Run this explicit rehearsal on the same host as the synthetic SQL Server.");
        var backupPath = Path.Join(dataPath, $"{target}.bak");
        Assert.False(File.Exists(backupPath));
        Assert.Equal(0, await Scalar<int>(master, $"SELECT COUNT(*) FROM sys.databases WHERE name = N'{target}'"));
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), target));
        var originalRing = directory.CreateSubdirectory("source-ring");
        var restoredRing = directory.CreateSubdirectory("restored-ring");

        try
        {
            await using var source = CreateRecoveryHost(fixture.ConnectionString, originalRing, certificate);
            using var browser = CreateBrowser(source);
            using var api = CreateBrowser(source);
            var request = NewBrowserRequest();
            using var login = await SubmitBrowserLogin(browser, user, request);
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
            var cookie = login.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0])
                .FirstOrDefault(value => value.StartsWith(".AspNetAuth=", StringComparison.Ordinal));
            Assert.True(cookie is not null, "Expected an authentication cookie.");
            var code = await ConsentForExistingLogin(browser, request);
            using var exchange = await ExchangeCode(api, code, request.Verifier, ClientId, Callback);
            var credentials = await ReadTokenPair(exchange);
            var familyId = Assert.Single(await ReadSessions(api, credentials.AccessToken)).Id;
            var pendingRequest = NewBrowserRequest();
            var pendingCode = await ConsentForExistingLogin(browser, pendingRequest);
            var revision = await ReadAccountRevision(user);

            await using (var registration = new SqlConnection(fixture.ConnectionString))
            {
                await registration.OpenAsync(Cancellation);
                await Execute(registration, """
                    INSERT auth.ManagedClients (ClientId, ApplicationId, Fingerprint, Generation, Enabled)
                    VALUES ('restore-tombstone', NULL, REPLICATE('A', 64), 7, 0);
                    """);
            }

            var files = await ReadDatabaseFiles(master, fixture.DatabaseName);
            await Execute(master, $"BACKUP DATABASE [{fixture.DatabaseName}] TO DISK = {SqlLiteral(backupPath)} WITH COPY_ONLY, CHECKSUM");
            await Execute(master, $"RESTORE VERIFYONLY FROM DISK = {SqlLiteral(backupPath)} WITH CHECKSUM");
            foreach (var key in originalRing.GetFiles("key-*.xml"))
                key.CopyTo(Path.Join(restoredRing.FullName, key.Name));
            Assert.NotEmpty(restoredRing.GetFiles("key-*.xml"));

            using var revoke = await SendSessionRequest(api, HttpMethod.Post, "/revoke-all", credentials.AccessToken,
                JsonContent.Create(new { }));
            Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
            Assert.Equal(revision + 1, await ReadAccountRevision(user));
            await AssertRevoked(api, credentials);
            await AssertCookieRevoked(browser);

            var moves = string.Join(", ", files.Select((file, index) =>
                $"MOVE {SqlLiteral(file.Name)} TO {SqlLiteral(Path.Join(dataPath, $"{target}_{index}.{file.Extension}"))}"));
            await Execute(master, $"RESTORE DATABASE [{target}] FROM DISK = {SqlLiteral(backupPath)} WITH CHECKSUM, {moves}");
            await Execute(master, $"DBCC CHECKDB (N'{target}') WITH NO_INFOMSGS, ALL_ERRORMSGS");

            // TestServer has no listening socket. The restored snapshot must remain private.
            await using (var isolated = CreateRecoveryHost(targetConnection, restoredRing, certificate))
            {
                using var isolatedBrowser = KeepCookie(isolated, cookie!);
                using var passwordPage = await isolatedBrowser.GetAsync(PasswordPath, Cancellation);
                Assert.Equal(HttpStatusCode.OK, passwordPage.StatusCode);
                await AssertApiStatus(isolatedBrowser, credentials.AccessToken, HttpStatusCode.OK);
            }

            await using var restored = new SqlConnection(targetConnection);
            await restored.OpenAsync(Cancellation);
            var userLookup = $"SELECT SecurityRevision FROM dbo.Users WHERE UserId = {user.Id}";
            var familyLookup = $"FROM auth.TokenFamilies WHERE Id = '{familyId:D}'";
            Assert.Equal(revision, await Scalar<long>(restored, userLookup));
            Assert.Equal(1, await Scalar<int>(restored, $"SELECT COUNT(*) {familyLookup} AND RevokedAt IS NULL"));
            var gatePath = Path.Combine(AppContext.BaseDirectory, "Invalidate-RestoredSessions.sql");
            Assert.True(File.Exists(gatePath), "Expected the deployable offline restore gate at test output.");
            var gate = (await File.ReadAllTextAsync(gatePath, Cancellation))
                .Replace("$(ExpectedDatabase)", target, StringComparison.Ordinal);
            var incorrectTarget = gate.Replace(target, target + "_wrong", StringComparison.Ordinal);
            var wrongDatabase = await Assert.ThrowsAsync<SqlException>(() => Execute(restored, incorrectTarget));
            Assert.Equal(51040, wrongDatabase.Number);
            var online = await Assert.ThrowsAsync<SqlException>(() => Execute(restored, gate));
            Assert.Equal(51041, online.Number);
            Assert.Equal(revision, await Scalar<long>(restored, userLookup));

            await restored.CloseAsync();
            await Execute(master, $"ALTER DATABASE [{target}] SET RESTRICTED_USER WITH ROLLBACK IMMEDIATE");
            await restored.OpenAsync(Cancellation);
            await Execute(restored, gate);
            Assert.Equal(revision + 1, await Scalar<long>(restored, userLookup));
            Assert.Equal(8L, await Scalar<long>(restored, """
                SELECT Generation FROM auth.ManagedClients
                    WHERE ClientId = 'restore-tombstone' AND Enabled = 0 AND ApplicationId IS NULL;
                """));
            Assert.Equal(1, await Scalar<int>(restored,
                $"SELECT COUNT(*) {familyLookup} AND RevokedAt IS NOT NULL AND CleanupCompletedAt IS NULL"));
            Assert.Equal(0, await Scalar<int>(restored, "SELECT COUNT(*) FROM auth.BrowserLoginSessions WHERE RevokedAt IS NULL"));
            await Execute(master, $"ALTER DATABASE [{target}] SET MULTI_USER");

            await using var warmed = CreateRecoveryHost(targetConnection, restoredRing, certificate);
            using var warmedApi = CreateBrowser(warmed);
            using var staleBrowser = KeepCookie(warmed, cookie!);
            await AssertRevoked(warmedApi, credentials);
            await AssertCookieRevoked(staleBrowser);
            using var staleCode = await ExchangeCode(warmedApi, pendingCode, pendingRequest.Verifier, ClientId, Callback);
            await AssertGrantError(staleCode);
            using var freshBrowser = CreateBrowser(warmed);
            var fresh = await SignInBrowser(freshBrowser, warmedApi, user);
            using var warehouse = await List(warmedApi, fresh.AccessToken);
            Assert.Equal(HttpStatusCode.OK, warehouse.StatusCode);
            using var warehouseData = await ReadJson(warehouse);
            Assert.Contains(warehouseData.RootElement.GetProperty("Entities").EnumerateArray(),
                row => row.GetProperty("Code").GetString() == "SAPI-DEMO");

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(75));
            using var poll = new PeriodicTimer(TimeSpan.FromSeconds(1));
            var attempts = 0;
            do
            {
                attempts = await Scalar<int>(restored,
                    $"SELECT COALESCE(MAX(CleanupAttempts), 0) {familyLookup} AND CleanupCompletedAt IS NOT NULL");
            } while (attempts == 0 && await poll.WaitForNextTickAsync(deadline.Token));
            Assert.True(attempts > 0);
            Assert.Equal(1, await Scalar<int>(restored,
                $"SELECT COUNT(*) FROM dbo.AccountTokenRevocations WHERE UserId = {user.Id} AND SecurityRevision = {revision + 1} AND CompletedAt IS NOT NULL"));
            Assert.Equal("revoked", await Scalar<string>(restored, $"""
                SELECT a.Status FROM auth.OpenIddictAuthorizations a
                INNER JOIN auth.TokenFamilies f ON a.Id = f.AuthorizationId
                WHERE f.Id = '{familyId:D}'
                """));
            Assert.Equal(0, await Scalar<int>(restored, $"""
                SELECT COUNT(*) FROM auth.OpenIddictTokens t
                INNER JOIN auth.TokenFamilies f ON t.AuthorizationId = f.AuthorizationId
                WHERE f.Id = '{familyId:D}' AND t.Status = 'valid'
                """));
            await AssertApiStatus(warmedApi, fresh.AccessToken, HttpStatusCode.OK);
        }
        finally
        {
            using var targetPool = new SqlConnection(targetConnection);
            SqlConnection.ClearPool(targetPool);
            using var drop = master.CreateCommand();
            drop.CommandText = $"IF DB_ID(N'{target}') IS NOT NULL BEGIN ALTER DATABASE [{target}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{target}]; END";
            await drop.ExecuteNonQueryAsync(CancellationToken.None);
            File.Delete(backupPath);
            foreach (var keyFile in originalRing.GetFiles().Concat(restoredRing.GetFiles()))
                keyFile.Delete();
            originalRing.Delete();
            restoredRing.Delete();
            directory.Delete();
        }
    }

    private WebApplicationFactory<Program> CreateRecoveryHost(string connectionString, DirectoryInfo keyRing,
        X509Certificate2 certificate) => fixture.Host.WithWebHostBuilder(builder =>
    {
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default:ConnectionString"] = connectionString
        }));
        builder.ConfigureTestServices(services => services.AddDataProtection()
            .SetApplicationName("SapiSyntheticRestore")
            .PersistKeysToFileSystem(keyRing)
            .ProtectKeysWithCertificate(certificate));
    });

    private static HttpClient KeepCookie(WebApplicationFactory<Program> host, string cookie)
    {
        var client = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false
        });
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        return client;
    }

    private static async Task<(string Name, string Extension)[]> ReadDatabaseFiles(SqlConnection master, string name)
    {
        using var command = master.CreateCommand();
        command.CommandText = "SELECT name, type FROM sys.master_files WHERE database_id = DB_ID(@database)";
        command.Parameters.AddWithValue("@database", name);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        var files = new List<(string, string)>();
        while (await reader.ReadAsync(Cancellation))
        {
            var type = reader.GetByte(1);
            Assert.True(type is 0 or 1, "Expected only SQL data and log files.");
            files.Add((reader.GetString(0), type == 0 ? "mdf" : "ldf"));
        }
        Assert.Equal(2, files.Count);
        return files.ToArray();
    }

    private static async Task Execute(SqlConnection connection, string query)
    {
        using var command = connection.CreateCommand();
        command.CommandText = query;
        command.CommandTimeout = 60;
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    private static async Task<T> Scalar<T>(SqlConnection connection, string query)
    {
        using var command = connection.CreateCommand();
        command.CommandText = query;
        return Assert.IsType<T>(await command.ExecuteScalarAsync(Cancellation));
    }

    private static string SqlLiteral(string value) => "N'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
}

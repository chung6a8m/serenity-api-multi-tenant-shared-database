using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Serenity.Abstractions;
using SerenityApi.AppServices;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AdministrationPermissionAuditTests(PermissionAuditFixture fixture, ITestOutputHelper output)
    : IClassFixture<PermissionAuditFixture>
{
    private const string WarehouseRead = "Warehouse:Read";
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DirectPermissionAuditRecordsEveryTransitionAndOmitsNoOps()
    {
        var owner = await fixture.CreateOwnerAsync(isRole: false);
        using var client = await SignIn();
        var version = await ReadState(owner);
        var previous = "Inherit";
        var auditCount = 0;

        foreach (var (value, state) in new (bool?, string)[]
        {
            (true, "Grant"), (false, "Deny"), (true, "Grant"), (null, "Inherit"),
            (false, "Deny"), (null, "Inherit")
        })
        {
            var entries = value.HasValue ? new[] { new { PermissionKey = WarehouseRead, Granted = value.Value } } : [];
            var correlation = $"permission-delta-{++auditCount}";
            var updated = await Update(client, owner, version.Version, entries, correlation);
            Assert.NotEqual(version.Version, updated);
            var changed = await ReadState(owner);
            Assert.Equal(updated, changed.Version);
            Assert.True(changed.Generation > version.Generation);
            StoredPermission[] expected = value.HasValue ? [new(WarehouseRead, value.Value)] : [];
            Assert.Equal(expected, changed.Entries);
            var audits = await ReadAudits(owner);
            Assert.Equal(auditCount, audits.Count);
            var audit = audits[^1];
            Assert.Equal(correlation, audit.CorrelationId);
            Assert.Equal("Permissions", audit.ChangedFields);
            Assert.Equal(new Delta(WarehouseRead, previous, state), Assert.Single(audit.Delta));
            output.WriteLine(JsonSerializer.Serialize(audit));

            Assert.Equal(updated, await Update(client, owner, updated, entries, correlation + "-noop"));
            Assert.Equal(auditCount, (await ReadAudits(owner)).Count);
            version = await ReadState(owner);
            Assert.Equal(changed.Version, version.Version);
            Assert.Equal(changed.Generation, version.Generation);
            Assert.Equal(changed.Entries, version.Entries);
            previous = state;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MaximumReplacementRecordsAllAddedAndRetiredUnicodeKeys(bool isRole)
    {
        var owner = await fixture.CreateOwnerAsync(isRole);
        var retired = Enumerable.Range(0, 1000).Select(index => PermissionAuditFixture.Key("Retired", index)).ToArray();
        var added = PermissionAuditFixture.Keys;
        await using var connection = await OpenSql();
        using (var seed = connection.CreateCommand())
        {
            seed.CommandText = owner.IsRole ? """
                INSERT dbo.RolePermissions (RoleId, PermissionKey) SELECT @id, [value] FROM OPENJSON(@retired);
                """ : """
                INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) SELECT @id, [value], 1 FROM OPENJSON(@retired);
                """;
            seed.Parameters.AddWithValue("@id", owner.Id);
            seed.Parameters.AddWithValue("@retired", JsonSerializer.Serialize(retired));
            await seed.ExecuteNonQueryAsync(Cancellation);
        }

        using var client = await SignIn();
        var before = await ReadState(owner);
        var body = isRole ? (object)added : added.Select(PermissionKey => new { PermissionKey, Granted = false }).ToArray();
        var after = await Update(client, owner, before.Version, body, "permission-delta-maximum");
        Assert.NotEqual(before.Version, after);
        var actual = await ReadState(owner);
        Assert.True(actual.Generation > before.Generation);
        Assert.Equal(added.Select(key => new StoredPermission(key, isRole)), actual.Entries);
        var audit = Assert.Single(await ReadAudits(owner));
        Assert.Equal(isRole ? "PermissionKeys" : "Permissions", audit.ChangedFields);
        Assert.Equal("permission-delta-maximum", audit.CorrelationId);
        Assert.Equal(2000, audit.Delta.Length);
        Assert.Equal(added.Select(key => new Delta(key, isRole ? "Absent" : "Inherit", isRole ? "Grant" : "Deny"))
            .Concat(retired.Select(key => new Delta(key, "Grant", isRole ? "Absent" : "Inherit")))
            .OrderBy(change => change.PermissionKey, StringComparer.Ordinal), audit.Delta);
        Assert.InRange(audit.Bytes, 1, 2700000);
        Assert.Equal(after, await Update(client, owner, after, body, "permission-delta-maximum-noop"));
        Assert.Single(await ReadAudits(owner));
        var noOp = await ReadState(owner);
        Assert.Equal(actual.Version, noOp.Version);
        Assert.Equal(actual.Generation, noOp.Generation);
        Assert.Equal(actual.Entries, noOp.Entries);
        output.WriteLine(JsonSerializer.Serialize(new
        {
            owner.IsRole, Before = before.Generation, After = actual.Generation,
            Entries = audit.Delta.Length, audit.Bytes, DeltaSha256 = Convert.ToHexString(
                SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(audit.Delta)))
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AuditWriteFailureRollsBackPermissionVersionAndGeneration(bool isRole)
    {
        var owner = await fixture.CreateOwnerAsync(isRole);
        using var client = await SignIn();
        var starting = await ReadState(owner);
        var body = isRole ? (object)new[] { WarehouseRead } : new[] { new { PermissionKey = WarehouseRead, Granted = true } };
        var initialVersion = await Update(client, owner, starting.Version, body, "permission-delta-initial");
        var initial = await ReadState(owner);
        Assert.Equal(new StoredPermission(WarehouseRead, Granted: true), Assert.Single(initial.Entries));
        var initialAudit = Assert.Single(await ReadAudits(owner));
        await using var connection = await OpenSql();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TRIGGER dbo.FixturePermissionAuditFailure ON dbo.AdministrationAudit AFTER INSERT AS
              IF EXISTS (SELECT 1 FROM inserted WHERE PermissionDelta IS NOT NULL)
                 THROW 51031, 'Synthetic permission audit failure', 1;
            """;
        await command.ExecuteNonQueryAsync(Cancellation);
        var empty = isRole ? (object)Array.Empty<string>() : Array.Empty<object>();
        string? code;
        try
        {
            using var response = await SendUpdate(client, owner, initialVersion, empty, "permission-delta-failure");
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            using var error = await ReadJson(response);
            code = error.RootElement.GetProperty("Error").GetProperty("Code").GetString();
            Assert.Equal("InternalError", code);
            var rolledBack = await ReadState(owner);
            Assert.Equal(initial.Version, rolledBack.Version);
            Assert.Equal(initial.Generation, rolledBack.Generation);
            Assert.Equal(initial.Entries, rolledBack.Entries);
            Assert.Equal(initialAudit.CorrelationId, Assert.Single(await ReadAudits(owner)).CorrelationId);
            output.WriteLine(JsonSerializer.Serialize(new
            {
                owner.IsRole, Status = (int)response.StatusCode, Code = code,
                Before = initial, After = rolledBack, AuditRows = 1
            }));
        }
        finally
        {
            command.CommandText = "DROP TRIGGER dbo.FixturePermissionAuditFailure;";
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }

        var recovered = await Update(client, owner, initialVersion, empty, "permission-delta-recovered");
        Assert.NotEqual(initialVersion, recovered);
        var recoveredState = await ReadState(owner);
        Assert.Empty(recoveredState.Entries);
        Assert.True(recoveredState.Generation > initial.Generation);
        Assert.Equal(2, (await ReadAudits(owner)).Count);
    }

    private async Task<HttpClient> SignIn()
    {
        using var browser = fixture.CreateClient();
        var request = AuthorizationRequest.Create(scope: "administration.read administration.write");
        var code = await GrantCode(browser, fixture.Actor, request);
        using var exchange = await ExchangeCode(browser, code, request.Verifier);
        using var issued = await ReadJson(exchange);
        var client = fixture.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            issued.RootElement.GetProperty("access_token").GetString());
        return client;
    }

    private static async Task<Guid> Update(HttpClient client, AuditOwner owner, Guid version, object entries, string correlation)
    {
        using var response = await SendUpdate(client, owner, version, entries, correlation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var result = await ReadJson(response);
        return result.RootElement.GetProperty("Version").GetGuid();
    }

    private static async Task<HttpResponseMessage> SendUpdate(
        HttpClient client, AuditOwner owner, Guid version, object entries, string correlation)
    {
        var payload = owner.IsRole ? (object)new { RoleId = owner.Id, Version = version, PermissionKeys = entries } :
            new { UserId = owner.Id, Version = version, Permissions = entries };
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/Administration/{owner.Operation}/Update")
        {
            Content = JsonContent.Create(payload, options: JsonSerializerOptions.Default)
        };
        request.Headers.Add("X-Synthetic-Audit-Correlation", correlation);
        return await client.SendAsync(request, Cancellation);
    }

    private async Task<SqlConnection> OpenSql()
    {
        var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        return connection;
    }

    private async Task<PermissionState> ReadState(AuditOwner owner)
    {
        await using var connection = await OpenSql();
        using var query = connection.CreateCommand();
        query.CommandText = owner.IsRole ? """
            SELECT Version FROM dbo.Roles WHERE RoleId = @id;
            SELECT Generation FROM dbo.PermissionGeneration WHERE Id = 1;
            SELECT PermissionKey, CAST(1 AS bit) AS Granted FROM dbo.RolePermissions WHERE RoleId = @id;
            """ : """
            SELECT Version FROM dbo.Users WHERE UserId = @id;
            SELECT Generation FROM dbo.PermissionGeneration WHERE Id = 1;
            SELECT PermissionKey, Granted FROM dbo.UserPermissions WHERE UserId = @id;
            """;
        query.Parameters.AddWithValue("@id", owner.Id);
        await using var reader = await query.ExecuteReaderAsync(Cancellation);
        Assert.True(await reader.ReadAsync(Cancellation));
        var version = reader.GetGuid(0);
        Assert.True(await reader.NextResultAsync(Cancellation));
        Assert.True(await reader.ReadAsync(Cancellation));
        var generation = reader.GetInt64(0);
        Assert.True(await reader.NextResultAsync(Cancellation));
        var entries = new List<StoredPermission>();
        while (await reader.ReadAsync(Cancellation))
            entries.Add(new StoredPermission(reader.GetString(0), reader.GetBoolean(1)));
        return new PermissionState(version, generation,
            entries.OrderBy(entry => entry.PermissionKey, StringComparer.Ordinal).ToArray());
    }

    private async Task<List<AuditRecord>> ReadAudits(AuditOwner owner)
    {
        await using var connection = await OpenSql();
        using var query = connection.CreateCommand();
        query.CommandText = """
            SELECT ActorUserId, TargetId, Operation, CorrelationId, CommittedAt, ChangedFields, PermissionDelta,
                DATALENGTH(PermissionDelta)
            FROM dbo.AdministrationAudit WHERE TargetId = @id AND Operation = @operation ORDER BY AuditId;
            """;
        query.Parameters.AddWithValue("@id", owner.Id);
        query.Parameters.AddWithValue("@operation", owner.Operation + "Update");
        var records = new List<AuditRecord>();
        await using var reader = await query.ExecuteReaderAsync(Cancellation);
        while (await reader.ReadAsync(Cancellation))
        {
            Assert.Equal(fixture.Actor.Id, reader.GetInt32(0));
            Assert.Equal(owner.Id, reader.GetInt32(1));
            Assert.Equal(owner.Operation + "Update", reader.GetString(2));
            var time = reader.GetDateTimeOffset(4);
            Assert.Equal(TimeSpan.Zero, time.Offset);
            Assert.InRange(time, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(1));
            using var raw = JsonDocument.Parse(reader.GetString(6));
            foreach (var item in raw.RootElement.EnumerateArray())
                Assert.Equal(new[] { "After", "Before", "PermissionKey" },
                    item.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
            var delta = raw.RootElement.Deserialize<Delta[]>();
            records.Add(new AuditRecord(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2), reader.GetString(3),
                time, reader.GetString(5), Assert.IsType<Delta[]>(delta), reader.GetInt64(7)));
        }
        return records;
    }

    private sealed record StoredPermission(string PermissionKey, bool Granted);
    private sealed record PermissionState(Guid Version, long Generation, StoredPermission[] Entries);
    private sealed record Delta(string PermissionKey, string Before, string After);
    private sealed record AuditRecord(int Actor, int Target, string Operation, string CorrelationId, DateTimeOffset CommittedAt,
        string ChangedFields, Delta[] Delta, long Bytes);
}

internal sealed record AuditOwner(int Id, bool IsRole)
{
    public string Operation => IsRole ? "RolePermission" : "UserPermission";
}

public sealed class PermissionAuditFixture : AuthenticationFixture
{
    internal FixtureUser Actor { get; private set; } = null!;

    internal static string[] Keys { get; } = Enumerable.Range(0, 1000)
        .Select(index => Key("Synthetic", index)).ToArray();

    internal static string Key(string prefix, int index)
    {
        var start = $"{prefix}:{index:D4}:";
        return start + new string('界', 100 - start.Length);
    }

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        var user = await CreateUser(this, "permission-audit-root", allowRead: false);
        await using var sql = new SqlConnection(ConnectionString);
        await sql.OpenAsync();
        using var rename = sql.CreateCommand();
        rename.CommandText = """
            UPDATE dbo.Users SET Username = 'AuditRoot', NormalizedUsername = 'AUDITROOT' WHERE UserId = @id;
            """;
        rename.Parameters.AddWithValue("@id", user.Id);
        await rename.ExecuteNonQueryAsync();
        Actor = user with { Username = "AuditRoot" };
    }

    protected override void ConfigureHost(IWebHostBuilder builder) =>
        builder.UseSetting("PermissionService:SuperAdmins", "AuditRoot");

    protected override void ConfigureHostServices(IServiceCollection services)
    {
        services.AddSingleton<PermissionKeyLister>();
        services.AddSingleton<IPermissionKeyLister, SyntheticPermissionCatalog>();
        services.Configure<MvcOptions>(options => options.Filters.Add(new AuditCorrelation()));
    }

    internal async Task<AuditOwner> CreateOwnerAsync(bool isRole)
    {
        if (!isRole)
            return new AuditOwner((await CreateUser(this, "permission-audit-owner", allowRead: false)).Id, false);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var sql = new SqlConnection(ConnectionString);
        await sql.OpenAsync(cancellationToken);
        using var create = sql.CreateCommand();
        create.CommandText = """
            INSERT dbo.Roles (RoleName) VALUES (@name);
            SELECT CONVERT(int, SCOPE_IDENTITY());
            """;
        create.Parameters.AddWithValue("@name", $"Permission audit {Guid.NewGuid():N}");
        return new AuditOwner(Assert.IsType<int>(await create.ExecuteScalarAsync(cancellationToken)), true);
    }

    private sealed class SyntheticPermissionCatalog(PermissionKeyLister real) : IPermissionKeyLister
    {
        public IEnumerable<string> ListPermissionKeys(bool includeRoles) => real.ListPermissionKeys(includeRoles).Concat(Keys);
    }

    private sealed class AuditCorrelation : IActionFilter
    {
        public void OnActionExecuting(ActionExecutingContext context)
        {
            if (context.HttpContext.Request.Headers.TryGetValue("X-Synthetic-Audit-Correlation", out var correlation))
                context.HttpContext.TraceIdentifier = correlation.ToString();
        }

        public void OnActionExecuted(ActionExecutedContext context) { }
    }
}

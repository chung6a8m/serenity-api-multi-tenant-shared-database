using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Serenity.Data;
using Serenity.Services;
using SerenityApi.Sdk;
using Xunit;
using FixtureUser = SerenityApi.IntegrationTests.AuthenticationProofTests.FixtureUser;
using WarehouseRow = SerenityApi.Warehouse.WarehouseRow;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class WarehouseWriteTests(WarehouseWriteFixture fixture) : IClassFixture<WarehouseWriteFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CrudPersistsSparseChangesAndClearsExplicitNull()
    {
        var writer = await CreateUser("warehouse-crud", true, "Create", "Update", "Delete");
        using var client = fixture.CreateClient();
        await SetBearer(client, writer);
        var code = UniqueCode();

        var created = await Write(client, "Create", new { Entity = new { Code = code, Name = "Warehouse CRUD", Note = "Keep me" } });
        Assert.NotEqual(Guid.Empty, created.Id);
        Assert.NotEqual(Guid.Empty, created.Version);

        var entity = await Retrieve(client, created.Id);
        Assert.Equal(created.Version, entity.GetProperty("Version").GetGuid());
        Assert.True(entity.GetProperty("IsActive").GetBoolean());
        Assert.Equal("Keep me", entity.GetProperty("Note").GetString());
        using (var listing = await Post(client, "List", new { EqualityFilter = new { Code = code } }))
        {
            Assert.Equal(HttpStatusCode.OK, listing.StatusCode);
            using var page = await AuthenticationProofTests.ReadJson(listing);
            var listed = Assert.Single(page.RootElement.GetProperty("Entities").EnumerateArray());
            Assert.Equal(created.Id, listed.GetProperty("WarehouseId").GetGuid());
            Assert.Equal(created.Version, listed.GetProperty("Version").GetGuid());
        }

        var updated = await Write(client, "Update", new { EntityId = created.Id, Version = created.Version,
            Entity = new { Name = "Warehouse Renamed", IsActive = false } });
        Assert.Equal(created.Id, updated.Id);
        Assert.NotEqual(created.Version, updated.Version);
        entity = await Retrieve(client, created.Id);
        Assert.Equal(code, entity.GetProperty("Code").GetString());
        Assert.Equal("Warehouse Renamed", entity.GetProperty("Name").GetString());
        Assert.Equal("Keep me", entity.GetProperty("Note").GetString());
        Assert.False(entity.GetProperty("IsActive").GetBoolean());

        var spaces = await Write(client, "Update", new { EntityId = created.Id, Version = updated.Version,
            Entity = new { Note = "  " } });
        Assert.Equal("  ", (await Retrieve(client, created.Id)).GetProperty("Note").GetString());
        var empty = await Write(client, "Update", new { EntityId = created.Id, Version = spaces.Version,
            Entity = new { Note = "" } });
        Assert.Equal("", (await Retrieve(client, created.Id)).GetProperty("Note").GetString());

        var cleared = await Write(client, "Update", new { EntityId = created.Id, Version = empty.Version,
            Entity = new { Note = (string?)null } });
        Assert.NotEqual(empty.Version, cleared.Version);
        entity = await Retrieve(client, created.Id);
        Assert.False(entity.TryGetProperty("Note", out _));
        Assert.False(entity.GetProperty("IsActive").GetBoolean());

        await using (var connection = await OpenSql())
        {
            using var query = connection.CreateCommand();
            query.CommandText = """
                SELECT ReadOwnerUserId, CreatedByUserId, UpdatedByUserId, CreatedAtUtc, UpdatedAtUtc, Note
                FROM dbo.Warehouses WHERE WarehouseId = @id;
                """;
            query.Parameters.AddWithValue("@id", created.Id);
            await using var result = await query.ExecuteReaderAsync(Cancellation);
            Assert.True(await result.ReadAsync(Cancellation));
            Assert.Equal(writer.Id, result.GetInt32(0));
            Assert.Equal(writer.Id, result.GetInt32(1));
            Assert.Equal(writer.Id, result.GetInt32(2));
            Assert.True(result.GetDateTime(4) >= result.GetDateTime(3));
            Assert.True(result.IsDBNull(5));
        }

        using var deleted = await Post(client, "Delete", new { EntityId = created.Id, Version = cleared.Version });
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        using var deletedBody = await AuthenticationProofTests.ReadJson(deleted);
        Assert.Empty(deletedBody.RootElement.EnumerateObject());
        using var missing = await Post(client, "Retrieve", new { EntityId = created.Id });
        await AssertError(missing, HttpStatusCode.NotFound, "EntityNotFound");
    }

    [Fact]
    public async Task PrivateRecordsHaveTheSameScopeAcrossReadsAndWrites()
    {
        var owner = await CreateUser("warehouse-owner", true, "Create", "Update", "Delete");
        var other = await CreateUser("warehouse-other", true, "Create", "Update", "Delete");
        using var first = fixture.CreateClient();
        using var second = fixture.CreateClient();
        await SetBearer(first, owner);
        await SetBearer(second, other);
        var code = UniqueCode();
        var privateRow = await Write(first, "Create", new { Entity = new { Code = code, Name = "Private warehouse test" } });

        using (var listing = await Post(second, "List", new { EqualityFilter = new { Code = code } }))
        {
            Assert.Equal(HttpStatusCode.OK, listing.StatusCode);
            using var body = await AuthenticationProofTests.ReadJson(listing);
            Assert.Empty(body.RootElement.GetProperty("Entities").EnumerateArray());
            Assert.Equal(0, body.RootElement.GetProperty("TotalCount").GetInt32());
        }

        using (var lookup = await Post(second, "Lookup", new { Search = code }))
        {
            Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
            using var body = await AuthenticationProofTests.ReadJson(lookup);
            Assert.Empty(body.RootElement.GetProperty("Entities").EnumerateArray());
        }

        using (var profile = await second.GetAsync("/api/v1/me", Cancellation))
        {
            Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
            using var me = JsonDocument.Parse(await profile.Content.ReadAsByteArrayAsync(Cancellation));
            Assert.Contains(me.RootElement.GetProperty("Operations").EnumerateArray(),
                operation => operation.GetString() == "WarehouseRetrieve");
        }
        using (var retrieve = await Post(second, "Retrieve", new { EntityId = privateRow.Id }))
            await AssertError(retrieve, HttpStatusCode.NotFound, "EntityNotFound");
        using (var update = await Post(second, "Update", new { EntityId = privateRow.Id, Version = privateRow.Version, Entity = new { Name = "Denied" } }))
            await AssertError(update, HttpStatusCode.NotFound, "EntityNotFound");
        using (var delete = await Post(second, "Delete", new { EntityId = privateRow.Id, Version = privateRow.Version }))
            await AssertError(delete, HttpStatusCode.NotFound, "EntityNotFound");

        var entity = await Retrieve(first, privateRow.Id);
        Assert.Equal("Private warehouse test", entity.GetProperty("Name").GetString());
        Assert.Equal(privateRow.Version, entity.GetProperty("Version").GetGuid());
        Assert.False(entity.TryGetProperty("ReadOwnerUserId", out _));
        Assert.False(entity.TryGetProperty("CreatedAtUtc", out _));
        Assert.False(entity.TryGetProperty("UpdatedByUserId", out _));

        using var hidden = await Post(first, "Retrieve", new { EntityId = privateRow.Id, IncludeColumns = new[] { "ReadOwnerUserId" } });
        await AssertError(hidden, HttpStatusCode.BadRequest, "InvalidRequest");
    }

    [Fact]
    public async Task BearerReadAndOperationPermissionsAreRequired()
    {
        var reader = await CreateUser("warehouse-reader", true);
        var creator = await CreateUser("warehouse-creator", true, "Create");
        var writerWithoutRead = await CreateUser("warehouse-write-only", false, "Create", "Update", "Delete");
        using var cookieClient = fixture.CreateClient();
        using var readClient = fixture.CreateClient();
        using var createClient = fixture.CreateClient();
        using var writeOnlyClient = fixture.CreateClient();
        var request = new { Entity = new { Code = UniqueCode(), Name = "Warehouse permission fixture" } };

        await AuthenticationProofTests.GrantAccessToken(cookieClient, reader);
        using (var unauthenticated = await Post(cookieClient, "Create", request))
        {
            await AssertError(unauthenticated, HttpStatusCode.Unauthorized, "NotLoggedIn");
            Assert.Contains(unauthenticated.Headers.WwwAuthenticate, challenge => challenge.Scheme == "Bearer");
        }

        await SetBearer(readClient, reader);
        using (var denied = await Post(readClient, "Create", request))
            await AssertError(denied, HttpStatusCode.Forbidden, "AccessDenied");

        await SetBearer(writeOnlyClient, writerWithoutRead);
        using (var denied = await Post(writeOnlyClient, "Create", request))
            await AssertError(denied, HttpStatusCode.Forbidden, "AccessDenied");

        await SetBearer(createClient, creator);
        var created = await Write(createClient, "Create", request);
        using (var denied = await Post(createClient, "Update", new { EntityId = created.Id, Version = created.Version, request.Entity }))
            await AssertError(denied, HttpStatusCode.Forbidden, "AccessDenied");
        using (var denied = await Post(createClient, "Delete", new { EntityId = created.Id, Version = created.Version }))
            await AssertError(denied, HttpStatusCode.Forbidden, "AccessDenied");
        Assert.Equal(created.Version, (await Retrieve(createClient, created.Id)).GetProperty("Version").GetGuid());

        using var readScopeOnly = fixture.CreateClient();
        var readOnlyToken = await AuthenticationProofTests.GrantAccessToken(readScopeOnly, creator);
        readScopeOnly.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", readOnlyToken);
        using var deniedScope = await Post(readScopeOnly, "Create", request);
        await AssertError(deniedScope, HttpStatusCode.Forbidden, "AccessDenied");
    }

    [Fact]
    public async Task CreateValidatesInputAndRejectsServerManagedFields()
    {
        var writer = await CreateUser("warehouse-validation", true, "Create", "Update");
        using var client = fixture.CreateClient();
        await SetBearer(client, writer);
        var code = UniqueCode();
        foreach (var entity in new object[]
        {
            new { Name = "Missing Code" },
            new { Code = "  ", Name = "Blank Code" },
            new { Code = new string('a', 33), Name = "Long Code" },
            new { Code = code, Name = new string('a', 257) },
            new { Code = code, Name = "Long Note", Note = new string('a', 1001) },
            new { Code = code, Name = "Null Active", IsActive = (bool?)null },
            new { Code = code, Name = "Set Id", WarehouseId = Guid.NewGuid() },
            new { Code = code, Name = "Set Version", Version = Guid.NewGuid() },
            new { Code = code, Name = "Set Owner", ReadOwnerUserId = writer.Id },
            new { Code = code, Name = "Set Audit", UpdatedByUserId = writer.Id }
        })
        {
            using var invalid = await Post(client, "Create", new { Entity = entity });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        var created = await Write(client, "Create", new { Entity = new { Code = $" {code} ", Name = "  Trimmed  " } });
        var saved = await Retrieve(client, created.Id);
        Assert.Equal(code, saved.GetProperty("Code").GetString());
        Assert.Equal("Trimmed", saved.GetProperty("Name").GetString());
        foreach (var request in new object[]
        {
            new { EntityId = created.Id, Version = created.Version, Entity = new { Name = (string?)null } },
            new { EntityId = created.Id, Version = created.Version, Entity = new { Name = "Denied", CreatedAtUtc = DateTime.UtcNow } },
            new { EntityId = created.Id, Version = created.Version, Entity = new { } },
            new { EntityId = created.Id, Entity = new { Name = "No version" } },
            new { EntityId = created.Id, Version = Guid.Empty, Entity = new { Name = "Empty version" } }
        })
        {
            using var invalidUpdate = await Post(client, "Update", request);
            await AssertError(invalidUpdate, HttpStatusCode.BadRequest, "InvalidRequest");
        }
        saved = await Retrieve(client, created.Id);
        Assert.Equal(created.Version, saved.GetProperty("Version").GetGuid());
        Assert.Equal("Trimmed", saved.GetProperty("Name").GetString());
    }

    [Fact]
    public async Task DuplicateCodeRejectsConcurrentCreateAndPreservesRowOnUpdate()
    {
        var writer = await CreateUser("warehouse-unique", true, "Create", "Update");
        var barrier = new ConcurrentWarehouseActions("Create");
        await using var host = CreateConcurrentHost(barrier);
        using var first = CreateBrowser(host);
        using var second = CreateBrowser(host);
        await SetBearer(first, writer);
        await SetBearer(second, writer);
        var code = UniqueCode();
        var request = new { Entity = new { Code = code, Name = "Unique warehouse" } };
        var responses = await Task.WhenAll(Post(first, "Create", request), Post(second, "Create", request));
        Assert.Equal(2, barrier.Arrivals);
        using var successful = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        using var rejected = Assert.Single(responses, response => response.StatusCode != HttpStatusCode.OK);
        await AssertError(rejected, HttpStatusCode.Conflict, "DuplicateWarehouseCode");

        var otherCode = UniqueCode();
        var other = await Write(first, "Create", new { Entity = new { Code = otherCode, Name = "Other warehouse" } });
        using var duplicateUpdate = await Post(first, "Update", new { EntityId = other.Id, Version = other.Version,
            Entity = new { Code = code, Name = "Changes do not persist" } });
        await AssertError(duplicateUpdate, HttpStatusCode.Conflict, "DuplicateWarehouseCode");
        var entity = await Retrieve(first, other.Id);
        Assert.Equal(otherCode, entity.GetProperty("Code").GetString());
        Assert.Equal("Other warehouse", entity.GetProperty("Name").GetString());
        Assert.Equal(other.Version, entity.GetProperty("Version").GetGuid());
    }

    [Fact]
    public async Task TwoEditorsWithTheSameVersionCannotBothCommit()
    {
        var firstWriter = await CreateUser("warehouse-editor-one", true, "Update", "Delete");
        var secondWriter = await CreateUser("warehouse-editor-two", true, "Update", "Delete");
        var barrier = new ConcurrentWarehouseActions("Update");
        await using var host = CreateConcurrentHost(barrier);
        using var first = CreateBrowser(host);
        using var second = CreateBrowser(host);
        await SetBearer(first, firstWriter);
        await SetBearer(second, secondWriter);
        var id = await SeedShared();
        var firstVersion = (await Retrieve(first, id)).GetProperty("Version").GetGuid();
        var secondVersion = (await Retrieve(second, id)).GetProperty("Version").GetGuid();
        Assert.Equal(firstVersion, secondVersion);

        var responses = await Task.WhenAll(
            Post(first, "Update", new { EntityId = id, Version = firstVersion, Entity = new { Name = "First editor" } }),
            Post(second, "Update", new { EntityId = id, Version = secondVersion, Entity = new { Name = "Second editor" } }));
        Assert.Equal(2, barrier.Arrivals);
        using var successful = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        using var rejected = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        await AssertError(rejected, HttpStatusCode.Conflict, "WarehouseVersionConflict");
        using var committed = await AuthenticationProofTests.ReadJson(successful);
        var committedVersion = committed.RootElement.GetProperty("Version").GetGuid();
        Assert.NotEqual(firstVersion, committedVersion);
        var entity = await Retrieve(first, id);
        Assert.Equal(ReferenceEquals(successful, responses[0]) ? "First editor" : "Second editor", entity.GetProperty("Name").GetString());
        Assert.Equal(committedVersion, entity.GetProperty("Version").GetGuid());

        using var staleDelete = await Post(second, "Delete", new { EntityId = id, Version = secondVersion });
        await AssertError(staleDelete, HttpStatusCode.Conflict, "WarehouseVersionConflict");
        Assert.Equal(committedVersion, (await Retrieve(second, id)).GetProperty("Version").GetGuid());
    }

    [Theory]
    [InlineData(WarehouseRollbackBehavior.SqlFailureName, "WarehouseTestDependentConstraint")]
    [InlineData(WarehouseRollbackBehavior.ValidationName, "WarehouseTestRollback")]
    public async Task FailureInSaveBehaviorRollsBackWarehouseAndDependentWrite(string name, string error)
    {
        var writer = await CreateUser("warehouse-rollback", true, "Update");
        using var client = fixture.CreateClient();
        await SetBearer(client, writer);
        var id = await SeedShared();
        var original = await Retrieve(client, id);
        var version = original.GetProperty("Version").GetGuid();

        using var failed = await Post(client, "Update", new { EntityId = id, Version = version, Entity = new { Name = name } });
        await AssertError(failed, HttpStatusCode.BadRequest, error);

        var current = await Retrieve(client, id);
        Assert.Equal(original.GetProperty("Name").GetString(), current.GetProperty("Name").GetString());
        Assert.Equal(version, current.GetProperty("Version").GetGuid());
        await using var connection = await OpenSql();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) AS MarkerCount,
                (SELECT UpdatedByUserId FROM dbo.Warehouses WHERE WarehouseId = @id) AS UpdatedByUserId
            FROM dbo.WarehouseRollbackFixture WHERE WarehouseId = @id;
            """;
        command.Parameters.AddWithValue("@id", id);
        await using var result = await command.ExecuteReaderAsync(Cancellation);
        Assert.True(await result.ReadAsync(Cancellation));
        Assert.Equal(0, result.GetInt32(0));
        Assert.True(result.IsDBNull(1));
    }

    [Fact]
    public async Task RolledBackSqlTransactionCannotReturnASuccessfulCreate()
    {
        var writer = await CreateUser("warehouse-commit-failure", true, "Create");
        using var client = fixture.CreateClient();
        await SetBearer(client, writer);
        var code = UniqueCode();
        using var failed = await Post(client, "Create", new
        {
            Entity = new { Code = code, Name = WarehouseRollbackBehavior.AbortedTransactionName }
        });
        await using var connection = await OpenSql();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM dbo.Warehouses WHERE Code = @code;";
        command.Parameters.AddWithValue("@code", code);
        Assert.Equal(0, Assert.IsType<int>(await command.ExecuteScalarAsync(Cancellation)));
        await AssertError(failed, HttpStatusCode.InternalServerError, "InternalError");
    }

    [Theory]
    [InlineData("Create")]
    [InlineData("Update")]
    [InlineData("Delete")]
    public async Task SdkDoesNotReplayWhenAcknowledgmentIsLostAfterCommit(string operation)
    {
        var user = await CreateUser("warehouse-lost-ack", true, "Create", "Update", "Delete");
        using var reader = fixture.CreateClient();
        var token = await SetBearer(reader, user);
        var code = UniqueCode();
        const string committedName = "Committed despite lost response";
        var row = operation == "Create"
            ? default
            : await Write(reader, "Create", new { Entity = new { Code = code, Name = "Original" } });

        var fault = new LoseAcknowledgmentHandler();
        using var sdkTransport = new ApiTransport(fixture.Host.CreateDefaultClient(new Uri("https://localhost"), fault),
            _ => ValueTask.FromResult(token));
        var sdk = new ApiClient(sdkTransport);
        Func<Task> mutate = operation switch
        {
            "Create" => () => sdk.WarehouseCreateAsync(new WarehouseCreateInput
            {
                Entity = new WarehouseCreateEntity { Code = code, Name = committedName }
            }, Cancellation),
            "Update" => () => sdk.WarehouseUpdateAsync(new WarehouseUpdateInput
            {
                EntityId = row.Id, Version = row.Version, Entity = new WarehouseUpdateEntity { Name = committedName }
            }, Cancellation),
            "Delete" => () => sdk.WarehouseDeleteAsync(new WarehouseDeleteInput
            {
                EntityId = row.Id, Version = row.Version
            }, Cancellation),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        var timeout = await Assert.ThrowsAsync<TaskCanceledException>(mutate);
        Assert.IsType<TimeoutException>(timeout.InnerException);
        Assert.Equal(1, fault.Sent);

        // Reconcile the outcome with a read, using the known unique code. Do not issue the mutation again.
        using var reconciliation = await Post(reader, "List", new { EqualityFilter = new { Code = code } });
        Assert.Equal(HttpStatusCode.OK, reconciliation.StatusCode);
        using var body = await AuthenticationProofTests.ReadJson(reconciliation);
        var rows = body.RootElement.GetProperty("Entities").EnumerateArray();
        if (operation == "Delete")
            Assert.Empty(rows);
        else
            Assert.Equal(committedName, Assert.Single(rows).GetProperty("Name").GetString());
    }

    private sealed class LoseAcknowledgmentHandler : DelegatingHandler
    {
        public int Sent { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sent++;
            using var response = await base.SendAsync(request, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            throw new TaskCanceledException("Simulated timeout after the successful response left the server.", new TimeoutException());
        }
    }

    private WebApplicationFactory<Program> CreateConcurrentHost(ConcurrentWarehouseActions barrier) =>
        fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<MvcOptions>(options => options.Filters.Add(barrier))));

    private static HttpClient CreateBrowser(WebApplicationFactory<Program> host) => host.CreateClient(new()
    {
        AllowAutoRedirect = false,
        BaseAddress = new Uri("https://localhost")
    });

    private sealed class ConcurrentWarehouseActions(string operation) : IAsyncActionFilter, IOrderedFilter
    {
        private readonly string path = $"/api/v1/Warehouse/{operation}";
        private readonly TaskCompletionSource bothArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int arrivals;

        public int Order => int.MaxValue;
        public int Arrivals => Volatile.Read(ref arrivals);

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            if (context.HttpContext.Request.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
            {
                // Join both authorized, bound requests before either enters the action or takes a SQL lock.
                var arrival = Interlocked.Increment(ref arrivals);
                if (arrival == 2)
                    bothArrived.TrySetResult();
                if (arrival <= 2)
                    await bothArrived.Task.WaitAsync(TimeSpan.FromSeconds(10), context.HttpContext.RequestAborted);
            }

            await next();
        }
    }

    private async Task<Guid> SeedShared()
    {
        var id = Guid.NewGuid();
        await using var connection = await OpenSql();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO dbo.Warehouses (WarehouseId, Code, Name) VALUES (@id, @code, 'Shared warehouse');";
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@code", UniqueCode());
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Cancellation));
        return id;
    }

    private async Task<FixtureUser> CreateUser(string name, bool read, params string[] operations)
    {
        var user = await AuthenticationProofTests.CreateUser(fixture, name, read);
        await using var connection = await OpenSql();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@userId, @permission, 1);";
        command.Parameters.AddWithValue("@userId", user.Id);
        var permission = command.Parameters.Add("@permission", System.Data.SqlDbType.NVarChar, 100);
        foreach (var operation in operations)
        {
            permission.Value = $"Warehouse:{operation}";
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Cancellation));
        }
        return user;
    }

    private async Task<SqlConnection> OpenSql()
    {
        var connection = new SqlConnection(fixture.ConnectionString);
        try
        {
            await connection.OpenAsync(Cancellation);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task<string> SetBearer(HttpClient client, FixtureUser user)
    {
        var request = AuthenticationProofTests.AuthorizationRequest.Create(scope: "warehouse.read warehouse.write");
        var code = await AuthenticationProofTests.GrantCode(client, user, request);
        using var exchange = await AuthenticationProofTests.ExchangeCode(client, code, request.Verifier);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        using var body = await AuthenticationProofTests.ReadJson(exchange);
        var token = Assert.IsType<string>(body.RootElement.GetProperty("access_token").GetString());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return token;
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string operation, object request) =>
        client.PostAsJsonAsync($"/api/v1/Warehouse/{operation}", request, JsonSerializerOptions.Default, Cancellation);

    private static async Task<(Guid Id, Guid Version)> Write(HttpClient client, string operation, object request)
    {
        using var response = await Post(client, operation, request);
        await AssertWarehouseSuccess(response, operation);
        using var body = await AuthenticationProofTests.ReadJson(response);
        return (body.RootElement.GetProperty("EntityId").GetGuid(), body.RootElement.GetProperty("Version").GetGuid());
    }

    private static async Task<JsonElement> Retrieve(HttpClient client, Guid id)
    {
        using var response = await Post(client, "Retrieve", new { EntityId = id });
        await AssertWarehouseSuccess(response, "Retrieve");
        using var body = await AuthenticationProofTests.ReadJson(response);
        return body.RootElement.GetProperty("Entity").Clone();
    }

    private static async Task AssertError(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        using var body = await AuthenticationProofTests.ReadJson(response);
        Assert.Equal((status, code), (response.StatusCode, ReadErrorCode(body)));
    }

    private static async Task AssertWarehouseSuccess(HttpResponseMessage response, string operation)
    {
        if (response.StatusCode == HttpStatusCode.OK)
            return;
        using var body = await AuthenticationProofTests.ReadJson(response);
        Assert.Fail($"Expected Warehouse {operation} to return 200. Received {(int)response.StatusCode} ({ReadErrorCode(body)}).");
    }

    private static string? ReadErrorCode(JsonDocument body) => body.RootElement.TryGetProperty("Error", out var error) &&
        error.TryGetProperty("Code", out var code) ? code.GetString() : null;

    private static string UniqueCode() => $"WH-{Guid.NewGuid():N}"[..30];
}

public sealed class WarehouseWriteFixture : AuthenticationFixture
{
    protected override void ConfigureHostServices(IServiceCollection services)
    {
        var registry = services.Last(descriptor => descriptor.ServiceType == typeof(IImplicitBehaviorRegistry));
        var implementation = registry.ImplementationType!;
        services.Add(ServiceDescriptor.Describe(implementation, implementation, registry.Lifetime));
        services.AddSingleton<IImplicitBehaviorRegistry>(provider =>
            new TestBehaviorRegistry((IImplicitBehaviorRegistry)provider.GetRequiredService(implementation)));
    }

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE dbo.WarehouseRollbackFixture (
                WarehouseId uniqueidentifier NOT NULL PRIMARY KEY REFERENCES dbo.Warehouses(WarehouseId),
                Accepted bit NOT NULL CONSTRAINT CK_WarehouseRollbackFixture_Accepted CHECK (Accepted = 1)
            );
            """;
        await command.ExecuteNonQueryAsync();
    }

    private sealed class TestBehaviorRegistry(IImplicitBehaviorRegistry upstream) : IImplicitBehaviorRegistry
    {
        public IEnumerable<Type> GetTypes() => upstream.GetTypes().Append(typeof(WarehouseRollbackBehavior));
    }
}

public sealed class WarehouseRollbackBehavior : BaseSaveBehaviorAsync, IImplicitBehavior
{
    internal const string SqlFailureName = "Rollback fixture SQL failure";
    internal const string ValidationName = "Rollback fixture validation";
    internal const string AbortedTransactionName = "Rollback fixture commit failure";

    public bool ActivateFor(IRow row) => row is WarehouseRow;

    public override async Task OnAfterSaveAsync(ISaveRequestHandler handler, CancellationToken cancellationToken)
    {
        var row = (WarehouseRow)handler.Row;
        if (row.Name is not (SqlFailureName or ValidationName or AbortedTransactionName))
            return;

        var pendingNames = await handler.UnitOfWork.Connection.QueryAsync<string>(
            "SELECT Name FROM dbo.Warehouses WHERE WarehouseId = @id;", new { id = row.WarehouseId },
            cancellationToken: cancellationToken);
        Assert.Equal(row.Name, Assert.Single(pendingNames));
        if (row.Name == AbortedTransactionName)
        {
            await handler.UnitOfWork.Connection.ExecuteAsync("ROLLBACK TRANSACTION;", cancellationToken: cancellationToken);
            return;
        }

        // The FK and constraint execute on the native handler's Serenity transaction.
        var marker = new SqlInsert("dbo.WarehouseRollbackFixture")
            .Set("WarehouseId", row.WarehouseId!.Value)
            .Set("Accepted", row.Name == ValidationName);
        try
        {
            await marker.ExecuteAsync(handler.UnitOfWork.Connection, cancellationToken: cancellationToken);
        }
        catch (SqlException exception) when (row.Name == SqlFailureName && exception.Number == 547 &&
            exception.Message.Contains("CK_WarehouseRollbackFixture_Accepted", StringComparison.Ordinal))
        {
            throw new ValidationError("WarehouseTestDependentConstraint", null, "The dependent SQL fixture constraint rejected the write.");
        }
        throw new ValidationError("WarehouseTestRollback", null, "The test rejected the dependent Warehouse write.");
    }
}

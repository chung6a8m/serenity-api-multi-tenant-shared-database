using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Serenity.Abstractions;
using Serenity.ComponentModel;
using Serenity.Data;
using SerenityApi.Initialization;
using SerenityApi.Sdk;
using System.Globalization;
using System.Net;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class PermissionTreeMetadataTests(PermissionTreeMetadataFixture fixture)
    : IClassFixture<PermissionTreeMetadataFixture>
{
    [Fact]
    public async Task DeepCatalogUsesCurrentCultureAndOnlyDirectSerenityImplications()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var registry = fixture.Host.Services.GetRequiredService<ILocalTextRegistry>();
        registry.Add("en", "Permission.A:", "Access");
        registry.Add("fr", "Permission.A:", "Accès");
        registry.Add("en", "Permission.A:B:Read", "Read");
        registry.Add("fr", "Permission.A:B:Read", "Lire");

        var actor = await CreateUser(fixture, "tree-localized-admin", allowRead: false);
        var target = await CreateUser(fixture, "tree-localized-target", allowRead: false);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(cancellation);
        using (var seed = connection.CreateCommand())
        {
            seed.CommandText = """
                INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES
                    (@actor, 'Administration:Security', 1), (@target, 'P:Grant', 1);
                """;
            seed.Parameters.AddWithValue("@actor", actor.Id);
            seed.Parameters.AddWithValue("@target", target.Id);
            await seed.ExecuteNonQueryAsync(cancellation);
        }

        using var browser = fixture.CreateClient();
        var auth = AuthorizationRequest.Create(scope: "administration.read");
        using var exchange = await ExchangeCode(browser, await GrantCode(browser, actor, auth), auth.Verifier);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        using var tokens = await ReadJson(exchange);
        var bearer = tokens.RootElement.GetProperty("access_token").GetString()!;
        var client = fixture.CreateClient();
        using var transport = new ApiTransport(client, _ => ValueTask.FromResult(bearer));
        var api = new ApiClient(transport);

        foreach (var (culture, groupTitle, leafTitle) in new[]
        {
            ("en", "Access", "Read"), ("fr", "Accès", "Lire"), ("en", "Access", "Read")
        })
        {
            client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
            var tree = await api.AdminPermissionTreeAsync(new(), cancellation);
            var deepest = Assert.Single(tree.Roots, node => node.Key == "D:");
            for (var depth = 0; depth < 48; depth++)
            {
                Assert.True(deepest.IsGroup);
                deepest = Assert.Single(deepest.Children);
            }
            Assert.False(deepest.IsGroup);
            Assert.Equal(PermissionTreeMetadataFixture.DeepestKey, deepest.Key);
            Assert.Equal(100, deepest.Key.Length);
            var parent = Assert.Single(tree.Roots, node => node.Key == "A:");
            Assert.Equal(groupTitle, parent.Title);
            Assert.Equal(["A:B", "A:B:"], parent.Children.Select(node => node.Key));
            Assert.False(parent.Children[0].IsGroup);
            Assert.Equal("Collision", parent.Children[0].Title);
            Assert.True(parent.Children[1].IsGroup);
            Assert.Equal("B", parent.Children[1].Title);
            Assert.Equal(leafTitle, Assert.Single(parent.Children[1].Children, node => node.Key == "A:B:Read").Title);
            Assert.Equal("A:B:Untranslated",
                Assert.Single(parent.Children[1].Children, node => node.Key == "A:B:Untranslated").Title);
            var flat = await api.AdminPermissionListAsync(new() { Search = "A:B:Read" }, cancellation);
            Assert.Equal(leafTitle, Assert.Single(flat.Entities).Title);
            var implications = Assert.Single(tree.Roots, node => node.Key == "P:").Children;
            Assert.Equal(["P:Read"], Assert.Single(implications, leaf => leaf.Key == "P:Grant").Implies);
            Assert.Equal(["P:Delete"], Assert.Single(implications, leaf => leaf.Key == "P:Read").Implies);
            client.DefaultRequestHeaders.AcceptLanguage.Clear();
        }

        var effective = await api.AdminUserPermissionEffectiveAsync(new() { UserId = target.Id }, cancellation);
        Assert.Contains("P:Grant", effective.Permissions);
        Assert.Contains("P:Read", effective.Permissions);
        Assert.DoesNotContain("P:Delete", effective.Permissions);
    }
}

public sealed class PermissionTreeMetadataFixture : AuthenticationFixture
{
    internal const string DeepestKey =
        "D:D:D:D:D:D:D:D:" + "D:D:D:D:D:D:D:D:" + "D:D:D:D:D:D:D:D:" +
        "D:D:D:D:D:D:D:D:" + "D:D:D:D:D:D:D:D:" + "D:D:D:D:D:D:D:D:" + "Read";

    protected override void ConfigureHostServices(IServiceCollection services)
    {
        services.AddSingleton<ITypeSource>(new DefaultTypeSource(
            [typeof(Program).Assembly, typeof(PermissionTreeMetadataFixture).Assembly]));
        services.AddSingleton<IStartupFilter, CultureFilter>();
    }

    private sealed class CultureFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, continuation) =>
            {
                var previous = CultureInfo.CurrentUICulture;
                try
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(
                        context.Request.Headers.AcceptLanguage == "fr" ? "fr" : "en");
                    await continuation();
                }
                finally
                {
                    CultureInfo.CurrentUICulture = previous;
                }
            });
            next(app);
        };
    }

    [NestedPermissionKeys]
    public static class SyntheticKeys
    {
        public const string Collision = "A:B";
        public const string Deep = "A:B:Read";
        [ImplicitPermission(Read)]
        public const string Grant = "P:Grant";
        [ImplicitPermission(Delete)]
        public const string Read = "P:Read";
        public const string Delete = "P:Delete";
    }

    [ReadPermission("A:B:Untranslated")]
    private sealed class UntranslatedPermission;

    [ReadPermission(DeepestKey)]
    private sealed class DeepPermission;
}

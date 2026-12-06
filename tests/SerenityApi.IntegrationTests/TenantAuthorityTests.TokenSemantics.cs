using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Validation;
using SerenityApi.Authentication;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using Xunit;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class TenantAuthorityTests
{
    [Theory]
    [InlineData("missing-tenant")]
    [InlineData("duplicate-tenant")]
    [InlineData("different-tenant")]
    [InlineData("different-client")]
    [InlineData("different-audience")]
    [InlineData("non-tenant-scope")]
    public async Task TenantProbeRejectsSemanticallyInvalidTokensSignedByItsTestIssuer(string specimen)
    {
        var (a, b, _, _, both) = await Seed();
        using var control = fixture.CreateClient();
        var good = await Issue(control, both, a);
        await AssertContext(control, good.Access, a, both.Id);

        ClaimsPrincipal? validated = null;
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            // Alter only the access-token principal in this synthetic issuer.
            // The normal server still creates the code, family and protected token.
            new OpenIddictServerBuilder(services).AddEventHandler<OpenIddictServerEvents.ProcessSignInContext>(handler => handler
                .SetOrder(OpenIddictServerHandlers.PrepareAccessTokenPrincipal.Descriptor.Order + 250)
                .UseInlineHandler(context =>
                {
                    if (context.AccessTokenPrincipal is { } access)
                    {
                        switch (specimen)
                        {
                            case "missing-tenant":
                                access.SetClaim(TenantProof.TenantIdClaim, (string?)null);
                                break;
                            case "duplicate-tenant":
                                ((ClaimsIdentity)access.Identity!).AddClaim(new Claim(TenantProof.TenantIdClaim, b.ToString("D")));
                                break;
                            case "different-tenant":
                                access.SetClaim(TenantProof.TenantIdClaim, b.ToString("D"));
                                break;
                            case "different-client":
                                access.SetClaim(Claims.ClientId, ProofAuthentication.ClientId);
                                break;
                            case "different-audience":
                                access.SetAudiences(ProofAuthentication.WarehouseAudience);
                                break;
                            case "non-tenant-scope":
                                access.SetScopes(ProofAuthentication.WarehouseScope);
                                break;
                        }
                    }
                    return ValueTask.CompletedTask;
                }));
            // Observe the principal after the normal validation pipeline, immediately before the tenant guard.
            new OpenIddictValidationBuilder(services).AddEventHandler<OpenIddictValidationEvents.ProcessAuthenticationContext>(handler => handler
                .SetOrder(OpenIddictValidationHandlers.ValidateAccessToken.Descriptor.Order + 500)
                .UseInlineHandler(context =>
                {
                    if (context.AccessTokenPrincipal is { } principal)
                        validated = principal;
                    return ValueTask.CompletedTask;
                }));
            services.AddSingleton<IStartupFilter, TenantContextObserver>();
        }));
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });
        var token = await Issue(client, both, a);
        using var response = await GetContext(client, token.Access, assertion: null);

        var principal = Assert.IsType<ClaimsPrincipal>(validated);
        Assert.True(principal.Identity?.IsAuthenticated);
        var tenants = principal.FindAll(TenantProof.TenantIdClaim).Select(claim => claim.Value).Order().ToArray();
        string[] expectedTenants = specimen switch
        {
            "missing-tenant" => [],
            "duplicate-tenant" => [.. new[] { a.ToString("D"), b.ToString("D") }.Order()],
            "different-tenant" => [b.ToString("D")],
            _ => [a.ToString("D")]
        };
        Assert.Equal(expectedTenants, tenants);
        Assert.Equal(specimen == "different-client" ? ProofAuthentication.ClientId : TenantClient, principal.GetClaim(Claims.ClientId));
        Assert.Equal(specimen == "different-audience" ? ProofAuthentication.WarehouseAudience : TenantProof.Audience,
            Assert.Single(principal.GetAudiences()));
        Assert.Equal(specimen != "non-tenant-scope", principal.HasScope(TenantProof.Scope));
        Assert.Equal(specimen == "non-tenant-scope", principal.HasScope(ProofAuthentication.WarehouseScope));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("false", Assert.Single(response.Headers.GetValues(TenantContextObserver.HeaderName)));
        var body = await RecordHttpAsync(specimen, response);
        Assert.False(body.TryGetProperty("TenantId", out _));
        RecordReceipt(specimen, "validated-principal", new
        {
            TenantClaims = tenants, ClientId = principal.GetClaim(Claims.ClientId), Audiences = principal.GetAudiences(),
            Scopes = principal.GetScopes(), IssuedForTenant = a, TenantContextPresent = false
        });
        if (specimen == "non-tenant-scope")
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Access);
            using var legacy = await client.SendAsync(request, Cancellation);
            Assert.Equal(HttpStatusCode.Unauthorized, legacy.StatusCode);
            await RecordHttpAsync("non-tenant-scope-legacy-route", legacy);
        }
    }

    private sealed class TenantContextObserver : IStartupFilter
    {
        internal const string HeaderName = "X-Test-TenantContext-Present";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, proceed) =>
            {
                if (context.Request.Path == Path)
                {
                    context.Response.OnStarting(() =>
                    {
                        context.Response.Headers[HeaderName] = context.Features.Get<ITenantContext>() is null ? "false" : "true";
                        return Task.CompletedTask;
                    });
                }
                await proceed(context);
            });
            next(app);
        };
    }
}

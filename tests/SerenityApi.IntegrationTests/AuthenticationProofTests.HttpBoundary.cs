using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Serenity.Data;
using System.Net.Http.Headers;
using System.Text;
using Xunit;

namespace SerenityApi.IntegrationTests;

public sealed partial class AuthenticationProofTests
{
    [Fact]
    public async Task DefaultAuthorizationUsesBearerInApiAndCookiesInUi()
    {
        var user = await CreateUser("default-scheme", allowRead: true);
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddControllers().AddApplicationPart(typeof(DefaultAuthorizationProbeController).Assembly)));
        using var browser = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        using var api = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        using var anonymous = await api.GetAsync(DefaultAuthorizationProbeController.ApiPath, Cancellation);
        await AssertBearerChallenge(anonymous);
        using var anonymousUi = await api.GetAsync(DefaultAuthorizationProbeController.UiPath, Cancellation);
        Assert.Equal(HttpStatusCode.Redirect, anonymousUi.StatusCode);
        Assert.StartsWith(LoginPath, anonymousUi.Headers.Location?.PathAndQuery);

        var token = await GrantAccessToken(browser, user);
        using var cookieOnly = await browser.GetAsync(DefaultAuthorizationProbeController.ApiPath, Cancellation);
        await AssertBearerChallenge(cookieOnly);
        using var cookieUi = await browser.GetAsync(DefaultAuthorizationProbeController.UiPath, Cancellation);
        Assert.Equal(HttpStatusCode.OK, cookieUi.StatusCode);

        using var invalid = await SendBearerRequest(browser, "invalid-access-token", HttpMethod.Get,
            DefaultAuthorizationProbeController.ApiPath);
        await AssertBearerChallenge(invalid);
        using var allowed = await SendBearerRequest(api, token, HttpMethod.Get,
            DefaultAuthorizationProbeController.ApiPath);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

        using var forbidden = await SendBearerRequest(api, token, HttpMethod.Get,
            DefaultAuthorizationProbeController.ApiPath + "/forbidden");
        await AssertBoundaryError(forbidden, HttpStatusCode.Forbidden, "AccessDenied");

        using var sqlFailure = await SendBearerRequest(api, token, HttpMethod.Get,
            DefaultAuthorizationProbeController.ApiPath + "/sql-failure");
        await AssertBoundaryError(sqlFailure, HttpStatusCode.InternalServerError, "InternalError");
    }

    [Fact]
    public async Task WarehouseEnforcesMethodAndJsonBodyAtTheHttpBoundary()
    {
        var user = await CreateUser("http-body", allowRead: true);
        using var browser = fixture.CreateClient();
        var token = await GrantAccessToken(browser, user);
        using var api = fixture.CreateClient();

        using var wrongMethod = await SendBearerRequest(api, token, HttpMethod.Get, WarehouseList);
        await AssertBoundaryError(wrongMethod, HttpStatusCode.MethodNotAllowed, "MethodNotAllowed");
        Assert.Contains("POST", wrongMethod.Content.Headers.Allow);

        using var form = await SendBearerRequest(api, token, HttpMethod.Post, WarehouseList,
            new FormUrlEncodedContent(new Dictionary<string, string> { ["request"] = "{}" }));
        await AssertBoundaryError(form, HttpStatusCode.UnsupportedMediaType, "UnsupportedMediaType");

        using var encoded = new StringContent("{}", Encoding.UTF8, "application/json");
        encoded.Headers.ContentEncoding.Add("gzip");
        using var unsupportedCoding = await SendBearerRequest(api, token, HttpMethod.Post, WarehouseList, encoded);
        await AssertBoundaryError(unsupportedCoding, HttpStatusCode.UnsupportedMediaType, "UnsupportedMediaType");

        using var unsupportedCharset = await SendBearerRequest(api, token, HttpMethod.Post, WarehouseList,
            new StringContent("{}", Encoding.Unicode, "application/json"));
        await AssertBoundaryError(unsupportedCharset, HttpStatusCode.UnsupportedMediaType, "UnsupportedMediaType");

        using var empty = await SendBearerRequest(api, token, HttpMethod.Post, WarehouseList + "?request=%7B%7D",
            new StringContent("", Encoding.UTF8, "application/json"));
        await AssertBoundaryError(empty, HttpStatusCode.BadRequest, "InvalidRequest");

        using var nullBody = await SendBearerRequest(api, token, HttpMethod.Post, WarehouseList,
            new StringContent("null", Encoding.UTF8, "application/json"));
        await AssertBoundaryError(nullBody, HttpStatusCode.BadRequest, "InvalidRequest");
    }

    [Theory]
    [InlineData(409, "Conflict")]
    [InlineData(429, "TooManyRequests")]
    [InlineData(500, "InternalError")]
    [InlineData(503, "ServiceUnavailable")]
    public async Task WarehouseErrorAdapterPreservesStatusAndSanitizesUnexpectedErrors(int status, string code)
    {
        var user = await CreateUser("http-fault", allowRead: true);
        using var browser = fixture.CreateClient();
        var token = await GrantAccessToken(browser, user);
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<MvcOptions>(options => options.Filters.Add(new BoundaryFaultFilter(status)))));
        using var api = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        using var response = await List(api, token);
        await AssertBoundaryError(response, (HttpStatusCode)status, code);
        if (status == 429)
            Assert.Equal(TimeSpan.FromSeconds(30), response.Headers.RetryAfter?.Delta);
        if (status == 500)
        {
            using var body = await ReadJson(response);
            var error = body.RootElement.GetProperty("Error");
            Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("ErrorId").GetString()));
            Assert.Equal("An unexpected error occurred.", error.GetProperty("Message").GetString());
        }
    }

    [Fact]
    public async Task WarehouseSqlFailureReturnsSafeInternalErrorAfterAuthentication()
    {
        var user = await CreateUser("http-warehouse-outage", allowRead: true);
        using var browser = fixture.CreateClient();
        var token = await GrantAccessToken(browser, user);
        using var api = fixture.CreateClient();
        using var initial = await List(api, token);
        await AssertWarehouseResult(initial, user);

        await RenameSqlObjectAsync("dbo.Warehouses", "UnavailableWarehouse");
        try
        {
            using var unavailable = await List(api, token);
            await AssertBoundaryError(unavailable, HttpStatusCode.InternalServerError, "InternalError");
            Assert.Empty(unavailable.Headers.WwwAuthenticate);
            Assert.Equal(user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Assert.Single(unavailable.Headers.GetValues("X-Test-User-Id")));
        }
        finally
        {
            await RenameSqlObjectAsync("dbo.UnavailableWarehouse", "Warehouses");
        }

        using var restored = await List(api, token);
        await AssertWarehouseResult(restored, user);
    }

    private static async Task<HttpResponseMessage> SendBearerRequest(HttpClient client, string token,
        HttpMethod method, string path, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, Cancellation);
    }

    private static async Task AssertBoundaryError(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var body = await ReadJson(response);
        var error = body.RootElement.GetProperty("Error");
        Assert.Equal(code, error.GetProperty("Code").GetString());
        Assert.False(error.TryGetProperty("Details", out _));
    }

    private sealed class BoundaryFaultFilter(int status) : IActionFilter
    {
        public void OnActionExecuting(ActionExecutingContext context)
        {
            if (status == 500)
                throw new InvalidOperationException("Synthetic exception details must stay private.");

            if (status == 429)
                context.HttpContext.Response.Headers.RetryAfter = "30";

            context.Result = new StatusCodeResult(status);
        }

        public void OnActionExecuted(ActionExecutedContext context) { }
    }
}

[Authorize]
public sealed class DefaultAuthorizationProbeController : ControllerBase
{
    internal const string ApiPath = "/api/v1/default-auth-test";
    internal const string UiPath = "/Account/DefaultAuthTest";

    [HttpGet(ApiPath)]
    [HttpGet(UiPath)]
    public IActionResult Read() => Ok();

    [HttpGet(ApiPath + "/forbidden")]
    public IActionResult Denied() => Forbid();

    [HttpGet(ApiPath + "/sql-failure")]
    public IActionResult SqlFailure([FromServices] ISqlConnections connections)
    {
        using var connection = connections.NewByKey("Default");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id FROM dbo.MissingBusinessFixture;";
        command.ExecuteScalar();
        return Ok();
    }
}

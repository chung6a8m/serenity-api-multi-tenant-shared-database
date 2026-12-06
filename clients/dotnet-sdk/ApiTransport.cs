using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace SerenityApi.Sdk;

public sealed record ApiServiceError(string? Code, string? Message, string? Arguments, string? ErrorId);

public sealed class ApiError(HttpStatusCode status, ApiServiceError? serviceError, string? wwwAuthenticate,
    string? retryAfter) : Exception($"API request failed with status {(int)status}")
{
    public HttpStatusCode Status { get; } = status;
    public ApiServiceError? ServiceError { get; } = serviceError;
    public string? WwwAuthenticate { get; } = wwwAuthenticate;
    public string? RetryAfter { get; } = retryAfter;
}

public sealed class ApiProtocolError(string message) : Exception(message);

/// <summary>
/// Sends bearer-authenticated requests to an HTTPS API with cookies and redirects disabled.
/// Dispose the transport when the client no longer needs it.
/// </summary>
public sealed class ApiTransport : IDisposable
{
    // The Tree response nests both objects and arrays for each permission prefix.
    private static readonly JsonSerializerOptions PermissionTreeJson = new(JsonSerializerOptions.Default) { MaxDepth = 256 };

    private readonly HttpClient client;
    private readonly Uri baseAddress;
    private readonly Func<CancellationToken, ValueTask<string>> accessToken;

    public ApiTransport(Uri baseAddress, Func<CancellationToken, ValueTask<string>> accessToken,
        TimeSpan? timeout = null)
        : this(CreateClient(baseAddress, timeout), accessToken)
    {
    }

    internal ApiTransport(HttpClient client, Func<CancellationToken, ValueTask<string>> accessToken)
    {
        baseAddress = RequireHttps(client.BaseAddress, nameof(client));
        this.client = client;
        this.accessToken = accessToken;
    }

    public void Dispose() => client.Dispose();

    internal static HttpClient CreateClient(Uri baseAddress, TimeSpan? timeout, HttpClientHandler? handler = null)
    {
        RequireHttps(baseAddress, nameof(baseAddress));
        handler ??= new HttpClientHandler();
        handler.AllowAutoRedirect = false;
        handler.UseCookies = false;
        var client = new HttpClient(handler) { BaseAddress = baseAddress };
        try
        {
            if (timeout.HasValue)
                client.Timeout = timeout.Value;
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static Uri RequireHttps(Uri? address, string parameterName) =>
        address is { IsAbsoluteUri: true, Scheme: "https", UserInfo.Length: 0, Host.Length: > 0 }
            ? address
            : throw new ArgumentException("Expected an HTTPS API base address without credentials.", parameterName);

    public async Task<T> SendAsync<T>(string method, string path, object? body = null,
        CancellationToken cancellationToken = default)
    {
        if (!path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal) ||
            path.Contains('\\') || path.Contains('#'))
            throw new ArgumentException("Expected an origin-relative API path", nameof(path));
        var uri = new Uri(baseAddress, path);
        if (!string.Equals(baseAddress.GetLeftPart(UriPartial.Authority), uri.GetLeftPart(UriPartial.Authority),
            StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected an origin-relative API path", nameof(path));

        cancellationToken.ThrowIfCancellationRequested();
        var token = await accessToken(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        using var request = new HttpRequestMessage(new HttpMethod(method), uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null)
            request.Content = JsonContent.Create(body, body.GetType(), options: JsonSerializerOptions.Default);

        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var contentType = response.Content.Headers.ContentType;
        var isJson = IsJson(contentType?.MediaType);
        var canReadJson = isJson && IsSupportedCharset(contentType?.CharSet);
        if (!response.IsSuccessStatusCode)
        {
            var error = canReadJson ? await ReadErrorAsync(response.Content, cancellationToken).ConfigureAwait(false) : null;
            throw new ApiError(response.StatusCode, error, Header(response, "WWW-Authenticate"), Header(response, "Retry-After"));
        }
        if (!isJson)
            throw new ApiProtocolError("API response is missing a JSON payload");
        if (!canReadJson)
            throw new ApiProtocolError("API response declares an unsupported JSON character encoding");

        try
        {
            var options = typeof(T) == typeof(AdminPermissionTreeResponse) ? PermissionTreeJson : JsonSerializerOptions.Default;
            return await response.Content.ReadFromJsonAsync<T>(options, cancellationToken)
                .ConfigureAwait(false) ?? throw new ApiProtocolError("API response is missing a JSON payload");
        }
        catch (JsonException)
        {
            throw new ApiProtocolError("API response contains invalid JSON");
        }
    }

    private static bool IsJson(string? mediaType) =>
        mediaType is not null && (mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) ||
            mediaType.StartsWith("application/", StringComparison.OrdinalIgnoreCase) &&
            mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase));

    private static bool IsSupportedCharset(string? charset)
    {
        if (charset is null)
            return true;
        if (charset.Length > 2 && charset[0] == '"' && charset[^1] == '"')
            charset = charset[1..^1];

        try
        {
            _ = Encoding.GetEncoding(charset);
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join(", ", values) : null;

    private static async Task<ApiServiceError?> ReadErrorAsync(HttpContent content, CancellationToken cancellationToken)
    {
        try
        {
            return (await content.ReadFromJsonAsync<ErrorEnvelope>(JsonSerializerOptions.Default, cancellationToken)
                .ConfigureAwait(false))?.Error;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record ErrorEnvelope(ApiServiceError? Error);
}

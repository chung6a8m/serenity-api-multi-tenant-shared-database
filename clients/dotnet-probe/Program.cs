using System.Net;
using SerenityApi.DotnetProbe;
using SerenityApi.Sdk;

const string warehouseId = "00000000-0000-4000-8000-000000000001";

if (!Uri.TryCreate(Environment.GetEnvironmentVariable("SAPI_PROBE_AUTHORITY"), UriKind.Absolute, out var authority) ||
    authority.Scheme != Uri.UriSchemeHttps || authority.AbsolutePath != "/" || !string.IsNullOrEmpty(authority.UserInfo) ||
    !string.IsNullOrEmpty(authority.Query) || !string.IsNullOrEmpty(authority.Fragment))
{
    Console.Error.WriteLine("Use warehouse mode, or reader/denied mode with optional --refresh. Set SAPI_PROBE_AUTHORITY to an HTTPS origin.");
    return 2;
}

if (args is ["tenant", var firstTenant, var secondTenant] && Guid.TryParseExact(firstTenant, "D", out var tenantA) &&
    Guid.TryParseExact(secondTenant, "D", out var tenantB) && tenantA != Guid.Empty && tenantB != Guid.Empty && tenantA != tenantB)
    return await TenantProbe.RunAsync(authority, tenantA, tenantB);

if (args.Length is < 1 or > 2 || args[0] is not ("reader" or "denied" or "warehouse") ||
    (args.Length == 2 && (args[1] != "--refresh" || args[0] == "warehouse")))
{
    Console.Error.WriteLine("Use tenant TENANT_A TENANT_B, warehouse, reader, or denied.");
    return 2;
}

ClientProfile clientProfile;
try
{
    clientProfile = NativeAuthorization.ReadProfile(authority, write: args[0] == "warehouse");
}
catch (ArgumentException)
{
    Console.Error.WriteLine("Check the public client ID, scope list and native loopback callback settings.");
    return 2;
}
if (args[0] == "warehouse")
    return await WarehouseConsole.RunAsync(clientProfile);

var stage = "browser authorization and token exchange";
try
{
    using var http = NativeAuthorization.CreateClient(authority);
    var initial = await NativeAuthorization.SignInAsync(http, clientProfile);
    var session = new RefreshSession(initial, previous => NativeAuthorization.RotateAsync(http, clientProfile, previous, store: null));
    using var transport = new ApiTransport(authority, session.GetAccessTokenAsync, TimeSpan.FromSeconds(10));
    var api = new ApiClient(transport);

    var isReader = args[0] == "reader";
    var forceRefresh = args.Length == 2;
    if (forceRefresh)
    {
        stage = "refresh";
        var first = session.RefreshAccessTokenAsync();
        var second = session.RefreshAccessTokenAsync();
        Require(string.Equals(await first, await second, StringComparison.Ordinal));
    }

    var prefix = forceRefresh ? "Refresh succeeded. " : "";
    var listBody = new ListInput { Skip = 0, Take = 1, ExcludeTotalCount = false };
    var lookupBody = new WarehouseLookupRequest { Search = "SAPI-DEMO", Take = 1 };
    var detailBody = new RetrieveInput { EntityId = Guid.ParseExact(warehouseId, "D") };
    stage = "profile and sessions contract";
    var profile = await api.GetMeAsync();
    Require(profile.Subject.Length != 0 && profile.Permissions.Contains("Warehouse:Read") == isReader);
    var sessions = await api.ListSessionsAsync();
    Require(sessions.Entities.Count(entry => entry.IsCurrent) == 1);
    if (isReader)
    {
        stage = "List contract";
        var list = await api.WarehouseListAsync(listBody);
        Require(list.Skip == 0 && list.Take == 1 && list.TotalCount == 1 &&
            list.Entities is [var warehouse] && IsFixture(warehouse));
        stage = "Lookup contract";
        var lookup = await api.WarehouseLookupAsync(lookupBody);
        Require(lookup.Skip == 0 && lookup.Take == 1 && !lookup.More &&
            lookup.Entities is [var option] && option.WarehouseId == Guid.ParseExact(warehouseId, "D") &&
            option.Name == "Synthetic Warehouse");
        stage = "Retrieve contract";
        var detail = await api.WarehouseRetrieveAsync(detailBody);
        Require(IsFixture(detail.Entity) && detail.Entity.Note == "Synthetic note");
        stage = "field selection contract";
        var selected = await api.WarehouseRetrieveAsync(detailBody with { ExcludeColumns = new[] { "Note" } });
        Require(IsFixture(selected.Entity) && selected.Entity.Note is null);
        Console.WriteLine(prefix + "List 200, Lookup 200, Retrieve 200, synthetic fixture and field selection match");
    }
    else
    {
        stage = "denial contract";
        await ExpectDenied(() => api.WarehouseListAsync(listBody));
        await ExpectDenied(() => api.WarehouseLookupAsync(lookupBody));
        await ExpectDenied(() => api.WarehouseRetrieveAsync(detailBody));
        Console.WriteLine(prefix + "List 403, Lookup 403, Retrieve 403, AccessDenied");
    }
    return 0;
}
catch (OAuthAuthorityUnavailableException)
{
    Console.Error.WriteLine("The authorization authority is temporarily unavailable. Start a new sign-in when it recovers.");
    return 5;
}
catch (ReauthenticationRequiredException)
{
    Console.Error.WriteLine("Sign in again to continue. Run the probe to start a new authorization.");
    return 3;
}
catch
{
    Console.Error.WriteLine($"Proof failed at {stage}.");
    return 1;
}

static bool IsFixture(WarehouseRow row) =>
    row?.WarehouseId == Guid.ParseExact(warehouseId, "D") &&
    row.Code == "SAPI-DEMO" && row.Name == "Synthetic Warehouse";

static async Task ExpectDenied(Func<Task> action)
{
    try
    {
        await action();
    }
    catch (ApiError error) when (error.Status == HttpStatusCode.Forbidden &&
        error.ServiceError?.Code == "AccessDenied" && error.ServiceError.Message is not null)
    {
        return;
    }
    throw new InvalidOperationException();
}

static void Require(bool condition)
{
    if (!condition)
        throw new InvalidOperationException();
}

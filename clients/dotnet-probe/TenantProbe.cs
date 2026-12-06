using SerenityApi.Sdk;
using Tenant = SerenityApi.Sdk.Tenant;

namespace SerenityApi.DotnetProbe;

internal static class TenantProbe
{
    internal static async Task<int> RunAsync(Uri authority, Guid firstTenant, Guid secondTenant)
    {
        var client = new ClientProfile(authority, "mtsd-tenant-native", ["tenant.context", "offline_access"],
            new Uri("http://127.0.0.1:4174/callback"), ClientCallbackKind.DevelopmentLoopback);
        using var http = NativeAuthorization.CreateClient(authority);
        string? previousPartition = null;
        string? subject = null;
        try
        {
            foreach (var tenant in new[] { firstTenant, secondTenant })
            {
                var initial = await NativeAuthorization.SignInAsync(http, client, tenant);
                var session = new RefreshSession(initial, previous => NativeAuthorization.RotateAsync(http, client, previous, store: null));
                try
                {
                    using var transport = new ApiTransport(authority, session.GetAccessTokenAsync, TimeSpan.FromSeconds(10));
                    var api = new Tenant.ApiClient(transport);
                    var profile = await Tenant.TenantContext.ReadProfileAsync(api, tenant);
                    var partition = Tenant.TenantContext.SessionPartition(client, profile.Subject, tenant);
                    if (partition == previousPartition || subject is not null && subject != profile.Subject)
                        throw new ReauthenticationRequiredException();

                    previousPartition = partition;
                    subject = profile.Subject;
                    var count = -1;
                    if (profile.Operations.Contains("Warehouse.Lookup", StringComparer.Ordinal))
                        count = (await api.WarehouseLookupAsync(new())).Entities.Length;
                    Console.WriteLine($"TENANT {tenant:D} LOOKUP {count}");
                }
                finally
                {
                    session.Clear();
                }
            }
            return 0;
        }
        catch (Exception exception) when (exception is ApiError or ApiProtocolError or OAuthAuthorityUnavailableException
            or ReauthenticationRequiredException or NativeAuthorizationException or HttpRequestException)
        {
            Console.Error.WriteLine("Tenant proof could not verify the authorized profile or lookup.");
            return 1;
        }
    }
}

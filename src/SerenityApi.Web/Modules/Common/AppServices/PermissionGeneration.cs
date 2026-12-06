using System.Globalization;

namespace SerenityApi.AppServices;

internal sealed class PermissionGeneration(ISqlConnections sqlConnections, IHttpContextItemsAccessor? accessor)
{
    private static readonly object RequestItem = new();

    // Old entries become unreachable at commit. The expiration only reclaims those entries.
    internal static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(5);

    internal string CacheKey(string key)
    {
        var items = accessor?.Items;
        if (items?.TryGetValue(RequestItem, out var cached) == true)
            return key + ":" + (string)cached!;

        using var connection = sqlConnections.NewByKey("Default");
        var generation = SqlMapper.Query<long>(connection, """
            DECLARE @generation bigint = (SELECT Generation FROM dbo.PermissionGeneration WHERE Id = 1);
            IF @generation IS NULL
                THROW 51000, 'Permission generation row is missing.', 1;
            SELECT @generation;
            """).Single();
        var suffix = generation.ToString(CultureInfo.InvariantCulture);
        if (items is not null)
            items[RequestItem] = suffix;
        return key + ":" + suffix;
    }
}

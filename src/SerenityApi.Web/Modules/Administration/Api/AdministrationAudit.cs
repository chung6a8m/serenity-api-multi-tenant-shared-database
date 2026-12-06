using System.Data;
using System.Text.Json;

namespace SerenityApi.Administration;

internal static class AdministrationAudit
{
    internal sealed record PermissionChange(string PermissionKey, string Before, string After);

    internal static Task RecordAsync(IDbConnection connection, int actorUserId, int targetId, string operation,
        string correlation, IEnumerable<string> fieldNames, CancellationToken cancellationToken,
        IEnumerable<PermissionChange>? permissionChanges = null)
    {
        var changedFields = string.Join(',', fieldNames);
        var correlationId = correlation.Length <= 128 ? correlation : correlation[..128];
        var permissionDelta = permissionChanges is null ? null :
            JsonSerializer.Serialize(permissionChanges.OrderBy(change => change.PermissionKey, StringComparer.Ordinal));
        return SqlMapper.ExecuteAsync(connection, """
            INSERT dbo.AdministrationAudit (ActorUserId, TargetId, Operation, ChangedFields, CorrelationId, PermissionDelta)
            VALUES (@actorUserId, @targetId, @operation, @changedFields, @correlationId, @permissionDelta);
            """, new { actorUserId, targetId, operation, changedFields, correlationId, permissionDelta },
            cancellationToken: cancellationToken);
    }
}

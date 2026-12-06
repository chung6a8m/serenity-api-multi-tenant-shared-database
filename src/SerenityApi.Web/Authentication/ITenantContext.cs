namespace SerenityApi.Authentication;

/// <summary>Identity bound to the current request by validated tenant bearer authentication.</summary>
public interface ITenantContext
{
    Guid TenantId { get; }
    int UserId { get; }
}

internal sealed record TenantContext(Guid TenantId, int UserId, string AuthorityVersion) : ITenantContext;

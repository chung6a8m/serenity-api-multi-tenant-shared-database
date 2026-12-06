using SerenityApi.Initialization;

namespace SerenityApi.Administration;

internal sealed class AdminJsonRequestAttribute(bool association = false) : BoundedJsonRequestAttribute
{
    protected override int GetLimit(HttpContext context) => association ? 1024 * 1024 : 64 * 1024;
}

internal static class AdminRequestLimits
{
    internal const int MaximumPageSkip = int.MaxValue - 201;
    internal const int MaximumAssociationCount = 1000;

    internal static (int Skip, int Take, string? Search) Page(int? skip, int? take, string? search)
    {
        var offset = skip ?? 0;
        var size = take ?? 50;
        if (offset < 0 || offset > MaximumPageSkip || size is < 1 or > 200 || search?.Length > 100)
            throw InvalidRequest();
        return (offset, size, string.IsNullOrWhiteSpace(search) ? null : search.Trim());
    }

    internal static void RequirePositive(int id)
    {
        if (id <= 0)
            throw InvalidRequest();
    }

    internal static ValidationError InvalidRequest() =>
        new("InvalidRequest", null, "The administration request is invalid.");

    internal static ValidationError MissingEntity() =>
        new("EntityNotFound", null, "The requested resource was not found.");

    internal static ValidationError AssociationTooLarge() =>
        new("AssociationSetTooLarge", null, "The full association set exceeds the limit. Contact an operator.");
}

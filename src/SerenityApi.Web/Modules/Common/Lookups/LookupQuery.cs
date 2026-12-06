using System.Data;
using System.Text;

namespace SerenityApi.Lookups;

internal readonly record struct LookupQuery(string? Search, int Skip, int Take)
{
    internal const int MaxSearchLength = 100;
    internal const int DefaultTake = 50;
    internal const int MaxTake = 200;

    internal static LookupQuery Normalize(string? search, int? skip, int? take, int maxSkip,
        Func<ValidationError> invalidRequest)
    {
        var offset = skip ?? 0;
        if (offset < 0 || offset > maxSkip || take is < 0 ||
            search is { Length: > MaxSearchLength } &&
            search.EnumerateRunes().Take(MaxSearchLength + 1).Count() > MaxSearchLength)
            throw invalidRequest();

        return new(string.IsNullOrWhiteSpace(search) ? null : search.Trim(), offset,
            take is null or 0 ? DefaultTake : Math.Min(take.Value, MaxTake));
    }
}

internal sealed record LookupPage<T>(T[] Entities, int Skip, int Take, bool More);

internal interface ILookupSource<T>
{
    Task<LookupPage<T>> ReadAsync(IDbConnection connection, LookupQuery query, CancellationToken cancellationToken);
}

internal static class LookupExecutor
{
    internal static Task<LookupPage<T>> ReadAsync<T>(ILookupSource<T> source, IDbConnection connection,
        string? search, int? skip, int? take, int maxSkip,
        Func<ValidationError> invalidRequest, CancellationToken cancellationToken)
    {
        var query = LookupQuery.Normalize(search, skip, take, maxSkip, invalidRequest);
        return source.ReadAsync(connection, query, cancellationToken);
    }
}

using System.Text;
using System.Text.Json;

namespace SerenityApi.Warehouse;

public sealed class WarehouseListRequest
{
    public int? Skip { get; set; }
    public int? Take { get; set; }
    public bool? ExcludeTotalCount { get; set; }
    public bool? IncludeMore { get; set; }
    public string[]? Sort { get; set; }
    public JsonElement? Criteria { get; set; }
    public Dictionary<string, string?>? EqualityFilter { get; set; }
    public string[]? IncludeColumns { get; set; }
    public string[]? ExcludeColumns { get; set; }
    public string? ContainsText { get; set; }

    internal ListRequest ToListRequest()
    {
        if (Skip is < 0 || Take is < 0 ||
            ContainsText is not null && !WarehouseRequestFields.IsWithinTextLimit(ContainsText, 256))
            throw WarehouseRequestFields.InvalidRequest();

        return new ListRequest
        {
            Skip = Skip ?? 0,
            Take = Take ?? 0,
            ExcludeTotalCount = ExcludeTotalCount,
            IncludeMore = IncludeMore ?? false,
            Sort = ParseSort(),
            Criteria = ParseCriteria(),
            EqualityFilter = ParseEqualityFilter(),
            IncludeColumns = WarehouseRequestFields.ParseColumns(IncludeColumns),
            ExcludeColumns = WarehouseRequestFields.ParseColumns(ExcludeColumns, excluding: true),
            ContainsText = ContainsText
        };
    }

    private SortBy[]? ParseSort()
    {
        if (Sort is null)
            return null;
        if (Sort.Length > WarehouseRequestFields.Count)
            throw WarehouseRequestFields.InvalidRequest();

        var fields = new HashSet<string>(StringComparer.Ordinal);
        var sort = new SortBy[Sort.Length];
        for (var i = 0; i < Sort.Length; i++)
        {
            if (Sort[i] is not { } item)
                throw WarehouseRequestFields.InvalidRequest();

            var descending = item.EndsWith(" desc", StringComparison.Ordinal);
            var field = descending ? item[..^5] : item;
            if (!WarehouseRequestFields.IsPublic(field) || !fields.Add(field))
                throw WarehouseRequestFields.InvalidRequest();

            sort[i] = new SortBy(field, descending);
        }

        return sort;
    }

    private BaseCriteria? ParseCriteria()
    {
        if (Criteria is not { } value)
            return null;
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 3 ||
            value[0].ValueKind != JsonValueKind.Array || value[0].GetArrayLength() != 1 ||
            value[0][0].ValueKind != JsonValueKind.String || value[1].ValueKind != JsonValueKind.String ||
            value[2].ValueKind != JsonValueKind.String)
            throw WarehouseRequestFields.InvalidRequest();

        var field = ReadString(value[0][0]);
        var operation = ReadString(value[1]) switch
        {
            "=" => CriteriaOperator.EQ,
            "!=" => CriteriaOperator.NE,
            ">" => CriteriaOperator.GT,
            ">=" => CriteriaOperator.GE,
            "<" => CriteriaOperator.LT,
            "<=" => CriteriaOperator.LE,
            _ => throw WarehouseRequestFields.InvalidRequest()
        };
        var operand = WarehouseRequestFields.ParseFilterValue(field, ReadString(value[2]))!;
        return new BinaryCriteria(new Criteria(field), operation, new ValueCriteria(operand));
    }

    private static string ReadString(JsonElement value)
    {
        try
        {
            return value.GetString()!;
        }
        catch (InvalidOperationException)
        {
            // JsonElement defers decoding JSON strings until GetString.
            throw WarehouseRequestFields.InvalidRequest();
        }
    }

    private Dictionary<string, object?>? ParseEqualityFilter()
    {
        if (EqualityFilter is null)
            return null;
        if (EqualityFilter.Count > WarehouseRequestFields.Count)
            throw WarehouseRequestFields.InvalidRequest();

        return EqualityFilter.ToDictionary(pair => pair.Key,
            pair => WarehouseRequestFields.ParseFilterValue(pair.Key, pair.Value), StringComparer.Ordinal);
    }
}

internal static class WarehouseRequestFields
{
    private static readonly Dictionary<string, int> FieldLengths = new(StringComparer.Ordinal)
    {
        [nameof(WarehouseRow.WarehouseId)] = 36,
        [nameof(WarehouseRow.Code)] = 32,
        [nameof(WarehouseRow.Name)] = 256,
        [nameof(WarehouseRow.Note)] = 1000
    };

    internal static int Count => FieldLengths.Count;

    internal static bool IsPublic(string? name) => name is not null && FieldLengths.ContainsKey(name);
    internal static bool CanRead(string? name) => IsPublic(name) ||
        name is nameof(WarehouseRow.Version) or nameof(WarehouseRow.IsActive);

    internal static bool IsWithinTextLimit(string value, int maximum) =>
        value.Length <= maximum || value.EnumerateRunes().Count() <= maximum;

    internal static object? ParseFilterValue(string field, string? value)
    {
        if (!FieldLengths.TryGetValue(field, out var maximum) ||
            value is not null && !IsWithinTextLimit(value, maximum))
            throw InvalidRequest();
        if (value is not null && field == nameof(WarehouseRow.WarehouseId))
            return ParseId(value);

        return value;
    }

    internal static Guid ParseId(string? value) =>
        value?.Length == 36 && Guid.TryParseExact(value, "D", out var id)
            ? id
            : throw InvalidRequest();

    internal static HashSet<string>? ParseColumns(string[]? columns, bool excluding = false)
    {
        if (columns is null)
            return null;
        if (columns.Length > Count || columns.Any(column => !IsPublic(column)))
            throw InvalidRequest();

        var fields = columns.ToHashSet(StringComparer.Ordinal);
        if (excluding && fields.Count == Count)
            throw InvalidRequest();

        return fields;
    }

    internal static ValidationError InvalidRequest() =>
        new("InvalidRequest", null, "The request is not valid for this operation.");
}

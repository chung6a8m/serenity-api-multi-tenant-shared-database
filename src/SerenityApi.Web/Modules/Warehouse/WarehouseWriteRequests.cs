using System.Text.Json;

namespace SerenityApi.Warehouse;

public sealed class WarehouseCreateRequest
{
    public WarehouseWriteEntity? Entity { get; set; }
}

public sealed class WarehouseUpdateRequest
{
    public string? EntityId { get; set; }
    public string? Version { get; set; }
    public WarehouseWriteEntity? Entity { get; set; }
}

public sealed class WarehouseDeleteRequest
{
    public string? EntityId { get; set; }
    public string? Version { get; set; }
}

public sealed class WarehouseWriteEntity
{
    public JsonElement Code { get; set; }
    public JsonElement Name { get; set; }
    public JsonElement Note { get; set; }
    public JsonElement IsActive { get; set; }

    internal WarehouseRow ToRow(bool creating)
    {
        var row = new WarehouseRow();
        ((IRow)row).TrackAssignments = true;
        if (creating || Code.ValueKind != JsonValueKind.Undefined)
            row.Code = RequiredText(Code, 32);
        if (creating || Name.ValueKind != JsonValueKind.Undefined)
            row.Name = RequiredText(Name, 256);
        if (Note.ValueKind != JsonValueKind.Undefined)
            row.Note = Note.ValueKind == JsonValueKind.Null ? null : ReadText(Note, 1000);
        if (IsActive.ValueKind != JsonValueKind.Undefined)
            row.IsActive = IsActive.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw WarehouseRequestFields.InvalidRequest()
            };
        else if (creating)
            row.IsActive = true;

        if (!((IRow)row).IsAnyFieldAssigned)
            throw WarehouseRequestFields.InvalidRequest();
        return row;
    }

    private static string RequiredText(JsonElement value, int maximum)
    {
        var text = ReadText(value, maximum).Trim();
        return text.Length > 0 ? text : throw WarehouseRequestFields.InvalidRequest();
    }

    private static string ReadText(JsonElement value, int maximum)
    {
        if (value.ValueKind != JsonValueKind.String)
            throw WarehouseRequestFields.InvalidRequest();
        string text;
        try
        {
            text = value.GetString()!;
        }
        catch (InvalidOperationException)
        {
            throw WarehouseRequestFields.InvalidRequest();
        }

        return text.Length <= maximum ? text : throw WarehouseRequestFields.InvalidRequest();
    }
}

public sealed class WarehouseSaveResponse : SaveResponse
{
    public Guid Version { get; set; }
}

public sealed class WarehouseDeleteVersionRequest : DeleteRequest
{
    public Guid Version { get; init; }
}

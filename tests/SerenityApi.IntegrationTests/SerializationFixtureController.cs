using Microsoft.AspNetCore.Mvc;
using Serenity;
using Serenity.ComponentModel;
using Serenity.Data;
using Serenity.Services;
using SerenityApi.Warehouse;
using System.Text.Json.Serialization;

namespace SerenityApi.IntegrationTests;

[ApiExplorerSettings(IgnoreApi = true)]
[IgnoreAntiforgeryToken]
public sealed class SerializationFixtureController : ControllerBase
{
    [HttpPost(SerializationContractTests.Route)]
    [WarehouseJsonRequest]
    public IActionResult Echo(SerializationSaveRequest request)
    {
        if (request.Entity is not { } entity)
            return BadRequest();

        var fields = entity.GetFields();
        return new JsonResult(new
        {
            Entity = entity,
            Assigned = fields.Where(entity.IsAssigned).Select(field => field.PublicName).ToArray(),
            ServerOnlyWasSet = request.ServerOnly is not null,
            request.DtoBusinessDate,
            request.DtoOffsetAt
        }, JSON.Defaults.Strict);
    }

    public sealed class SerializationSaveRequest : SaveRequest<SerializationRow>
    {
        public DateOnly? DtoBusinessDate { get; set; }
        public DateTimeOffset? DtoOffsetAt { get; set; }

        [JsonIgnore]
        public string? ServerOnly { get; set; }
    }

    public sealed class SerializationRow : Row<SerializationRow.RowFields>
    {
        public int? Int32 { get => fields.Int32[this]; set => fields.Int32[this] = value; }
        public long? Sequence { get => fields.Sequence[this]; set => fields.Sequence[this] = value; }
        public decimal? Amount { get => fields.Amount[this]; set => fields.Amount[this] = value; }
        public DateOnly? BusinessDate { get => fields.BusinessDate[this]; set => fields.BusinessDate[this] = value; }

        [DateTimeKind(DateTimeKind.Utc)]
        public DateTime? CapturedAt { get => fields.CapturedAt[this]; set => fields.CapturedAt[this] = value; }

        public DateTimeOffset? OffsetAt { get => fields.OffsetAt[this]; set => fields.OffsetAt[this] = value; }
        public bool? Enabled { get => fields.Enabled[this]; set => fields.Enabled[this] = value; }
        public int? Count { get => fields.Count[this]; set => fields.Count[this] = value; }
        public string? Text { get => fields.Text[this]; set => fields.Text[this] = value; }
        public string? Note { get => fields.Note[this]; set => fields.Note[this] = value; }

        [JsonIgnore]
        public string? ServerOnly { get; set; }

        public sealed class RowFields : RowFieldsBase
        {
            public Int32Field Int32 = null!;
            public Int64Field Sequence = null!;
            public DecimalField Amount = null!;
            public DateOnlyField BusinessDate = null!;
            public DateTimeField CapturedAt = null!;
            public DateTimeOffsetField OffsetAt = null!;
            public BooleanField Enabled = null!;
            public new Int32Field Count = null!;
            public StringField Text = null!;
            public StringField Note = null!;
        }
    }
}

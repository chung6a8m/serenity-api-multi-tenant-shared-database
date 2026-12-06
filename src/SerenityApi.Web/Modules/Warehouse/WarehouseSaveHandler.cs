using Serenity.Services.SqlErrors;

namespace SerenityApi.Warehouse;

public sealed class WarehouseSaveHandler(IRequestContext context, TimeProvider clock, ISqlErrorExtractor sqlErrors)
    : SaveRequestHandlerAsync<WarehouseRow, SaveRequest<WarehouseRow>, WarehouseSaveResponse>(context)
{
    protected override async Task LoadOldEntityAsync(CancellationToken cancellationToken = default)
    {
        await WarehouseWriteScope.LockAsync(Connection!, Row, Request.EntityId!, User, Localizer, cancellationToken);
        await base.LoadOldEntityAsync(cancellationToken);
    }

    protected override async Task SetInternalFieldsAsync(CancellationToken cancellationToken = default)
    {
        await base.SetInternalFieldsAsync(cancellationToken);
        var userId = WarehouseReadScope.GetUserId(User);
        var now = clock.GetUtcNow().UtcDateTime;
        if (IsCreate)
        {
            Row.WarehouseId = Guid.NewGuid();
            Row.ReadOwnerUserId = userId;
            Row.CreatedAtUtc = now;
            Row.CreatedByUserId = userId;
        }

        Row.UpdatedAtUtc = now;
        Row.UpdatedByUserId = userId;
        Row.Version = Guid.NewGuid();
    }

    protected override async Task ExecuteSaveAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await base.ExecuteSaveAsync(cancellationToken);
        }
        catch (ValidationError ex) when (ex.ErrorCode == "UniqueViolation" && ex.InnerException is { } cause &&
            sqlErrors.Extract(cause)?.ConstraintName == "UQ_Warehouses_Code")
        {
            throw new ValidationError("DuplicateWarehouseCode", nameof(WarehouseRow.Code),
                "A warehouse with this code already exists.");
        }
        catch (ValidationError ex) when (ex.ErrorCode == "ConcurrencyConflict")
        {
            throw WarehouseWriteScope.VersionConflict();
        }

        Response.Version = Row.Version!.Value;
    }
}

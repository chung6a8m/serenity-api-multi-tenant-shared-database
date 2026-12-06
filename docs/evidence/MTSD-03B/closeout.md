# MTSD-03B — Warehouse cutover và mutation

**LOCAL_VERIFIED** trong Development proof trên source `c7c7f5455ab4e507f5dc3c25603898ae631d403c`. Local ngày 2026-12-06 theo Asia/Bangkok. Windows x64 `10.0.26300`, SQL Server 2017 Developer `14.0.2150.2`, .NET SDK `10.0.404`, runtime `10.0.15`, OpenIddict `7.10.1`. [Runbook cutover](../../tenancy/upgrade-rehearsal.md#cutover-warehouse-mtsd-03b).

```powershell
$artifactDir = Join-Path $env:TEMP 'mtsd-03b-local'
dotnet build SerenityApi.slnx --artifacts-path $artifactDir -p:RestoreLockedMode=true
$testDll = Join-Path $artifactDir 'bin/SerenityApi.IntegrationTests/debug/SerenityApi.IntegrationTests.dll'
dotnet $testDll -method '*CutoverKeepsWarehouseWritesWithinTenantAndEnforcesSqlKeys' -method '*PreCutoverBackupRestoresTenantAssignmentAndNullableSchema' -method '*UpgradeAndOfflineBackfillPreserveLegacyWritesAndWarehouseData' -method '*ManagedProfileRejectsOtherClientsAtBothProtocolEndpoints' -explicit on -noColor -showLiveOutput
```

Set `SAPI_SQL_TEST_CONNECTION` tới SQL Server synthetic. Lượt restore explicit chạy cùng máy SQL và cần quyền backup, restore và thao tác tệp backup synthetic. Build 0 lỗi, 0 cảnh báo. Suite mục tiêu 4/4, không skip. [Bản ghi SQL và HTTP](receipts/local-sql2017.json) · [Manifest](receipts/manifest.json).

| ID | Hành vi đã kiểm chứng |
| --- | --- |
| MT-DB-02/03 | Hai tenant tạo cùng Code. Trùng trong tenant trả HTTP 409. FK composite trên child test trả SQL 547 khi parent sai tenant. SQL trả 515 cho TenantId NULL và 51132 cho đổi tenant sau cutover. |
| MT-DB-04/05 | Migration từ chối chạy khi database mở hoặc còn hàng chưa backfill. Áp approved backfill, readiness 503 → 200, v2 Create chạy với schema mới. Backup pre-cutover được restore vào database riêng và qua DBCC CHECKDB, cùng checksum và assignment trên schema nullable. Legacy Create/Update trước backfill đạt. |
| MT-DATA-03/04 | Create giả `TenantId` trả 400. Update/Delete guessed ID thuộc B trả 404. SQL giữ actor, tenant và version của B. Hai request Update cùng version ở A trả 200 và 409. Delete bằng version cũ trả 409. |

Tenant Warehouse dùng Serenity handlers và SQL transaction guard chung. Lookup là đường đọc. Tenant role grants chưa được bổ sung ở source này. Với flag cutover, các quyền ghi chỉ dùng cho membership synthetic đang hiệu lực. Không có production cutover hoặc activation. CI chưa được dùng làm bằng chứng.

Suite integration mặc định trên source MTSD-03B đạt 327 ca, 0 lỗi hoặc fail, 3 ca explicit chưa chạy trong suite mặc định. Lượt mục tiêu trên đã chạy riêng ca backup pre-cutover.

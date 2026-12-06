# MTSD-03A — Tenant-scoped Warehouse reads

**LOCAL_VERIFIED** trong Development proof trên source `ef9bceea7344698f40f9834ad5bad38e67c415ab`, base `e2b4edce7d72f8c4c8118aec743ec8232c00ab6f`. Local ngày 2026-12-06 theo Asia/Bangkok. Windows x64 `10.0.26300`, SQL Server 2017 Developer `14.0.2150.2`, .NET SDK `10.0.404`, runtime `10.0.15`, OpenIddict `7.10.1`.

`POST /api/v2/Warehouse/List`, `Retrieve` và `Lookup` dùng v2 bearer trong Development proof, với tenant lấy từ server. Membership đang hiệu lực cho phép đọc trong fixture. Quyền thực tế theo role và grants thuộc MTSD-04A. SQL giữ scope TenantId cùng `ReadOwnerUserId` và đối chiếu token family, account, membership trong transaction đọc. Các route v1 chỉ thấy Warehouse có TenantId NULL, vì vậy một database rehearsal đã backfill phải được giữ offline trong lúc chờ cutover. Warehouse dùng bounded Lookup. Role Reference và cache thuộc MTSD-04B. Không patch Serenity core.

```powershell
$artifactDir = Join-Path $env:TEMP 'mtsd-03a-local'
dotnet build SerenityApi.slnx --artifacts-path $artifactDir -p:RestoreLockedMode=true
$testDll = Join-Path $artifactDir 'bin/SerenityApi.IntegrationTests/debug/SerenityApi.IntegrationTests.dll'
dotnet $testDll -class SerenityApi.IntegrationTests.TenantAuthorityTests -class SerenityApi.IntegrationTests.WarehouseWriteTests -class SerenityApi.IntegrationTests.WarehouseReadScopeUpgradeTests -class SerenityApi.IntegrationTests.EndpointInventoryTests -class SerenityApi.IntegrationTests.ManagedClientLifecycleTests -noColor -showLiveOutput
```

Set `SAPI_SQL_TEST_CONNECTION` tới SQL Server synthetic có quyền tạo/xóa database và đọc DMV. Build 0 lỗi, 0 cảnh báo. Suite có mục tiêu 64/64, không skip. Ca Warehouse mới thất bại 404 trước triển khai. [Bản ghi HTTP](receipts/local-sql2017.json) · [Manifest](receipts/manifest.json).

| ID | Hành vi đã kiểm chứng |
| --- | --- |
| MT-DATA-01 | User A+B dùng token A và B riêng. List có phân trang 1 item với tổng 2 chỉ cho A. Filter khớp mã B từ A trả tổng 0. Retrieve nhầm tenant, sai owner, ID chưa gán tenant và ID không tồn tại đều trả 404. |
| MT-DATA-02, Warehouse Lookup | Hai token trả tập Lookup độc lập. `TenantId` trong equality filter bị trả 400. |
| MT-DATA-05 | A thấy row chung và row sở hữu. Row của owner khác cùng tenant bị loại. Kết hợp owner và tenant giữ cả hai điều kiện. |
| MT-HTTP-01, đường đọc | Tenant routes chỉ có trong Development proof. Legacy bearer bị từ chối trên v2 và chỉ thấy row chưa gán tenant trên v1. Warehouse mutation regression legacy đạt trong suite có mục tiêu. |

Cutover constraint và mutation v2 thuộc MTSD-03B. CI chưa được dùng làm bằng chứng.

Suite đầy đủ tại source MTSD-03A có 324 ca đạt, 2 ca thất bại và 2 ca explicit chưa chạy. `ManagedProfileRejectsOtherClientsAtBothProtocolEndpoints` thiếu đăng ký `IHttpContextAccessor` trong auth module độc lập. `UpgradeAndOfflineBackfillPreserveLegacyWritesAndWarehouseData` vẫn kiểm oracle cũ cho v1 update sau khi gán tenant. MTSD-03B khôi phục đăng ký auth và kiểm v1 trả 404, giữ version row đã gán, đồng thời giữ Create/Update legacy trước backfill. Hai ca đã chạy lại thành công trên source MTSD-03B. [Hồ sơ kiểm chứng](../MTSD-03B/closeout.md).

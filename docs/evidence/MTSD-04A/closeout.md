# MTSD-04A — Tenant permissions và Administration

**LOCAL_VERIFIED** trong Development proof trên source `521960e78b5046e4dd2829a26c06003e589c4e56`, base `433d090`. Local ngày 2026-12-06 theo Asia/Bangkok. Windows x64 `10.0.26300`, SQL Server 2017 Developer `14.0.2150.2`, .NET SDK `10.0.404`, runtime `10.0.15`, OpenIddict `7.10.1`. [ADR](../../tenancy/ADR-001-shared-database.md) · [Hợp đồng](../../tenancy/tenant-auth-proof.md).

```powershell
$artifactDir = Join-Path $env:TEMP 'mtsd-04a-verified'
dotnet build SerenityApi.slnx --artifacts-path $artifactDir -p:RestoreLockedMode=true
$testDll = Join-Path $artifactDir 'bin/SerenityApi.IntegrationTests/debug/SerenityApi.IntegrationTests.dll'
dotnet $testDll -class SerenityApi.IntegrationTests.TenantAuthorityTests -class SerenityApi.IntegrationTests.TenantCatalogSqlTests -class SerenityApi.IntegrationTests.WarehouseTenantPreparationTests -class SerenityApi.IntegrationTests.ManagedClientLifecycleTests -explicit on -noColor -showLiveOutput
```

Set `SAPI_SQL_TEST_CONNECTION` tới SQL Server synthetic, với quyền tạo database, đọc DMV và backup/restore cho ca explicit. Build 0 lỗi, 0 cảnh báo. Suite mục tiêu 27/27, không skip, gồm hai ca backup/restore. [Bản ghi HTTP](receipts/local-sql2017.json) · [Manifest](receipts/manifest.json).

| ID | Hành vi đã kiểm chứng |
| --- | --- |
| MT-ADMIN-01 | Admin A chỉ thấy members A, không thể gán role B hoặc sửa membership chỉ thuộc B. SQL FK composite từ chối gán chéo tenant với 547. Request cấp quyền platform nhận 400. Tenant admin không thể tắt membership của tenant admin. |
| MT-ADMIN-02 | A+B nhận role đọc ở A và role update ở B. `/me` chỉ nêu quyền tenant đang hoạt động. List A trả 200 khi được grant, 403 sau direct deny. List B vẫn 403. Revision và audit của A tăng cùng năm mutation, B giữ nguyên. |
| MT-AUTH-04 | Tắt membership A bằng tenant Administration làm token A nhận 401. Token B của cùng user vẫn đọc `/me` với quyền B. |

Grant legacy chưa được chuyển tự động sang tenant roles. Operator cấp `Tenant:Admin` trực tiếp trong catalog đã duyệt. Tenant permission queries dùng SQL hiện hành. Role Lookup, Role Reference và đối chứng cache thuộc MTSD-04B. CI chưa được dùng làm bằng chứng.

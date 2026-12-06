# MTSD-04B — Tenant Role Lookup và Reference

**LOCAL_VERIFIED** trong Development proof trên source `837bc25aa3a67e6ed65615811d712112e9cb98a1`, base `cf76d0d`. Local ngày 2026-12-06 theo Asia/Bangkok. Windows x64 `10.0.26300`, SQL Server 2017 Developer `14.0.2150.2`, .NET SDK `10.0.404`, runtime `10.0.15`, OpenIddict `7.10.1`. [Hợp đồng](../../tenancy/tenant-auth-proof.md).

```powershell
$artifactDir = Join-Path $env:TEMP 'mtsd-04b-local'
dotnet build SerenityApi.slnx --artifacts-path $artifactDir -p:RestoreLockedMode=true
$testDll = Join-Path $artifactDir 'bin/SerenityApi.IntegrationTests/debug/SerenityApi.IntegrationTests.dll'
dotnet $testDll -class SerenityApi.IntegrationTests.TenantAuthorityTests -class SerenityApi.IntegrationTests.RoleReferenceTests -class SerenityApi.IntegrationTests.LookupQueryTests -class SerenityApi.IntegrationTests.EndpointInventoryTests -noColor -showLiveOutput
```

Set `SAPI_SQL_TEST_CONNECTION` tới SQL Server synthetic có quyền tạo/xóa database và đọc DMV. Build 0 lỗi, 0 cảnh báo. Suite mục tiêu 54/54, không skip. [Bản ghi HTTP](receipts/local-sql2017.json) · [Manifest](receipts/manifest.json).

MT-DATA-02 và MT-ADMIN-03 dùng cùng user và RoleId ở hai tenant, các nhãn khác nhau. Đọc B trước rồi gửi revision B sang A chỉ trả dữ liệu A. Thêm Role ở A đổi revision A, còn B vẫn `Unchanged`. Catalog A có 501 role trả 409, Lookup A tiếp tục phân trang. Chèn TenantId vào request bị từ chối. Thu hồi grant A trả 403, tắt membership B trả 401 và vô hiệu hóa account chặn cả Role Lookup. Tenant permission và reference đọc trực tiếp mỗi lần. Legacy Role Reference cache vẫn nằm sau bearer v1.

CI chưa được dùng làm bằng chứng.

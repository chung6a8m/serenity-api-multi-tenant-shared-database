# MTSD-02B — Tenant profile

**LOCAL_VERIFIED** cho `GET /api/v2/me` trong profile Development cách ly, trên source `0a1fb4b7c92f5730e05e214049eacc7c6cfb206c`. Base `be1552d073070db712e956f0de3204a06fd3b936`. Baseline nguồn pin `288a1c714e9f9d206705ef6227654c017e6a33fd`. [Hợp đồng](../../tenancy/tenant-auth-proof.md) · [Roadmap](../../tenancy/roadmap.md).

Ngày 2026-12-06 theo Asia/Bangkok. Windows x64 `10.0.26300`, SQL Server 2017 Developer `14.0.2150.2`, .NET SDK `10.0.404`, runtime `10.0.15`, OpenIddict `7.10.1`. TestServer tạo database synthetic riêng và thực hiện PKCE với Development keys.

```powershell
$artifactDir = Join-Path $env:TEMP 'mtsd-roadmap-local'
dotnet build SerenityApi.slnx --artifacts-path $artifactDir -p:RestoreLockedMode=true
$testDll = Join-Path $artifactDir 'bin/SerenityApi.IntegrationTests/debug/SerenityApi.IntegrationTests.dll'
dotnet $testDll -class SerenityApi.IntegrationTests.TenantAuthorityTests -noColor -showLiveOutput
```

Set `SAPI_SQL_TEST_CONNECTION` tới SQL Server synthetic có quyền tạo/xóa database và đọc DMV cho các ca lock. Build trả 0 lỗi, 0 cảnh báo. Suite tenant authority đạt 12/12, không skip. Test profile ban đầu thất bại với HTTP 404 và đạt sau khi mở route. [Bản ghi HTTP synthetic](receipts/local-sql2017.json) · [Manifest](receipts/manifest.json).

| ID | Hành vi đã kiểm chứng |
| --- | --- |
| MT-AUTH-01 | Cookie-only, v1 bearer và header tenant không khớp nhận 401. Profile trả no-store. |
| MT-AUTH-03 | A-only và B-only chỉ thấy tenant của mình. A+B thấy hai lựa chọn và `ActiveTenantId` theo authorization flow. Danh sách lựa chọn chỉ có tên và ID. |
| MT-AUTH-04 | Tắt membership A của A+B làm profile A trả 401. Profile B tiếp tục trả 200 và bỏ A khỏi danh sách. |
| MT-ADMIN-02, phần ban đầu | User có quyền Warehouse legacy vẫn nhận `Permissions: []`. `Operations` chỉ gồm `Me.Get` và `TenantContext.Get`. Permission grants chi tiết theo tenant còn thuộc MTSD-04A. |
| MT-HTTP-01, phần profile proof | Route inventory chỉ thêm profile và context probe vào các route baseline. Bật tenant proof ngoài Development proof tiếp tục làm startup bị từ chối. |

Warehouse/Admin ghi đọc theo tenant, v2 OpenAPI/SDK và activation vẫn thuộc các increment sau. CI chưa được dùng làm bằng chứng của increment này.

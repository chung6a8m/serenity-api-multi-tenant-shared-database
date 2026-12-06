# MTSD-02A — Tenant selection, authority và refresh binding

**LOCAL_VERIFIED** cho tenant authority trên SQL Server thật trong profile Development cách ly. Tenant bearer chỉ phục vụ probe context. Warehouse, Administration và SDK v1 tiếp tục chạy single-tenant. [Runbook](../../tenancy/tenant-auth-proof.md) · [Acceptance matrix](../../tenancy/acceptance.md).

- Repo đích `chung6a8m/serenity-api-multi-tenant-shared-database`, nhánh `codex/mtsd-02a-tenant-authority`. Source `c6df236e10d00005c14880b28ace560b1fbecce0`, base `d20dd9f02c28136a314950b9a2f9e25b673781a0`, baseline nguồn pin `288a1c714e9f9d206705ef6227654c017e6a33fd`.
- Gate MTSD-01B đạt trên đúng base. [CI sau merge PR #4](https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database/actions/runs/47627920523).
- Chạy ngày 2026-12-06 (Asia/Bangkok). Windows x64 `10.0.26300`, SQL Server Developer x64 `14.0.2150.2`, .NET SDK `10.0.404`, runtime `10.0.15`, OpenIddict `7.10.1`. TestServer dùng database SQL synthetic, PKCE và key Development. Test đua lệnh dùng DMV của SQL Server để xác nhận thao tác bị chặn.

## Tái lập

Dùng `SAPI_SQL_TEST_CONNECTION` trỏ SQL Server synthetic với quyền tạo/xóa database và đọc DMV server dành cho đối chứng lock. Từ repo root:

```powershell
$artifactDir = Join-Path $env:TEMP 'mtsd-02a-final'
dotnet build SerenityApi.slnx --artifacts-path $artifactDir -p:RestoreLockedMode=true
$testDll = Join-Path $artifactDir 'bin/SerenityApi.IntegrationTests/debug/SerenityApi.IntegrationTests.dll'
dotnet $testDll -class SerenityApi.IntegrationTests.TenantAuthorityTests -class SerenityApi.IntegrationTests.ManagedAuthenticationKeysTests -class SerenityApi.IntegrationTests.ManagedClientLifecycleTests -class SerenityApi.IntegrationTests.ManagedClientRegistrationTests -class SerenityApi.IntegrationTests.TenantCatalogSqlTests -class SerenityApi.IntegrationTests.EndpointInventoryTests -class SerenityApi.IntegrationTests.BootstrapTests -noColor -showLiveOutput
dotnet $testDll -noColor
dotnet ef migrations has-pending-model-changes --project src/SerenityApi.Web --context AuthDbContext -- --environment Development --Authentication:EnableProofClient=true
```

Build locked trả 0 lỗi và 0 cảnh báo. Lượt kiểm chứng có mục tiêu đạt **62/62**. EF không báo thay đổi model đang chờ migration.

## Kết quả

| ID / phạm vi | Đối chứng thực tế |
| --- | --- |
| MT-AUTH-01 | Cookie-only và legacy bearer bị từ chối ở probe. Bearer đúng tenant/header trả 200 và hai ID. Header sai tenant, sai dạng, lặp hoặc token bị sửa trả 401. Tenant bearer không vào được `/api/v1/me`, Warehouse List hay Administration Role List. List/revoke từng phiên v1 không trả hoặc hủy tenant family. |
| MT-AUTH-02 | A-only và B-only chỉ lấy code cho membership tương ứng. Consent bị đổi sang tenant B trả `access_denied` ngay cả với user thuộc cả A/B. Đổi tenant qua tham số refresh trả `invalid_request`; refresh đúng flow vẫn giữ tenant đã duyệt. |
| MT-AUTH-03 | User A+B nhận token A rồi token B qua hai authorization flow. Mỗi family refresh đúng tenant của mình. Host restart giữ binding A/B, kể cả sau rotation. |
| MT-AUTH-04 | Xóa membership khiến code chờ đổi và refresh trả `invalid_grant`, bearer trả 401. Cấp lại membership không khôi phục token cũ. Tắt rồi bật lại trực tiếp tenant/membership tự tăng revision và vẫn từ chối token cũ. Tenant B vẫn trả 200 khi authority A bị thu hồi. |
| MT-AUTH-04 / SQL ordering | DMV thấy refresh chờ lock do giao dịch thu hồi membership giữ. Sau commit của writer, refresh trả `invalid_grant` và `RefreshGeneration` vẫn bằng 0. |
| Upgrade | Từ hai schema trước MTSD-02A, readiness 503 → 200 sau migrations. Membership đã có được gán stamp và giữ trạng thái/revision cũ. Family legacy synthetic giữ generation 7 và hai field tenant NULL. SQL từ chối binding nửa chừng với mã 547. Đây là proof bảo toàn row/schema. |
| MT-HTTP-01 / MT-OPS-03 phần gate profile | Route inventory chỉ có thêm GET probe v2 khi bật profile kiểm chứng. Route đã đóng giữ 404 với GET/POST. Managed và profile proof thường không expose probe. Cờ tenant proof sai profile làm startup bị từ chối. |

OpenAPI export với tenant proof bật khớp SHA-256 của contract v1 `212F8868D9747F66D021C97DAB1B8750CD1E5A13146A94C8488AA938E7C66A0E`. .NET SDK 35/35, TypeScript SDK 30/30, web probe 4/4 và contract tooling 6/6.

Chưa kiểm chứng production activation, tenant-aware Warehouse/Admin, tenant capabilities trong `/me`, hoặc khả năng token phát từ binary trước migration tiếp tục hoạt động qua lần triển khai. Các cổng nghiệm thu data plane và activation vẫn theo roadmap.

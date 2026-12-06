# MTSD-02A — Tenant selection, authority và refresh binding

**LOCAL_VERIFIED** cho tenant authority trên SQL Server thật trong profile Development cách ly. Tenant bearer chỉ phục vụ probe context. Warehouse, Administration và SDK v1 tiếp tục chạy single-tenant. [Runbook](../../tenancy/tenant-auth-proof.md) · [Acceptance matrix](../../tenancy/acceptance.md).

- Repo đích `chung6a8m/serenity-api-multi-tenant-shared-database`, nhánh `codex/mtsd-02a-tenant-authority`. Source triển khai `c6df236e10d00005c14880b28ace560b1fbecce0`, source lượt kiểm chứng bổ sung `a7ff693048f4f3872b4a7e7f38923641cb69c4dd`, base `d20dd9f02c28136a314950b9a2f9e25b673781a0`, baseline nguồn pin `288a1c714e9f9d206705ef6227654c017e6a33fd`.
- Gate MTSD-01B đạt trên đúng base. [CI sau merge PR #4](https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database/actions/runs/47627920523).
- Local ngày 2026-12-06 (Asia/Bangkok). Windows x64 `10.0.26300`, SQL Server **2017** Developer x64 `14.0.2150.2`, .NET SDK `10.0.404`, runtime `10.0.15`, OpenIddict `7.10.1`. TestServer dùng database SQL synthetic, PKCE và key Development. Test đua lệnh dùng DMV của SQL Server để xác nhận thao tác bị chặn.
- CI của PR #5 tại `4406fcac8a7667b08cbea0f99a916ded3acb7918` chạy trên Linux với SQL Server **2022** Developer `16.0.4305.5`, image digest `sha256:cf8f0ab2ebe61feec2eed2629061a07d247f791c2a8ddda74a4ac9f06a291718`. Lượt CI đó đã đạt 318 test và có 2 test explicit ngoài suite mặc định. [GitHub Actions #47629801259](https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database/actions/runs/47629801259).

## Tái lập

Dùng `SAPI_SQL_TEST_CONNECTION` trỏ SQL Server synthetic với quyền tạo/xóa database và đọc DMV server dành cho đối chứng lock. Từ repo root:

```powershell
$artifactDir = Join-Path $env:TEMP 'mtsd-02a-review'
dotnet build SerenityApi.slnx --artifacts-path $artifactDir -p:RestoreLockedMode=true
$testDll = Join-Path $artifactDir 'bin/SerenityApi.IntegrationTests/debug/SerenityApi.IntegrationTests.dll'
$log = Join-Path $artifactDir 'review-suite.log'
dotnet $testDll -class SerenityApi.IntegrationTests.TenantAuthorityTests -class SerenityApi.IntegrationTests.ManagedAuthenticationKeysTests -class SerenityApi.IntegrationTests.ManagedClientLifecycleTests -class SerenityApi.IntegrationTests.ManagedClientRegistrationTests -class SerenityApi.IntegrationTests.TenantCatalogSqlTests -class SerenityApi.IntegrationTests.EndpointInventoryTests -class SerenityApi.IntegrationTests.BootstrapTests -noColor -showLiveOutput *> $log
if ($LASTEXITCODE -ne 0) { throw 'Review suite failed' }
Select-String -LiteralPath $log -Pattern 'MTSD-02A-RECEIPT (\{.*\})$' |
    ForEach-Object { $_.Matches[0].Groups[1].Value }
dotnet $testDll -noColor
dotnet ef migrations has-pending-model-changes --project src/SerenityApi.Web --context AuthDbContext -- --environment Development --Authentication:EnableProofClient=true
```

Build locked trả 0 lỗi và 0 cảnh báo. Lượt kiểm chứng có mục tiêu ban đầu đạt **62/62**. Lượt bổ sung đạt **68/68** và lưu 29 bản ghi HTTP/SQL đã lọc từ output test. Manifest ghi source/tree SHA, thời gian, môi trường, kết quả runner và SHA-256 của tệp. EF không báo thay đổi model đang chờ migration ở lượt ban đầu. [Bản ghi local SQL Server 2017](receipts/local-sql2017.json) · [Manifest](receipts/manifest.json).

## Kết quả

| ID / phạm vi | Đối chứng thực tế |
| --- | --- |
| MT-AUTH-01 | Cookie-only và legacy bearer bị từ chối ở probe. Bearer đúng tenant/header trả 200 và hai ID. Header sai tenant, sai dạng, lặp hoặc token bị sửa trả 401. Tenant bearer không vào được `/api/v1/me`, Warehouse List hay Administration Role List. List/revoke từng phiên v1 không trả hoặc hủy tenant family. |
| MT-AUTH-01 / ngữ nghĩa claim | Sáu token synthetic đã qua pipeline kiểm tra chữ ký trước tenant guard: thiếu, trùng hoặc sai `tenant_id`, sai client, sai tenant audience, hoặc có tenant claim trên scope legacy. Cả sáu trả 401 và observer xác nhận request không tạo `ITenantContext`. Ca scope legacy cũng bị từ chối tại `/api/v1/me`. |
| MT-AUTH-02 | A-only và B-only chỉ lấy code cho membership tương ứng. Consent bị đổi sang tenant B trả `access_denied` ngay cả với user thuộc cả A/B. Đổi tenant qua tham số refresh trả `invalid_request`; refresh đúng flow vẫn giữ tenant đã duyệt. |
| MT-AUTH-03 | User A+B nhận token A rồi token B qua hai authorization flow. Mỗi family refresh đúng tenant của mình. Host restart giữ binding A/B, kể cả sau rotation. |
| MT-AUTH-04 | Xóa membership khiến code chờ đổi và refresh trả `invalid_grant`, bearer trả 401. Cấp lại membership không khôi phục token cũ. Tắt rồi bật lại trực tiếp tenant/membership tự tăng revision và vẫn từ chối token cũ. Tenant B vẫn trả 200 khi authority A bị thu hồi. |
| MT-AUTH-04 / SQL ordering | DMV ghi refresh SPID 53 chờ `LCK_M_S` do writer SPID 54 giữ. Sau commit, refresh trả `invalid_grant` và `RefreshGeneration` vẫn bằng 0. Bản ghi SQL giữ snapshot revision/stamp và generation trước/sau thu hồi và cấp lại. |
| Upgrade | Từ hai schema trước MTSD-02A, readiness 503 → 200 sau migrations. Membership đã có được gán stamp và giữ trạng thái/revision cũ. Family legacy synthetic giữ generation 7 và hai field tenant NULL. SQL từ chối binding nửa chừng với mã 547. Đây là proof bảo toàn row/schema. |
| MT-HTTP-01 / MT-OPS-03 phần gate profile | Route inventory chỉ có thêm GET probe v2 khi bật profile kiểm chứng. Route đã đóng giữ 404 với GET/POST. Managed và profile proof thường không expose probe. Cờ tenant proof sai profile làm startup bị từ chối. |

OpenAPI export với tenant proof bật khớp SHA-256 của contract v1 `212F8868D9747F66D021C97DAB1B8750CD1E5A13146A94C8488AA938E7C66A0E`. .NET SDK 35/35, TypeScript SDK 30/30, web probe 4/4 và contract tooling 6/6.

Chưa kiểm chứng production activation, tenant-aware Warehouse/Admin, tenant capabilities trong `/me`, hoặc khả năng token phát từ binary trước migration tiếp tục hoạt động qua lần triển khai. Các cổng nghiệm thu data plane và activation vẫn theo roadmap.

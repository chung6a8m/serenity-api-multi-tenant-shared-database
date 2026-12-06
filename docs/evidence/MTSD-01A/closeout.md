# MTSD-01A — Catalog SQL Server

**MT-DB-01 — LOCAL_VERIFIED.** Migration `20261206120000` tạo catalog rỗng trên database SQL Server mới. Hai tenant và bốn membership synthetic tồn tại đúng sau khi khởi động lại test host. Phạm vi phát hành là **PREPARE ONLY**.

- Repository đích `chung6a8m/serenity-api-multi-tenant-shared-database`, nhánh `codex/mtsd-01a-tenant-catalog`, source commit `147a4d5afea30f183a265c095cd57909a7a4ec4d`.
- Base `main` tại `3eafe6943e58b02a69358f8dd1df852d82d86249`, baseline nguồn pin `288a1c714e9f9d206705ef6227654c017e6a33fd`.
- Chạy ngày 2026-12-06 (Asia/Bangkok), Windows x64 `10.0.26300`, SDK `10.0.404`, runtime .NET `10.0.15`, SQL Server Developer Edition `14.0.2150.2`, test host Development. Restore dùng lock files của repository.

## Phạm vi thay đổi

FluentMigrator `DefaultDB` sở hữu `dbo.Organizations`, `dbo.Tenants` và `dbo.TenantMemberships`. Organization và tenant là platform catalog. Membership thuộc tenant, tham chiếu khóa global `dbo.Users.UserId`. FK chặn xóa user đang có membership. Administration hiện đã ánh xạ lỗi xung đột FK khi xóa user sang `UserInUse`.

Migration giữ mô hình hiện tại của Warehouse, auth, permission, routes và `/api/v1`. Catalog được tạo rỗng, dữ liệu kiểm thử do `ApiFixture` tạo trong database riêng. Rollback binary giữ catalog để bảo toàn dữ liệu. Chi tiết khóa, audit và phạm vi unique nằm trong [ADR-001](../../tenancy/ADR-001-shared-database.md).

## Tái lập

Chạy từ thư mục gốc repo. `SAPI_SQL_TEST_CONNECTION` trỏ đến SQL Server dành cho kiểm thử với quyền tạo và hủy database synthetic.

```powershell
$artifactDir = Join-Path $env:TEMP 'mtsd-01a-build'
dotnet build SerenityApi.slnx --artifacts-path $artifactDir -p:RestoreLockedMode=true
$testDll = Join-Path $artifactDir 'bin/SerenityApi.IntegrationTests/debug/SerenityApi.IntegrationTests.dll'
dotnet $testDll -class SerenityApi.IntegrationTests.TenantCatalogSqlTests -class SerenityApi.IntegrationTests.BootstrapTests -showLiveOutput -noColor
```

Build thành công với 0 lỗi và 0 cảnh báo. Hai test chạy đạt, 0 skip. Test bootstrap đối chiếu chính xác các version đã chạy, kiểm tra `/health/live` và các route baseline vẫn đóng trong profile mặc định.

## Kết quả SQL

Insert ban đầu để SQL tự điền `IsActive = 0`, `SecurityRevision = 0` và `InsertDate` UTC. Test đặt `IsActive = 1` cho fixture bằng SQL, rồi đối chiếu hai tenant cùng mã ở hai organization và bốn membership mong đợi của ba user A-only, B-only và A+B. Các lần ghi hoặc xóa không hợp lệ trả về các mã SQL dưới đây. Sau khi khởi động lại host, phép join catalog và global users trả về đúng cả bốn cặp membership.

| SQL error | Constraint | Thao tác bị từ chối |
| --- | --- | --- |
| 2627 | `UQ_Organizations_Code` | Mã organization trùng |
| 2627 | `UQ_Tenants_OrganizationId_Code` | Mã tenant trùng trong cùng organization |
| 2627 | `PK_Tenants` | Tenant ID trùng dù mã khác |
| 2627 | `PK_TenantMemberships` | Cặp tenant–user trùng |
| 547 | `FK_Tenants_Organizations` | Tenant tham chiếu organization không tồn tại, hoặc xóa organization còn tenant |
| 547 | `FK_TenantMemberships_Tenants` | Membership tham chiếu tenant không tồn tại, hoặc xóa tenant còn membership |
| 547 | `FK_TenantMemberships_Users` | Membership tham chiếu user không tồn tại, hoặc xóa user còn membership |
| 547 | `CK_Tenants_SecurityRevision`, `CK_TenantMemberships_SecurityRevision` | Revision âm |

Kết quả chỉ bao phủ integrity của catalog và bootstrap. Authority, token, grants, cache, dữ liệu nghiệp vụ theo tenant, rehearsal nâng cấp và activation production thuộc các increment sau. CI cần được đối chiếu với run của PR đúng SHA. [Acceptance matrix](../../tenancy/acceptance.md).

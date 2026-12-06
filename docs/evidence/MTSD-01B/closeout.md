# MTSD-01B — Warehouse upgrade rehearsal

**LOCAL_VERIFIED — PREPARE ONLY.** Hai test MTSD-01B chạy đạt trên SQL Server thật. Bằng chứng bao phủ phần preparation của MT-DB-04 và MT-DB-05. Trạng thái cutover đầy đủ của hai ID này là **NOT_VERIFIED**. [Acceptance matrix](../../tenancy/acceptance.md).

- Repo đích `chung6a8m/serenity-api-multi-tenant-shared-database`, nhánh `codex/mtsd-01b-upgrade-rehearsal`.
- Source đã kiểm `903d3eb74e9db705a8f0a3e52bd8f65361d965a6`, base `f34b9a0b7e9f09c3b00242666ba1877dff9f7907`, nguồn pin `288a1c714e9f9d206705ef6227654c017e6a33fd`.
- Ngày 2026-12-06 (Asia/Bangkok). Windows x64 `10.0.26300`, SQL Server Developer x64 `14.0.2150.2`, .NET SDK `10.0.404` và runtime `10.0.15`. Host Development sử dụng TestServer và proof client PKCE với SQL synthetic. Restore chạy riêng tại cùng máy SQL Server với quyền đọc/xóa backup synthetic.

## Tái lập

Đặt `SAPI_SQL_TEST_CONNECTION` trỏ vào SQL Server synthetic có quyền tạo/xóa/backup/restore database. Test explicit cần SQL Server và test runner cùng máy, cùng quyền truy cập thư mục backup.

```powershell
$artifactDir = Join-Path $env:TEMP 'mtsd-01b-final'
dotnet build SerenityApi.slnx --artifacts-path $artifactDir -p:RestoreLockedMode=true
$testDll = Join-Path $artifactDir 'bin/SerenityApi.IntegrationTests/debug/SerenityApi.IntegrationTests.dll'
dotnet $testDll -class SerenityApi.IntegrationTests.WarehouseTenantPreparationTests -explicit on -showLiveOutput -noColor
dotnet $testDll -noColor
```

Build trả 0 lỗi và 0 cảnh báo. Lệnh có `-explicit on` chạy 2 test đạt, 0 skip. Test restore vẫn là explicit trong suite mặc định.

## Kết quả trên SQL Server

| Kiểm chứng | Kết quả quan sát |
| --- | --- |
| MT-DB-05 preparation | Bắt đầu ở migration MTSD-01A, tạo Warehouse bằng bearer qua API v1. Sau nâng cấp, SQL xác nhận `TenantId` là `uniqueidentifier NULL` không default, dữ liệu cũ vẫn khớp snapshot. Create/Update qua API vẫn trả 200 trước và sau rehearsal backfill. Duplicate Code sau backfill trả 409. Update giữ tenant đã gán và tiếp tục đổi Version. Create legacy mới để TenantId NULL. |
| MT-DB-04 backfill rehearsal | Preview 2 dòng chưa gán, apply ghi đúng 2 dòng vào tenant duyệt, zero NULL/orphan tại thời điểm commit. SHA-256 legacy trước và sau đều là `7FDE443C541FB2CFB367EF587AC3AA1E36B56A0EC9BD8849080EBC0A3EFB1B0C`. Lặp cùng receipt trên snapshot tĩnh cập nhật 0 dòng. Tenant fixture thứ hai chỉ dùng để kiểm guard. |
| MT-DB-04 restore rehearsal | `BACKUP WITH COPY_ONLY, CHECKSUM`, `RESTORE VERIFYONLY WITH CHECKSUM`, restore với `MOVE`, và `DBCC CHECKDB` hoàn tất. Bản restore có migration cuối `20261206120000`, schema trước khi có cột `TenantId`, đúng 1 dòng và cùng SHA-256 với snapshot `5A26899E783C8FED5F8CF622562D43D9F5EC48180C957D1C32A1606A5708D359`. |

| Đối chứng âm | Oracle thực |
| --- | --- |
| Phiên transaction đã mở, hoặc implicit transactions | Error 50000; transaction của caller vẫn committable, nhánh implicit không để lại transaction. |
| Database sai, tenant thiếu hoặc chạy apply khi database chưa restricted | Errors 51101, 51103, 51104; snapshot và số assignment giữ nguyên. |
| Owner mồ côi, tenant mồ côi hoặc assignment thuộc tenant khác | Errors 51105, 51106, 51107; dữ liệu kiểm thử giữ nguyên sau mỗi lần bị từ chối. |
| Receipt dùng tenant khác, count sai hoặc approval checksum sai | Error 51108; dữ liệu giữ nguyên. |
| Trigger synthetic thay đổi Note khi backfill | Error 51110; SQL rollback cả tenant assignment lẫn thay đổi Note. |

OpenAPI export khớp byte với contract v1 đã commit (SHA-256 `212F8868D9747F66D021C97DAB1B8750CD1E5A13146A94C8488AA938E7C66A0E`). .NET SDK 35/35, TypeScript SDK 30/30, web probe 4/4 và contract tooling 6/6.

Warehouse tiếp tục single-tenant. Evidence này chỉ bao phủ database synthetic và profile đã kiểm. MTSD-03B sẽ kiểm cutover đồng bộ handler + constraints. Kiểm chứng vận hành production và activation tenant thứ hai thuộc MTSD-06. [Runbook và thiết kế role/grant/index](../../tenancy/upgrade-rehearsal.md).

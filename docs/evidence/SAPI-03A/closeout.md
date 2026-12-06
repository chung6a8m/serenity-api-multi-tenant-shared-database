# SAPI-03A — Warehouse CRUD

Kết quả trên nhánh `codex/sapi-03a` là **VERIFIED · LOCAL_VERIFIED**. Source đã kiểm chứng là `19a93e65e836ee9a02e549d1cf371938e3019011` trên baseline `0d887636afbb411205ebf0d4a8e5ab9dd11040c4`. Thời điểm chạy suite cuối là 05/12/2026 lúc 01:06–01:08, Asia/Bangkok. Hồ sơ này được thêm sau khi chạy, với thay đổi Markdown trong commit riêng.

Bộ CRUD dùng async handlers của Serenity, Row assignment tracking và `IUnitOfWork`. Ứng dụng mở rộng registry để bỏ behavior upload khi storage đang đóng, và xác nhận commit trước khi trả thành công. Số bản vá Serenity core là **0**. [Contract](../../contracts/api-contract.md) · [Hướng dẫn migration](../../operations/bootstrap.md#nâng-cấp-warehouse-lên-sapi-03a)

## Kết quả nghiệm thu

| Mã | Bằng chứng đã chạy trên SQL Server và TestServer | Kết quả |
| --- | --- | --- |
| ACC-WH-001 | Tạo, danh sách, truy xuất, cập nhật từng trường và xóa. Kiểm tra GUID, phiên bản, mặc định, độ dài, chuỗi rỗng, bỏ trống thuộc tính và `Note: null` tới SQL. OpenAPI xác nhận payload thực tế. | PASS · LOCAL_VERIFIED |
| ACC-WH-002 | Hai user gọi List/Retrieve/Lookup/Update/Delete với bản ghi riêng. Scope và quyền đọc/ghi được kiểm độc lập. DTO từ chối gán ID, owner, audit và trường ngoài hợp đồng. Kiểm kê vẫn đóng file/upload/export. | PASS · LOCAL_VERIFIED |
| ACC-WH-003 | Behavior kiểm thử ghi vào bảng phụ trong cùng UoW. Lỗi constraint và lỗi validation để lại cả hai bảng nguyên trạng. Ca SQL rollback sau khi handler ghi trả 500 và SQL xác nhận không còn bản ghi. | PASS · LOCAL_VERIFIED |
| ACC-WH-004 | Hai yêu cầu thực cùng qua barrier trước handler. Code trùng và lần sửa thứ hai từ cùng phiên bản đều trả 409 đúng mã. SDK .NET gửi mỗi lệnh Create/Update/Delete đúng một lần khi mất phản hồi sau commit. Trạng thái được đối chiếu bằng thao tác đọc. | PASS · LOCAL_VERIFIED |
| ACC-REVOKE-012 | Revoke từng family và revoke-all commit tại barrier trước guard. Create bị chặn bằng 401 và không ghi SQL. Theo thứ tự còn lại, hai phép thử XLOCK xác nhận khóa tài khoản và family được giữ trước commit. Hàng đã commit còn tồn tại sau revoke và lần ghi kế tiếp bị chặn. | PASS · LOCAL_VERIFIED |
| ACC-MUTATION-005 | Các kiểm thử black-box về record scope và CSRF chạy trên cấu hình phát hành. Phép thử mutation riêng cho dòng dùng chung SAPI-02A/03A vẫn chưa có kết quả. | NOT_VERIFIED |

Các fixture chính gồm [WarehouseWriteTests](../../../tests/SerenityApi.IntegrationTests/WarehouseWriteTests.cs), [WarehouseWriteUpgradeTests](../../../tests/SerenityApi.IntegrationTests/WarehouseWriteUpgradeTests.cs), [Warehouse revocation](../../../tests/SerenityApi.IntegrationTests/RefreshLifecycleTests.WarehouseRevocation.cs) và [OpenApiContractTests](../../../tests/SerenityApi.IntegrationTests/OpenApiContractTests.cs).

## Tái lập

Môi trường local dùng Windows 11 x64 (build 26300), .NET SDK 10.0.404, Serenity 10.12.0, OpenIddict 7.10.1, Node.js 26.13.1 và SQL Server Developer 14.0.2150.2. Fixture tạo database synthetic qua Windows Integrated Security. Database nâng cấp từ migration 02C ghi nhận owner cũ, ghi `IsActive = true` và phiên bản GUID riêng, giữ audit cũ trống. Migration hiện hành là `20261205100000`.

```powershell
dotnet tool restore
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
$env:SAPI_SQL_TEST_CONNECTION = 'Server=tcp:localhost,1433;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --no-progress
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-restore --no-build -- --no-progress
npm --prefix clients/typescript-sdk test
node --test scripts/api-contract.test.mjs
node scripts/api-contract.mjs check
node scripts/sdk-fixture.mjs check
dotnet src/SerenityApi.Web/bin/Debug/net10.0/SerenityApi.Web.dll --export-openapi artifacts/sapi03a-final/api-v1.openapi.json --environment Development --Authentication:EnableProofClient=true
```

Build sạch với 0 warning, 0 error. SQL/TestServer **186/186**, SDK .NET **18/18**, SDK TypeScript **20/20** và tooling **6/6**, tất cả 0 skip. Hai probe hiện có build thành công. OpenAPI xuất từ host khớp từng byte với [snapshot 1.2.0](../../contracts/api-v1.openapi.json), SHA-256 `375d92e7da0bde65774326110dc4f8ac32535d449e2f74a94b879251cc2f8b9d`. So sánh với 1.1.0 khớp [transition đã ghi](../../contracts/api-v1.transitions.json).

Log local trong `artifacts/sapi03a-final/` trên máy kiểm chứng, ngoài Git.

| Tệp | SHA-256 |
| --- | --- |
| `build.txt` | `4a724e53421f3fe3b7a889645200379fd5a35e7a3e587a6b48b3cdeef6eac187` |
| `integration.txt` | `433bbd845831ffb4cf21742f82d45deb7683ef39e7b7fc2c0ae78a781540ac42` |
| `dotnet-sdk.txt` | `698997add422989a3ed75e1245a2ab5020d0d2e0ef27971b04c3f5f826d15be0` |
| `typescript-sdk.txt` | `cbcbebb9296dcc1f437ad1ed178370da834d308dd4187459b885d8d3ef0a1954` |
| `tooling.txt` | `177e6e957813f35712176dcacaeb9bedccde65e9c1fab24c364e4075bb3aa67a` |

## Giới hạn

Các ca khóa chứng minh thứ tự commit với phiên và revision tài khoản. Thay đổi role hoặc permission được áp dụng cho request mới theo chính sách snapshot hiện có. Uniqueness có phạm vi toàn bảng và thông báo Code không khả dụng. Delete xóa vật lý. Sau khi mất phản hồi, client đối chiếu trạng thái trước khi cân nhắc gửi lệnh mới.

Luồng CRUD xuyên suốt qua web và .NET nằm ở SAPI-03B. Main CI và trạng thái CLOSED cần kết quả trên source tích hợp. [Acceptance matrix](../../verification/acceptance-matrix.md#9-lát-cắt-warehouse-và-client-hoàn-chỉnh) · [Roadmap](../../roadmap/increments.md#sapi-03a--warehouse-crud-hoàn-chỉnh)

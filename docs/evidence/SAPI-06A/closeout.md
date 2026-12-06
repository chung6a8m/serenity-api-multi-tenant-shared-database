# SAPI-06A — Operation capabilities trong /me

`LOCAL_VERIFIED` ngày 05/12/2026 ICT trên source `0ac6bc49c5065d03b26de87de37ab05455ba34d1`, nhánh `codex/me-operation-capabilities`. Windows x64 10.0.26300, .NET SDK 10.0.404, runtime 10.0.15, Node 26.13.1, Chrome 158.0.8127.108 và SQL Server 14.0.2150.2 với Integrated Security. Test fixture và Kestrel dùng SQL synthetic riêng.

- Scope/permission matrix `WarehouseCreate` và quyền reads khớp response của endpoint. Cùng token mất `WarehouseList` sau commit đổi quyền và endpoint trả 403. Một caller có `WarehouseRetrieve` vẫn nhận 404 khi truy cập record ngoài phạm vi.
- SQL barrier sau bearer authentication xác nhận `/me` trả 401/no-store nếu registration đổi trước action. Proxy fixture xác nhận `Operations` và `Permissions` không bị chia sẻ qua cache giữa users.
- Catalog có đúng mười ID trùng OpenAPI. Host export kiểm policy names và Serenity service permission metadata của Warehouse. Snapshot contract `1.3.0` byte-match và transition chỉ bổ sung field `Operations` bắt buộc.
- DTO .NET 1.2 đọc được ba trường cũ trên host mới. SDK .NET và TypeScript từ chối response host cũ thiếu `Operations`. Triển khai host trước khi nâng SDK. Consumer kiểm schema đóng cần chuyển phiên bản. [Hướng dẫn tích hợp](../../contracts/client-integration.md#nâng-cấp-profile-lên-contract-13)

```powershell
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-restore --no-build
node --test scripts/api-contract.test.mjs
node scripts/api-contract.mjs check
node scripts/sdk-fixture.mjs check
npm --prefix clients/typescript-sdk test
npm --prefix clients/web-probe test
node scripts/managed-client-proof.mjs (Join-Path $env:TEMP 'sapi-00b-playwright/node_modules/playwright-core')
```

Integration 227 PASS, 0 FAIL, 1 bài restore explicit baseline được lọc. .NET SDK 29/29, TypeScript SDK 22/22, web probe 4/4 và contract tooling 6/6. Managed Web/Native process proof đạt trên cùng host. Evidence về admin scopes và admin operation IDs thuộc các increment 07 khi mở routes tương ứng.

# SAPI-07C — Roles và user membership

`LOCAL_VERIFIED` ngày 05/12/2026 ICT trên source `4842c8b5284e27bfdf912e11abc1cfdec805badb`, nhánh `codex/administration-roles`. Windows x64 10.0.26300, .NET SDK 10.0.404, runtime 10.0.15, Node 26.13.1, Chrome 158.0.8127.108 và SQL Server 14.0.2150.2 với Integrated Security.

- Role Create trim tên, từ chối trùng khác hoa thường. Role Update kiểm virtual role implication trước khi rename và trả Version mới. Constraint tên được áp dụng tại migration SAPI-07A cùng Version backfill để schema sẵn trước khi mở commands.
- UserRole.Update thay toàn bộ tập theo UserVersion, từ chối Version cũ, và mảng rỗng xóa membership. Race Role Delete và UserRole Update chỉ cho một thứ tự commit hợp lệ.
- Cả hai SDK đọc đủ 1.000 role IDs rồi thay thế sang owner khác, kiểm Version và toàn bộ tập sau write qua SQL thật. TypeScript đi qua managed Kestrel, .NET dùng SQL integration host.
- Contract 1.6.0 byte-match OpenAPI host export và transition thêm bốn routes. [API roles và membership](../../contracts/administration-api.md#roles-và-membership)

```powershell
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-build --no-restore -- --filter-class '*AdministrationRoleTests'
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-build --no-restore
npm --prefix clients/typescript-sdk test
node scripts/managed-client-host-proof.mjs (Join-Path $env:TEMP 'sapi-00b-playwright/node_modules/playwright-core') --admin-roles
```

Role suite 2/2. .NET SDK 30/30, TypeScript 23/23. Browser và managed SDK runner trả PASS.

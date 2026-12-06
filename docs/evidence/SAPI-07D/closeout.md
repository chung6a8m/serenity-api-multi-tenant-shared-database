# SAPI-07D — Permission replacement và target effective reads

`LOCAL_VERIFIED` ngày 05/12/2026 ICT trên source `f8ae86926b25c1014f6cdf3824891c2b08bdd742`, nhánh `codex/administration-permissions`. Windows x64 10.0.26300, .NET SDK 10.0.404, runtime 10.0.15, Node 26.13.1, Chrome 158.0.8127.108 và SQL Server 14.0.2150.2 với Integrated Security.

- Scope/target guard, expected Version và upstream grant validator áp dụng cho full-set transactions. Test phá INSERT xác nhận rollback tập cũ và Owner Version. Hai editors cùng Version nhận một thành công và một 409.
- Role grant/direct deny/inherit đổi `/me` và Warehouse response với cùng bearer. Direct implied grant của fixture ghi đè explicit deny theo source pin, expansion một cấp. Các truy vấn A/B/A không làm quyền target nhiễm quyền caller. Target inactive trả mảng rỗng.
- Cả hai SDK đọc và gửi lại 1.000 keys Unicode cho cả user overrides và role grants. Payload escaped vượt 64 KiB và nằm trong 1 MiB. Tập cũ giữ Version khi giữ nguyên và được phép bỏ key cũ. Thêm lại key retired trả `PermissionNotListed`.
- Host OpenAPI 1.7.0 byte-match. Snapshot transition thêm hai write routes và một Effective. [Hợp đồng permission](../../contracts/administration-api.md#quyền-trực-tiếp-quyền-role-và-effective)

```powershell
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-class '*AdministrationPermission*'
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-restore --no-build
npm --prefix clients/typescript-sdk test
node scripts/managed-client-host-proof.mjs (Join-Path $env:TEMP 'sapi-00b-playwright/node_modules/playwright-core') --admin-permissions
```

Permission suite 3/3, .NET SDK 30/30, TypeScript 23/23, contract tooling 6/6. Browser và managed SDK runner trả PASS.

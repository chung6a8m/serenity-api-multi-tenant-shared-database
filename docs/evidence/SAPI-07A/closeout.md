# SAPI-07A — Admin reads và root bootstrap

`LOCAL_VERIFIED` ngày 05/12/2026 ICT trên source `3330a09262945d3bad473eba12fbac9864ebe9e9`, nhánh `codex/administration-reads`. Windows x64 10.0.26300, .NET SDK 10.0.404, runtime 10.0.15, Node 26.13.1, Chrome 158.0.8127.108 và SQL Server 14.0.2150.2 với Integrated Security. SQL fixtures và Kestrel dùng database synthetic riêng.

- Managed process test xác nhận readiness 503 trước khi root sẵn, provision bằng stdin từ fixture, apply lần hai giữ credential và readiness phục hồi. Client Native chỉ xin administration scope, login/refresh thành công và gọi `/me`, User/List qua TypeScript SDK. Warehouse từ chối cùng token vì thiếu scope.
- .NET SDK đọc User/Role an toàn và toàn bộ association set 1000 permission overrides có Unicode. Tập 1001 trả `409 AssociationSetTooLarge`. User/role projections giữ Version và từ chối sort/field credential.
- Migration từ baseline backfill Version cho User/Role. Rehash đổi UserVersion và giữ SecurityRevision. Membership và permission SQL writes đổi Version của owner. Biên regression RolePermission giữ đúng một lần tăng PermissionGeneration sau khi loại update chỉ trên RoleVersion khỏi trigger cũ.
- Upstream validator dùng app provider với cấu hình tier rõ ràng. Test actor delegated bị từ chối khi target inactive vẫn có permission nhạy cảm. Target evaluation giữ nguyên caller.
- Host export contract 1.4.0 byte-match snapshot. Model và clients dùng generator hiện có. [.NET và Web contract](../../contracts/administration-api.md)

```powershell
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-build --no-restore -- --filter-class '*Administration*'
node scripts/managed-client-host-proof.mjs (Join-Path $env:TEMP 'sapi-00b-playwright/node_modules/playwright-core') --admin-read
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-build --no-restore
npm --prefix clients/typescript-sdk test
npm --prefix clients/web-probe test
```

Integration 232 PASS, 0 FAIL, 1 bài restore explicit baseline được lọc. .NET SDK 29/29, TypeScript SDK 22/22, web probe 4/4. TypeScript process proof đi qua Kestrel HTTPS và SQL local. Round-trip List→Update và kiểm các lệnh mutation thuộc các increment 07B–07D khi routes được mở.

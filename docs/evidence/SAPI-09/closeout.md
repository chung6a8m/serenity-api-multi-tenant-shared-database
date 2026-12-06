# Closeout SAPI-09 — Permission Tree Catalog API/SDK

| Thuộc tính | Giá trị |
| --- | --- |
| Baseline | `origin/main` `3c90e99e612cc4658b25aa5eb8d1813ed8c04618` sau PR tài liệu #36 |
| Source code kiểm chứng | `bc35fd16c5caedbb58392881e21a274b7deef42b` |
| PR | [#37](https://github.com/chung6a8m/serenity-api/pull/37), draft |
| Nhánh | `codex/sapi-09-permission-tree` → `main` |
| Trạng thái | IMPLEMENTED · LOCAL_VERIFIED và CI_VERIFIED theo phạm vi bên dưới |
| Thời gian | 06/12/2026, Asia/Bangkok (UTC+07:00) |
| Contract | OpenAPI 3.1, SDK TypeScript và .NET 1.9.0 |
| Liên kết | [Roadmap](../../roadmap/permission-tree.md) · [Contract](../../contracts/permission-tree-api.md) · [Acceptance](../../verification/permission-tree-acceptance.md) |

Tree lấy catalog không phân trang từ Serenity `IPermissionKeyLister`. Mỗi leaf dùng metadata chung với `Permission/List`; `CanGrant` được tính theo caller hiện tại. Group đuôi `:` chỉ biểu diễn hierarchy. Endpoint, schema và SDK dùng cùng recursive DTO. Cây sâu được kiểm bằng key synthetic hợp lệ dài 100 ký tự, qua TestServer đến SDK .NET.

## Acceptance

| ID | Kết quả | Quan sát và test |
| --- | --- | --- |
| ACC-PTREE-001 | PASS · LOCAL_VERIFIED | `TreeMatchesTheEntireFlatCatalogAndReevaluatesGrantabilityForEachBearer` xác nhận bốn leaf Warehouse và hai leaf Administration theo đăng ký Serenity. |
| ACC-PTREE-002 | PASS · LOCAL_VERIFIED | Cùng test đối chiếu unpaged lister và tất cả trang `Permission/List` với `Take=2` cho cả A/B. So từng key và metadata. |
| ACC-PTREE-003 | PASS · LOCAL_VERIFIED | `GroupsAndLeavesHaveSeparateKeysAndOrdinalOrder` và `DeepCatalogUsesCurrentCultureAndOnlyDirectSerenityImplications` kiểm collision `A:B` / `A:B:`, marker, duplicate/case, nhóm lồng nhiều cấp. `EmptyCatalogHasNoRoots` kiểm catalog rỗng. |
| ACC-PTREE-004 | PASS · LOCAL_VERIFIED | `ReadTree` kiểm đúng sáu field PascalCase, array rỗng và thứ tự ordinal tại mỗi cấp. `OpenApiContractTests` validate payload thật bằng schema. |
| ACC-PTREE-005 | PASS · LOCAL_VERIFIED | Fixture localization chạy en → fr → en. Group và leaf đổi title theo culture, leaf khớp flat list. Thiếu bản dịch dùng segment cho group và key cho leaf. |
| ACC-PTREE-006 | PASS · LOCAL_VERIFIED | Fixture Serenity metadata `P:Grant → P:Read → P:Delete` xác nhận Tree chỉ trả direct edge. Evaluator thực trả Grant và Read khi target có Grant. |
| ACC-PTREE-007 | PASS · LOCAL_VERIFIED | SQL/TestServer xác nhận A/B/A. Sau `UserPermission/Update` commit, B dùng cùng bearer và thấy ngay grant mới. |
| ACC-PTREE-008 | PASS · LOCAL_VERIFIED | `TreeUsesTheStrictAdministrationHttpBoundary`, capability matrix và hai managed consumer kiểm anonymous, cookie, bearer sai/đúng, thiếu scope/quyền và tài khoản bị vô hiệu hóa. `revoke-all` thu hồi bearer đã dùng để đọc Tree. |
| ACC-PTREE-009 | PASS · LOCAL_VERIFIED | `{}` và đúng 65.536 byte trả 200; malformed/null/array/unknown/empty trả 400; vượt giới hạn 413, media type 415, GET trả 405 với `Allow: POST`. Tất cả các response trong fixture đều có no-store. [HTTP receipts](permission-tree-http.json) |
| ACC-PTREE-010 | PASS · LOCAL_VERIFIED | `FullReplacementPreservesRetiredAssignmentsUntilAnAuthorizedVersionedRemoval` kiểm role-derived, effective, Version và audit. Full replacement giữ key retired và Version, thêm mới group hoặc key unlisted bị chặn. Gỡ có chủ ý cần grant/role-source guard và Version hiện hành. Hồi quy Grant/Deny/Inherit chạy trong `RoleGrantDirectDenyAndInheritAreVisibleWithTheSameBearer`. |
| ACC-PTREE-011 | PASS · LOCAL_VERIFIED | Capability matrix đối chiếu tám caller profile. Cùng bearer B đối chiếu `/me` với Tree trước/sau khi mất `Administration:Security`. Sau revoke, cả hai route trả 401. [Capability receipts](permission-tree-capabilities.json) |
| ACC-PTREE-012 | PASS · LOCAL_VERIFIED | Host export trùng snapshot. Comparator chỉ báo path mới và ba schema mới. Test OpenAPI đối chiếu danh sách operation ID, HTTP và các schema. |
| ACC-PTREE-013 | PASS · LOCAL_VERIFIED | SDK cases đọc payload ba cấp. SQL/TestServer và SDK .NET đọc 48 nhóm trước leaf. Hai consumer từ npm/NuGet package gọi Tree và RolePermission/List qua managed Kestrel HTTPS. |
| ACC-PTREE-014 | PASS · LOCAL_VERIFIED + CI_VERIFIED | `EndpointInventoryTests` kiểm kê route và DynamicData/DynJS 404. Diff không có patch Serenity core, migration, package Pro hoặc thay đổi writer. Bộ regression SQL pass ở local và CI. |

## Môi trường và lệnh

Windows x64 build 26300, .NET SDK 10.0.404 và .NET/ASP.NET Core 10.0.15, Node 26.13.1, Serenity 10.12.0, OpenIddict 7.10.1. SQL Server 2017 Developer `14.0.2150.2`, collation `SQL_Latin1_General_CP1_CI_AS`, database synthetic riêng cho mỗi fixture. Managed runner dùng Chrome 158.0.8127.108. Scope, lifetime và CSRF theo profile có sẵn của repository. Boundary Tree dùng giới hạn Administration 64 KiB. Giới hạn JSON depth 256 chỉ áp dụng cho response Tree ở host và .NET SDK.

```powershell
dotnet tool restore
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
dotnet src/SerenityApi.Web/bin/Debug/net10.0/SerenityApi.Web.dll --export-openapi artifacts/SAPI-09/final.json --environment Development --Authentication:EnableProofClient=true
node scripts/api-contract.mjs compare artifacts/SAPI-09/baseline.json artifacts/SAPI-09/final.json docs/contracts/api-v1.transitions.json
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-restore --no-build
node --test scripts/api-contract.test.mjs
node scripts/api-contract.mjs check
node scripts/sdk-fixture.mjs check
npm --prefix clients/typescript-sdk ci --ignore-scripts
npm --prefix clients/typescript-sdk test
npm --prefix clients/web-probe ci --ignore-scripts
npm --prefix clients/web-probe run build
npm --prefix clients/web-probe test
node scripts/administration-client-proof.mjs clients/web-probe/node_modules/playwright-core
```

Đặt `SAPI_SQL_TEST_CONNECTION` theo [runbook SQL synthetic](../../operations/bootstrap.md). Đặt `SAPI_CAPABILITY_MATRIX_DIR` thành đường dẫn tuyệt đối `artifacts/SAPI-09` để xuất HTTP receipt và capability matrix. Dùng cùng lệnh host export trên baseline để tạo `baseline.json`. Baseline SHA-256 `2fddb6cffb2df813da373071bc1a9d491e83071f58cf439d7ec8cba4b5512f38`, candidate `136d1075d050b9df9fdbcc97106bf1a6fb6dd07996161453f8c090a024630439`. Sau khi bỏ các phần bổ sung và đưa version về 1.8.0, hai bản JSON bằng nhau về cấu trúc. Receipt `openapi-existing-contract.log`.

## Kết quả và giới hạn

- Build sạch 0 warning/error. SQL/TestServer 302 PASS, 0 FAIL, 1 explicit skip trên 303 ca. .NET SDK 31/31, TypeScript SDK 25/25, web probe 4/4, tooling contract 6/6. Hai consumer đóng gói pass qua Kestrel HTTPS.
- Ca explicit skip là `RestoredSnapshotRequiresOfflineInvalidationBeforeReopeningTraffic`. Ca này giữ chế độ chạy riêng của suite hiện hành.
- Review độc lập phát hiện giới hạn JSON mặc định. Fixture key 100 ký tự tái hiện HTTP 500 trước khi nâng depth và pass qua SDK .NET sau sửa. Raw `red-deep-tree.log` và `green-deep-tree.log` ở `artifacts/SAPI-09/`.
- Dữ liệu trong [HTTP receipt](permission-tree-http.json) chỉ gồm request fixture và các trường response đã chọn. Authorization header, cookie và token không được ghi. [Manifest SHA-256](local-receipts.sha256).
- CI trên Ubuntu 24.04 dùng SQL Server 2022 Developer `16.0.4305.5` từ image pin `sha256:cf8f0ab2ebe61feec2eed2629061a07d247f791c2a8ddda74a4ac9f06a291718`. SQL/TestServer 302 PASS, 0 FAIL, 1 explicit skip. .NET SDK 31/31, TypeScript SDK 25/25 và web probe 4/4. Host export trùng SHA-256 với bản local. [CI run 47600586223 và artifact sapi-bootstrap](https://github.com/chung6a8m/serenity-api/actions/runs/47600586223#artifacts).
- CI checkout merge ref `db06ac449dc4cf08326dfe12acffc585fa4e4a15` của PR #37. Git tree `1fe7d3c84ed71449bead2b6535775eb81fff1654` trùng với source `bc35fd1`. Commit closeout chỉ thêm tài liệu và receipts. Artifact CI giữ 14 ngày. Ca consumer Kestrel/Chrome được xác nhận ở local.
- Production rollout và topology production nằm ngoài phạm vi của lượt kiểm chứng này.

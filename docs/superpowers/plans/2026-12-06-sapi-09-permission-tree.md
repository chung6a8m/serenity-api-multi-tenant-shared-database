# SAPI-09 — Codex implementation plan: Permission Tree Catalog

> **Dành cho Codex.** Trước khi sửa, đọc `AGENTS.md`, `README.md`, [ADR-005](../../decisions/ADR-005-permission-tree-catalog.md), [roadmap](../../roadmap/permission-tree.md), [contract](../../contracts/permission-tree-api.md), [acceptance](../../verification/permission-tree-acceptance.md), `docs/decisions/owner-decisions.md` và source mới. **Đây là plan, không phải bằng chứng code đã chạy.**

**Goal:** Endpoint `POST /api/v1/Administration/Permission/Tree`, OpenAPI, `/me` và independent TS/.NET SDK; 0 patch Serenity core; preserve flat `Permission/List` + User/Role grants. **Status: NOT_STARTED / NOT_VERIFIED**.

**Baseline đọc nguồn:** `main 8023ac8b7e756367bd0aca7aef528f72b8f6e87d` (06/12/2026). Khi triển khai phải checkout **main HEAD mới nhất sau merge docs PR**, không hard-reset lại mốc tham khảo, không ghi đè changes. Một **PR code độc lập**, không tự merge.

## Global constraints

- Không thay `WarehousePermissionKeys` để giả lập cây; không sửa core/Serene source, không Pro, migration, permission DB mới hoặc generic query/DSL.
- `Permission/List`, User/Role reads/writes, `UserPermission/Effective`, `/me` hiện có, SQL generation, JWT/refresh/revocation giữ semantics; chỉ additive operation mới.
- Không bật `AddDynamicScripts`/`UseDynamicScripts`, không mở `/DynamicData`/`/DynJS.axd`. Không dùng `@serenity-is/corelib` trong SDK.
- Group là presentation-only, không là grant; `Implies` không là hierarchy, `CanGrant` chỉ actor-specific `GetDenial` hint (không bao gồm elevation/write scope/target/version); server vẫn quyết định mọi write.
- `UserPermission/Update` và `RolePermission/Update` là **full replacement**: phải reconcile Tree với complete association set; giữ key retired nếu không có yêu cầu gỡ rõ ràng, không vô tình revoke vì Tree không hiển thị key.
- JSON PascalCase/strict, no-store, bearer + `administration.read` + `Administration:Security`, existing CSRF/CORS/error behavior. Không cache response theo caller/culture.
- Viết tests trước code, giữ oracle cũ, không ghi secret/bearer/raw user production data vào evidence.

## Discovery checklist

- [ ] Exact main SHA/branch cleanliness, dependency pins, `AGENTS.md`; xem `Modules/Warehouse/WarehousePermissionKeys.cs`/`WarehouseRow.cs`/`WarehouseEndpoint.cs`, `Modules/Administration/AdministrationPermissionKeys.cs`.
- [ ] Xem `Modules/Common/AppServices/PermissionKeyLister.cs`; `Modules/Administration/Api/AdministrationReader.cs`, `AdministrationReadEndpoint.cs`, `AdminReadContracts.cs`, `TargetPermissionEvaluator.cs`, `AdministrationPermissionWriter.cs`; tìm current `CanGrant`, `Title`, `Implies` và writer policy chính xác.
- [ ] Xem `Initialization/BootstrapServices.cs`, `ApiOpenApiDocument.cs`, `ApiOpenApiSchemas.cs`, `Authentication/ApiOperationCapabilities.cs`, `Authentication/MeController.cs`; `AdminJsonRequest` và HTTP boundary.
- [ ] Xem `AdministrationReadTests.cs`, `AdministrationPermissionTests.cs`, `OpenApiContractTests.cs`, `EndpointInventoryTests.cs`, SDK tests và scripts. Đối chiếu upstream Serene 10.12.0 `PermissionCheckEditor`/permission data scripts/role-user dialogs ở pinned commit `96f7432b8a8616bc545c010dcc47346d38a6c21b`.
- [ ] Chụp baseline OpenAPI+SDK+HTTP/CI có thể tái hiện, ghi rõ chưa kiểm nếu thiếu SQL.

## Task 1 — Tree builder/DTO với failing tests

**Gợi ý file** `Modules/Administration/Api/AdminPermissionTreeContracts.cs` (`AdminPermissionTreeRequest`, `AdminPermissionTreeNode`, `AdminPermissionTreeResponse`); `AdministrationPermissionTreeBuilder.cs` hoặc helper nhỏ trong `AdministrationReader`.

- [ ] Unit tests: bốn Warehouse keys, group cha/con, nested `A:B:Read`, collision `A:B` leaf và `A:B:` group, stable ordinal sort, group marker, duplicate/case handling, empty catalog.
- [ ] Dùng **unpaged** `IPermissionKeyLister.ListPermissionKeys(includeRoles:false)`; reuse `AdministrationReader` metadata hoặc tách helper dùng chung để Tree và flat list không lệch. No hardcode Warehouse keys trong implementation.
- [ ] Leaf title bằng `localizer.TryGet("Permission." + key) ?? key`; group title localizer/fallback; `Implies` từ `BasePermissionService.GetImplicitPermissions` ở **một cấp**; `CanGrant` qua `IPermissionGrantValidator.GetDenial` **mỗi request**. Group `CanGrant=false`, `Implies=[]`; leaf `Children=[]`.
- [ ] Không có role/user/target state trong Tree; retired keys không trong active catalog; không dùng cached per-actor output.

## Task 2 — Thin HTTP endpoint + security proof

**Files likely:** `AdministrationReadEndpoint.cs`, new contracts/builder, `BootstrapServices.cs` nếu DI cần.

- [ ] `[HttpPost("Permission/Tree"), AdminJsonRequest]`; request `{}` strict, response Roots recursive; kế thừa existing `AdministrationRead` authorization, `[ServiceAuthorize(PermissionKeys.Security)]`, `[ApiServiceErrors]`, CORS và antiforgery configuration.
- [ ] HTTP negative matrix 400/401/403/405/413/415 + 200, no-store; bearer+cookie/cookie-only, revoked session/account, managed client without admin scope; fail closed giống các admin read routes.
- [ ] Test `{}` thật qua Serenity binder. Nếu binder không nhận empty object, dùng adapter app-owned giữ contract; nếu không được, STOP/report, không đổi sang GET.
- [ ] No target database write/audit, no new unregistered routes; endpoint inventory DynamicData/DynJS vẫn 404.

## Task 3 — Metadata parity, caller safety, User/Role composition

- [ ] Cross-check **tất cả trang** `Permission/List` với Tree leaves: key/title/impllies/canGrant nhất quán cùng actor/culture; test synthetic multi-depth, missing text resource, implication chain (không transitive) và group markers.
- [ ] Với hai admin A/B cùng quyền đọc nhưng khác grant tier, A→B→A cho cùng request: `CanGrant` không rò cache. Sau commit thay role/permission, request mới cùng token thấy policy mới.
- [ ] Test `UserPermission/List` (Grant/Deny/Inherit), `ListRolePermissions`, `Effective`, `RolePermission/List` vẫn đúng; Tree không lấy grants của target và không biến group thành write key.
- [ ] Test historical retired key không tự thành leaf. Với cả User/Role, read complete associations + `Version` rồi full-replace không đổi; assert retired key được giữ, không phát audit mutation/không đổi Version. Tiếp đó chứng minh explicit removal cần grant/role-source guard + Version; thử add mới key retired và virtual group `Warehouse:` nhận `PermissionNotListed`, không đổi SQL. Không để client/SDK vô tình build replace payload chỉ từ Tree.

## Task 4 — /me, OpenAPI, SDK

**Likely:** `Authentication/ApiOperationCapabilities.cs`, `Initialization/ApiOpenApiDocument.cs`, `ApiOpenApiSchemas.cs`, `docs/contracts/api-v1.openapi.json` + `api-v1.transitions.json`, generated TS/C#.

- [ ] Thêm `AdminPermissionTree` với prerequisites `administration.read` + `Administration:Security` vào operation catalog; so `/me.Operations` và actual endpoint trên cùng caller, revoked/changed quyền.
- [ ] Thêm recursive `AdminPermissionTreeNode.Children` self-ref với 6 properties required, request empty object strict, response Roots. OpenAPI 3.1 must match actual PascalCase/HTTP statuses/headers.
- [ ] Host export → comparator/transition manifest → generated TS + C# via `scripts/api-contract.mjs` và `scripts/sdk-fixture.mjs`. Candidate contract `1.9.0` chỉ nếu comparator additive; **không hand-edit SDK** và không thay recursive type thành `object/any` để né build.
- [ ] TS/.NET SDK build/test, recursive depth ≥3 deserialization, một independent consumer probe gọi Tree + association, không corelib. Verify `ApiOperationCapabilities.PublishedIds` khớp OpenAPI operation IDs, existing Warehouse/Admin routes không breaking.

## Task 5 — Verification, evidence, PR

Lệnh gợi ý từ root (đối chiếu scripts mới nhất trước khi chạy):

```bash
dotnet tool restore
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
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
```

SQL synthetic dùng `SAPI_SQL_TEST_CONNECTION` từ secret environment; không đưa secret vào artifact. Export OpenAPI từ host theo `docs/operations/bootstrap.md`, thu receipts gồm command, env, SQL version, source SHA, status, raw HTTP đã che bearer, CI run URL và limitations.

- [ ] Tạo `docs/evidence/SAPI-09/closeout.md` theo template với `ACC-PTREE-001..014`, observed status, test names, receipts trên final code HEAD. Chỉ nâng `LOCAL_VERIFIED/CI_VERIFIED` khi proof tương ứng thực sự có.
- [ ] Sau khi code chạy, cập nhật `docs/contracts/administration-api.md`, `docs/contracts/permission-tree-api.md` (từ planned sang implemented), roadmap/index, OpenAPI/SDK versions, docs links và pull request evidence.
- [ ] Mở PR code độc lập base main mới nhất; không tự merge. Reviewer kiểm permission parity, A/B/A grantability, no-store, no DynamicData, compatibility + 0 patch.

## Stop/decision rules

STOP và báo reproduction nếu cần patch Serenity, mở dynamic scripts, thay permission engine, hoán đổi hierarchy với implications, cache `CanGrant` xuyên users, tự cấp group, thay contract cũ hoặc phải viết generic lookup/query router. Nếu thiếu SQL/CI, nộp `IMPLEMENTED_CANDIDATE` + blocker, không ghi VERIFIED.

## Prompt giao Codex

> Triển khai **SAPI-09 Permission Tree Catalog API/SDK** trên PR code độc lập từ main HEAD mới nhất sau docs PR. Đọc `AGENTS.md`, `docs/decisions/ADR-005-permission-tree-catalog.md`, `docs/roadmap/permission-tree.md`, `docs/contracts/permission-tree-api.md`, `docs/verification/permission-tree-acceptance.md` và toàn bộ plan này. Thêm `POST /api/v1/Administration/Permission/Tree`, dùng Serenity `IPermissionKeyLister`, group virtual, localization/implications/actor CanGrant hiện hành; không đổi `Permission/List`, User/Role grant policy hoặc Warehouse. Thêm `AdminPermissionTree` vào `/me`, OpenAPI, TS/.NET SDK; kiểm đủ `ACC-PTREE-001..014` trên final HEAD và attach raw evidence/closeout. Không patch core, không bật DynamicData/DynJS, không tự merge; ghi blocker có reproduction.

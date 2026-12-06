# Codex implementation plan — SAPI-10 Cached Reference Lookup

**Status:** READY_FOR_CODEX (docs-only; runtime acceptance NOT_VERIFIED). Planning base: main a61c1abf78343a8cb3cef1e58c582c52d9b6d59d. Code PR phải base **main HEAD mới nhất sau khi docs PR merge**, không dùng SHA cũ để tạo code branch.

**Mục tiêu:** Bổ sung cache chọn lọc RoleId/RoleName qua Web API và TS/.NET SDK, giữ SAPI-08 paged lookup, SAPI-09 Permission Tree, 0 patch core và DynamicData/DynJS đóng. Đọc [AGENTS](../../../AGENTS.md), [ADR-006](../../decisions/ADR-006-cached-reference-lookups.md), [Roadmap](../../roadmap/cached-reference-lookups.md), [Contract](../../contracts/cached-reference-lookup-api.md), [ACC-CREF-001..018](../../verification/cached-reference-lookups-acceptance.md), [Runbook](../../operations/cached-reference-lookups.md) và evidence policy.

## Step 0 — Discovery / baseline

- [ ] Đọc main HEAD/AGENTS, exact Serenity 10.12.0 pins, .NET/Node/SQL. Capture baseline HTTP/SDK/OpenAPI 1.9.0. Không sửa golden baseline trong cùng bước thay implementation.
- [ ] Audit source: src/SerenityApi.Web/Modules/Common/Lookups/LookupQuery.cs; Modules/Administration/Api/AdminRoleLookup.cs, AdministrationReader.cs, AdministrationReadEndpoint.cs, AdministrationRoleWriter.cs, AdministrationRoleWriteEndpoint.cs, AdministrationMutationEndpoint.cs; Modules/Administration/Role/RoleRow.cs; Initialization/BootstrapServices.cs, ApiOpenApiDocument.cs, ApiOpenApiSchemas.cs; Authentication/ApiOperationCapabilities.cs.
- [ ] Đọc upstream ITwoLevelCache, ExpireGroupItems, generation, IUnitOfWork.OnCommit và RowLookupScript đúng Serenity tag 10.12.0. Role writer ghi SQL/Dapper: không assume automatic invalidation của Serenity Save handler.
- [ ] Xác minh Role snapshot cùng RoleId/RoleName cho mọi *authorized admin* và không phụ thuộc user/owner/tenant; nếu sai, STOP và ghi reproduction. Existing Warehouse có record scope, KHÔNG cache dùng chung.
- [ ] Chọn wrapper cache nhỏ, bounded (one Role snapshot, <=500 rows, TTL <=60s), single-flight, generation fence; ưu tiên Serenity ITwoLevelCache nếu race semantics được test, khác thì app-owned cache nhỏ. No new framework/bus/migration/core patch.

## Step 1 — Tests trước code: snapshot/cache

**Targets gợi ý:** Modules/Common/Lookups/ReferenceSnapshotCache.cs, Modules/Administration/Api/AdminRoleReference.cs và AdministrationReader.cs; tests/SerenityApi.IntegrationTests (xóa khoảng trắng trong path).

- [ ] SQL synthetic: 0, 1, 3, 500, 501 Role rows. TOP 501, chỉ RoleId int32 dương + RoleName, RoleName ASC/RoleId ASC, SQL timeout 5s, 501 => 409 ReferenceCatalogTooLarge, không cache/serialize partial. **Xác minh database isolation đang bật** và dùng committed-consistent query dưới concurrent Create/Rename/Delete (SNAPSHOT cấu hình đúng hoặc SERIALIZABLE/range locks được chứng minh); không dựa vào READ COMMITTED/NOLOCK như proof.
- [ ] Revision server theo exact canonical byte stream/SHA-256 v1 trong contract, UTF-8 byte lengths + big-endian integers; compare independent golden empty/Unicode hashes và stable restart. KnownRevision nonempty chỉ printable US-ASCII <=128, unknown-version valid => full (không 400). Rename/create/delete đổi revision, UserRole/RolePermission-only không đổi. Không dùng COUNT/MAX(RoleId).
- [ ] Cold query chỉ một bounded Role SELECT, warm/matching revision không thêm Role SELECT. Concurrent cold request dùng single-flight. Đếm riêng auth SQL và Role catalog SQL.
- [ ] TTL tuyệt đối <=60s với fake TimeProvider; expired refresh từ DB, failure không trả stale 200. Không cache errors/negative auth hoặc unbounded per-caller keys.
- [ ] Hook invalidation **sau commit** Role Create/Rename/Delete trong AdministrationRoleWriter / IUnitOfWork, không chạy trước commit hoặc trên rollback, Version conflict, no-op. Race barriers: read trước commit nhưng hoàn tất sau invalidation không republish stale. Inject **post-commit invalidation fault**: SQL đã commit không được coi là rollback; cache phải unsafe/bypass/503 trước request kế tiếp, không được serve warm stale. Test real SQL và barriers, không sleep.
- [ ] Direct DML ngoài app không được hứa immediate invalidation; prove TTL/restart/hook internal. Không public flush endpoint.

## Step 2 — Thin typed HTTP boundary

- [ ] Thêm POST /api/v1/Administration/Role/Reference, AdminRoleReference, request KnownRevision nullable optional ASCII <=128 và response Revision/Unchanged/Entities. Giữ PascalCase, strict JSON, AdminJsonRequest 64KiB, Cache-Control: no-store; không HTTP ETag/304 trên POST.
- [ ] Giữ nguyên auth của AdministrationReadEndpoint: OpenIddict bearer, administration.read, Serenity Administration:Security, API error adapter. **Mọi call** kể cả warm hoặc revision match phải check session/account/revocation, không dùng cache làm authorization.
- [ ] HTTP tests: {} cold; KnownRevision match/unknown-but-printable (unknown phải 200 full), wrong type, control/space/non-ASCII, unknown member, oversized, method/media errors (400/405/413/415); 409 overflow; 401 anonymous/cookie-only/revoked; 403 missing scope/permission; 503 SQL/security unavailable. Denied/invalid input không query Role table.
- [ ] A/B/A warm path: A allowed, B allowed, revoke B then B same-token denied while A succeeds. Bearer A + cookie B vẫn theo A. Cache response không chứa User/RolePermission/CanGrant/Version/email.
- [ ] Closed admin profile 404; DynamicData/DynJS vẫn 404 với GET/POST, không thêm generic dynamic routes; Warehouse/List/Lookup giữ record scope.

## Step 3 — /me, OpenAPI, SDK và helper session cache

- [ ] ApiOperationCapabilities thêm AdminRoleReference với requirements AdministrationRead; so /me.Operations với direct HTTP sau thay permission.
- [ ] OpenAPI host export, schemas/response/status/headers và transition 1.9.0→candidate 1.10.0 additive, regenerate TS/.NET SDK qua scripts. Không hand-edit generated outputs, không bump version ở docs-only branch.
- [ ] SDK generated TS adminRoleReference(...) và .NET AdminRoleReferenceAsync(...), typed DTO; packed independent consumers qua HTTPS + bearer. Không dùng @serenity-is/corelib.
- [ ] App-owned TS/.NET optional in-memory helper (không sửa generated), per auth context 30s TTL, single-flight, Invalidate. Logout/switch user hoặc client/401/403 phải **bump epoch**, cancel pending request khi khả thi, luôn drop result từ epoch cũ (kể cả request đang resolve sau switch); không trả A data vào B. Không localStorage/IndexedDB/disk, không dùng raw access token làm key.
- [ ] Helper revalidate KnownRevision sau TTL. Unchanged=true chỉ giữ full dataset đã có của cùng context; không có dataset thì fetch full một lần hoặc fail explicit. 409 => caller fallback Role/Lookup paging, không tự tải hàng trăm pages để né giới hạn. 503/revalidation error không âm thầm trả stale.
- [ ] Unit/integration SDK: 30s fake clock, concurrent calls, same user refresh token rotation, A/B/A identity, explicit invalidation, revoke and 401/403, 409, no persistent cache. Deterministic in-flight barrier: A request pending→switch B→A response late, verify no cache repopulation/return-to-B; lặp với pending revalidation và 403.

## Step 4 — Verification, evidence, PR

Lệnh gợi ý (đối chiếu exact flags ở HEAD):

~~~powershell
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
~~~

- [ ] SQL dùng SAPI_SQL_TEST_CONNECTION qua secret env; host OpenAPI export theo docs/operations/bootstrap.md; contract comparator, SDK generated build/test, HTTPS packed TS/.NET consumer theo scripts/administration-client-proof.mjs nếu phù hợp.
- [ ] Đo cold/warm/invalidated/expired/overflow Role SQL SELECT counts và latency; chỉ cam kết warm giảm Role SQL, không áp threshold ms cứng theo laptop. Evidence bổ sung: actual isolation SQL, simultaneous writers/reader non-hybrid snapshot, independent revision golden và post-commit invalidation fault injection, SDK late-response epoch fence. Giữ security/SQL evidence raw đã che bearer/password.
- [ ] Tạo docs/evidence/SAPI-10/closeout.md theo docs/templates/increment-closeout.md với ACC-CREF-001..018, observed PASS/FAIL/BLOCKED/NOT_VERIFIED, source full SHA, tools, CI run, local SQL/HTTP/test receipts, limitations; source review không thay thế runtime PASS.
- [ ] Update README/roadmap/contract từ planned sang implemented **chỉ sau** code/host export/tests. PR code base main mới nhất, independent review + rerun impacted checks trên final HEAD; không tự merge.

## Stop rules

STOP và ghi finding nếu Role source không caller-neutral, cần bật DynamicScripts, patch Serenity, mở generic router, snapshot SQL hybrid/phantom, stale republish hoặc invalidation fault vẫn serve warm sau commit, cache bypass current auth, 501 bị cắt trang, SDK response epoch cũ repopulate sau switch/revoke, cần multi-host/tenant protocol hoặc SDK chuyển cached labels thành permission authority. Không nới timeout, bỏ oracle hoặc gắn CI_VERIFIED khi chưa chạy.

## Prompt giao Codex

> Triển khai SAPI-10 Cached Reference Lookup trên PR code độc lập base từ main HEAD mới nhất sau khi docs PR merge. Đọc AGENTS.md, ADR-006, roadmap/cached-reference-lookups, contracts/cached-reference-lookup-api, verification/cached-reference-lookups-acceptance, operations/cached-reference-lookups và toàn bộ Codex plan. Giữ Warehouse/Role paged lookup SAPI-08 và Permission Tree SAPI-09. Chỉ RoleId/RoleName admin-only eligible; thêm reference snapshot 500 rows cap, 60s server TTL, stable content revision, commit-aware invalidation + deterministic refill race fence, HTTP POST Role/Reference typed/bearer/no-store, /me, OpenAPI và TS/.NET SDK candidate 1.10.0, optional per-session memory helpers 30s. Prove 18 acceptance IDs với real SQL/HTTP/SDK/HTTPS evidence gắn final HEAD và closeout. Không patch core, không bật DynamicData/DynJS, không cache permissions/owner-scoped Warehouse, không tự merge; báo blockers rõ.

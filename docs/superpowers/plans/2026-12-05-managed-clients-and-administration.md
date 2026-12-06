# Managed Clients and Administration API/SDK Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Triển khai ba yêu cầu Web API/Client SDK: managed web/native registration, `/me` operation capabilities, và User/Role/Permission administration tương đương public Serene ở phạm vi đã chốt.

**Architecture:** Một host .NET 10, OpenIddict official EF authentication store, Serenity Rows/handlers/UoW và permission evaluator; DTO/guards/SDK thuộc ứng dụng; 0 patch core. Registration do operator quản lý. Tất cả API nghiệp vụ explicit bearer, không có admin frontend trong plan.

**Tech Stack:** .NET SDK/package pins hiện có, Serenity/Serene 10.12.0, OpenIddict 7.10.1, SQL Server, OpenAPI 3.1, TypeScript và .NET 10 SDK; giữ các OAuth libraries của probes.

**Spec:** [Roadmap và contract decisions](../../roadmap/managed-clients-and-administration.md). **Acceptance:** [46 ID mở rộng](../../verification/managed-clients-and-administration-acceptance.md).

**Planning base:** `d6777f65fff3ae0509e074bcf70928e5affda572` ngày 05/12/2026. **Tiến độ:** 05A → 05B → 06A → 07A → 07B → 07C → 07D → 07E đã triển khai và kiểm chứng local theo từng phạm vi. [Closeout và bản đồ 46 ID](../../evidence/SAPI-05-07/closeout.md). GitHub CI chưa xác minh theo quyết định nghiệm thu bằng laptop.

## Global Constraints

- Đọc `AGENTS.md`, README, owner decisions, architecture và spec trước khi sửa. Mỗi task là một increment/PR có kết quả sử dụng được; không triển khai toàn plan từ một yêu cầu chỉ lập roadmap.
- Giữ official OpenIddict stores; không đổi Serene users sang ASP.NET Identity hoặc business DAL sang EF. Không copy password hashing legacy của seed đè lên `UserCredentials` hiện tại.
- Giữ PascalCase, strict input, omitted/null, no-store, permission/record-scope, account/session/registration authority và strict refresh. Không có mutation auto-replay.
- SQL authority phải thật; ghi BLOCKED/NOT_VERIFIED khi môi trường không chạy, không chuyển test sang mock/skip để đóng card. Trước runtime proof, xử lý SQL image digest lỗi đã nêu trong spec bằng pin có provenance.
- Mỗi API increment cập nhật OpenAPI/snapshot/transition, generate cả SDK và tests tương ứng ngay. Không xuất route chưa map hoặc chờ 07E mới kiểm quyền.
- .md/.cs theo BOM+CRLF của repo; tooling/config theo `.gitattributes`. Không commit tokens/passwords/raw auth logs.
- Reuse primitive phù hợp; không thêm repository framework, policy engine, role hierarchy, event bus, idempotency subsystem hoặc UI product.

## Review Focus

- Client generation/tombstone phải chặn code/access/refresh cũ cả sau disable→enable/recreate; security change và write commit có ordering rõ.
- `/me` và endpoint dùng cùng prerequisites; admin-only scopes vẫn nhận đúng API audience, không buộc xin Warehouse.
- Serializer/DTO không mở đường `UserRow.Roles`, credential/internal fields; .NET generated record diagnostics không lộ mật khẩu.
- Grant validator có provider, explicit tiers và đủ invocation trên account/membership/permission/delete; giữ semantics implied grant/superadmin của source pin.
- Root bootstrap không vòng phụ thuộc readiness; reserved-name + last-active-root + self rules kiểm trong transaction. Không lẫn UserVersion/RoleVersion với security revision/generation.
- Replace-set không truncate, versioned compare-and-write atomic; policy kiểm lại sau lock. Credential writer tham gia UoW, không giả định connection riêng atomic.
- SDK timeout/lost ACK giữ outcome unknown; Version mới không phải receipt của request cũ. Mức evidence đúng SHA/environment.

## Interfaces dùng chung

| Producer | Consumed interface/contract | Consumer và quyết định ổn định |
| --- | --- | --- |
| 05A | `ManagedClientSnapshot`: official application binding, ClientId, monotonic Generation, Enabled, Kind, scope/origin/callback policy; `IManagedClientRegistry.GetCurrentAsync` | Runtime authorize/token/bearer/write guards, readiness,06A capabilities. Development proof adapter tách rõ khỏi managed registrations. |
| 05A | `ManagedClientReconciler`: plan/apply manifest; DB metadata + official application + cleanup intent transaction | Operator CLI/runbook. Không có HTTP dynamic registration. |
| 05B | `ClientProfile`: Authority, ClientId, Scopes, RedirectUri/loopback policy; session partition authority+client+subject | Existing OAuth adapters/probes và SDK integration examples; không chứa client secret. |
| 06A | `ApiOperationCapabilities`: stable operationId → required scopes + Serenity permission expression | `/me`, endpoint policy metadata/OpenAPI consistency test; target/payload checks vẫn ở commands. |
| 07A | Safe `AdminUser*`/`AdminRole*` reads, UserVersion/RoleVersion; `AdministrationWriteGuard`, upstream grant validator + `UserGrantedPermissionsProvider` | 07B/C/D commands, catalog advisory. Không mutate ambient caller khi evaluate target. |
| 07A | Credential writer tham gia caller UoW + offline bootstrap | 07B Create/SetPassword; existing self-password/rehash paths phải duy trì Version. |
| 07B/C/D | Explicit command DTOs, ServiceError mapping, opaque returned Version, no-replay metadata | TS/.NET generated SDK,07E consumer proof. |

Minimum command shapes (PascalCase, closed schemas):

- `AdminUserCreateRequest { Username, DisplayName, Email?, InitialPassword }`; response `{ UserId, Version }`.
- `AdminUserUpdateRequest { UserId, Version, Entity:{ Username?, DisplayName?, Email?, IsActive? } }`; omitted khác null; no Password/Roles.
- `AdminUserSetPasswordRequest { UserId, Version, NewPassword }`; `AdminUserDeleteRequest { UserId, Version }`.
- `AdminRoleCreateRequest { RoleName }`; `AdminRoleUpdateRequest { RoleId, Version, Entity:{ RoleName } }`; delete `{ RoleId, Version }`.
- `AdminUserRoleUpdateRequest { UserId, Version, RoleIds: int[] }`; `AdminUserPermissionUpdateRequest { UserId, Version, Permissions:[{ PermissionKey, Granted:bool }] }`.
- `AdminRolePermissionUpdateRequest { RoleId, Version, PermissionKeys:string[] }`.
- Association List returns owner ID, same owner Version and **complete** typed set. UserRole uses RoleIds; UserPermission uses Permissions; RolePermission uses PermissionKeys. No association row IDs.
- UserPermission/ListRolePermissions và Effective là advisory reads, không dùng để ghi lại nguyên user aggregate; Version nếu trả là **UserVersion**, không là version tổng của mọi role phụ thuộc. Role changes được thấy qua fresh request/no-store, không qua cache dựa riêng UserVersion.

Existing error boundary phải map đầy đủ status/code trong spec. User/role reads dùng typed query allowlists, không generic unconstrained native ListRequest. Association commands cap 1 MiB/1000 entries/key 100 chars, các admin bodies khác cap 64 KiB; 07A test read/decode boundaries; 07C/07D test List→Update JSON-escaped boundaries của cả SDK khi routes ghi có thật.

## Lệnh verification chung

Các lệnh dưới chạy từ repository root trên môi trường có đúng SDK/pins. `SAPI_SQL_TEST_CONNECTION` trỏ SQL synthetic có quyền tạo database, được cấp qua secret environment hiện có; không chép connection string vào plan/log.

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

Chạy targeted test lúc viết; full required suite khi chuẩn bị PR theo CI hiện có, không lặp full suite chỉ để tăng số lần xanh. Host export bằng entry point có thật:

```bash
dotnet src/SerenityApi.Web/bin/Debug/net10.0/SerenityApi.Web.dll --export-openapi artifacts/api-v1.openapi.json --environment Development --Authentication:EnableProofClient=true
node scripts/api-contract.mjs generate
node scripts/sdk-fixture.mjs generate
```

Tạo thư mục artifacts nếu chưa có. So artifact host với `docs/contracts/api-v1.openapi.json`, cập nhật snapshot từ output thật, rồi mới generate/check. Contract comparison sử dụng artifact của base SHA và candidate với `docs/contracts/api-v1.transitions.json`, theo lệnh trong workflow. Không đoán hash hoặc sửa generated code bằng tay.

## Task 1 — SAPI-05A: secure managed-client registry

**Dependency:** baseline 00–04. **Acceptance:** ACC-MCLIENT-001..007. **Đầu ra:** host đăng ký và enforce được Web/Native clients; lifecycle hoàn chỉnh phía server, không chờ task 2 mới bảo vệ token cũ.

**Files:**

- Create `src/SerenityApi.Web/Authentication/ManagedClientRegistry.cs`, `ManagedClientReconciler.cs`, `ManagedClientRegistration.cs`, `ManagedClientGuard.cs`.
- Modify `Authentication/AuthenticationMigration.cs`, `ProofAuthentication.cs`, `AuthorizationController.cs`, `ResolveBearerPrincipal.cs`, `TokenFamily.cs`, `TokenFamilyLifecycle.cs`, cleanup và `WarehouseWriteGuard.cs` khi cần; `AuthDbContext.cs` cùng EF migration suffix `ManagedClientRegistration`/model snapshot.
- Modify `src/SerenityApi.Web/Initialization/Program.cs`, `OperationsHealth.cs`; deployment/authentication docs và managed sample config không secrets.
- Create `tests/SerenityApi.IntegrationTests/ManagedClientRegistrationTests.cs`, `ManagedClientLifecycleTests.cs`, `ManagedClientCorsTests.cs`; adapt existing managed-key/upgrade fixture khi cần.

**Interfaces:** consume official application manager/AuthDbContext/current family guards; produce registry snapshot + CLI plan/apply. Security fingerprint gồm type/callback/origins/scopes/refresh policy; display name không nằm trong fingerprint. Persist tombstone/generation đơn điệu, không tái sử dụng generation sau recreate.

- [ ] Viết failing tests `WebAndNativeManifestIsValidated`, `ReconcileIsIdempotentAndAtomic`, `UnknownApplicationCannotBeAdopted`, `SingularUpgradeRequiresExplicitAdoption`. Xác minh lỗi vì capability chưa có, không vì thiếu SQL/test setup.
- [ ] Implement validated manifest/ownership, explicit plan/apply trong transaction official store + metadata + cleanup intent; singular migration và config conflict. Không silently overwrite registration ở startup.
- [ ] Viết/đóng `NativeLoopbackUsesEphemeralPortOnly`, `DisabledGenerationCannotIssueOrAccess`, `RecreatedClientCannotUseOldFamily`, `RegistrationRaceCannotCommitOldGenerationWrite`. Source-review pinned OpenIddict port matching trước adapter; dùng barriers và actual SQL state.
- [ ] Implement guards ở authorize/code/refresh/access và transaction write; giữ per-client scope/callback, strict rotation, cleanup retry. Document consistent lock order, rollback và request-in-flight semantics.
- [ ] Implement/test per-client CORS token/API response, preflight union enabled Web origins, native không thêm origin; cookie CSRF regression giữ nguyên. Không suy browser proof từ TestServer header test.
- [ ] Chạy targeted suite: `dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-class '*ManagedClient*'`; trước đó build sau edits. Kỳ vọng mọi case chạy với SQL, không skip; chạy real HTTP/browser callbacks để đóng002/007.
- [ ] Ghi migration/operator instructions và `docs/evidence/SAPI-05A/closeout.md` theo template với exact SHA/limits; kiểm regression Warehouse/token. Commit/PR gợi ý: `feat(auth): provision and enforce managed web and native clients`.

## Task 2 — SAPI-05B: SDK managed login và native callback

**Dependency:** 05A. **Acceptance:** ACC-MCLIENT-008..010. **Đầu ra:** hai client dùng managed profile thật, không hardcode development IDs/port.

**Files:**

- Create `clients/typescript-sdk/src/client-profile.ts`, `clients/dotnet-sdk/ClientProfile.cs` với config validation/partition contract tối thiểu; không viết OAuth protocol mới trong transport.
- Modify `clients/web-probe/src/probe.ts`, `warehouse.ts`, server/config/docs; `clients/dotnet-probe/NativeAuthorization.cs`, `Program.cs`, `WindowsRefreshTokenStore.cs`, README.
- Extend `clients/typescript-sdk/test/transport.test.mjs`, `tests/SerenityApi.SdkTests/NativeProbeTests.cs`; create `ManagedClientProfileTests.cs` trong SDK tests.
- Create `scripts/managed-client-proof.mjs` làm runner HTTP/browser/native fixture; input từ environment/secret channel, output redacted; cập nhật `docs/contracts/client-integration.md`.

**Interfaces:** consume ClientProfile/registry policy; preserve existing `ApiTransport`/`RefreshSession` semantics; OAuth adapter dùng oauth4webapi/Duende library hiện có, không thêm dependency để chỉ cấu hình client ID.

- [ ] Viết failing `ProfileSeparatesAuthorityClientAndSubject`, `NativeCallbackRejectsWrongStateAndCloses`, `CrossClientRefreshIsRejectedWithoutReplay`; thêm HTTP fixture cho SQL 503 và commit/lost refresh ACK.
- [ ] Implement profile input, native listener bind loopback port available, callback one-use/timeout/cancellation; system browser, exact callback components và cleanup listener kể cả lỗi.
- [ ] Partition DPAPI/session cache bằng authority/client/subject, giữ exclusive vault lock và memory fallback đã công bố. Web không lưu long-lived tokens vào localStorage.
- [ ] Chạy SDK suite, web build/tests, và `node scripts/managed-client-proof.mjs` theo README runner mới trên managed host có SQL+certs. Kỳ vọng cả Web/Native login/me/refresh/logout được, cross-client fail, credential khác vẫn hợp lệ.
- [ ] Ghi `docs/evidence/SAPI-05B/closeout.md`, commands/config sample và OS/browser limits. Commit/PR: `feat(sdk): support configured managed web and native sessions`.

## Task 3 — SAPI-06A: operation capabilities trong `/me`

**Dependency:** 05A; có thể nghiên cứu/test design song song task 1, implementation tiêu thụ registry duy nhất. **Acceptance:** ACC-ME-001..006.

**Files:**

- Create `src/SerenityApi.Web/Authentication/ApiOperationCapabilities.cs`; modify `MeController.cs` và shared policy metadata để tránh mapping trôi khỏi endpoint.
- Modify `Initialization/ApiOpenApiDocument.cs`, `ApiOpenApiSchemas.cs`, `docs/contracts/api-v1.openapi.json`, `api-v1.transitions.json`, API/client docs, generated TS/.NET files.
- Extend `tests/SerenityApi.IntegrationTests/AuthenticationProofTests.Me.cs`, `OpenApiContractTests.cs`, `EndpointInventoryTests.cs`; SDK transport/profile tests.

**Interfaces:** consume current registry + scoped principal + IPermissionService; produce `{Subject,DisplayName,Permissions,Operations}`. Giữ existing operationIds; chỉ publish ten operations đang có cho baseline, sau đó07 thêm từng operation thật.

- [ ] Viết failing `MeOperationsMatchWarehouseScopePermissionMatrix`, `MeUsesCurrentClientPolicy`, `MeAndEndpointObserveSameCommittedPermissionChange`, `OperationCatalogMatchesPublishedRoutes`.
- [ ] Implement complete Warehouse/session mapping, deterministic arrays, no-store/bearer/error behavior; evaluate current service thay vì union raw grants. Guard target/payload/record không bị dời vào `/me`.
- [ ] Export host contract 1.3.0, review closed-schema change, cập nhật transition hashes và regenerate hai SDK. Viết compatibility test old SDK 1.2→new host, new SDK→old host (không suy permission khi thiếu field); host-first rollout ghi rõ.
- [ ] SDK bỏ profile khi identity/client/authority đổi; refresh profile theo explicit call/403 policy, không retry command. Chạy `AuthenticationProofTests` filtered suite, contract tooling và SDK × 2; negative record-scope case còn bị từ chối dù Operations cho phép.
- [ ] Ghi `docs/evidence/SAPI-06A/closeout.md` và compatibility note. Commit/PR: `feat(api): publish current operation capabilities in me`.

## Task 4 — SAPI-07A: admin reads, bootstrap và nền policy/version

**Dependency:** 05A, 06A. **Acceptance:** ACC-ADMIN-001..007. **Đầu ra:** managed operator provision root, admin-only token đọc User/Role/associations/catalog an toàn bằng cả hai SDK.

**Files:**

- Create `src/SerenityApi.Web/Modules/Administration/Api/AdminReadContracts.cs`, `AdminRequestLimits.cs`, `AdministrationWriteGuard.cs`, `TargetPermissionEvaluator.cs`, `AdministrationBootstrap.cs`.
- Create endpoints/read handlers trong existing `Modules/Administration/User/`, `Role/`, `UserRole/`, `UserPermission/`, `RolePermission/`; create `Permission/PermissionEndpoint.cs`. Chỉ action reads được map ở task này.
- Create `Modules/Common/AppServices/UserGrantedPermissionsProvider.cs`; modify `AdministrationPermissionKeys.cs`, DI registrations và `UserCredentials.cs` cho UoW-aware create/password primitive.
- Modify `UserRow.cs`, `RoleRow.cs`; create `Migrations/DefaultDB/DefaultDB_20261205_1900_AdministrationContract.cs` cho Version/backfill và cơ chế bump existing writers. Tên migration có thể đổi theo convention lúc implementation, nhưng thứ tự sau baseline phải giữ.
- Modify `Authentication/AuthorizationController.cs`, `ProofAuthentication.cs`, scope registration, `Initialization/Program.cs`, `OperationsHealth.cs`, `ApiHttpBoundary.cs`; use common OpenAPI/SDK outputs của task 3.
- Create `AdministrationReadTests.cs`, `AdministrationBootstrapTests.cs`, `AdministrationVersionTests.cs`, `AdministrationGrantPolicyTests.cs` trong integration tests; SDK admin read fixtures.

**Interfaces:** User/Role read DTOs có Version thật; account/role reads gồm no-store; upstream validator + explicit config + target provider. CLI `--bootstrap-admin` nhận target configured name và secret qua secure input, không password argument. Normal startup fail closed khi root chưa sẵn; provisioning CLI không cần normal HTTP readiness.

- [ ] Viết failing `FreshManagedDatabaseCanBootstrapOffline`, `BootstrapDoesNotResetExistingRoot`, `AdminOnlyScopesGetApiAudience`, `AdminReadNeverExposesCredentialFields`.
- [ ] Implement scope→resource mapping cho admin/warehouse chung API audience hiện có; tests admin-only PKCE/access/refresh/me/read và Warehouse 403. Register scopes chỉ khi implementation hiện hữu; reconcile manifest scope additions gây interactive regrant đúng policy.
- [ ] Implement Version schema/backfill/triggers hoặc equivalent all-writer updates; test self-password/rehash/bootstrap versions, giữ account revocation semantics. Bootstrap dùng existing modern hasher, normalized username và protected configured names; validate explicit nonempty SuperAdmins profile.
- [ ] Register grant validator/provider và explicit tiers trong spec; provider đánh giá retained assignments/implications theo semantics đã pin, kể cả inactive/unsupported-source target; không dùng empty projection của Effective API, raw grant union hoặc ambient caller switch. Test delegated actor không reset/activate được inactive privileged account. Implement transaction guard reusable; chưa mở command HTTP trước khi invocation được test.
- [ ] Implement safe read handlers/DTOs, typed filters, limits/association complete-set, catalog metadata/grantability. ListRolePermissions giữ đúng stored role grants; catalog không mở permission string CRUD. Test paging >200, oversized full-set read/SDK decode và sensitive field in filter/sort/body; actual List→Update boundary proof thuộc 07C/07D.
- [ ] Chạy `dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-class '*Administration*'` sau build; export/update/generate/compile SDK. Kiểm fresh + upgrade trước closeout.
- [ ] Ghi `docs/contracts/administration-api.md` mô tả **đã mở** routes, root provisioning và policy, `docs/evidence/SAPI-07A/closeout.md`. Commit/PR: `feat(admin): add protected reads and managed bootstrap`.

## Task 5 — SAPI-07B: user CRUD, state và password command

**Dependency:** 07A. **Acceptance:** ACC-USER-001..007. **Đầu ra:** user lifecycle đủ qua SDK, protected root và credential authority giữ đúng khi cạnh tranh/lỗi.

**Files:**

- Create `Modules/Administration/Api/AdminUserWriteContracts.cs`; add User Save/Delete/SetPassword handlers under `User/RequestHandlers/`, mở actions trong UserEndpoint.
- Extend `AdministrationWriteGuard.cs`, bootstrap/protected-name helper dùng chung, transaction-aware `UserCredentials.cs`, account revision/cleanup integration nếu cần; add minimal SQL audit migration/entity nếu existing logging không bảo đảm commit outcome.
- Modify `scripts/api-contract.mjs`, `.test.mjs` để credential DTO diagnostics redacted; OpenAPI/schema/generated SDK updates.
- Create integration `AdministrationUserWriteTests.cs`, `AdministrationUserSecurityTests.cs`; SDK `AdministrationCredentialTests.cs` và TS admin command tests.

**Interfaces:** consume UserVersion/current grant policy/UoW writer; produce user write DTOs/errors trong spec. `SetPassword` không self-target; Update không nhận password hoặc Roles. Create active=1, non-root names; credential + initial user commit cùng UoW.

- [ ] Viết failing `UserSparseUpdatePreservesOmittedFields`, `UserVersionRejectsConcurrentEditor`, `CreateUsesModernCredentialWriter`, `PasswordDtoDiagnosticsAreRedacted`.
- [ ] Implement safe binding→Row assignment/native handler reuse, validation/normalized uniqueness, exact operation mapping và credential/target policies. Không clone UserHelper seed làm mất fix hiện có.
- [ ] Viết/đóng `ReservedRootRenameIsRejected`, `ConcurrentRootDeactivationKeepsOneUsableRoot`, `RevokedAdministratorCannotCommitUserMutation`, `CredentialFailureRollsBackVersionAndCleanup` với SQL barriers/faults.
- [ ] Add hard-delete cleanup đúng inventory, foreign-reference409 và business audit fields; protect self-disable/delete/SetPassword, credential changes/disable/delete durable revocation; verify code/access/refresh/cookie effects bằng cùng token/session.
- [ ] Harden generator writeOnly/x-sensitive handling bằng class hoặc redacted record formatting. Test `.ToString()`/exceptions/log hooks không chứa synthetic secret; verify unknown-outcome transport sends once.
- [ ] Chạy `*AdministrationUser*` integration filter + account security/version regressions, generator và SDK suites; cập nhật host schema/transitions từ artifact thật, release notes/error codes.
- [ ] Ghi `docs/evidence/SAPI-07B/closeout.md`. Commit/PR: `feat(admin): implement guarded user lifecycle commands`.

## Task 6 — SAPI-07C: roles và user membership

**Dependency:** 07B. **Acceptance:** ACC-ROLE-001..004. **Đầu ra:** role CRUD và whole-set UserRole.Update qua SDK, cùng version/grant/target guard.

**Files:**

- Create `Modules/Administration/Api/AdminRoleWriteContracts.cs`, `AdminUserRoleContracts.cs`; Role Save/Delete handlers; UserRole replacement handler/repository trong module tương ứng.
- Create `Migrations/DefaultDB/DefaultDB_20261205_2100_AdministrationRoleNames.cs` cho trim/case-insensitive uniqueness có preflight conflict, không tự gộp dữ liệu.
- Extend write guard/target provider và native cache invalidation, OpenAPI/SDK; integration `AdministrationRoleTests.cs`, `AdministrationUserRoleTests.cs`, SDK association tests.

**Interfaces:** RoleVersion = role profile/grants; UserVersion = user aggregate gồm membership. RoleName không thành arbitrary permission string. Role delete rejects members, transactional cleanup grants khi role trống.

- [ ] Viết failing `RoleNamesAreUnambiguous`, `UserRolesReplaceUsesUserVersion`, `MembershipCannotBypassGrantPolicy`, `RoleRenameCannotGainImplicitAuthority`, `RoleDeleteAndAssignRaceIsAtomic`.
- [ ] Implement role CRUD/uniqueness/409, whole-set association semantics và giới hạn. Assert User.Entity.Roles vẫn 400; duplicate IDs không silently dedupe vì API đã chốt reject.
- [ ] Validate affected role permissions/implications trên add/remove, role create/rename/delete, sau serialization lock; gồm authority delta từ virtual Role:<old/new name> ngay cả khi stored grants không đổi; actor/scope/root guard vẫn chạy. Phân biệt raw grant sources với keys đã expand trước ValidateGrants (validator tự expand một cấp), test chain Role:A→B→C mà không sửa effective semantics thành closure. Tests account mutation/revoke race không dùng privilege snapshot trước lock.
- [ ] Chạy `*AdministrationRole*` và `*AdministrationUserRole*` filters, null/empty/oversized/rollback/version SDK cases và List→UserRole.Update max-set/byte round-trip, regenerate contract clients. Kiểm migration gặp duplicates có diagnostic và rollback rõ.
- [ ] Ghi `docs/evidence/SAPI-07C/closeout.md`. Commit/PR: `feat(admin): add versioned roles and memberships`.

## Task 7 — SAPI-07D: permission mutations và target effective query

**Dependency:** 07C. **Acceptance:** ACC-PERM-001..006. **Đầu ra:** đầy đủ grant/deny/inherit/user-role permission administration trong parity matrix, không tạo permission engine thứ hai.

**Files:**

- Create `Modules/Administration/Api/AdminPermissionWriteContracts.cs`; add UserPermission/RolePermission replacement handlers và UserPermission.Effective action.
- Extend `TargetPermissionEvaluator.cs`, `UserGrantedPermissionsProvider.cs`, permission generation integration, target/grant serialization logic; native BasePermissionService giữ nguyên upstream.
- Create integration `AdministrationPermissionTests.cs`, `AdministrationPermissionConcurrencyTests.cs`, `AdministrationEffectivePermissionTests.cs`; TS/.NET permission payload and profile tests; OpenAPI/SDK docs.

**Interfaces:** direct overrides bool required; missing item = inherit; Role grant-only. Effective uses separate immutable target principal, returns account state/current allowed public keys; never overwrite caller identity. Advisory Version là owner aggregate, không hứa version của whole permission graph.

- [ ] Viết failing `DirectDenyAndImplicitGrantMatchPinnedOracle`, `PermissionReplacePreservesExplicitEmptySet`, `StaleUnlistedKeyCanBeRemovedButNotAdded`, `TargetEvaluationDoesNotChangeCaller`.
- [ ] Implement replace transactions with expected owner Version, complete-set validation, upstream ValidateListed(new keys)/ValidateGrants(all changed keys); role membership/rename/delete/credential paths không bypass policy. Chạy List→Permission.Update max-set/key length/1MiB round-trip qua TS và C#, gồm escaped Unicode.
- [ ] Preserve direct implication one-level và superadmin precedence bằng pinned-service oracle; add case role-only grant/direct deny/implicit overriding deny. Provider bảo vệ target dùng cùng semantics quyền nhưng xét retained assignments kể cả inactive; Effective response có thể rỗng do account unavailable mà không làm provider mất quyền cần bảo vệ.
- [ ] Prove warm-cache mutation với same bearer cập nhật cả `/me` và operation; test role grant change ảnh hưởng mọi users kế thừa mà không logout không cần thiết. Concurrent A/B/A effective query không đổi caller/audit.
- [ ] Prove SQL failure giữa delete/insert rollback whole set/Version/generation/audit; two editors 409; permissions used for mutation authorization fresh under lock. Chạy `*AdministrationPermission*` và `*AdministrationEffectivePermission*`, cùng SDK × 2/contract tests.
- [ ] Ghi `docs/evidence/SAPI-07D/closeout.md`. Commit/PR: `feat(admin): complete permission assignment and effective reads`.

## Task 8 — SAPI-07E: independent consumers và closeout

**Dependency:** 05B, 07D. **Acceptance:** ACC-ASDK-001..003, ACC-EXTOPS-001..003. **Đầu ra:** API/SDK handoff kiểm chứng đủ ba yêu cầu, không bổ sung sản phẩm UI.

**Files:**

- Create `clients/administration-examples/README.md`, isolated TypeScript và .NET consumer fixtures dùng packed SDK artifacts; không reference host project.
- Create `scripts/administration-client-proof.mjs` để điều khiển synthetic SQL/HTTP fixtures, pause/drop ACK và ghi proof đã che secrets; tái dùng existing proof utilities nếu phù hợp.
- Modify SDK package metadata/readmes chỉ đủ pack/consume, `.github/workflows/bootstrap.yml` cho checks có capability thực; deployment/upgrade/client docs.
- Create `docs/evidence/SAPI-05/closeout.md`, `SAPI-06/closeout.md`, `SAPI-07/closeout.md`, `SAPI-05-07/closeout.md`; cập nhật roadmap trạng thái sau khi evidence/merge tương ứng có thật.

**Interfaces:** consume public API + packed SDKs, operator provisioning runbook và all acceptance IDs. Không publish NuGet/npm ngoài hoặc deploy production tự động.

- [ ] Viết consumer journey fixtures: managed login→me→user/role→membership→grant/deny/inherit→same-token deny→revoke/logout; reader/admin/denied variants ở cả TS và .NET.
- [ ] Pack SDKs và compile/run hai consumers tách server. Validate generation hash/version và dependency inventory; SDK install/run examples có commands thật trong README fixture mới.
- [ ] Drop response sau commit cho user mutation, association và SetPassword: exactly one send, SQL state quan sát được nhưng SDK outcome vẫn unknown. Kiểm401/403/409/429/503/network/cancel không gộp; không suy success từ Version change.
- [ ] Rehearse fresh install + upgrade từ planning base, singular registry adoption, Version backfill, protected root creation và restore/rollback. Post-restore invalidation phải giữ client generation/tombstone safety; không viết down migration phá credential authority để làm rollback dễ hơn.
- [ ] Chạy required CI/local gates theo capability, host schema/snapshot byte-match, SDK × 2 và HTTP/browser/native proof. Khôi phục SQL gate có provenance trước khi gọi CI_VERIFIED; Windows/native/browser evidence vẫn ghi local nếu không chạy trên CI.
- [ ] Review parity từng dòng/46 IDs, endpoint inventory/core patches; ghi blockers/unverified source mutants/backlog nguyên trạng. Commit/PR: `test(sdk): qualify managed administration clients and closeout`.

## Definition of done cho từng PR và toàn chương trình

Mỗi PR liên kết increment, acceptance IDs, source/compatibility decisions và evidence. Request/response/security changes cần targeted failing→passing tests chứng minh đúng risk; docs-only thay đổi của chính kế hoạch này chỉ kiểm links/encoding/consistency, không chạy runtime suite để giả thêm evidence.

Chỉ đóng SAPI-05 khi 05A/05B đạt gates; SAPI-06 khi 06A đạt gates; SAPI-07 khi 07A–07E đạt gates. Merge không tự chuyển local proof thành CI proof. Không auto-merge hoặc triển khai production chỉ vì plan đã hoàn tất. Bước bắt đầu implementation được khuyến nghị là **SAPI-05A**; 05B và 06A có thể triển khai song song sau registry contract ổn định, tích hợp contract/auth files tuần tự.

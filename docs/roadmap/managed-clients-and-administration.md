# Roadmap SAPI-05–07 — Managed clients và Administration API/SDK

Ngày lập: **05/12/2026** (Asia/Bangkok). Source đối chiếu: [`d6777f65fff3ae0509e074bcf70928e5affda572`](https://github.com/chung6a8m/serenity-api/tree/d6777f65fff3ae0509e074bcf70928e5affda572), HEAD `main` sau PR #19.

PR #21–#28 đã merge tuần tự vào `main`, kết thúc tại [`5ad38d3`](https://github.com/chung6a8m/serenity-api/commit/5ad38d3239f0c0c0a2824b79e56c874d84c8fc95) ngày 05/12/2026 ICT. Tám increment giữ mức `LOCAL_VERIFIED`. SAPI-07F đã merge qua PR #31. PR #32 đã phục hồi SQL CI, regression tích hợp PR và Main CI [#47545388352](https://github.com/chung6a8m/serenity-api/actions/runs/47545388352) tại `74ac9e67` đạt `CI_VERIFIED`. [Hồ sơ CI](../evidence/SAPI-05-07/ci-recovery.md). [Closeout SAPI-05–07](../evidence/SAPI-05-07/closeout.md)

Yêu cầu của chủ dự án: đăng ký web/native client cho managed host; bổ sung quyền thao tác vào `/me`; quản trị tài khoản/vai trò/quyền đầy đủ trong phạm vi **Web API và Client SDK**. Roadmap tiếp nối [baseline SAPI-00–04 đã CLOSED](../evidence/SAPI-00-04/closeout.md), giữ nguyên mức xác nhận Development/synthetic của baseline.

Tài liệu này chốt phạm vi chức năng và các lựa chọn kỹ thuật cho kế hoạch. [Implementation plan](../superpowers/plans/2026-12-05-managed-clients-and-administration.md) chứa file targets, interfaces và các bước giao Codex; [acceptance matrix mở rộng](../verification/managed-clients-and-administration-acceptance.md) chứa oracle và bằng chứng bắt buộc. Các lựa chọn mới không được hồi tố ghi thành quyết định đã được chủ dự án phê duyệt trước đây.

## 1. Kết quả cần đạt và giới hạn

Sau khi đóng roadmap, một managed host có thể phục vụ đồng thời SPA và native desktop được operator đăng ký. Client lấy khả năng thao tác hiện tại qua `/api/v1/me`, rồi dùng SDK TypeScript hoặc .NET để quản trị users, roles, membership, direct permissions và role permissions qua API có phân quyền, concurrency và lỗi xác định.

Giữ một ASP.NET Core host, Serenity/Serene `10.12.0`, OpenIddict `7.10.1`, official EF Core authentication store, Serenity DAL cho dữ liệu nghiệp vụ và mục tiêu **0 patch core**. SDK .NET vẫn `net10.0`; SDK TypeScript tiếp tục không phụ thuộc corelib. Không nâng dependency chỉ để triển khai roadmap này.

**Trong phạm vi:** public web/native registrations; API và generated SDK; operator provisioning/bootstrap tối thiểu; test harness và ví dụ console/HTTP phục vụ kiểm chứng; migration, upgrade và tài liệu sử dụng liên quan trực tiếp.

**Ngoài phạm vi:** admin frontend/grid/dialog, ứng dụng mobile sản phẩm, confidential/BFF/M2M clients, dynamic client registration công khai, SaaS/tenant, nhiều host, SSO/directory, invitation/email recovery/2FA/impersonation, avatar/file storage, translation editor và production rollout. “Đầy đủ như Serenity” ở đây là parity chức năng **user/role/permission của public Serene tại source đã pin**, không phải toàn bộ StartSharp/Pro hoặc sao chép nguyên HTTP contract của UI.

Đăng ký client trong đợt này là **operator-managed manifest + lệnh reconcile**, không phải người dùng tự đăng ký OAuth application qua HTTP. Native proof đầu tiên dùng desktop/system browser và loopback; mobile custom scheme/claimed HTTPS chỉ mở khi có nền tảng và proof riêng.

## 2. Khoảng trống trên HEAD được đối chiếu

| Phần | Đã có | Cần hoàn thiện |
| --- | --- | --- |
| Managed registration | `AuthenticationMigration.ReadManagedClient` đọc một `Authentication:Client`; public Web, HTTPS callback; startup phát hiện drift | Nhiều client có loại rõ, native callback, lifecycle và cấu hình SDK theo môi trường |
| Current principal | `/me` giữ Subject/DisplayName nhưng chỉ chiếu `Warehouse:Read` | Quyền ghi Warehouse và operation capabilities cho mọi API được mở |
| Administration | Các Row User/Role/UserRole/UserPermission/RolePermission, permission services và migrations | Endpoints, DTO an toàn, command handlers, scopes, concurrency, bootstrap và SDK |
| Credentials/revocation | Modern hasher, legacy rehash, account revision, durable cleanup, permission generation | Tích hợp vào từng đường admin mutation trong cùng transaction cần thiết |
| Contract/tooling | OpenAPI 3.1, contract `1.2.0`, fixed action routes, TS/.NET SDK | Schemas/operations quản trị, password-safe DTO diagnostics và compatibility transitions |

Nguồn: [managed registration][head-registration], [MeController][head-me], [Administration Rows][head-admin], [UserCredentials][head-credentials], [generator][head-generator]. Đây là `SOURCE_REVIEWED`, không phải kiểm chứng chức năng mới.

## 3. Ma trận parity với Serene 10.12.0

| Chức năng upstream | Đầu ra API/SDK cần có | Increment |
| --- | --- | --- |
| User List/Retrieve | Phân trang/tìm kiếm/lọc; DTO không chứa credential hoặc trường nội bộ | 07A |
| User Create/Update | Username, DisplayName, Email; tạo credential theo policy; cập nhật sparse | 07B |
| User IsActive | `User/Update` nhận JSON boolean; khóa/mở khóa có lifecycle rõ | 07B, 07F |
| User Delete | Xóa vật lý có dọn associations do ứng dụng sở hữu; references nghiệp vụ cản xóa trả 409 | 07B |
| Admin đặt mật khẩu | `User/SetPassword` riêng; cùng hasher/policy và durable revocation | 07B |
| Role List/Retrieve/Create/Update/Delete | RoleId/RoleName/Version; delete có policy `RoleInUse` | 07A, 07C |
| UserRole List/Update | Đọc và thay toàn bộ tập role của user; một đường mutation công khai | 07A, 07C |
| UserPermission List/Update | Direct grant `true`, deny `false`, inherit bằng bỏ override khỏi tập | 07A, 07D |
| RolePermission List/Update | Tập permission grant-only, không có role deny | 07A, 07D |
| UserPermission ListRolePermissions | Đọc union quyền cấp từ role, phân biệt với direct overrides và kết quả hiệu lực | 07A |
| ListPermissionKeys | `Permission/List`: catalog key/title/group/implicit metadata và grantability | 07A |
| Permission evaluation | Dùng evaluator Serenity; bổ sung target-user effective query để SDK quản trị kiểm tra | 07D |

Nguồn chuẩn là [Serene Administration][upstream-admin] và [Extensions authorization][upstream-auth] tại commit `96f7432b8a8616bc545c010dcc47346d38a6c21b`. User/Role public Serene không có Undelete endpoint; `IsActive` là cập nhật, không phải soft-delete marker. Không tự thêm restore/trash workflow. `UserRow.Roles` upstream còn có `LinkingSetRelation`; DTO API không nhận field này, để mọi thay đổi membership đi qua `UserRole/Update` với cùng guard.

Các guard cấp quyền, concurrency, reserved superadmin name và last-root bên dưới là **bổ sung của dự án khi mở Web API**, không khẳng định public Serene đã thực thi sẵn. `PermissionGrantValidator` có trong public Serenity.Extensions, nhưng handlers Serene tại source pin chưa gọi nó; việc đăng ký DI đơn thuần không đủ.

## 4. SAPI-05: đăng ký managed clients

### 4.1. Manifest và reconciliation

Dùng `Authentication:Clients[]` với các field: `ClientId`, `DisplayName`, `Kind` (`Web`/`Native`), `RedirectUris`, `AllowedScopes`, `AllowRefresh`, `BrowserOrigins`, `Enabled`. ClientId là định danh không đổi; rename là tạo registration mới. Không có secret cho public client.

Cả hai loại dùng Authorization Code + **S256 PKCE**, exact issuer/audience và code/refresh binding hiện có. Các scope nghiệp vụ chỉ thuộc allowlist do server công bố. `offline_access` chỉ cấp khi `AllowRefresh`; thêm scope cấu hình không nâng scope của token/family đang có. Client mới chỉ xin scope đã được đăng ký; vai trò của user không thay scope.

Lệnh dự kiến `--reconcile-clients plan|apply` chạy trong quy trình vận hành một host, không mở HTTP admin endpoint. `plan` xuất diff đã che dữ liệu nhạy cảm; `apply` dùng official OpenIddict application manager/store và transaction cùng metadata ứng dụng. Reapply manifest giống nhau là no-op. Startup/readiness kiểm tra drift, không tự sửa registrations. Việc thiếu entry được hiển thị rõ là disable/remove trong plan; apply chỉ tác động inventory managed-owned, không quét xóa applications ngoài quyền sở hữu.

Một bước upgrade chuyển cấu hình đơn `Authentication:Client` thành entry Web tương đương, giữ ClientId/callback và quyền cũ. Nếu cấu hình cả singular và plural thì báo lỗi thay vì chọn ngầm. Migration legacy registration/family phải quy định rõ: lần áp dụng đầu tiên cho phép operator lên lịch đăng nhập lại, không tự gán token cũ cho một registration mới. Giữ tombstone/generation bền vững để disable → enable, remove → recreate hoặc rollback manifest không phục hồi credential cũ.

### 4.2. Callback và CORS

| Web | Native desktop |
| --- | --- |
| HTTPS redirect exact; origins khai báo riêng, không wildcard/userinfo/fragment | System browser; HTTP loopback literal `127.0.0.1` hoặc `[::1]`; scheme/host/path exact, cho phép port tạm thời |
| Origin chỉ cho client tương ứng; không `AllowCredentials` cho bearer API | Không bổ sung browser origin và không dùng embedded webview |
| HTTP localhost chỉ trong proof Development riêng | Listener chỉ bind loopback, state/PKCE theo transaction, callback nhận một lần rồi đóng |

Kiểm chứng ngoại lệ loopback port trên OpenIddict **7.10.1 đã pin** trước khi kết luận hỗ trợ; nếu cần adapter thì giới hạn đúng native loopback, không mở wildcard URI. [RFC 8252 §7.3/§8.3/§8.4][rfc8252] là yêu cầu protocol; [OpenIddict PKCE][oidc-pkce] mô tả enforcement của thư viện.

Preflight chưa có validated client/token: chỉ dùng union origins của registrations Web đang bật. Response thực phải áp dụng origin của registration đã xác thực bằng client binding ở token endpoint hoặc bearer family ở API. Một origin được đăng ký cho A không tự đọc response của B. Không dùng Origin như credential; caller không có Origin vẫn qua đủ authentication/authorization. Cookie login/logout giữ antiforgery như baseline.

### 4.3. Lifecycle và bảo đảm commit

Bind issuance, authorization code và token family với registration instance/generation. Kiểm tra current registration ở authorize, code exchange, refresh **và access**, không chỉ lúc đăng nhập. Disable/remove hoặc thay đổi bảo mật (type, callback, origin, scope, refresh policy) chặn generation cũ; đổi tên hiển thị không cần thu hồi.

Durable state là authority; cleanup OpenIddict lỗi không làm token dùng lại được. Race registration change với issuance/refresh/write phải có thứ tự commit xác định; extend transaction guard hiện có cho Warehouse và admin mutations. Request bắt đầu sau commit thu hồi bị chặn; write đang chạy phải commit trước boundary hoặc fail theo guard. Client khác không bị thu hồi cùng. SQL authority lỗi tiếp tục fail closed; không thay đổi strict refresh/lost-ACK policy.

Registration metadata và official stores nằm trong `AuthDbContext`/schema `auth`; không thay official application store bằng custom store. Runbook đầu tiên dùng maintenance/reconcile/restart, không xây hot-reload hoặc multi-node propagation. Thứ tự khóa SQL giữa client/account/family và target phải được ghi cùng implementation và kiểm race thật.

## 5. SAPI-06: `/me` phản ánh khả năng thao tác

Giữ `Subject: string`, `DisplayName: string`, `Permissions: string[]`; bổ sung `Operations: string[]` gồm **OpenAPI operationId ổn định** của routes đã tồn tại. Danh sách sorted/deduplicated, không phát hành trước tên operations chưa implement.

`Operations` được tính bằng: account/session/registration đang hợp lệ, token scopes, allowed scopes của client hiện tại, và `IPermissionService` hiện hành. Không gom raw UserPermissions/RolePermissions để tự viết permission engine; không nhúng quyền lâu dài trong JWT.

| Operation | Scope cần có | Permission cần có |
| --- | --- | --- |
| `WarehouseList`, `WarehouseRetrieve`, `WarehouseLookup` | `warehouse.read` | `Warehouse:Read` |
| `WarehouseCreate` | `warehouse.read` + `warehouse.write` | `Warehouse:Read` + `Warehouse:Create` |
| `WarehouseUpdate` | `warehouse.read` + `warehouse.write` | `Warehouse:Read` + `Warehouse:Update` |
| `WarehouseDelete` | `warehouse.read` + `warehouse.write` | `Warehouse:Read` + `Warehouse:Delete` |
| `GetMe`, `ListSessions`, `RevokeSession`, `RevokeAllSessions` | Giữ policy phiên hiện có | Own-session rules tiếp tục kiểm tại endpoint |
| `Admin*` read operations | `administration.read` | `Administration:Security` |
| `Admin*` write operations | `administration.read` + `administration.write` | `Administration:Security`; thêm policy đối tượng/grant |
| `AdminUserCreate`, `AdminUserSetPassword` | Hai scope administration | `Administration:Security` + `Administration:Credentials` |

`Permissions` giữ key Serenity công khai có ít nhất một operation được phép tương ứng: Warehouse Read/Create/Update/Delete; `Administration:Security` cho admin scope đọc hợp lệ; `Administration:Credentials` khi có credential operation hợp lệ. Một key Security không có nghĩa client được gọi mọi admin write: SDK sử dụng `Operations` để xác định nút/lệnh. `AdminUserUpdate` còn kiểm Credentials khi payload đổi Username/Email; đây là điều kiện theo payload, không phải cam kết từ operation snapshot.

`/me` là snapshot theo caller/client, không cấp quyền trên từng record hoặc từng target account. Policy last-root, target protection, record scope, concurrency và input validation vẫn nằm tại endpoint. Role/direct permission commit phải ảnh hưởng lần gọi kế tiếp bằng **cùng bearer** qua `PermissionGeneration`; không buộc refresh chỉ để thấy quyền mới. Thay caller/client/authority phải bỏ profile cũ; sau 403 hoặc lệnh thay quyền SDK có thể đọc lại, không cache quyền như authority.

Đăng ký operation mapping dùng chung hoặc có test đối chiếu với endpoint/OpenAPI metadata. Giữ bearer-only, `Cache-Control: no-store`, 401 cho credential không hợp lệ, 403 khi thiếu quyền/scope, 503 khi authority không khả dụng. Không đưa quyền của user khác vào `/me`.

## 6. SAPI-07: Administration API

### 6.1. Routes và DTO

Giữ action routes fixed dưới `/api/v1/Administration/...`; tất cả dưới đây là **POST có JSON body**, success 200 object. Điều này phù hợp native Serenity commands và generator hiện tại, không yêu cầu viết lại generator cho path/query parameters.

| Route suffix | OperationId | Increment mở route |
| --- | --- | --- |
| `User/List`, `User/Retrieve` | `AdminUserList`, `AdminUserRetrieve` | 07A |
| `User/Create`, `User/Update`, `User/Delete`, `User/SetPassword` | `AdminUserCreate`, `AdminUserUpdate`, `AdminUserDelete`, `AdminUserSetPassword` | 07B |
| `Role/List`, `Role/Retrieve` | `AdminRoleList`, `AdminRoleRetrieve` | 07A |
| `Role/Create`, `Role/Update`, `Role/Delete` | `AdminRoleCreate`, `AdminRoleUpdate`, `AdminRoleDelete` | 07C |
| `UserRole/List`, `UserRole/Update` | `AdminUserRoleList`, `AdminUserRoleUpdate` | 07A, 07C |
| `UserPermission/List`, `UserPermission/Update` | `AdminUserPermissionList`, `AdminUserPermissionUpdate` | 07A, 07D |
| `UserPermission/ListRolePermissions` | `AdminUserPermissionListRolePermissions` | 07A |
| `UserPermission/Effective` | `AdminUserPermissionEffective` | 07D |
| `RolePermission/List`, `RolePermission/Update` | `AdminRolePermissionList`, `AdminRolePermissionUpdate` | 07A, 07D |
| `Permission/List` | `AdminPermissionList` | 07A |

Dùng DTO prefix `Admin`, không serialize trực tiếp UserRow hoặc đổi nghĩa Warehouse DTO. UserId/RoleId là `int32` dương; Subject vẫn string. Public User gồm UserId, Username, DisplayName, Email nullable, IsActive dạng JSON boolean và Version; Role gồm RoleId, RoleName, Version. Không lộ association ID int64.

Create User nhận InitialPassword write-only và Username/DisplayName/Email. Server khởi tạo tài khoản active theo Serene. Update nhận `{UserId, Version, Entity}` với fields Username/DisplayName/Email/IsActive được allowlist. Omitted giữ nguyên giá trị. `Email: null` xóa email. Null cho required fields, số ở IsActive và unknown/case-wrong fields trả 400. Password/Roles/Permissions/Source/audit/normalized/revision/image fields không được ghi qua Entity. Credential change đi riêng qua `SetPassword`.

User/Role List và Permission catalog: default Take 50, max 200, trả Take/More và TotalCount theo policy đã công bố. Search/sort/filter allowlist typed; User search Username/DisplayName/Email, filter IsActive/RoleId; Role search RoleName; sort có ID/key tie-breaker. Không nhận arbitrary Criteria/IncludeColumns để đọc hoặc lọc credential fields. Body admin default cap 64 KiB; riêng full-set association commands cap 1 MiB, max 1000 entries và permission key max 100 ký tự, để cả JSON Unicode-escaped từ SDK còn round-trip được. Search max 100 ký tự, tối đa 3 sort fields; string độ dài theo Row/policy. Limits phải hiện trong schema và HTTP tests. 07A chứng minh full-set read/SDK decode; 07C và 07D lần lượt chứng minh List → UserRole.Update và List → Permission.Update ở biên số lượng/byte của cả hai SDK, khi write routes thực sự mở.

Association List dùng riêng semantics **đọc toàn bộ tập** với Version, không nhầm thành page list. Nếu dữ liệu hiện hữu vượt 1000, trả lỗi `AssociationSetTooLarge` và hướng dẫn operator xử lý; không truncate. `Update` thay nguyên tập: array bắt buộc, vắng/null trả 400, `[]` là xóa hết; duplicate/unknown IDs hoặc keys trả 400. Chỉ các keys catalog hiện hành được thêm; stale keys đã lưu vẫn đọc và được remove để sửa dữ liệu.

HTTP errors giữ ServiceError và mã ổn định: input/schema/key không có catalog `400 InvalidRequest`/`PermissionNotListed`; body quá lớn413; scope/permission/target denial403 (gồm `PermissionGrantDenied`, `ProtectedAccount`, `SelfMutationDenied`); missing target404; `409 AdministrationVersionConflict`, `DuplicateUsername`, `DuplicateRoleName`, `UserInUse`, `RoleInUse`, `LastActiveSuperAdmin`, `AssociationSetTooLarge`; throttle429 và authority outage503. Map exceptions upstream có chủ đích, không mặc định mọi ValidationError là400. Không tiết lộ target account trước authorization.

### 6.2. Grant/deny/inherit và catalog

User override là `{PermissionKey, Granted: true|false}`; key vắng khỏi direct set nghĩa inherit. Role chỉ lưu grant keys. `ListRolePermissions` trả tập grant từ roles, không gọi đó là effective rights. `Effective` trả `{UserId, IsActive, Permissions, Version}` cho target, không có token/client scope để so trực tiếp với `Operations` của caller. Account inactive hoặc source không hỗ trợ trả Permissions rỗng; account active dùng current canonical principal và cùng evaluator. Version ở effective/role-derived reads chỉ là UserVersion, không version của toàn permission graph; không cache kết quả theo riêng giá trị này. Đây không phải lời bảo đảm lần đăng nhập tiếp theo sẽ vượt mọi throttling/setup policy.

Đọc quyền target qua immutable target principal/evaluator riêng dùng lại Serenity services. Không đổi `HttpContext.User`, không thay singleton/ambient user accessor. Test song song A/B/A phải chứng minh caller authorization và audit actor không bị đổi theo target.

Riêng `IUserGrantedPermissionsProvider` dùng cho **bảo vệ target khi admin mutation** phải xét quyền/implications đang được gán kể cả khi target inactive hoặc chưa đăng nhập được. Không dùng shortcut Permissions rỗng của response Effective cho provider này: reset rồi activate một tài khoản privileged vẫn phải bị chặn nếu actor không được grant quyền target. Tách bước đánh giá retained assignments khỏi bước projection availability của API, dùng cùng semantics quyền upstream.

Giữ semantics source pin: direct deny thông thường chặn role grant; superadmin bypass được xét trước; direct implicit grant có thể ghi đè deny của key được imply. Expansion trong [user evaluator][upstream-user-permissions] và [role evaluator][upstream-role-permissions] đã pin không phải thuật toán transitive closure tổng quát. Vì vậy không công bố “deny luôn thắng” hay tự đổi evaluator. Catalog lấy từ `IPermissionKeyLister`, không có CRUD tự tạo permission string; title/group/implicit metadata chỉ để client trình bày.

### 6.3. Quyền quản trị và bảo vệ tài khoản

Giữ `Administration:Security` làm permission nền. Thêm `Administration:Credentials` cho create có InitialPassword, đặt password cho **người khác**, đổi Username/Email. `SetPassword` từ chối self-target; self-service password change hiện có giữ yêu cầu current password và không được thay bằng command admin. Không mở thêm bearer self-service flow trong roadmap này.

Tích hợp public [IPermissionGrantValidator implementation][upstream-grants] và app `IUserGrantedPermissionsProvider`, với policy tường minh: `Grantable = ""`, `HolderOnly = "*"`, `SuperAdminOnly = "Administration:Security, Administration:Credentials"`, `UseDefaultTiers = true`. Áp dụng `ValidateListed` cho key mới, `ValidateGrants` cho mọi key thêm/xóa/đổi true↔false, kể cả implicit consequences, và target-account/role-membership checks. Không chỉ gọi validator ở màn hình gán quyền rồi để UserRole/User.Update/Role.Delete bypass. Không tạo cơ chế role hierarchy/maker-checker riêng.

`PermissionService:SuperAdmins` mặc định dựa trên username `admin`; mọi tên cấu hình trong tập này là **reserved**. API cấm tạo/rename vào hoặc ra khỏi tên superadmin; case/normalization tương đương cũng bị chặn. Operator bootstrap tạo hoặc khởi tạo tài khoản root đã cấu hình, qua secret input bảo vệ, không command-line password, không default password, không anonymous bootstrap HTTP. CLI provisioning chạy offline sau migrations và trước HTTP readiness, không đòi đã có root hoặc bearer admin; traffic bình thường chỉ mở sau khi root, registrations và schema hợp lệ. Chạy lại bootstrap không reset credential root đã khởi tạo.

Managed administration phải duy trì **ít nhất một configured SuperAdmin active có local credential dùng được**. Profile này từ chối cấu hình SuperAdmins rỗng (dù upstream cho phép); bootstrap/reconcile cấu hình kiểm invariant; đổi tập SuperAdmins cần quy trình operator và kiểm readiness. Self-disable/delete bị từ chối. Chỉ superadmin khác có thể xử lý root target; disable/delete root cuối bị chặn trong cùng SQL transaction và serialized guard, kể cả hai actor chạy đồng thời. Nhờ root được bảo vệ và evaluator bypass, thay role/direct overrides không thể làm mất mọi quyền khôi phục quản trị; không đếm riêng các rows có `Administration:Security` để suy ra an toàn.

Tất cả admin mutations kiểm lại caller/client/account/family và quyền hiện hành sau khi lấy lock cần thiết. Không dùng kết quả grantability đã cache trước transaction làm quyết định cuối. Race caller bị demote/revoke với một command cấp quyền phải có commit ordering được kiểm chứng. Grantability trong catalog là gợi ý tại thời điểm đọc, không là authorization receipt.

### 6.4. Concurrency, delete và audit

07A tạo migration/version bumps trước khi publish read DTO có Version; 07B–07D tiêu thụ compare-and-mutate. Dùng GUID opaque `Version` nghiệp vụ riêng: User Version thay khi profile/state/password/roles/direct overrides thay; Role Version thay khi tên/permission set thay. Không dùng SecurityRevision hoặc PermissionGeneration làm Version. Tất cả update/delete/set-password/association replacement phải compare expected Version và mutate trong cùng transaction; missing/malformed trả 400, stale trả `409 AdministrationVersionConflict`. Create trả ID/Version mới.

Mọi write path đang bật, gồm self password change/rehash có thay dữ liệu credential và operator provisioning, phải duy trì Version tương ứng; migration hoặc trigger cần cover đường SQL trực tiếp do ứng dụng sở hữu. Credential rehash không được vô cớ nâng SecurityRevision/logout. Thiết kế version bump phải tránh đổi GUID hai lần do cả handler và trigger hoặc trả Version trước trigger.

User disable/SetPassword/delete tiếp tục sử dụng account revision + durable cleanup hiện có; credential writer cần overload tham gia UoW của command, không gọi `SetPassword` hiện tại rồi coi hai connection/transactions là một. Username change giữ Subject theo UserId và lần request sau resolve canonical username mới. Permission/membership mutations dùng generation invalidation; không tự logout mọi user chỉ vì dùng nhầm security revision.

User Delete là physical delete cùng cleanup UserRoles/UserPermissions và account cleanup intent; chỉ cleanup bảng phụ thực sự tồn tại trong inventory của dự án, không thêm UserPreferences chỉ để copy handler seed; nếu references nghiệp vụ khác ngăn xóa thì rollback và trả `UserInUse`. RoleName được trim và duy nhất theo case-insensitive collation đã công bố, vì evaluator có `Role:<name>`; duplicate trả `409 DuplicateRoleName`. Upgrade gặp tên trùng phải báo rõ để operator sửa, không tự gộp role/grants. Đây là constraint thêm của dự án. Virtual `Role:<RoleName>` trong evaluator còn có thể imply permission: role create/rename, membership và grant changes phải tính cả authority delta từ tên cũ/tên mới, không chỉ stored RolePermissions. Tên tham gia rule cho quyền nhạy cảm phải qua cùng grant policy; test rename một role có members vào tên imply Security/Credentials. Không lưu virtual Role key thành assignable permission. Phạm vi hiện tại chưa có endpoint gate trực tiếp theo bare `Role:<name>`; nếu bổ sung sau phải mở rộng policy/acceptance tương ứng. Phân biệt raw grant sources với keys đã expand khi gọi ValidateGrants, vì validator cũng expand một cấp; fixture `Role:A → B → C` phải giữ effective result một cấp và ghi rõ nếu grant governance có hạn chế chặt hơn, không sửa evaluator thành recursive closure. Role Delete trả `RoleInUse` khi còn user membership; role trống được xóa cùng RolePermissions trong một transaction. Policy này được ghi là lựa chọn API của dự án, không gọi là cascade mặc định Serene.

Ghi security mutation audit actor/target/operation/correlation/outcome và changed field/key names có giới hạn; không ghi password/token/body credential. Successful mutation audit/cleanup intent cần commit nhất quán với dữ liệu. Dùng logging/audit hạ tầng ứng dụng hiện có, chỉ thêm bảng audit nhỏ nếu cần bảo đảm transaction; không đưa hệ thống audit UI vào scope. Không reset retry/throttle history tùy tiện khi admin đổi profile.

## 7. Contract, SDK và migration

SAPI-06A dự kiến phát hành contract **1.3.0** trên `/api/v1`, theo cơ chế Development transitions đã dùng cho 1.1 → 1.2. Bổ sung `Operations` vào response schema đóng **cần migration cho consumer validate schema cũ**; không gọi thay đổi này là tương thích với mọi client. Server mới luôn trả field này; rollout host trước, SDK mới sau. Kiểm SDK 1.2 hiện có vẫn đọc host mới; strict consumers chuyển schema có chủ đích. SDK mới yêu cầu host tối thiểu 1.3, không suy quyền khi field thiếu.

07A bổ sung server-owned scope → resource mapping trong AuthorizationController: `administration.read`/`administration.write` cùng ánh xạ tới API audience hiện có (`warehouse-api`), giữ tương thích Warehouse. Không còn điều kiện chỉ `warehouse.read` mới được gắn resource. Client admin-only phải lấy/refresh access token và gọi `/me`/admin được, còn Warehouse bị từ chối vì thiếu scope; tên audience hiện có không là một quyền Warehouse.

Các increment 07 thêm routes/DTO với phiên bản minor kế tiếp tại thời điểm merge, giữ operation IDs và payload đã công bố. Mỗi PR sửa host schema, snapshot, generation, tests và transition hash cặp baseline/candidate cùng nhau; không ghi hash giả trước khi export host thật. Không publish routes chưa tồn tại để làm schema trông hoàn chỉnh.

DTO chứa InitialPassword/NewPassword phải có `writeOnly` và marker nhạy cảm, đồng thời generator C# không để `record.ToString()`/PrintMembers lộ giá trị. TS transport và C# transport không log body; lỗi/snapshots/examples dùng synthetic markers an toàn, không chứa password thật. Không thêm secret retention vào draft/cache dùng chung.

Các command mới đều `x-safe-to-replay=false`; SDK không tự gửi lại sau timeout/5xx/cancel/lost ACK. Đọc lại state/Version hỗ trợ đối soát nhưng **Version đổi không chứng minh command vừa gửi đã thành công**, nhất là SetPassword. UI/consumer phải nhận outcome unknown, giữ input không nhạy cảm theo policy và yêu cầu thao tác rõ ràng; không tạo hệ thống idempotency tổng quát trong roadmap này.

Mỗi increment xuất SDK và tests liên quan ngay. 07E kiểm thêm `npm pack`/`dotnet pack` và hai consumer tách server project; không publish lên registry ngoài khi chưa có yêu cầu. OAuth adapters tiếp tục dùng thư viện đã pin; SDK/probes nhận authority/client ID/scopes/redirect profile, storage partition theo authority + client ID + subject. Windows DPAPI/memory policy hiện tại giữ nguyên; không hứa vault bền vững trên các OS chưa kiểm chứng.

## 8. Increment, dependency và thứ tự ưu tiên

| Increment | Đầu ra có thể review độc lập | Phụ thuộc | Trạng thái |
| --- | --- | --- | --- |
| **SAPI-05A** | Registry nhiều managed public clients, reconcile/migration, callback/CORS và lifecycle guards phía host | Baseline 00–04 | [Bằng chứng LOCAL_VERIFIED](../evidence/SAPI-05A/closeout.md) |
| **SAPI-05B** | Profile cấu hình và OAuth integration của hai SDK/probe; native ephemeral loopback; managed web/native HTTP proof | 05A | [Bằng chứng LOCAL_VERIFIED](../evidence/SAPI-05B/closeout.md) |
| **SAPI-06A** | `/me` Permissions/Operations Warehouse + session, contract 1.3 và cả hai SDK | 05A | [Bằng chứng LOCAL_VERIFIED](../evidence/SAPI-06A/closeout.md) |
| **SAPI-07A** | Bootstrap root, admin scopes/policy, Version schema; User/Role/association reads và catalog + SDK | 05A, 06A | [Bằng chứng LOCAL_VERIFIED](../evidence/SAPI-07A/closeout.md) |
| **SAPI-07B** | User Create/Update/IsActive/Delete/SetPassword, Version, revocation, root safeguards và SDK | 07A | [Bằng chứng LOCAL_VERIFIED](../evidence/SAPI-07B/closeout.md) |
| **SAPI-07C** | Role CRUD và UserRole replacement, version/target/grant guards, SDK | 07B | [Bằng chứng LOCAL_VERIFIED](../evidence/SAPI-07C/closeout.md) |
| **SAPI-07D** | User override/RolePermission replacement, effective query, full permission oracle, SDK | 07C | [Bằng chứng LOCAL_VERIFIED](../evidence/SAPI-07D/closeout.md) |
| **SAPI-07E** | Hai consumer SDK dùng quản trị xuyên suốt trên managed host; upgrade/packaging/closeout | 05B, 07D | [Bằng chứng LOCAL_VERIFIED](../evidence/SAPI-07/closeout.md#sdk-đóng-gói-và-vận-hành) |
| **SAPI-07F** | Kiểm chứng authority, role, username và FK trên SQL, ma trận `/me`, audit delta và evidence có checksum | 07E | [Hồ sơ SAPI-07F](../evidence/SAPI-07F/closeout.md) |

Ưu tiên triển khai **05A, sau đó 06A**. Có thể nghiên cứu/spec/test trước song song; implementation 06A dùng registry đã có ở 05A để tránh hai bộ client policy. 05B có thể chạy song song 06A và chuỗi 07 sau 05A. 07A→07B→07C→07D giữ thứ tự để grant/version/root safeguards tồn tại trước khi mở mutation phụ thuộc. 07E chỉ kiểm sự kết hợp; không dời kiểm chứng bảo mật bắt buộc của 05A–07D tới cuối.

```mermaid
flowchart TD
    B["Baseline SAPI-00–04"] --> C["05A Managed registry"]
    C --> M["06A Me capabilities"]
    C --> S["05B SDK managed login"]
    C --> R["07A Admin reads và bootstrap"]
    M --> R
    R --> U["07B User lifecycle"]
    U --> G["07C Roles và membership"]
    G --> P["07D Permissions"]
    P --> E["07E Integrated closeout"]
    S --> E
    E --> F["07F Administration security và evidence"]
```

Một increment ưu tiên một PR; nếu implementation quá lớn, tách PR trong cùng mã cha theo vertical slice có bằng chứng. Không merge endpoint mutation có guard còn placeholder. Chưa đặt ngày hoàn thành giả định: thời lượng phụ thuộc capability SQL/browser và kết quả proof native port/transaction; dependency và exit gate là cam kết của roadmap.

## 9. Điều kiện closeout và trở ngại đã biết

Mỗi increment phải đạt acceptance thuộc nó, host OpenAPI byte-matched, SDK generation/compile/round-trip, error và endpoint inventory kiểm chứng, migration fresh/upgrade khi có schema. SQL/security/transaction cần **real SQL**; browser/native loopback và origin cần **HTTP/browser thực**. Ghi SHA, environment, commands và artifacts đã che secrets theo [evidence policy](../verification/evidence-policy.md). Source review không thay runtime evidence.

HEAD `d6777f6` có [Main CI #47498390740](https://github.com/chung6a8m/serenity-api/actions/runs/47498390740) thất bại ở bước khởi động SQL do image digest trả `manifest unknown` (job `145606610991`, exit 125); build và contract/SDK trước đó đã chạy thành công. Trước runtime acceptance, khôi phục một SQL image có provenance/pin hợp lệ hoặc chạy môi trường SQL tương đương với evidence rõ. Không đổi test thành skip, nới assertion hoặc coi CI SQL chưa chạy là PASS. Đây là dependency kiểm chứng, không phải yêu cầu triển khai production.

Bổ sung sau PR #32: pin SQL Server 2022 CU27-GDR1 đã chạy thành công cả PR CI và Main CI tại `74ac9e67`, 281 PASS, 0 FAIL và 1 explicit skip. Blocker SQL gate đã đóng trong phạm vi CI synthetic; giới hạn evidence xem [CI recovery](../evidence/SAPI-05-07/ci-recovery.md).

Giữ các finding ngoài phạm vi ở [backlog bàn giao](../operations/sapi-04b-handoff.md): username/CSRF source mutants chưa có evidence không được đóng chỉ vì có regression mới; backlog ingress/topology/RTO-RPO không được nhập mặc định vào roadmap API/SDK này. Create reconciliation đã sửa ở PR #16 không mở lại như việc còn thiếu.

**Hoàn tất toàn roadmap khi:** operator đăng ký được web/native managed clients; cả hai SDK đăng nhập và gọi `/me` đúng quyền; parity matrix User/Role/Permission có HTTP + SQL + SDK evidence; scopes/target protection/concurrency/revocation không đi vòng; upgrade từ baseline và downgrade procedure an toàn được mô tả; không phát sinh Serenity core patch hoặc frontend dependency chưa giải trình. Closeout vẫn chỉ xác nhận môi trường đã chạy proof.

[head-registration]: https://github.com/chung6a8m/serenity-api/blob/d6777f65fff3ae0509e074bcf70928e5affda572/src/SerenityApi.Web/Authentication/AuthenticationMigration.cs
[head-me]: https://github.com/chung6a8m/serenity-api/blob/d6777f65fff3ae0509e074bcf70928e5affda572/src/SerenityApi.Web/Authentication/MeController.cs
[head-admin]: https://github.com/chung6a8m/serenity-api/tree/d6777f65fff3ae0509e074bcf70928e5affda572/src/SerenityApi.Web/Modules/Administration
[head-credentials]: https://github.com/chung6a8m/serenity-api/blob/d6777f65fff3ae0509e074bcf70928e5affda572/src/SerenityApi.Web/Modules/Common/AppServices/UserCredentials.cs
[head-generator]: https://github.com/chung6a8m/serenity-api/blob/d6777f65fff3ae0509e074bcf70928e5affda572/scripts/api-contract.mjs
[upstream-admin]: https://github.com/serenity-is/Serenity/tree/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Modules/Administration
[upstream-auth]: https://github.com/serenity-is/Serenity/tree/96f7432b8a8616bc545c010dcc47346d38a6c21b/common-features/src/extensions/Modules/Authorization
[rfc8252]: https://www.rfc-editor.org/rfc/rfc8252#section-7.3
[oidc-pkce]: https://documentation.openiddict.com/configuration/proof-key-for-code-exchange
[upstream-user-permissions]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/common-features/src/extensions/Modules/Authorization/BasePermissionServiceT.cs
[upstream-role-permissions]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/common-features/src/extensions/Modules/Authorization/BaseRolePermissionServiceT.cs
[upstream-grants]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/common-features/src/extensions/Modules/Authorization/PermissionGrantValidator.cs

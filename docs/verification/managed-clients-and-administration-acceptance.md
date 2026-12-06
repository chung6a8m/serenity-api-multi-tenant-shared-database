# Acceptance matrix SAPI-05–07 — Web API và Client SDK

Ma trận theo dõi **46 ID** theo [roadmap/spec](../roadmap/managed-clients-and-administration.md). [Closeout SAPI-05–07](../evidence/SAPI-05-07/closeout.md) liên kết kết quả và giới hạn theo từng ID. Không sửa lại kết quả của [ma trận baseline SAPI-00–04](acceptance-matrix.md).

Bổ sung cho ACC-EXTOPS-003: [CI recovery](../evidence/SAPI-05-07/ci-recovery.md) ghi nhận PR #32 và Main CI #47545388352 tại `74ac9e67` regression `CI_VERIFIED` trên source tích hợp SAPI-05–07F (281 PASS, 0 FAIL, 1 explicit skip); raw artifacts đã được đối chiếu độc lập. Không suy rộng kết quả CI suite sang toàn bộ 46 ID hay các proof browser/native/restore/mutation riêng.

Mỗi ID cần evidence link, source SHA, environment, command/test, expected/actual và giới hạn theo [evidence policy](evidence-policy.md). `SQL` nghĩa SQL Server thật; `HTTP` nghĩa host thật khi liên quan protocol/process/CORS/native listener; TestServer có thể kiểm boundary/body nhưng không thay browser/process proof. `SDK × 2` nghĩa cả generated TypeScript và .NET. Mocks chỉ là test bổ sung, không là bằng chứng transaction/revocation. `SOURCE_REVIEWED` không chuyển dòng thành PASS.

## SAPI-05A — Registry và enforcement phía host

| ID | Oracle phải chứng minh | Bằng chứng tối thiểu |
| --- | --- | --- |
| ACC-MCLIENT-001 | Manifest Web + Native được nhận; duplicate/reserved proof IDs, unknown scope, secret/public mismatch, singular+plural, invalid kind/URI đều bị từ chối rõ. Chỉ managed-owned inventory được reconcile. | Config tests, official-store SQL state |
| ACC-MCLIENT-002 | Web chỉ exact HTTPS callback/origin; Native loopback IP literal nhận port tạm thời, giữ exact scheme/host/path. Missing/wrong/plain PKCE, non-loopback HTTP, wildcard, fragment/userinfo không dùng được. | Pinned OpenIddict source review + real HTTP code flow/negative cases |
| ACC-MCLIENT-003 | Plan không mutate; apply create/no-op/security-update/display-name-update/disable/remove đúng diff. Official application, generation/tombstone và cleanup intent cùng commit/rollback; trùng ID của app ngoài ownership báo conflict. | SQL before/after, injected failure, repeat apply |
| ACC-MCLIENT-004 | Singular legacy chuyển sang plural có fingerprint đối chiếu; family chưa bind generation phải reauthenticate theo runbook. Drift startup không tự sửa/mở rộng; thiếu config không vô tình xóa apps ngoài managed inventory. | Upgrade snapshot, readiness/startup and reconcile logs |
| ACC-MCLIENT-005 | Disable/remove/security-change chặn authorize/code/refresh/access generation cũ; enable/recreate/rollback config không hồi sinh old credentials. Display-name-only không thu hồi; client B không bị ảnh hưởng khi A đổi. | SQL + HTTP, restart and stale-token attempts |
| ACC-MCLIENT-006 | Barrier races issuance/refresh/write với registration change giữ commit ordering đã công bố. Cleanup lỗi/restart không khôi phục access; SQL outage fail closed. | Deterministic SQL concurrency and failure injection |
| ACC-MCLIENT-007 | Preflight union chỉ gồm origins của enabled Web clients; actual response bound đúng client. Origin của A không đọc token/API response B; native không thêm CORS; no AllowCredentials; cookie auth vẫn có CSRF. | Real browser HTTP + endpoint/header tests |

## SAPI-05B — Managed SDK login

| ID | Oracle phải chứng minh | Bằng chứng tối thiểu |
| --- | --- | --- |
| ACC-MCLIENT-008 | Cùng managed host, Web và Native nhận cấu hình authority/client/scopes thay proof IDs. Native system browser dùng ephemeral loopback, callback state mismatch/replay/timeout bị chặn và listener đóng. | Browser + native process evidence, SDK/probe config tests |
| ACC-MCLIENT-009 | Code/refresh của client A không đổi thành token B; scope/audience/callback vẫn bound đúng qua refresh. Thử cross-client không hủy credential hợp lệ của client khác ngoài policy đã chứng minh. | Real HTTP OAuth requests + SQL family state |
| ACC-MCLIENT-010 | Session storage/cache partition authority + client ID + subject; logout/user switch không dùng nhầm profile/token. Lost refresh ACK giữ strict reauthentication; native SQL-authority 503 không bị hiểu thành invalid credential hoặc auto-retry token. | SDK × 2 + SQL/Kestrel process proof, redacted logs |

## SAPI-06A — `/me` capabilities

| ID | Oracle phải chứng minh | Bằng chứng tối thiểu |
| --- | --- | --- |
| ACC-ME-001 | Reader/writer/denied và mọi tổ hợp read/write scope × Read/Create/Update/Delete permission phản ánh cùng prerequisite như Warehouse endpoint; thiếu Read không được công bố write. | SQL permission fixtures + `/me`/actual-operation assertions |
| ACC-ME-002 | Operations sorted/deduplicated, khớp stable operationIds đã mở trong endpoint/OpenAPI inventory; không công bố operation chưa tồn tại. Permissions tương thích không đồng nghĩa mọi thao tác admin. | Contract/metadata checks, SDK × 2 deserialize |
| ACC-ME-003 | Warm cache trước direct/role revoke, cùng bearer gọi request sau commit thấy `/me` và endpoint cập nhật; scope hoặc policy client thiếu không được bù bằng superadmin permission. | SQL mutation + warmed-cache HTTP test |
| ACC-ME-004 | Anonymous/cookie-only/revoked/malformed bearer nhận401; authority outage503; no-store. Parallel callers A/B/A, username rename và subject stability không lẫn profile/audit. | HTTP/auth regression including current canonical identity |
| ACC-ME-005 | Host export = schema snapshot; generated SDK mới compile/read Operations. SDK 1.2 thực tế còn đọc được host mới; strict-schema consumer có migration; new SDK thiếu field từ old host không suy ra quyền. | Host-first compatibility matrix, transition hashes, SDK × 2 |
| ACC-ME-006 | SDK không lấy permission từ JWT decode; đổi authority/client/subject bỏ cache. 403 dẫn đến profile refresh theo policy nhưng không replay mutation; record denial vẫn có thể xảy ra dù operation được công bố. | SDK × 2 transport/profile tests + record-scope HTTP fixture |

## SAPI-07A — Bootstrap, admin reads và policy

| ID | Oracle phải chứng minh | Bằng chứng tối thiểu |
| --- | --- | --- |
| ACC-ADMIN-001 | Fresh database provision được bằng migrate → offline root bootstrap → reconcile → readiness; không vòng phụ thuộc bearer/readiness. Bootstrap không public HTTP/default password/secret args; chạy lại không reset root. Empty SuperAdmins hoặc không có active local root làm managed administration không ready. | Fresh install SQL/process run, secret-safe log review |
| ACC-ADMIN-002 | Admin-only registered scopes nhận đúng API audience, PKCE/access/refresh và `/me`/admin read thành công; Warehouse từ chối. Cookie-only, thiếu read scope hoặc Security không đi vòng; write-only scope không thay read prerequisite. | HTTP OAuth + admin boundary matrix |
| ACC-ADMIN-003 | User/Role DTO chỉ trả fields công khai; Password/Hash/Salt/Normalized*/Source/Revision/Image/audit internals không lộ qua List/Retrieve, criteria/sort/filter/projection hoặc lỗi. Sai case/unknown fields trả400. | HTTP payload fixtures, adversarial requests, SDK × 2 |
| ACC-ADMIN-004 | List default 50/max 200, stable sort, More/TotalCount đúng; search/sort/body limits enforced. Association List trả đầy đủ set+Version hoặc lỗi rõ; full-set tối đa decode qua SDK, không truncate thành phần có thể bị xóa ngoài ý muốn. List→Update round-trip giao ACC-ROLE-002/ACC-PERM-001 khi có write routes. | SQL >1 page, array 1000/1001, read byte boundaries, SDK decode |
| ACC-ADMIN-005 | Catalog lấy atomic public keys, title/group/implicit metadata và grantability; không list marker/private/Role keys như assignable. ListRolePermissions là stored role-grant union, không giả làm effective result. Stale stored keys vẫn đọc để remove sau. | Pinned evaluator/catalog fixtures + HTTP |
| ACC-ADMIN-006 | User/Role Version backfill nonempty GUID trước khi publish read. Existing password change/rehash/bootstrap writers bump đúng Version; rehash không vô cớ logout; không lộ SecurityRevision thay Version. | Fresh/upgrade SQL + existing-writer regression |
| ACC-ADMIN-007 | Grant validator có provider và explicit tiers đúng spec; chỉ DI không được tính xong. Ordinary privileged target (gồm inactive có thể được reset/activate), implication và superadmin có advisory denial đúng; optional elevation không được gọi là step-up đã hỗ trợ. | Provider/validator tests + SQL target fixtures |

## SAPI-07B — User lifecycle

| ID | Oracle phải chứng minh | Bằng chứng tối thiểu |
| --- | --- | --- |
| ACC-USER-001 | Create/Update giữ chuẩn hóa/uniqueness username, required display name, email rules và password policy. Server tạo tài khoản active. Update dùng JSON boolean cho IsActive, giữ trạng thái khi omitted và trả 400 cho null hoặc số. Subject giữ nguyên sau rename. Uniqueness race không tạo hai user tương đương. | SQL CRUD + collision/race tests, SDK × 2 |
| ACC-USER-002 | Sparse update giữ omitted, Email:null xóa; Entity không nhận Password/Roles/Permission/internal fields. Missing/malformed Version 400; hai writes cùng Version chỉ một commit, stale 409; version trả ra là giá trị sau trigger. | SQL partial-update/concurrency, SDK presence round-trip |
| ACC-USER-003 | Create/SetPassword dùng modern hasher hiện có; SetPassword phải có Credentials và target checks, self-target bị từ chối. Password không lộ qua generated record ToString/PrintMembers, logs/errors/snapshots; schema writeOnly có test diagnostics thực. | Hasher/security regression + generator + SDK × 2 secret-output assertions |
| ACC-USER-004 | Disable/delete/password command, Version, security revision, audit/cleanup intent commit nhất quán; cleanup lỗi vẫn chặn access/refresh/cookie. Failure trước commit rollback cả credential/state; không giả định hai UoW tự atomic. | SQL transaction injection + HTTP lifecycle |
| ACC-USER-005 | Reserved root names được bảo vệ ở Create và Rename theo canonical/case comparison. Self-disable/delete bị từ chối; non-root không sửa root; hai root xử lý chéo đồng thời không làm số active usable roots xuống 0. | SQL race + config/bootstrap tests |
| ACC-USER-006 | User delete dọn associations có thật, giữ audit/cleanup intent; business FK ngăn xóa trả409 UserInUse và rollback. Không có Undelete route giả hoặc tự cascade dữ liệu nghiệp vụ. | SQL references/failure tests, route inventory |
| ACC-USER-007 | Actor thiếu Credentials không đổi username/email/password; actor không được grant quyền target thì không takeover bằng state/delete/credential change, kể cả reset rồi activate target đang inactive. Actor bị demote/revoke giữa authorize và commit không ghi vượt commit boundary đã công bố. | Grant/target negative tests + deterministic SQL barrier race |

## SAPI-07C — Role và membership

| ID | Oracle phải chứng minh | Bằng chứng tối thiểu |
| --- | --- | --- |
| ACC-ROLE-001 | Role CRUD giữ int32 IDs, required RoleName/Version; không mở role hierarchy/IsActive/deny. Tên role trùng theo policy công bố không tạo ambiguity `Role:<name>`; upgrade phát hiện duplicates trước khi thêm constraint. | SQL CRUD/migration, SDK × 2 |
| ACC-ROLE-002 | UserRole.Update replace whole set: missing/null400, [] clear, duplicate/unknown IDs400; expected UserVersion so sánh và bump cùng transaction. SDK × 2 List→Update max-set/byte round-trip đúng. User.Entity.Roles không đi vòng association handler. | SQL replace/rollback/race + payload tests |
| ACC-ROLE-003 | Add/remove membership kiểm quyền bị ảnh hưởng của role, kể cả implicit và protected admin keys. Role create/rename kiểm cả delta quyền implied từ virtual Role:<name>, gồm rename role có members vào tên nhạy cảm. Đổi quyền role/disable actor đồng thời không bypass policy từ dữ liệu đã đọc trước lock. | Grant negative cases + SQL barrier race |
| ACC-ROLE-004 | Role còn members trả409 RoleInUse; role trống xóa cả grants atomically. Assign/delete race không orphan, partial delete hoặc mất assignment âm thầm; các quyền bị remove vẫn qua grant checks. | SQL FK/transaction/race + SDK error decoding |

## SAPI-07D — Direct overrides, role grants và effective query

| ID | Oracle phải chứng minh | Bằng chứng tối thiểu |
| --- | --- | --- |
| ACC-PERM-001 | User override true/false/inherit và Role grant-only giữ semantics; Granted:null/missing bị từ chối có chủ đích; [] clear, missing/null array400, duplicate case-equivalent keys400; unknown new key bị từ chối, stale old key remove được. List→Update max1000/key100/1MiB round-trip qua cả SDK, gồm Unicode escaping. | HTTP schemas + SQL full-set assertions, SDK × 2 |
| ACC-PERM-002 | Direct grant/deny vs role inheritance, direct implication ghi đè deny, implication một cấp và superadmin bypass khớp evaluator source pin. Không tự áp dụng universal deny-wins hoặc recursive closure. | Oracle table + pinned service and SQL integration tests |
| ACC-PERM-003 | Effective target query dùng isolated current principal; inactive/unsupported-source target có Permissions rỗng; không dùng scope caller làm quyền target. Concurrent A/B/A không đổi ambient caller, authorize hoặc audit actor. | Parallel HTTP/provider tests + SQL fixtures |
| ACC-PERM-004 | Warm role/user caches rồi grant/revoke qua API: cùng bearer thấy `/me` và actual API cập nhật ở request sau commit. Ordinary permission mutation bump business Version/generation nhưng không tự logout. | SQL + same-token HTTP, SDK refresh-profile scenario |
| ACC-PERM-005 | ValidateListed(new additions) và ValidateGrants(all changes) cover grant/deny flips, removals, implications, reserved Security/Credentials. Superadmin cũng không thêm private/special/Role/typo keys. | Adversarial command + provider tests |
| ACC-PERM-006 | Version compare, full-set replacement, generation/audit update trong một SQL transaction; lỗi sau delete trước insert rollback; hai editors không lost update. Same snapshot dữ liệu/quyền dùng để authorize và commit. | SQL injected failure/concurrency + SDK 409 handling |

## SAPI-07E — SDK consumption, upgrade và closeout

| ID | Oracle phải chứng minh | Bằng chứng tối thiểu |
| --- | --- | --- |
| ACC-ASDK-001 | Cả web/TS và native/.NET qua managed auth: me → users/roles CRUD → membership → grant/deny/inherit → same-token access change → revoke/logout. Reader/admin/denied cases cùng kết quả. | SDK × 2, browser/native process + SQL HTTP journey |
| ACC-ASDK-002 | npm pack/dotnet pack artifacts và consumer tách biệt build/chạy không reference server/corelib; schema/SDK hash ghi rõ, optional/null/int32/version không biến dạng. Không publish registry ngoài. | Consumer build/run, dependency inventory, artifacts |
| ACC-ASDK-003 | Sau admin mutation hoặc SetPassword commit rồi lost ACK, cả SDK chỉ gửi một lần, báo outcome unknown; reread/Version change không bị coi là receipt của đúng request. 401/403/409/429/503/network/cancel giữ semantics riêng. | SDK × 2 fault proxy/HTTP + SQL committed-state observation |
| ACC-EXTOPS-001 | Upgrade từ d6777f6 và fresh DB giữ users/roles/grants, chuyển singular registry, backfill Versions; root bootstrap không overwrite credential. Restore/rollback runbook không phục hồi token generation bị revoke. | SQL upgrade/restart/restore rehearsal, exact pins |
| ACC-EXTOPS-002 | Chỉ planned routes được publish; không thêm Serene UI/demo/file endpoints hoặc privileged cookie fallback. Warehouse clients/regressions còn đúng; core patch inventory vẫn 0 hoặc có reproduction/disposition minh bạch. | Endpoint inventory, contract regression, dependency/source inventory |
| ACC-EXTOPS-003 | Mỗi ID có result/evidence đúng SHA/môi trường; Main CI SQL thực sự chạy, hoặc capability blocker được ghi không giả PASS. Consumer docs, limits, registration/root recovery và unresolved backlog có handoff. | Aggregate closeout, CI jobs/artifacts, evidence matrix |

## SAPI-07F — Administration security và evidence

Các kết quả bên dưới bổ sung các nhánh được chạy riêng trong 07F. Hồ sơ giữ source SHA, lệnh và giới hạn. [Closeout 07F](../evidence/SAPI-07F/closeout.md)

| ID | Oracle SAPI-07F | Bằng chứng |
| --- | --- | --- |
| ACC-USER-007, ACC-MCLIENT-006 | Sau HTTP authorization, thu hồi Security/Credentials trực tiếp hoặc qua role, xóa membership, disable account/client hoặc revoke family. Cả hai thứ tự commit, quan sát lệnh thu hồi thật chờ khóa, rồi đối chiếu request mới với credential và association state chính xác, Version và audit. | [SQL authority receipts và managed reconcile](../evidence/SAPI-07F/closeout.md#kiểm-chứng-bổ-sung-sau-review-pr-31) |
| ACC-ROLE-003, ACC-PERM-006 | Membership cạnh tranh với raw grants và rename có virtual source. Hai editor dùng cùng RoleVersion cạnh tranh giữa rename và grant. Kiểm riêng actor mất grant authority dù vẫn có Security. | SQL application-lock wait, 403/409, Version và generation/audit |
| ACC-USER-001, ACC-USER-005 | Create/Create, Create/Rename và Rename/Rename trên key tương đương case/trim, subject ổn định và tên reserved bị chặn. Boolean true/false, omitted, null và numeric qua HTTP. | SQL uniqueness/trigger state và HTTP |
| ACC-USER-006 | User có credential, quyền và bearer còn hiệu lực. FK synthetic trả 409 và giữ state. Sau khi gỡ FK, Delete ghi audit/cleanup intent và bearer cũ bị từ chối. | SQL before/after, rollback và HTTP |
| ACC-ME-001–006 | Sáu operation Warehouse qua bốn tập scope và 16 mặt nạ quyền. 20 operation Administration qua tám hồ sơ quyền và các ca payload/target/grant/Version riêng. Đối chiếu inventory, sessions, cookie-only, no-store và authority outage. | Ma trận máy đọc được, integration và SDK regressions |
| ACC-PERM-006, ACC-EXTOPS-001 | Direct grant/deny/inherit, role grant add/remove, full replacement 1.000 → 1.000, no-op, audit failure rollback, fresh/upgrade và runtime readiness. | SQL audit delta, migration và rollback tests |
| ACC-EXTOPS-002, ACC-EXTOPS-003 | Khớp OpenAPI, generated SDK, packed consumers và regression. Manifest có expected/actual, provenance, checksum và giới hạn. | Raw results, JSONL receipts và ZIP local |

## Quy tắc dùng ma trận

- Mỗi increment chạy ngay những ID thuộc mình; 07E không phải nơi bù guard/test thiếu của các increment trước.
- Khi một ID nhiều nhánh, ghi nhánh nào đã/ chưa kiểm chứng. Không gắn PASS toàn ID từ một trường hợp thuận lợi.
- Fixture có user root, delegated security admin có/không Credentials, privileged target, reader/writer/denied; ít nhất hai clients và hai callers song song. Dữ liệu/credentials đều synthetic và không đưa giá trị nhạy cảm vào artifact.
- Với role-name uniqueness, hardening null/duplicates và dedicated SetPassword, ghi khác biệt có chủ đích với public Serene thay vì gọi là nguyên trạng seed.
- Exact source mutants username/CSRF của baseline là backlog riêng; regression mới trong ma trận này không chứng minh mutant đã bị kill.

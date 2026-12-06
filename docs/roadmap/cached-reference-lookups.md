# SAPI-10 — Cached Reference Lookup

| Thuộc tính | Giá trị |
| --- | --- |
| Ngày lập | 06/12/2026 |
| Quyết định | [ADR-006](../decisions/ADR-006-cached-reference-lookups.md) — ACCEPTED |
| Trạng thái runtime | **IMPLEMENTED** trên code PR, xem [closeout theo acceptance ID](../evidence/SAPI-10/closeout.md) |
| Planning base | main a61c1abf78343a8cb3cef1e58c582c52d9b6d59d |
| Dependencies | SAPI-07 Role/permission writers, SAPI-08 reusable paged lookups, SAPI-09 OpenAPI/SDK 1.9.0; đã có |
| Phạm vi | Web API, TypeScript/.NET SDK, SQL/HTTP tests, evidence; không triển khai UI sản phẩm |
| Liên kết | [Contract](../contracts/cached-reference-lookup-api.md) · [Acceptance](../verification/cached-reference-lookups-acceptance.md) · [Codex plan](../superpowers/plans/2026-12-06-sapi-10-cached-reference-lookups.md) · [Runbook](../operations/cached-reference-lookups.md) |

## Mục tiêu

Tải trọn danh mục **nhỏ, có allowlist**, tái sử dụng nhanh trong cùng phiên client mà không gọi lại SQL cho mỗi lần mở editor. Tận dụng nguyên cơ chế cache/invalidation của Serenity nếu phù hợp nhưng không mở DynamicData/DynJS, không patch core. SAPI-08 search/paging vẫn là mặc định cho danh mục không eligible.

## Phạm vi và gates

| Workstream | Đầu ra | Gate |
| --- | --- | --- |
| Eligibility | Role Reference chỉ có RoleId/RoleName, admin-only; Warehouse/User/Permission không eligible | Registration explicit, không auto-discovery |
| Snapshot/cache | Bounded 500 rows, single-host TTL tối đa 60s, single-flight, cache generation fence | Cold/warm SQL count, overflow, concurrency |
| Consistency | Revision theo nội dung; invalidation sau Role Create/Update/Delete commit; rollback không invalidate | Race barrier, atomicity, restart |
| HTTP | POST Administration/Role/Reference, typed JSON, current bearer+admin authority, no-store | 200/400/401/403/405/409/413/415; 503 when authority/SQL unavailable |
| SDK | Typed generated method + helper session-memory TS/.NET, TTL 30s, explicit invalidate, single-flight | A/B/A, auth switch, deny, revalidate, no persistence |
| Compatibility | /me, OpenAPI, contract transition, generated SDK, packaged consumers | Compare baseline 1.9.0; additive candidate 1.10.0 |
| Evidence | 18 acceptance IDs ACC-CREF-001..018 | Raw SQL/HTTP + latency/count + source SHA, no pretend PASS |

## Trình tự PR code

Sau khi **docs PR** merge vào main, Codex mở **PR code độc lập từ HEAD mới nhất**, không tự merge:

1. Pin baseline/golden HTTP+OpenAPI/SDK; đọc source RoleWriter, ITwoLevelCache, Serenity 10.12.0; xác minh semantics sau commit.
2. Viết failing tests: 500/501, cache cold/warm, permission/revoke, A/B/A, commit/rollback, race read-refill; triển khai cached source + revision/invalidation.
3. Thin endpoint, strict auth/JSON, no-store, role source và errors; không thêm route không đăng ký.
4. Thêm AdminRoleReference vào /me, OpenAPI, generated TS/.NET SDK (candidate 1.10.0); viết helper SDK tự chọn và tests với auth-context isolation.
5. Full SQL/TestServer, SDK/web probe, packed SDK consumers trên Kestrel HTTPS, contract comparator; benchmark cache hiệu quả và negative tests; closeout theo final HEAD.

Có thể tách **SAPI-10A server** và **SAPI-10B SDK** nếu chứng minh được độc lập và cập nhật mapping acceptance/dependencies trước; mặc định một increment, một code PR.

## Ngoài phạm vi

Không Warehouse/Reference, không User/Permission catalog cache, generic /Lookups/{key}, SQL-trigger/migration, multi-host/distributed cache, dữ liệu theo tenant/owner, HTTP/browser disk caching, Pro/StartSharp, React/Avalonia UI, 304 trên POST hoặc ép tái sử dụng RowLookupScript. DML ngoài app cần hướng dẫn invalidation riêng; không hứa tức thời.

## Race và compatibility gates được làm rõ trong review

Ngoài 18 acceptance IDs (không tạo ID giả để ghi PASS), Codex phải chứng minh: (1) SQL snapshot nhất quán ở transaction/isolation thực tế khi writer chạy cạnh tranh; (2) invalidation lỗi **sau SQL commit** không cho phép serve stale warm snapshot; (3) SDK response từ auth epoch cũ không ghi lại cache sau logout/switch/401/403; (4) canonical revision có independent golden bytes/hash và unknown-but-valid KnownRevision cho full snapshot. Các bằng chứng này nằm trong ACC-CREF-004/006/008/014/015, không làm thay đổi scope Role-only hoặc tiêu chí CLOSED.

## Definition of Done

Giữ nguyên observable behavior của SAPI-08/SAPI-09; sau commit Create/rename/Delete Role, **request mới** trả projection mới ngay cả khi cache warm. Caller đã mất quyền bị từ chối trên request mới dù cached revision trùng. Race không publish stale; overflow không trả truncated; client switch không reuse data của người khác; cold/warm SQL count chứng minh lợi ích. Đúng 18 acceptance IDs có evidence thật gắn final code SHA. Thiếu capability hoặc proof thì BLOCKED/NOT_VERIFIED, không CLOSED.

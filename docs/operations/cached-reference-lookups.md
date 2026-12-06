# SAPI-10 — Runbook Cached Reference Lookup

Áp dụng cho một host .NET 10 với Serenity 10.12.0. Xem bằng chứng theo môi trường trong [closeout](../evidence/SAPI-10/closeout.md). [ADR-006](../decisions/ADR-006-cached-reference-lookups.md) · [Contract](../contracts/cached-reference-lookup-api.md).

## Dữ liệu được và không được cache

Chỉ RoleId/RoleName (<=500 Role, current admin-read authorization), bounded single-host server memory. Warehouse owner-scoped, User, Permission/Tree, grants, token/session, role/user membership **không** đưa vào shared reference snapshot. Role names có thể là dữ liệu nội bộ: HTTP no-store, không public proxy/browser persistent caching; SDK memory helper chỉ opt-in trong auth context.

## Freshness / invalidation

- Endpoint Role Create/Update/Delete có writer dùng Dapper. Writer đăng ký invalidation **sau commit thành công** qua `IUnitOfWork.OnCommit`.
- Cache bộ nhớ do ứng dụng sở hữu tăng generation khi invalidation. Lần đọc đang chờ với generation cũ sẽ đọc lại SQL trước khi trả dữ liệu. Nếu logger lỗi trong invalidation, cache chuyển sang đọc SQL cho mọi request cho đến khi host restart.
- TTL tuyệt đối tối đa 60s giúp cache tự đọc lại khi không có invalidation; SDK app-memory TTL tối đa 30s. Đây không phải cam kết role update thấy ngay trong UI đã giữ một snapshot client 30s; yêu cầu HTTP mới sau app write commit phải fresh.
- Chạy app migration/seed Role **offline trước host start**; runtime cache tự cold khi restart. DML trực tiếp (SSMS/sqlcmd/restore/DB script khi host còn chạy) bypass invalidation nên không hứa tức thời. Quy trình an toàn: maintenance, hoàn tất DML transaction, restart host hoặc sử dụng hook invalidation nội bộ đã kiểm chứng (không xây public flush), rồi gọi API có quyền/kiểm Revision + SQL.
- Trong single-host, restore DB sang snapshot cũ khi host giữ cache cũ phải restart host trước khi mở traffic. Multi-host, failover và distributed consistency không thuộc SAPI-10; không bật multi-replica trước khi có protocol invalidation mới.

## Gates bắt buộc trước khi bật cache

- **SQL consistency:** kiểm chứng isolation và locking trên database thử thật. Trong lúc Role writer Create/Rename/Delete cạnh tranh, tập tối đa 501 row phải là một committed-consistent snapshot; SELECT `TOP (501)` đơn lẻ dưới READ COMMITTED không chứng minh thuộc tính này. Query dùng `TABLOCK, HOLDLOCK`, giữ shared table lock trong statement và chờ Role writer, với command timeout 5 giây. Phép đo ghi cờ snapshot/RCSI theo database và đợi SQL xác nhận block ở ngưỡng 500/501.
- **Post-commit invalidation fault:** vì SQL commit không rollback được khi callback OnCommit/cache hỏng, inject failure sau commit để kiểm chứng cache bị đánh dấu unsafe/bypass hoặc Role/Reference trả 503. Không cho warm cache cũ tiếp tục phục vụ, không tự retry mutation nếu outcome đã commit hoặc chưa xác định. Alert/metric phải giúp operator đối chiếu SQL outcome.
- **SDK in-flight context switch:** TS/.NET helper bump epoch trên logout/switch/401/403/Invalidate; request A chưa xong không được repopulate hay làm caller B thấy dữ liệu khi response A tới muộn. Test bằng deterministic barriers và fake clock, không dựa sleep.
- **Revision fixture:** dùng exact big-endian/UTF-8/SHA-256 golden của [contract](../contracts/cached-reference-lookup-api.md), kể cả chuỗi Unicode và tập rỗng; unknown-but-printable KnownRevision phải miss/full chứ không chặn nâng version.

## Kiểm tra thực tế

1. Gọi Role/Reference với KnownRevision null. Đối chiếu exact items RoleId/RoleName với SQL và baseline Role/Lookup. Ghi Revision (không ghi bearer).
2. Gọi lại với KnownRevision và same bearer: Unchanged=true; SQL instrumentation chứng minh không có Role-table read bổ sung trên warm path (các SQL auth được phép).
3. Trong transaction application Create/Rename/Delete Role: trước commit không công bố dữ liệu chưa commit; sau commit gọi ngay cùng bearer KnownRevision cũ, phải trả Unchanged=false và revision/payload mới.
4. Kiểm rollback, optimistic Version conflict và read/write race bằng barriers; không dùng sleep arbitrary.
5. Với 501 rows, phải nhận 409 ReferenceCatalogTooLarge, sau đó paged Role/Lookup vẫn trả trang đúng. Nếu SQL/auth unavailable khi snapshot hết hạn: không trả stale 200.
6. Thu hồi quyền admin và gọi lại bằng token cũ với cached revision: 403; revoke session/account => 401 theo auth lifecycle. Không dùng client helper để chứng minh authority.
7. Restart, gọi lại: data/revision đúng; nếu content không đổi, revision có thể vẫn như cũ (content-based), nhưng không được tin cache server cũ ngoài DB. Kiểm A/B/A và SDK switch identities.

## Observability và tài nguyên

- Dùng SQL command observation theo mẫu `SELECT TOP (501)` để đếm cold và warm. Debug log đánh dấu invalidation, error log báo cache bypass nếu logger còn hoạt động. Telemetry chỉ dùng metadata, giữ Role names, bearer, username và grants ngoài log.
- Không tạo khóa cache theo arbitrary query hoặc mỗi user; một Role snapshot bounded. Giữ TimeProvider/test clock cho TTL test. Nếu hit-rate thấp, chi phí synchronization cao hoặc cap liên tục overflow thì ưu tiên paged Role/Lookup và xem lại việc bật snapshot.
- Trạng thái cache không được làm thay đổi HTTP authorization/error contract. Health không nên lộ dữ liệu reference; không thêm cache flush endpoint công khai.

## Sự cố và rollback

| Triệu chứng | Hướng xử lý |
| --- | --- |
| Role vừa đổi nhưng HTTP mới còn bản cũ | Xem hook commit, race fence, cache generation, revision; ngừng coi SAPI-10 VERIFIED, tắt/bypass cached reference route nếu cần và dùng Role/Lookup |
| Cross-user hoặc denied request thấy cached data | Security P0: dừng surface, xác minh current bearer/session/scope/Serenity permission, kiểm A/B/A; không cho route tiếp tục serve |
| Cache vượt cap | Trả 409, UI/SDK chuyển về Role/Lookup phân trang; không tăng cap vô điều kiện |
| SQL lỗi sau TTL | Trả lỗi service hiện hành, không trả stale như fresh; kiểm SQL/authority |
| DML ngoài app hoặc DB restore | Maintenance + restart/invalidation verified; re-probe chính xác |

Rollback deploy giữ existing paged endpoints và SDK 1.9.0 tương thích; optional client helper tắt được. Không xóa hoặc đổi Role rows/migrations để rollback feature. Ghi nguồn, SHA, raw receipts vào docs/evidence/SAPI-10/closeout.md trước khi closeout.

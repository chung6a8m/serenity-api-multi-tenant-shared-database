# ADR-006 — Cached Reference Lookup chọn lọc cho Web API và SDK

| Thuộc tính | Giá trị |
| --- | --- |
| Ngày | 06/12/2026 (Asia/Bangkok) |
| Quyết định | ACCEPTED — chủ dự án đồng ý hướng cache chọn lọc sau SAPI-08 |
| Runtime | Có bản triển khai SAPI-10 trong code PR. [Closeout](../evidence/SAPI-10/closeout.md) |
| Increment | SAPI-10 |
| Baseline | main a61c1abf78343a8cb3cef1e58c582c52d9b6d59d; SAPI-09/PR #37 đã merge |
| Liên kết | [Roadmap](../roadmap/cached-reference-lookups.md) · [Contract](../contracts/cached-reference-lookup-api.md) · [Acceptance](../verification/cached-reference-lookups-acceptance.md) |

## Cơ sở từ source

- SAPI-08 giữ hai endpoint phân trang Warehouse/Lookup và Administration/Role/Lookup, dùng LookupExecutor, bảo vệ bearer, Cache-Control: no-store và query SQL theo mỗi page. [ADR-004](ADR-004-reusable-lookup-api.md).
- RoleRow vẫn có [LookupScript], nhưng host chủ động đóng DynamicData/DynJS; không thể coi attribute đã tạo public API hoặc cache.
- Serenity/Serene LookupScript cache cả client và server, hướng tới bảng nhỏ, ít thay đổi. TwoLevelCache/ExpireGroupItems phụ thuộc đường invalidation; SQL/Dapper ghi trực tiếp không tự hết hạn lookup script. Tham khảo [Serenity Lookup Scripts](https://serenity.is/docs/framework/dynamic-scripts/lookups) và [TwoLevelCached](https://serenity.is/docs/framework/data-access/mapping); Codex phải đọc đúng Serenity 10.12.0 đang pin.
- AdministrationRoleWriter hiện Create/Update/Delete Role bằng SQL/Dapper trong IUnitOfWork, không qua Serenity Role Save/Delete handler. Chỉ cài TwoLevelCached attribute không đủ bảo đảm invalidation.

## Quyết định kiến trúc

1. **Giữ hai chế độ**: SAPI-08 paged service lookup là mặc định cho danh mục lớn, thay đổi thường xuyên, theo user/owner/tenant, hoặc nhạy cảm. Thêm một Reference Snapshot opt-in, không thay contract cũ.
2. **Proof chỉ Administration Role**: snapshot RoleId int32 + RoleName string, tối đa 500 bản ghi, cho admin đã được phép đọc. Role hiện không có row-scope theo caller; phải chứng minh dữ liệu như nhau giữa các caller *được phép*. Warehouse có owner scope: KHÔNG cho vào shared reference cache. Không cache User, Permission Tree, RolePermission, UserRole, effective grants, token/session.
3. **Một endpoint typed additive**: POST /api/v1/Administration/Role/Reference, operation AdminRoleReference, request KnownRevision tùy chọn; response Revision, Unchanged, Entities. Không có generic lookup router, dynamic metadata or middleware.
4. **Server cache bounded một host**: ưu tiên dùng ITwoLevelCache/generation group của Serenity *khi kiểm chứng được cache publish/invalidation races*. Nếu hook không đủ, chỉ bổ sung app-owned single-flight+generation fence nhỏ; không patch core, không thêm Redis/bus/migration. Một snapshot Role, TTL tuyệt đối tối đa 60 giây, 500 rows. Query tối đa 501 rows để phát hiện overflow và không cache dữ liệu cắt ngắn.
5. **Revision theo nội dung**: opaque, deterministic từ schema v1 và canonical UTF-8 RoleId/RoleName đã sort; không lấy COUNT/MAX(id), row Version, user permission generation hoặc random mỗi request. Việc đổi RolePermission/UserRole không đòi đổi revision khi Role projection không đổi.
6. **Invalidation sau commit**: Create/rename/Delete Role qua app writer phải làm bản cache không còn hợp lệ sau commit thành công, không chạy trước commit hoặc rollback. Read bắt đầu trước commit không được publish bản cũ sau invalidation (race fence). TTL chỉ là backstop cho DML ngoài app, không thay promise của supported write path. Direct SQL DML lúc host chạy không có immediate-invalidation guarantee: dùng maintenance/explicit invalidation hoặc restart; không mở public cache-flush API.
7. **Authorization trên mọi HTTP call**: bearer/session/account, administration.read và Administration:Security hiện hành được kiểm tra trước cache hit/revision-match. /me chỉ là hint. Cache payload không chứa quyền, không làm authorization authority. Header Cache-Control: no-store cho mọi HTTP response; không ETag/304 trên POST.
8. **SDK memory helper opt-in**: generated API method vẫn thuần HTTP; TS và .NET có helper riêng thuộc một auth context, cache in-process tối đa 30 giây, single-flight, clear logout/account/client switch, 401/403, explicit invalidate. Không localStorage/IndexedDB/disk/offline/persistent/browser HTTP cache. Sau TTL revalidate bằng KnownRevision. Cached labels có thể cũ trong TTL; server writes vẫn authorize mới, client data không thể thu hồi từ quá khứ.
9. **Fail closed/fallback**: hơn 500 roles => 409 ReferenceCatalogTooLarge; không trả partial full snapshot. Client chuyển về Role/Lookup phân trang. DB/security failure sau cache expiry không trả stale như fresh; không cache public/private authorization response hoặc fail open.
10. **Compatibility**: thêm route/DTO/operation vào /me, OpenAPI, SDK. Candidate version 1.10.0 sau host export/comparator. Giữ nguyên Warehouse/Role paged lookup, Permission Tree, DynamicData/DynJS 404, 0 upstream patch.

## Các ràng buộc bổ sung từ review PR #38

- **Ảnh SQL nhất quán:** `TOP (501)` phải đại diện cho một tập Role **đã commit và nhất quán** khi có Create/Rename/Delete cạnh tranh. Người triển khai phải kiểm tra isolation thực tế của SQL Server và chọn cách đọc có chứng cứ (ví dụ transaction SNAPSHOT nếu DB hỗ trợ, hoặc SERIALIZABLE/range locks phù hợp); không coi READ COMMITTED mặc định, NOLOCK hay một `TOP` duy nhất là bằng chứng chống hybrid/phantom. Chạy test barrier đồng thời với writer, cả sát ngưỡng 500/501.
- **Lỗi invalidation sau commit:** `AdministrationMutationEndpoint.ConfirmCommit` dùng `IUnitOfWork.OnCommit`; writer phải gắn callback theo transaction đã thực sự thay Role projection. Nếu callback/cache backend lỗi sau khi SQL commit, không thể rollback SQL: chuyển cache reference sang trạng thái không đáng tin/bypass an toàn, hoặc từ chối reference với lỗi dịch vụ; không tiếp tục trả warm snapshot cũ. Ghi audit/metric và xác minh outcome SQL, không tự retry Create/Update/Delete mù quáng.
- **Đồng thời SDK và đổi identity:** Khi logout, đổi user/client/auth context, explicit invalidate hoặc nhận 401/403, tăng epoch/generation, clear cache và vô hiệu hóa cả **requests đang bay**. Kết quả từ epoch cũ không được republish, không được trả như dữ liệu của context mới; test A→B→A với barrier, không chỉ test tuần tự.
- **Revision v1 có byte contract:** thuật toán SHA-256, encoding/length prefix, ví dụ vàng và quy tắc nhận KnownRevision opaque được định nghĩa tại [API contract](../contracts/cached-reference-lookup-api.md). Không thay thuật toán dựa vào JSON serializer hoặc culture mặc định; client chỉ echo giá trị, không tự dựng hay diễn giải revision.

## Ranh giới

Đây là một-host proof, không khẳng định multi-host/distributed invalidation, tenant partitions, out-of-band SQL tức thời, browser persistent cache, React/Avalonia sản phẩm, production acceptance hoặc role/permission security có thể lấy từ snapshot. Nếu không chứng minh được Role source toàn cục hoặc publish fence, STOP và ghi reproduction; không nới auth, bỏ race tests, thêm core patch hay bật dynamic scripts để đạt PASS.

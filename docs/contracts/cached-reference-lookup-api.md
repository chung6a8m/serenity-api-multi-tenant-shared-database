# Cached Reference Lookup API — SAPI-10

Contract của API candidate 1.10.0. [OpenAPI xuất từ host](api-v1.openapi.json) · [Kết quả kiểm chứng](../evidence/SAPI-10/closeout.md). Hợp đồng [lookup SAPI-08](lookup-api.md) và [Permission Tree SAPI-09](permission-tree-api.md) tiếp tục giữ nguyên. [ADR-006](../decisions/ADR-006-cached-reference-lookups.md) · [Acceptance](../verification/cached-reference-lookups-acceptance.md).

## Operation và quyền

| Thuộc tính | Giá trị |
| --- | --- |
| Method/route | POST /api/v1/Administration/Role/Reference |
| Operation ID | AdminRoleReference |
| DTO | AdminRoleReferenceRequest → AdminRoleReferenceResponse |
| Authorization | OpenIddict bearer + administration.read + Serenity Administration:Security, kiểm tra **trên mỗi request** |
| JSON | PascalCase, strict unknown fields, AdminJsonRequest 64 KiB |
| HTTP Cache | Cache-Control: no-store trên success/error; không ETag/304 cho POST |
| Version | Candidate API/TS/.NET SDK 1.10.0 |

Request cold:

~~~json
{}
~~~

Request revalidation:

~~~json
{"KnownRevision":"v1.d12f5cc790254c7ce9587ed8863cb20a6e165f4e258ec2f52f19af2853178571"}
~~~

KnownRevision optional nullable; null/absent/empty string nghĩa là client không có revision. Khi không rỗng, giá trị dài tối đa 128 ký tự, chỉ gồm printable US-ASCII `U+0021..U+007E` (không space/control/DEL), được so sánh nguyên văn theo ordinal; không trim/normalize. Client xem là **opaque**: unknown-but-well-formed revision (kể cả prefix/version khác `v1`) là cache miss `Unchanged=false`, **không phải 400**. Field lạ, sai kiểu, non-ASCII, control/space hoặc quá dài => 400 trước SQL snapshot. Không nhận Search/Sort/Take/Skip/RoleId, tên SQL, tenant, owner hoặc lookup key. Request không chứa quyền, user identity hay thông tin cho phép quyết định permission.

## Response 200

Toàn snapshot (minh họa; revision không phải giá trị runtime quan sát):

~~~json
{
  "Revision": "v1.d12f5cc790254c7ce9587ed8863cb20a6e165f4e258ec2f52f19af2853178571",
  "Unchanged": false,
  "Entities": [
    {"RoleId": 5, "RoleName": "Điều phối"},
    {"RoleId": 9, "RoleName": "Quản trị kho"}
  ]
}
~~~

Với KnownRevision trùng snapshot hiện hành, **sau khi kiểm tra quyền**:

~~~json
{
  "Revision": "v1.d12f5cc790254c7ce9587ed8863cb20a6e165f4e258ec2f52f19af2853178571",
  "Unchanged": true,
  "Entities": []
}
~~~

| Field | Semantics |
| --- | --- |
| Revision | Required, dạng server v1 là `v1.` + 64 lowercase hex SHA-256 (67 ASCII chars); clients phải đối xử opaque. Hash của canonical RoleId/RoleName; không dùng count/maxId/random làm revision. |
| Unchanged | Required bool. True chỉ khi KnownRevision trùng sau auth; không có nghĩa client có quyền từ lần trước. |
| Entities | Required array. Unchanged=false: toàn bộ 0..500 bản ghi; Unchanged=true: []; không có partial/More/TotalCount. |
| RoleId | Required positive int32, giống SAPI-08. |
| RoleName | Required string từ Role projection; không kèm Version/Permissions/Audit/Email/Password/User. |

Query server RoleId/RoleName theo RoleName ASC, RoleId ASC (cùng SQL collation như Role/Lookup); đọc nhiều nhất 501 dòng; command timeout 5 giây. **Tập rows phải là một committed-consistent SQL snapshot** ngay cả khi có writer cạnh tranh; phải kiểm chứng database isolation và phương án SNAPSHOT/SERIALIZABLE tương thích trước khi claim PASS. `TOP (501)` dưới READ COMMITTED mặc định không tự chứng minh không có hybrid/phantom; không dùng NOLOCK/READ UNCOMMITTED. Thay name/create/delete làm thay đổi revision theo dữ liệu; thay UserRole/RolePermission không làm revision đổi nếu RoleId/RoleName không đổi. Khi data trống, Unchanged=false và Entities=[] vẫn hợp lệ; đừng suy diễn là cache hit.

### Canonical Revision v1 (normative)

Server tạo SHA-256 của byte stream theo đúng thứ tự; không dùng JSON serializer, encoding theo culture hay Unicode normalization mặc định:

1. UTF-8 literal `SAPI-10/RoleReference/v1`, sau đó **một byte 0x00**.
2. Số lượng Role `uint32` big-endian (0..500).
3. Với mỗi row theo **thứ tự RoleName ASC, RoleId ASC của SQL**: `RoleId` signed int32 big-endian, tiếp theo chiều dài **UTF-8 bytes** của `RoleName` dưới dạng `uint32` big-endian, tiếp theo chính xác các UTF-8 bytes đó (không trim, không normalize Unicode).

Revision string là `v1.` cộng 64 ký tự hex lowercase của SHA-256. Golden fixture cho collection rỗng: `v1.273e231fa8f1da23cd5b3642e1e0689b841458fc89ac3905b45ba0e716bb677d`. Với hai Role trong ví dụ trên (theo thứ tự hiển thị), revision là `v1.d12f5cc790254c7ce9587ed8863cb20a6e165f4e258ec2f52f19af2853178571`. Test golden phải tính độc lập với code production. Cấu trúc khác trong tương lai phải dùng prefix/version mới; server vẫn nhận old-but-valid KnownRevision như một mismatch để trả full snapshot.

## Giới hạn, errors và fallback

| HTTP | Ý nghĩa |
| --- | --- |
| 200 | Snapshot đầy đủ hoặc Unchanged=true theo revision |
| 400 | Invalid JSON, unknown member, KnownRevision sai kiểu/format hoặc vượt trần |
| 401 | No/invalid/expired/revoked bearer; cookie-only không thay thế |
| 403 | Thiếu scope hoặc Serenity permission hiện tại |
| 405/415 | Unsupported HTTP method/media type |
| 409 | ReferenceCatalogTooLarge: query thấy >=501 Role; tuyệt đối không trả đủ 500 rồi coi là full snapshot |
| 413 | Body vượt 64 KiB |
| 503 (hoặc error adapter hiện hữu) | SQL/security authority unavailable; không serve stale/fail-open |

Lỗi overflow không lộ tổng số row chính xác, để client tự quay về POST /api/v1/Administration/Role/Lookup (Search/Skip/Take). Không tự thêm pagination vào endpoint reference. Host profile không mở Administration vẫn trả 404; DynJS/DynamicData vẫn 404.

## Cache protocol / an toàn

Server dùng snapshot cache chung **chỉ** cho danh sách RoleId/RoleName đã chứng minh không phụ thuộc caller; trước mỗi response phải thực thi current authentication/scope/Serenity permissions. Có TTL tối đa 60s, invalidation ngay sau commit Create/rename/Delete qua app writer, guard để read-in-flight không republish snapshot cũ. Nếu invalidation post-commit lỗi, phải đánh dấu cache unsafe và bỏ qua hoặc vô hiệu hóa reference route cho đến khi phục hồi; không trả snapshot cũ sau write HTTP thành công. Kết quả SQL đã commit không được báo/đối xử như rollback; không tự động retry mutation. Direct SQL DML trong host đang chạy không được hứa immediate invalidation; xem [runbook](../operations/cached-reference-lookups.md). Không cache error, partial/hybrid snapshot hay HTTP response theo user.

Vì HTTP no-store, browser/proxy không lưu response. SDK helper opt-in giữ **application state in memory** của một auth context (khác HTTP cache), TTL tối đa 30s. Khi hết TTL, gửi KnownRevision; Unchanged=true chỉ tái dùng entities đã giữ của chính context đó. Nếu không có entities trong memory nhưng nhận Unchanged=true, yêu cầu lại bằng KnownRevision=null một lần hoặc trả lỗi rõ; tuyệt đối không biến thành danh sách rỗng giả. Sau 401/403, logout, switch user/client hoặc explicit invalidate: clear **và tăng auth epoch/generation**, cancel khi khả thi, luôn bỏ kết quả của mọi request bắt đầu ở epoch cũ; response cũ không được repopulate cache hoặc trả vào context mới. Lỗi revalidate không được trả stale giả làm fresh. Dữ liệu trong bộ nhớ của client đã tải trước revoke có thể vẫn tồn tại cho đến clear/TTL nếu chưa có network roundtrip; server kiểm quyền mới trên mọi HTTP request.

## SDK / OpenAPI

SDK sinh từ OpenAPI cung cấp `adminRoleReference(body)` cho TypeScript và `AdminRoleReferenceAsync(body)` cho .NET. Helper `RoleReferenceCache` thuộc mã SDK viết tay, độc lập với `@serenity-is/corelib`. Tạo helper với `ApiClient` của phiên hiện tại. Dùng `get()` hoặc `GetAsync()` để đọc. Gọi `setClient(client)` hoặc `SetClient(client)` khi đổi user hoặc OAuth client, kể cả khi dùng lại cùng đối tượng client với provider đã đổi. Truyền `undefined` (TS) hoặc `null` (.NET) khi logout. `invalidate()` hoặc `Invalidate()` xóa dữ liệu và hủy lần tải của phiên hiện tại. Refresh token trong cùng phiên có thể tiếp tục dùng cùng client. /me.Operations có AdminRoleReference đúng AdministrationRead requirements. Host export OpenAPI 3.1, API operation capabilities, SDK, transition manifest 1.9.0→1.10.0 và packed consumer proof phải khớp actual HTTP. Existing WarehouseLookup, AdminRoleLookup, AdminPermissionTree không được breaking.

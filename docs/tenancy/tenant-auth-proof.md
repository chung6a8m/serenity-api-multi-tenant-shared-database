# MTSD-02A — Kiểm chứng tenant authority

MTSD-02A bổ sung tenant selection và authority vào Authorization Code + PKCE hiện có. Phạm vi phát hành là **ISOLATION IN PROGRESS**. Điều kiện cho traffic đa tenant thuộc [roadmap](roadmap.md), và các quyết định về boundary nằm trong [ADR shared database](ADR-001-shared-database.md).

## Profile và hợp đồng kiểm chứng

Chỉ bật `Authentication:EnableTenantProof=true` cùng `Authentication:EnableProofClient=true` trong môi trường Development cách ly, với SQL synthetic. Host từ chối khởi động nếu yêu cầu bật tenant proof trên managed profile hoặc khi Development proof bị tắt.

| Bề mặt | Hành vi |
| --- | --- |
| `GET/POST /connect/authorize` | Các client synthetic `mtsd-tenant-proof`, `mtsd-tenant-web` và `mtsd-tenant-native` dùng S256 và scope `tenant.context` cùng `offline_access` nếu cần refresh. Web và native dùng callback loopback của probe. Chọn một `tenant_id` GUID chính tắc. Server kiểm tenant và membership active theo subject hiện hành. Consent hiển thị tenant đã chọn và giữ CSRF. Receipt consent được Data Protection ràng buộc với browser login, subject, client, scope, redirect, state, PKCE, tenant và authority version. |
| `POST /connect/token` | Đổi code và rotation kiểm lại authority cùng giao dịch ghi token/family hiện hữu. Code mang tenant đã duyệt và authority version nội bộ. Access token mang claim `tenant_id` với audience `tenant-context-proof`. Refresh giữ tenant của family và từ chối `tenant_id` hoặc `X-Tenant-Id` ở token endpoint. Chuyển tenant bằng authorization flow mới. |
| `GET /api/v2/tenant-context` | Chỉ có trong profile kiểm chứng. Dùng bearer và scope riêng, trả `TenantId` và `UserId` từ `ITenantContext` bất biến của request. `X-Tenant-Id` tùy chọn phải là một GUID đúng tenant của token. Auth lỗi trả 401, không có context. Lỗi SQL authority theo boundary 503 hiện có. |
| `GET /api/v2/me` | Dùng cùng tenant bearer policy. Trả `Subject`, `DisplayName`, `ActiveTenantId`, `TenantRevision`, `MembershipRevision`, `PermissionRevision`, `Tenants`, `Permissions` và `Operations`. Mỗi mục `Tenants` chỉ gồm `TenantId` và `Name` của membership active thuộc chính subject. Profile dùng `Cache-Control: no-store`. `Permissions` và `Operations` lấy quyền hiệu lực của active tenant. Warehouse writes cần role/grant thích hợp và profile cutover. |
| `POST /api/v2/Warehouse/{List,Retrieve,Lookup}` | Dùng tenant bearer policy. SQL kiểm lại authority trong transaction đọc và áp TenantId cùng owner scope. Request/response tái sử dụng hợp đồng JSON Warehouse, giữ `TenantId` phía server. |
| `POST /api/v2/Administration/Role/{List,Create,SetPermissions}` và `POST /api/v2/Administration/Membership/{List,SetRoles,SetPermissions,SetActive}` | Tenant bearer với grant trực tiếp `Tenant:Admin`. Mỗi request dùng tenant của token. Body không có tenant selector. SetPermissions nhận tập thay thế, hỗ trợ direct deny cho Warehouse. Quyền `Tenant:Admin` được giữ nguyên khi thay tập quyền. ID thuộc tenant khác trả 404. |
| `POST /api/v2/Administration/Role/{Lookup,Reference}` | Cùng grant `Tenant:Admin`. Lookup áp search literal và phân trang. Reference đọc tối đa 501 row để chặn catalog quá 500 và trả `Revision`, `Unchanged`, `Entities`. Revision SHA-256 tính từ schema, active tenant và tập Role hiện hành. Cả hai đọc SQL sau khi kiểm quyền trong transaction. |
| `/api/v1/*` | Warehouse, Administration, `/me` và sessions tiếp tục dùng contract legacy. Tenant bearer bị từ chối tại bearer validation. Từ MTSD-03A, Warehouse v1 chỉ truy cập row chưa được gán tenant. List/revoke từng phiên legacy chỉ truy cập family có tenant NULL. Logout theo browser login và revoke-all theo tài khoản vẫn thu hồi tất cả family trong boundary tương ứng. |
| Default, managed và route Serene đã đóng | Route proof v2 không được đăng ký. Các bề mặt `/Services/*`, DynamicData/DynJS, File/Export và UI admin giữ trạng thái theo inventory hiện hành. |
| `GET /openapi/api-v2.json` | Chỉ có trong tenant proof. Hợp đồng lấy từ route inventory. Warehouse mutations xuất hiện khi profile cutover đăng ký các route tương ứng. SDK độc lập lấy từ [hợp đồng v2](../contracts/api-v2.openapi.json). |

OpenAPI và SDK v1 tiếp tục mô tả bề mặt single-tenant. Tenant bearer policy của `/api/v2/me` dùng scope và audience của tenant proof. Các policy Administration v1 tiếp tục dùng scope riêng cho quản trị global. SDK v2 kiểm `ActiveTenantId` sau mỗi lần đăng nhập. Partition của state dựa trên authority, client, subject và tenant. Web probe xóa session, kết quả lookup và draft trong bộ nhớ khi chuyển tenant. Native mở authorization mới cho tenant tiếp theo và giải phóng session trước đó.

## SQL authority và nâng cấp

- FluentMigrator `20261206140000` thêm `dbo.TenantMemberships.MembershipStamp`. SQL cấp GUID mới cho row hiện có. Khi insert, regrant hoặc import membership, bỏ cột stamp để SQL cấp giá trị mới kể cả khi tenant và user giống một row đã bị xóa. Trigger giữ identity bất biến khi update và revision tăng dần. Đổi `IsActive` tự tăng revision nếu writer chưa tăng trong cùng câu lệnh.
- EF Core migration `20261206083820_TenantAuthorityBinding` thêm `TenantId` và version authority vào `auth.TokenFamilies`. Hai field đồng thời NULL cho family legacy, hoặc đồng thời có giá trị cho family tenant. Version ghép tenant revision, membership revision và membership stamp. Refresh và bearer đối chiếu live qua SQL của Serenity, không dùng cache quyền tenant.
- Trong code exchange và refresh rotation, SQL giữ shared locks tới lúc giao dịch issuance commit. Nếu thu hồi membership đã khóa row trước, issuance chờ rồi đối chiếu trạng thái đã commit. Bearer mới đọc authority hiện hành ngay trong request. Proof chỉ trả context. Kiểm và khóa transactional cho truy vấn/ghi Warehouse thuộc MTSD-03.
- Version trên family đổi hiệu lực theo revision của tenant/membership và theo vòng đời stamp. Sau khi mở lại tenant hoặc membership, client phải chạy authorization flow mới. Organization là nhóm quản trị trong catalog. Đình chỉ quyền truy cập cho cả organization cần đổi trạng thái các tenant tương ứng.
- Chạy hai migration owner qua lệnh `--migrate` hiện có. Khi rollback binary, giữ schema mới để bảo toàn membership stamp và token-family binding. Managed/default giữ profile proof tắt. Database synthetic từng phát tenant token cần được giữ cách ly hoặc hủy theo lifecycle fixture trước khi quay về binary cũ. Nếu phục hồi snapshot hoặc import dữ liệu lịch sử có giữ lại stamp, chạy cổng offline invalidation trước khi mở lại truy cập. [Runbook recovery](../operations/sapi-04a-recovery.md#restore-từ-snapshot-cũ).

## Kiểm chứng

`TenantAuthorityTests` tạo tenant A/B trong cùng SQL Server, với A-only, B-only và A+B. Test dùng login, consent, PKCE và HTTP bearer thật. [Hồ sơ kiểm chứng](../evidence/MTSD-02A/closeout.md).

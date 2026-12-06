# Administration API

Contract 1.9.0 cung cấp các POST JSON ở `/api/v1/Administration`. Caller cần bearer có `administration.read` và quyền Serenity `Administration:Security`. Administration scope cấp cùng API audience hiện tại. Warehouse tiếp tục yêu cầu scope Warehouse. Từ 1.8.0, `POST /api/v1/Administration/Role/Lookup` cung cấp tùy chọn `RoleId` và `RoleName` với phân trang. Xem [Lookup API](lookup-api.md).

| Route | Operation ID | Payload |
| --- | --- | --- |
| `User/List` | `AdminUserList` | `Skip`, `Take`, `Search`, `Sort`, `IsActive`, `RoleId` |
| `User/Retrieve` | `AdminUserRetrieve` | `UserId` |
| `Role/List` | `AdminRoleList` | `Skip`, `Take`, `Search`, `Sort` |
| `Role/Retrieve` | `AdminRoleRetrieve` | `RoleId` |
| `UserRole/List` | `AdminUserRoleList` | `UserId` |
| `UserPermission/List` | `AdminUserPermissionList` | `UserId` |
| `UserPermission/ListRolePermissions` | `AdminUserPermissionListRolePermissions` | `UserId` |
| `RolePermission/List` | `AdminRolePermissionList` | `RoleId` |
| `Permission/List` | `AdminPermissionList` | `Skip`, `Take`, `Search` |

List mặc định 50 và nhận tối đa 200 mỗi lần. `Search` tối đa 100 ký tự. User tìm theo Username, DisplayName và Email. Role tìm theo RoleName. `Sort` nhận tối đa ba tên trường theo allowlist trong triển khai. Hậu tố ` desc` đảo chiều. Kết quả phân trang gồm `Entities`, `Skip`, `Take`, `More` và `TotalCount`.

User/Role responses chứa `Version` nghiệp vụ dạng UUID. User projection gồm UserId, Username, DisplayName, Email, IsActive và Version. Role projection gồm RoleId, RoleName và Version. Association reads trả toàn bộ tập, cùng Version của owner. Tập hơn 1000 phần tử trả `409 AssociationSetTooLarge`. `ListRolePermissions` ở UserPermission trả tập raw role grants, còn Version thuộc user. Catalog trả PermissionKey, Title, Group, Implies và CanGrant. CanGrant là gợi ý khi đọc.

Body giới hạn 64 KiB. Input JSON strict từ chối field ngoài contract và sort ngoài allowlist. Response đặt `Cache-Control: no-store`. [OpenAPI snapshot](api-v1.openapi.json)

## Khởi tạo tài khoản quản trị

Đặt `PermissionService:SuperAdmins` rõ ràng trước khi chạy managed host với client có scope administration. Nếu cấu hình nhiều tên, đặt `Administration:BootstrapUsername` bằng một tên trong tập đó. Chạy migrations rồi dùng `dotnet $sapiHost --bootstrap-admin` để provision qua prompt ẩn hoặc stdin từ kênh secret. Lệnh dùng modern password hashing hiện có và có thể khởi tạo system user chưa có mật khẩu. Chạy lại báo trạng thái đã khởi tạo và giữ credential hiện tại. Khi root chưa sẵn, readiness và protocol/admin traffic của managed deployment trả 503.

`Version` được backfill bởi migration và được cập nhật bởi SQL triggers cho profile, credential, role membership và quyền gán. Constraint RoleName so sánh không phân biệt hoa thường theo `Latin1_General_100_CI_AS` sau trim. Sửa tên trùng có chủ đích trước khi migrate. [Runbook managed clients](../operations/managed-clients.md)


## Vòng đời user

Lệnh ghi cần thêm scope `administration.write`. Create, SetPassword và thay đổi Username/Email cần `Administration:Credentials`.

| Lệnh | Request | Response |
| --- | --- | --- |
| `User/Create` | Username, DisplayName, Email tùy chọn, InitialPassword | UserId, Version |
| `User/Update` | UserId, Version, Entity với Username, DisplayName, Email, IsActive tùy chọn | UserId, Version |
| `User/SetPassword` | UserId, Version, NewPassword | UserId, Version |
| `User/Delete` | UserId, Version | Object rỗng |

Field vắng trong Update giữ giá trị cũ. `Email: null` xóa email. IsActive ở public JSON dùng `true` hoặc `false`, kể cả trong User/List và UserPermission/Effective. Update trả 400 khi IsActive là `null`, `0` hoặc `1`. Version cũ trả `409 AdministrationVersionConflict`. Tên reserved và self-disable/delete/SetPassword được bảo vệ. Delete vật lý dọn membership và direct permissions trong cùng giao dịch. Tham chiếu nghiệp vụ trả `409 UserInUse`. Credential mutation, deactivate hoặc delete thu hồi session qua account revision và cleanup queue hiện có.

Mọi lệnh ghi có `x-safe-to-replay=false`. Timeout hoặc mất ACK để outcome ở trạng thái chưa biết. Client có thể đọc lại dữ liệu để đối soát trước khi gửi lệnh mới. Credential fields chỉ dùng cho request và bị loại khỏi định dạng chẩn đoán mặc định của DTO .NET.


## Roles và membership

`Role/Create` nhận RoleName. `Role/Update` nhận RoleId, Version và Entity.RoleName. Hai lệnh trả RoleId và Version. `Role/Delete` nhận RoleId và Version, trả object rỗng. RoleName được trim và duy nhất theo collation đã công bố. Delete trả `409 RoleInUse` khi còn membership.

`UserRole/Update` nhận UserId, Version và RoleIds là toàn bộ tập mong muốn. Mảng rỗng xóa toàn bộ membership. ID trùng, không dương hoặc không tồn tại trả 400. Giới hạn 1.000 ID và 1 MiB. Thay đổi dùng UserVersion và trả UserId, Version mới.

Role mutations và membership thay đổi kiểm raw grant sources cùng virtual role sources có implications. Validator xử lý implication một cấp theo Serenity. Các lệnh kiểm tại transaction, gồm cả role thêm và bỏ khỏi membership.


## Quyền trực tiếp, quyền role và Effective

`UserPermission/Update` nhận UserId, Version và Permissions gồm PermissionKey và Granted dạng boolean bắt buộc. `false` ghi deny. Bỏ key khỏi toàn bộ tập quay về inherit. `RolePermission/Update` nhận RoleId, Version và PermissionKeys. Cả hai nhận tập rỗng để xóa, từ chối duplicate theo case-insensitive và giới hạn 1.000 keys, 100 ký tự mỗi key và 1 MiB. Chỉ key catalog được thêm hoặc thay grant. Key cũ không còn trong catalog vẫn đọc được và có thể bỏ nếu caller đủ quyền quản trị thay đổi đó.

`UserPermission/Effective` nhận UserId, trả UserId, IsActive, Version và Permissions hiệu lực theo evaluator Serenity. Target inactive hoặc source không hỗ trợ trả mảng quyền rỗng. Dữ liệu role và direct permissions cần đọc lại khi authority thay đổi. Version vẫn là UserVersion của owner. Dùng endpoint này cho hiển thị và đối soát quyền target. Dùng `/me` để đọc khả năng thao tác của phiên hiện tại.

Permission replacement kiểm Version, target authority và tier của key sau khi lấy khóa SQL. Toàn bộ replace set, Version, PermissionGeneration và audit commit cùng transaction. Các phiên còn hợp lệ thấy quyền mới qua request kế tiếp.

Audit nội bộ của hai lệnh replacement chỉ ghi thay đổi. Mỗi phần tử lưu PermissionKey, Before và After. Direct permission dùng `Inherit`, `Grant` hoặc `Deny` và role permissions dùng `Absent` hoặc `Grant`. Audit giữ actor, target, operation, correlation ID và thời điểm từ database. [Vận hành audit](../operations/sapi-04b-handoff.md#nâng-cấp-audit-quyền-quản-trị)

## Permission Tree (SAPI-09)

`POST /api/v1/Administration/Permission/Tree` (`AdminPermissionTree`) nhận `{}` và trả `Roots` gồm các node đệ quy từ Serenity `IPermissionKeyLister`. Yêu cầu `administration.read` và `Administration:Security`. Response dùng `Cache-Control: no-store`. Khi ghi full replacement cho User hoặc Role, lấy tập association đầy đủ cùng `Version` từ API tương ứng để giữ các key cũ vắng trong catalog. [Contract Permission Tree](permission-tree-api.md) · [Acceptance](../verification/permission-tree-acceptance.md).

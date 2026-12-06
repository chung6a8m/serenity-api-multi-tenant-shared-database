# ADR-005 — Permission Tree Catalog cho Web API và Client SDK

| Thuộc tính | Giá trị |
| --- | --- |
| Ngày | 06/12/2026 (Asia/Bangkok) |
| Trạng thái quyết định | ACCEPTED — chủ dự án chấp thuận hướng Permission/Tree |
| Trạng thái runtime khi ghi ADR | NOT_STARTED. Xem [closeout SAPI-09](../evidence/SAPI-09/closeout.md) để biết trạng thái hiện tại. |
| Increment | SAPI-09 |
| Baseline source review | `main 8023ac8b7e756367bd0aca7aef528f72b8f6e87d` |
| Liên kết | [Roadmap](../roadmap/permission-tree.md) · [Contract](../contracts/permission-tree-api.md) · [Acceptance](../verification/permission-tree-acceptance.md) |

## Cơ sở từ source

- `WarehousePermissionKeys.cs` có `[NestedPermissionKeys]` với `Warehouse:Read`, `Warehouse:Create`, `Warehouse:Update`, `Warehouse:Delete`. `WarehouseRow` và `WarehouseEndpoint` kiểm quyền qua Serenity ở phía server.
- `AdministrationPermissionKeys.cs` cũng dùng `[NestedPermissionKeys]`.
- `AppServices/PermissionKeyLister.cs` kế thừa `BasePermissionKeyLister`. `AdministrationReader.ListPermissionKeys` sử dụng `IPermissionKeyLister.ListPermissionKeys(includeRoles: false)`, `ITextLocalizer`, `BasePermissionService.GetImplicitPermissions` và `IPermissionGrantValidator.GetDenial`. `POST /api/v1/Administration/Permission/List` đã trả `PermissionKey`, `Title`, `Group`, `Implies`, `CanGrant` ở dạng phân trang.
- Public Serene 10.12.0 [PermissionCheckEditor.tsx](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Modules/Administration/UserPermission/PermissionCheckEditor.tsx) dựng nhóm từ các dấu `:`; [PermissionKeysDataScript.cs](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Modules/Administration/UserPermission/PermissionKeysDataScript.cs) dùng lister chính thức và [ImplicitPermissionsDataScript.cs](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Modules/Administration/UserPermission/ImplicitPermissionsDataScript.cs) dùng implicit permission metadata.

## Quyết định được chọn

1. **Tái sử dụng Serenity, không patch core**: giữ nguyên `NestedPermissionKeys`, services, permissions và endpoint Warehouse hiện hữu. Không tạo permission engine hoặc bảng catalog thứ hai.
2. Bổ sung endpoint đọc `POST /api/v1/Administration/Permission/Tree` với operationId `AdminPermissionTree`. Đây là **presentation DTO** cho client độc lập, không thay thế `Permission/List`.
3. Cây được sinh từ **toàn bộ** `IPermissionKeyLister.ListPermissionKeys(includeRoles: false)`, không phải page đầu của `Permission/List`. Prefix colon tạo virtual group ID kết thúc bằng `:`; permission thực dùng đúng key gốc. Node nhóm không cấp quyền được. Trường hợp `A:B` là leaf và `A:B:` là group phải giữ hai node phân biệt.
4. Leaf `Title` phải giữ cùng semantics và giá trị với `Permission/List.Title` ở cùng culture; group `Title` dùng localizer trước, fallback segment name. `Implies` là tập cạnh implication **trực tiếp** mà Serenity trả, không đồng nghĩa cha/con, không tính transitive closure.
5. `CanGrant` của leaf tính theo **caller hiện tại** bằng `IPermissionGrantValidator`; group luôn `false`. Không cache response/caller grantability chung giữa user/culture. Metadata này chỉ phản ánh `GetDenial` (grant tier và direct implications), **không** thay cho elevation/step-up, write scopes, quyền trên target, `Version` hay server-side validation khi ghi.
6. Tree không chứa role memberships, direct Grant/Deny/Inherit hay effective permissions của target. Client phải kết hợp các endpoint `UserPermission/List`, `UserPermission/ListRolePermissions`, `UserPermission/Effective`, `RolePermission/List` đã có và tiếp tục ghi qua `UserPermission/Update`/`RolePermission/Update`.
7. Bảo vệ cùng boundary với Administration read: OpenIddict bearer + `administration.read` + `Administration:Security`, strict JSON, no-store. Không mở lại `/DynamicData`, `/DynJS.axd`, không phụ thuộc `@serenity-is/corelib`.
8. Công bố `AdminPermissionTree` trong `/me.Operations`, OpenAPI và generated TypeScript/.NET SDK. Contract chỉ additive; candidate minor `1.9.0`, chờ kiểm comparator trên code PR.

## Ranh giới và lựa chọn không áp dụng

Hierarchy ≠ implied permissions ≠ assigned permissions ≠ effective permissions. Tích chọn nhóm trên UI chỉ được biên dịch thành thay đổi tập leaf keys thật; virtual group (`Warehouse:`) không phải permission có thể thêm vào assignment. Key legacy còn trong User/Role association nhưng không còn catalog không tự xuất hiện trong Tree. Không thêm tree search/paging/server-side UI behavior trong SAPI-09.

**Bảo toàn association khi ghi:** `UserPermission/Update` và `RolePermission/Update` thay thế **toàn bộ** tập quyền. Writer hiện chỉ gọi `ValidateListed` cho keys *mới thêm*; keys thay đổi/gỡ vẫn chịu `ValidateGrants`/role-source guard và kiểm `Version`. Vì vậy, key retired không được thêm lại, nhưng key đã lưu có thể giữ nguyên hoặc gỡ có chủ ý khi actor đủ quyền. Client phải đối chiếu complete association read trước khi gửi replace; không được âm thầm xóa key legacy chỉ vì nó vắng trong Tree.

Đã xem xét và không chọn: (a) bật Serene DataScripts/DynamicData làm public HTTP; (b) để từng client fetch mọi page `Permission/List` và tự nhân đôi logic cây; (c) xây dữ liệu node/permission riêng; (d) trả grant state của một target trong cây chung. Các phương án này tăng surface/coupling hoặc phá security consistency.

Nếu package pin thực tế có hạn chế của `IPermissionKeyLister` hoặc localizer, Codex phải ghi reproduction và dùng app-owned adapter nhỏ; **không** mặc nhiên đổi permission keys, bật DynamicScripts hay patch upstream.

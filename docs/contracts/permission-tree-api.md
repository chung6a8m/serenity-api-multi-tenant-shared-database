# Permission Tree API — SAPI-09

Contract 1.9.0 cung cấp cây quyền cho client độc lập. Kết quả HTTP và SDK nằm trong [closeout](../evidence/SAPI-09/closeout.md). [ADR-005](../decisions/ADR-005-permission-tree-catalog.md) · [Administration API](administration-api.md).

## HTTP

| Thuộc tính | Contract |
| --- | --- |
| Method/route | `POST /api/v1/Administration/Permission/Tree` |
| Operation ID | `AdminPermissionTree` |
| Request | `AdminPermissionTreeRequest` — JSON object `{}`, không nhận properties |
| Response 200 | `AdminPermissionTreeResponse { Roots: AdminPermissionTreeNode[] }` |
| Security | OpenIddict bearer, `administration.read` và Serenity `Administration:Security` |
| HTTP errors | 400 invalid JSON/body, 401 invalid/no bearer, 403 missing scope/permission, 405 method, 413 too large, 415 media type |
| Headers | `Cache-Control: no-store` |
| Limit | Strict Administration JSON, 64 KiB; không paging/search server-side |
| Compatibility | `1.9.0` bổ sung một operation và ba schema vào `1.8.0` |

Endpoint sử dụng `AdministrationReadEndpoint`, `[AdminJsonRequest]`, `[ApiServiceErrors]` và policy bearer hiện có. HTTP 405 trả header `Allow: POST`.

## Recursive DTO

`AdminPermissionTreeNode` có cùng shape ở mọi depth và **tất cả property bắt buộc**:

| Property | Kiểu | Quy tắc |
| --- | --- | --- |
| `Key` | string | Group: virtual prefix kết thúc `:`; leaf: permission key gốc |
| `Title` | string | Leaf giống `Permission/List.Title` cùng culture, group localized/fallback segment |
| `IsGroup` | bool | `true` cho virtual container; `false` cho permission thực |
| `CanGrant` | bool | Group luôn `false`; leaf dùng `IPermissionGrantValidator.GetDenial(key) is null`. Không hàm ý đủ step-up/elevation, write scope, quyền target hay `Version`. |
| `Implies` | string[] | Group `[]`; leaf direct implications như `Permission/List`, sorted ordinal |
| `Children` | AdminPermissionTreeNode[] | Child nodes, leaf có `[]`, không null |

`Roots` là array required, không có `Entities/Skip/Take/More`. Key duy nhất ở mỗi cây, nodes được sắp theo `Key` ordinal tại từng cấp. Bảo đảm DTO/schema recursive có thể sinh SDK TS và C# mà không trở thành `any`/`object`.

## Quy tắc dựng và phân quyền

- Nguồn duy nhất là toàn bộ `IPermissionKeyLister.ListPermissionKeys(includeRoles: false)`; **không dùng trang đầu** `Permission/List`. Tập leaf phải nhất quán với toàn catalog phẳng (bỏ marker group nếu lister cung cấp). Keys `Warehouse:Read`, `Warehouse:Create`, `Warehouse:Update`, `Warehouse:Delete` phải hiện đầy đủ.
- Với key `A:B:Read` tạo nhóm `A:` → `A:B:` → leaf `A:B:Read`; nếu còn permission `A:B`, nó là **leaf riêng** với group `A:B:`. Không map hierarchy sang `implies`; không cấp nhóm vào DB.
- Leaf title sử dụng cùng biểu thức `localizer.TryGet("Permission." + key) ?? key` như `AdministrationReader.ListPermissionKeys`. Group tìm local text cho group key theo Serene, fallback segment name (không hardcode module). `[DescriptionText]` không phải lời bảo đảm label đang được cung cấp.
- `BasePermissionService.GetImplicitPermissions` là nguồn implied map; trả **immediate** edges, không tính transitive closure, không tự tạo missing implied leaf. `CanGrant` lấy từ `grants.GetDenial(key) is null` ở mỗi request; có thể khác giữa hai admin đủ quyền đọc.
- No shared cache của response/`CanGrant`/culture-localized titles; chỉ reuse các source caches Serenity có invalidation phù hợp. Thu hồi quyền sau commit phải thể hiện trên request mới cùng bearer.
- Tree không truy vấn role/user của target và không chứa `Granted`, `UserId`, `RoleId`, `Version`, effective grants. Key retired có trong associations nhưng không đăng ký không tự thêm vào Tree.

## Ví dụ response rút gọn

```json
{}
```

```json
{
  "Roots": [
    {
      "Key": "Warehouse:",
      "Title": "Warehouse",
      "IsGroup": true,
      "CanGrant": false,
      "Implies": [],
      "Children": [
        {
          "Key": "Warehouse:Read",
          "Title": "Warehouse:Read",
          "IsGroup": false,
          "CanGrant": true,
          "Implies": [],
          "Children": []
        }
      ]
    }
  ]
}
```

Đã bỏ bớt các keys trong ví dụ; response thực phải có tất cả keys. `Title` và `CanGrant` ví dụ **không phải observed oracle**: chúng phụ thuộc localization và caller.

## Dùng cho User/Role editor tương lai

Client lấy Tree (catalog) rồi kết hợp `UserPermission/List` (true=Grant, false=Deny, vắng=Inherit), `UserPermission/ListRolePermissions` (raw inherited), `UserPermission/Effective` (evaluator thực), hoặc `RolePermission/List` (grant-only). Group checked/partial là **derived UI state** từ descendant leaf; khi lưu chỉ gửi leaf permission keys có thật đến `UserPermission/Update` hoặc `RolePermission/Update` với Version hiện tại. `CanGrant` chỉ hint cho khả năng thay đổi của **caller**, không chứng minh quyền target hoặc bypass writer validation. **Cảnh báo full replacement:** `UserPermission/Update` và `RolePermission/Update` thay thế toàn bộ tập quyền. Client phải đối chiếu **complete association read** (gồm cả key legacy/retired vắng trong Tree) với Tree trước khi ghi. Không tạo replace payload chỉ từ các leaf của Tree, vì như vậy sẽ vô tình gỡ các assignment không hiển thị. Giữ nguyên key retired đang có nếu người dùng chưa chủ ý thay đổi; nếu muốn gỡ, hiển thị rõ và áp dụng write guard cùng `Version` hiện tại. Writer chỉ kiểm `ValidateListed` với key *mới thêm*, nên việc giữ một key cũ không đồng nghĩa được cấp mới key đó. Virtual group hoặc key retired chưa tồn tại không được thêm như permission mới.

## OpenAPI/SDK

[OpenAPI 1.9.0](api-v1.openapi.json) khai báo request object rỗng, schema đệ quy qua `AdminPermissionTreeNode.Children` và response `Roots`. SDK TypeScript dùng `adminPermissionTree({})`, SDK .NET dùng `AdminPermissionTreeAsync(new())`. `/me.Operations` công bố `AdminPermissionTree` theo scope và quyền hiện hành.

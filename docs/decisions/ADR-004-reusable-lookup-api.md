# ADR-004 — Reusable Lookup Infrastructure cho Web API và Client SDK

| Thuộc tính | Giá trị |
| --- | --- |
| Ngày | 2026-12-06 (Asia/Bangkok) |
| Trạng thái quyết định | ACCEPTED — chủ dự án đã đồng ý hướng Reusable Lookup Infrastructure |
| Trạng thái thực thi | Đã triển khai trên nhánh SAPI-08. Xem [closeout](../evidence/SAPI-08/closeout.md) để biết trạng thái kiểm chứng. |
| Phạm vi | SAPI-08 — Web API, OpenAPI và TypeScript/.NET SDK; không triển khai UI sản phẩm |
| Nguồn | [Roadmap](../roadmap/reusable-lookups.md) · [Contract](../contracts/lookup-api.md) · [Acceptance](../verification/reusable-lookups-acceptance.md) |

## Bối cảnh

SAPI-02C đã mở `POST /api/v1/Warehouse/Lookup` qua `WarehouseListHandler` với search, paging, bearer, `Warehouse:Read`, record scope và `Cache-Control: no-store`. `WarehouseLookupRequest/Item/Response` là DTO công khai đã nằm trong OpenAPI và SDK TypeScript/.NET. [Endpoint](../../src/SerenityApi.Web/Modules/Warehouse/WarehouseEndpoint.cs) · [Lookup DTO](../../src/SerenityApi.Web/Modules/Warehouse/WarehouseLookup.cs) · [Proof SAPI-02C](../evidence/SAPI-02C/closeout.md).

Serenity/Serene có `[LookupScript]`, `RowLookupScript<TRow>` và `/DynamicData/`; các thành phần này phục vụ lookup script, có cách chọn cột và cache riêng. `RoleRow` và `UserRow` vẫn có `[LookupScript]`, nhưng host cố ý KHÔNG cài middleware DynamicScript và kiểm thử `/DynamicData/*`, `/DynJS.axd/*` trả 404. Một attribute trên Row không tương đương việc đăng ký public API. [Inventory](../evidence/SAPI-02C/endpoint-inventory.md).

Nguồn tham khảo upstream để đối chiếu khi triển khai: [Serenity Dynamic Scripts](https://serenity.is/docs/framework/dynamic-scripts/readme) và [Lookup Scripts](https://serenity.is/docs/framework/dynamic-scripts/lookups). Đọc nguồn đúng tag `10.12.0` đang pin trước khi dùng API/framework hook; không suy luận semantics từ tài liệu phiên bản khác.

## Quyết định

1. **Giữ nguyên ranh giới HTTP hiện có:** `DynamicData`/`DynJS` tiếp tục ĐÓNG. Không đăng ký `AddDynamicScripts` hoặc `UseDynamicScripts` chỉ để có lookup; không tạo public endpoint theo tên class/Row tùy ý từ request.
2. **Tái sử dụng metadata Serenity một cách có kiểm soát:** dùng `IIdRow`/`INameRow`, Id/Name field metadata (và các điểm mở rộng hợp lệ) cho định nghĩa lookup. Danh sách field thực sự trả về, search field, thứ tự sort và chính sách quyền là **allowlist của ứng dụng**, không suy ra một cách an toàn chỉ từ `[LookupInclude]`, `[QuickSearch]` hay `[LookupScript]`.
3. **Tách lõi dùng chung khỏi transport:** một component ứng dụng nhỏ thực hiện validation/normalization, request paging và định dạng trang; adapter truy vấn lấy dữ liệu từ cơ chế đọc hiện có. Giữ native Serenity List handler/record scope ở Warehouse; Role dùng source đọc Administration đang được bảo vệ, không viết query SQL mới bỏ qua policy. Không bọc thêm một DAL/repository framework.
4. **Mỗi lookup công khai phải được đăng ký rõ ràng:** route + policy + projection + source adapter được khai báo trong source/DI; không quét assembly để tự mở đường HTTP cho toàn bộ Row/LookupScript. Mục tiêu thêm một lookup mới chủ yếu bằng cấu hình/adapter mỏng, không copy logic phân trang/bảo mật.
5. **HTTP contract typed, OpenAPI typed:** tiếp tục `POST /api/v1/Warehouse/Lookup` không đổi request/response/status; chứng minh tái sử dụng bằng `POST /api/v1/Administration/Role/Lookup` với kiểu `int32` cho RoleId. Dùng endpoint typed mỏng thay vì duy nhất `/api/v1/Lookups/{key}` có ID `object` hoặc payload không xác định. Generated SDK độc lập không cần `@serenity-is/corelib`.
6. **Không cache chung response giữa caller:** lookup đọc theo token hiện thời, scope/permission/record scope hiện thời, response `no-store`. Không tái dùng server-side dynamic-script cache hoặc browser cache cho dữ liệu riêng người dùng. Cache là quyết định mới nếu có key/invalidation chứng minh đủ an toàn.
7. **Không suy diễn quyền từ UI:** permission và record scope phải được thực thi **trước** trả trang, kể cả search, page tiếp và khi quyền bị thu hồi. `/me` chỉ quảng bá operation đúng scope/client/quyền; không là authority thay thế endpoint.

## Ranh giới triển khai

- **Ổn định ABI/Wire:** giữ nguyên `WarehouseLookupRequest` (`Search`/`Skip`/`Take`), `WarehouseLookupResponse` (`Entities`/`Skip`/`Take`/`More`), item (`WarehouseId`/`Name`), `WarehouseLookup` operationId, status/headers và giới hạn SAPI-02C. Có thể tái cấu trúc nội bộ nhưng không thay đổi observable behavior.
- **Source adapter:** Warehouse ưu tiên gọi `WarehouseListHandler.ListAsync` để dùng lại `WarehouseReadScope.Apply`/field allowlist. Role có thể thích ứng `AdministrationReader.ListRolesAsync`, chỉ trả `RoleId`/`RoleName`; nếu cần cải tiến hiệu suất thì sửa trong reader/adapter có test SQL, không copy một truy vấn thiếu guard.
- **Projection:** metadata hỗ trợ định nghĩa, nhưng các cột PasswordHash, PasswordSalt, Email, SecurityRevision, Note, ReadOwnerUserId, Version, owner/audit fields không tự xuất hiện. `RoleLookup` chỉ có `RoleId`/`RoleName`; `WarehouseLookup` chỉ có ID/Name như cũ.
- **Lỗi/limits:** bearer-only; `401` không xác thực; `403` thiếu quyền; `400` input sai; `413` body quá mức. Thứ tự paging ổn định nhờ tie-break ID. Warehouse giữ `Skip = int.MaxValue` trả trang rỗng; Role mới trả `400` nếu `Skip > int.MaxValue - 201` theo guard Administration hiện có, và normalize `Take = 0`/`Take > 200` trước khi gọi reader. Role Lookup mới cần command timeout **5 giây tường minh** (AdminRoleList hiện chưa đặt riêng); giữ `no-store` và không đổi wire Warehouse.
- **Operation metadata:** khai báo `AdminRoleLookup` trong `ApiOperationCapabilities` và `ApiOpenApiDocument` cùng một mapping có test chống lệch. Scope `administration.read` và `Administration:Security`; Warehouse tiếp tục `warehouse.read`/`Warehouse:Read`.

## Không thuộc SAPI-08

Không bật lại Serenity UI/DynamicData, không xây lookup User/Permission công khai, không thêm multi-tenant, generic filter/sort client-controlled, selected-ID batch resolver, tree lookup, write API, shared distributed cache, endpoint runtime registration, source generation framework riêng hoặc đổi schema/row để phục vụ ví dụ. Các nhu cầu trên phải qua contract/security review khi phát sinh.

## Phương án đã cân nhắc

| Phương án | Kết luận |
| --- | --- |
| Bật toàn bộ DynamicData, dùng nguyên `RowLookupScript` | Ít code nhưng mở thêm surface và khác biệt auth/cache; không chọn cho bearer boundary hiện tại |
| Tạo mỗi lookup bằng SQL/DTO hoàn toàn riêng | Ít rủi ro kiến trúc ngắn hạn nhưng nhân đôi validation, paging và kiểm chứng; không chọn |
| Public endpoint `/Lookups/{key}` tự resolve Row qua reflection | Không đảm bảo typed SDK và dễ tạo auto-exposure; không chọn |
| Lõi dùng chung + registration explicit + typed HTTP wrappers | **ĐƯỢC CHỌN**; giữ hiệu quả tái sử dụng mà vẫn review được từng public surface |

## Điều kiện thay đổi quyết định

Nếu upstream hook của 10.12.0 cho phép tái sử dụng RowLookupScript *mà không bật dynamic HTTP/caching*, có thể tận dụng trong adapter sau khi chứng minh semantics bằng SQL/auth tests. Không được xem đó là yêu cầu phải sử dụng `RowLookupScript` bằng mọi giá. Patch core chỉ được đề nghị với reproduction, alternatives và [patch exception record](../templates/patch-exception.md); mục tiêu vẫn là **0 patch**.

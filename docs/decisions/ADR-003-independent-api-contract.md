# ADR-003: Contract HTTP/JSON độc lập với Serenity client runtime

| Thuộc tính | Giá trị |
|---|---|
| Ngày | 2026-12-04, Asia/Bangkok |
| Trạng thái quyết định | `ACCEPTED` cho baseline kiến trúc |
| Trạng thái triển khai | Baseline SAPI-00–04 `CLOSED`: OpenAPI 3.1 / contract 1.2.0, DTO me/session, Warehouse CRUD và SDK/client TypeScript/.NET trong phạm vi Development proof |
| Bằng chứng chạy thực tế | [SAPI-02 contract/SDK](../evidence/SAPI-02/closeout.md), [SAPI-03 CRUD và hai client](../evidence/SAPI-03/closeout.md), [API contract](../contracts/api-contract.md#1-trạng-thái-và-phạm-vi) |
| Định nghĩa contract chi tiết | [api-contract](../contracts/api-contract.md) |

## Bối cảnh

Một backend dùng Serenity không buộc mọi consumer phải là Serenity UI. Các service endpoints chạy trên ASP.NET Core và trả dữ liệu; client có thể gọi HTTP/JSON bằng transport của mình. Tuy nhiên, reuse endpoint native và có contract độc lập là hai việc cần chứng minh riêng.[^endpoint]

Code generator phục vụ UI có thể tạo typings hoặc helpers gắn với client runtime của Serenity. Các endpoint dynamic data cũng có policy riêng phục vụ UI. Những thành phần này hữu ích bên trong ứng dụng nhưng chưa phải cam kết API công khai.

## Quyết định

### 1. Công bố contract tại boundary HTTP

Nguồn để consumer tích hợp gồm OpenAPI đã kiểm chứng, tài liệu authentication, JSON examples và behavior của version API. SDK độc lập được sinh/viết từ contract này; không bắt client nạp `@serenity-is/corelib`, scripts của admin, `DynJS.axd` hoặc `DynamicData` trước khi gọi API.

Không hứa SDK độc lập chỉ vì file `.ts` có thể được copy. Proof phải biên dịch và gọi API từ một client sạch không có package/runtime Serenity; dependency graph và request thực tế là bằng chứng.

### 2. Giữ native CRUD khi contract phù hợp

CRUD đơn giản dùng `ServiceEndpoint`, async request handlers và Row metadata. Native envelope và request types có thể xuất hiện trong contract nếu được mô tả đầy đủ, giới hạn phù hợp và có compatibility tests. Không cần tạo DTO mapping mới cho mọi Row chỉ để thay tên lớp.

DTO ứng dụng được dùng khi boundary có vòng đời riêng hoặc dữ liệu trả về không phải một CRUD Row trực tiếp:

| Bề mặt | Hướng contract |
|---|---|
| CRUD đơn giản được kiểm soát | Native request/response + Row serialization được mô tả chính xác |
| `/api/v1/me` | DTO tối thiểu do ứng dụng sở hữu, bearer và cache policy riêng |
| `/api/v1/sessions` và commands revoke | DTO/session identifiers công khai do ứng dụng sở hữu |
| Business command | Request/response DTO thể hiện use case, không phát lộ internal handler state |
| Bề mặt external cần ổn định lâu dài | DTO và mapping rõ ràng để schema database có thể thay đổi độc lập |

Trước khi đưa một Row ra API phải xem field nào được đọc/ghi, thông tin nhạy cảm, derived fields và quan hệ tới dữ liệu nội bộ. Native handler không tự quyết định rằng mọi field trong entity đều phù hợp với consumer bên ngoài.

### 3. OpenAPI phải phản ánh serialization thực tế

`RowJsonConverter` có logic serialization/deserialization riêng cho `IRow`; nó xử lý fields và extension data, không đơn thuần tuần tự hóa tất cả C# properties. Vì vậy schema generator mặc định dựa trên reflection có thể mô tả sai payload.[^row]

Proof phải dùng response/request từ host chạy thật để xác nhận:

- Property names/casing, envelope và field selection.
- Trường bị lược bỏ so với trường có giá trị `null`.
- Nullable/required, write-only/read-only và lỗi validation.
- ID, số lớn, decimal, date/time và enum theo contract đã chọn.
- List, retrieve, create/update và trường hợp lỗi.
- Schema sau filter/customization và SDK được sinh từ schema đó.

Nếu Row không thể mô tả đáng tin cậy bằng công cụ đã chọn, dùng schema customization hoặc DTO tại boundary tương ứng. Không sửa Serenity serializer để làm schema generator dễ hơn nếu payload native đang đúng với yêu cầu.

### 4. Authorization và lỗi thuộc contract công khai

Business API chỉ nhận bearer theo [ADR-002](ADR-002-authentication.md). Consumer phải phân biệt request không được xác thực, không đủ quyền và lỗi dữ liệu. API status/error contract được định nghĩa trong [api-contract](../contracts/api-contract.md).

Tại source baseline, `ServiceAuthorizeAttribute` trả `400` với `NotLoggedIn`/`AccessDenied`, đồng thời không chọn auth scheme. Ứng dụng phải xử lý boundary để đạt `401`/`403` đã công bố, kiểm chứng cả middleware/policy và Serenity permission failures. Không giả định chỉ thêm `[ApiController]` hoặc OpenAPI metadata sẽ tự đổi behavior.[^authorize]

OAuth/OIDC protocol errors giữ quy tắc của protocol endpoint; không ép token endpoint vào một business API error envelope. Tương tự, UI cookie redirect và API challenge là hai behavior phải được test theo surface tương ứng.

### 5. Không dùng UserData như `/me` mặc định

Upstream có JSON route `/DynamicData/` và `UserDataScript`. Tuy nhiên, script `UserData` được đánh dấu permission public và trả dữ liệu mặc định khi không có user. Cache setting của script cũng không tự bảo đảm HTTP `no-store`.[^dynamic]

Do đó `/api/v1/me` là endpoint do ứng dụng sở hữu. Nó chỉ trả trường đã công bố, yêu cầu bearer hợp lệ và áp dụng cache policy theo auth lifecycle. Admin vẫn có thể dùng dynamic data theo nhu cầu nội bộ; consumer độc lập không phụ thuộc vào đường đó.

### 6. Compatibility là trách nhiệm có kiểm chứng

Thay đổi public schema, error code, pagination semantics, authorization requirement hoặc field serialization phải được đánh giá như thay đổi contract. Version của NuGet package không thay thế version/compatibility policy của API ứng dụng.

Các client không có quyền tự gửi mọi sort/criteria/field expression có thể biểu diễn bởi framework. API công bố subset được hỗ trợ và áp dụng authorization phía server. Permission trên một Row/type không tự giới hạn tập record mà caller được truy cập; module có owner/tenant phải bảo vệ các đường đọc/ghi liên quan.

## Phương án đã xem xét

| Phương án | Đánh giá |
|---|---|
| Yêu cầu frontend dùng corelib và typings sinh bởi template | Phù hợp admin nội bộ, không đáp ứng mục tiêu client runtime độc lập |
| Bọc mọi endpoint trong DTO mới ngay | Tăng code/mapping trước khi có nhu cầu ổn định contract; dùng chọn lọc |
| Công bố mọi native endpoint như public API | Không kiểm soát schema, authorization, errors và dữ liệu lộ ra; không chọn |
| Sinh OpenAPI rồi coi file sinh được là bằng chứng | Không phát hiện sai khác Row serialization hoặc lỗi transport; cần request/response thực tế |
| Dùng `/DynamicData/UserData` làm endpoint profile | Anonymous/cache/schema không đáp ứng contract `/me` đã chọn |

## Hệ quả

Đội backend phải duy trì một contract hữu dụng cho consumer bên ngoài, gồm lỗi và edge cases. Một số schema filters hoặc mapping DTO là application-owned code và phải được cập nhật khi serializer/package thay đổi.

Đội client có thể dùng framework bất kỳ. Đổi UI admin hoặc tắt module admin không làm thay đổi prerequisite của API client. OpenIddict access token được client coi là credential để chuyển tiếp; việc độc lập với Serenity không tạo yêu cầu decode token hoặc tắt encryption.

Tái sử dụng Row giúp tránh mapping không cần thiết, nhưng cũng làm một phần contract gần với model Serenity. Khi một surface cần decouple mạnh hơn, chuyển sang DTO với migration/versioning rõ ràng thay vì thay đổi shape âm thầm.

## Biểu diễn IsActive trong Administration

Quyết định SAPI-07F ngày 05/12/2026 giữ IsActive dạng JSON boolean trong contract 1.7.0 và hai SDK. Administration ánh xạ trạng thái số nội bộ của Serenity/SQL thành `true` hoặc `false`. Sparse User Update giữ trạng thái khi field vắng và trả 400 khi field là null hoặc số. [Hợp đồng Administration](../contracts/administration-api.md)

## Điều kiện xác nhận hoặc xem xét lại

Proof tối thiểu gồm một CRUD native, một DTO endpoint, OpenAPI khớp JSON thật và SDK độc lập chạy được authentication/business request theo baseline. Kiểm tra positive/negative responses, cookie-only rejection, permission failure, nullability và field visibility. Các tiêu chí và bằng chứng nằm ở [acceptance matrix](../verification/acceptance-matrix.md).

[SAPI-02](../evidence/SAPI-02/closeout.md) và [SAPI-03](../evidence/SAPI-03/closeout.md) đã CLOSED cho các DTO me/session, OpenAPI/SDK và Warehouse CRUD cùng hai client độc lập. [Baseline SAPI-00–04](../evidence/SAPI-00-04/closeout.md) giữ phạm vi Development/synthetic và provenance của từng proof; native SQL/Kestrel `503` và mất ACK refresh còn theo [backlog bàn giao](../operations/sapi-04b-handoff.md#backlog-kỹ-thuật). File/upload/export và hợp đồng tenant sản phẩm chưa nằm trong phạm vi đã chứng minh. Khi mở thêm boundary, tiếp tục đối chiếu JSON thực tế và SDK theo các tiêu chí trên.

[^endpoint]: [ServiceEndpoint](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Mvc/ServiceEndpoints/ServiceEndpoint.cs), [Serene project với server typings build](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Serene.Web.csproj).
[^row]: [RowJsonConverter](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/Entity/Row/RowJsonConverter.cs).
[^authorize]: [ServiceAuthorizeAttribute](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Mvc/Authorization/ServiceAuthorizeAttribute.cs).
[^dynamic]: [DynamicScriptMiddleware](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/DynamicScript/DynamicScript/DynamicScriptMiddleware.cs), [UserDataScript](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Modules/Administration/User/UserDataScript.cs).

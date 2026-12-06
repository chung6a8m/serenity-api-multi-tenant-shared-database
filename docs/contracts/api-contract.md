# Hợp đồng API v1

## 1. Trạng thái và phạm vi

Tài liệu này mô tả hợp đồng API v1 để triển khai theo từng increment. [OpenAPI v1](api-v1.openapi.json) liệt kê các operation hiện có trong profile Development proof. [OpenAPI thí điểm](warehouse-proof.openapi.json) và [payload HTTP SAPI-00C](../evidence/SAPI-00C/warehouse-http.json) lưu lại proof đọc Warehouse trước đó. Baseline là .NET 10, Serenity 10.12.0 và mã Serene trong cùng commit `96f7432b8a8616bc545c010dcc47346d38a6c21b`. Nguồn seed thực tế được ghi tại [upstream baseline](../references/upstream-baseline.md).

CRUD nghiệp vụ đi qua `ServiceEndpoint` → Row → request handler → behavior → `IUnitOfWork` của Serenity. Mục tiêu là dùng NuGet nguyên bản và không vá core. Frontend có thể chọn UI, runtime, hệ thống build và lịch phát hành riêng; chỉ phụ thuộc vào hợp đồng HTTP đã phát hành. Tài liệu về [tích hợp client](client-integration.md) và [vòng đời xác thực](../security/authentication-lifecycle.md) bổ sung các quy tắc trong tài liệu này.

Các nhãn dùng trong tài liệu:

| Nhãn | Ý nghĩa |
| --- | --- |
| Đã đọc nguồn | Hành vi thấy trong mã hoặc tài liệu upstream được dẫn nguồn; chưa chứng minh cấu hình ứng dụng hoạt động |
| Baseline triển khai | Quyết định ứng dụng cần hiện thực; có điều kiện nghiệm thu tương ứng |
| `NOT_VERIFIED` | Chưa có bằng chứng chạy thật cho tổ hợp package, serializer, middleware hoặc client |

## 2. Route, phương thức và lớp xử lý

Các đường dẫn công khai của ứng dụng nằm trong profile Development proof. `Warehouse` là module nghiệp vụ đầu tiên dùng native Serenity handlers cho cả đọc và ghi.

| Phương thức và route | Request | Response thành công | Lớp xử lý |
| --- | --- | --- | --- |
| `POST /api/v1/Warehouse/List` | `ListInput` | `WarehousePage` | Native list handler |
| `POST /api/v1/Warehouse/Lookup` | `WarehouseLookupRequest` | `WarehouseLookupResponse` | Cùng phạm vi dữ liệu với List |
| `POST /api/v1/Warehouse/Retrieve` | `RetrieveInput` | `WarehouseDetail` | Native retrieve handler |
| `POST /api/v1/Warehouse/Create` | `WarehouseCreateInput` | `WarehouseSaveResponse` | Native save handler, chế độ create, `IUnitOfWork` |
| `POST /api/v1/Warehouse/Update` | `WarehouseUpdateInput` | `WarehouseSaveResponse` | Native save handler, chế độ update, `IUnitOfWork` |
| `POST /api/v1/Warehouse/Delete` | `WarehouseDeleteInput` | `{}` | Native delete handler và `IUnitOfWork` |
| `GET /api/v1/me` | Không có body | DTO danh tính tối thiểu | Endpoint ứng dụng, kiểm tra bearer tường minh |
| `GET /api/v1/sessions` | Không có body | DTO danh sách phiên của chính người gọi | Endpoint ứng dụng và session service |
| `POST /api/v1/sessions/revoke` | DTO có `SessionId` | `ServiceResponse` | Thu hồi đúng phiên thuộc người gọi |
| `POST /api/v1/sessions/revoke-all` | DTO rỗng | `ServiceResponse` | Thu hồi mọi phiên của người gọi, gồm phiên hiện tại |

Native CRUD dùng JSON request và action name. Đây không phải cam kết REST với `GET /warehouses`, `PATCH` hoặc HTTP `DELETE`. Nếu sau này cần facade REST, facade đó phải có hợp đồng và phép ánh xạ riêng; không thay đổi ngầm hành vi v1.

List và Retrieve trả các field Warehouse dưới đây. Response ghi tên field PascalCase và bỏ `Note` khi giá trị SQL là `NULL` hoặc khi field bị loại khỏi selection.

| Field | Hợp đồng |
| --- | --- |
| `WarehouseId` | UUID do server cấp. |
| `Code` | Bắt buộc khi tạo, tối đa 32 ký tự và duy nhất. |
| `Name` | Bắt buộc khi tạo, tối đa 256 ký tự. |
| `IsActive` | Boolean, mặc định `true` khi tạo. Bản ghi có giá trị `false` vẫn xuất hiện ở List, Retrieve và Lookup nếu người gọi có quyền thấy bản ghi. |
| `Note` | Tùy chọn, cho phép `null`, tối đa 1.000 ký tự. |
| `Version` | UUID do server cấp để kiểm tra cạnh tranh ghi. |

Server quản lý phạm vi bản ghi và audit UTC. Các trường lưu trữ này nằm ngoài hợp đồng đọc và ghi.

`ServiceEndpoint` hiện tạo connection hoặc unit of work từ các tham số `IDbConnection`/`IUnitOfWork`, xử lý commit và dispose trong filter. `JsonRequestAttribute` bind tham số request bằng serializer Serenity. Vì vậy không gắn `[ApiController]` hoặc thay binder hàng loạt khi chưa chứng minh không làm hỏng convention, suy luận tham số và transaction. Cấu hình chính xác sẽ được kiểm tra ở `02A`. Nguồn: [ServiceEndpoint][src-endpoint], [JsonRequestAttribute][src-json-request].

Warehouse v1 nhận POST với body `application/json` mã hóa UTF-8, có thể có tham số `charset=utf-8`. Media type, charset hoặc content coding ngoài hợp đồng trả `415 UnsupportedMediaType`. Body trống, `null` hoặc JSON sai trả `400 InvalidRequest`. Sai method trả `405 MethodNotAllowed` và giữ `Allow`. Form và query không thay thế JSON body. Các form đăng nhập và OAuth giữ binding riêng. Nguồn: [JsonRequestAttribute][src-json-request].

## 3. Authentication, permission và ranh giới dữ liệu

Toàn bộ `/api/v1/*` được bảo vệ phải chọn scheme `OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme` một cách tường minh. Với authorization server và API cùng host, baseline dùng OpenIddict Validation cùng local server; cơ chế này có thể lấy cấu hình khóa ký và giải mã của server. Không giả định một lời gọi `AddJwtBearer` thông thường sẽ đọc được access token của OpenIddict. Token được client xem là chuỗi opaque, kể cả khi định dạng bên trong là JWT. Nguồn: [OpenIddict — API validation][oidc-validation].

Cookie phục vụ trang đăng nhập và admin tùy chọn. Chỉ có cookie mà không có bearer hợp lệ phải bị từ chối tại API. API không trả trang HTML đăng nhập hoặc redirect `302` để thay cho lỗi xác thực.

Ba lớp kiểm tra được thực hiện riêng:

1. **Danh tính và phiên:** token đúng issuer, audience, hạn dùng và trạng thái phiên; thực hiện chính sách thu hồi trong tài liệu xác thực.
2. **Quyền chức năng:** scope OAuth phù hợp và permission hiện tại từ hệ thống Serenity. Có token không đồng nghĩa được dùng mọi CRUD.
3. **Quyền trên dữ liệu:** giới hạn các bản ghi được phép đọc, sửa, xóa và liên kết. Permission ở cấp Row không thay cho điều kiện lọc bản ghi.

Điều kiện phân vùng dữ liệu phải xuất phát từ ngữ cảnh server và áp dụng cho `List`, `Retrieve`, `Create`, `Update`, `Delete`, lookup, file và export nếu các tính năng đó được mở. `Criteria`, `EqualityFilter`, `EntityId`, foreign key hay `IncludeColumns` từ client không được mở rộng phạm vi này. Dự án chưa chọn mô hình tenant sản phẩm; bộ dữ liệu hai phạm vi chỉ là kịch bản kiểm chứng isolation, không tự tạo yêu cầu đa tenant.

## 4. JSON và Row: hợp đồng phải giữ nguyên ý nghĩa

### 4.1. Tên trường, trường lạ và giá trị vắng mặt

Tên chuẩn trên wire và trong OpenAPI là PascalCase theo public name thực tế của Row hoặc property DTO: `Entity`, `EntityId`, `Entities`, `Skip`, `Take`, `Error`, `Code`, `Message`. Không đổi toàn ứng dụng sang camelCase để phù hợp một framework frontend.

Nguồn `JSON.Defaults.Strict` đặt `PropertyNamingPolicy = null`, bật đọc property name không phân biệt hoa thường, bỏ giá trị null khi ghi theo cấu hình mặc định và không cho unmapped member. `RowJsonConverter` dùng public name của field, theo dõi assignment và có đường mở rộng riêng. Do đó tên chuẩn trong schema và cách chấp nhận chữ hoa/thường ở đầu vào là hai vấn đề khác nhau. Cần test riêng DTO thường và Row; không mô tả việc đọc Row không phân biệt hoa thường chỉ từ một cờ của serializer. Nguồn: [JSON defaults][src-json], [RowJsonConverter][src-row-json], [Result][src-result].

Baseline không mở dictionary extension tùy ý cho public Row. Với request, trường không thuộc hợp đồng phải bị từ chối theo đường deserialize và guard đã kiểm chứng. Các property server-only có `[JsonIgnore]` có thể bị bỏ qua theo serializer thay vì phát sinh cùng lỗi với trường lạ; điều cần chứng minh là client không thể kích hoạt chúng. OpenAPI phải phản ánh thực tế này, không quảng cáo mọi trường hợp là cùng một lỗi `400` nếu chưa có test.

| Payload hoặc tình huống | Ý nghĩa cần bảo toàn |
| --- | --- |
| Không gửi một property trong `Entity` khi update | Không gán property đó; không tự chuyển thành null hoặc giá trị mặc định |
| Gửi property với `null` | Yêu cầu gán null; chỉ hợp lệ nếu schema, quyền ghi và business rule cho phép |
| Gửi `false`, `0` hoặc chuỗi rỗng | Giá trị được gửi tường minh; không được xử lý như property bị bỏ qua |
| Response không có một property | Có thể do null bị bỏ, column selection hoặc field chưa được chọn; client không suy luận rằng dữ liệu đã bị xóa |
| `Entity` chứa ID hoặc trường do server quản lý | Request không hợp lệ. Update và Delete nhận ID qua `EntityId` cấp ngoài. |

`SaveRequest<TEntity>` ghi rõ khả năng cập nhật từng phần dựa trên thông tin assignment của Row. Không thay Row bằng một POCO thông thường rồi mặc nhiên coi semantics vẫn giữ nguyên. Nguồn: [SaveRequest][src-save-request].

Ví dụ sparse update để xóa `Note` và giữ nguyên các trường khác:

```json
{
  "EntityId": "4ecf5c21-85e2-4abe-9d84-3fa7ca3e1558",
  "Version": "e25e6022-ad46-417e-bbca-fe9c434e7bae",
  "Entity": {
    "Note": null
  }
}
```

Client không được tạo payload bằng cách serialize một model màn hình chứa toàn bộ property mặc định. Chỉ gửi các trường có chủ ý thay đổi, kể cả khi dùng SDK C# hoặc TypeScript.

### 4.2. ID, số và thời gian

`EntityId` trong các model native có thể khai báo là `object`; điều này không có nghĩa API chấp nhận mọi loại JSON. Mỗi operation phải công bố đúng kiểu khóa của Row. Một schema tự sinh thành `object` hoặc `any` chưa đạt yêu cầu cho client độc lập.

| Kiểu dữ liệu | Điều phải khóa ở `02B`/`03A` |
| --- | --- |
| ID `Int32` | Miền giá trị và JSON number; các ví dụ số nhỏ không chứng minh được ID 64 bit |
| ID hoặc số `Int64` | Dạng number/string thực tế của converter và field; kiểm tra quanh `2^53 - 1`, `2^53`, biên `Int64`; client không ép chuỗi lớn sang JavaScript `Number` |
| `decimal` | Precision, scale, cách làm tròn, dạng JSON thực tế và round-trip không mất giá trị; không tự tuyên bố mọi decimal được gửi dưới dạng string |
| Ngày nghiệp vụ | Phân biệt ngày không có múi giờ với một thời điểm; quy ước riêng theo từng field |
| Thời điểm | Định dạng ISO 8601 và quy tắc UTC/offset rõ ràng; xác minh đường Row `DateTime` và DTO `DateTimeOffset` thay vì coi chúng tương đương |
| Enum, null, giá trị mặc định | Giá trị wire và tập giá trị hợp lệ lấy từ serializer đã chạy, không chỉ từ kiểu CLR |

Serenity đăng ký `SafeInt64JsonConverter`, nhưng Row cũng chuyển đổi theo từng field. Tên converter không đủ để chứng minh mọi đường serialize có cùng kết quả. Nếu native wire yêu cầu union number/string, OpenAPI và SDK phải giữ union hoặc có adapter ứng dụng được kiểm chứng. Không vá core serializer hoặc đổi định dạng toàn hệ thống chỉ để làm một code generator dễ chạy. Nguồn: [JSON defaults][src-json], [RowJsonConverter][src-row-json].

## 5. List, filter, sort và giới hạn

Warehouse List và Lookup dùng mặc định **50 bản ghi** và tối đa **200 bản ghi mỗi trang**. `Take` vắng, `null` hoặc `0` dùng mặc định 50. Giá trị lớn hơn 200 dùng 200. Response `Take` báo kích thước trang hiệu lực. `Skip` vắng hoặc `null` dùng 0. `Skip` hoặc `Take` âm trả `400 InvalidRequest`.

Ví dụ request chuẩn tối thiểu:

```json
{
  "Skip": 0,
  "Take": 50,
  "ExcludeTotalCount": false
}
```

Ví dụ response rỗng theo cấu trúc native; các giá trị phân trang phải được đối chiếu với handler chạy thật:

```json
{
  "Entities": [],
  "TotalCount": 0,
  "Skip": 0,
  "Take": 50
}
```

`Sort` là mảng chuỗi như `"Name"` hoặc `"Name desc"` theo converter của `SortBy`; trường được sort phải nằm trong danh sách cho phép của endpoint. `Criteria` là cấu trúc tiêu chí JSON của Serenity, không phải SQL hay chuỗi truy vấn tùy ý. `EqualityFilter` cần field allowlist và kiểu giá trị rõ ràng. Trường null trong `EqualityFilter` có semantics riêng theo native model; không dùng nó như một phép `IS NULL` tự suy ra. Nguồn: [ListRequest][src-list-request], [SortBy][src-sort-by].

Các yêu cầu bắt buộc khi mở List công khai:

- Thứ tự ổn định với khóa phân biệt khi phân trang; schema ghi rõ các field có thể search, sort và filter.
- Giới hạn độ sâu/độ rộng criteria, số field sort, độ dài chuỗi tìm kiếm, kích thước request và thời gian truy vấn ở mức phù hợp với dữ liệu thực tế.
- Allowlist các field có thể trả về. `IncludeColumns`, `ExcludeColumns`, `ColumnSelection`, `DistinctFields`, aggregate và group không được lách quyền đọc hoặc trở thành truy vấn tùy ý.
- `IncludeDeleted` chỉ được mở khi Row và permission tương ứng đã có. Những tính năng List chưa được công bố phải bị chặn hoặc có hành vi được tài liệu hóa; không vô tình mở toàn bộ chỉ vì property tồn tại trên base request.
- `TotalCount = 0` không chứng minh danh sách trống khi request loại bỏ việc tính tổng. Nếu chọn `IncludeMore`, client xử lý `More` theo schema thực tế. Nguồn: [ListRequest][src-list-request], [ListResponse][src-list-response].

Export đầy đủ là một thao tác riêng có permission, giới hạn khối lượng và cơ chế vận hành riêng. Không lấy trang List bị giới hạn rồi gắn nhãn “đã xuất toàn bộ”. Quyền bỏ giới hạn chỉ thuộc mã server được kiểm soát. Khả năng này đã có điểm mở rộng server-only trong native `ListRequest`, nhưng một export production vẫn cần thiết kế và proof riêng. Nguồn: [ListRequest][src-list-request].

Warehouse áp dụng các giới hạn sau trước khi xử lý truy vấn.

| Input | Giới hạn |
| --- | --- |
| JSON body của mọi route Warehouse | `Warehouse:MaxJsonBodyBytes` mặc định 16.384 byte. Vượt giới hạn trả `413 RequestTooLarge`. |
| Column selection và sort | `WarehouseId`, `Code`, `Name`, `Note`. Tối đa bốn phần tử trong mỗi danh sách. Sort dùng tối đa một lần cho mỗi field. Projection phải giữ lại ít nhất một field công khai. |
| Criteria | Một phép so sánh `[[field], operator, value]` với một field công khai và toán tử `=`, `!=`, `>`, `>=`, `<`, `<=`. |
| EqualityFilter và giá trị Criteria | UUID dạng `D` cho `WarehouseId`. `Code` tối đa 32, `Name` tối đa 256, `Note` tối đa 1.000 ký tự. `null` trong EqualityFilter bỏ qua field đó. |
| `ContainsText` | Tối đa 256 ký tự. |
| Thuộc tính ngoài DTO | Trả `400 InvalidRequest`, gồm các cờ nội bộ về phân trang, xóa mềm, distinct và column selection mode. |
| Lệnh SQL | Timeout 5 giây cho mỗi lệnh truy vấn Warehouse. |

`IsActive` và `Version` có trong response List/Retrieve. Tập trường hỗ trợ qua selection, sort và filter tiếp tục gồm `WarehouseId`, `Code`, `Name` và `Note`.

## 6. Ghi dữ liệu và transaction

Ba thao tác ghi yêu cầu cả hai scope `warehouse.read` và `warehouse.write`, quyền `Warehouse:Read` và lần lượt `Warehouse:Create`, `Warehouse:Update` hoặc `Warehouse:Delete`. Create chỉ nhận `Code`, `Name`, `IsActive` và `Note` trong `Entity`. Update nhận `EntityId`, `Version` và ít nhất một trường trong cùng tập đó. Khi Update, `Note: null` xóa giá trị và thuộc tính vắng giữ giá trị hiện hành. Delete nhận `EntityId` và `Version`. Hai giá trị này có dạng UUID `D` khác UUID rỗng.

Server đo độ dài chuỗi theo đơn vị mã UTF-16 trước khi xử lý, theo giới hạn `x-max-utf16-length` trong schema ghi. `Code` và `Name` được trim và phải còn ít nhất một ký tự sau khi trim. `Note` giữ nội dung đã gửi, kể cả chuỗi rỗng. Chỉ mục unique kiểm tra `Code` trên toàn bộ bảng theo collation của cột trong SQL Server. Code đã tồn tại trả `409 DuplicateWarehouseCode`.

Handler và behavior thực hiện validation, kiểm tra permission, foreign key trong cùng phạm vi dữ liệu và business rule. Các phép ghi thuộc một thao tác nghiệp vụ dùng cùng `IUnitOfWork`; thử nghiệm lỗi giữa chừng phải chứng minh rollback. Không coi thao tác EF Core trong `AuthDbContext` tự động nằm trong transaction Serenity. Những workflow đi qua hai miền lưu trữ cần thứ tự ghi, trạng thái bảo vệ và cơ chế phục hồi riêng trong tài liệu xác thực/vận hành.

Create gán Warehouse mới cho subject hiện tại. Với bản ghi đã có, Update/Delete áp dụng cùng phạm vi với List/Retrieve/Lookup. ID ngoài phạm vi và ID không tồn tại cùng trả `404 EntityNotFound`.

Create/Update trả `{ "EntityId": "…", "Version": "…" }`. Khi hai người sửa cùng một phiên bản, một lần ghi thành công và lần còn lại nhận `409 WarehouseVersionConflict`. Client lấy lại phiên bản mới và cho người dùng đối chiếu thay đổi trước khi gửi lệnh tiếp theo. `Version` là giá trị opaque trong JSON, do ứng dụng sinh và kiểm tra khi ghi. Delete dùng cùng quy tắc phiên bản, xóa bản ghi khỏi bảng và trả `{}` khi thành công.

Baseline chưa có hợp đồng idempotency cho `Create`, `Update`, `Delete`. Khi timeout sau commit hoặc mất response, client phải coi kết quả là chưa biết và đối chiếu trạng thái; không lặp lại mù. Nếu bổ sung idempotency, cần công bố key, phạm vi theo người gọi/operation, thời hạn lưu, ràng buộc payload và response replay trước khi bật retry tự động.

## 7. HTTP status và lỗi

Nguồn `ServiceAuthorizeAttribute` trả `400` cùng `NotLoggedIn` hoặc `AccessDenied`. Baseline public API ánh xạ ở **biên ứng dụng** thành `401` và `403`, giữ cấu trúc `ServiceError`. Đây là phần phải triển khai và kiểm thử, không phải hành vi đã có sẵn chỉ nhờ dùng Serenity. Nguồn: [ServiceAuthorizeAttribute][src-service-authorize].

| Tình huống | Status mục tiêu | Yêu cầu hợp đồng |
| --- | --- | --- |
| Thành công CRUD hoặc session command | `200` | Response native hoặc DTO đã công bố; không bọc thêm `data` tùy ý |
| Request/validation không hợp lệ | `400` | `Error.Code` ổn định; message có thể được địa phương hóa |
| Thiếu bearer hoặc bearer không còn hợp lệ | `401` | `Error.Code = NotLoggedIn`; challenge `WWW-Authenticate: Bearer` phù hợp nguyên nhân; không redirect |
| Đã xác thực, không đủ permission | `403` | `Error.Code = AccessDenied`; không refresh token để thử vượt quyền |
| Warehouse ngoài phạm vi hoặc không tồn tại | `404` | `Error.Code = EntityNotFound` |
| Code Warehouse trùng hoặc phiên bản đã thay đổi | `409` | `Error.Code = DuplicateWarehouseCode` hoặc `WarehouseVersionConflict` |
| Quá kích thước/quá tần suất | `413`/`429` khi mở giới hạn tương ứng | Hợp đồng riêng với reverse proxy; `Retry-After` nếu áp dụng |
| Media type không thuộc contract của route | `415` | Kiểm tra tại biên API; không áp quy tắc JSON cho token endpoint dùng form theo giao thức |
| Không đọc được trạng thái bảo mật có thẩm quyền | `503` | `Error.Code = SecurityAuthorityUnavailable`; không chạy nghiệp vụ hoặc cấp token dựa trên cached allow; lỗi `/connect/*` vẫn theo OAuth |
| Dịch vụ tạm thời không khả dụng vì lý do khác | `503` | Biên API dùng `Error.Code = ServiceUnavailable` khi ứng dụng trả status mà chưa có body. |
| Lỗi ngoài dự kiến | `500` | `Error.Code = InternalError`, thông điệp an toàn và correlation ID trong `Error.ErrorId` |

Ví dụ error shape:

```json
{
  "Error": {
    "Code": "AccessDenied",
    "Message": "Bạn không có quyền thực hiện thao tác này."
  }
}
```

Biên `/api/v1` trả `ServiceError` cho challenge trước action, lỗi native Serenity và lỗi HTTP rỗng của host. `WWW-Authenticate`, `Allow` và `Retry-After` được giữ khi có. API đặt `Cache-Control: no-store`. `/connect/*` giữ mã và body OAuth/OIDC. Proxy và lỗi mạng có thể trả response ngoài envelope API. [Kiểm chứng SAPI-02A](../evidence/SAPI-02A/closeout.md)

Các endpoint API khai báo bearer scheme tường minh. Nếu metadata chỉ có `[Authorize]` mặc định, biên `/api/v1` vẫn dùng bearer cho authenticate, challenge và forbid. Các mặc định tương ứng của UI dùng cookie.

## 8. `/me` và quản lý phiên

`GET /api/v1/me` dùng bearer tường minh và `Cache-Control: no-store`. DTO gồm `Subject`, `DisplayName`, `Permissions` và `Operations`. `Operations` chứa OpenAPI operation IDs của các thao tác hiện có mà caller đáp ứng scope của token, chính sách client và quyền Serenity. `Permissions` chứa các permission key công khai tương ứng, gồm Warehouse Read/Create/Update/Delete khi đủ điều kiện. Cả hai mảng được sắp xếp ổn định.

Các thao tác ghi Warehouse cần cả `warehouse.read`, `warehouse.write`, `Warehouse:Read` và quyền của thao tác. Các thao tác phiên sử dụng bearer hợp lệ và tiếp tục kiểm quyền trên phiên đích. Endpoint luôn kiểm record scope, input và điều kiện nghiệp vụ. Client có thể gọi lại `/me` khi quyền thay đổi hoặc sau 403, rồi cập nhật UI và quyết định thao tác kế tiếp.

Không dùng nguyên trạng `UserDataScript` làm `/me`. Nguồn Serene cho phép gọi script này với permission `*`; semantics và cache của dynamic script không thay cho bearer endpoint cá nhân có HTTP `no-store`. Nguồn: [UserDataScript][src-user-data], [DynamicScriptMiddleware][src-dynamic-data].

Các route session của SAPI-01C chọn bearer scheme tường minh và dùng DTO PascalCase.

| DTO | Các field |
| --- | --- |
| Phần tử trong `Entities` của session list | `SessionId`, `IsCurrent`, `CreatedAt`, `LastSeenAt`, `AbsoluteExpiresAt`, `ClientId` |
| Revoke một phiên | `SessionId` bắt buộc |
| Revoke tất cả | Request rỗng; thu hồi cả phiên hiện tại |

`SessionId` là GUID opaque do ứng dụng cấp cho family. Danh sách gồm các family còn hiệu lực của tài khoản và đánh dấu family đã cấp bearer đang gọi. `LastSeenAt` ghi lần cấp hoặc refresh gần nhất. Đọc danh sách giữ nguyên cả hai hạn idle và absolute. Hai command nhận JSON và trả `ServiceResponse`. ID không tồn tại và ID ngoài phạm vi người gọi cùng trả `404 EntityNotFound`.

Session list và response thao tác cá nhân đều `no-store`. Revoke trả thành công sau khi trạng thái chặn được ghi bền vững. Một bearer còn hợp lệ có thể revoke lại family cũ thuộc chính tài khoản theo hợp đồng idempotent của lệnh này. Revoke-all bao gồm bearer đang gọi và vô hiệu hóa các cookie đã cấp trước lúc commit. Trình duyệt dùng form `POST /Account/Logout` có antiforgery để chấm dứt lần đăng nhập trình duyệt hiện tại và các family đã cấp từ lần đăng nhập đó.

Sau khi thu hồi một family, lần đăng nhập trình duyệt đã cấp family đó phải xác thực lại trước khi cấp token mới cho cùng client. Authorization code đã cấp từ lần đăng nhập đó cho cùng client cũng bị từ chối khi đổi lấy token. Các client khác trên cùng cookie tiếp tục hoạt động nếu phiên của chúng còn hiệu lực.

## 9. Lookup, file và các mặt API bổ sung

`POST /api/v1/Warehouse/Lookup` dùng bearer có scope `warehouse.read` và quyền `Warehouse:Read`. Request JSON nhận `Search`, `Skip`, `Take`. `Search` tối đa 100 ký tự và được trim trước khi tìm theo `Code` hoặc `Name`. Giá trị vắng, `null` hoặc toàn khoảng trắng tìm trong toàn bộ tập Warehouse người gọi được thấy. So khớp văn bản theo collation của SQL Server.

Response luôn có `Entities`, `Skip`, `Take` và `More`, với `More` báo còn bản ghi ở trang kế tiếp. Mỗi item chỉ chứa `WarehouseId` và `Name`, sắp theo `Name` rồi `WarehouseId`. Phản hồi dùng `Cache-Control: no-store`. List, Retrieve và Lookup đều áp dụng cùng phạm vi phía server. Bản ghi dùng chung có `ReadOwnerUserId` null. Bản ghi có owner chỉ hiện với subject tương ứng. Cột đó thuộc schema lưu trữ, nằm ngoài DTO và không được dùng làm filter hoặc selection từ client.

Upload, download, export, DynamicData, DynJS và admin/demo hiện đóng. Hồ sơ inventory ghi các đường giữ lại cho health, đăng nhập, OpenID Connect và API bearer. Khi mở file, cần contract multipart, giới hạn kích thước/số file/loại nội dung, quyền upload tạm, quyền gắn vào bản ghi, quyền download và retention trước khi công bố route. [Inventory SAPI-02C](../evidence/SAPI-02C/endpoint-inventory.md).

## 10. OpenAPI và tiêu chí phát hành contract

Host xuất OpenAPI 3.1 từ route và bearer metadata, kiểm tra binding Warehouse qua MVC ApiExplorer và định nghĩa schema công khai trong mã ứng dụng. Phiên bản contract `1.9.0` có 32 operation, gồm Warehouse, `/me`, quản lý phiên và các route quản trị. [Administration API](administration-api.md) · [Permission Tree](permission-tree-api.md) · [Lookup API](lookup-api.md). [Fixture serializer](serialization-fixture.json) ghi payload test cho Row và giá trị biên. Quy trình xuất, sinh SDK và so sánh baseline nằm trong [tích hợp client](client-integration.md#9-sdk-version-và-quy-trình-phát-hành).

Danh sách kiểm chứng bắt buộc:

- Mỗi route có method, operation ID, bearer security, request body, success/error schema và status thực tế; không xuất các tham số DI như `IUnitOfWork` thành input cho client.
- Row schema thể hiện public name, field được phép đọc/ghi, optional so với nullable và assignment semantics; không phát hành toàn bộ property nội bộ qua reflection.
- `EntityId` được chuyên biệt hóa theo operation; union number/string, decimal, enum và thời gian khớp serializer.
- `Sort` dùng schema chuỗi native; `Criteria`, equality filter và field selection có giới hạn, ví dụ hợp lệ và ví dụ bị từ chối.
- Unknown field, property khác hoa/thường, field server-only, DTO rỗng và request thiếu body được kiểm tra bằng HTTP thật.
- Response `401`/`403`, `WWW-Authenticate`, JSON error, `no-store` và đường OAuth không bị rewrite được xác nhận.
- TypeScript client trung lập và C# client sinh/biên dịch từ cùng artifact. `02B` chứng minh auth, các route List/Retrieve đã có và schema fixtures; `03A` bổ sung contract khi Warehouse CRUD hoàn chỉnh; `03B` chạy toàn bộ CRUD và lỗi đại diện ở cả hai client mà không nhập mã UI Serenity.
- Artifact schema có phiên bản/hash, lưu cùng release và được diff trong build. Thay đổi phá vỡ contract phải có quyết định phiên bản/migration, không chỉ cập nhật snapshot.


## Nguồn tham chiếu

Các liên kết mã nguồn Serenity bên dưới đều được pin tại commit baseline; tài liệu sản phẩm trực tuyến có thể thay đổi và phải được kiểm tra lại khi nâng cấp.

[src-endpoint]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Mvc/ServiceEndpoints/ServiceEndpoint.cs
[src-json-request]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Mvc/Filters/JsonRequestAttribute.cs
[src-json]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/core/Json/Json.cs
[src-row-json]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/Entity/Row/RowJsonConverter.cs
[src-result]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Mvc/Results/Result.cs
[src-save-request]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/Models/SaveRequest.cs
[src-list-request]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/Models/ListRequest.cs
[src-list-response]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/Models/ListResponse.cs
[src-sort-by]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/Models/SortBy.cs
[src-service-authorize]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Mvc/Authorization/ServiceAuthorizeAttribute.cs
[src-user-data]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Modules/Administration/User/UserDataScript.cs
[src-dynamic-data]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/DynamicScript/DynamicScript/DynamicScriptMiddleware.cs
[src-lookup]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/DynamicScript/DynamicScriptTypes/LookupScript.cs
[oidc-validation]: https://documentation.openiddict.com/guides/getting-started/implementing-token-validation-in-your-apis.html

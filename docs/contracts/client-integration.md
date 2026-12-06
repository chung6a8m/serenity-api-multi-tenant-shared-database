# Tích hợp client độc lập

## 1. Mục tiêu và trạng thái

Client được tự chọn UI, runtime, build tool và lịch nâng cấp. Hợp đồng chung là OAuth/OIDC, HTTP JSON và [API v1](api-contract.md), không phải package UI, generated form, dialog hoặc runtime của Serenity.

[Client web](../../clients/web-probe/README.md) và [CLI .NET](../../clients/dotnet-probe/README.md) thực hiện Authorization Code + PKCE và dùng SDK sinh từ [OpenAPI v1](api-v1.openapi.json) cho toàn bộ Warehouse CRUD. Hai client giữ các chế độ probe chỉ đọc để tái lập bằng chứng trước đây.

Phạm vi backend đã chọn là .NET 10, Serenity 10.12.0 và Serene tại commit `96f7432b8a8616bc545c010dcc47346d38a6c21b`. Việc chọn TypeScript và C# cho client kiểm chứng không áp đặt hai công nghệ này lên frontend sản phẩm.

## 2. Ranh giới phụ thuộc

| Client được phụ thuộc | Client không cần dùng để tích hợp |
| --- | --- |
| Discovery/issuer, đăng ký client và redirect URI | Cấu trúc thư mục của ứng dụng Serene |
| OpenAPI đã kiểm chứng và ví dụ HTTP | Razor layout, form/grid/dialog Serenity |
| DTO và quy tắc JSON được phát hành | Reflection trực tiếp từ assembly server lúc client chạy |
| Permission trả về qua `/api/v1/me` để điều chỉnh UI | Một bản sao frontend của logic quyết định quyền trên dữ liệu |
| Mã lỗi ổn định, policy phân trang, phiên bản contract | Chu kỳ build hoặc deploy đồng bộ với backend khi contract không đổi |

Baseline kiểm chứng gồm một client TypeScript dùng Fetch và một client C# dùng HTTP client. Mỗi client có dependency/build riêng; không import server project, không chép UI bundle từ Serene và không cần cài Node trong host production chỉ để gọi API. Client khác có thể dùng cùng hợp đồng sau đó.

### Sergen có vai trò gì?

Service typing do Sergen sinh trong nguồn đã pin gọi `serviceRequest` và nhập type/helper từ corelib. Corelib hiện ưu tiên Fetch cho lời gọi bất đồng bộ; có fallback XHR đồng bộ và các nhánh tương tác jQuery khi thư viện đó hiện diện. Vì vậy không mô tả Sergen là “bắt buộc jQuery”, đồng thời cũng không xem output đó là SDK hoàn toàn trung lập với Serenity. Nguồn: [template service typing][src-sergen], [corelib services][src-corelib].

Có thể giữ Sergen cho admin tùy chọn. Đường tích hợp chuẩn cho client độc lập là OpenAPI đã được kiểm chứng → DTO/SDK hoặc Fetch/HTTP client thông thường. Nếu dùng generated service Sergen với route mới, phải kiểm tra base URL thực tế: helper có quy tắc thêm `/Services/` cho bare service key. Không giả định nó tự đổi sang `/api/v1/`. Nguồn: [corelib services][src-corelib].

## 3. Đăng ký client và đăng nhập

Authorization server OpenIddict chạy cùng host với API. Client dùng Authorization Code + PKCE; cấu hình scope, audience, đăng ký client, TTL và thu hồi lấy từ [vòng đời xác thực](../security/authentication-lifecycle.md). Không tạo một password-login JSON API riêng để client tự giữ mật khẩu người dùng.

Mỗi môi trường và loại client có registration rõ ràng. Redirect URI và post-logout URI được đăng ký chính xác; không dùng wildcard rộng. SPA và ứng dụng native là public client, không nhúng một “client secret” trong mã phân phối. Client dùng thư viện OAuth/OIDC phù hợp đã được đánh giá ở `00C`; không tự triển khai giao thức chỉ từ vài request mẫu.

Trình tự của client tương tác:

1. Đọc cấu hình issuer và client ID của môi trường; chuẩn bị transaction đăng nhập với `state`, PKCE `code_verifier`/`code_challenge` và `nonce` khi dùng OIDC.
2. Chuyển người dùng đến authorization endpoint bằng trình duyệt. Trang đăng nhập tối thiểu sử dụng user store Serene; cookie đăng nhập không thay cho access token API.
3. Kiểm tra callback theo giao thức, đổi authorization code bằng PKCE và xử lý lỗi OAuth nguyên trạng.
4. Giữ access token, refresh token và thông tin expiry theo chính sách loại client; dùng **access token** trong `Authorization: Bearer ...` khi gọi API.
5. Gọi `/api/v1/me` để lấy profile và permission hiện tại cho UI. Không dùng ID token làm access token và không quyết định permission từ dữ liệu token tự decode.

Giá trị token được coi là opaque. Baseline OpenIddict Validation có thể xử lý token được mã hóa khi dùng local server; client không được giả định token luôn là JWT ba phần đọc được. Thời điểm cần refresh dựa trên token response như `expires_in` và đồng hồ client có khoảng đệm đã kiểm thử, không phụ thuộc việc đọc `exp` từ chuỗi access token. Nguồn: [OpenIddict — API validation][oidc-validation].

## 4. Lưu token theo loại client

| Loại client | Baseline | Hành vi khi mở lại |
| --- | --- | --- |
| SPA độc lập | Access/refresh token trong bộ nhớ; không lưu token dài hạn vào `localStorage`, IndexedDB hoặc cache của service worker | Reload làm mất token trong bộ nhớ; bắt đầu lại authorization redirect với PKCE |
| Native/desktop | Access token trong bộ nhớ; refresh token trong kho bí mật của hệ điều hành, có chính sách xóa khi logout | Có thể refresh nếu phiên vẫn hợp lệ; nếu bị thu hồi/hết hạn phải đăng nhập lại |
| BFF | Lựa chọn bổ sung nếu nhu cầu sản phẩm yêu cầu; token ở server BFF, browser dùng cookie bảo vệ | Cần thiết kế CSRF, cookie, session và vận hành riêng; không phải baseline bắt buộc |

SPA cần giữ metadata ngắn hạn của transaction OAuth qua redirect, ví dụ theo cơ chế `sessionStorage` của thư viện được chọn. Metadata này là `state`/PKCE transaction, có thời hạn và bị xóa sau callback; không mở rộng thành lưu access/refresh token dài hạn. Cách thư viện xử lý phải được kiểm tra thực tế trước khi chấp nhận.

Sau reload, cookie đăng nhập tại authorization server có thể giúp hoàn tất authorization mà không yêu cầu nhập lại mật khẩu, nếu policy phiên còn cho phép. Đây là khả năng cần chứng minh, không phải cam kết silent iframe hay phụ thuộc third-party cookie. Logout hoặc thu hồi không được bị vô hiệu hóa bởi một cookie đăng nhập cũ; xem lifecycle xác thực.

Ứng dụng native mở system browser và xử lý redirect phù hợp với nền tảng; không nhúng màn hình nhập mật khẩu trong webview để thay thế authorization flow. Redirect loopback/custom scheme/claimed HTTPS phải được chọn cho nền tảng và có proof chống callback sai. Nguồn: [RFC 8252 — OAuth cho native app][rfc8252].

## 5. Gọi API bằng hợp đồng HTTP

Ví dụ request List; giá trị token là placeholder, không phải credential dùng được:

```http
POST /api/v1/Warehouse/List HTTP/1.1
Authorization: Bearer <ACCESS_TOKEN>
Accept: application/json
Content-Type: application/json

{"Skip":0,"Take":50,"ExcludeTotalCount":false}
```

Client trung lập cần một transport nhỏ có các trách nhiệm rõ ràng:

- Ghép base URL cấu hình với route đã công bố; không đưa token vào query string.
- Gửi JSON PascalCase đúng schema và `Authorization` header; với SPA bearer API, không dựa vào cookie và ưu tiên `credentials: omit`.
- Kiểm tra status và content type trước khi parse. Phân biệt lỗi mạng, response proxy không phải JSON, `ServiceError`, và lỗi OAuth.
- Giữ nguyên mã lỗi ổn định, correlation ID và các field lỗi cần hiển thị; không ghi token hoặc body nhạy cảm vào log.
- Có timeout/cancellation cho trải nghiệm client, nhưng không coi cancel hoặc timeout là bằng chứng server đã rollback.
- Không chứa retry chung cho mọi POST, không tự redirect sang một HTML login page khi nhận lỗi API.

Kiểm tra quyền tại frontend chỉ ẩn/hiện điều khiển và giúp thông báo dễ hiểu. Người dùng vẫn có thể gửi request ngoài UI; server là nơi thực thi permission, allowlist field và phạm vi dữ liệu.

### JSON có ý nghĩa nghiệp vụ

Các model UI thường chứa nhiều property mặc định. Khi update, client phải tạo payload từ tập field đã thay đổi, để giữ sự khác nhau giữa omitted và `null`. Với C#, một serializer luôn ghi mọi property nullable có thể biến “không sửa” thành “xóa giá trị”; SDK phải xử lý presence có chủ ý. Với TypeScript, không gọi `Number()` trên ID/số nguyên lớn nếu wire contract cho phép string.

Schema phải biểu diễn đúng `EntityId`, decimal, ngày/thời điểm, optional/nullable, enum và `Sort`/`Criteria`. Response có field bị bỏ qua không được tự đổi thành một lệnh ghi null lần tiếp theo. Chi tiết và bộ giá trị biên nằm trong [hợp đồng API](api-contract.md).

Client phân trang dựa trên `Take` thực tế và cờ/tổng đúng semantics của request. Không suy luận hết dữ liệu chỉ từ `TotalCount = 0` khi đã tắt tính tổng. Không gửi `Take = 0` với kỳ vọng tải toàn bộ; baseline dùng trang mặc định 50 và trần 200.

Warehouse Update/Delete dùng `EntityId` từ `WarehouseId` đã đọc và `Version` từ cùng bản ghi. Với `409 WarehouseVersionConflict`, đọc lại bản ghi rồi để người dùng đối chiếu với bản nháp. Với `409 DuplicateWarehouseCode`, giữ bản nháp và yêu cầu chọn code khác. C# gửi `new Optional<string?>(null)` để xóa `Note`, hoặc bỏ thuộc tính này để giữ giá trị. TypeScript dùng `Note: null` hoặc bỏ thuộc tính tương ứng.

## 6. Refresh, cạnh tranh và retry

Policy phiên baseline: access token 5 phút, refresh idle 7 ngày, absolute lifetime 30 ngày; cách tính và thời điểm thu hồi theo tài liệu xác thực. Client không tự gia hạn absolute lifetime bằng hoạt động nền.

Refresh dùng **single-flight trong phạm vi token family**: khi nhiều request phát hiện token sắp hết hạn, chỉ một tác vụ refresh được phép chạy; các request còn lại chờ kết quả đó. Nếu nhiều tab/process chia sẻ cùng family, phải phối hợp trên phạm vi đó. Chỉ khóa trong một HTTP interceptor không đủ để chứng minh không có hai tab dùng cùng refresh token. Nếu các tab dùng family độc lập, phải thể hiện điều đó trong mô hình phiên và kiểm thử.

Baseline đặt refresh reuse leeway của OpenIddict thành `null` theo chính sách strict đã chọn, không dựa vào grace mặc định. Một request refresh mất response có thể đã tiêu thụ token cũ. Client không retry mù token cũ: chuyển sang yêu cầu authorization lại, xóa trạng thái token không còn đáng tin và xử lý family theo lifecycle. Không quảng cáo khả năng tự phục hồi “hoàn toàn trong suốt” khi mất ACK.

Hai probe SAPI-01B yêu cầu `offline_access` và giữ bộ token trong bộ nhớ từng tab hoặc tiến trình. Mỗi lần đăng nhập cấp một family riêng, gồm cả khi các tab dùng chung cookie đăng nhập. Sau khi mất kết quả refresh, probe xóa bộ token trong bộ nhớ và luồng đăng nhập lại dùng `prompt=login` với PKCE mới. Request authorization mới trong profile này không mang thông tin nhận diện family cũ. Server vẫn áp dụng giới hạn thời gian và guard replay của family đó. Xem [web probe](../../clients/web-probe/README.md) và [.NET probe](../../clients/dotnet-probe/README.md).

SAPI-03B giữ family riêng trong bộ nhớ từng tab. CLI Warehouse trên Windows dùng vault DPAPI theo người dùng hệ điều hành và HTTPS authority. Tiến trình phải giữ khóa độc quyền của vault để dùng family lưu sẵn. Chế độ bộ nhớ của CLI dùng family riêng từng tiến trình. Khi API trả 401, hai client yêu cầu đăng nhập lại và chỉ khôi phục bản nháp sau khi `/me` xác nhận cùng `Subject`. Khi nhận 403 hoặc 503 từ API trong phiên đang hoạt động, client hiển thị mã lỗi và giữ nguyên số lần gửi thao tác.

| Kết quả nhận được | Hành động của client |
| --- | --- |
| Access token sắp hết hạn, chưa gửi business request | Chờ refresh single-flight, sau đó gửi request một lần |
| `401` xác nhận request bị từ chối ở lớp authentication trước business action | Có thể refresh và gửi lại tối đa một lần; nếu tiếp tục lỗi thì yêu cầu đăng nhập |
| `403` | Hiển thị thiếu quyền; không refresh-loop |
| `503` với `SecurityAuthorityUnavailable` | Hiển thị lỗi dịch vụ tạm thời; không xóa token như một kết luận chắc chắn “token sai”, không refresh-loop hoặc tự replay mutation |
| Lỗi OAuth `invalid_grant` hoặc family bị thu hồi | Dừng refresh, dọn token, yêu cầu đăng nhập lại; không dùng refresh token cũ |
| Refresh timeout/mất response | Kết quả chưa biết; không replay token cũ trong strict mode; authorization lại |
| List/Retrieve lỗi mạng | Có thể retry có giới hạn theo policy đọc và timeout; vẫn tôn trọng cancellation/rate limit |
| Create/Update/Delete timeout, mất ACK, lỗi gateway hoặc `5xx` sau khi gửi | Kết quả có thể đã commit; không tự gửi lại. Đối chiếu trạng thái hoặc dùng idempotency contract nếu sau này được công bố |
| `429` | Tôn trọng `Retry-After` nếu có; việc chờ không tự biến mutation thành thao tác retry an toàn |

Lựa chọn retry dựa trên semantics operation, không chỉ dựa vào HTTP method: native List/Retrieve cũng dùng POST. Ngoài lỗi authentication đã chứng minh xảy ra trước handler, client không được suy đoán rằng một response lỗi đảm bảo không có side effect. Luồng mất response của lệnh ghi cần UX “chưa xác định kết quả”, giữ dữ liệu người dùng và cho phép kiểm tra lại.

## 7. Logout và quản lý thiết bị

Client phân biệt logout phiên hiện tại, thu hồi một phiên khác và logout tất cả. Các thao tác này gọi session endpoint đã định nghĩa; việc chỉ xóa token khỏi bộ nhớ không thu hồi token đã phát hành ở server.

`GET /api/v1/sessions` chỉ trả các phiên của người đang đăng nhập. `SessionId` là ID opaque; client không truyền OpenIddict authorization ID hoặc refresh token để thay nó. Label thiết bị có thể giúp người dùng nhận biết nhưng không là bằng chứng danh tính thiết bị.

Sau khi thu hồi thành công phiên hiện tại hoặc tất cả phiên, client xóa token, profile và dữ liệu cache theo người dùng. Nếu thiết bị đang offline, có thể dọn trạng thái cục bộ ngay nhưng phải nói đúng rằng chưa xác nhận thu hồi từ server. Khi kết nối lại, không dùng một tác vụ nền vô hạn để đăng nhập lại trái với hành động logout.

## 8. CORS, cache và host khác origin

API và SPA có thể ở origin khác nhau. Baseline cấu hình allowlist origin chính xác theo môi trường và chỉ mở method/header cần thiết. Authorization redirect, token endpoint và resource API là ba đường cần kiểm chứng riêng; cấu hình CORS cho API không tự cấu hình được toàn bộ OAuth flow.

CORS không thay cho authentication hoặc permission và không giới hạn được client ngoài trình duyệt. Khi có cookie credential ở một mặt web khác, không ghép wildcard origin với credential policy. Nguồn: [ASP.NET Core CORS][cors].

`/api/v1/me`, session endpoints và dữ liệu cá nhân có `no-store` theo hợp đồng; client không đưa các response này vào cache offline mặc định. Với dữ liệu nghiệp vụ khác, chỉ cache khi đã có chính sách phân biệt tài khoản/phạm vi dữ liệu, hết hạn và dọn khi đổi tài khoản. Service worker phải loại trừ token endpoint và response cá nhân. Không cache chung lookup giữa các người dùng nếu permission hoặc phạm vi của họ khác nhau.

Nếu sau này chọn BFF, cookie/CSRF và origin policy của BFF là một hợp đồng mới cần kiểm chứng. Lựa chọn đó không làm thay đổi việc API resource chấp nhận bearer theo scheme tường minh.

### Lookup qua SDK

SDK TypeScript và .NET 1.8.0 hỗ trợ chọn Role bằng `adminRoleLookup({ Search, Skip, Take })` và `AdminRoleLookupAsync(new() { Search = search, Skip = skip, Take = take })`. Role Lookup cần bearer có `administration.read` và quyền `Administration:Security`. Warehouse Lookup giữ nguyên chữ ký và dùng `warehouse.read` cùng quyền `Warehouse:Read`.

SDK 1.9.0 đọc catalog quyền bằng `adminPermissionTree({})` hoặc `AdminPermissionTreeAsync(new())`. Đọc toàn bộ association và `Version` từ API User/Role trước khi tạo full-replacement payload. Cách này giữ các assignment cũ vắng trong Tree. [Permission Tree](permission-tree-api.md).

Dùng `Skip + Take` làm offset tiếp theo khi `More` là `true`. Mỗi lần gọi kiểm tra quyền hiện tại và response dùng `Cache-Control: no-store`. Các consumer độc lập minh họa cách lấy tùy chọn Role/Warehouse và nhận lỗi `400`/`403` qua SDK. [Hợp đồng Lookup](lookup-api.md) · [Consumer TypeScript và .NET](../../clients/administration-examples/README.md).

## 9. SDK, version và quy trình phát hành

OpenAPI v1 được xuất từ endpoint metadata của host và các schema chuyên biệt hóa trong mã ứng dụng. Hai SDK dùng cùng artifact và ghi phiên bản cùng SHA-256 trong file sinh. Generator thuộc repository và được pin theo source commit. Các lệnh tái tạo chạy từ root của repository với .NET SDK và Node.js đã pin.

```powershell
dotnet build src/SerenityApi.Web/SerenityApi.Web.csproj
dotnet src/SerenityApi.Web/bin/Debug/net10.0/SerenityApi.Web.dll --export-openapi docs/contracts/api-v1.openapi.json --environment Development --Authentication:EnableProofClient=true
node scripts/api-contract.mjs generate
node scripts/api-contract.mjs check
```

Endpoint Development `GET /openapi/api-v1.json` trả cùng artifact. Các probe gọi List/Retrieve, `/me` và session list bằng SDK. Xem [lệnh chạy hai probe](../operations/bootstrap.md#chạy-proof-sapi-00c). Project SDK .NET chỉ dùng .NET 10. SDK TypeScript dùng Fetch và các API JSON hiện đại để giữ nguyên token số của những field chính xác được khai báo. JSON số Int64 dùng `bigint` ở nhánh number và giữ chuỗi ở nhánh string. Decimal dùng text bên trong `DecimalNumber` với serializer ghi lại JSON number. Giá trị lịch và timestamp là chuỗi ở TypeScript.

Cả hai SDK yêu cầu địa chỉ HTTPS ngay khi tạo transport, kể cả loopback. Transport .NET sở hữu `HttpClient` với cookie và redirect tự động bị tắt. Ứng dụng truyền `Uri` và hàm cấp token, rồi dispose transport sau khi dùng xong.

Client cung cấp access token hoặc một `RefreshSession` cho transport. Mỗi `RefreshSession` phối hợp một family và xóa trạng thái khi kết quả refresh không xác định. Transport gửi mỗi operation một lần. `ApiError` giữ status, lỗi dịch vụ, Bearer challenge và Retry-After để ứng dụng quyết định cách hiển thị hoặc đăng nhập lại.

1. Sinh schema từ cấu hình backend thực tế, bổ sung schema/operation adapter trong mã ứng dụng khi convention hoặc converter cần hỗ trợ.
2. Chạy contract tests trên HTTP thật để kiểm tra status/header/body, Row presence và giá trị biên.
3. Sinh TypeScript/C# SDK bằng phiên bản generator đã pin; compile cả hai từ schema artifact đó.
4. Chạy scenario acceptance của hai client; lưu version/hash của schema, generator và SDK trong release evidence.
5. So sánh với contract đã phát hành. Thay đổi phá vỡ cần plan migration/version trước khi deploy backend.

CI tái xuất artifact từ host và so byte với snapshot, rồi kiểm tra file sinh. Trong PR, CI lấy snapshot từ commit nhánh đích và chạy `node scripts/api-contract.mjs compare BASE.json CANDIDATE.json`. Bộ so sánh báo các thay đổi cấu trúc cần đánh giá, kể cả bổ sung có khả năng tương thích. Đánh giá backwards compatibility và quyết định version hoặc migration trước khi chấp nhận baseline mới. Việc sửa snapshot trong PR vẫn để lại khác biệt với nhánh đích.

Đối với thay đổi có chủ đích, CI đối chiếu cả SHA-256 của baseline và candidate theo [lịch sử chuyển đổi contract](api-v1.transitions.json) và in tất cả JSON Pointer thay đổi. Nếu một trong hai artifact đổi byte, cặp đã ghi hết hiệu lực. Lệnh `compare` không kèm tệp chuyển đổi vẫn trả mã lỗi khi phát hiện khác biệt cấu trúc.

SAPI-02C dùng contract `1.1.0` trên cùng `/api/v1` của Development proof. Một số payload được schema `1.0.0` chấp nhận giờ trả `400 InvalidRequest` hoặc `413 RequestTooLarge` khi vượt giới hạn thực thi. Client cần gửi các giá trị trong giới hạn `1.1.0` và giảm kích thước request nếu gặp `413`. Sinh lại SDK từ artifact mới để gọi Lookup và dùng `More` để phân trang. [Giới hạn và tham số công khai](api-contract.md#5-list-filter-sort-và-giới-hạn).

SAPI-03A dùng contract `1.2.0` cùng đường dẫn `/api/v1`. Contract giữ các request đọc đã hỗ trợ và bổ sung `IsActive`, `Version` vào List/Retrieve. Client kiểm tra response theo schema đóng `1.1.0` cần chuyển sang schema mới. SDK mới có ba thao tác Warehouse Create/Update/Delete. Khi gọi các thao tác này, client cần xin thêm `warehouse.write` trong authorization flow và giữ `warehouse.read`. Access token đã cấp chỉ có `warehouse.read` tiếp tục gọi các thao tác đọc. [Hợp đồng ghi Warehouse](api-contract.md#6-ghi-dữ-liệu-và-transaction).

Khi nâng cấp, áp dụng migration và triển khai host `1.2.0` trước khi phát hành client dùng SDK `1.2.0`. SDK .NET `1.2.0` yêu cầu có `IsActive` và `Version` trong bản ghi List/Retrieve. Trong thời gian chuyển tiếp, SDK `1.1.0` chịu được các field response bổ sung và có thể tiếp tục đọc trên host mới.

Client gửi field theo schema mà nó biết; backend tiếp tục strict với request không thuộc contract. Đối với response, SDK nên chịu được field bổ sung không dùng đến khi điều này không làm mất ràng buộc kiểu. Không vô hiệu hóa strict request server để che một thay đổi không tương thích của SDK.

Chỉ nâng phiên bản framework backend không bắt buộc build lại mọi client. Ngược lại, đổi public field, semantics null, dạng ID/decimal, scope, status hoặc route có thể phá contract dù phiên bản NuGet chỉ tăng patch. Quyết định tương thích dựa trên diff và tests, không chỉ tên phiên bản package.

## 10. Bộ proof cho hai client

| Cổng | Bằng chứng phải có |
| --- | --- |
| `00C` | Hai ứng dụng tối thiểu khởi chạy riêng, nhận token bằng PKCE và gọi một protected endpoint; cookie-only bị từ chối |
| `02B` | Cùng OpenAPI artifact sinh/compile DTO hoặc SDK cho TypeScript và C#; đối chiếu wire cho Row, ID, decimal và thời gian |
| `03B` | Cả hai client thực hiện đủ Warehouse CRUD và phân trang, chỉ gửi field có chủ ý, xử lý lỗi validation/permission và scope isolation |
| `03B` | Refresh đồng thời trong một family, các tab độc lập, vault native khóa giữa tiến trình, mất response, logout phiên hiện tại và logout-all |
| `03B` | Reload SPA theo policy memory token; native dùng system browser và secure storage; không nhúng secret vào public client |
| `04A` | Client tiếp tục dùng được token hợp lệ sau restart host khi policy cho phép; token bị thu hồi vẫn bị từ chối sau restart |
| `04B` | Client đã phát hành tiếp tục chạy với backend sau upgrade theo cửa sổ tương thích được chọn |

Bằng chứng gồm phiên bản client/runtime, request/response đã che secret, kết quả tự động và mô tả tình huống mất mạng/cạnh tranh được tạo ra. Ảnh màn hình đăng nhập thành công đơn lẻ chưa chứng minh được hợp đồng hay vòng đời phiên.

## Nguồn tham chiếu

[src-sergen]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/codegenerator/Templates/ServiceTypingModular.scriban
[src-corelib]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/packages/corelib/src/base/services.ts
[oidc-validation]: https://documentation.openiddict.com/guides/getting-started/implementing-token-validation-in-your-apis.html
[rfc8252]: https://datatracker.ietf.org/doc/html/rfc8252
[cors]: https://learn.microsoft.com/en-us/aspnet/core/security/cors?view=aspnetcore-10.0


## Managed clients

Đọc [runbook đăng ký client](../operations/managed-clients.md). `ClientProfile` và `createClientProfile` xác thực bộ cấu hình authority, public client ID, scopes và callback trước khi gọi OAuth adapter. Session partition gồm HTTPS authority đã chuẩn hóa, client ID và subject lấy từ `/me`. Thay đổi subject hoặc client tạo partition khác. API transport nhận bearer như trước, còn code exchange và refresh tiếp tục qua thư viện OAuth của probe.

- [.NET probe và vault Windows](../../clients/dotnet-probe/README.md)
- [Web probe qua HTTPS](../../clients/web-probe/README.md)

Từ root trên Windows có SQL local, Chrome, OpenSSL, HTTPS dev certificate được trust và `playwright-core@1.57.0`, build .NET và web probe rồi chạy `node scripts/managed-client-proof.mjs <playwright-core-directory>`. Runner tạo synthetic SQL database và managed host, đóng các tiến trình con và dọn database sau khi chạy. Driver đọc launch URI qua pipe riêng và chỉ in trạng thái kiểm chứng.


## Nâng cấp profile lên contract 1.3

Triển khai host `1.3.0` trước khi phát hành SDK mới. `GET /api/v1/me` trả `Operations` bắt buộc. SDK 1.2 có thể đọc ba trường cũ trên host mới. Consumer validate schema 1.2 đóng cần nâng schema. Hai SDK mới trả protocol error khi host cũ thiếu `Operations`.

Đọc lại profile khi đổi phiên, identity, client hoặc authority. `Operations` mô tả khả năng thao tác hiện tại và có thể được đọc lại sau 403. Giữ kết quả của lần gửi trước đó và để caller quyết định lệnh tiếp theo.

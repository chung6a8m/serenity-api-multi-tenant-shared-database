# Kiến trúc serenity-api

| Thuộc tính | Giá trị |
|---|---|
| Ngày baseline | 2026-12-04, Asia/Bangkok |
| Cập nhật trạng thái | 2026-12-05, Asia/Bangkok; giữ nguyên các quyết định kiến trúc |
| Trạng thái triển khai | [SAPI-00–04 `CLOSED`](../evidence/SAPI-00-04/closeout.md): 13 increment trong phạm vi Development/synthetic một host |
| Kiến trúc đã chọn | Một ASP.NET Core host trên .NET 10, tổ chức theo module |
| Upstream | Serenity/Serene source tại tag `10.12.0`, commit `96f7432b8a8616bc545c010dcc47346d38a6c21b` |
| Thay đổi upstream | `0` patch Serenity core theo [inventory SAPI-04B](../evidence/SAPI-04B/inventory.md); tiếp tục kiểm chứng khi đổi package hoặc điểm mở rộng |

## 1. Mục tiêu và giới hạn

`serenity-api` cung cấp backend cho client phát triển độc lập, đồng thời tái sử dụng cơ chế dữ liệu, CRUD, người dùng, vai trò và quyền của Serenity/Serene. Client gọi HTTP/JSON và OAuth/OIDC; không cần nạp `@serenity-is/corelib`, chạy trang admin hay biết cơ chế `DynamicData` để sử dụng API.

Baseline giữ một host để giảm số thành phần vận hành. Host chứa business API, OpenIddict authorization server và validation, giao diện đăng nhập tối thiểu, cùng module admin khi cần. Đây là ranh giới module trong ứng dụng; chưa phải yêu cầu tách thành nhiều process, nhiều service hay nhiều database vật lý.

**Giao diện đăng nhập tối thiểu là bắt buộc.** Authorization Code cần một nơi để người dùng xác thực và tạo phiên cookie của authorization server. Tắt admin không đồng nghĩa tắt toàn bộ MVC, cookie hoặc `/Account/Login`. Cookie phục vụ tương tác đăng nhập/admin; business API phải yêu cầu bearer hợp lệ. Source Serene upstream hiện thực cookie login trong `AccountPage` và đăng ký cookie trong `Startup`.[^serene-auth] Ứng dụng đã tích hợp login surface này với OpenIddict và vòng đời phiên theo [SAPI-01](../evidence/SAPI-01/closeout.md); admin UI vẫn là surface tùy chọn chưa mở trong baseline.

Các quyết định nền nằm ở [ADR-001](../decisions/ADR-001-serenity-reuse.md), [ADR-002](../decisions/ADR-002-authentication.md), [ADR-003](../decisions/ADR-003-independent-api-contract.md). [ADR-004](../decisions/ADR-004-reusable-lookup-api.md) bổ sung quyết định về cơ chế lookup reusable nhưng không thay đổi ranh giới DynamicData/JSON của baseline. [ADR-006](../decisions/ADR-006-cached-reference-lookups.md) bổ sung cached reference lookup ở tầng API/SDK, không bật DynamicData và không thay ranh giới bearer/permissions; mọi cached HTTP request vẫn kiểm quyền hiện tại. [Owner decisions](../decisions/owner-decisions.md) giữ nguồn chấp thuận; [deployment và upgrades](../operations/deployment-and-upgrades.md) phân biệt baseline đã triển khai với các lựa chọn còn mở cho môi trường đích.

## 2. Sơ đồ thành phần

```mermaid
flowchart TB
    Client["Client độc lập"]
    subgraph Host["ASP.NET Core host · .NET 10"]
        Auth["OpenIddict + Auth UI bắt buộc"]
        API["Business API · bearer"]
        Admin["Admin UI tùy chọn · cookie"]
        Handlers["Serenity handlers + DAL"]
    end
    Users["Serene users, roles, permissions"]
    Business["Business tables"]
    AuthStore["OpenIddict stores · AuthDbContext"]
    Client -->|"Authorization Code + PKCE"| Auth
    Client -->|"HTTP/JSON + bearer"| API
    Auth --> Users
    Auth --> AuthStore
    API --> Handlers
    Admin --> Handlers
    Handlers --> Users
    Handlers --> Business
```

OpenIddict validation nằm trong cùng host với server và được cấu hình qua `UseLocalServer()`. API vẫn phải chọn validation scheme và policy rõ ràng cho endpoint của mình. Việc các thành phần dùng chung process không biến cookie của admin thành credential được chấp nhận trên business API.[^oid-validation]

## 3. Ranh giới sở hữu

| Thành phần | Tái sử dụng | Phần ứng dụng phải sở hữu |
|---|---|---|
| Serenity framework | Package upstream, Rows, handlers, behaviors, DAL, abstractions | Cấu hình, đăng ký DI, handler/behavior mở rộng trong module ứng dụng |
| Serene template | Cấu trúc ứng dụng, user/role/permission model và dịch vụ mẫu | Bản seed được truy vết nguồn; thay đổi đăng nhập, migration, module và vận hành |
| OpenIddict | Server, validation, managers, official EF Core stores | Protocol endpoints, client registration, claim mapping, policy và cấu hình khóa |
| Business API | `ServiceEndpoint`, async handlers và Rows cho CRUD phù hợp | Routes, DTO công khai, authorization, OpenAPI, lỗi và compatibility |
| Auth UI | Cookie login của ứng dụng dựa trên Serene | Giao diện tối thiểu và tích hợp với authorization flow |
| Admin UI | Các module quản trị thực sự cần | Bật/tắt module, quyền và route cookie riêng |
| Client/SDK | OAuth/OIDC và HTTP/JSON chuẩn | Client độc lập, token handling và SDK được sinh từ contract đã kiểm chứng |

Serenity core được tiêu thụ bằng package. Không đưa source framework vào solution để sửa nóng, không đổi package của upstream thành bản nội bộ cùng tên. Source được dùng làm bằng chứng đọc hiểu và để so sánh khi nâng cấp. Serene là template ứng dụng; sửa code đã sinh/seed trong repository này là thay đổi thuộc ứng dụng, cần ghi provenance nhưng không tự động là fork Serenity core.[^template-and-packages]

Không suy ra danh sách package hiện hành từ namespace. Ở baseline này, các project server chính là `Serenity.Net.Core`, `Serenity.Net.Services` và `Serenity.Net.Web`; `Data` và `Entity` là các vùng source trong Services. Cần kiểm tra package graph thực tế trước khi pin, không thêm `Serenity.Net.Data`/`Serenity.Net.Entity` chỉ vì tài liệu cũ hoặc namespace trùng tên.[^packages]

## 4. Mô hình dữ liệu

| Vùng dữ liệu | Chủ sở hữu mô hình và migration | Cơ chế truy cập |
|---|---|---|
| Users, roles, user roles, permissions | Module ứng dụng phát sinh từ Serene | Serenity DAL và dịch vụ user/permission hiện hữu |
| Business tables | Module nghiệp vụ | Serenity Rows, handlers và DAL |
| OpenIddict applications, authorizations, scopes, tokens | Module authentication | Official OpenIddict EF Core stores qua `AuthDbContext : DbContext` |
| Session/security state của ứng dụng | Module authentication và membership | `auth.TokenFamilies`, `auth.BrowserLoginSessions`, account revision và công việc cleanup bền vững; xem [auth lifecycle](../security/authentication-lifecycle.md) |

`AuthDbContext` không bắt buộc kế thừa `IdentityDbContext`. OpenIddict hỗ trợ một `DbContext` thông thường cho stores của nó; vì vậy thêm OpenIddict không tạo yêu cầu chuyển users hiện có sang ASP.NET Core Identity.[^oid-ef]

Baseline dùng SQL Server: dữ liệu membership/nghiệp vụ trong `dbo` do FluentMigrator quản lý, còn official OpenIddict stores và family/browser sessions trong schema `auth` do EF Core quản lý. Với profile authentication được bật, lệnh `--migrate` chạy migration `Default` trước rồi migration authentication; runtime phục vụ HTTP không tự chạy migration. Xem [AuthDbContext](../../src/SerenityApi.Web/Authentication/AuthDbContext.cs), [Program](../../src/SerenityApi.Web/Initialization/Program.cs) và [runbook một host](../operations/sapi-04a-recovery.md).

Quyền sở hữu migration vẫn tách biệt khi dùng chung database vật lý. Một migration không được vô tình sửa bảng thuộc subsystem khác. Transaction phối hợp giữa Serenity `IUnitOfWork` và EF Core `AuthDbContext` phải được mô tả và kiểm chứng theo thao tác cụ thể; các giới hạn tại hạ tầng đích được theo dõi trong [deployment và upgrades](../operations/deployment-and-upgrades.md).

## 5. Authentication và authorization

Có bốn bước độc lập trong một request business API:

1. OpenIddict validation xác minh access token theo cấu hình của API.
2. Adapter ứng dụng ánh xạ subject ổn định vào user hiện hành, kiểm tra trạng thái user/session theo [authentication-lifecycle](../security/authentication-lifecycle.md).
3. Policy API kiểm tra audience/scope và lựa chọn bearer scheme; Serenity kiểm tra permission key phù hợp với thao tác.
4. Handler/behavior áp dụng ràng buộc truy cập từng bản ghi, tenant hoặc owner nếu module cần.

`sub` phải ánh xạ tới user ID ổn định. Principal mà Serenity sử dụng cần `ClaimTypes.NameIdentifier` và `Identity.Name` là username canonical hiện hành. Đây không phải hai tên thay thế tùy ý: `GetIdentifier()` đọc `NameIdentifier`, còn các helper lấy user definition tại baseline có đường tra theo `Identity.Name`. Chỉ phát `sub` trong JWT mà không kiểm chứng mapping không đủ.[^claims]

`ServiceAuthorizeAttribute` là `IResourceFilter`. Nó kiểm tra principal/permission đang có và mặc định trả service error `NotLoggedIn` hoặc `AccessDenied` với HTTP `400`; nó không chọn authentication scheme. Vì vậy `[ServiceAuthorize]` không thay thế bearer policy. Status/error công khai phải theo [API contract](../contracts/api-contract.md), được adapter ứng dụng xử lý và test, giữ nguyên upstream.[^service-authorize]

Permission attribute theo Row/type và permission key không tự động chứng minh quyền đọc một record cụ thể. Scope OAuth, role, permission nghiệp vụ và quyền theo record có mục đích khác nhau; không dùng một lớp làm bằng chứng cho lớp còn lại. Các đường list, retrieve, create, update, delete và lookup liên quan đều phải có bằng chứng khi module có tenant/owner boundary.

Vòng đời access/refresh token, revoke, đổi mật khẩu/quyền, logout, session, cache invalidation, browser storage, CSRF, CORS và key rotation chỉ được định nghĩa tại [authentication-lifecycle](../security/authentication-lifecycle.md). Tài liệu kiến trúc này không tạo bộ policy số liệu thứ hai.

## 6. Business API và contract

CRUD đơn giản ưu tiên `ServiceEndpoint` cùng async handlers/Rows native. Điều này tận dụng validation, transaction và behaviors sẵn có, đồng thời giữ payload có thể gọi bằng HTTP client bất kỳ. Các thao tác `/api/v1/me`, sessions, commands hoặc bề mặt cần ổn định lâu dài dùng DTO do ứng dụng sở hữu. Không áp một lớp mapping DTO trung gian cho mọi Row nếu chưa có nhu cầu contract cụ thể.

Client độc lập không đồng nghĩa mọi response phải thoát khỏi cấu trúc Serenity. Client có thể hiểu một JSON envelope đã công bố mà không nạp runtime Serenity. Hợp đồng phải nói rõ pagination, criteria được phép, field selection, nullability, casing, dates, numeric IDs, lỗi và schema, không chỉ liệt kê route.

`RowJsonConverter` có hành vi serialization riêng. OpenAPI sinh bằng reflection trên C# properties chưa phải bằng chứng schema khớp JSON thực tế. Acceptance phải so sánh payload chạy thật với schema và biên dịch/chạy SDK độc lập không phụ thuộc corelib.[^row-json]

`/DynamicData/UserData` không được nhận là `/me` mặc định. Upstream có đường JSON `DynamicData`, nhưng `UserDataScript` cho phép anonymous và có cấu trúc/cache phục vụ UI. `CacheDuration = -1` không tự chứng minh response HTTP có `Cache-Control: no-store`. Ứng dụng sở hữu endpoint `/api/v1/me` với bearer, DTO và cache policy được kiểm chứng.[^dynamic-data]

Xem [API contract](../contracts/api-contract.md) và [client integration](../contracts/client-integration.md) để biết quy tắc công khai chi tiết.

## 7. Async và lifetime DI

Baseline upstream có async request handlers và các hooks tương ứng, ví dụ `PrepareQueryAsync`, `ApplyFiltersAsync`, `OnBeforeExecuteQueryAsync`. Khi chọn async handler, extension phải đi theo lifecycle async của đúng phiên bản. Không suy ra rằng override hook đồng bộ cũ sẽ chạy trên đường async mới; kiểm chứng điểm mở rộng đã dùng.[^async]

`AddServiceHandlers` đăng ký `IRequestContext` mặc định dưới dạng singleton. `DefaultRequestContext` đọc principal thông qua accessor thay vì giữ user cố định. Adapter singleton không được capture `AuthDbContext`, session repository scoped hoặc principal của một request trong constructor. Nếu cần scoped dependency, resolve theo request qua điểm mở rộng phù hợp hoặc cung cấp implementation `IRequestContext` riêng; kiểm chứng DI và request đồng thời.[^request-context]

## 8. Tiêu chí giữ kiến trúc đơn giản

- Một host và số module tối thiểu đủ cho use case đầu tiên.
- Package upstream được pin; application-owned adapter/handler được ưu tiên trước mọi đề xuất patch core.
- Không thêm framework mediator, event bus, generic repository hoặc abstraction bao quanh mọi API chỉ để tạo sẵn tầng.
- Không viết OpenIddict stores bằng Serenity DAL trong baseline; dùng integration EF Core được upstream duy trì.
- Không mặc định cần StartSharp/Pro. Việc public source có interface không chứng minh đã có concrete store, UI hay license cho tính năng thương mại.
- Tách service, đổi ORM diện rộng hoặc thay user model chỉ khi có yêu cầu và ADR mới.

## 9. Trạng thái triển khai và phạm vi bằng chứng

[Baseline SAPI-00–04](../evidence/SAPI-00-04/closeout.md) đã CLOSED ngày 05/12/2026 cho Development/synthetic một host. Các kết quả được đối chiếu theo milestone và source SHA trong từng hồ sơ:

| Milestone | Năng lực đã bàn giao | Hồ sơ |
| --- | --- | --- |
| SAPI-00 | Host/toolchain, principal Serenity, bearer/cookie và hai read probes | [Closeout 00](../evidence/SAPI-00/closeout.md) |
| SAPI-01 | Membership, vòng đời access/refresh, thu hồi phiên và trạng thái tài khoản | [Closeout 01](../evidence/SAPI-01/closeout.md) |
| SAPI-02 | HTTP/CSRF, OpenAPI, SDK TypeScript/.NET, lookup và giới hạn truy vấn | [Closeout 02](../evidence/SAPI-02/closeout.md) |
| SAPI-03 | Warehouse CRUD bằng Serenity handlers/UoW, concurrency/record scope và web/.NET clients | [Closeout 03](../evidence/SAPI-03/closeout.md) |
| SAPI-04 | Managed host, restart, khóa, restore/invalidation và rehearsal nâng cấp/rollback OpenIddict | [Closeout 04](../evidence/SAPI-04/closeout.md) |

[OpenAPI hiện tại](../contracts/api-v1.openapi.json) là OpenAPI 3.1, contract 1.2.0 với 10 operations. [Inventory SAPI-04B](../evidence/SAPI-04B/inventory.md) ghi bằng chứng 0 patch Serenity core. Rehearsal nâng OpenIddict giữ nguyên Serenity 10.12.0; mọi lần đổi package/điểm mở rộng tiếp theo vẫn phải chạy các proof chịu ảnh hưởng theo [acceptance matrix](../verification/acceptance-matrix.md).

Bằng chứng Chrome/Windows/SQL rehearsal giữ mức `LOCAL_VERIFIED`; kết quả CI chỉ áp dụng cho SHA được ghi trong run tương ứng. Closeout baseline không xác nhận CI của mọi HEAD về sau và không phải production acceptance. Các bổ sung sau closeout được ghi riêng tại [Create reconciliation](../evidence/SAPI-03B/warehouse-create-reconciliation.md) và [authentication defensive regressions](../evidence/auth-defensive-regressions/closeout.md). Các negative controls ở hồ sơ sau không thay cho mutant username hoặc mutant header skip CSRF; hai nhánh này vẫn theo trạng thái riêng trong ma trận.

Hai client web/native được chứng minh ở Development profile. Managed profile hiện nhận một public web client với callback HTTPS chính xác; xem [client registration](../../src/SerenityApi.Web/Authentication/AuthenticationMigration.cs) và [runbook một host](../operations/sapi-04a-recovery.md). Native 503/lost refresh ACK qua SQL/Kestrel, ingress, retention, RTO/RPO và các surface chưa mở tiếp tục ở [backlog bàn giao](../operations/sapi-04b-handoff.md#backlog-kỹ-thuật). [Roadmap](../roadmap/README.md) ghi các increment đã đóng và phạm vi phát triển tiếp theo.

[^serene-auth]: [Serene Startup](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Initialization/Startup.cs), [AccountPage](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Modules/Membership/Account/AccountPage.cs).
[^oid-validation]: [OpenIddict: Implementing token validation in your APIs](https://documentation.openiddict.com/guides/getting-started/implementing-token-validation-in-your-apis.html).
[^template-and-packages]: [Serene project](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Serene.Web.csproj), [upstream README](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/README.md).
[^packages]: [Core project](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/core/Serenity.Net.Core.csproj), [Services project](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/Serenity.Net.Services.csproj), [Web project](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Serenity.Net.Web.csproj).
[^oid-ef]: [OpenIddict: Entity Framework Core integration](https://documentation.openiddict.com/integrations/entity-framework-core.html).
[^claims]: [DefaultUserClaimCreator](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/core/Authorization/DefaultUserClaimCreator.cs), [AuthorizationExtensions](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/core/Authorization/AuthorizationExtensions.cs).
[^service-authorize]: [ServiceAuthorizeAttribute](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Mvc/Authorization/ServiceAuthorizeAttribute.cs).
[^row-json]: [RowJsonConverter](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/Entity/Row/RowJsonConverter.cs).
[^dynamic-data]: [DynamicScriptMiddleware](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/DynamicScript/DynamicScript/DynamicScriptMiddleware.cs), [UserDataScript](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Modules/Administration/User/UserDataScript.cs).
[^async]: [ListRequestHandlerAsync](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/RequestHandlers/List/ListRequestHandlerAsync.cs), [ServiceEndpoint](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Mvc/ServiceEndpoints/ServiceEndpoint.cs).
[^request-context]: [ServiceCollectionExtensions](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/RequestHandlers/Helpers/ServiceCollectionExtensions.cs), [DefaultRequestContext](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/RequestHandlers/Repository/DefaultRequestContext.cs).

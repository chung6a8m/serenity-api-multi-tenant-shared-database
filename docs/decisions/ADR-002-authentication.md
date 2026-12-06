# ADR-002: OpenIddict cùng host, giữ Serene user store và tách cookie khỏi bearer

| Thuộc tính | Giá trị |
|---|---|
| Ngày | 2026-12-04, Asia/Bangkok |
| Trạng thái quyết định | `ACCEPTED` cho baseline kiến trúc |
| Trạng thái triển khai | Baseline SAPI-00–04 `CLOSED`: Authorization Code + PKCE, token/session lifecycle, bearer boundary và recovery trong phạm vi Development/synthetic một host |
| Bằng chứng chạy thực tế | [SAPI-01](../evidence/SAPI-01/closeout.md), [SAPI-02](../evidence/SAPI-02/closeout.md), [SAPI-04](../evidence/SAPI-04/closeout.md); provenance local/CI theo source ở từng hồ sơ |
| OpenIddict baseline pin | `7.10.1`, commit `101aeb482264eed64c1b4b34bf8be11a50ff826b` |
| Policy chi tiết duy nhất | [authentication-lifecycle](../security/authentication-lifecycle.md) |

## Bối cảnh

Client độc lập cần đăng nhập theo giao thức chuẩn, nhận access token và gọi business API. Serene đã có user/role/permission model, password validation và cookie sign-in. Chuyển toàn bộ users sang ASP.NET Core Identity sẽ thêm một migration lớn không xuất phát từ yêu cầu hiện tại.

OpenIddict cung cấp protocol server/validation và các stores cho applications, authorizations, scopes, tokens. Ứng dụng vẫn phải cung cấp user authentication, principal và policy phù hợp. Tài liệu integration chính thức hỗ trợ `DbContext` thông thường; `IdentityDbContext` chỉ là lựa chọn khi ứng dụng dùng ASP.NET Core Identity.[^server][^ef]

## Quyết định

### 1. Authorization Code + PKCE là flow cho client tương tác

Host chạy OpenIddict server và validation. Client tương tác dùng Authorization Code + PKCE. Cookie của authorization server duy trì phiên đăng nhập trong trình duyệt; business API dùng access token bearer. Endpoint đăng nhập xác thực người dùng bằng cơ chế Serene hiện hữu qua adapter của ứng dụng.

Giao diện login tối thiểu, handler submit, cookie authentication, validation và phản hồi lỗi là thành phần bắt buộc. Admin UI có thể bị tắt mà flow authorization vẫn phải hoạt động. Việc giữ password validator để kiểm tra form login không phải quyết định bật Resource Owner Password Credentials grant.

Client registrations, redirect URIs, origins, scopes, consent và browser token handling tuân theo [authentication-lifecycle](../security/authentication-lifecycle.md) và [client integration](../contracts/client-integration.md). Các giá trị môi trường thực tế được theo dõi tại [owner-decisions](owner-decisions.md).

### 2. Một user store, hai vùng persistence

Giữ users, roles và permissions hiện có trong mô hình Serene và Serenity DAL. OpenIddict không tạo yêu cầu chuyển users sang ASP.NET Core Identity. Nâng cấp password hashing và hỗ trợ hash legacy theo [authentication-lifecycle](../security/authentication-lifecycle.md) là phần bảo vệ tài khoản do ứng dụng sở hữu, có thể thực hiện mà vẫn giữ user store này.

Thêm `AuthDbContext : DbContext` cho official OpenIddict EF Core stores. Context này sở hữu các entity applications, authorizations, scopes và tokens của OpenIddict. Migrations của auth có chủ sở hữu riêng, không quản lý lại các bảng Serene/business.[^ef]

| Khái niệm | Trách nhiệm |
|---|---|
| User identity | Serene user ID ổn định và trạng thái user hiện hành |
| Password validation | Dịch vụ ứng dụng dựa trên Serene |
| Role/permission nghiệp vụ | Permission service của Serenity/Serene |
| Client, authorization, scope, token persistence | OpenIddict managers và official EF Core stores |
| Application session và yêu cầu revoke | Module auth của ứng dụng theo auth lifecycle |

Token table không tự định nghĩa toàn bộ khái niệm session của sản phẩm. Quan hệ giữa user, browser login, authorization, refresh-token family và session phải được mô tả, lưu trữ và kiểm chứng như policy ứng dụng. Không nhận một interface public là bằng chứng đã có concrete session store sẵn để triển khai.

### 3. API chọn bearer scheme một cách tường minh

Business endpoints chỉ chấp nhận OpenIddict validation bearer scheme. Auth UI và admin có policy cookie riêng. Endpoint protocol của authorization server dùng OpenIddict server integration đúng vai trò; không áp một blanket bearer policy lên cả host làm hỏng flow tương tác.

`UseLocalServer()` nhập cấu hình của server nội bộ, gồm signing/encryption keys, cho OpenIddict validation. Nó không thay thế việc gắn authentication scheme, scope/audience policy hoặc kiểm tra trạng thái user/session cho endpoint.[^validation]

`ServiceAuthorizeAttribute` không chọn scheme; nó chạy dưới dạng resource filter dựa trên principal sẵn có. Do đó chỉ thêm `[ServiceAuthorize]` vào controller chưa đáp ứng yêu cầu bearer-only. Cookie hợp lệ phải vẫn bị từ chối khi request business API không có bearer hợp lệ.[^service-authorize]

HTTP `401`/`403`, `WWW-Authenticate` và body lỗi công khai phải theo [API contract](../contracts/api-contract.md). Mặc định upstream trả `400` cho `NotLoggedIn`/`AccessDenied`; ứng dụng phải thích nghi ở boundary của mình và kiểm chứng cả authentication failure lẫn permission failure, không sửa core để đạt status mới.[^service-authorize]

### 4. Principal nối OpenIddict với Serenity qua identity ổn định

Ánh xạ phải giữ được cả identity ổn định và username mà Serenity đang dùng:

| Giá trị | Quy tắc thiết kế |
|---|---|
| OIDC `sub` | Giá trị ổn định ánh xạ tới user ID; không dùng username có thể đổi |
| `ClaimTypes.NameIdentifier` | ID mà helper và permission service Serenity đọc |
| `Identity.Name` | Username canonical hiện hành, được xác định từ user store |
| Display name | Dữ liệu hiển thị, không dùng làm identity |
| Scope/audience | Giới hạn quyền gọi API của token; không thay permission nghiệp vụ |

Ở baseline, `DefaultUserClaimCreator` thêm `NameIdentifier`, còn nhiều helper `GetUserDefinition` tra `ByUsername(identity.Identity.Name)`. Vì vậy cần proof mapping thực tế sau token validation, không suy đoán rằng JWT middleware tự tạo đúng principal.[^claims]

Adapter tra từ subject ổn định, áp dụng user/session policy và cung cấp principal tương thích. Đổi username, vô hiệu hóa/xóa user hoặc đổi quyền phải theo một policy nhất quán; không dựa vào claim name hoặc danh sách quyền cũ trong access token để cấp quyền mãi đến hết hạn. Chi tiết invalidation, caching và thời hạn nằm trong auth lifecycle.

### 5. Giữ access-token encryption mặc định

OpenIddict dùng JWT và mặc định mã hóa access tokens. Baseline giữ hành vi này; client độc lập chỉ cần chuyển token tới API, không cần giải mã token. `UseLocalServer()` cho phép validation trong cùng host sử dụng cấu hình signing/encryption của server.[^formats][^validation]

Không gọi `DisableAccessTokenEncryption()` chỉ để frontend khác Serenity hoạt động. JWS-only là lựa chọn interoperability riêng nếu một resource server ngoài host có yêu cầu thực tế; khi đó cần ADR/bằng chứng tương thích và thay đổi cấu hình tương ứng. ID token và access token có vai trò khác nhau; client không dùng ID token làm credential của business API.

Signing/encryption credentials của OpenIddict và ASP.NET Core Data Protection keys phải được vận hành theo [deployment-and-upgrades](../operations/deployment-and-upgrades.md). Development credentials không phải cấu hình production được phê duyệt.

### 6. Pin và proof tương thích trước tích hợp rộng

Pin baseline `OpenIddict 7.10.1` được đối chiếu tới upstream release công bố `2026-12-03T16:09:56Z` và commit `101aeb482264eed64c1b4b34bf8be11a50ff826b`. Source khai báo `net10.0` trong tập target frameworks. Hai dữ kiện đó là `SOURCE_REVIEWED`; không chứng minh package graph thực tế của ứng dụng restore/build/run thành công.[^oid-version]

`SAPI-00A` xác minh NuGet availability và khóa SDK/runtime cùng graph Serenity. `SAPI-00B` tích hợp OpenIddict `7.10.1` và EF Core SQL Server `10.0.15` vào host. Các phiên bản đã resolve và content hash nằm trong [lock file của host](../../src/SerenityApi.Web/packages.lock.json). [SAPI-01](../evidence/SAPI-01/closeout.md) kiểm chứng lifecycle; [SAPI-04B](../evidence/SAPI-04B/closeout.md) diễn tập nâng cấp và rollback OpenIddict trên SQL synthetic. Candidate `8.0.0-preview.8.3250` chỉ dùng cho rehearsal; pin baseline vẫn là `7.10.1`.

## Phương án đã xem xét

| Phương án | Đánh giá |
|---|---|
| Tự phát JWT và tự viết refresh/session protocol | Tăng bề mặt protocol và lifecycle phải tự bảo trì; không chọn |
| Chuyển users sang ASP.NET Core Identity ngay | Có thể là lựa chọn sản phẩm tương lai, nhưng chưa cần cho integration OpenIddict và có chi phí migration |
| Dùng cookie cho tất cả API | Không đáp ứng baseline client bearer độc lập và khó giữ boundary đã chốt |
| Tắt hoàn toàn UI/MVC/cookie vì gọi là API project | Làm mất user authentication surface cần cho Authorization Code |
| Custom OpenIddict stores trên Serenity DAL | Thêm implementation concurrency/token persistence riêng; official EF Core stores được chọn |
| Tách authorization server sang service riêng ngay | Tăng vận hành, discovery/key distribution và phối hợp dữ liệu; chưa cần trong baseline |
| Tắt encryption mặc định | Chỉ xem xét khi có resource-server interoperability requirement, không phải yêu cầu của frontend độc lập |

## Hệ quả

Ứng dụng có thêm EF Core nhưng phạm vi giới hạn ở auth persistence; Serenity DAL vẫn phục vụ users và business data. Team phải quản lý hai migration owners và ranh giới transaction, nhưng tránh phải viết token stores riêng.

Một host có nhiều scheme đòi hỏi endpoint policy rõ ràng và kiểm tra negative cases. Các mốc hết hạn, refresh rotation/reuse, revoke, logout, sessions, user changes, key rotation và lỗi xử lý song song phải có bằng chứng riêng; việc login thành công một lần không chứng minh lifecycle an toàn.

DI adapter phải tôn trọng singleton mặc định của `IRequestContext` và các dependency Serenity. `AuthDbContext`/scoped services không được capture trong singleton. Quy tắc kỹ thuật này được giải thích tại [architecture overview](../architecture/overview.md).

## Điều kiện xác nhận hoặc xem xét lại

Các proof được theo dõi trong [acceptance matrix](../verification/acceptance-matrix.md) và [roadmap](../roadmap/increments.md). Cần chứng minh: login khi admin tắt, code+PKCE exchange, bearer validation, cookie-only bị từ chối trên business API, claim mapping, user/permission changes, migrations riêng và lifecycle đã chốt.

Nếu không thể thực hiện qua application-owned integration với packages nguyên bản, ghi reproduction và xem xét lại ADR. Không đánh đồng `SOURCE_REVIEWED` với runtime evidence hoặc giảm yêu cầu để đạt mục tiêu `0` patch core.

[^server]: [OpenIddict: Creating your own server instance](https://documentation.openiddict.com/guides/getting-started/creating-your-own-server-instance.html), [Serene AccountPage](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Modules/Membership/Account/AccountPage.cs).
[^ef]: [OpenIddict: Entity Framework Core integration](https://documentation.openiddict.com/integrations/entity-framework-core.html).
[^validation]: [OpenIddict: Implementing token validation in your APIs](https://documentation.openiddict.com/guides/getting-started/implementing-token-validation-in-your-apis.html).
[^service-authorize]: [ServiceAuthorizeAttribute](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Mvc/Authorization/ServiceAuthorizeAttribute.cs).
[^claims]: [DefaultUserClaimCreator](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/core/Authorization/DefaultUserClaimCreator.cs), [AuthorizationExtensions](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/core/Authorization/AuthorizationExtensions.cs).
[^formats]: [OpenIddict: Token formats](https://documentation.openiddict.com/configuration/token-formats.html).
[^oid-version]: [OpenIddict release 7.10.1](https://github.com/openiddict/openiddict-core/releases/tag/7.10.1), [tag ref](https://api.github.com/repos/openiddict/openiddict-core/git/ref/tags/7.10.1), [Directory.Build.props tại commit pin](https://github.com/openiddict/openiddict-core/blob/101aeb482264eed64c1b4b34bf8be11a50ff826b/Directory.Build.props).

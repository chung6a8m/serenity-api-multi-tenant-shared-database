# Upstream baseline và giới hạn bằng chứng

| Thuộc tính | Giá trị |
|---|---|
| Ngày đối chiếu nguồn | 2026-12-04, Asia/Bangkok |
| Ngày đồng bộ trạng thái | 2026-12-05, Asia/Bangkok |
| Repository ứng dụng | `chung6a8m/serenity-api` |
| Trạng thái tài liệu | Giữ mốc source ban đầu; đã đồng bộ với closeout SAPI-00–04 |
| Trạng thái triển khai | [SAPI-00–04 CLOSED](../evidence/SAPI-00-04/closeout.md), Development/synthetic một host |
| Phạm vi bằng chứng hiện có | Source/metadata upstream, baseline ứng dụng và hồi quy bổ sung; provenance theo từng source/môi trường |
| Restore, build, migration, runtime | [Closeout baseline](../evidence/SAPI-00-04/closeout.md) và các hồ sơ được dẫn tại mục 4; không suy ra CI của HEAD khác |

## 1. Cách đọc tài liệu này

`SOURCE_REVIEWED` nghĩa là đã đối chiếu đúng nội dung source hoặc metadata tại mốc ghi rõ. Nhãn này không khẳng định application integration đã hoạt động. Một source có class/method/target framework không chứng minh package graph hoặc runtime của repository này thành công.

`NOT_VERIFIED` nghĩa là chưa có bằng chứng thực thi được lưu cho kết luận tương ứng. Không thay bằng `PASS` từ suy luận, tài liệu vendor, sample hay việc một release đã tồn tại. Quy tắc lưu logs, commit, môi trường và kết quả nằm ở [evidence-policy](../verification/evidence-policy.md).

Các lựa chọn kiến trúc ở [overview](../architecture/overview.md) và các ADR là quyết định của ứng dụng. Chúng có thể dựa trên source đã đọc nhưng vẫn cần proof theo [acceptance matrix](../verification/acceptance-matrix.md).

## 2. Mốc và version được đối chiếu

| Hạng mục | Giá trị đã quan sát | Trạng thái và ý nghĩa |
|---|---|---|
| Serenity source repository | `serenity-is/Serenity` | `SOURCE_REVIEWED`; monorepo chứa cả `src/`, `common-features/` và `serene/` |
| Serenity source tag | `10.12.0` | `SOURCE_REVIEWED`; annotated tag object `d55c1fd39be6fa4a35ff57fc5d7eec6989d44f4e` |
| Commit của tag | `96f7432b8a8616bc545c010dcc47346d38a6c21b` | `SOURCE_REVIEWED`; permalink dùng cho các kết luận Serenity bên dưới |
| `SerenityVersion` | `10.12.0` | Metadata source; restore đã được chạy ở 00A |
| `CFPackageVersion` | `10.12.0.0` | Metadata common-features; không tự suy ra version string đã publish/normalize của mọi package |
| `SereneTemplateVersion` | `10.11.0.0` | Metadata template tại chính source tag `10.12.0`; không ghi nhầm thành `Serene.Templates 10.12.0` |
| `Serenity.Net.Core` TFM | Kế thừa `netstandard2.1` từ `src/Directory.Build.props` | `SOURCE_REVIEWED`; Core project không override TFM ở file đã đọc |
| `Serenity.Net.Services`, `Serenity.Net.Web` TFM | `net10.0` | `SOURCE_REVIEWED`; hai project khai báo trực tiếp |
| Serene Web TFM | `net10.0` | `SOURCE_REVIEWED`; là cơ sở chọn host .NET 10 |
| OpenIddict candidate release | `7.10.1` | `SOURCE_REVIEWED`; release ổn định, công bố `2026-12-03T16:09:56Z` |
| OpenIddict tag commit | `101aeb482264eed64c1b4b34bf8be11a50ff826b` | `SOURCE_REVIEWED`; tag `7.10.1` trỏ trực tiếp tới commit này |
| OpenIddict target frameworks | Có `net10.0` trong `NetCoreTargetFrameworks` | `SOURCE_REVIEWED`; không thay proof package/EF provider/runtime tương thích |
| Serenity documentation repository | `serenity-is/docs`, commit quan sát `500489b65cf975cf6e8409f02a4440cb461f80a9` | Mốc tham chiếu tài liệu; không có kết luận rằng docs đồng bộ release `10.12.0` |
| Host, SDK, provider và lock files của ứng dụng | Pin trong repository | Xem bảng triển khai SAPI-00A và closeout bên dưới |

Nguồn: [Serenity tag ref](https://api.github.com/repos/serenity-is/Serenity/git/ref/tags/10.12.0), [annotated tag object](https://api.github.com/repos/serenity-is/Serenity/git/tags/d55c1fd39be6fa4a35ff57fc5d7eec6989d44f4e), [version metadata][s-versions], [TFM mặc định][s-props], [Core][s-core], [Services][s-services], [Web][s-web], [Serene project][s-serene-project], [OpenIddict release][o-release], [OpenIddict tag ref][o-tag], [OpenIddict build properties][o-props], [docs commit][s-docs].

SAPI-00A lấy seed từ source commit đã pin và dùng package framework chính thức. Phiên bản template được đối chiếu riêng ở bảng bên dưới.

## Baseline thực thi SAPI-00A

**Snapshot lịch sử:** bảng này giữ kết quả và phạm vi của SAPI-00A. OpenIddict `7.10.1` đã được tích hợp từ [SAPI-00B](../evidence/SAPI-00B/closeout.md) và là pin của baseline hiện tại; candidate `8.0.0-preview.8.3250` trong [SAPI-04B](../evidence/SAPI-04B/closeout.md) chỉ dùng cho diễn tập nâng cấp/rollback.

| Hạng mục | Phiên bản và provenance |
| --- | --- |
| SDK và runtime local | .NET SDK `10.0.404`, MSBuild `18.9.15`, .NET và ASP.NET Core runtime `10.0.15` trên Windows x64 |
| Source seed | Các tệp Serene tại tag Serenity `10.12.0`, commit `96f7432b8a8616bc545c010dcc47346d38a6c21b`. Xem [danh mục và giấy phép](../../src/SerenityApi.Web/Upstream/README.md). |
| Package Serene.Templates | NuGet công bố `10.11.0`, metadata repository commit `6ef2c4d62bffd37c864d5a210b14e1782ac59ee2`. Host dùng source seed pin ở dòng trên. |
| Package Serenity | Core, Services, Web, Extensions và tool `sergen` ở `10.12.0`. Nuspec ghi commit `e768fb1a49dd2e1bb1b07b731a35b980f050888b`. Tag đi trước một commit chỉ đổi changelog, metadata phiên bản và tool manifest của common-features. |
| SQL và test | Microsoft.Data.SqlClient `7.1.2`, FluentMigrator.Runner.SqlServer `8.0.1`, Microsoft.AspNetCore.Mvc.Testing `10.0.15`, xUnit v3 `4.0.3` với Microsoft.Testing.Platform theo graph đã lock |
| OpenIddict candidate | `7.10.1` có trên NuGet. Nuspec của AspNetCore và EntityFrameworkCore ghi commit `101aeb482264eed64c1b4b34bf8be11a50ff826b`. EF integration `net10.0` phụ thuộc EF Relational `10.0.15`. Candidate dành cho 00B, chưa có trong graph host 00A. |

Metadata có thể đối chiếu bằng NuGet v3 flat container (`<id>/index.json` và `<id>/<version>/<id>.nuspec`) và so sánh hai commit GitHub. [NuGet API](https://learn.microsoft.com/en-us/nuget/api/package-base-address-resource) · [So sánh commit package và tag](https://github.com/serenity-is/Serenity/compare/e768fb1a49dd2e1bb1b07b731a35b980f050888b...96f7432b8a8616bc545c010dcc47346d38a6c21b) · [Microsoft .NET 10 releases](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json).

Direct dependencies nằm trong [Directory.Packages.props](../../Directory.Packages.props). Hai lock file ghi graph và content hash cho [host](../../src/SerenityApi.Web/packages.lock.json) và [test](../../tests/SerenityApi.IntegrationTests/packages.lock.json). [Tool manifest](../../.config/dotnet-tools.json) khóa `sergen` `10.12.0` và `dotnet-ef` `10.0.15`. Thao tác restore/build và bằng chứng baseline theo commit nằm ở [closeout SAPI-00A](../evidence/SAPI-00A/closeout.md).

## 3. Kết luận từ source đã đọc

| ID | Kết luận `SOURCE_REVIEWED` | Giới hạn cần giữ khi thiết kế |
|---|---|---|
| `SRC-001` | Các project server chính là `Serenity.Net.Core`, `Serenity.Net.Services`, `Serenity.Net.Web`; Services chứa các vùng Data/Entity source. [Core][s-core], [Services][s-services], [Web][s-web] | Namespace không chứng minh một NuGet package cùng tên còn tồn tại; không mặc định thêm package Data/Entity riêng |
| `SRC-002` | [Serene project][s-serene-project] có cấu hình dùng packages hoặc project references | Ứng dụng chọn package upstream; việc source build trong monorepo có project references không buộc app vendor framework |
| `SRC-003` | [ServiceEndpoint][s-endpoint] là ASP.NET Core `ControllerBase`, có lifecycle connection/unit of work và async filter | Client HTTP độc lập là hướng khả thi; toàn bộ contract/SDK vẫn cần proof runtime |
| `SRC-004` | [ServiceAuthorizeAttribute][s-authorize] là `IResourceFilter`, trả `400` cùng `NotLoggedIn`/`AccessDenied` khi từ chối | Không tự chọn bearer scheme; status `401`/`403` của app cần policy/adapter và test |
| `SRC-005` | [DefaultUserClaimCreator][s-claims] thêm `NameIdentifier`; [AuthorizationExtensions][s-auth-extensions] đọc identifier và có helper tra user qua `Identity.Name` | Principal bearer phải nối subject ổn định với ID và username canonical hiện hành; mapping mặc định chưa được chứng minh |
| `SRC-006` | [BasePermissionService][s-permissions] truy xuất permissions/roles của user; [ServiceAuthorize][s-authorize] kiểm tra permission key của type/thao tác | Không suy ra quyền owner/tenant/record; ứng dụng phải áp dụng rule trên từng đường dữ liệu liên quan |
| `SRC-007` | [ListRequestHandlerAsync][s-list-async] có các hooks async như `PrepareQueryAsync`, `ApplyFiltersAsync`, `OnBeforeExecuteQueryAsync` | Override synchronous từ code cũ không tự chứng minh chạy ở lifecycle async |
| `SRC-008` | [AddServiceHandlers][s-handler-di] đăng ký `IRequestContext` singleton; [DefaultRequestContext][s-context] ghi rõ cách truy cập dependencies theo request | Không capture scoped EF context/session service hoặc request principal vào singleton |
| `SRC-009` | [DynamicScriptMiddleware][s-dynamic] xử lý `/DynamicData/` dưới dạng JSON | Có đường JSON không đồng nghĩa một public API profile đã được định nghĩa |
| `SRC-010` | [UserDataScript][s-user-data] có permission public, trả dữ liệu mặc định khi không có user và `CacheDuration = -1` | Anonymous được phép; setting cache này không tự chứng minh HTTP `Cache-Control: no-store`; không nhận là `/me` |
| `SRC-011` | [RowJsonConverter][s-row-json] xử lý `IRow`, fields và extension data theo logic riêng | OpenAPI reflection mặc định và client type sinh sẵn cần được đối chiếu với JSON thực tế |
| `SRC-012` | [Startup][s-startup] dùng cookie defaults; [AccountPage][s-account] có login UI/password validation/cookie sign-in | Source template không tự cung cấp tích hợp OpenIddict của ứng dụng; host đã tích hợp từ SAPI-00B và giữ Auth UI khi admin tắt |
| `SRC-013` | [OpenIddict EF Core integration][o-ef] hỗ trợ `DbContext` hoặc `IdentityDbContext` và official stores cho applications, authorizations, scopes, tokens | Không bắt buộc migration Serene users sang ASP.NET Core Identity; app vẫn phải cung cấp authentication bridge |
| `SRC-014` | [OpenIddict validation guide][o-validation] có `UseLocalServer()` nhập cấu hình và signing/encryption keys của server cùng host | Không tự chọn policy endpoint hoặc chứng minh revoke/session latency |
| `SRC-015` | [OpenIddict token formats][o-formats] mô tả JWT và encryption mặc định cho access tokens; có tùy chọn tắt encryption để tương tác resource server phù hợp | Frontend độc lập không cần giải mã token; JWS-only là quyết định interoperability riêng |
| `SRC-016` | [README][s-readme] và [LICENSE][s-license] xác định Serenity/Serene thuộc MIT, StartSharp là premium | Không suy ra quyền dùng commercial modules từ tài liệu public hoặc việc thấy interface |

Tài liệu OpenIddict trên website là tài liệu sống, đã đọc ngày baseline và lúc đọc vẫn có ví dụ version `7.10.0`. Version candidate `7.10.1` được lấy từ release/tag source, không lấy từ version trong snippet hướng dẫn. Khi implementation thay version, phải đọc lại API/defaults có liên quan và cập nhật bằng chứng.

## 4. Trạng thái bằng chứng của baseline ứng dụng

Bảng này cập nhật các giả thuyết ban đầu theo phạm vi đã thực thi. `LOCAL_VERIFIED` và `CI_VERIFIED` áp dụng cho source, môi trường và loại proof được ghi trong hồ sơ liên kết; kết quả tại mốc closeout không xác nhận mọi HEAD sau đó.

| Tiêu chí | Bằng chứng hiện có | Phạm vi và giới hạn |
|---|---|---|
| Host .NET 10 restore/build/run với Serenity và OpenIddict đã pin | [SAPI-00](../evidence/SAPI-00/closeout.md), [SAPI-04](../evidence/SAPI-04/closeout.md) | Build/SQL suite CI và process rehearsal local trên các source đã ghi |
| Seed Serene từ baseline mà không sửa framework | [SAPI-00A](../evidence/SAPI-00A/closeout.md), [inventory SAPI-04B](../evidence/SAPI-04B/inventory.md) | Provenance nguồn, package và binary trong phạm vi baseline |
| Authorization Code + PKCE dùng user store Serene hiện hành | [SAPI-00B](../evidence/SAPI-00B/closeout.md), [SAPI-01](../evidence/SAPI-01/closeout.md) | Flow/principal/lifecycle đã có proof; không mở thêm SSO hay directory |
| Login hoạt động khi admin tắt | [SAPI-00B](../evidence/SAPI-00B/closeout.md) | Auth UI được bật, route admin vẫn đóng |
| Business API không chấp nhận cookie thay bearer | [SAPI-02A](../evidence/SAPI-02A/closeout.md) | Scheme, HTTP status, cookie/CSRF và CORS trên surface đã inventory |
| Permission/record boundary | [SAPI-02C](../evidence/SAPI-02C/closeout.md), [SAPI-03A](../evidence/SAPI-03A/closeout.md) | Warehouse List/Retrieve/Lookup và CRUD; chưa có mô hình tenant sản phẩm |
| Session/revoke/refresh theo policy ứng dụng | [SAPI-01](../evidence/SAPI-01/closeout.md), [SAPI-04](../evidence/SAPI-04/closeout.md) | SQL race/replay/recovery đã có proof; native SQL/Kestrel `503` và mất ACK refresh còn theo backlog |
| Claims hợp với helpers/user services Serenity | [SAPI-01](../evidence/SAPI-01/closeout.md), [hồi quy bổ sung PR #17](../evidence/auth-defensive-regressions/closeout.md) | ID ổn định, canonical username và account/permission changes; mutant username riêng vẫn `NOT_VERIFIED` |
| OpenAPI đúng Row JSON và DTO công khai | [SAPI-02](../evidence/SAPI-02/closeout.md), [SAPI-03](../evidence/SAPI-03/closeout.md) | OpenAPI 3.1 / contract 1.2.0, 10 operations của baseline |
| SDK/client không cần corelib hoặc admin scripts | [SAPI-03B](../evidence/SAPI-03B/closeout.md) | TypeScript/web và .NET/Windows CLI proof; không suy ra mọi client hoặc cấu hình managed |
| DI và state theo request/caller | [SAPI-02B](../evidence/SAPI-02B/closeout.md) | Đã kiểm isolation A/B/A qua HTTP; extension mới tiếp tục phải kiểm lifetime và tránh capture state trong singleton |
| `0` patch Serenity core đạt baseline | [Closeout SAPI-00–04](../evidence/SAPI-00-04/closeout.md), [inventory](../evidence/SAPI-04B/inventory.md) | Đạt trong Development/synthetic một host; surface/phiên bản mới cần proof tương ứng |

[Acceptance matrix](../verification/acceptance-matrix.md) giữ trạng thái chi tiết. PR #17 bổ sung regression HTTP và đối chứng âm ở lớp test; hai mutant username (`ACC-MUTATION-004`) và header skip CSRF (`ACC-MUTATION-005`) vẫn `NOT_VERIFIED`, theo [issue #18](https://github.com/chung6a8m/serenity-api/issues/18). Production topology, ingress, retention và recovery tại đích tiếp tục theo [backlog bàn giao](../operations/sapi-04b-handoff.md#backlog-kỹ-thuật).

## 5. Phạm vi nguồn public và thương mại

Serenity source và Serene application template trong monorepo là cơ sở được chọn. Common-features có metadata MIT ở [Package.Build.props][s-cf-build]. Các khái niệm account sessions, token revoker hoặc integration interface xuất hiện trong public source chỉ chứng minh interface đó tồn tại tại mốc source; không chứng minh mọi concrete store hoặc feature của sản phẩm thương mại đều nằm trong baseline miễn phí.

Nếu cần tái sử dụng thêm thành phần, phải ghi exact file/package, license, concrete implementation và lifecycle đã kiểm chứng. Chưa có quyết định mua/dùng StartSharp/Pro, chưa có phụ thuộc thương mại được ngầm phê duyệt. Những abstraction thiếu implementation phù hợp sẽ được ứng dụng sở hữu nếu và khi scope triển khai yêu cầu.

## 6. Quy tắc cập nhật baseline

1. Ghi exact tag, resolved commit, package versions và ngày quan sát; không dùng `latest` làm pin.
2. Đọc release notes và source diff liên quan đến authentication, handlers, serialization, DI và migrations.
3. Phân biệt thay framework package với cập nhật Serene application seed; mỗi phần có diff/provenance riêng.
4. Chạy lại các acceptance cases bị ảnh hưởng, lưu bằng chứng theo [evidence-policy](../verification/evidence-policy.md).
5. Cập nhật ADR nếu thay quyết định kiến trúc; cập nhật [owner-decisions](../decisions/owner-decisions.md) nếu còn dữ liệu triển khai phải chốt.

Không tự nâng baseline chỉ vì upstream có release mới. Ngược lại, baseline không phải cam kết giữ version vô thời hạn; [deployment-and-upgrades](../operations/deployment-and-upgrades.md) quy định cách đánh giá và triển khai nâng cấp.

## 7. Danh mục nguồn chính

Các source link Serenity dưới đây đều pin vào commit `96f7432b8a8616bc545c010dcc47346d38a6c21b`. Tài liệu web không pin release được ghi rõ là nguồn tham khảo sống.

- [Serenity source tại commit pin](https://github.com/serenity-is/Serenity/tree/96f7432b8a8616bc545c010dcc47346d38a6c21b).
- [Package version metadata][s-versions], [default target framework][s-props], [Serene project][s-serene-project].
- [Core project][s-core], [Services project][s-services], [Web project][s-web].
- [ServiceEndpoint][s-endpoint], [ServiceAuthorizeAttribute][s-authorize], [ListRequestHandlerAsync][s-list-async].
- [DefaultUserClaimCreator][s-claims], [AuthorizationExtensions][s-auth-extensions], [BasePermissionService][s-permissions].
- [Service registration][s-handler-di], [DefaultRequestContext][s-context].
- [RowJsonConverter][s-row-json], [DynamicScriptMiddleware][s-dynamic], [UserDataScript][s-user-data].
- [Serene Startup][s-startup], [AccountPage][s-account].
- [Serenity README][s-readme], [LICENSE][s-license], [common-features package metadata][s-cf-build].
- [Serenity docs commit quan sát][s-docs].
- [OpenIddict 7.10.1 release][o-release], [tag ref][o-tag], [build properties tại commit pin][o-props].
- [OpenIddict server setup][o-server], [EF Core integration][o-ef], [local validation][o-validation], [token formats][o-formats].

[s-versions]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/build/Package.Version.props
[s-props]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/Directory.Build.props
[s-core]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/core/Serenity.Net.Core.csproj
[s-services]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/Serenity.Net.Services.csproj
[s-web]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Serenity.Net.Web.csproj
[s-serene-project]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Serene.Web.csproj
[s-endpoint]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Mvc/ServiceEndpoints/ServiceEndpoint.cs
[s-authorize]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Mvc/Authorization/ServiceAuthorizeAttribute.cs
[s-claims]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/core/Authorization/DefaultUserClaimCreator.cs
[s-auth-extensions]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/core/Authorization/AuthorizationExtensions.cs
[s-permissions]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/common-features/src/extensions/Modules/Authorization/BasePermissionServiceT.cs
[s-list-async]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/RequestHandlers/List/ListRequestHandlerAsync.cs
[s-handler-di]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/RequestHandlers/Helpers/ServiceCollectionExtensions.cs
[s-context]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/RequestHandlers/Repository/DefaultRequestContext.cs
[s-dynamic]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/DynamicScript/DynamicScript/DynamicScriptMiddleware.cs
[s-user-data]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Modules/Administration/User/UserDataScript.cs
[s-row-json]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/Entity/Row/RowJsonConverter.cs
[s-startup]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Initialization/Startup.cs
[s-account]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Modules/Membership/Account/AccountPage.cs
[s-readme]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/README.md
[s-license]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/LICENSE.md
[s-cf-build]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/common-features/build/Package.Build.props
[s-docs]: https://github.com/serenity-is/docs/commit/500489b65cf975cf6e8409f02a4440cb461f80a9
[o-release]: https://github.com/openiddict/openiddict-core/releases/tag/7.10.1
[o-tag]: https://api.github.com/repos/openiddict/openiddict-core/git/ref/tags/7.10.1
[o-props]: https://github.com/openiddict/openiddict-core/blob/101aeb482264eed64c1b4b34bf8be11a50ff826b/Directory.Build.props
[o-server]: https://documentation.openiddict.com/guides/getting-started/creating-your-own-server-instance.html
[o-ef]: https://documentation.openiddict.com/integrations/entity-framework-core.html
[o-validation]: https://documentation.openiddict.com/guides/getting-started/implementing-token-validation-in-your-apis.html
[o-formats]: https://documentation.openiddict.com/configuration/token-formats.html

# ADR-001: Tái sử dụng Serenity và Serene qua package, template và điểm mở rộng

| Thuộc tính | Giá trị |
|---|---|
| Ngày | 2026-12-04, Asia/Bangkok |
| Trạng thái quyết định | `ACCEPTED` cho baseline kiến trúc |
| Trạng thái triển khai | Baseline SAPI-00–04 `CLOSED` trong phạm vi Development/synthetic một host, gồm Warehouse CRUD; production chưa nghiệm thu |
| Bằng chứng chạy thực tế | [Closeout baseline](../evidence/SAPI-00-04/closeout.md) và [inventory SAPI-04B](../evidence/SAPI-04B/inventory.md): 0 patch core; phân biệt CI và local evidence theo source |
| Liên quan | [Overview](../architecture/overview.md), [upstream baseline](../references/upstream-baseline.md) |

## Bối cảnh

Mục tiêu là xây backend dùng được từ client độc lập trong khi giữ lợi ích của Serenity: Row metadata, handlers, validation, behaviors, DAL và hệ thống quyền. Serene cung cấp code ứng dụng mẫu cho users, roles và permissions; đây là một điểm xuất phát thực tế hơn việc thiết kế lại toàn bộ identity subsystem.

Serenity không chỉ là UI. Tại commit baseline, `ServiceEndpoint` kế thừa ASP.NET Core `ControllerBase`, làm việc với connection/unit of work và các request handlers; các thư viện server được tách thành Core, Services và Web. Serene cũng có đường dùng NuGet packages khi không dùng project references.[^server]

Tuy nhiên, template không phải sản phẩm API hoàn chỉnh cho yêu cầu này. Scheme isolation, token lifecycle, public DTO, OpenAPI, contract compatibility và một số controls theo record vẫn là trách nhiệm của ứng dụng.

## Quyết định

### 1. Dùng framework upstream nguyên bản

Host dùng .NET 10 và package Serenity từ source baseline tag `10.12.0`, commit `96f7432b8a8616bc545c010dcc47346d38a6c21b`. Pin NuGet cụ thể được xác minh trong `SAPI-00A`; không dùng floating versions hoặc nhầm version của template với version của framework.

Mục tiêu là **không patch Serenity core**. [Baseline SAPI-00–04](../evidence/SAPI-00-04/closeout.md) đã chứng minh mục tiêu này trong phạm vi Development/synthetic. Các increment tiếp theo tiếp tục ưu tiên registration, policy, subclass, handler, behavior hoặc adapter thuộc ứng dụng trước khi đề xuất thay source upstream.

Các tên package server được đối chiếu từ source v10: `Serenity.Net.Core`, `Serenity.Net.Services`, `Serenity.Net.Web`. Không lập kế hoạch dựa trên các package `Data`/`Entity` riêng chỉ vì namespace cũ. Danh sách direct/transitive references cuối cùng được lưu cùng bằng chứng restore.[^server]

### 2. Dùng Serene làm nền ứng dụng, giữ provenance

Các module user/role/permission của Serene là application-owned seed. Giữ nguồn gốc, version và danh sách file thay đổi để so sánh khi nâng cấp. Thay đăng ký auth, bổ sung endpoint hoặc điều chỉnh module Serene trong repository này không yêu cầu một fork Serenity core.

Tag source `10.12.0` chứa thư mục `serene/`, nhưng metadata tại tag ghi `SereneTemplateVersion=10.11.0.0`. Vì vậy không giả định có package `Serene.Templates` phiên bản `10.12.0`; cách seed và provenance đã được đối chiếu trong [SAPI-00A](../evidence/SAPI-00A/closeout.md).[^versions]

### 3. Một host, module gọn

Giữ business API, OpenIddict server/validation, Auth UI tối thiểu và admin tùy chọn trong một host. Admin có thể tắt; Auth UI cần thiết cho Authorization Code không được tắt theo. Không tách microservices hoặc thêm framework trung gian chỉ để tạo ranh giới kiến trúc.

### 4. Tái sử dụng đúng lớp

| Nhu cầu | Hướng xử lý được chọn |
|---|---|
| CRUD có mô hình Row rõ ràng | `ServiceEndpoint` + async handler/Row native |
| Business rule | Handler/behavior hoặc service hẹp thuộc module ứng dụng |
| Quyền thao tác trên loại dữ liệu | Permission service và permission metadata của Serenity |
| Quyền trên record/tenant/owner | Policy và query/handler enforcement thuộc ứng dụng |
| Authentication và token | OpenIddict + adapter với users hiện hành, theo [ADR-002](ADR-002-authentication.md) |
| Public contract cần ổn định | DTO ứng dụng và contract tests, theo [ADR-003](ADR-003-independent-api-contract.md) |
| API lỗi/status khác mặc định upstream | Adapter/filter thuộc ứng dụng, giữ package upstream nguyên bản |

### 5. Tôn trọng lifecycle và lifetime thật của v10

Khi chọn async handler, dùng hook async thực sự được gọi ở phiên bản pin. `ListRequestHandlerAsync` có các bước async riêng, nên một override synchronous quen thuộc từ phiên bản khác không phải bằng chứng hook đã chạy.[^async]

`IRequestContext` mặc định là singleton. Extension phải tránh capture scoped `DbContext`, session service hoặc principal; resolver theo request và DI lifetime phải có kiểm chứng. Không sửa một dependency sang scoped rồi giữ nguyên singleton consumer như thể lifetime tự thích nghi.[^di]

## Lý do

Phương án này giảm phần code framework phải bảo trì mà vẫn cho ứng dụng sở hữu rõ contract và policy. Có thể tiếp nhận package update, đối chiếu Serene seed, và cô lập thay đổi vào một số điểm mở rộng thay vì kéo source framework vào một nhánh dài hạn.

Nó cũng cho phép kiểm chứng sớm khả năng sử dụng API độc lập bằng một CRUD nhỏ. Nếu một behavior native không phù hợp, quyết định được điều chỉnh dựa trên bằng chứng cụ thể thay vì thay toàn bộ stack trước khi thử.

## Phương án đã xem xét

| Phương án | Đánh giá |
|---|---|
| Fork Serenity rồi sửa authentication/serialization trong core | Tăng chi phí merge và làm mờ ranh giới upstream; chỉ xem xét lại khi extension path đã được chứng minh không đáp ứng |
| Xây API hoàn toàn mới bằng EF Core rồi giữ Serenity chỉ cho admin | Mất phần tái sử dụng handlers/DAL, thêm hai mô hình nghiệp vụ; chưa có yêu cầu đủ mạnh |
| Bắt mọi endpoint đi qua DTO/generic repository mới | Tăng mapping và abstraction ngay từ đầu; chỉ áp DTO ở contract có nhu cầu |
| Dựa vào StartSharp/Pro như dependency ngầm | Không có bằng chứng quyền sử dụng và availability tương ứng trong scope hiện tại |
| Tách auth/API/admin thành nhiều service ngay | Tăng vận hành, key distribution và data coordination; baseline một host đủ cho yêu cầu đã chấp nhận |

## License và phạm vi nguồn

Upstream README và license xác định Serenity cùng Serene application template thuộc MIT; StartSharp và các module bổ sung là sản phẩm premium. Khi đưa file template vào ứng dụng phải giữ attribution/license notice phù hợp. ADR này không cấp license cho thành phần thương mại và không coi public interface là concrete implementation của một feature Pro.[^license]

Source có thể được đọc để hiểu điểm mở rộng. Repo ứng dụng không cần vendor cả monorepo hoặc sao chép lượng lớn code upstream để làm bằng chứng. [Upstream baseline](../references/upstream-baseline.md) lưu các permalink và kết luận có giới hạn.

## Hệ quả

- Team vẫn phải hiểu lifecycle Serenity và kiểm tra version pin trước khi mở rộng.
- Module ứng dụng chịu trách nhiệm authorization theo record, API contract và các policy auth bổ sung.
- Nâng cấp package và cập nhật template seed là hai hoạt động có bằng chứng riêng.
- Bất kỳ yêu cầu thêm core patch phải nêu extension path đã thử, reproduction nhỏ, tác động nâng cấp và ADR đề xuất thay đổi.

## Điều kiện xác nhận hoặc xem xét lại

Quyết định kiến trúc đã được chấp nhận; mức độ khả thi runtime chỉ được xác nhận khi proof trong [acceptance matrix](../verification/acceptance-matrix.md) đạt. Cần ít nhất host restore/build, CRUD bằng native handler, bearer principal sử dụng permission service hiện hành, async hook có chạy và DI không giữ state giữa request.

Nếu phải sửa upstream để đạt yêu cầu đã chốt, ghi failure cùng nguyên nhân; không âm thầm sửa package hoặc hạ tiêu chí `0` patch core. [Roadmap](../roadmap/increments.md) quy định thứ tự proof trước triển khai rộng.

[^server]: [Core project](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/core/Serenity.Net.Core.csproj), [Services project](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/Serenity.Net.Services.csproj), [Web project](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Serenity.Net.Web.csproj), [ServiceEndpoint](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/web/Mvc/ServiceEndpoints/ServiceEndpoint.cs), [Serene project](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web/Serene.Web.csproj).
[^versions]: [Package.Version.props](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/build/Package.Version.props).
[^async]: [ListRequestHandlerAsync](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/RequestHandlers/List/ListRequestHandlerAsync.cs).
[^di]: [ServiceCollectionExtensions](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/RequestHandlers/Helpers/ServiceCollectionExtensions.cs), [DefaultRequestContext](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/src/services/RequestHandlers/Repository/DefaultRequestContext.cs).
[^license]: [Upstream README](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/README.md), [LICENSE.md](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/LICENSE.md).

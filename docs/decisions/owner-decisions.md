# Quyết định nền của chủ dự án

Ngày ghi nhận: **04/12/2026** (Asia/Bangkok). Repo chính: [chung6a8m/serenity-api](https://github.com/chung6a8m/serenity-api). Bối cảnh: `serenity-v10-api`.

## Nguồn và mức chấp thuận

Chủ dự án yêu cầu tận dụng tối đa Serenity, chấp nhận patch nhỏ nhất có thể, thêm JWT access token ngắn hạn/refresh token và hỗ trợ client độc lập. Sau phân tích kiến trúc, chủ dự án trả lời: **“Tôi đồng ý với đề xuất trên. Bạn tạo các tài liệu cần thiết, roadmap … Commit”** vào repository này.

Sự chấp thuận áp dụng cho hướng kiến trúc và việc tạo/commit bộ tài liệu nền. Đây không phải xác nhận runtime đã PASS, không phải quyết định triển khai production và không phải chỉ thị tự triển khai mọi increment trong cùng lượt.

## Các quyết định được chấp thuận

| ID | Quyết định | Tài liệu chi tiết |
| --- | --- | --- |
| OWN-SAPI-01 | Tái sử dụng Serenity framework và Serene application source; mục tiêu 0 patch upstream | [ADR-001](ADR-001-serenity-reuse.md) |
| OWN-SAPI-02 | Một ASP.NET Core host .NET 10, module rõ trách nhiệm; admin UI là tùy chọn, có login surface cho code flow | [Kiến trúc](../architecture/overview.md) |
| OWN-SAPI-03 | OpenIddict Authorization Code + PKCE; JWT access token ngắn hạn và refresh token | [ADR-002](ADR-002-authentication.md) |
| OWN-SAPI-04 | Giữ user/role/permission của Serene; official OpenIddict EF Core store và AuthDbContext riêng | [ADR-002](ADR-002-authentication.md) |
| OWN-SAPI-05 | Business API bearer-only, đánh giá quyền nghiệp vụ phía server, quản lý đầy đủ vòng đời phiên | [Xác thực](../security/authentication-lifecycle.md) |
| OWN-SAPI-06 | Giữ native Serenity CRUD cho nơi phù hợp; DTO riêng cho commands, me/session và contract cần ổn định | [ADR-003](ADR-003-independent-api-contract.md) |
| OWN-SAPI-07 | Client độc lập về UI/runtime/build/phát hành; OpenAPI và SDK cần được kiểm chứng | [Client integration](../contracts/client-integration.md) |
| OWN-SAPI-08 | Warehouse là vertical slice đầu tiên; chứng minh API với web và client .NET nhỏ | [Roadmap](../roadmap/increments.md) |
| OWN-SAPI-09 | Hoàn thiện password hashing, account-state enforcement, revocation, CSRF và phân quyền dữ liệu trong mã ứng dụng | [Xác thực](../security/authentication-lifecycle.md) |
| OWN-SAPI-10 | Pin phiên bản, có bằng chứng về recovery/upgrade và giới hạn xác nhận trước closeout | [Evidence policy](../verification/evidence-policy.md) |

## Lựa chọn triển khai ban đầu

Bảng dưới giữ lựa chọn và phân công proof tại thời điểm quyết định ngày 04/12/2026, khi chưa có bằng chứng runtime. Đây là **project baseline**, không phải defaults của upstream. Trạng thái hiện tại: [SAPI-00–04 đã CLOSED](../evidence/SAPI-00-04/closeout.md) trong phạm vi Development/synthetic một host; các kết quả local và CI gắn với source/môi trường trong từng hồ sơ. Các quyết định và mốc quan sát ban đầu không thay đổi.

| Nội dung | Baseline | Chủ thể chứng minh |
| --- | --- | --- |
| Serenity nguồn | Tag 10.12.0 / commit 96f7432b8a8616bc545c010dcc47346d38a6c21b | SAPI-00A |
| Serene scaffold | Source trong commit trên; metadata template/package được xác minh riêng | SAPI-00A |
| OpenIddict candidate | 7.10.1 / commit 101aeb482264eed64c1b4b34bf8be11a50ff826b | SAPI-00A |
| SDK | .NET 10; exact SDK, package graph và tool manifest được khóa sau restore/build ở SAPI-00A | SAPI-00A |
| Dữ liệu phát triển | SQL Server, synthetic fixtures; exact server image/version/digest ghi vào evidence | SAPI-00A |
| Access / idle / absolute | 5 phút / 7 ngày / 30 ngày, với absolute tính từ lần đăng nhập tương tác | SAPI-01B |
| Refresh reuse | Baseline strict: RefreshTokenReuseLeeway = null; phối hợp single-flight; mất response không xác định thì đăng nhập lại | SAPI-01B |
| Trạng thái bị thu hồi | Kiểm tra token/grant entries và account/session state; outage của security authority không được tự cho phép | SAPI-01B: family/replay; SAPI-01C: thay đổi tài khoản và session API |
| API list limits | Default 50, maximum 200; explicit internal export paths được xét riêng | SAPI-02C |
| Client đầu tiên | Web client tối thiểu và .NET client tối thiểu, chưa áp đặt UI framework sản phẩm | SAPI-00C / SAPI-03B |
| Production | Chưa chọn nhà cung cấp/topology/phiên bản DB production; không phải blocker cho synthetic local/CI proof | SAPI-04A / yêu cầu triển khai thực tế |

Giá trị refresh strict là lựa chọn giảm phạm vi triển khai ban đầu: đổi lại một response refresh bị mất có thể buộc người dùng đăng nhập lại. Nếu cần retry có grace window, thay đổi có chủ đích bằng ADR và test tương ứng; không tự tăng leeway để làm test xanh.

## Những kết luận chưa được phép suy ra

- Mục tiêu 0 patch core đã được chứng minh trong [baseline SAPI-00–04](../evidence/SAPI-00-04/closeout.md); kết quả này không tự chứng minh mọi surface, phiên bản hoặc topology mở rộng sau đó.
- Metadata source và release hiện hữu không chứng minh packages đã restore hoặc deployment đã chạy.
- Cookie session hooks của Serenity không tự bảo đảm thu hồi JWT.
- API độc lập không đồng nghĩa bỏ mọi trang đăng nhập của authorization server.
- Không có quyết định mua/đưa các package Pro vào dependency mặc định.
- Không có quyết định tự chuyển user database sang ASP.NET Identity hoặc đổi DAL nghiệp vụ sang EF Core.
- Không có mô hình tenant/organization sản phẩm được chốt trong bộ baseline này; record-scope checks phải được thiết kế khi nghiệp vụ yêu cầu.

## Yêu cầu mở rộng ngày 05/12/2026

Chủ dự án yêu cầu lập roadmap trong phạm vi **Web API và Client SDK** cho ba việc: đăng ký web/native client cho managed host; bổ sung quyền thao tác cần thiết vào `/me`; quản trị tài khoản/vai trò/quyền đầy đủ như Serenity. [Roadmap SAPI-05–07](../roadmap/managed-clients-and-administration.md) đối chiếu public Serene 10.12.0 và chia thành tám increment, tất cả NOT_STARTED.

Phạm vi yêu cầu này đã rõ; các lựa chọn manifest/reconciliation, Operations, API commands, grant policy và protected root là thiết kế được đề xuất trong roadmap. Không ghi chúng thành những quyết định lịch sử đã được chủ dự án phê duyệt ở bảng OWN-SAPI-01..10; không coi việc tạo plan là bằng chứng chức năng hoặc chỉ thị triển khai toàn bộ runtime trong cùng lượt.

## Cách thay đổi quyết định

Cập nhật ADR và bảng này khi cần thay đổi ranh giới kiến trúc, protocol hoặc semantics đã chốt. Các lựa chọn kỹ thuật trong phạm vi increment (tên file phụ trợ, framework test tương thích, cấu hình host thông thường) do người triển khai xử lý và ghi lại; không biến thành một vòng xin phép cho từng bước. Nếu có giới hạn upstream thực sự, hoàn tất reproduction và phương án cụ thể trước khi trình bày trade-off.

## Yêu cầu mở rộng ngày 06/12/2026 — Reusable Lookup Infrastructure

Chủ dự án đồng ý đề xuất triển khai một increment **Reusable Lookup Infrastructure** cho Web API và Client SDK, bảo toàn Warehouse Lookup đã có, mục tiêu 0 patch Serenity core. [ADR-004](ADR-004-reusable-lookup-api.md) ghi quyết định thiết kế; [SAPI-08 roadmap](../roadmap/reusable-lookups.md) và [implementation plan](../superpowers/plans/2026-12-06-sapi-08-reusable-lookups.md) cụ thể hóa điều kiện triển khai.

Đồng ý **hướng và commit tài liệu để giao Codex**, không phải chấp thuận bật lại `/DynamicData`/`/DynJS.axd`, phát hành một generic lookup router, tự động merge code hoặc xác nhận production/runtime. Những lựa chọn implementation (proof Role, typed endpoints, explicit registration, không shared cache) thuộc ADR-004; nếu phạm vi khác phải cập nhật ADR và kiểm chứng.

## Mở rộng ngày 06/12/2026 — Permission Tree Catalog

Chủ dự án đã đồng ý **giữ `NestedPermissionKeys` và Serenity permission services hiện hữu, bổ sung `Permission/Tree` để cung cấp dữ liệu cây cho Web API và independent Client SDK**. [ADR-005](ADR-005-permission-tree-catalog.md) ghi quyết định; [roadmap SAPI-09](../roadmap/permission-tree.md), [contract](../contracts/permission-tree-api.md) và [Codex plan](../superpowers/plans/2026-12-06-sapi-09-permission-tree.md) là hồ sơ bàn giao.

Chấp thuận tạo/commit hồ sơ **không** đồng nghĩa triển khai runtime/UI, mở DynamicData, thay policy Grant/Deny, tự merge PR code hoặc xác nhận tests PASS. Implementation `NOT_STARTED` cho đến khi code PR có evidence.

## Mở rộng ngày 06/12/2026 — Cached Reference Lookup

Chủ dự án đồng ý đề xuất **thêm cache lookup có chọn lọc**, giữ lookup phân trang SAPI-08, DynamicData/DynJS tiếp tục đóng và không patch Serenity core. Quyết định áp dụng cho Web API và Client SDK, không là chấp thuận cache mọi lookup, không là xác nhận runtime đã triển khai. [ADR-006](ADR-006-cached-reference-lookups.md) chốt ranh giới; [SAPI-10 roadmap](../roadmap/cached-reference-lookups.md), [contract](../contracts/cached-reference-lookup-api.md), [acceptance](../verification/cached-reference-lookups-acceptance.md) và [Codex plan](../superpowers/plans/2026-12-06-sapi-10-cached-reference-lookups.md) là hồ sơ bàn giao.

Role ID/Name admin-only là exemplar để kiểm chứng server bounded cache, commit-aware invalidation, fresh authorization và client opt-in session memory; Warehouse owner-scoped/User/permissions không được đưa vào shared cached reference. Lựa chọn kỹ thuật và numeric limits được ghi là quyết định dự án trong ADR; khi source/proof không đáp ứng phải STOP và trình bày trade-off thay vì bỏ gate. Trạng thái khi chấp thuận là **NOT_STARTED**. [Closeout SAPI-10](../evidence/SAPI-10/closeout.md) ghi trạng thái và bằng chứng của code PR.

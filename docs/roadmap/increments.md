# Increment cards

**[Baseline SAPI-00–04 đã CLOSED](../evidence/SAPI-00-04/closeout.md)** ngày 05/12/2026 cho Development/synthetic proof; các milestone [00](../evidence/SAPI-00/closeout.md), [01](../evidence/SAPI-01/closeout.md), [02](../evidence/SAPI-02/closeout.md), [03](../evidence/SAPI-03/closeout.md) và [04](../evidence/SAPI-04/closeout.md) đã đóng. **[SAPI-04A CLOSED](../evidence/SAPI-04A/closeout.md)** sau PR #13/Main CI và **[SAPI-04B CLOSED](../evidence/SAPI-04B/closeout.md)** sau PR #14/Main CI. Local SQL/Windows process proofs vẫn là LOCAL_VERIFIED; không có production acceptance. Các ID chi tiết nằm trong [acceptance matrix](../verification/acceptance-matrix.md).

Mỗi card xác định một đầu ra có thể review độc lập. Phạm vi chung: source/fixtures synthetic, một host, không deployment production. Người triển khai đọc [owner decisions](../decisions/owner-decisions.md) và tài liệu kỹ thuật liên quan; không suy diễn card thành một framework mới.

## SAPI-00A — Baseline có thể tái lập

**Mục tiêu:** một người khác có thể checkout và khởi động cùng host bằng các dependency đã pin.

**Trạng thái:** [CLOSED](../evidence/SAPI-00A/closeout.md); PR #1 đã merge và Main CI PASS.

**Phụ thuộc:** bộ tài liệu nền.

**Phạm vi:**

- Xác minh nguồn Serenity/Serene/OpenIddict theo [upstream baseline](../references/upstream-baseline.md); chọn seed từ `serene/` tại commit đã pin hoặc template package có provenance phù hợp.
- Tạo solution/host .NET 10; xác minh và pin exact SDK, NuGet graph, tool manifest cùng lock files cần thiết.
- Giữ các registration/template hooks cần cho membership và Serenity services; chủ động kiểm kê endpoints/modules mẫu còn được nạp.
- Tạo đường chuẩn bị database SQL Server synthetic có thể chạy trên môi trường dev/CI; không cần chọn topology production.
- Chuẩn bị smoke verification và CI tương ứng với capability thực tế; tài liệu lệnh chạy phải dùng entry points có thật.

**Ngoài phạm vi:** token lifecycle hoàn chỉnh, nghiệp vụ Warehouse CRUD, UI sản phẩm.

**Đầu ra:** host chạy được; dependency/source inventory; hướng dẫn clean checkout; evidence restore/build/startup; danh mục package/module được giữ/bỏ và lý do.

**Hoàn thành khi:** restore/build tái lập, host/DB khởi động theo tài liệu, không cần local package feed bí mật hoặc core patch chưa ghi nhận; phiên bản và giới hạn môi trường có provenance. Xác nhận chỉ là bootstrap, chưa là auth acceptance.

## SAPI-00B — Chứng minh auth và principal xuyên suốt

**Mục tiêu:** identity do OpenIddict cấp đi qua Serenity permission/handler đúng người dùng.

**Trạng thái:** [CLOSED](../evidence/SAPI-00B/closeout.md); PR #2 đã merge và Main CI PASS.

**Phụ thuộc:** 00A.

**Phạm vi:**

- Authorization Code + PKCE trong cùng host, persistent stores tối thiểu, cookie login dùng Serene membership.
- Bearer scheme riêng cho API; claims adapter resolve stable user ID và canonical username.
- POST business đầu tiên phải có ngoại lệ antiforgery ở action bearer-only và đạt [ACC-PRINCIPAL-005](../verification/acceptance-matrix.md#2-baseline-và-các-proof-quyết-định-kiến-trúc). POST login/consent dùng cookie tiếp tục kiểm tra CSRF.
- Warehouse read-only fixture, Row/List handler/ServiceEndpoint theo Serenity.
- Hai tài khoản synthetic với quyền đọc khác nhau; kiểm chứng caller/audit identity và denied request.
- Giữ code proof dưới cấu trúc dự kiến sử dụng tiếp; ghi rõ các phần lifecycle còn thiếu cho 01A–01C.

**Đầu ra:** browser login/token flow và request Warehouse/List thành công/thất bại đúng quyền; evidence HTTP đã che token, truy vấn/trạng thái DB cần thiết.

**Hoàn thành khi:** PKCE thiếu/sai bị từ chối; bearer hợp lệ truy cập đúng user; cookie không tự cấp quyền trên API bearer-only; token không hợp lệ bị từ chối; không cần sửa Serenity core. Quyền chi tiết vẫn được kiểm tra server-side.

## SAPI-00C — Chứng minh contract và client độc lập

**Mục tiêu:** client không dùng Serenity frontend runtime có thể gọi và hiểu API đúng.

**Trạng thái:** [CLOSED](../evidence/SAPI-00C/closeout.md); PR #3 đã merge và Main CI PASS.

**Phụ thuộc:** 00B.

**Phạm vi:**

- Payload snapshot cho Warehouse/List/Retrieve proof và service error; schema OpenAPI thí điểm phản ánh response thật.
- Một web probe dùng HTTP client riêng và một .NET probe tối thiểu; không cần chọn UI framework sản phẩm.
- Kiểm tra PascalCase, strict unknown fields, field omission/null và số/ngày giờ có liên quan tới probe.
- Phân biệt generated Sergen proxy phụ thuộc corelib với SDK trung lập.

**Đầu ra:** client probes có thể tái chạy; contract specimen; báo cáo các chỗ ApiExplorer/schema cần customization ứng dụng.

**Hoàn thành khi:** hai probe đọc được dữ liệu và lỗi đúng contract; chứng minh API không phụ thuộc việc tải các script/page Serenity ở client. OpenAPI spike chưa được gọi là SDK contract hoàn chỉnh trước 02B.

## SAPI-01A — Membership và password policies

**Trạng thái:** [CLOSED](../evidence/SAPI-01A/closeout.md); PR #4 đã merge, Main CI 60/60 PASS.

**Mục tiêu:** mọi đường tạo/kiểm tra/đổi mật khẩu và yêu cầu đăng nhập sử dụng chính sách thống nhất.

**Phụ thuộc:** 00C.

**Phạm vi:**

- Application-owned password hasher có format/version; hỗ trợ dữ liệu legacy khi có và rehash sau xác minh thành công.
- Migration độ dài cột/Row nếu cần; bao phủ admin create/update, change/reset, signup/directory paths được bật.
- Tích hợp password sign-in policies và account setup vào đường login/authorize; chỉ đăng ký DI chưa đủ.
- Account active/deleted checks, throttling/error disclosure, logging không chứa mật khẩu.

**Đầu ra:** một credential contract dùng chung, migration và fixtures synthetic cho hai định dạng, test không downgrade hash.

**Hoàn thành khi:** tài khoản legacy hợp lệ chuyển đổi đúng; password sai không đổi state; mọi write path đã bật sử dụng format mới; account bị khóa và yêu cầu setup không được đi vòng để lấy code/token. Ghi rõ đường nào bị tắt thay vì giả định chúng an toàn.

## SAPI-01B — Token, refresh và thời hạn phiên

**Trạng thái:** [CLOSED](../evidence/SAPI-01B/closeout.md); PR #5 đã merge, Main CI 84/84 PASS.

**Mục tiêu:** refresh có trạng thái bền vững và hành vi xác định khi cạnh tranh hoặc mất response.

**Phụ thuộc:** 01A.

**Phạm vi:**

- Access 5 phút, idle 7 ngày, absolute session 30 ngày; giữ token/authorization stores.
- Rotation strict theo cấu hình project, client/scope binding, refresh single-flight.
- Theo dõi session/chain riêng với consent grant; không tạo một device session giả từ shared consent.
- Kiểm tra hai request refresh đồng thời, replay, expiry boundaries và commit thành công/mất response.
- Durable session/chain guard cho replay thuộc chính 01B: khi thư viện thu hồi lỗi, chain đã xác nhận replay vẫn bị chặn. 01C mở rộng guard này sang các thay đổi bảo mật của tài khoản và endpoints quản lý phiên.

**Đầu ra:** token/session persistence, cấu hình tuổi thọ và kiểm chứng SQL thực; client recovery contract; hồ sơ chính xác hành vi reuse trên OpenIddict đã pin.

**Hoàn thành khi:** không có refresh kéo dài vô hạn, không nhận token sai client/type/scope; một chain không tạo quyền ngoài policy khi chạy đồng thời; replay đã xác nhận chặn chain ngay cả khi bước thu hồi bổ sung lỗi; lost response dẫn đến reauthentication theo contract thay vì retry vô hạn. Thu hồi do thay đổi tài khoản và quản lý thiết bị được mở rộng ở 01C.

## SAPI-01C — Thu hồi và account-state enforcement

**Trạng thái:** [CLOSED](../evidence/SAPI-01C/closeout.md); PR #6 đã merge, Main CI 110/110 PASS.

**Mục tiêu:** request mới sau thao tác thu hồi/khóa tài khoản hoàn tất không tiếp tục dùng quyền cũ.

**Phụ thuộc:** 01B.

**Phạm vi:**

- Token/grant entry validation và app account/session guard; kiểm tra active/deleted/security revision.
- Security revision hoặc trạng thái thu hồi được ghi cùng transaction thay đổi tài khoản. Không giả định Serenity UoW và AuthDbContext tự chia sẻ transaction.
- Bridge `IAccountTokenRevoker`; logout current session, logout all, reset password, disable/delete user; mapping thiết bị/token cụ thể.
- Khi một bước OpenIddict revoke sau commit thất bại, durable guard vẫn chặn; công việc còn lại có retry được theo dõi.
- Kiểm chứng permission mutation/cache invalidation; giữ authorization record-level ở handlers.

**Đầu ra:** endpoints/session service, mutation coverage inventory, deterministic race/failure injection evidence và các trạng thái cuối trong SQL.

**Hoàn thành khi:** revoked user/session không refresh hoặc truy cập mới thành công; account-state store outage không cho phép truy cập; các kết quả lỗi hạ tầng được phân biệt với invalid credential; đổi quyền không dùng stale cache vượt policy đã công bố. Request đã in-flight được ghi semantics riêng.

## SAPI-02A — Biên HTTP, scheme và CSRF

**Trạng thái:** [CLOSED](../evidence/SAPI-02A/closeout.md); Main CI 125/125 PASS, xem [milestone closeout](../evidence/SAPI-02/closeout.md).

**Mục tiêu:** mọi client nhận cùng semantics xác thực, phân quyền và lỗi.

**Phụ thuộc:** 01C.

**Phạm vi:**

- `/api/v1/*` explicit bearer, JSON responses và HTTP 401/403/400/409/429/5xx theo [contract](../contracts/api-contract.md).
- Result/error mapping hoạt động cả ở filter short-circuit; giữ `WWW-Authenticate` phù hợp và không đổi OAuth errors dưới `/connect/*` thành Serenity errors.
- Route-scoped CSRF, browser cookie+bearer, CORS origins, login/consent/admin cookie actions.
- `/api/v1/me` và session routes no-store, không redirect HTML khi API bị từ chối.

**Đầu ra:** một API boundary nhất quán và HTTP integration tests cho cả anonymous/authenticated/forbidden/outage.

**Hoàn thành khi:** không bị cookie fallback cấp quyền, không bỏ CSRF toàn host, protocol endpoints vẫn đúng giao thức và API không trả login HTML thay lỗi máy đọc được.

## SAPI-02B — OpenAPI và SDK đủ tin cậy

**Trạng thái:** [CLOSED](../evidence/SAPI-02B/closeout.md); Main CI 140/140 SQL/TestServer PASS và SDK/tooling PASS, xem [milestone closeout](../evidence/SAPI-02/closeout.md).

**Mục tiêu:** SDK sinh ra phản ánh dữ liệu thực tế và không cần runtime Serenity UI.

**Phụ thuộc:** 02A.

**Phạm vi:**

- Schema/operation customization cho Rows, request/response envelopes, EntityId, sort/criteria, omitted/null, số và ngày giờ; chỉ công bố routes đã tồn tại, dùng serializer fixtures cho các dạng dữ liệu chưa có operation ghi.
- Không mô tả IUnitOfWork/IDbConnection/DI parameter như input client.
- SDK TypeScript HTTP transport riêng và SDK/.NET client; token injection/refresh coordination; error decoding.
- Snapshot/contract checks và quy tắc versioning để phát hiện breaking changes.

**Đầu ra:** OpenAPI artifact từ host thật, SDK reproducible generation, usage examples chạy được.

**Hoàn thành khi:** examples của routes đã có round-trip qua HTTP server; generated clients compile/chạy và payload/converter giữ đúng presence, không tự thêm null/fields thừa; lỗi được giải mã theo đúng contract. Với partial update, 02B chứng minh serializer/binder/assignment tracking; bằng chứng dữ liệu SQL giữ nguyên field bị bỏ qua thuộc 03A, sau khi Warehouse Update tồn tại.

## SAPI-02C — Lookup, limits và endpoint inventory

**Trạng thái:** [CLOSED](../evidence/SAPI-02C/closeout.md); Main CI 170/170 SQL/TestServer PASS và SDK/tooling PASS, xem [milestone closeout](../evidence/SAPI-02/closeout.md).

**Mục tiêu:** client độc lập không gặp endpoint phụ thiếu quyền hoặc dữ liệu bị cắt mà không biết.

**Phụ thuộc:** 02B.

**Phạm vi:**

- Default list 50/max 200; response báo Take thực tế; kiểm tra omitted/zero/negative/oversized.
- Lookup JSON/ServiceLookup phù hợp, permission/record scope và cache headers.
- Kiểm kê upload/download/export/DynamicData/admin/demo routes được host phát hiện. Endpoint cần dùng phải có contract và test; endpoint chưa cần được tắt/không publish và có bằng chứng không route được.
- Nếu bật file capability, kiểm tra quyền đọc/ghi, ownership và giới hạn kích thước/loại/retention; không mở một đường file anonymous chỉ để hoàn thành lookup.
- Export hoặc internal relation loads có semantics paging riêng, không lấy một page rồi gọi đó là toàn bộ dữ liệu.

**Đầu ra:** endpoint exposure inventory, bounded lookup, policy limits và chứng cứ cho mọi route phụ được bật.

**Hoàn thành khi:** client không bypass limits từ JSON; không đọc password/audit/security fields hoặc record ngoài scope bằng IncludeColumns/lookup/export; không có route mẫu bị lộ ngoài inventory. Có thể hoàn thành bằng việc tắt file/export chưa cần, không bắt buộc xây subsystem file đầy đủ.

## SAPI-03A — Warehouse CRUD hoàn chỉnh

**Trạng thái:** [CLOSED](../evidence/SAPI-03/closeout.md); PR #10 đã merge, Main CI tại `d8f6114a1a80e62f77792e9514e2329c47c5300f` PASS. [Local proof](../evidence/SAPI-03A/closeout.md) giữ nguyên provenance.

**Mục tiêu:** một module danh mục đủ chất lượng để làm mẫu nhân rộng.

**Phụ thuộc:** 02C.

**Phạm vi:**

- Warehouse với ID Guid, Code/Name/IsActive và các trường thông tin cần thiết theo contract; audit fields do server quản lý.
- Rows, create/update/list/retrieve/delete handlers và behaviors của Serenity; permission keys tách đọc/tạo/sửa/xóa.
- Unique Code, validation, partial update, rollback khi lỗi, conflict/concurrency contract được công bố và kiểm chứng.
- Kiểm chứng race giữa Warehouse write và revoke theo `ACC-REVOKE-012`; áp dụng guard từ 01C vào transaction nghiệp vụ thật và ghi rõ thứ tự commit được bảo đảm.
- Tái sử dụng concurrency support upstream khi phù hợp đã xác minh; không tự nhận một Row bất kỳ đã có chống lost update.
- Record scope được kiểm tra nếu nghiệp vụ bật phạm vi đó; không phát minh mô hình tenant sản phẩm chưa được chốt.

**Đầu ra:** schema/migration, endpoint/handler code, fixtures, OpenAPI cập nhật, test tích hợp SQL.

**Hoàn thành khi:** CRUD và lookup dùng cùng quyền; payload không ghi đè trường server-owned; hai editor cạnh tranh cho kết quả theo concurrency contract; failure rollback giữ dữ liệu đúng. Không có nghiệp vụ bắt buộc chỉ tồn tại ở UI.

## SAPI-03B — Hai client sử dụng API xuyên suốt

**Trạng thái:** [CLOSED](../evidence/SAPI-03/closeout.md); PR #11 đã merge, Main CI tại `fe553ec1f3c416c10de802c73fc2b46aac81fca3` PASS. [Local proof](../evidence/SAPI-03B/closeout.md) giữ nguyên provenance.

**Mục tiêu:** chứng minh độc lập runtime và cùng semantics nghiệp vụ.

**Phụ thuộc:** 03A.

**Phạm vi:**

- Web client tối thiểu và .NET client tối thiểu: login, list/detail, create/update/delete theo quyền, refresh, logout.
- Native authorization qua browser hệ thống; bảo vệ token phù hợp loại client.
- Giữ nhập liệu/draft ở client khi cần đăng nhập lại; không replay mutation sau timeout một cách mù quáng.
- Mở nhiều tab/request để kiểm tra refresh coordination và user/session switching.

**Đầu ra:** client sources, instructions và E2E evidence theo source HEAD.

**Hoàn thành khi:** cả hai client đạt cùng kết quả CRUD/errors/permission; không cần `corelib` hoặc Razor/DynamicScript UI để gọi business API; đổi user không dùng lại dữ liệu/authorization cache của user trước.

## SAPI-04A — Recovery và vận hành một host

**Trạng thái:** [CLOSED](../evidence/SAPI-04A/closeout.md) sau [PR #13](https://github.com/chung6a8m/serenity-api/pull/13) merge; [Main CI #47458688140](https://github.com/chung6a8m/serenity-api/actions/runs/47458688140) success (SQL 196 PASS, 1 explicit skipped). Local process/restore proof giữ LOCAL_VERIFIED.

**Mục tiêu:** baseline tiếp tục đúng sau restart, lỗi hạ tầng và thay khóa.

**Phụ thuộc:** 03B.

**Phạm vi:**

- Persistent signing/encryption keys và cookie Data Protection keys; controlled key rotation, cleanup/retention.
- Restart giữa các bước refresh/revocation; SQL unavailable; retry các công việc thu hồi chưa hoàn tất.
- Fresh database và nâng schema dữ liệu synthetic; thứ tự migration, backup/restore rehearsal phù hợp môi trường thử.
- Đóng gói và cấu hình một host; health/logs không chứa credentials; tối thiểu hóa demo/dev-only surface.

**Đầu ra:** package provenance, runbook lệnh thật, evidence restart/rotation/restore và failure cases.

**Hoàn thành khi:** restart không sinh khóa mới làm mất phiên ngoài chính sách; rotation không nhận token sai/chấp nhận khóa đã hết phạm vi; account-state outage fail closed; backup/restore/revocation recovery có kết quả dữ liệu được đối chiếu. Không suy ra production acceptance từ synthetic run.

## SAPI-04B — Nâng cấp và closeout baseline

**Trạng thái:** [CLOSED](../evidence/SAPI-04B/closeout.md) sau [PR #14](https://github.com/chung6a8m/serenity-api/pull/14) merge; [Main CI #47477817573](https://github.com/chung6a8m/serenity-api/actions/runs/47477817573) success (SQL 197 PASS, 1 explicit skipped; SDK/web/tooling PASS). Local rehearsal/rollback có [release evidence](https://github.com/chung6a8m/serenity-api/releases/tag/sapi-04b-evidence-v1), không suy thành production.

**Mục tiêu:** bàn giao một baseline có khả năng duy trì khi upstream thay đổi.

**Phụ thuộc:** 04A.

**Phạm vi:**

- Chạy acceptance/regression bắt buộc trên final HEAD và môi trường được ghi nhận.
- Upgrade rehearsal trong nhánh thử nghiệm với một candidate upstream đã xác minh. Nếu chưa có candidate phù hợp, ghi rõ case nâng cấp thực tế là NOT_VERIFIED/BLOCKED; có thể kiểm tra riêng pipeline phát hiện drift bằng thay đổi contract có kiểm soát, nhưng kết quả đó không thay thế bằng chứng nâng cấp và không đủ để đóng 04B.
- Kiểm tra source/license provenance, dependency inventory, patch register, SDK compatibility và khả năng rollback package/schema theo runbook.
- Đóng hồ sơ từng increment, cập nhật roadmap, giới hạn còn lại và hướng mở rộng.

**Đầu ra:** baseline closeout, source/artifact manifests, release handoff notes và technical backlog có chủ đích.

**Hoàn thành khi:** mọi case bắt buộc đạt kết quả đúng với bằng chứng trên final HEAD, kể cả rehearsal nâng cấp thực tế; 0 patch core được xác nhận hoặc từng patch có hồ sơ; người nhận có thể chạy lại luồng Warehouse trên hai client từ hướng dẫn. Case bắt buộc còn NOT_VERIFIED/BLOCKED giữ increment chưa VERIFIED/CLOSED; ghi blocker hoặc ngoại lệ không tự biến case đó thành PASS. Nếu thay đổi phạm vi nghiệm thu, phải cập nhật quyết định và matrix một cách tường minh trước khi đánh giá lại. Merge alone không thay thế chứng cứ final HEAD.

## Chứng cứ và điều kiện chung

Với mỗi increment, cập nhật [closeout](../templates/increment-closeout.md) bằng commit, môi trường, lệnh chạy, raw artifact location và kết quả quan sát. Không commit token, mật khẩu, dump thật hoặc production data. Các tài liệu tham chiếu nguồn là SOURCE_REVIEWED; tất cả kết luận runtime ban đầu vẫn NOT_VERIFIED.

## SAPI-05–07 — Mở rộng managed clients và Administration API/SDK

Ngày lập 05/12/2026, source base `d6777f6`. Tám increment SAPI-05A–07E đã merge tuần tự qua PR #21–#28 vào `main`, kết thúc tại [`5ad38d3`](https://github.com/chung6a8m/serenity-api/commit/5ad38d3239f0c0c0a2824b79e56c874d84c8fc95). Bằng chứng giữ mức `LOCAL_VERIFIED`. GitHub CI giữ `NOT_VERIFIED`. [Closeout SAPI-05–07](../evidence/SAPI-05-07/closeout.md)

Các cards mới nằm trong [implementation plan](../superpowers/plans/2026-12-05-managed-clients-and-administration.md); [spec/roadmap](managed-clients-and-administration.md) là nguồn phạm vi và contract decisions, [acceptance matrix mới](../verification/managed-clients-and-administration-acceptance.md) theo dõi 46 ID.

| Increment | Đầu ra | Phụ thuộc |
| --- | --- | --- |
| 05A | Secure managed Web/Native registry, reconciliation, callback/CORS và token lifecycle. [Bằng chứng local](../evidence/SAPI-05A/closeout.md) | Baseline 00–04 |
| 05B | Managed SDK/probe profiles, native system-browser/loopback và HTTP proof. [Bằng chứng local](../evidence/SAPI-05B/closeout.md) | 05A |
| 06A | `/me` current permissions/operations, OpenAPI và TS/.NET SDK. [Bằng chứng local](../evidence/SAPI-06A/closeout.md) | 05A |
| 07A | Bootstrap root, admin scopes/policy, Version foundations, safe reads/catalog và SDK. [Bằng chứng local](../evidence/SAPI-07A/closeout.md) | 05A, 06A |
| 07B | User CRUD/IsActive/SetPassword, credential/root/transaction safeguards. [Bằng chứng local](../evidence/SAPI-07B/closeout.md) | 07A |
| 07C | Role CRUD và versioned whole-set user membership. [Bằng chứng local](../evidence/SAPI-07C/closeout.md) | 07B |
| 07D | Direct overrides, role grants, isolated target effective query. [Bằng chứng local](../evidence/SAPI-07D/closeout.md) | 07C |
| 07E | SDK consumers độc lập, combined HTTP/SQL proof, upgrade/handoff. [Bằng chứng local](../evidence/SAPI-07/closeout.md#sdk-đóng-gói-và-vận-hành) | 05B, 07D |

Chỉ triển khai Web API/SDK cùng provisioning/proof cần thiết. Không có admin frontend, StartSharp/Pro parity tổng quát hoặc production deployment trong các cards này. Mỗi card phải cập nhật generated SDK và evidence của mình; 07E không bù những guard chưa có ở card trước.

## SAPI-08 — Reusable Lookup Infrastructure

**Trạng thái:** Đã triển khai. Xem [closeout SAPI-08](../evidence/SAPI-08/closeout.md) để biết trạng thái kiểm chứng. [ADR-004](../decisions/ADR-004-reusable-lookup-api.md) đã được chủ dự án đồng ý về hướng; [roadmap riêng](reusable-lookups.md) là spec của increment. **Phụ thuộc:** các capability Warehouse 02C, SDK 03B, /me 06A và Administration Role read 07A đã triển khai.

**Mục tiêu:** một lookup core nhỏ tái sử dụng validation, paging và adapter query dựa trên Serenity metadata/handlers, không mở DynamicData/DynJS và không patch Serenity. Bảo toàn Wire Warehouse Lookup; thêm Administration Role Lookup có bearer, permission, typed DTO và operation capabilities.

**Phạm vi:** refactor Warehouse qua native handler, proof Role qua Administration reader, typed OpenAPI/SDK, A/B/A SQL scope/security tests, endpoint inventory/negative tests, compatibility và evidence final HEAD. Không có generic public router, User lookup, UI product, cache chung hay batch selected IDs.

**Đầu ra:** source và tests, OpenAPI/transition generated từ runtime, TypeScript/.NET SDK, ít nhất một consumer probe, [acceptance ACC-RLOOK-001..013](../verification/reusable-lookups-acceptance.md) và closeout có observed evidence; [chi tiết contract](../contracts/lookup-api.md) · [kế hoạch giao Codex](../superpowers/plans/2026-12-06-sapi-08-reusable-lookups.md).

**Hoàn thành khi:** Warehouse không breaking, hai lookup cùng core, role typed + auth đúng, DynamicData/DynJS 404, SDK/contract/profiles kiểm chứng và 0 core patch; CI/SQL evidence đúng source HEAD. Một PR code độc lập sau merge tài liệu, không tự merge.

## SAPI-09 — Permission Tree Catalog API/SDK

**Trạng thái runtime:** `IMPLEMENTED`. Code PR có evidence `LOCAL_VERIFIED` và `CI_VERIFIED`. [Closeout](../evidence/SAPI-09/closeout.md). **Phụ thuộc:** SAPI-06A/07A/07D/08 (đã có). **Mục tiêu:** read-only endpoint `POST /api/v1/Administration/Permission/Tree` từ Serenity catalog và typed SDK, không làm UI.

**Phạm vi:** group hierarchy/metadata, bearer/admin permission, `/me` operation, OpenAPI, generated TS/.NET SDK, regression/SQL tests. Giữ `Permission/List` và mọi User/Role writes, không patch core/migrations/DynamicData.

**Đầu ra/hoàn thành:** [ADR-005](../decisions/ADR-005-permission-tree-catalog.md), [Roadmap](permission-tree.md), [Contract](../contracts/permission-tree-api.md), [ACC-PTREE-001..014](../verification/permission-tree-acceptance.md), [Codex plan](../superpowers/plans/2026-12-06-sapi-09-permission-tree.md). Chỉ CLOSED khi có evidence theo final code SHA và đúng acceptance policy.

## SAPI-10 — Cached Reference Lookup

**Trạng thái:** IMPLEMENTED trên code PR với SDK candidate 1.10.0. Xem [closeout](../evidence/SAPI-10/closeout.md) để đối chiếu trạng thái từng acceptance ID. **Phụ thuộc:** SAPI-07/08/09 đã merge.

**Mục tiêu:** bổ sung cached Reference Snapshot theo allowlist cho danh mục nhỏ, RoleId/RoleName admin-only là proof; tối đa 500 rows/TTL server 60s, revision theo nội dung và invalidation commit-aware, SDK opt-in app-memory 30s. Không cache quyền, User, owner-scoped Warehouse, không bật DynamicData/DynJS.

**Phạm vi:** thin typed POST Administration/Role/Reference, current authority, HTTP no-store, /me, OpenAPI candidate 1.10.0, generated TS/.NET SDK + session-memory helper, real SQL/HTTP/SDK compatibility & race tests. SAPI-08 paged lookup/09 Permission Tree không đổi.

**Đầu ra/DoD:** [ADR-006](../decisions/ADR-006-cached-reference-lookups.md), [Roadmap](cached-reference-lookups.md), [Contract](../contracts/cached-reference-lookup-api.md), [ACC-CREF-001..018](../verification/cached-reference-lookups-acceptance.md), [Codex plan](../superpowers/plans/2026-12-06-sapi-10-cached-reference-lookups.md), [Runbook](../operations/cached-reference-lookups.md); một PR code base main HEAD mới nhất sau merge tài liệu, không auto-merge. Chỉ VERIFIED/CLOSED theo observed evidence tại final code HEAD.

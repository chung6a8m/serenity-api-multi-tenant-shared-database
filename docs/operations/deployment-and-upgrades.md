# Triển khai, phục hồi và nâng cấp

## 1. Trạng thái baseline vận hành

Tài liệu này mô tả baseline đã triển khai và các yêu cầu còn phải kiểm chứng tại môi trường phát hành. [SAPI-00–04 đã CLOSED](../evidence/SAPI-00-04/closeout.md) trong phạm vi Development/synthetic một host; hồ sơ closeout gắn với source ứng dụng `72c6fe602227439c97ca7d156823b28f1a5d0d17`. Các thay đổi source sau mốc đó cần evidence riêng. Lệnh đóng gói, cấu hình host, migration và phục hồi nằm trong [runbook 04A](sapi-04a-recovery.md); tái lập upgrade/rollback và giới hạn bàn giao nằm trong [runbook 04B](sapi-04b-handoff.md).

Ứng dụng hiện có một ASP.NET Core host .NET 10, chứa business API, OpenIddict server/validation và giao diện đăng nhập/consent dùng membership Serene; admin UI chưa được mở. [Workflow](../../.github/workflows/bootstrap.yml) chạy build, publish và SQL/TestServer regression trên Linux; process/recovery, Chrome và Windows DPAPI có evidence local theo hồ sơ từng increment. Chưa chọn nhà cung cấp, distro/domain production hay topology tại đích. Linux CI và synthetic managed-host proof không xác nhận khả năng vận hành sau reverse proxy production. Nguồn hướng dẫn triển khai khi chọn môi trường: [ASP.NET Core trên Linux][linux-hosting].

Đọc cùng [hợp đồng API](../contracts/api-contract.md), [tích hợp client](../contracts/client-integration.md) và [vòng đời xác thực](../security/authentication-lifecycle.md). Các quy tắc security guard, refresh strict và thời hạn phiên lấy từ lifecycle; runbook này tập trung vào cách giữ các quy tắc đó qua restart, sự cố và upgrade.

## 2. Baseline và lock manifest

| Thành phần | Baseline đã triển khai | Nguồn cấu hình và bằng chứng |
| --- | --- | --- |
| Runtime/SDK | Target `net10.0`, SDK `10.0.405`, `rollForward=disable`; publish framework-dependent | [global.json](../../global.json), [publisher](../../scripts/Publish-SapiHost.ps1). Máy đích cần ASP.NET Core Runtime 10 từ 10.0.16 để nhận bản vá runtime. [Ghi chú phát hành .NET 10.0.16](https://github.com/dotnet/core/blob/main/release-notes/10.0/10.0.16/10.0.16.md) |
| Serenity | Packages `10.12.0`, dùng binaries upstream nguyên bản | [Package pins](../../Directory.Packages.props), [host lock](../../src/SerenityApi.Web/packages.lock.json), [inventory 04B](../evidence/SAPI-04B/inventory.md) |
| Serene seed | Source tại `96f7432b8a8616bc545c010dcc47346d38a6c21b`, bảo trì trong ứng dụng | [Seed provenance](../../src/SerenityApi.Web/Upstream/README.md), [upstream baseline](../references/upstream-baseline.md). Package metadata và source seed được ghi riêng |
| OpenIddict | `7.10.1`, official EF Core stores; source `101aeb482264eed64c1b4b34bf8be11a50ff826b` | [Pins/lock](../../Directory.Packages.props), [inventory 04B](../evidence/SAPI-04B/inventory.md). OpenIddict 8 preview chỉ là candidate rehearsal, không thay pin bàn giao |
| Data/migration | EF Core SQL Server `10.0.15`, FluentMigrator SQL Server `8.0.1`, SqlClient `7.1.2` | [Package pins](../../Directory.Packages.props), [`AuthDbContext`](../../src/SerenityApi.Web/Authentication/AuthDbContext.cs), [DefaultDB migrations](../../src/SerenityApi.Web/Migrations/DefaultDB) |
| Tooling | `sergen 10.12.0`, `dotnet-ef 10.0.15`; CI dùng Node `26.13.1` | [.NET tool manifest](../../.config/dotnet-tools.json), [workflow](../../.github/workflows/bootstrap.yml) |
| Database | Một SQL Server database cho `dbo` và `auth`; local proof SQL Server 2017 Developer, CI synthetic SQL Server 2022 Developer CU27-GDR1 pin registry digest (`linux/amd64`), pin thay thế CU28 đã đạt PR và Main CI | [04A environment](../evidence/SAPI-04A/closeout.md), [workflow](../../.github/workflows/bootstrap.yml). Edition, license và topology production còn chọn tại đích |
| Client/contract | Web và .NET clients build độc lập; OpenAPI 3.1/contract 1.2.0 | [Contract](../contracts/api-v1.openapi.json), [client integration](../contracts/client-integration.md), [03B proof](../evidence/SAPI-03B/closeout.md); managed registration có phạm vi riêng ở mục 4 |

Pin hiện hành nằm trong source; kết quả restore/build/runtime thuộc từng SHA trong [hồ sơ baseline](../evidence/SAPI-00-04/closeout.md). Mỗi bản publish có manifest ghi source, SDK, trạng thái cây làm việc, lock hash và hash từng file. Khi nhận artifact hoặc nâng phiên bản, đối chiếu manifest của chính bản đó theo [hướng dẫn bàn giao](sapi-04b-handoff.md#nhận-bản-publish-và-kiểm-tra-contract). [Serenity source baseline][serenity-source], [OpenIddict baseline][openiddict-source].

Quy tắc dependency là dùng package nguyên bản và giữ số patch core ở mức 0. Nếu gặp thiếu điểm mở rộng, trước hết dùng endpoint, handler, behavior, policy, configuration hoặc adapter trong ứng dụng. Bất kỳ đề xuất fork/vá package phải là quyết định kiến trúc có nguyên nhân, phạm vi và chi phí nâng cấp rõ ràng; không được lén đưa vào release.

License phải được inventory theo thành phần thực sự đưa vào artifact. Serenity và Serene được nguồn baseline xác định là MIT; StartSharp và các module premium được phân biệt trong README. Không suy ra license hoặc quyền sử dụng Pro/StartSharp và mọi dependency bên thứ ba từ MIT của core. Demo/sample không mặc nhiên thuộc production và phải được tắt hoặc loại khỏi route/artifact theo capability inventory. [Inventory 04B](../evidence/SAPI-04B/inventory.md) đã ghi package/license metadata, attribution và patch register cho baseline synthetic; khi phân phối trên đích khác, kiểm tra thêm runtime/native assets và giữ các notices tương ứng. Nguồn: [LICENSE baseline][serenity-license], [README baseline][serenity-readme].

## 3. Thành phần triển khai và dữ liệu bền vững

Các thành phần baseline và phần phụ thuộc triển khai tại đích được phân biệt như sau:

| Thành phần | Trách nhiệm | Tính bền vững |
| --- | --- | --- |
| Reverse proxy/TLS ingress tại đích | Một hop từ proxy HTTPS tới Kestrel đã có bằng chứng local. Topology đích cần kiểm riêng. [Closeout ingress](../evidence/ingress-login-quota/closeout.md) | Cần cấu hình proxy tin cậy, host allowlist, request limits và gia hạn TLS trước khi mở traffic qua ingress |
| ASP.NET Core host | OpenIddict server/validation, native Serenity API, login UI | Binary/image bất biến theo release; không coi filesystem tạm là kho dữ liệu |
| Schema `dbo` của ứng dụng/Serene | Users/roles/permissions, Warehouse, account security revision và queue thu hồi | FluentMigrator quản lý; nằm trong cùng SQL backup với `auth` |
| Schema `auth` qua `AuthDbContext` | OpenIddict application/scope/authorization/token, `TokenFamilies`, `BrowserLoginSessions` và `ManagedClients` | EF Core quản lý; dữ liệu giữ qua restart và cùng điểm backup với `dbo` |
| Signing/encryption credentials | Bảo vệ token OpenIddict | Secret store hoặc certificate store có quyền truy cập tối thiểu và khả năng phục hồi |
| ASP.NET Core Data Protection key ring | Bảo vệ cookie và payload thuộc Data Protection | Giữ qua restart; phân biệt theo ứng dụng/môi trường |
| File storage | Upload/download/export hiện đóng theo [endpoint inventory](../evidence/SAPI-02C/endpoint-inventory.md) | Khi mở capability, thiết kế storage, quyền bản ghi, retention/cleanup và proof riêng |

Baseline đã chọn một database vật lý và cùng connection `Default`: FluentMigrator sở hữu `dbo`, `AuthDbContext` sở hữu `auth`; hai luồng migration không cùng sửa một table. User store vẫn thuộc Serene, không chuyển sang ASP.NET Core Identity. Layout này là đầu vào của transaction, backup và restore hiện có; tách database cần một thay đổi kiến trúc và proof tương ứng. Nguồn triển khai: [`Program`](../../src/SerenityApi.Web/Initialization/Program.cs), [`AuthDbContext`](../../src/SerenityApi.Web/Authentication/AuthDbContext.cs), [runbook migration](sapi-04a-recovery.md#publish-migration-và-start).

## 4. Cấu hình và secret

Host đã có hai profile tách biệt: Development bật `Authentication:EnableProofClient`; managed bật `Authentication:EnableManagedHost`. Host từ chối khi Development proof và managed profile cùng được kích hoạt. Tên biến môi trường thực và cách cấp khóa nằm trong [runbook 04A](sapi-04a-recovery.md#publish-migration-và-start), được đọc bởi [`Program`](../../src/SerenityApi.Web/Initialization/Program.cs) và [`ManagedAuthenticationKeys`](../../src/SerenityApi.Web/Authentication/ManagedAuthenticationKeys.cs). Managed profile dùng tên môi trường `Production` trong rehearsal; tên cấu hình này không phải production acceptance.

| Nhóm | Nội dung cần cấu hình | Kiểm tra trước khi mở traffic |
| --- | --- | --- |
| URL/identity | Public issuer HTTPS, API base URL, public host | Discovery, issuer trong token và địa chỉ client cùng môi trường |
| Client | Managed public Web và Native clients qua `Authentication:Clients` | Operator áp dụng manifest trước khi mở traffic. [Runbook và manifest](managed-clients.md) |
| Database | `ConnectionStrings:Default:ProviderName` và `ConnectionString`; cùng database cho nghiệp vụ và auth | Kết nối đúng môi trường, TLS và quyền runtime/migration; readiness kiểm quyền DML hiệu lực |
| Credentials | `Authentication:Keys:Signing`, `Encryption`, `DataProtection`; PFX ký/mã hóa và certificate bọc DP ring riêng | Host kiểm khóa/ring; secrets nằm ngoài publish/repo, ACL và backup được xác minh tại đích |
| Browser | Mỗi Web client khai báo `BrowserOrigins` qua HTTPS | Không trao quyền cookie xuyên origin; bearer-only và CSRF của route cookie vẫn được thực thi |
| Limits | List 50/200, request size, timeout, rate limit, upload nếu có | Phản hồi rõ ràng, khớp proxy và app; không có đường client bỏ giới hạn |
| Telemetry | Log sink, correlation, retention, cảnh báo | Che token/secret, quyền đọc log và khả năng nối sự kiện qua các lớp |

Ví dụ cấu hình được chia sẻ chỉ dùng placeholder như `<ISSUER_HTTPS_URL>`, `<DATABASE_SECRET_REFERENCE>` hoặc `<SIGNING_CERT_REFERENCE>`. Không commit chuỗi kết nối thật, password bootstrap, private key, file PFX, token, authorization code hoặc PKCE verifier. Không đưa “khóa production mẫu” có thể được sử dụng nhầm vào repository.

Runtime cần kiểm tra cấu hình bắt buộc khi khởi động và dừng rõ ràng nếu thiếu. Trường hợp không đọc được trạng thái bảo mật có thẩm quyền phải từ chối các thao tác phụ thuộc vào nó; không bật chế độ cho phép từ cache cũ để đạt readiness xanh.

## 5. HTTPS, proxy và ranh giới web/API

Chỉ tin forwarded headers từ proxy/network đã cấu hình. Scheme/host gốc phải được khôi phục trước các thành phần phụ thuộc vào URL công khai, để authorization redirect và kiểm tra transport security nhận đúng HTTPS. Không tắt yêu cầu HTTPS của OpenIddict production để che lỗi proxy. Nguồn: [OpenIddict ASP.NET Core integration][oidc-aspnet], [ASP.NET Core trên Linux][linux-hosting].

**Điều kiện mở login qua ingress.** Profile proof SAPI-01A tính quota theo `HttpContext.Connection.RemoteIpAddress` trong từng tiến trình. Nếu host chỉ thấy IP proxy, mọi login qua proxy đó sẽ dùng cùng quota. Trước khi mở login ra internet qua ingress, cấu hình Forwarded Headers Middleware trước kiểm tra HTTPS, xác thực và giới hạn đăng nhập. Chỉ nhận forwarded headers từ proxy hoặc dải mạng tin cậy với số hop đúng theo topology. Kiểm chứng trên ingress thật rằng hai nguồn client có quota độc lập và header tự khai từ nguồn không tin cậy không đổi địa chỉ dùng để tính quota. Một proxy và một host trên laptop đã đạt `LOCAL_VERIFIED`. Topology ingress tại đích giữ `NOT_VERIFIED`. [Closeout ingress](../evidence/ingress-login-quota/closeout.md) · [Hướng dẫn ASP.NET Core 10 về proxy và load balancer](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0)

Managed host bật cấu hình một hop bằng `Ingress__Enabled=true`, `Ingress__TrustedProxy=<IP của socket upstream proxy>` và `Ingress__PublicOrigin=<HTTPS origin gồm cổng nếu cần>`. Proxy lọc forwarded metadata do client gửi và tạo giá trị từ socket/TLS cùng authority đã kiểm. Kestrel từ chối request từ peer khác, metadata thiếu hoặc hơn một hop, và effective scheme/authority không khớp. Chạy backend trên interface riêng dành cho proxy. Forwarded Headers Middleware dùng cấu hình này riêng. Khi opt-in giữ mặc định tắt, managed direct HTTPS tiếp tục dùng đường hiện có. [Cấu hình ingress](../../src/SerenityApi.Web/Initialization/IngressForwarding.cs)

Biên HTTP hiện có trong [`Program`](../../src/SerenityApi.Web/Initialization/Program.cs) và [`ApiHttpBoundary`](../../src/SerenityApi.Web/Initialization/ApiHttpBoundary.cs): kiểm HTTPS, CORS, authentication/authorization và API error mapping. API chọn bearer scheme tường minh; giao diện đăng nhập dùng cookie. [Proof 02A](../evidence/SAPI-02A/closeout.md) giữ provenance của các kiểm chứng cookie/bearer/CSRF; khi thêm middleware proxy phải kiểm lại thứ tự và hành vi trên topology mới.

Phân loại route trước khi cấu hình antiforgery: cookie action giữ bảo vệ CSRF; protocol endpoint/bearer API có ngoại lệ được xác định ở phạm vi đúng. Tắt đường skip bằng header dùng chung theo lifecycle và kiểm tra request có cả cookie/bearer, request chỉ có cookie và `X-CSRF-SKIP: true`. Không disable antiforgery toàn host.

CORS chỉ mở origins cần cho client trình duyệt. Cấu hình development và production tách riêng. Route health, diagnostic, admin, demo, dynamic script và static file phải được inventory; không coi tất cả route ngoài `/api/v1` tự động vô hại.

## 6. Migration và bootstrap

Lệnh `--migrate` đã triển khai hai luồng theo thứ tự sau, trong cùng database `Default`:

1. [FluentMigrator](../../src/SerenityApi.Web/Initialization/BootstrapMigrations.cs) áp dụng DefaultDB migrations cho `dbo`; lịch sử ở `dbo.VersionInfo`.
2. Khi profile auth được bật, [AuthenticationMigration](../../src/SerenityApi.Web/Authentication/AuthenticationMigration.cs) áp dụng EF Core migrations cho `auth`, lịch sử ở `auth.__EFMigrationsHistory`, rồi đăng ký scopes và client Development theo profile. Managed registrations dùng lệnh reconcile riêng.

Không để hai bộ migration cùng tạo/sửa một table. Không dùng việc “tạo lại database” trong ví dụ khởi đầu của một thư viện làm chiến lược upgrade production. Official OpenIddict EF integration cần tạo các entity tương ứng trong database; dự án chọn migration có lịch sử và artifact để review. Nguồn: [OpenIddict EF Core integration][oidc-ef].

Mỗi release có migration plan gồm schema trước/sau, thứ tự áp dụng, thời gian khóa dự kiến, kiểm tra tiền điều kiện, backup và tiêu chí dừng. Migration chạy bằng một tác vụ có chủ sở hữu, không để nhiều replica cùng race migration lúc startup. Lựa chọn chạy thủ công có kiểm soát hay một deployment job cụ thể được chốt khi chọn môi trường.

Development seed đăng ký các probe clients; managed seed chỉ đăng ký public web client đã cấu hình và từ chối drift của registration đang có. Baseline giữ tài khoản seed bất hoạt theo [provenance](../../src/SerenityApi.Web/Upstream/README.md), không cung cấp tài khoản admin mặc định để đăng nhập. Cấp tài khoản/quyền ban đầu cho môi trường thật vẫn cần quy trình bootstrap tại đích; không suy ra một UI quản trị hay dịch vụ provisioning sản phẩm đã có.

Một transaction Serenity không tự bao gồm transaction EF Core. Những sự kiện như đổi/reset mật khẩu, vô hiệu hóa tài khoản hoặc thu hồi mọi phiên cần ghi security guard trong miền có thẩm quyền trước khi báo thành công; cleanup OpenIddict có thể retry theo lifecycle. Trong trạng thái cleanup pending, API/refresh vẫn phải bị chặn nếu guard yêu cầu. Nếu không ghi được trạng thái chặn, trả lỗi rõ ràng; không thông báo thu hồi hoàn tất.

Khi chuyển môi trường proof từ SAPI-01B lên 01C, dừng các host 01B trước khi chạy `--migrate`. Lệnh áp dụng Default migrations trước, rồi áp dụng `AuthDbContext` migrations khi bật profile authentication. Cả hai context dùng cùng kết nối Default SQL Server. Khi đổi authorization code, transaction phát hành giữ khóa đọc trên revision của user và phiên trình duyệt cho tới lúc ghi xong family.

Client đăng nhập lại sau lần nâng cấp này. Migration đưa các family cũ thiếu revision vào hàng đợi cleanup. Cookie, code và token cấp trước 01C thiếu dữ liệu binding mà host mới yêu cầu. Chỉ phục vụ traffic sau khi toàn bộ host đã chuyển phiên bản. Duy trì trạng thái thu hồi đã commit khi xử lý sự cố sau cutover.

Dùng `UserCredentials.SetPassword` cho reset từ mã tin cậy. Kết nối SQL quản trị cập nhật trạng thái tài khoản cần các tùy chọn SET của filtered index, gồm `QUOTED_IDENTIFIER ON`. Với `sqlcmd`, dùng cờ `-I`.

## 7. Signing key, encryption key và Data Protection

OpenIddict phân biệt signing credential và encryption credential; ASP.NET Core Data Protection có key ring riêng. Baseline JWT của dự án không tự chuyển sang Data Protection token format. Cấu hình key ring cookie không thay cho việc lưu khóa ký/giải mã OpenIddict. Nguồn: [OpenIddict credentials][oidc-keys].

Managed profile đã triển khai persistent PFX ký/mã hóa tách biệt và DP ring bọc bằng certificate; [04A](../evidence/SAPI-04A/closeout.md) ghi proof restart/rollover local. Khi cấu hình tại đích, vẫn cần:

- Khóa/certificate được giữ qua restart, deploy và thay host; không dùng ephemeral key trong production.
- Cấp quyền đọc/ghi đúng identity của host; có cơ chế bảo vệ secret khi lưu và khi backup.
- Tách môi trường và không dùng certificate HTTPS như một cách gộp ngầm mọi loại credential.
- Một danh sách khóa đang hoạt động, khóa chỉ dùng xác minh/giải mã token cũ và thời điểm được phép loại bỏ.
- Kế hoạch mất/lộ khóa nêu rõ khi nào phải buộc tất cả phiên đăng nhập lại; không chỉ ghi “rotate key”.

Key rotation bình thường phải giữ credential cũ đủ lâu cho mọi token còn hợp lệ cần nó, gồm refresh token có absolute deadline tối đa 30 ngày và các artifact khác theo cấu hình, cộng khoảng đệm được chọn. Không lấy TTL access token 5 phút làm lý do xóa encryption key có thể còn cần cho refresh token. Mốc xóa dựa trên token lifetime thực tế và bằng chứng rollover, không chỉ ngày certificate hết hạn.

Data Protection key ring cần persistence, application discriminator và quyền truy cập được quản lý nhất quán. Việc mã hóa key ring khi lưu không thay cho hạn chế quyền tạo/ghi vào kho. Khi scale nhiều instance, các instance thuộc cùng ứng dụng/môi trường phải có cấu hình tương thích và quyền truy cập kho phù hợp. Nguồn: [ASP.NET Core Data Protection configuration][data-protection].

[Proof 04A](../evidence/SAPI-04A/closeout.md#kết-quả-local) đã thay các tiến trình Kestrel, xác nhận cookie/access/refresh còn hợp lệ tiếp tục đúng policy, phiên đã revoke vẫn bị chặn và absolute deadline không đổi. Kết quả đó thuộc LOCAL_VERIFIED trên Windows loopback; khi đổi host topology hoặc kho khóa, chạy lại các proof chịu ảnh hưởng theo [runbook restart/rollover](sapi-04a-recovery.md#restart-và-thay-khóa-định-kỳ).

## 8. Health, telemetry và giới hạn vận hành

Host đã có `/health/live` và `/health/ready`. [`OperationsHealth`](../../src/SerenityApi.Web/Initialization/OperationsHealth.cs) kiểm schema, SQL read/write và multi-user, trigger thu hồi, quyền DML hiệu lực; managed profile kiểm thêm khóa/ring và registration đã cấu hình. Public response chỉ có trạng thái, không lộ connection/credential. [04A](../evidence/SAPI-04A/closeout.md#kết-quả-local) ghi các proof mất phụ thuộc/phục hồi; security-authority outage phải trả `503` cho đường phụ thuộc. Readiness không thay bước reconciliation và quyết định mở traffic sau restore.

Baseline có log auth outcomes, correlation, trạng thái cleanup và cảnh báo backlog theo [runbook](sapi-04a-recovery.md#tín-hiệu-và-diễn-tập). Bảng dưới là yêu cầu quan sát tại đích; không phải tuyên bố đã có dashboard, collector hoặc load/soak evidence cho mọi dòng:

| Nhóm | Tín hiệu cần quan sát |
| --- | --- |
| API | Request rate, latency, status theo operation; timeout và số lần chạm paging/request limit |
| Authentication | Thành công/thất bại code exchange/refresh; lỗi PKCE/client/redirect; refresh replay và session bị chặn |
| Revocation | Đã commit guard, cleanup pending, retry thất bại, tuổi của tác vụ pending |
| Database | Lỗi kết nối, transaction rollback, deadlock và migration duration theo mức cần thiết |
| Credential | Thời hạn certificate, thất bại đọc key, kết quả lần rollover gần nhất |
| Storage/cleanup | Sức chứa, lỗi upload/download, orphan file và cleanup nếu tính năng được mở |

Audit ghi loại sự kiện, thời điểm UTC, actor/target tối thiểu, correlation ID và kết quả. Không log bearer/refresh token, code, verifier, mật khẩu/hash, cookie hoặc request body chứa dữ liệu nhạy cảm. Device label, user-agent và input người dùng là dữ liệu không đáng tin, cần được xử lý an toàn khi hiển thị log.

Retention của log, token tombstone, phiên hết hạn, audit và file tạm cần con số cùng người sở hữu trước production. Cleanup không được xóa bằng chứng thu hồi còn cần để từ chối một token/family có thể được sử dụng. Căn cứ tính hạn gồm absolute deadline, clock skew và yêu cầu điều tra đã chọn; không để một tác vụ dọn dữ liệu vô tình phục hồi quyền truy cập.

Các ngưỡng rate limit, timeout, số kết nối và kích thước upload còn phụ thuộc dữ liệu/tải thực tế. Chúng được đo và chốt khi triển khai, không công bố một năng lực throughput hoặc SLA khi chưa có load test phù hợp.

## 9. Quy trình triển khai lần đầu

1. Chọn source SHA/lock manifest của release; đối chiếu provenance, package/license và endpoint inventory hiện có, rồi xác minh restore/build cùng các regression chịu ảnh hưởng trên chính source đó.
2. Chuẩn bị môi trường, database thật, public issuer, TLS, persistent keys, Data Protection và storage cần thiết; kiểm tra cấu hình và quyền.
3. Review, backup theo tình huống và áp dụng `--migrate` đúng thứ tự; kiểm registration/scopes theo profile và cấp tài khoản/quyền theo quy trình của môi trường đích.
4. Tạo artifact từ source đã khóa; ghi commit, dependency lock, schema version, runtime, migration và hash artifact. Không build lại âm thầm trên máy production bằng dependency floating.
5. Khởi động host trong môi trường kiểm chứng; xác minh readiness, discovery, login, bearer scheme, `/me`, một CRUD thật và lỗi permission.
6. Chạy contract và lifecycle acceptance theo release scope, gồm cookie-only bị từ chối, CSRF route cookie, refresh/revocation và paging limits.
7. Restart host với cùng persistent state và chạy proof `04A`; chỉ mở traffic tương ứng khi đạt điều kiện phát hành.

Chạy [quy trình publish và xác minh manifest](sapi-04a-recovery.md) trước khi chuyển bản phát hành sang máy chủ. Bản publish framework-dependent cần ASP.NET Core Runtime 10 tương thích trên máy đích.

## 10. Backup, restore và sự cố

Backup bao phủ business/user store, OpenIddict store, security guard, credentials/Data Protection và file bền vững nếu có. Các phần phải được phục hồi nhất quán; chỉ backup bảng nghiệp vụ mà bỏ trạng thái xác thực và key material không đủ để chứng minh phục hồi dịch vụ.

| Tình huống | Cách xử lý thiết kế | Proof cần có |
| --- | --- | --- |
| Restart/deploy bình thường | Giữ database và keys; load đúng config; không reset TTL hoặc family origin | Phiên hợp lệ hoạt động, phiên thu hồi vẫn bị chặn |
| OpenIddict cleanup lỗi sau khi guard đã commit | Giữ deny từ guard; retry cleanup có kiểm soát, báo telemetry pending | Access/refresh đều không qua được trong khoảng pending |
| Không đọc được guard/token store bắt buộc | Dừng thao tác phụ thuộc, trả lỗi khả dụng; khôi phục phụ thuộc | Không ghi nghiệp vụ hoặc cấp token khi authority unavailable |
| Ghi guard thất bại | Không báo thu hồi/đổi trạng thái bảo mật hoàn tất | Response và audit phân biệt chưa commit với cleanup pending |
| Restore database từ backup cũ | Đánh giá trạng thái thu hồi có thể bị lùi; trước mở traffic áp dụng cơ chế bắt buộc phiên mới nếu không chứng minh được tính đầy đủ | Token/cookie đã thu hồi trước sự cố không được sống lại |
| Mất/lộ signing hoặc encryption key | Thực hiện incident plan và thay credential theo phạm vi ảnh hưởng; buộc đăng nhập lại khi cần | Credential cũ không cấp quyền ngoài chính sách sau phục hồi |
| Migration lỗi | Dừng rollout, giữ traffic theo trạng thái an toàn; phục hồi/forward-fix từ plan đã kiểm chứng | Không chạy binary trên schema không tương thích |

Baseline đã chọn offline invalidation sau restore bằng [`Invalidate-RestoredSessions.sql`](../../scripts/Invalidate-RestoredSessions.sql). Khi mọi host/writer đã dừng và database khôi phục ở `RESTRICTED_USER`, script kiểm đúng database/schema rồi tăng toàn bộ account revision, revoke browser logins và token families trong một transaction; cleanup còn pending được giữ bền vững. [Proof 04A](../evidence/SAPI-04A/closeout.md#kết-quả-local) kiểm access, refresh, authorization code và cookie cũ bị từ chối ngay cả khi giữ bộ khóa cũ. Đây là restore SQL explicit thuộc LOCAL_VERIFIED, không nằm trong suite CI mặc định.

Trước gate phải reconcile account bị khóa/xóa, password, roles/permissions và client changes sau watermark bằng hồ sơ ngoài database. Vô hiệu hóa phiên không sửa được mật khẩu/quyền bị quay lùi. Giữ ingress đóng đến khi hoàn tất các bước đối chiếu và thử đăng nhập mới trong [runbook restore](sapi-04a-recovery.md#restore-từ-snapshot-cũ).

RPO, RTO, lịch backup, thời gian lưu backup và mục tiêu sẵn sàng chưa được chọn. Cần chốt theo yêu cầu sản phẩm và hạ tầng thật, sau đó diễn tập restore để đo. Việc ghi tài liệu này không phải bằng chứng đã đạt RPO/RTO nào.

## 11. Chiến lược nâng cấp

Nâng cấp framework, template, OpenIddict, EF Core/provider và generator là các thay đổi cần đánh giá riêng. Không trộn toàn bộ vào một release rồi chỉ kiểm tra trang chủ mở được.

[SAPI-04B](../evidence/SAPI-04B/closeout.md) đã diễn tập OpenIddict `7.10.1 → 8.0.0-preview.8.3250 → 7.10.1` với hai binary, cùng SQL/keys synthetic và oracle đối chiếu schema/state sau rollback. Đây là LOCAL_VERIFIED cho candidate đó; Serenity giữ `10.12.0`, OpenIddict baseline giữ `7.10.1`. [Artifacts và lệnh replay](sapi-04b-handoff.md#tái-lập-từ-đúng-bản-đã-kiểm-chứng) cho phép tái lập đúng bản đã chạy. Mỗi target upgrade mới áp dụng quy trình sau:

1. Ghi candidate version/commit, release notes, migration guide và phạm vi thay đổi dependency. Kiểm tra lại license/package graph khi thêm hoặc thay dependency.
2. Diff các extension point đang dùng: membership policy/session bridge, Row/converter, ServiceEndpoint/binding/UoW, permission, token validation và refresh/revocation behavior.
3. Áp dụng thay đổi trong mã ứng dụng; giữ NuGet nguyên bản và xác nhận số patch core bằng 0. Nếu API extension đổi, sửa adapter tại biên tương ứng.
4. Restore/build ở runtime được pin; chạy integration với SQL Server thật và migration từ schema đang được hỗ trợ, không chỉ database trắng.
5. So sánh OpenAPI, wire snapshots và status/header. Sinh/compile SDK để phát hiện drift, rồi chạy cả client cũ trong cửa sổ hỗ trợ và client mới.
6. Phát hành token trước upgrade, nâng host, rồi kiểm tra token còn hợp lệ, token bị thu hồi, refresh rotation, absolute deadline, restart và key rollover.
7. Chọn phương án rollout/rollback phù hợp với schema. Dùng thay đổi schema tương thích theo giai đoạn khi cần giữ binary cũ; không hứa rollback binary nếu migration đã phá tương thích.
8. Lưu evidence, cập nhật contract/ADR/runbook và chỉ đánh dấu compatible khi các tiêu chí bắt buộc đạt.

Một package patch vẫn có thể ảnh hưởng serializer, generated client, middleware hoặc logic thu hồi. Ngược lại, đổi version backend không tự buộc frontend redeploy nếu contract còn tương thích. Quyết định release dựa vào bằng chứng, không chỉ SemVer của dependency.

## 12. Kiểm chứng và CI hiện có

[Workflow `Bootstrap and authentication proofs`](../../.github/workflows/bootstrap.yml) đã tồn tại và chạy cho pull request cùng push vào `main`. Workflow dùng Ubuntu 24.04, SDK/Node đã pin và SQL Server 2022 CU27-GDR1: pull theo registry digest cố định, xác nhận repository digest và platform, chạy reference đã kiểm với `--pull=never`; artifact giữ digest và version thực tế. Xem [SQL thật và image provenance](bootstrap.md#kiểm-thử-với-sql-thật). Các bước hiện hành gồm:

| Phạm vi | Bước trong workflow | Giới hạn của bằng chứng |
| --- | --- | --- |
| Host/package | Locked restore, build solution, publish framework-dependent host và manifest | Build/publish không thay proof process restart hoặc rollout tại đích |
| Contract | Xuất OpenAPI từ host, so byte với snapshot, kiểm generated SDK và contract tooling; PR so contract với base SHA | Bằng chứng thuộc source đã checkout; thay snapshot không tự xác nhận compatibility |
| Clients | Test SDK TypeScript/.NET, build web/.NET probe, test web | Không chạy Chrome E2E hay Windows DPAPI trong workflow Linux này |
| SQL regression | Chạy suite integration/TestServer với SQL Server thật | Restore explicit được tách khỏi suite mặc định; báo số skip đúng theo run |
| Artifacts | Lưu log/contract/package manifest và host publish; retention 14 ngày | Kiểm run status và artifact availability thực tế; không coi artifact đã hết hạn là còn truy xuất được |

Kết quả lịch sử đã đọc nằm trong [milestone 04](../evidence/SAPI-04/closeout.md), gồm [Main run #47477817573](https://github.com/chung6a8m/serenity-api/actions/runs/47477817573) trên `72c6fe602227439c97ca7d156823b28f1a5d0d17`. [Hồ sơ phục hồi CI SAPI-05–07F](../evidence/SAPI-05-07/ci-recovery.md) ghi kết quả PR #32 và Main push #47545388352 tại `74ac9e67` (SUCCESS, 281 SQL PASS, 0 FAIL, 1 explicit skip; raw bootstrap/host đã đối chiếu). Kết quả của source hiện tại phải đọc ở [Actions](https://github.com/chung6a8m/serenity-api/actions) theo đúng full SHA và attempt. Workflow tồn tại, nhánh đã merge hoặc một run trước thành công đều không xác nhận HEAD mới PASS. Phân biệt CI_VERIFIED với protected CI theo [evidence policy](../verification/evidence-policy.md#final-head-và-tích-hợp).

Các proof Chrome/CLI DPAPI, thay tiến trình Kestrel, key rollover, SQL restore explicit, hai-binary upgrade/rollback và mutation được ghi ở hồ sơ local tương ứng. Chúng giữ LOCAL_VERIFIED và các giới hạn đã công bố; không đổi thành CI_VERIFIED khi suite regression Linux đạt. Hai nhánh mutant username/CSRF riêng còn NOT_VERIFIED theo [acceptance matrix](../verification/acceptance-matrix.md#11-mutation-có-mục-tiêu-để-đánh-giá-sức-mạnh-kiểm-chứng); regression âm thông thường có kết quả riêng.

Thay đổi chỉ tài liệu kiểm diff, links, encoding/newlines và tính nhất quán với source/evidence. Thay đổi auth/security/transaction cần regression hành vi và SQL thật theo phạm vi ảnh hưởng. Database in-memory/SQLite không thay proof SQL Server về locking, transaction, migration hay cạnh tranh refresh. Mỗi hồ sơ giữ command, môi trường, SHA, fail/skip và giới hạn; không nới oracle để làm kết quả xanh.

## 13. Quyết định còn phải chốt

Các lựa chọn sau **đã được chốt cho baseline**, không còn là câu hỏi mở: SDK/tool/package pins và seed provenance; một database `Default` chia `dbo`/`auth`; FluentMigrator trước EF Core qua `--migrate`; publish có manifest; persistent token keys và DP ring; offline invalidation sau restore cùng runbook reconciliation. Nguồn triển khai và evidence ở các mục 2, 6, 7, 10 và [closeout SAPI-00–04](../evidence/SAPI-00-04/closeout.md). Evidence vẫn chỉ áp dụng cho SHA và môi trường được ghi nhận.

Các quyết định/kiểm chứng còn lại phụ thuộc nhu cầu sản phẩm và môi trường đích:

- Nhà cung cấp, OS/distro, database version/edition/license, TLS/domain và topology một hay nhiều instance; một host vẫn là baseline đã thử.
- Xác nhận trust, host allowlist và login quota trên proxy/hop thực tế trước khi mở login qua ingress. [Proof một hop trên laptop](../evidence/ingress-login-quota/closeout.md)
- Identity/ACL thực cho migration, runtime, PFX, DP ring, backup và log sink; bootstrap tài khoản/quyền và cách cấp bí mật ở môi trường đích.
- RPO/RTO, lịch/retention backup, key/token tombstones và audit; diễn tập recovery tại đích, người sở hữu cảnh báo và quy trình xử lý sự cố.
- Giới hạn tải, rate limit, timeout và nhu cầu load/soak; multi-host cần proof riêng cho shared keys, migration, invalidation và worker.
- Client registrations/callbacks sản phẩm, cửa sổ hỗ trợ client cũ và compatibility theo từng release. Managed profile hiện có một public web client; web + native managed đồng thời cần mở rộng và kiểm chứng registration, không suy ra từ hai Development probes.
- Mở file/upload/export/admin hoặc retry mutation chỉ khi có increment chức năng: bổ sung quyền bản ghi, storage/retention hay idempotency/outcome contract và bằng chứng tương ứng.

[Backlog bàn giao](sapi-04b-handoff.md#backlog-kỹ-thuật) còn theo dõi native SQL/Kestrel `503` và refresh mất ACK. Các mục tại đích không mở lại các quyết định baseline đã chốt và không ngăn phát triển nghiệp vụ trên môi trường synthetic; chúng cần hoàn tất trước khi phát hành capability hoặc topology liên quan.

## Nguồn tham chiếu

[serenity-source]: https://github.com/serenity-is/Serenity/tree/96f7432b8a8616bc545c010dcc47346d38a6c21b
[serenity-license]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/LICENSE.md
[serenity-readme]: https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/README.md
[openiddict-source]: https://github.com/openiddict/openiddict-core/tree/101aeb482264eed64c1b4b34bf8be11a50ff826b
[oidc-ef]: https://documentation.openiddict.com/integrations/entity-framework-core.html
[oidc-keys]: https://documentation.openiddict.com/configuration/encryption-and-signing-credentials.html
[oidc-aspnet]: https://documentation.openiddict.com/integrations/aspnet-core.html
[data-protection]: https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-10.0
[linux-hosting]: https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/linux-nginx?view=aspnetcore-10.0

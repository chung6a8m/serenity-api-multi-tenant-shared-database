# Kế hoạch kiểm chứng ingress, forwarded headers và login quota

> Khi được giao thực thi, dùng `superpowers:executing-plans` theo thứ tự các task. Kế hoạch được lập trên `main` tại `71e4247c191d6eff698ec0197c2ce989fe7dde41` ngày 05/12/2026 ICT. Ingress giữ `NOT_VERIFIED` tại mốc lập kế hoạch. Kết quả hai lượt thực thi đạt `LOCAL_VERIFIED`. [Closeout](../../evidence/ingress-login-quota/closeout.md)

**Mục tiêu** — Trên laptop, chứng minh một reverse proxy HTTPS chuyển đúng scheme, authority và địa chỉ nguồn vào managed Kestrel. Hai nguồn TCP thật phải có quota đăng nhập độc lập. Chỉ proxy đã cấu hình được cung cấp forwarded metadata cho host.

**Thiết kế** — Một tiến trình reverse proxy Node HTTPS riêng nhận từ hai nguồn IPv4 loopback. TLS kết thúc ở proxy. Chặng upstream dùng một socket có địa chỉ nguồn proxy riêng, nối tới HTTP Kestrel chỉ bind loopback. Host dùng Forwarded Headers Middleware của ASP.NET Core với allowlist chính xác và một hop. Proof sử dụng Chrome, các HTTP client có bind nguồn TCP và SQL Server synthetic thật.

**Nền tảng** — Windows x64, .NET theo [global.json](../../../global.json), Node/Chrome/playwright-core theo [bootstrap](../../operations/bootstrap.md), HTTPS dev certificate được tin cậy, SQL Server qua Windows Integrated Security. Dùng [runner managed hiện có](../../../scripts/managed-client-host-proof.mjs) cho provision/reconcile và vòng đời database. Dùng [Native proxy proof](../../../scripts/native-refresh-fault-proxy.mjs) làm tham chiếu về vòng đời HTTPS loopback. Proxy ingress mới chỉ forward, không dùng cơ chế gây mất ACK.

**Phạm vi** — [Hướng dẫn ingress hiện tại](../../operations/deployment-and-upgrades.md#5-https-proxy-và-ranh-giới-webapi) · [Kiến trúc xác thực](../../decisions/ADR-002-authentication.md) · [Chính sách evidence](../../verification/evidence-policy.md)

## Rà soát backlog

| Hạng mục | Trạng thái và việc cần làm |
| --- | --- |
| Native 503 và mất ACK refresh | Đã có `LOCAL_VERIFIED` cho ca 503 do SQL offline và hai lượt mất ACK với Kestrel, SQL và DPAPI. Giữ nguyên hồ sơ. [05B](../../evidence/SAPI-05B/closeout.md) · [Native lost ACK](../../evidence/native-refresh-lost-ack/closeout.md) |
| Ingress và login quota | Host đã kiểm HTTPS và quota; `Program.cs` chưa đăng ký forwarded headers. SAPI-01A có bằng chứng quota theo IP kết nối trực tiếp và test riêng chuẩn hóa IPv4-mapped. Còn thiếu bằng chứng qua reverse proxy thật, host allowlist và tách bucket của hai nguồn. Đây là phạm vi kế hoạch. [Biên host](../../../src/SerenityApi.Web/Initialization/Program.cs) · [01A](../../evidence/SAPI-01A/closeout.md) · [Test throttle](../../../tests/SerenityApi.IntegrationTests/LoginSourceThrottleTests.cs) |
| Các mục còn lại | Topology đích, nhiều instance, TLS/retention/ACL ở môi trường thật, restore/RTO/RPO, source mutants username/CSRF riêng, file/export và idempotency khi mở rộng mutation. Giữ theo backlog hiện hành. [Bàn giao 04B](../../operations/sapi-04b-handoff.md#backlog-kỹ-thuật) · [Ma trận baseline](../../verification/acceptance-matrix.md) |

## Quyết định cho fixture

- Phân vai bốn địa chỉ bằng socket thật: một listener Kestrel, một nguồn upstream của proxy và hai nguồn client A/B. Dùng loopback IPv4 và cổng động. Preflight xác nhận OS bind được đủ địa chỉ và proxy thấy A, B khác nhau ở TCP peer, trong khi Kestrel thấy cùng một peer proxy. Nếu laptop không hỗ trợ các binding cần thiết, ghi blocker hoặc dùng cấu hình mạng cô lập trên cùng laptop đã được phê duyệt cho lượt thực thi. Header tự khai không thay thế nguồn TCP thật.
- Proxy kiểm tra authority HTTPS public khớp cấu hình, gồm cổng, rồi tạo đúng một bộ forwarded metadata từ peer socket, TLS listener và authority đã kiểm tra. Header liên quan do client cung cấp bị loại ở edge. Kestrel dùng opt-in riêng, tin đúng địa chỉ socket của proxy, bỏ các trust mặc định không dùng, cấu hình `ForwardLimit=1` và giới hạn forwarded host. Dùng kiểm tra authority tại edge cho cổng vì allowlist host của ASP.NET Core so hostname. Middleware chạy trước kiểm tra HTTPS, CORS và xác thực. Managed direct HTTPS tiếp tục chạy với cấu hình mặc định. [ASP.NET Core 10 proxy options](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0) · [Trust với proxy đã biết](https://learn.microsoft.com/en-us/dotnet/core/compatibility/aspnet-core/8.0/forwarded-headers-unknown-proxies)
- Giữ nguyên policy hiện tại. `LoginSourceThrottle` cấp 300 lượt POST trong 30 phút theo địa chỉ nguồn. `BrowserAuthenticationController` kiểm quota nguồn trước password validator và dùng HTML `401` chung khi từ chối. Giới hạn tài khoản là một kiểm tra riêng. Dùng tài khoản synthetic và form/antiforgery thật. Không thêm public endpoint chẩn đoán. Nếu cần đo metadata nội bộ, chỉ ghi nhãn fixture `A`, `B`, `proxy`, scheme và kết quả khớp authority trong log kiểm thử của tiến trình cô lập. [Throttle](../../../src/SerenityApi.Web/Authentication/LoginSourceThrottle.cs) · [Login action](../../../src/SerenityApi.Web/Authentication/BrowserAuthenticationController.cs)

## Task 1 — Dựng topology một hop và chốt trust

**Files dự kiến** — Thêm `src/SerenityApi.Web/Initialization/IngressForwarding.cs` cho options/validation opt-in và nối vào [Program.cs](../../../src/SerenityApi.Web/Initialization/Program.cs). Tạo `scripts/ingress-reverse-proxy.mjs` cho proxy loopback và `scripts/ingress-login-quota-proof.mjs` cho orchestration. Tái dùng provision SQL, chứng chỉ và cleanup từ runner managed. Nếu cần tham số hóa runner, giới hạn thay đổi ở khởi động và dọn fixture.

- [x] Preflight trên source HEAD sẽ chạy. Xác nhận TLS trust cho Chrome và HTTP driver, socket binding thực, SQL Ready, một-hop topology và Kestrel không bind NIC public. Ghi phiên bản runtime/proxy. Giữ một lượt managed direct HTTPS làm đối chứng khi ingress opt-in tắt.
- [x] Chạy đối chứng RED với proxy đúng cấu hình và host chưa áp dụng forwarded headers. Public HTTPS qua upstream HTTP phải vấp HTTPS gate, trong khi direct HTTPS baseline còn hoạt động. Lưu mã trạng thái và mô tả stage, không lưu URL có query OAuth.
- [x] Cấu hình middleware, đặt allowlist và số hop ở opt-in. Kiểm cấu hình thiếu hoặc không hợp lệ làm startup dừng rõ ràng. Chạy lại public HTTPS, readiness và direct HTTPS. Qua Chrome, hoàn tất PKCE và đọc `/me`; kiểm authority HTTPS public ở discovery/issuer và các endpoint OAuth, cookie login an toàn, token API được nhận và cùng request cookie-only nhận 401. Dùng callback đã đăng ký cho đúng loại client.
- [x] Kiểm biên trust trên fixture. Authority ngoài allowlist bị proxy từ chối trước khi forward. Header không đáng tin không đổi scheme, host hoặc nguồn được dùng. Direct HTTP đi từ peer ngoài allowlist phải bị HTTPS gate từ chối và không tạo phiên login. Dữ liệu hop thiếu hoặc không hợp lệ không được dùng để tạo HTTPS context. Đối chiếu bằng trạng thái, bộ đếm upstream và nhãn nguồn, không ghi nội dung request.

## Task 2 — Tách quota theo nguồn và kiểm đối chứng

**Files dự kiến** — Hoàn thiện `scripts/ingress-login-quota-proof.mjs`; dùng [LoginSourceThrottleTests.cs](../../../tests/SerenityApi.IntegrationTests/LoginSourceThrottleTests.cs) làm hồi quy normalization. Mỗi ca quota dùng một tiến trình host với bucket mới. Dùng phase Chrome riêng để không tiêu lượt của A hoặc B trước khi bắt đầu đếm.

- [x] Chạy bảng ranh giới của A với form hợp lệ và credential synthetic. Dùng các lượt không thành công đã định trước cho #1–299, rồi credential đúng của fixture dành riêng cho các điểm oracle. Lượt #300 của A thành công. Lượt #301 của A với credential đúng nhận `401` chung, không cấp cookie auth và SQL không thêm `BrowserLoginSessions`. Không dùng hết quota tài khoản của các account kiểm tra.
- [x] Khi A đã hết lượt, B đăng nhập thành công qua cùng listener proxy. Kiểm cookie và SQL thêm đúng một browser login cho lần B. Kiểm A vẫn bị giới hạn khi request chứa metadata nguồn không đáng tin. Kiểm B vẫn được tính vào B khi metadata không đáng tin mâu thuẫn với socket B.
- [x] Kiểm riêng quota tài khoản giữ nguyên giữa A và B trên host mới. Cùng một account synthetic hết quota tài khoản vẫn bị từ chối khi đổi nguồn. Một account khác vẫn đăng nhập được từ B. Dùng cookie và SQL state để phân biệt thành công với HTTP 401 chung, không đổi status hoặc hạ ngưỡng để dễ thử.
- [x] Gửi một POST thiếu antiforgery trong ca riêng, xác nhận bị từ chối và không tạo phiên. Kiểm lại hợp đồng cookie/bearer của Task 1. Giữ mọi chuỗi quota trong cùng cửa sổ 30 phút, đếm request ở proxy và host, dừng nếu mất kết nối hoặc đi sai bucket. Không replay login POST để bù bộ đếm.

## Task 3 — Chạy lặp và ghi bằng chứng local

- [x] Chạy locked restore/build, targeted `LoginSourceThrottleTests` và regression managed đã có. Entry point mới cho lượt thực thi là `node scripts/ingress-login-quota-proof.mjs <đường-dẫn-playwright-core>`. Chạy hai lượt tuần tự với SQL, cổng, cookie và bucket mới. Lượt thứ hai đổi vai A/B để loại phụ thuộc vào địa chỉ cố định.
- [x] Mỗi receipt ghi SHA nguồn, phiên bản, topology một hop, mốc ICT, người quan sát, số lượt, status, nhãn nguồn, số browser-login rows và kết quả dọn fixture. Giữ raw credentials, token, cookie, antiforgery và query OAuth ngoài log. Lưu receipt đã lọc và SHA-256 trong closeout theo evidence policy.
- [x] Ghi `LOCAL_VERIFIED` khi hai lượt qua đầy đủ HTTPS/PKCE, trust/allowlist và ngưỡng A/B. Nếu thiếu topology trên laptop, ghi `BLOCKED` ở ca liên quan. Nếu oracle sai với dependency hoạt động, ghi FAIL, giữ receipt và phân tích trước khi sửa. Cập nhật readiness mục ingress và backlog bàn giao theo bằng chứng thực tế. Phạm vi nghiệm thu local chỉ gồm proxy đã chạy và một host. CI, production ingress, multi-hop và quota nhiều instance cần bằng chứng riêng.

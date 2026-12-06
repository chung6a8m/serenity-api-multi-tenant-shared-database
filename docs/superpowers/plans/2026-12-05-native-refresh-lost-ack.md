# Kế hoạch kiểm chứng mất ACK refresh Native

> Khi được giao thực thi, dùng `superpowers:executing-plans` theo thứ tự các task. Kết quả thực thi ở [closeout](../../evidence/native-refresh-lost-ack/closeout.md).

**Mục tiêu** — Chứng minh CLI Native trên Windows xử lý đúng khi SQL Server đã commit refresh rotation nhưng tiến trình CLI mất toàn bộ phản hồi từ Kestrel.

**Thiết kế** — Chạy managed Kestrel và Native CLI thật với account synthetic, database SQL Server riêng và vault DPAPI CurrentUser riêng. Một proxy HTTPS loopback của harness ngắt đúng một phản hồi refresh sau khi nhận HTTP 200 đầy đủ từ Kestrel. Đếm request ở proxy, đọc trạng thái commit bằng kết nối SQL riêng và quan sát vault trước/sau khi mở lại CLI.

**Nền tảng** — Windows x64, .NET theo [global.json](../../../global.json), Node theo [bootstrap](../../operations/bootstrap.md), Chrome với playwright-core 1.57.0, HTTPS được tin cậy, SQL Server thật qua Windows Integrated Security, OpenSSL và sqlcmd.

**Mốc rà soát** — `75c31caba9517988be0d36e6039500424a196f52` trên `main`, ngày 05/12/2026 ICT. Ca này ở mức `NOT_VERIFIED` tại mốc rà soát và đạt `LOCAL_VERIFIED` sau hai lượt trên laptop. [Chính sách refresh](../../security/authentication-lifecycle.md) · [ACC-MCLIENT-010 và closeout](../../evidence/SAPI-05/closeout.md#sapi-05--managed-clients-và-sdk-login)

## Backlog sau SAPI-07

| Hạng mục | Bằng chứng hiện có và phần còn lại |
| --- | --- |
| Native 503 từ SQL/Kestrel | SAPI-05B đã kiểm chứng local với database offline thật. Tái sử dụng kết quả đó để phân biệt HTTP 503 nhận được với mất phản hồi. [05B](../../evidence/SAPI-05B/closeout.md) |
| Native mất ACK refresh | TLS fixture đã chứng minh client loại refresh credential cũ. Warehouse proof đã kiểm resume cùng family và lease DPAPI qua process. Browser Web còn có proof commit SQL khi mất refresh ACK. Còn thiếu một lượt kết hợp Native CLI, DPAPI, Kestrel thật và commit SQL thật. [Native fixture](../../../tests/SerenityApi.SdkTests/NativeProbeTests.cs) · [Warehouse proof](../../../scripts/contract-client-proof.mjs) · [05B](../../evidence/SAPI-05B/closeout.md) |
| Backlog ngoài ca này | Source mutants username/CSRF, trust forwarded headers/login quota tại ingress thật, restore/RTO/RPO/topology đích, file/export và idempotency của write khi mở rộng surface. [Closeout SAPI-05–07](../../evidence/SAPI-05-07/closeout.md) · [Backlog bàn giao](../../operations/sapi-04b-handoff.md#backlog-kỹ-thuật) |

## Ranh giới và quyết định

- Thực thi trên checkout hiện tại, không tạo worktree. Dùng database, cổng loopback, certificate và vault synthetic riêng. Ghi nhận source HEAD và phiên bản thực tế của laptop khi chạy. Dùng environment và pipe riêng cho credential. Receipt chỉ ghi trạng thái, bộ đếm, generation và định danh family được băm. [Evidence policy](../../verification/evidence-policy.md)
- Dùng proxy HTTPS bên ngoài tiến trình thay cho HTTP handler giả lập. Cách này giữ nguyên đường gửi request của CLI và tạo lỗi kết nối thật. Giữ nguyên public HTTPS authority/Host từ Chrome và CLI qua Kestrel, giữ trust TLS ở cả hai chặng và kiểm tra issuer/PKCE bằng lượt đối chứng. Socket downstream đóng trước khi chuyển status, headers hoặc body. Proxy chỉ ngắt một `POST /connect/token` với `grant_type=refresh_token` của managed Native client đã đăng ký. Các request kế tiếp phải đi đúng đường và vẫn được đếm.
- Dùng `warehouse` mode của CLI để đi qua vault thực. Bật private browser pipe và chỉ định thư mục tuyệt đối bằng `SAPI_PROBE_TOKEN_DIRECTORY`. Giữ `SAPI_PROBE_MEMORY_ONLY` ở trạng thái tắt. Giữ nguyên retry, timeout, expiry, leeway và lock. Đọc metadata vault dưới đúng Windows user và không giải mã hoặc ghi lại credential để làm evidence. [Native CLI](../../../clients/dotnet-probe/README.md) · [DPAPI store](../../../clients/dotnet-probe/WindowsRefreshTokenStore.cs)

## Oracle nghiệm thu

| Tình huống | Điều kiện đạt |
| --- | --- |
| Đối chứng qua proxy | Fresh PKCE với ephemeral loopback, `/me` thành công và vault có một `.subject` cùng một `.dpapi`. Thoát CLI và mở tiến trình mới với cùng authority/client/vault. CLI báo `Stored session resumed.`, đúng một refresh đi qua và generation tăng một trên cùng family. |
| Mất ACK trong lệnh `refresh` | Proxy nhận đúng một request, Kestrel trả 200, proxy chuyển 0 byte HTTP response cho CLI. Kết nối SQL khác thấy cùng family tăng từ `g` lên `g+1`, thêm một refresh entry redeemed và một successor valid so với snapshot trước. Đếm theo đúng `AuthorizationId` và loại refresh entry. Native CLI báo cần đăng nhập lại. Không có lượt refresh bổ sung khi chạy thêm `refresh` và `list`. CLI gọi `/me` khi xác minh lại subject sau PKCE. |
| Vault và restart sau mất ACK | Tại lúc proxy nhận request, file subject/DPAPI của phiên cũ đã bị xóa. Sau lỗi và sau `exit`, chúng vẫn vắng mặt, gồm các file `.replacement`. File `.lock` có thể còn. Tiến trình sau mở được vault, bắt đầu browser PKCE mà không gửi refresh và không báo resume. Sau đăng nhập, `/me` xác nhận đúng subject và SQL cho thấy một family mới. Family cũ giữ `g+1` qua các bước này. |
| Mất ACK ngay lúc resume | Dùng vault/family mới, arm proxy trước khi khởi động CLI có vault hợp lệ. Lượt resume chỉ gửi một refresh, SQL tăng đúng một generation. CLI đi vào PKCE sau lỗi, vault cũ hết khả dụng và `/me` thành công sau đăng nhập. |
| Đối chứng ngắt trước khi gửi upstream | Với vault/family khác, ghi một request downstream, không gửi nó tới Kestrel và đóng kết nối. CLI vẫn yêu cầu đăng nhập lại, vault mất khả năng resume. SQL generation và số entry của family giữ nguyên. Ca này kiểm oracle phân biệt mất phản hồi có commit với request chưa đến host. |

Dùng tài khoản và database cô lập để có một family mục tiêu trước mỗi lần gây lỗi. Ghim family ID trước khi refresh và không cộng generation theo cả client. Chụp snapshot SQL đúng sau lỗi, trước khi cho Chrome hoàn tất login mới. `RevokedAt` có thể vẫn rỗng sau commit rotation. Kết quả cần chứng minh client đã bỏ phiên mơ hồ, không suy ra family đã bị thu hồi phía server.

## Task 1 — Harness loopback và đối chứng

**Files dự kiến** — Mở rộng [managed host runner](../../../scripts/managed-client-host-proof.mjs) với mode `--native-refresh-lost-ack`. Tạo `scripts/native-refresh-fault-proxy.mjs` cho proxy một lần. Tái sử dụng cách điều khiển Chrome và private browser pipe của [managed probe driver](../../../clients/web-probe/prove-managed.mjs) và thao tác vault trong [Warehouse proof](../../../scripts/contract-client-proof.mjs).

- [x] Chạy proxy pass-through trên HTTPS loopback với upstream Kestrel riêng. Dùng `Host` của authority công khai synthetic khi forward. Với lỗi issuer, TLS hoặc Host, dừng ở preflight và sửa harness trước khi arm fault.
- [x] Triển khai interface nội bộ của proxy gồm pass-through mặc định và arm theo `clientId` với `drop-before-forward` hoặc `drop-after-200`. Receipt trả số refresh request nhận, số forward, status upstream, số byte HTTP trả về downstream và lý do drop. Nếu arm rồi upstream trả khác 200 hoặc stream lỗi, đánh dấu lượt lỗi và giữ mã trạng thái thực.
- [x] Khởi tạo fixture và chạy đối chứng pass-through. Tái mở CLI với vault thật, xác nhận lease đã được nhả, đúng subject và rotation trên cùng family. Giữ riêng dữ liệu lượt đối chứng làm baseline.

## Task 2 — Fault, SQL oracle và kiểm vault

**Files dự kiến** — Tạo `scripts/native-refresh-lost-ack-proof.mjs` để điều khiển CLI, snapshot SQL và kiểm vault. Dùng các bảng `auth.TokenFamilies` và `auth.OpenIddictTokens` theo [Warehouse proof](../../../scripts/contract-client-proof.mjs). Đường thực thi liên quan là [RotateAsync](../../../clients/dotnet-probe/NativeAuthorization.cs) và [WarehouseConsole](../../../clients/dotnet-probe/WarehouseConsole.cs).

- [x] Trước từng case, ghi snapshot theo một family đã nhận diện bằng subject/client. Lấy các lần đếm và trạng thái cần thiết cho bảng oracle. Ghim snapshot trước khi arm proxy.
- [x] Chạy ca mất ACK trong `refresh`, giữ CLI và browser ở điểm kiểm tra để xác nhận vault, số request, SQL đã commit và trạng thái cần đăng nhập lại. Gửi lệnh `refresh` và `me` sau lỗi rồi đối chiếu bộ đếm lần nữa.
- [x] Mở lại CLI với cùng vault và chặn driver ở sự kiện bắt đầu PKCE. Chụp snapshot SQL và chứng minh zero refresh trước khi hoàn tất browser login. Sau login, đối chiếu `/me`, file vault mới và family mới. Chạy riêng ca ngắt lúc resume và ngắt trước forward theo cùng oracle.
- [x] Đối chứng âm cho chính harness. Đưa kết quả ngắt trước forward vào oracle sau commit và xác nhận nó bị từ chối. Thử với arm không khớp client để xác nhận lượt trả 200 bình thường không đạt oracle mất ACK. Không chủ động gửi lại credential cũ để tạo đối chứng.
- [x] Nếu một oracle thất bại, giữ trạng thái FAIL và xác định phần trách nhiệm giữa proxy, SQL, CLI và vault bằng receipt đã lọc. Chỉ mở thay đổi mã ứng dụng nếu proof tái hiện lỗi sản phẩm và phạm vi sửa được giao.

## Task 3 — Chạy trên laptop và ghi hồ sơ

- [x] Chuẩn bị Windows, Chrome, SQL loopback Integrated Security, cert HTTPS đã trust, Playwright và cổng loopback trống. Xác nhận vault temp và database đều thuộc fixture, rồi ghi OS, .NET SDK/runtime, Node, Chrome, SQL Server, thời điểm ICT và HEAD thực tế.
- [x] Chạy build, Native SDK fixture hiện có, và entry point mới của Task 1 từ checkout hiện tại. Các lệnh dưới đây dành cho lượt thực thi.

```powershell
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-restore --no-build -- --filter-class '*NativeProbeTests'
$sapiPlaywright = Join-Path $env:TEMP 'sapi-00b-playwright/node_modules/playwright-core'
node scripts/managed-client-host-proof.mjs $sapiPlaywright --native-refresh-lost-ack
```

- [x] Lặp lại proof với database, vault và family mới. Cả hai lượt phải có đối chứng pass-through, cả hai điểm mất ACK sau commit và đối chứng trước forward. Dọn tiến trình, SQL synthetic và vault sau lượt chạy.
- [x] Lưu receipt đã lọc dưới `artifacts/` và ghi báo cáo Markdown với lệnh, expected/actual, full SHA và giới hạn. Chỉ cập nhật dòng mất ACK Native trong [SAPI-05](../../evidence/SAPI-05/closeout.md) và [closeout tổng](../../evidence/SAPI-05-07/closeout.md) lên `LOCAL_VERIFIED` khi đủ các oracle. Thiếu Windows/DPAPI, Kestrel hoặc SQL thật thì ghi `BLOCKED` kèm điều kiện còn thiếu. Giữ GitHub CI `NOT_VERIFIED` nếu không có run CI tương ứng.

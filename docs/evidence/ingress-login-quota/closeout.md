# Closeout — Ingress, forwarded headers và login quota

[PR #30](https://github.com/chung6a8m/serenity-api/pull/30) đã merge vào `main` tại [`721e8e1`](https://github.com/chung6a8m/serenity-api/commit/721e8e1edfca400aaeb0d68a1a826a1d21bb4a91). Cây Git của commit tích hợp khớp với cây của HEAD PR `8b862e5dc8ddeb478751071a534bf396d023b185`.

`LOCAL_VERIFIED` cho hai lượt ngày 05/12/2026 ICT trên source `21a14b9e5c8591a02cf7784f495c8697ceab20df`. Môi trường là Windows x64 10.0.26300, .NET SDK 10.0.404/runtime 10.0.15, Node 26.13.1, Chrome 158.0.8127.108, playwright-core 1.57.0 và SQL Server 14.0.2150.2 qua Windows Integrated Security. [Kế hoạch](../../superpowers/plans/2026-12-05-ingress-forwarded-headers-login-quota.md)

Một tiến trình Node kết thúc TLS và chuyển tiếp HTTP sang managed Kestrel, cả hai chỉ bind loopback. Proxy dùng socket upstream có nguồn riêng. Hai client bind hai địa chỉ IPv4 TCP khác nhau, qua cùng listener proxy. Lượt thứ hai đổi vai A/B. Mỗi lượt tạo SQL fixture mới, khởi động lại host giữa các ca quota để có bucket riêng và dọn database cùng thư mục tạm sau khi chạy.

## Kết quả

| Ca | Kết quả mong đợi và quan sát |
| --- | --- |
| HTTPS through proxy | Trước cấu hình forwarded headers, direct HTTPS vẫn mở được login, còn public HTTPS qua upstream HTTP trả 400. Sau khi bật cấu hình hợp lệ, ingress login và readiness trả 200. Startup từ chối proxy IP thiếu, public origin dùng HTTP hoặc forwarding tự động đồng thời. |
| Public authority và PKCE | Discovery công bố issuer và endpoint trên authority HTTPS public. Chrome login và hoàn tất PKCE. Cookie xác thực có Secure và HttpOnly. Bearer đọc `/me` đúng subject, request chỉ dùng cookie nhận 401. |
| Trust và allowlist | Authority ngoài allowlist bị chặn tại proxy, 0 request upstream. Sáu ca backend bị từ chối 400, gồm login POST trực tiếp từ peer ngoài allowlist và các trường hợp thiếu, sai hoặc nhiều hop metadata. SQL không thêm browser session. |
| Quota TCP nguồn | A dùng hết 300 lượt trong cửa sổ, lượt 300 nhận 200 và lượt 301 nhận 401. Metadata không đáng tin không đổi bucket A. Cùng credential đăng nhập được từ B với 200 qua cùng proxy. Proxy nhận đúng 303 login POST tới Kestrel và SQL tăng đúng hai browser sessions. |
| Quota theo tài khoản | Đối chứng chứng minh tài khoản dùng chung đăng nhập được từ B. Sau 50 lần sai từ A ở host mới, credential đúng của cùng tài khoản nhận 401 từ B. Tài khoản khác qua B nhận 200. SQL chỉ thêm phiên của tài khoản đối chứng thành công trong phase quota. |
| CSRF | Login POST thiếu antiforgery nhận 400 và SQL không tạo browser session. |

Review nguồn độc lập đã phát hiện thiếu đối chứng credential trước ca quota tài khoản. Hai lượt cuối đã thêm đối chứng cùng credential và đối chiếu SQL trước/sau. [Mã cấu hình](../../../src/SerenityApi.Web/Initialization/IngressForwarding.cs) · [Runner](../../../scripts/ingress-login-quota-proof.mjs)

## Tái lập và receipt

```powershell
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-class '*LoginSourceThrottleTests'
$sapiPlaywright = Join-Path $env:TEMP 'sapi-00b-playwright/node_modules/playwright-core'
node scripts/ingress-login-quota-proof.mjs $sapiPlaywright
node scripts/ingress-login-quota-proof.mjs $sapiPlaywright --swap-sources
node scripts/managed-client-proof.mjs $sapiPlaywright
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build
```

Locked restore/build đạt, 0 warnings/errors. Targeted throttle đạt 1/1. Suite tích hợp SQL đạt 240 PASS, 0 FAIL. Ca restore explicit được lọc khỏi lượt mặc định. Managed direct HTTPS regression đạt, gồm Web và Native PKCE, refresh và Native HTTP 503 khi SQL offline. Receipt đã lọc tại `artifacts/` trên laptop.

| Receipt | Bắt đầu, ICT | SHA-256 |
| --- | --- | --- |
| `ingress-final-1.jsonl` | 21:11:13 | `70fce11a0e8a601c517bbab2db0391164f03346941272474d44fbf4aae56d0ac` |
| `ingress-final-2.jsonl` | 21:11:39 | `9f4a5b501c7561ae7597aee62112610dbd02b66d85ce5e3705e619dab8d2e112` |

Bằng chứng áp dụng cho một trusted proxy và một Kestrel trên laptop. Topology production, chuỗi nhiều proxy và quota giữa nhiều instance cần kiểm chứng riêng. GitHub CI giữ `NOT_VERIFIED`. [Evidence policy](../../verification/evidence-policy.md)

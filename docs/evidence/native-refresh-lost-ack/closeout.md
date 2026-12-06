# Closeout — Mất ACK refresh Native

[PR #29](https://github.com/chung6a8m/serenity-api/pull/29) đã merge vào `main` tại [`749c930`](https://github.com/chung6a8m/serenity-api/commit/749c930041ed0a03b1a8a1208d9f29f02ec26e34). Cây Git của commit tích hợp khớp với cây của HEAD PR `256cb6f164845ada685d7d08ba978dff6649d6e2`.

`LOCAL_VERIFIED` cho ca mất ACK refresh Native của ACC-MCLIENT-010. Hai lượt độc lập ngày 05/12/2026 ICT chạy source `e313f5f3536fbcffd3bdb58b376c64fb2837e397`. Windows x64 10.0.26300, .NET SDK 10.0.404 và runtime 10.0.15, Node 26.13.1, Chrome 158.0.8127.108, playwright-core 1.57.0 và SQL Server 14.0.2150.2 qua Windows Integrated Security. Managed Kestrel và proxy HTTPS bind loopback. Mỗi lượt dùng SQL database riêng và các thư mục vault DPAPI CurrentUser riêng cho từng ca. [Kế hoạch](../../superpowers/plans/2026-12-05-native-refresh-lost-ack.md)

## Kết quả trên laptop

| Ca | Kết quả trong cả hai lượt |
| --- | --- |
| Proxy pass-through và resume | CLI mới báo `Stored session resumed.`, xác nhận cùng subject qua `/me`. Một refresh được chuyển tiếp, Kestrel trả 200, family giữ nguyên ID và đổi generation từ 0 lên 1. |
| Fault arm sai client | Refresh chạy bình thường và phản hồi được chuyển tới CLI. Kiểm tra mất ACK từ chối kết quả đó dù SQL ghi một rotation. |
| Mất ACK khi chạy `refresh` | Proxy nhận đúng một request và nhận HTTP 200 đầy đủ từ Kestrel. CLI nhận 0 byte phản hồi HTTP. SQL ghi generation 0 → 1, refresh entry 1 → 2, redeemed 0 → 1 và đúng một successor valid. Vault đã bỏ credential trước khi proxy nhận request. `refresh` và `list` sau lỗi đều yêu cầu đăng nhập lại và không gửi thêm refresh. Sau `exit`, tiến trình mới bắt đầu PKCE mà không refresh qua vault. Đăng nhập xong tạo family mới. |
| Mất ACK khi resume lúc khởi động | Cùng các bộ đếm và chuyển trạng thái SQL như mất ACK lúc chạy `refresh`. CLI chuyển sang PKCE, không tiếp tục dùng vault cũ và không gửi lượt refresh thứ hai. Đăng nhập xong tạo family mới. |
| Ngắt trước khi chuyển tiếp | Proxy nhận một request và không chuyển tới Kestrel. Generation giữ 0, entry giữ 1, redeemed giữ 0. Kiểm tra commit từ chối lượt này. CLI bỏ phiên trong vault và cần PKCE khi chạy lại. |

Sau đăng nhập lại, hai ca mất ACK giữ nguyên generation 1 và số refresh entry của family cũ. Family cũ vẫn chưa bị đánh dấu revoke trong snapshot kiểm chứng. Đường `list` là lệnh kiểm tra signed-in của CLI; chính quá trình sign-in/resume gọi `/me` để xác nhận subject. Không chủ động phát lại refresh credential cũ.

## Tái lập và bằng chứng

```powershell
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-restore --no-build -- --filter-class '*NativeProbeTests'
$sapiPlaywright = Join-Path $env:TEMP 'sapi-00b-playwright/node_modules/playwright-core'
node scripts/managed-client-host-proof.mjs $sapiPlaywright --native-refresh-lost-ack
```

Locked restore và build thành công, 0 warnings/errors. Native SDK fixture 4 PASS. Lượt regression `node scripts/managed-client-proof.mjs $sapiPlaywright` cũng PASS, gồm Native 503 khi SQL offline. Mỗi lượt chạy qua đủ năm ca. Sau hai lượt, đối chiếu SQL database và thư mục tạm trước/sau xác nhận đã dọn fixture. Receipt JSONL ở `artifacts/` trên laptop và chỉ chứa bộ đếm, status, SHA nguồn và hash của ID family.

| Receipt | Bắt đầu, ICT | SHA-256 |
| --- | --- | --- |
| `native-refresh-lost-ack-run-1.jsonl` | 20:34:43 | `383c5efe01188a827861e68646042df5b62e455382ef78a7b3f470d9b05d19c2` |
| `native-refresh-lost-ack-run-2.jsonl` | 20:35:43 | `f5fe59d4556ed998644d0604094483b1595c4a03145cdd2cd8f122bb8d25b08e` |

Review tĩnh độc lập không phát hiện lỗi nghiêm trọng hoặc quan trọng. Hai giới hạn của harness là graceful exit chưa có deadline riêng và lỗi khi DROP database có thể làm bước dọn thư mục tạm bị bỏ qua. Cả hai lượt chạy thực tế đều kết thúc và dọn fixture. GitHub CI giữ `NOT_VERIFIED`. Phạm vi bằng chứng là laptop Windows, IPv4 loopback, một managed host và database synthetic. [Evidence policy](../../verification/evidence-policy.md)

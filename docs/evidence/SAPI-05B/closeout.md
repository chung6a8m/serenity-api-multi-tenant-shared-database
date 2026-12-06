# SAPI-05B — Managed SDK login

`LOCAL_VERIFIED` ngày 05/12/2026 ICT trên source `aaf62dc8261d56ee877d0bff69a5ef070eaffcb2`, nhánh `codex/managed-client-sdk`. Windows x64 10.0.26300, .NET SDK 10.0.404, runtime 10.0.15, Node 26.13.1, Chrome 158.0.8127.108 và SQL Server 14.0.2150.2 với Integrated Security. Các tiến trình thật dùng một managed Kestrel host và database synthetic. Driver Chrome nhận launch URI của .NET qua pipe riêng. Chế độ dùng thông thường mở system browser.

| Acceptance | Kết quả |
| --- | --- |
| ACC-MCLIENT-008 | Web và Native dùng ID/scope/callback cấu hình trên cùng managed host. Hai probe đăng nhập, đọc profile, refresh và logout. Native bind port động, callback sai state bị từ chối, listener đóng sau completion hoặc cancellation. |
| ACC-MCLIENT-009 | Gửi refresh của Native qua Web client bị từ chối. Cùng Native refresh credential vẫn rotate thành công tại đúng client. |
| ACC-MCLIENT-010 | Unit tests chứng minh partition khác nhau theo authority, client và subject. Windows DPAPI vault tiếp tục giữ lease độc quyền và resume qua process trong Warehouse regression. Browser drop response sau khi token endpoint trả 200, SQL refresh generation tăng đúng một lần và web probe yêu cầu đăng nhập lại. Native nhận HTTP 503 khi synthetic SQL database offline, bỏ credential refresh cũ và báo authority tạm thời không khả dụng. |

```powershell
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-restore --no-build
npm --prefix clients/typescript-sdk test
npm --prefix clients/web-probe test
node scripts/managed-client-proof.mjs (Join-Path $env:TEMP 'sapi-00b-playwright/node_modules/playwright-core')
node scripts/contract-client-proof.mjs --warehouse
```

.NET SDK 28/28, TypeScript 21/21, web probe 4/4. Managed runner và Warehouse regression đều trả exit 0. Trong lượt RED, SQL offline trả 500 do lỗi SQL nằm bên trong exception của EF. Sau khi thêm nhận diện inner exception, cả request protocol thực và native probe nhận được tình trạng HTTP 503. Kết quả local dùng IPv4 và Windows. Các OS khác chưa có runtime evidence cho vault. [Hướng dẫn chạy](../../contracts/client-integration.md#managed-clients)

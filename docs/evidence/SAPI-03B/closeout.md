# SAPI-03B — Hai client Warehouse độc lập

**VERIFIED · LOCAL_VERIFIED** trên `codex/sapi-03b`. Source kiểm chứng `4a4e43680219934ec662e05f060a95cc4c89ded2` dựa trên `d8f6114a1a80e62f77792e9514e2329c47c5300f`. Hồ sơ và roadmap được ghi trong commit Markdown riêng. [Phạm vi increment](../../roadmap/increments.md#sapi-03b--hai-client-sử-dụng-api-xuyên-suốt) · [Ma trận nghiệm thu](../../verification/acceptance-matrix.md#9-lát-cắt-warehouse-và-client-hoàn-chỉnh)

Cả hai client dùng OpenAPI **1.2.0**, SDK riêng và Authorization Code + PKCE. Web dùng TypeScript và mỗi tab giữ một family trong bộ nhớ. CLI .NET mở trình duyệt hệ thống, giữ access token trong bộ nhớ và dùng vault DPAPI CurrentUser trên Windows. Vault cấp một lease độc quyền cho một tiến trình theo authority. Nền tảng khác dùng family độc lập trong bộ nhớ. Số bản vá Serenity core là **0**. [Client web](../../../clients/web-probe/README.md) · [CLI .NET](../../../clients/dotnet-probe/README.md)

## Kết quả nghiệm thu

| Mã | Bằng chứng | Kết quả |
| --- | --- | --- |
| ACC-CLIENT-003 | Web và .NET build riêng. Cả hai qua Chrome/Kestrel/SQL thực hiện List theo trang, Retrieve, Create, Update, Delete, trùng Code và nhận 403 khi tài khoản reader thử ghi. Sparse Update giữ Note khi bỏ trường và xóa giá trị khi gửi null. CLI kiểm tra `Take` bị giới hạn ở 200, tham số âm trả 400, phiên bản cũ trả 409. Web và CLI đều kiểm tra reader không đọc được bản ghi riêng của writer. | PASS · LOCAL_VERIFIED |
| ACC-CLIENT-004 | Web điều chỉnh đồng hồ client để vượt ngưỡng refresh, rồi kiểm tra hai tab dùng chung cookie và mỗi family xoay đúng một lần. Phiên native Windows giữ lease độc quyền, tiếp tục cùng family sau khi khởi động CLI mới. SQL xác nhận số lần xoay và phản hồi refresh bị mất sau commit trong web. Kiểm thử native riêng dùng TLS loopback, hai request gần hết hạn và điểm chặn trước khi ngắt kết nối để chứng minh chỉ gửi refresh một lần, đồng thời xóa vault cũ. Web nhận 403 và 503 giả lập mà không gửi refresh. Sau khi mất refresh và đăng nhập lại, web thử lại `/me` thủ công, giữ bản nháp cùng subject và không phát lại mutation. | PASS · LOCAL_VERIFIED |
| ACC-CLIENT-005 | Web logout phiên hiện tại và CLI vẫn hoạt động. Web thu hồi family native, CLI nhận 401. Revoke-all làm tab khác mất quyền. Hai client dọn bản nháp khi đổi subject và trả thông báo chưa xác nhận thu hồi khi offline. Ca offline native dừng Kestrel trước khi gọi logout. Vault bị xóa khi nhận 401 và khi logout offline. | PASS · LOCAL_VERIFIED |
| ACC-CLIENT-006 | Browser đi qua login và consent thật. Kiểm tra S256, state sai ở cả hai client, URL web sạch sau callback và web storage trống sau khi hoàn tất. OAuth code được đổi bằng PKCE. DPAPI bảo vệ refresh trên đĩa và lease ngăn tiến trình thứ hai dùng cùng vault. Scope dùng authorization code OAuth, không xin `openid`, nên luồng này không phát ID token. | PASS · LOCAL_VERIFIED |

Phép thử mất ACK Create chuyển đúng một yêu cầu đến host, ngắt phản hồi thành công và kiểm tra UI đối chiếu lại bản ghi đã lưu. SQL xác nhận chỉ có một hàng cho Code đã gửi. Proof legacy cũng qua, gồm chế độ reader/denied, Lookup, từ chối callback sai state và mất phản hồi refresh. [Runner](../../../scripts/contract-client-proof.mjs) · [Driver Warehouse](../../../clients/web-probe/prove-warehouse.mjs) · [Native TLS test](../../../tests/SerenityApi.SdkTests/NativeProbeTests.cs)

## Tái lập

Chạy từ 01:34 đến 01:37 ngày 05/12/2026 theo Asia/Bangkok. Môi trường Windows 11 x64 build 26300, .NET SDK 10.0.404, Node.js 26.13.1, Chrome 158.0.8127.89, Playwright 1.57.0, SQL Server Developer 14.0.2150.2 và migration Warehouse `20261205100000`. Host Development bật proof registrations, access token năm phút, rotation strict và trần List 200. Runner tạo database riêng, ba tài khoản synthetic và vault tạm. [Hướng dẫn chạy](../../operations/bootstrap.md#chạy-proof-sapi-03b)

```powershell
dotnet tool restore
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
dotnet restore clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --locked-mode
dotnet build clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --no-restore
$env:SAPI_SQL_TEST_CONNECTION = 'Server=tcp:localhost,1433;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --no-progress
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-restore --no-build -- --no-progress
npm --prefix clients/typescript-sdk test
npm --prefix clients/web-probe test
node --test scripts/api-contract.test.mjs
node scripts/api-contract.mjs check
node scripts/sdk-fixture.mjs check
dotnet src/SerenityApi.Web/bin/Debug/net10.0/SerenityApi.Web.dll --export-openapi artifacts/sapi03b/api-v1.openapi.json --environment Development --Authentication:EnableProofClient=true
node scripts/contract-client-proof.mjs --warehouse
node scripts/contract-client-proof.mjs
```

Build .NET đạt **0 cảnh báo, 0 lỗi**. SQL/TestServer **186/186**, .NET SDK và native **19/19**, TypeScript SDK **20/20**, web **3/3**, tooling **6/6**, tất cả 0 skip. OpenAPI export khớp từng byte với snapshot, SHA-256 `375d92e7da0bde65774326110dc4f8ac32535d449e2f74a94b879251cc2f8b9d`.

Logs local nằm ở `artifacts/sapi03b/`, ngoài Git.

| Tệp | SHA-256 |
| --- | --- |
| `build.txt` | `7fa01d143fcf9a9dd22e7fe6c51875a9e1bfdc70f9ddf5871239fe98ee2337ad` |
| `dotnet-client-build.txt` | `ece04a7eef1045d4bf260d170564cdaef947dead7aff75c74876785d43daa579` |
| `integration.txt` | `9afcdab541a66a23caa7704bdf3e206f50887e8747c66eabe471fb61c7dc3023` |
| `dotnet-sdk.txt` | `6cf6ea2bade72a5f97356af4f18155a10a020e1eb0130866138df015c33d6cb9` |
| `typescript-sdk.txt` | `3d72f2c3eefd6e79b6273be2485273cf27bceb114f03a0b8a5e0c4a1e78be288` |
| `web-client-tests.txt` | `a83844a1386769bc244a566bafa24e4ece298bc1f8e62e0d13fc22500db79930` |
| `contract-tooling.txt` | `1e859baa17895905c4d14878abde578262d3b16bdf3206dc1c8579c5fdfad975` |
| `warehouse-e2e.txt` | `2c1cbdb7f3b9e2ea49eee04efe6e29d6720e95fc539be3e76b932b86c3efc93c` |
| `legacy-e2e.txt` | `6b00c5a386510facf346d8fc078f94cfe532df21817b6577f2d4e85191f008d6` |

## Giới hạn bằng chứng

- Ca 503 phía client dùng phản hồi được chèn vào browser. Suite SQL/TestServer riêng kiểm tra HTTP 503 thật khi security authority mất khả dụng. Ứng xử CLI với 503 trực tiếp ở Kestrel và ca refresh native mất ACK sau commit SQL chưa được chạy. Ca mất ACK native chứng minh đường truyền và vault với fixture TLS riêng.
- Chrome local chạy qua bộ driver Playwright của repository. Windows DPAPI được kiểm chứng local. Phạm vi hỗ trợ lưu refresh bền vững của CLI là Windows.
- Bộ driver đã loại bỏ đường báo lỗi TLS từng làm hiện thông tin xác thực của một fixture synthetic trong một lượt thử. Runner đã dọn database của lượt đó. Bản ghi kiểm chứng chỉ lấy từ các lần chạy đã sửa đường báo lỗi.
- E2E Chrome/Windows giữ mức LOCAL_VERIFIED. Trạng thái CLOSED cần source tích hợp và bằng chứng tương ứng trên `main`.

## Kiểm chứng sau review PR #11

Hai regression chạy ngày 05/12/2026 theo Asia/Bangkok với source `fa25cb6f901b14452da6a5833b4a86e1263aaa48` và môi trường Windows/Chrome/SQL ở trên. Lệnh `node scripts/contract-client-proof.mjs --warehouse` đạt **PASS · LOCAL_VERIFIED**.

- **Web HTTP 408 sau commit**. Driver chuyển POST Create đến Kestrel và chờ phản hồi thành công trước khi trả HTTP 408 cho browser. Web giữ bản nháp, khóa Save, bỏ qua yêu cầu submit tiếp theo và đọc lại bản ghi khi người dùng chọn đối chiếu. SQL xác nhận chỉ có một bản ghi được tạo.
- **Bảo toàn bản nháp CLI**. `new` và `edit` giữ nguyên bản nháp đã chỉnh sửa và hướng người dùng chạy `discard` hoặc `save`. Proof thực hiện cả hai lệnh bị chặn, rồi kiểm tra chuyển bản nháp sau `discard` và giữ trường hợp `Note: null` đã nhập.

Log local `artifacts/sapi03b-review/warehouse-e2e.txt` có SHA-256 `c9213fafc6f8145a87b02687bd5057b0cd1afff7cc1a607b6db5429d7b5607a8`. Driver Chrome/Kestrel và DPAPI Windows vẫn thuộc kiểm chứng local.

## Kiểm chứng sau review PR #16

Regression đối soát Create Warehouse đã chạy trên SHA ứng dụng `2ab474b86bf1f2f5e2b28a344c02cdb1d9659f20` và đạt **PASS · LOCAL_VERIFIED**. Hồ sơ ghi môi trường, lệnh, exit status, assertions browser/SQL và log đã rà soát. [Bằng chứng đối soát Create Warehouse](warehouse-create-reconciliation.md)

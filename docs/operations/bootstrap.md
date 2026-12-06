# Chạy baseline SAPI-00A

Cần .NET SDK **10.0.404** và một SQL Server dành cho dữ liệu synthetic. Xem [các phiên bản](../references/upstream-baseline.md#baseline-thực-thi-sapi-00a) và [hồ sơ kiểm chứng](../evidence/SAPI-00A/closeout.md).

## Restore và build

Từ thư mục chứa `SerenityApi.slnx` chạy:

```powershell
dotnet tool restore
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
```

`NuGet.config` chỉ dùng NuGet.org. Host này chưa cần Node/npm. Sergen được khóa cho công việc sinh mã về sau.

## Tạo DB và khởi động host

Trên Windows có SQL Server và `sqlcmd.exe`, chạy trong cùng phiên PowerShell. Tài khoản Windows cần quyền tạo database trên SQL Server local.

```powershell
./scripts/New-SyntheticDatabase.ps1
dotnet run --project src/SerenityApi.Web --no-build --no-launch-profile -- --migrate
dotnet run --project src/SerenityApi.Web --no-build --no-launch-profile -- --urls http://127.0.0.1:5080
```

Trong một terminal khác, kiểm tra `curl.exe --fail http://127.0.0.1:5080/health/live`. Kết quả là HTTP 200 với `{"Status":"ok"}`. Endpoint kiểm tra tiến trình HTTP. Bài kiểm thử SQL bên dưới kiểm tra kết nối và schema.

Với SQL Server khác, tạo một database synthetic trống và đặt `ConnectionStrings__Default__ConnectionString` bằng cấu hình cục bộ của môi trường. Đặt `ConnectionStrings__Default__ProviderName` thành `Microsoft.Data.SqlClient`. Chạy lệnh migration trước khi khởi động host. Dùng tài khoản có quyền sửa schema cho lệnh migration và giữ connection string có mật khẩu trong cấu hình riêng của môi trường.

FluentMigrator ghi các migration DefaultDB đã áp dụng vào `VersionInfo`. Seed `sapi-bootstrap` có ID 1, bất hoạt và không có mật khẩu được cấp. Host mặc định chỉ mở health endpoint. Khi cần áp dụng schema, chạy `--migrate` từ một tiến trình duy nhất. Nếu migration lỗi, kiểm tra lịch sử migration tương ứng và sửa nguyên nhân trước khi chạy lại. Database thao tác thủ công mang tên `SapiManual_...` do script in ra và có thể xóa sau khi dừng host.

## Bật proof SAPI-00B trong Development

Trong phiên PowerShell đã cấu hình database synthetic, đặt hai biến sau trước khi chạy migration và host:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Authentication__EnableProofClient = 'true'
dotnet run --project src/SerenityApi.Web --no-build --no-launch-profile -- --migrate
dotnet run --project src/SerenityApi.Web --no-build --no-launch-profile -- --urls https://localhost:5081
```

Host proof yêu cầu HTTPS và chứng chỉ cục bộ mà trình duyệt tin cậy. OpenIddict dùng chứng chỉ ký và mã hóa phát triển trong certificate store của tài khoản chạy host. EF Core dùng cùng cơ sở dữ liệu SQL với Serenity và quản lý riêng schema `auth` cùng bảng `auth.__EFMigrationsHistory`. Lệnh migration đăng ký scope `warehouse.read` và public client `sapi-proof` với redirect URI cố định `https://client.example.test/callback`. Fixture kiểm thử tạo tài khoản hoạt động và dữ liệu Warehouse synthetic.

Luồng proof dùng `/Account/Login`, `/connect/authorize`, `/connect/token` và `POST /api/v1/Warehouse/List`. Client gửi access token qua header `Authorization: Bearer`. Access token có thời hạn năm phút và audience `warehouse-api`. Các route admin vẫn đóng. Cấu hình này dành cho Development với DB synthetic.

### Chạy proof bằng Chrome

Trên Windows có Node.js, Chrome, chứng chỉ dev .NET và SQL Server cục bộ hỗ trợ xác thực Windows qua TCP 1433, chạy từ thư mục repository sau khi build:

```powershell
$scratch = Join-Path ([IO.Path]::GetTempPath()) 'sapi-00b-playwright'
npm install --prefix $scratch --no-save --no-package-lock --ignore-scripts playwright-core@1.57.0
node scripts/authentication-browser-proof.mjs (Join-Path $scratch 'node_modules/playwright-core')
```

Script tạo và dọn một database synthetic riêng, mở Chrome để submit hai form và chặn callback thử nghiệm ngay trong browser context. Context thử nghiệm bỏ qua lỗi tin cậy của chứng chỉ Kestrel loopback. Đầu ra chỉ ghi phiên bản trình duyệt, HTTP status và kết quả kiểm tra dữ liệu synthetic.

## Chạy proof SAPI-00C

Trên Windows, cần SQL Server mặc định trên `localhost` với xác thực Windows và quyền tạo database, `sqlcmd`, .NET SDK 10.0.404, Node.js 26.13.1, Chrome, chứng chỉ HTTPS dev được tin cậy và hai cổng loopback 4173, 4174 còn trống. Từ thư mục repository, chạy sau khi build host như ở trên.

```powershell
dotnet dev-certs https --check --trust
npm --prefix clients/web-probe ci --ignore-scripts
npm --prefix clients/web-probe run build
dotnet restore clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --locked-mode
dotnet build clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --no-restore
node scripts/contract-client-proof.mjs
```

Script tạo database `SapiClients_<guid>`, chạy migration, tạo một Warehouse và hai tài khoản tổng hợp, rồi khởi động Kestrel HTTPS trên một cổng loopback động. Chrome hoàn tất login và consent cho cả hai probe. Script dừng host và dọn database khi kết thúc. Runner này dùng cấu hình Windows local. Xem hướng dẫn [web probe](../../clients/web-probe/README.md) và [.NET probe](../../clients/dotnet-probe/README.md) để trỏ trực tiếp tới một host synthetic sẵn có.

## Chạy proof SAPI-03B

Trên Windows, chuẩn bị SQL Server local với Windows Integrated Security, `sqlcmd`, Chrome, chứng chỉ HTTPS Development đã được tin cậy và các cổng loopback 4173/4174 còn trống. Từ root repository, build host và hai client độc lập rồi chạy:

```powershell
dotnet build src/SerenityApi.Web/SerenityApi.Web.csproj
dotnet restore clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --locked-mode
dotnet build clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --no-restore
npm --prefix clients/web-probe ci --ignore-scripts
npm --prefix clients/web-probe test
node scripts/contract-client-proof.mjs --warehouse
```

Runner tạo database riêng và ba tài khoản synthetic có quyền khác nhau. Chrome thao tác trên UI Warehouse và hoàn thành callback của CLI .NET. Runner dùng vault DPAPI tạm và dọn database, vault cùng các tiến trình con khi kết thúc. Các lệnh thao tác độc lập được ghi trong [client web](../../clients/web-probe/README.md) và [client .NET](../../clients/dotnet-probe/README.md).

Khi bật cấu hình Development ở trên, host cung cấp thêm `POST /api/v1/Warehouse/Retrieve` và `GET /openapi/warehouse-proof.json`. Migration đăng ký thêm hai public client với callback lần lượt `http://127.0.0.1:4173/callback` và `http://127.0.0.1:4174/callback`. CORS chỉ cho phép origin `http://127.0.0.1:4173` gọi token và Warehouse với các header cần thiết, không bật cookie credentials xuyên origin.

## Xuất và kiểm tra contract SAPI-02B

Sau khi build host, xuất snapshot OpenAPI từ root repository. Lệnh export khởi tạo routing và metadata theo profile Development proof, rồi thoát trước khi lắng nghe HTTP.

```powershell
dotnet src/SerenityApi.Web/bin/Debug/net10.0/SerenityApi.Web.dll --export-openapi artifacts/api-v1.openapi.json --environment Development --Authentication:EnableProofClient=true
node scripts/api-contract.mjs compare docs/contracts/api-v1.openapi.json artifacts/api-v1.openapi.json
node scripts/api-contract.mjs check
node scripts/sdk-fixture.mjs check
```

Tạo thư mục `artifacts` trước khi xuất. Đường HTTP `GET /openapi/api-v1.json` khi chạy cùng profile trả cùng artifact. Lệnh so sánh báo thay đổi cấu trúc. Kiểm tra CI so thêm toàn bộ byte giữa snapshot và bản xuất. Xem [quy trình tái sinh SDK](../contracts/client-integration.md#9-sdk-version-và-quy-trình-phát-hành).

## Nâng cấp proof lên SAPI-01B

Chạy `--migrate` trước khi khởi động phiên bản mới. Migration EF tạo `auth.TokenFamilies` và bổ sung liên kết với lần đăng nhập trình duyệt. Cookie cũ thiếu ID hoặc mốc tuyệt đối của lần đăng nhập sẽ yêu cầu đăng nhập lại ở endpoint authorize. Bước đăng ký client bổ sung quyền refresh cho `sapi-web-probe` và `sapi-dotnet-probe` đã tồn tại, giữ nguyên callback. `sapi-proof` tiếp tục dùng code grant. Access token cấp trước nâng cấp cần một lần đăng nhập mới để có family. Các client yêu cầu `offline_access` cùng scope nghiệp vụ để nhận refresh token.

Chạy Kestrel Development bằng cùng tài khoản hệ điều hành và giữ certificate store giữa các lần khởi động. Giữ cùng HTTPS origin cho issuer và cùng SQL database cho token, grant và family. Hai chứng chỉ OpenIddict do Development profile tạo và lưu lại, riêng với chứng chỉ HTTPS của Kestrel. Cấu hình khóa sản xuất và kế hoạch rollover thuộc [deployment and upgrades](deployment-and-upgrades.md).

Khi phát hiện reuse, host commit dấu chặn family trước khi thử dọn grant và token OpenIddict. `RevokedAt` có giá trị và `CleanupCompletedAt` còn trống nghĩa là gia đình token đã bị chặn và công việc dọn đang chờ. Worker xét tối đa 32 mục mỗi 30 giây và lưu số lần thử. Restart giữ các mục đang chờ trong SQL. Module auth ghi warning theo `TokenFamilyId`, `Attempt`, `FailureCategory` và `SqlErrorNumber` nếu SQL cung cấp mã lỗi. `Attempt` trống khi lỗi xảy ra trước lúc ghi được lần thử. Theo dõi tuổi của backlog và cảnh báo thuộc SAPI-04A. [SAPI-04A](../roadmap/increments.md#sapi-04a--recovery-và-vận-hành-một-host)

Runner ở phần trên thực hiện thêm proof SAPI-01B cho refresh và đăng nhập lại khi mất phản hồi. Xem cả lệnh chạy các ca riêng ở [hồ sơ SAPI-01B](../evidence/SAPI-01B/closeout.md).

## Nâng cấp proof lên SAPI-02C

Chạy `--migrate` trước khi khởi động host mới. Migration DefaultDB `20261204160000` thêm cột nullable `ReadOwnerUserId` cho `Warehouses`. Các bản ghi hiện có giữ phạm vi đọc dùng chung với người dùng có quyền Warehouse. Khi bản ghi có owner, server giới hạn quyền đọc vào user ID đó trên List, Retrieve và Lookup. Migration đi theo chiều nâng cấp để bảo toàn phạm vi đã gán. [Kiểm kê route](../evidence/SAPI-02C/endpoint-inventory.md)

Khi đã gán owner, chỉ đưa traffic Warehouse đến host có kiểm tra phạm vi đọc. Host trước SAPI-02C bỏ qua `ReadOwnerUserId` khi truy vấn, kể cả trên schema đã nâng cấp.

### Vô hiệu hóa hoặc xóa tài khoản có Warehouse

Vô hiệu hóa tài khoản còn sở hữu Warehouse bằng thao tác trạng thái `IsActive = 0`. Trigger tài khoản tăng `SecurityRevision` và tạo công việc thu hồi trong cùng transaction SQL. Giá trị `ReadOwnerUserId` tiếp tục giữ bản ghi trong phạm vi riêng.

Khóa ngoại `FK_Warehouses_ReadOwnerUserId_Users` dùng `NO ACTION` và từ chối xóa cứng owner bằng lỗi SQL Server 547. Chạy thao tác xóa cứng trong transaction với `XACT_ABORT ON` để lỗi khóa ngoại rollback cả phần dọn quyền trước đó. Chỉ thực hiện xóa cứng sau khi đã xử lý quyền sở hữu theo quyết định nghiệp vụ được phê duyệt. Gán owner thành `NULL` sẽ chuyển bản ghi sang phạm vi dùng chung. [Vòng đời xác thực](../security/authentication-lifecycle.md)

## Nâng cấp Warehouse lên SAPI-03A

Chạy `--migrate` trước khi khởi động host mới. Migration DefaultDB `20261205100000` giữ phạm vi hiện tại, đặt `IsActive = true` và cấp một `Version` riêng cho từng bản ghi cũ. Audit của bản ghi cũ để trống vì hệ thống chưa ghi nhận người thực hiện và thời điểm. Migration auth đăng ký scope `warehouse.write` cho ba client proof có sẵn. Token đã cấp với `warehouse.read` tiếp tục phục vụ thao tác đọc. Client cần yêu cầu cả hai scope và người dùng cần quyền Serenity tương ứng để ghi.

Theo thứ tự khóa, giao dịch ghi kiểm tra tài khoản rồi đến family, sau đó khóa bản ghi Warehouse cần sửa hoặc xóa. Mọi thao tác sửa dữ liệu Warehouse ngoài API cần duy trì phiên bản bản ghi nếu thay đổi giá trị client có thể chỉnh sửa. `IsActive` biểu diễn tình trạng của Warehouse. Xóa qua API xóa bản ghi vật lý. [Hợp đồng nghiệp vụ Warehouse](../contracts/api-contract.md)

## Kiểm thử với SQL thật

Trên máy Windows local có SQL Server chạy TCP 1433:

```powershell
$env:SAPI_SQL_TEST_CONNECTION = 'Server=tcp:localhost,1433;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-class '*BootstrapTests'
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-class '*AuthenticationProofTests'
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-class '*ContractProofTests'
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-class '*EndpointInventoryTests'
```

`TrustServerCertificate=True` ở đây dành cho SQL synthetic local. Với máy chủ khác, cung cấp trust configuration và xác thực phù hợp qua cùng biến môi trường.

`ApiFixture` tạo và dọn một database `SapiBootstrap_<guid>` cho test class, rồi cung cấp `HttpClient CreateClient()`. Tài khoản test cần quyền tạo/xóa database do chính fixture tạo. Test kiểm tra HTTP qua ASP.NET Core TestServer, áp dụng migration thật và truy vấn lại user bằng Serenity trên host mới. Workflow [bootstrap](../../.github/workflows/bootstrap.yml) chạy cùng test trên Ubuntu và SQL Server 2022 CU27-GDR1 (`linux/amd64`) theo pin CI synthetic.

CI kéo tag `2022-CU27-GDR1-ubuntu-22.04` theo registry digest cố định trong workflow, kiểm platform và repository digest bằng Docker inspect rồi chạy đúng reference đã kiểm với `--pull=never`. Không fallback sang `latest` hoặc tự chuyển CU. Artifact `sapi-bootstrap` giữ `sql-image-pull.txt`, `sql-image.txt` (image ID, platform, repository digest), `sql.txt` (ProductVersion/Edition nếu SQL khởi động được) và `tests.txt`. Nguồn pin candidate: [Microsoft Artifact Registry](https://mcr.microsoft.com/artifact/mar/mssql/server/tags). Pin phải được xác nhận bởi run thực tế, không chỉ từ danh sách registry.

**Thay đổi môi trường CI synthetic (PR #32):** CU28 từng chạy thành công trong [Main CI #47477817573](https://github.com/chung6a8m/serenity-api/actions/runs/47477817573) (SQL 16.0.4325.4), nhưng cả digest cũ và tag CU28 sau đó trả `manifest unknown` ([Main #47542179335](https://github.com/chung6a8m/serenity-api/actions/runs/47542179335), [PR #32 #47542497266](https://github.com/chung6a8m/serenity-api/actions/runs/47542497266)). Chọn CU27-GDR1 là candidate thay thế tạm thời cho CI synthetic, không phải khuyến nghị hạ phiên bản production; giữ nguyên SQL regression, kiểm lại pin CU28 hoặc bản được hỗ trợ mới hơn khi registry phục hồi. Các receipt lịch sử giữ nguyên phiên bản đã chạy.

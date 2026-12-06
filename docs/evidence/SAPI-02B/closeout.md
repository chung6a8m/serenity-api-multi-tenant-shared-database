# SAPI-02B — OpenAPI và SDK

| Thuộc tính | Giá trị |
| --- | --- |
| Trạng thái | `VERIFIED · LOCAL_VERIFIED` |
| Source đã kiểm chứng | `b190fbb4b59c7909b28859c0f1fee811e0498e72` trên `codex/sapi-02b-openapi-sdk` |
| Baseline | `d52a868d427f96f5ca3736e658fca230d1b9be4c` trên `main` |
| Lần chạy | 2026-12-04, bắt đầu 23:07:04 Asia/Bangkok |
| Môi trường | Windows 11 10.0.26300, .NET SDK 10.0.404, ASP.NET Core 10.0.15, SQL Server Developer 14.0.2150.2, Node.js 26.13.1, TypeScript 6.0.3, Chrome 158.0.8127.89 |
| Profile kiểm chứng | Development proof, SQL synthetic với database mới cho từng fixture, bearer OpenIddict 7.10.1, Serenity 10.12.0. Lifetime và rotation kế thừa SAPI-01. |
| Artifact public | [OpenAPI 3.1 phiên bản 1.0.0](../../contracts/api-v1.openapi.json), SHA-256 `59e6123b36c7d66c8976c180d1503a110937d5bcaa8112d9ddd12f67f71420af` |

## Nghiệm thu

| Acceptance | Kết quả quan sát |
| --- | --- |
| ACC-CONTRACT-001 | DTO và Row qua binder/serializer thật. Field vắng giữ assignment trống, explicit null có assignment, `false`, `0` và chuỗi rỗng được giữ. Output PascalCase, cả hai đầu vào chấp nhận biến thể casing đã thử. Unknown Row/DTO field bị từ chối, trường DTO `JsonIgnore` không được gán. |
| ACC-CONTRACT-002 | Mười [specimen](../../contracts/serialization-fixture.json) đối chiếu [schema fixture](../../contracts/serialization-fixture.schema.json), binder/serializer Serenity và SDK sinh ở cả hai ngôn ngữ. Int32 giữ biên. Int64 dùng number qua ±2^53, kể cả tại biên, và dùng string ở ±(2^53+1) cùng min/max Int64. Decimal giữ giá trị/scale, ngày giữ ngày lịch và DateTimeOffset giữ thời điểm cùng offset. Native UTC Row DateTime chuẩn hóa về UTC với độ phân giải mili giây. |
| ACC-CONTRACT-003 | Artifact xuất lại trùng byte với snapshot và đường HTTP. Sáu operation khớp route/method và bearer metadata. Catalog dùng schema riêng cho request/response, gồm UUID cho EntityId, sort chuỗi, criteria tuple và selection. ApiExplorer kiểm tra body thực của Warehouse với đúng tham số client duy nhất. HTTP tests so schema với dữ liệu thật, lỗi JSON, `WWW-Authenticate` và chỉ thị `no-store`. |
| ACC-CONTRACT-004 | Cùng OpenAPI v1 sinh và build hai SDK độc lập. Browser và .NET probe thực hiện PKCE, success/denial, đọc danh tính và session thật qua Kestrel HTTPS, dùng chung một lần rotation cho các caller đồng thời. .NET SDK gọi hai command thu hồi qua SQL/TestServer và quan sát bearer tương ứng bị từ chối. Hai SDK chạy đủ mười specimen bằng client sinh cho fixture test-only qua transport kiểm thử. Omitted và null giữ khác nhau trên wire. |
| ACC-CONTRACT-005 | Proxy TestServer bật response caching và cache được đường public đối chứng. Request A/B/A tại cùng `/me` và `/sessions` nhận dữ liệu của đúng người gọi, `no-store` và projection đúng các field công khai. Anonymous nhận 401, cả dữ liệu profile/session và token/authorization ID nội bộ đều nằm ngoài response lỗi. Quyền Warehouse tiếp tục được kiểm tra khi gọi API. |
| ACC-CONTRACT-006 | Kiểm tra diff phát hiện đổi field/type/nullable/status/security và operation ID, bỏ khác biệt annotation. Xóa `DisplayName` trên bản sao của snapshot thật làm CLI trả exit 1 tại `/components/schemas/MeResponse/properties/DisplayName`. CI dùng baseline từ commit nhánh đích khi snapshot đã tồn tại. |

## Tái lập

Restore theo lock và build Release đạt 0 lỗi, 0 cảnh báo. Suite SQL/TestServer đạt **140/140**, .NET SDK **11/11**, TypeScript **17/17** và generator/comparator **5/5**, đều 0 fail và 0 skip. Chrome và .NET probe qua Kestrel HTTPS đạt.

```powershell
$env:SAPI_SQL_TEST_CONNECTION = 'Server=tcp:localhost,1433;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx -c Release --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj -c Release --no-restore --no-build
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj -c Release --no-restore --no-build
npm --prefix clients/typescript-sdk ci --ignore-scripts --registry=https://registry.npmjs.org
npm --prefix clients/typescript-sdk test
node --test scripts/api-contract.test.mjs
node scripts/api-contract.mjs check
node scripts/sdk-fixture.mjs check
```

[Chạy hai probe qua Chrome và Kestrel HTTPS](../../operations/bootstrap.md#chạy-proof-sapi-00c) và [xuất artifact từ host](../../operations/bootstrap.md#xuất-và-kiểm-tra-contract-sapi-02b).

## Artifact local

| Tệp trong `artifacts/SAPI-02B/` | SHA-256 |
| --- | --- |
| `build.txt` | `57e8d0fa72b21d851738ecd0ca6487b89e24cc22b39672c85f2dc067f9680ee5` |
| `suite.txt` | `7a3e73af9b00502a5aed596d3641e4b72c87169f5f7daee3b434705314af1456` |
| `dotnet-sdk.txt` | `aba9e256707fe6d43d2c7da76fceb4c29252e6b4f1bc429689ddfe7ae0658c7d` |
| `typescript-sdk.txt` | `2dac360cc3730dfaf96564b4aa979fff0fa6e9aa91025f8b770c4195b0a8a98f` |
| `comparator-tests.txt` | `180b60c09ec0d1a55eda927d4dad43ed46a455e8bf13a00c52b1d7775a0b7733` |
| `client-flow.txt` | `ad09bb4a093df99487af99a5a1e120c625ed928b087d822498e99141803537dd` |
| `breaking-diff.txt` | `ca7e3416fa7609b549998e0c161298fbabad50480662731f94a13bb3efca428f` |

## Giới hạn phạm vi

Fixture ghi chạy trong host kiểm thử. Bằng chứng sparse update trên dữ liệu SQL thuộc SAPI-03A. Catalog v1 công bố tập con client đã kiểm chứng của Warehouse. Chính sách đầy đủ về limits, lookup và kiểm kê các route phụ, gồm route MVC kế thừa `Warehouse/Dispose` quan sát được khi đọc endpoint metadata, thuộc SAPI-02C. Không có patch Serenity core. Kết quả ở đây áp dụng cho Development proof.

## Kiểm chứng sau review PR #8

Source `3f7cd0d40c61517803cdabe7bfc8cf394c2ac7f1` được kiểm chứng ngày 2026-12-04 theo múi giờ Asia/Bangkok trên cùng môi trường local. Cả hai SDK yêu cầu HTTPS ngay khi cấu hình transport, kể cả loopback. Test hồi quy kiểm tra từ chối HTTP trước bước lấy bearer. [Finding về HTTPS](https://github.com/chung6a8m/serenity-api/pull/8#discussion_r4802499596)

Transport .NET sở hữu handler và tắt cookie cùng redirect tự động. Test dùng server HTTPS loopback thật, kiểm tra giữ status 302, 307 và 308, không gọi đích redirect và không gửi cookie từ CookieContainer hoặc Set-Cookie của response trước. Probe dùng constructor công khai mới nhận URI HTTPS. [Finding về handler .NET](https://github.com/chung6a8m/serenity-api/pull/8#discussion_r4802499610)

Build Release đạt 0 lỗi, 0 cảnh báo. Suite SDK .NET đạt 17/17 và TypeScript đạt 19/19, 0 fail và 0 skip. Lệnh chạy SDK và kiểm tra artifact vẫn dùng các entry point ở trên.

### Hai probe PKCE qua Kestrel HTTPS

ACC-CONTRACT-004 đạt `LOCAL_VERIFIED` trên checkout sạch tại `546d89fd0e231bf8dc96931ff705eba5e335af62`, từ 23:42:31 đến 23:43:15 ngày 2026-12-04 (Asia/Bangkok). HEAD này chứa bản sửa transport tại `3f7cd0d40c61517803cdabe7bfc8cf394c2ac7f1`. Môi trường gồm Windows 11 10.0.26300, .NET SDK 10.0.404, ASP.NET Core 10.0.15, Node.js 26.13.1, npm 12.2.3, TypeScript 6.0.3, Chrome 158.0.8127.89 và SQL Server Developer 14.0.2150.2.

Runner tạo database synthetic và chạy Kestrel ở profile Development proof qua HTTPS loopback. Chrome hoàn thành Authorization Code + PKCE cho web probe và cho callback của .NET probe. Cả hai SDK đọc hồ sơ và danh sách phiên, kiểm tra Warehouse List/Retrieve trả 200 và field selection đúng với reader, rồi giải mã 403 `AccessDenied` với tài khoản thiếu quyền. Cả hai từ chối callback sai state. Web probe kiểm tra access/refresh sau khi Kestrel restart, rồi yêu cầu đăng nhập lại sau khi mất response refresh đã commit. SQL xác nhận lần refresh đồng thời của .NET probe chỉ commit một lần. Runner thoát mã 0.

```powershell
dotnet dev-certs https --check --trust
npm --prefix clients/web-probe ci --ignore-scripts --registry=https://registry.npmjs.org
npm --prefix clients/web-probe run build
dotnet restore clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --locked-mode
dotnet build clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --no-restore
dotnet restore src/SerenityApi.Web/SerenityApi.Web.csproj --locked-mode
dotnet build src/SerenityApi.Web/SerenityApi.Web.csproj --no-restore
node scripts/contract-client-proof.mjs
```

| Tệp trong `artifacts/SAPI-02B/review-e2e-546d89f/` | SHA-256 |
| --- | --- |
| `client-flow.txt` | `ad09bb4a093df99487af99a5a1e120c625ed928b087d822498e99141803537dd` |
| `environment.txt` | `d6c7224bd1e8d13d6bed12711ee031cbb58a17789baa425a730fdab4063d9d66` |

CI của chính HEAD này đạt SQL/TestServer 140/140, .NET SDK 17/17 và TypeScript 19/19. Kết quả Chrome/Kestrel ở trên có provenance local. [GitHub Actions](https://github.com/chung6a8m/serenity-api/actions/runs/47375794967)

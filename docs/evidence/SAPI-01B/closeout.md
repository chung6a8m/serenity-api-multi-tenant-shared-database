# SAPI-01B — Token, refresh và thời hạn phiên

## Source và môi trường

- Source kiểm chứng vòng 2 là `2abeb65eac49eec6255b561aa9f91babf78dbbf9`. Source kiểm chứng vòng 1 là `c0df21c943c75113ee9301ae50e1806a6f756ae9` trên `codex/sapi-01b`. Source của lượt gốc là `211209ef512470c4853467f5f8f4868f189968fa`. Baseline SAPI-01A là `c6fb9fb90448a6837b57d38f07cef50a4926c149`. [PR #5](https://github.com/chung6a8m/serenity-api/pull/5)
- Kiểm chứng local khoảng 19:42, 20:04 và 20:20 ngày 04/12/2026 (Asia/Bangkok) dùng Windows x64, .NET SDK 10.0.404, runtime 10.0.15, SQL Server 2017 Developer 14.0.2150.2 qua TCP và Node 26.13.1. Packages giữ nguyên pin OpenIddict 7.10.1, EF Core 10.0.15 và Serenity 10.12.0.
- Model auth mở rộng bằng migrations `20261204123433_TokenFamilies` và `20261204130126_BrowserLoginFamilyBinding`. Cờ kiểm tra token entry/grant entry được bật, entity cache OpenIddict được tắt và reuse leeway là `null`. Host và API lấy khóa qua OpenIddict `UseLocalServer()`.

## Cơ chế và kiểm chứng

| ID | Kết quả quan sát trên SQL local |
| --- | --- |
| ACC-TOKEN-001 | Code + S256 PKCE đúng được đổi một lần. Verifier thiếu hoặc sai, challenge ngoài policy, code đã dùng, implicit và password grant bị từ chối. |
| ACC-TOKEN-002 | Client thiếu quyền offline bị từ chối; online code cấp access token. Scope lạ, scope đã đăng ký nhưng thiếu quyền, mở rộng scope qua refresh và đổi client bị từ chối. |
| ACC-TOKEN-003 | API chạy tại 4 phút 59 giây và bị từ chối ở phút thứ 5; sau 7 ngày không refresh thì hết idle. Các lần rotation ngày thứ 6, 12, 18, 24 và sát ngày 30 giữ nguyên t0 qua khởi động lại. Ở sát ngày 30, cả access và refresh bị cắt theo absolute deadline. Ở cả hai mốc hết hạn, cookie vẫn hợp lệ và authorize mặc định chuyển sang đăng nhập. Consent cũ và prompt=none trả login_required. Code đã cấp trước hạn bị từ chối khi đổi sau hạn. Nhập lại mật khẩu cấp family mới. Family cấp thêm ngày 29 từ cùng cookie dùng cùng deadline với family ban đầu. SQL xác nhận hai mốc tuyệt đối trùng nhau và cả access lẫn refresh của family mới bị từ chối tại ngày 30. |
| ACC-TOKEN-004 | Replay ngay sau rotation trả `invalid_grant`. SQL ghi family bị chặn, access và refresh hậu duệ bị từ chối, phiên độc lập tiếp tục chạy. |
| ACC-TOKEN-005 | Barrier xác nhận cả hai request qua validation, với hai context và hai connection ID khác nhau. Sau khi bỏ barrier, SQL ghi một generation mới và một refresh đã redeem; một HTTP 200 và một `invalid_grant`. Cuối cùng cả access và refresh từ response thắng đều bị guard từ chối. |
| ACC-TOKEN-006 | Proxy nhận response refresh thành công rồi giữ lại đến khi Chrome timeout, không chuyển bộ token mới đến probe. Không có lần gửi lại hoặc gọi Warehouse bằng bộ token cũ. Luồng PKCE mới yêu cầu nhập mật khẩu. SQL xác nhận rotation đã commit và family cũ chưa bị thu hồi vì mất ACK. |
| ACC-TOKEN-007 | TestServer kiểm tra JWT mã hóa, family qua restart và giới hạn tuyệt đối. Runner dừng tiến trình Kestrel rồi mở tiến trình mới trên cùng origin. Cả access và refresh cấp trước restart chạy qua host mới với cùng SQL và certificate store. |
| ACC-TOKEN-008 | API từ chối ID token, refresh token, access token sai issuer/audience/chữ ký hoặc hết hạn. Control token đúng đến được Warehouse. |
| ACC-TOKEN-009 | Hai ca riêng làm nóng API host, commit thu hồi token entry hoặc grant entry từ host khác, đối chiếu SQL rồi gọi lại ngay. Mỗi ca trả 401. |
| ACC-TOKEN-010 | Khi đổi tên A và cấp tên cũ cho B, access token trước đổi tên và token cấp sau refresh đều mang ID A và tên hiện tại của A. Quyền của B không được áp dụng. |
| ACC-REVOKE-007 | SQL trả lỗi 547 lúc dọn bản ghi OpenIddict. Dấu chặn family đã commit, trạng thái cleanup pending và các entry hậu duệ vẫn valid. API/refresh từ chối hậu duệ sau restart. Warning ghi family, lần thử, phân loại SqlServer và mã 547. Sau khi bỏ lỗi SQL, worker theo chu kỳ thường lệ thu hồi các entry/grant và ghi dấu hoàn tất. |

Một ca bổ sung ép SQL từ chối ghi refresh kế tiếp sau bước redeem. Host trả 503 và SQL giữ nguyên generation, idle deadline và trạng thái token trước request. Đây là proof rollback server. Hai probe yêu cầu đăng nhập lại khi kết quả rotation không chắc chắn.

Test nâng cấp áp dụng migration đầu tiên và tạo ba client ở trạng thái trước SAPI-01B. Qua lệnh nâng cấp, hai probe được thêm quyền refresh và vẫn giữ ID, callback, loại ứng dụng và yêu cầu PKCE. Client `sapi-proof` giữ quyền code grant.

Các ca trên đạt `PASS · LOCAL_VERIFIED`. Proxy mất ACK chạy trong Chrome 158.0.8127.89. Probe .NET cũng được kiểm tra trên Kestrel/SQL với hai caller cùng nhận replacement từ một lần rotation. Fault injection mất phản hồi ở tầng transport của .NET chưa được chạy.

| Kiểm tra hồi quy có mục tiêu | Kết quả |
| --- | --- |
| ACC-MUTATION-002 | Bản local tạm thời tắt authorization entry validation. Ca grant bị thu hồi nhận HTTP 200 thay cho 401 và test báo lỗi. Ca token entry bị thu hồi vẫn đạt. |
| ACC-MUTATION-003 | Bản local tạm thời đặt reuse leeway thành 30 giây. Ca cấu hình strict báo khác biệt ngay tại option thực tế. Suite chuẩn kiểm chứng thêm hành vi replay và absolute deadline qua clock kiểm soát. |

## Tái lập

Từ thư mục repository, chạy trên database synthetic. Các fixture tự tạo và dọn database của chúng.

```powershell
$env:SAPI_SQL_TEST_CONNECTION = 'Server=tcp:localhost,1433;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx -c Release --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj -c Release --no-restore --no-build
```

Suite SQL Release vòng 2 đạt 84/84, không skip. Lượt vòng 1 đạt 83/83 và lượt gốc đạt 81/81. Build Release không có cảnh báo hoặc lỗi. Kiểm chứng lỗi hồi quy dùng các ca `*WarehouseRejectsAnIndependentlyRevokedAccessTokenOrGrant*` và `*RedeemedRefreshIsRejectedImmediatelyAndOnlyItsFamilyIsBlocked*` qua tham số `--filter-method` của cùng project test.

```powershell
dotnet build src/SerenityApi.Web/SerenityApi.Web.csproj --no-restore
dotnet restore clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --locked-mode
dotnet build clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --no-restore
npm --prefix clients/web-probe ci --ignore-scripts
npm --prefix clients/web-probe run build
node scripts/contract-client-proof.mjs
```

Điều kiện chạy runner nằm trong [hướng dẫn bootstrap](../../operations/bootstrap.md). Integration paths nằm trong [RefreshLifecycleTests](../../../tests/SerenityApi.IntegrationTests/RefreshLifecycleTests.cs) và [AuthenticationProofTests.TokenLifecycle](../../../tests/SerenityApi.IntegrationTests/AuthenticationProofTests.TokenLifecycle.cs). Các console log local nằm dưới `artifacts/SAPI-01B/`. Workflow CI chạy integration test và build hai probe, còn Chrome proof chạy local. [Biên nhận và console đã lọc](client-proof.md) [Checks của PR #5](https://github.com/chung6a8m/serenity-api/pull/5/checks)

Lượt CI đầu sau review chạy 83 ca, hai ca cookie nhận HTTP 400 ở lần đổi code ban đầu. Fixture đã cấp code từ TestServer con và gửi code tới TestServer cha. Bản sửa fixture dùng hai HTTP client trên cùng TestServer, giữ nguyên kiểm tra cookie, PKCE và deadline. Hai ca chạy lại trên SQL local đạt 2/2. [Lượt CI đầu sau review](https://github.com/chung6a8m/serenity-api/actions/runs/47340383784)

### Review vòng 2

Hạn tuyệt đối được tạo khi xác thực mật khẩu, đi qua cookie được bảo vệ và authorization code rồi lưu trong mỗi family. Family cấp ngày 29 từ cùng cookie giữ deadline ngày 30. Ca `FamilyIssuedOnDay29CannotOutliveTheOriginalInteractiveLogin` tái hiện HTTP 200 ở đúng hạn trước bản sửa và xác nhận HTTP 401, từ chối refresh và yêu cầu đăng nhập sau bản sửa. SQL xác nhận hai family cùng ID lần đăng nhập, với `CreatedAt` khác nhau và cùng mốc tuyệt đối. [Finding P1](https://github.com/chung6a8m/serenity-api/pull/5#discussion_r4800281783)

#### SHA-256 của log local review vòng 2

Log nằm dưới `artifacts/SAPI-01B/review-round-2/`.

```text
1c6dc4b153bf22a7489a6675befbba8da2137aee87546811abd5c2fd6bef72c8  build.txt
2fd19ed8d958be17c193efdb1ed7e02b9c5c32ce343713385a04be3938524b51  tests.txt
ad09bb4a093df99487af99a5a1e120c625ed928b087d822498e99141803537dd  client-flow.txt
```

#### SHA-256 của log local review vòng 1

Log nằm dưới `artifacts/SAPI-01B/review/`.

```text
81cd69d27beb2834b3d6365235efadc35cbd3261f1f373f8fbf4e1c3981ece02  build.txt
bfc0b0038791c5e2bd59662997b80abdf3d55c56e5db84dc2eee74b5aabdeb1e  tests.txt
ad09bb4a093df99487af99a5a1e120c625ed928b087d822498e99141803537dd  client-flow.txt
```

#### SHA-256 của log local lượt gốc

```text
5aa5a1b7bef663b51719a3182314647ebe0ab598854225a67d37c5527ca060f1  tests.txt
abf94446fb4d749d9f0160f6404e2a5132a9cfde5c19f711b3f8b0a64e7063a9  build.txt
ad09bb4a093df99487af99a5a1e120c625ed928b087d822498e99141803537dd  client-flow.txt
a9c1100d0bf5e611cb37a45bce7dbfcb7feca5111c84e4867dce2391ab1404c9  default-leeway-red.txt
2e6ae89679ad5535ff322e65d162fbcee49167e1924e6091156366e2f688027d  grant-validation-red.txt
d83bfe6b104a48da1bd509e28917889c111b3ab11a156df7b223f3e421f97f8b  regression-green.txt
```

## Phạm vi đã kiểm chứng

Mã Serenity/OpenIddict upstream giữ nguyên. Scope này dùng chứng chỉ Development được lưu cho tài khoản chạy host và một schema auth trên SQL Server. Revision tài khoản, thao tác quản lý phiên và thu hồi theo thay đổi bảo mật tài khoản thuộc SAPI-01C. Quản lý khóa production và rollover thuộc SAPI-04A.

## Tích hợp và closeout — 04/12/2026 (Asia/Bangkok)

**CLOSED** trong phạm vi proof synthetic. [PR #5](https://github.com/chung6a8m/serenity-api/pull/5) đã merge; source tích hợp `0c9b5de054adc7ee3a34965f39f690c6f6e7b562`. [Main CI 47347481278](https://github.com/chung6a8m/serenity-api/actions/runs/47347481278) (job `145090865296`) checkout đúng SHA này, restore/build server và hai probe thành công, 0 warning/error, SQL/TestServer **84/84 PASS**, 0 fail, 0 skip. Runner Ubuntu 24.04, .NET SDK 10.0.404 và SQL Server 2022 Developer CU28 16.0.4325.4 theo workflow đã pin. [Artifact 15848960703](https://github.com/chung6a8m/serenity-api/actions/runs/47347481278/artifacts/15848960703) (`sapi-bootstrap`, SHA-256 theo metadata GitHub: `240851fad8032cfd6ce4e389868cedd99e13092909f6778a293767bd4cc558a8`, hết hạn `2026-12-18T13:51:35Z`). Reviewer đối chiếu raw job log và metadata, không tái giải nén archive hoặc chạy lại local proofs. Các bằng chứng local ở trên giữ nguyên provenance, không suy ra production/Protected CI. Xem [closeout SAPI-01](../SAPI-01/closeout.md) và các giới hạn đã ghi.

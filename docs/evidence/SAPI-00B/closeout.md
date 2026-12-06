# Closeout SAPI-00B

**CLOSED** (proof local và Main CI) cho [card SAPI-00B](../../roadmap/increments.md#sapi-00b--chứng-minh-auth-và-principal-xuyên-suốt). Source `9f7e0b3354226548dffb5f7aa4babef7a942a02c` trên nhánh `codex/sapi-00b`, chạy ngày 04/12/2026 lúc 17:21 ICT. Các commit tài liệu sau source này ghi lại bằng chứng.

Host dùng Serenity 10.12.0 nguyên package, OpenIddict 7.10.1 và EF Core SQL Server 10.0.15. **Số patch Serenity core bằng 0.** Login và quyền đọc Warehouse dùng membership và permission service hiện hữu của Serene. EF Core quản lý schema `auth` riêng trong cùng database. Warehouse List dùng Row và handler async native của Serenity với page size mặc định 50, tối đa 200.

## Kết quả local

| Acceptance | Expected | Observed | Kết quả | Artifact |
| --- | --- | --- | --- | --- |
| ACC-BASE-004 | EF store tồn tại bền vững qua restart và tách khỏi membership | Migration tạo đúng bốn bảng OpenIddict cùng bảng lịch sử EF trong `auth`. Sau khi dựng lại test host và chạy lại migration, client, grant và access-token entry liên kết giữ nguyên. Token cấp trước restart vẫn gọi được List. | PASS · LOCAL_VERIFIED | `auth-test.txt`, `ef-model.txt` |
| ACC-PRINCIPAL-001 | Login, S256 PKCE và List đúng caller và dữ liệu | Chrome đi qua login, consent và callback đúng state. Token endpoint trả 200; bearer đọc đúng hàng synthetic qua handler. Thiếu challenge, dùng plain, thiếu verifier và verifier sai đều bị từ chối. | PASS · LOCAL_VERIFIED | `browser.txt`, `auth-test.txt` |
| ACC-PRINCIPAL-002 | Đổi username rồi cấp tên cũ cho B vẫn giữ đúng ID của A | Cả access token cũ còn hạn và token từ code grant mới trả dữ liệu với NameIdentifier của A và username mới qua Serenity `IUserAccessor`. Test ghi thay đổi vào SQL và không invalidate cache thủ công. | PASS · LOCAL_VERIFIED | `auth-test.txt` |
| ACC-PRINCIPAL-003 | Scope đúng nhưng thiếu quyền đọc bị từ chối | Bearer của tài khoản thiếu `Warehouse:Read` nhận 403 `AccessDenied` dù kèm cookie của tài khoản có quyền. Response không chứa dữ liệu Warehouse. Fixture dùng quyền đọc cấp module. | PASS · LOCAL_VERIFIED | `auth-test.txt` |
| ACC-PRINCIPAL-004 | Login, consent và List hoạt động khi admin tắt | Các route mẫu `/Administration/User`, `/Services/Administration/User/List` và `/DynamicData/UserData` trả 404. Login qua HTTPS, code grant và List hoạt động trong cùng cấu hình. | PASS · LOCAL_VERIFIED | `auth-test.txt`, `browser.txt` |
| ACC-PRINCIPAL-005 | Scheme bearer thắng cookie trên List, CSRF vẫn bắt buộc cho form cookie | Bearer hợp lệ chạy với đúng caller, kể cả kèm cookie của user khác. Anonymous, cookie-only và bearer sai kèm cookie nhận 401, challenge Bearer và không redirect. Login/consent thiếu hoặc sai antiforgery nhận 400, không tạo phiên hoặc grant. Plaintext HTTP bị từ chối. | PASS · LOCAL_VERIFIED | `auth-test.txt`, `browser.txt` |

Toàn suite đạt **21/21 PASS**, gồm **13/13 ca SAPI-00B**, 0 fail và 0 skip. Kiểm thử bổ sung xác nhận adapter từ chối principal chỉ có NameIdentifier mà thiếu `sub`, và từ chối bearer khi account bị vô hiệu hóa hoặc bị xóa.

## Tái lập và artifact

- Windows x64 build 26300, .NET SDK 10.0.404, ASP.NET Core runtime 10.0.15 và SQL Server 2017 Developer x64 14.0.2150.2 qua TCP loopback. Browser smoke dùng Kestrel HTTPS, Chrome headed 158.0.8127.89, Node.js 26.13.1 và Playwright core 1.57.0.
- Cấu hình dùng `ASPNETCORE_ENVIRONMENT=Development`, `Authentication__EnableProofClient=true`, client `sapi-proof`, scope `warehouse.read`, audience `warehouse-api` và JWT access token được mã hóa có TTL 5 phút. Credential phát triển của OpenIddict được lưu trong certificate store của user chạy host. Auth migration `20261204101454_InitialOpenIddict` dùng bảng `auth.__EFMigrationsHistory`. Migration Warehouse `20261105130000` dùng FluentMigrator.
- Xem [hướng dẫn bootstrap](../../operations/bootstrap.md#bật-proof-sapi-00b-trong-development) để cấu hình kết nối SQL synthetic, chạy CLI migration và tái lập browser proof. Mỗi test fixture hoặc browser run tạo database riêng rồi dọn khi kết thúc.

```powershell
dotnet tool restore
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
dotnet ef migrations has-pending-model-changes --context AuthDbContext --project src/SerenityApi.Web --no-build
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-class '*AuthenticationProofTests'
$scratch = Join-Path ([IO.Path]::GetTempPath()) 'sapi-00b-playwright/node_modules/playwright-core'
node scripts/authentication-browser-proof.mjs $scratch
```

Build có 0 warning và 0 error. EF Core xác nhận model khớp migration. Các log kiểm chứng nằm trong `artifacts/SAPI-00B/` local, với SHA-256 sau:

```text
57C776EDF22863E1B8A9560AC00C5EBCCE2FDD8487297D3ACA990F06B87D1667  auth-test.txt
A276D4B8FC21A6DCC31A030EEFA1A6CE14DB1957C01C7B0D8848A432B529AEC5  browser.txt
96C074F785604648095602FA5E6AEE825D1BCA9F7CBE81588A5E594D8E9FE885  build.txt
C924DA1693AD60EB6A78717DDD333946A8A61A056C2CE2868AE514384F01C866  ef-model.txt
A0FA3C6FCA3CF21755E7FB044CEEA439C5FEEE839407183ADD8A1D96BD0585EC  environment.txt
2AD9967F2280D0195AD457A92FE6A353A8492625846632386DF6DFC446EFE4BC  restore.txt
4F8C59AEDA39C042219AE945AB2C225A2893EFD068FA013166A5459409253C97  sql.txt
D22D76F3B64FF218A567DF1D5D89E969119BB6F982F248AB6A5752565F3E7F1F  test.txt
97FE0B7737AEB083CA618E11D68225BEF0FB932656483911AE2A8730C1A43DAA  tools.txt
```

## Giới hạn

Proof dùng cấu hình Development, client synthetic và database riêng cho từng lần chạy. ACC-PRINCIPAL-003 chứng minh permission Warehouse ở cấp module. Tenant/owner và giới hạn bản ghi cần fixture nghiệp vụ tương ứng. Kiểm tra persistence dựng lại ASP.NET Core TestServer trong cùng tiến trình. Browser smoke chạy Chrome thật với Kestrel, dùng callback cố định được chặn trong browser context và bỏ qua lỗi tin cậy của chứng chỉ loopback.

Các ca password hash migration, refresh rotation, revocation/session, invalidation cache quyền sau mutation và vận hành khóa production thuộc các increment sau. SAPI-00C tiếp tục Retrieve, JSON/OpenAPI và hai probe độc lập. Xem [roadmap](../../roadmap/README.md) và [ma trận nghiệm thu](../../verification/acceptance-matrix.md).

## Kết quả CI_VERIFIED

[Run 47315619079](https://github.com/chung6a8m/serenity-api/actions/runs/47315619079) của [PR #2](https://github.com/chung6a8m/serenity-api/pull/2), ngày 04/12/2026 lúc 17:24–17:25 ICT, kiểm chứng PR head `89dcee80534036cb51dd2ab825e7d85c82604437` qua checkout merge `b18bde7cd83c96d7c894e7bc9b069e6da435706b`. Runner dùng Ubuntu 24.04, .NET SDK 10.0.404 và SQL Server 2022 Developer CU28 `16.0.4325.4` với image digest đã pin trong [workflow](../../../.github/workflows/bootstrap.yml).

Locked restore và build thành công với 0 warning, 0 error. SQL suite đạt **21/21 PASS**, 0 fail và 0 skip. CI bổ sung bằng chứng SQL/TestServer cho các acceptance trong bảng. Browser smoke dùng bằng chứng local tại commit `9f7e0b3354226548dffb5f7aa4babef7a942a02c`.

[Artifact sapi-bootstrap](https://github.com/chung6a8m/serenity-api/actions/runs/47315619079/artifacts/15829529712) lưu 14 ngày. SHA-256 theo GitHub Actions là `6eac629415722cfd602f080671528151863f42ebf4e9c223c60d433168e32a5f`. Commit ghi bổ sung mục này chỉ thay đổi Markdown.

## Kiểm chứng sau review PR #2

Local, 04/12/2026 lúc 17:38 ICT, source `a02a970a70b671403244dd0d2753e0508f589fcc`. Build có 0 warning và 0 error. SQL Server suite đạt **22/22 PASS**, 0 fail và 0 skip. Ca hồi quy mới đăng ký client thứ hai với callback trên origin khác. Test xác nhận CSP của consent chọn origin tương ứng, consent POST trả code về đúng callback, và callback chỉ đăng ký cho client khác bị trả 400. Trang login tiếp tục dùng `form-action 'self'`. OpenIddict kiểm tra toàn bộ redirect URI. CSP dùng origin cho lượt điều hướng sau POST. [CSP Level 3](https://www.w3.org/TR/CSP3/#match-url-to-source-expression).

Chrome headed và Kestrel HTTPS đã chạy lại luồng với client proof `sapi-proof` trên cùng commit. [Log HTTP/SQL đã lọc](browser-review.txt) công bố phiên bản trình duyệt, các HTTP status, kết quả đọc đúng bản ghi fixture và kiểm tra liên kết token entry với client, grant và người dùng synthetic trong SQL thật. Log được lưu UTF-8/LF, SHA-256 `2e737ec3f7c6dfc68e50dd341c1a36d0b71377377f74953ac8fd23f8daf62592`. Các giá trị credential và URL chứa tham số xác thực được giữ trong tiến trình test. Browser run này là **LOCAL_VERIFIED**. Kiểm tra callback của client thứ hai dùng TestServer.

[Run 47315953309](https://github.com/chung6a8m/serenity-api/actions/runs/47315953309) kiểm chứng head trước review `d19bf6f07a9dca5f5b9efa4c684c1ec928568eb5` với **21/21 PASS** trên SQL Server 2022 qua TestServer. [Artifact CI](https://github.com/chung6a8m/serenity-api/actions/runs/47315953309/artifacts/15831063814) lưu output build và SQL suite.

## Closeout sau tích hợp

[PR #2](https://github.com/chung6a8m/serenity-api/pull/2) đã merge vào main tại `3db846b5546c03316c120f391e89fa6500d8350e` ngày 04/12/2026 lúc 17:43:16 ICT. [Main CI 47318562874](https://github.com/chung6a8m/serenity-api/actions/runs/47318562874) (push đúng SHA) hoàn thành thành công; raw job logs cho thấy locked restore/build đạt 0 warning/error và SQL/TestServer **22/22 PASS**, 0 fail, 0 skip. [Artifact 15832760442](https://github.com/chung6a8m/serenity-api/actions/runs/47318562874/artifacts/15832760442) còn hiệu lực tại thời điểm kiểm tra, lưu đến 18/12/2026; digest GitHub Actions `sha256:7266cc28bfd257abcb2924b206d1fd17dbac30ea4364d5a6cd594247eec6f054`.

Browser smoke và kết quả local giữ source/provenance đã ghi trước đó. Kết luận `CLOSED` cho 00B; lifecycle, revocation và production vẫn chưa được nghiệm thu. Xem [closeout milestone SAPI-00](../SAPI-00/closeout.md).

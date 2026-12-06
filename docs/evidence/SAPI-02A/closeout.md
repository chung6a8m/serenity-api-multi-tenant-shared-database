# SAPI-02A — Biên HTTP, scheme và CSRF

| Thuộc tính | Giá trị |
| --- | --- |
| Trạng thái | `VERIFIED · LOCAL_VERIFIED` |
| Source đã kiểm chứng | `82ddc0d5718e08cd0ab8440f8b61f008975f1ff5` trên `codex/sapi-02a-http-boundary` |
| Baseline | `274d877355febd63af236f47f2fb3cdd57b7d9fd` trên `main` |
| Ngày và múi giờ | 2026-12-04, Asia/Bangkok |
| Môi trường | Windows 11 10.0.26300, .NET SDK 10.0.404, ASP.NET Core 10.0.15, SQL Server Developer 14.0.2150.2 |
| Package | Serenity 10.12.0, OpenIddict 7.10.1, EF Core SQL Server 10.0.15 theo lock files |

## Kiểm chứng HTTP và SQL

| Acceptance | Kết quả quan sát |
| --- | --- |
| ACC-BOUNDARY-001 | Anonymous, cookie-only và bearer sai nhận `401 NotLoggedIn` kèm Bearer challenge. Bearer hợp lệ thiếu quyền đọc sau khi qua policy bị native `ServiceAuthorize` chặn trước khi chạy action và nhận `403 AccessDenied`. Các trường hợp này trả JSON PascalCase. |
| ACC-BOUNDARY-002 | Bearer hợp lệ đi cùng cookie của tài khoản khác vẫn dùng danh tính và quyền của bearer. Bearer sai đi cùng cookie hợp lệ nhận `401`. `/me` và các route session dùng cùng biên bearer và `no-store`. Khi revision thay đổi sau bước xác thực tại `/me` hoặc `revoke-all`, API trả `401` kèm `invalid_token`. |
| ACC-BOUNDARY-003 | Login, consent và logout từ chối antiforgery thiếu hoặc sai, kể cả khi có header `X-CSRF-SKIP` với các giá trị thử nghiệm. SQL và HTTP xác nhận consent bị từ chối chưa cấp authorization/token và logout bị từ chối giữ family hợp lệ. Các form hợp lệ hoàn thành luồng tương ứng. |
| ACC-BOUNDARY-004 | Preflight và request thật cho origin `http://127.0.0.1:4173` nhận header tương ứng. Origin ngoài danh sách thiếu `Access-Control-Allow-Origin`. CORS API công bố `WWW-Authenticate` và `Retry-After` cho origin được phép. HTTP client gọi trực tiếp vẫn đi qua kiểm tra bearer/scope/permission. |
| ACC-BOUNDARY-005 | Lỗi native, lỗi policy, method và media type sai, JSON trống/sai, `404` từ handler, `409`/`429` từ fixture và `500` đều giữ status và envelope. `405` giữ `Allow`, `429` giữ `Retry-After`. Lỗi đọc authority thật trên SQL trả `503 SecurityAuthorityUnavailable`. Lỗi query Warehouse trả `500 InternalError` với `ErrorId`. `/connect/token` giữ body OAuth và dùng `temporarily_unavailable` khi SQL authority lỗi. |

`GET /api/v1/me` trả `Subject`, `DisplayName` và `Permissions`. Cùng một bearer thấy tên và quyền đã đổi trong SQL. Fixture HTTP của Warehouse kiểm tra snapshot JSON, field selection và `EntityNotFound` từ native handler. Biên API dùng middleware và filter của ứng dụng với **0 patch Serenity core**.

## Tái lập

```powershell
$env:SAPI_SQL_TEST_CONNECTION = 'Server=tcp:localhost,1433;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx -c Release --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj -c Release --no-restore --no-build
```

Build Release đạt 0 lỗi và 0 cảnh báo. Toàn bộ suite TestServer và SQL thật đạt **122/122 PASS**, 0 fail, 0 skip. Fixture tạo database tổng hợp, chạy migration và dọn database sau test. Profile auth là Development với proof client bật, access token 5 phút và cùng cấu hình vòng đời phiên của SAPI-01.

```powershell
dotnet dev-certs https --check --trust
npm --prefix clients/web-probe ci --ignore-scripts
npm --prefix clients/web-probe run build
dotnet restore clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --locked-mode
dotnet build clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --no-restore
dotnet build src/SerenityApi.Web/SerenityApi.Web.csproj --no-restore
node scripts/contract-client-proof.mjs
```

Chrome 158.0.8127.89 và .NET probe qua Kestrel HTTPS xác nhận `200` cho reader và `403` cho tài khoản thiếu quyền. Runner cũng kiểm tra state callback, refresh trong các lượt đọc đồng thời, mất response refresh và khởi động lại host. Node.js 26.13.1. [Hướng dẫn bootstrap](../../operations/bootstrap.md#chạy-proof-sapi-00c)

| Artifact local trong `artifacts/SAPI-02A/` | SHA-256 |
| --- | --- |
| `build.txt` | `50d7e74df76a91c02efe1285cc9ef418cfba7799e3795a23acd2b44dfb0db088` |
| `suite.txt` | `3c35409f725bfc34d2aa4d26602353e5eb8d6dda96c9941152e0e7186bf1df8d` |
| `client-flow.txt` | `ad09bb4a093df99487af99a5a1e120c625ed928b087d822498e99141803537dd` |

## Phạm vi bằng chứng

`409` và `429` kiểm chứng lớp ánh xạ HTTP qua fixture. Xung đột ghi Warehouse thuộc SAPI-03A. CORS được kiểm chứng với allowlist của Development; admin route thuộc inventory SAPI-02C. ACC-MUTATION-005 vẫn `NOT_VERIFIED` theo hàng tổng hợp của SAPI-02A/03A. Lần chạy Main CI sau merge sẽ được ghi trong closeout tích hợp.

## Kiểm chứng sau review PR #7

Source `750625754e46bf0fe7c8da0aa141eafbaf721802` được kiểm chứng ngày 2026-12-04 (Asia/Bangkok), với môi trường và lệnh ở trên. Build Release đạt 0 cảnh báo và 0 lỗi. Suite SQL/TestServer đạt **125/125 PASS**, 0 fail, 0 skip. Chrome và .NET probe qua Kestrel HTTPS đạt.

| Finding | Hồi quy đã kiểm chứng |
| --- | --- |
| Scheme mặc định | Endpoint test dùng `[Authorize]` mặc định trong `/api/v1` trả `401` kèm Bearer challenge cho anonymous, cookie-only và bearer sai. Bearer hợp lệ trả `200`; `Forbid()` trả `403` và JSON. Endpoint test ở `/Account` dùng redirect đăng nhập và chấp nhận cookie. [Finding về scheme](https://github.com/chung6a8m/serenity-api/pull/7#discussion_r4801926852) |
| Phân loại `503` | Fixture `503` rỗng trả `ServiceUnavailable`. Lỗi đọc bảng người dùng và bảng generation quyền trên SQL thật trả `SecurityAuthorityUnavailable` với `503`. Lỗi SQL ngoài đường đọc trạng thái bảo mật trả `500 InternalError`, cả ở controller thường và native Warehouse endpoint. [Finding về mã lỗi](https://github.com/chung6a8m/serenity-api/pull/7#discussion_r4801926857) |

| Artifact local trong `artifacts/SAPI-02A/review/` | SHA-256 |
| --- | --- |
| `build.txt` | `7ae4024ec08c977b950ddb03ae9e037b565889ee4ccc29913640bfe9e6d81cd9` |
| `suite.txt` | `ba4e3894cb9904403c3ee4480d7775593ee8023e066335e6bf5a797c7a84fbc3` |
| `client-flow.txt` | `ad09bb4a093df99487af99a5a1e120c625ed928b087d822498e99141803537dd` |

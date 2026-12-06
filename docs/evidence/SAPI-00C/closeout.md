# SAPI-00C — Contract Warehouse và hai client độc lập

**CLOSED** — Main CI sau merge PASS; browser proof LOCAL_VERIFIED. Lần kiểm chứng ban đầu trên source `b4ecea854777feefc6f8515fbf05472735c63359`, nhánh `codex/sapi-00c`, ngày 04/12/2026 từ 17:54:53 đến 17:55:54 ICT. Số patch Serenity core là **0**.

| Acceptance | Kết quả quan sát | Bằng chứng |
| --- | --- | --- |
| ACC-CLIENT-001 | Cả TypeScript/Fetch và .NET/HttpClient đăng nhập qua Chrome, đổi code bằng PKCE, đọc đúng hàng SQL tổng hợp với List và Retrieve (200), kiểm tra số trang và chọn field, rồi nhận 403 `AccessDenied` cho cả hai action dưới tài khoản thiếu quyền. Retrieve chỉ có cookie nhận 401 với Bearer challenge. | [client-flow.txt](client-flow.txt), `ContractProofTests`, [HTTP snapshot](warehouse-http.json) |
| ACC-CLIENT-002 | Hai public client đổi code với đúng verifier và redirect URI, không cần secret. Authorization từ chối URI chưa đăng ký mà không chuyển hướng tới URI đó. Token endpoint từ chối sai client, redirect URI hoặc verifier. Hai probe từ chối callback sai state trước khi đổi code. | `AuthenticationProofTests`, [client-flow.txt](client-flow.txt) |

## HTTP và serializer

- `Warehouse/Retrieve` dùng async handler và read permission native. Warehouse proof dùng cùng một quyền đọc toàn bộ fixture. Việc cô lập theo tenant hoặc owner thuộc module có phạm vi dữ liệu ở các increment sau.
- [OpenAPI 3.1](../../contracts/warehouse-proof.openapi.json) là specimen ứng dụng cho tập con List/Retrieve đã gọi. Host phục vụ cùng tài liệu tại `/openapi/warehouse-proof.json` trong Development. Test dùng JsonSchema.Net 9.7.1 để kiểm chứng request và response thực, gồm trường lạ bị schema và host từ chối. ApiExplorer mặc định không liệt kê hai action trong cấu hình này. Metadata nhóm bật chúng lên, còn convention sẵn có của Serenity nhận đúng một JSON body và loại connection, handler DI và cancellation token.
- Schema viết tường minh vì reflection không thể suy ra đầy đủ phép chọn field hay cách Row converter lược bỏ `null`. `WarehouseId` là UUID string. Số phân trang trên wire là JSON integer. `Note` là string khi có dữ liệu và được lược bỏ khi SQL NULL hoặc bị loại khỏi selection. Test converter của host phân biệt `IsAssigned` giữa thiếu field và null, đồng thời round-trip Int64 vượt phạm vi an toàn của JavaScript dưới dạng chuỗi và UTC timestamp có mili giây trên một Row kiểm chứng riêng.
- JsonRequest của Serenity ném `JsonException` khi gặp trường lạ. Filter ứng dụng giữ bộ đọc strict và trả 400 `InvalidRequest` cho lỗi đọc JSON. Retrieve trả 404 `EntityNotFound` khi ID chưa tồn tại. Hai action giữ mã và thông điệp lỗi dự kiến, lược bỏ stack trace của các lỗi validation đã xử lý trong Development.
- Sergen sinh proxy gọi `serviceRequest` của corelib. Hai probe có dependency graph riêng và đọc HTTP/JSON qua transport chuẩn. Login và consent chạy ở authority. Hai client dùng OAuth access token với scope `warehouse.read`; luồng này không yêu cầu ID token hoặc nonce OIDC.

## Lệnh tái lập

Môi trường chạy Windows x64 build 26300, .NET SDK 10.0.404, ASP.NET Core 10.0.15, Serenity framework 10.12.0, OpenIddict 7.10.1, SQL Server 2017 Developer 14.0.2150.2, Node.js 26.13.1 và Chrome 158.0.8127.89. Auth store dùng EF Core SQL Server 10.0.15. Warehouse access token có hạn năm phút, audience `warehouse-api`, và xác thực bằng scheme OpenIddict Validation. Web probe dùng TypeScript 6.0.3, oauth4webapi 3.8.9 và Playwright core 1.57.0. .NET probe dùng Duende.IdentityModel 8.1.0.

```powershell
$env:SAPI_SQL_TEST_CONNECTION = 'Server=localhost;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build
$env:npm_config_registry = 'https://registry.npmjs.org/'
npm --prefix clients/web-probe ci --ignore-scripts
npm --prefix clients/web-probe run build
dotnet restore clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --locked-mode
dotnet build clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --no-restore
node scripts/contract-client-proof.mjs
```

Build solution và .NET probe đều đạt 0 warning, 0 error. Toàn bộ suite SQL **42/42 PASS**, 0 fail, 0 skip. Browser runner kết thúc mã 0, dùng Kestrel HTTPS và SQL thật. [Bootstrap](../../operations/bootstrap.md#chạy-proof-sapi-00c) nêu điều kiện trước khi chạy.

Để ghi lại HTTP snapshot, build solution, đặt `SAPI_CONTRACT_CAPTURE` thành đường dẫn tệp tạm rồi chạy `dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-class '*ContractProofTests'`. Đối chiếu kết quả với snapshot đã commit trước khi thay. Lần chạy thông thường bỏ biến này và so sánh payload tự động.

| Artifact | Vị trí | SHA-256 |
| --- | --- | --- |
| HTTP snapshot | [warehouse-http.json](warehouse-http.json) | `46f20bf666ec3330d6a767790445f836bc1e2f84b7f6a2d4537f0a452f822eea` |
| OpenAPI | [warehouse-proof.openapi.json](../../contracts/warehouse-proof.openapi.json) | `b0dfcb5a591c9592ecf97387733dd3d4146c6d7c2b78b94fe9bebee050a5bf27` |
| Chrome, HTTP và state assertions | [client-flow.txt](client-flow.txt), [manifest](client-flow.manifest.json) | `ec96c4c1d594a1d4a92fc877fc4e4b3206b74301894e227b93ba77190cbe529a` |

Log Chrome công bố toàn bộ stdout của runner sau khi chuẩn hóa xuống dòng LF. Runner được chạy lại từ checkout sạch `189bce5fe5b60d02bdfa7abf54fff372388919d3` lúc 18:07 ICT và thoát mã 0. Log chỉ gồm phiên bản Chrome và kết quả kiểm tra. Manifest ghi SHA nguồn, thời điểm chạy, lệnh và SHA-256.

Logs restore/build/SQL local nằm trong `artifacts/sapi-00c/`. Payload trong repository chỉ ghi request và response của Warehouse với dữ liệu tổng hợp.

## GitHub Actions

[Run 47320746170](https://github.com/chung6a8m/serenity-api/actions/runs/47320746170) của [PR #3](https://github.com/chung6a8m/serenity-api/pull/3), 04/12/2026 lúc 17:57–17:58 ICT, kiểm chứng PR head `99f014cbb605ae26a4e5ef7784ddb072eb738218` qua merge checkout `c3219a0d178a92fb725754c7814e556b7ea37825` trên Ubuntu 24.04 và SQL Server 2022 Developer `16.0.4325.4`. Locked restore và build đạt 0 warning, 0 error. Suite SQL/TestServer **42/42 PASS**, 0 fail, 0 skip. [Artifact CI](https://github.com/chung6a8m/serenity-api/actions/runs/47320746170/artifacts/15833891165) lưu output build và test trong 14 ngày. Đây là kiểm chứng CI của server. Kết quả Chrome/Kestrel dùng lần chạy local ở trên.

## Giới hạn

SAPI-02B còn phải nghiệm thu OpenAPI và sinh SDK đầy đủ, gồm số/ngày biên xuyên hai client. SAPI-03A kiểm tra sparse update trên SQL. SAPI-01B và 03B bao phủ vòng đời refresh và hai client đầy đủ. Browser proof giữ mức `LOCAL_VERIFIED`. [Workflow CI](../../../.github/workflows/bootstrap.yml) chạy bộ test SQL/TestServer và kiểm tra build của cả hai probe. CI lưu logs restore và build vào artifact `sapi-bootstrap`.

## Review cuối và closeout sau tích hợp

- [Review vòng 2](https://github.com/chung6a8m/serenity-api/pull/3#pullrequestreview-6187933709) tại HEAD `0c9a55023fb7d57692b42a360fcd9b066b0835f4`: finding P2 evidence đã xử lý, thread resolved, không còn blocking finding. [PR CI 47322433112](https://github.com/chung6a8m/serenity-api/actions/runs/47322433112) thành công: server và hai probe build; 42/42 SQL tests PASS, 0 fail/skip. [Artifact PR 15834062107](https://github.com/chung6a8m/serenity-api/actions/runs/47322433112/artifacts/15834062107).
- [PR #3](https://github.com/chung6a8m/serenity-api/pull/3) merge với expected HEAD đúng SHA đã review, lúc 18:13:38 ICT ngày 04/12/2026. [Merge commit](https://github.com/chung6a8m/serenity-api/commit/02fea5886b108fba25ef2668de24354c2a26878e) `02fea5886b108fba25ef2668de24354c2a26878e`. Compare reviewed HEAD với merge commit: 0 file khác biệt. Compare browser source `189bce5fe5b60d02bdfa7abf54fff372388919d3` với merge commit: chỉ workflow CI, gitattributes và 3 file evidence; không đổi source ứng dụng/probe. SHA-256 của client-flow.txt UTF-8/LF tính lại khớp manifest `ec96c4c1d594a1d4a92fc877fc4e4b3206b74301894e227b93ba77190cbe529a`.
- [Main CI 47323277653](https://github.com/chung6a8m/serenity-api/actions/runs/47323277653) — event push, branch main, HEAD `02fea5886b108fba25ef2668de24354c2a26878e`, attempt 1; bắt đầu 18:13:41 ICT, hoàn tất 18:15:17 ICT, kết quả success. Job [145007898318](https://github.com/chung6a8m/serenity-api/actions/runs/47323277653/job/145007898318) checkout đúng SHA; server và .NET probe build 0 warning/error, Node v26.13.1, npm locked install và tsc PASS; SQL Server 2022 Developer 16.0.4325.4, **42/42 PASS**, 0 fail, 0 skip.
- [Main artifact 15834936772](https://github.com/chung6a8m/serenity-api/actions/runs/47323277653/artifacts/15834936772) `sapi-bootstrap`, GitHub Actions digest `sha256:a8473441b5e7e4b16213e5f8974b36838b1925b684135b4b2a29042646c92d37`, lưu đến 18/12/2026. Đã kiểm tra raw CI job logs và artifact metadata; chưa giải nén lại archive CI. Exact commands theo [workflow](../../../.github/workflows/bootstrap.yml).
- Browser E2E được kiểm chứng bằng raw stdout và manifest local đã commit, không chạy lại ở reviewer hoặc Main CI. Không gọi kết quả này PROTECTED_CI_VERIFIED khi chưa xác minh branch-protection. Các acceptance IDs ACC-CLIENT-001/002 giữ PASS LOCAL_VERIFIED, với server/build regression CI_VERIFIED.

**Kết luận:** Điều kiện card 00C đạt, 0 patch core, PR đã tích hợp và Main CI PASS. Trạng thái `CLOSED`. [Milestone SAPI-00](../SAPI-00/closeout.md) hoàn tất; increment kế tiếp SAPI-01A vẫn NOT_STARTED. Commit closeout sau merge chỉ thay đổi Markdown, không thay đổi code/runtime/CI; giữ evidence gắn với các SHA đã chạy.

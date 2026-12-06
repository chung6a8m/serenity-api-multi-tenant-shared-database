# SAPI-04A — Recovery và vận hành một host

## Phạm vi

- Base `main` ở `82cdb5be8588010ad0ef504e5102e25af9072f97`. Source triển khai được kiểm chứng tại `8a7ab0caf8580693f43356c9e99787f9a36ba21d`, nhánh `codex/sapi-04a`. [PR #13](https://github.com/chung6a8m/serenity-api/pull/13)
- **CLOSED — 05/12/2026 (Asia/Bangkok)** sau [PR #13](https://github.com/chung6a8m/serenity-api/pull/13) merge vào Main `56dd089313f0ae54e5f3b3bfa26fd6ab4b0820b3`. [Main push #47458688140](https://github.com/chung6a8m/serenity-api/actions/runs/47458688140), job `145478517773`, success: SQL/TestServer **196 PASS, 0 fail, 1 explicit skipped**; .NET SDK 19, TypeScript 20, web 3, tooling 6 PASS. Các run process/restore Windows vẫn **LOCAL_VERIFIED**.
- Kiểm chứng local ngày 05/12/2026, Asia/Bangkok, Windows build 26300, .NET SDK 10.0.404, ASP.NET Core Runtime 10.0.15, Serenity 10.12.0, OpenIddict 7.10.1, SQL Server 2017 Developer 14.0.2150.2. Runner tiến trình dùng Node.js 26.13.1 và OpenSSL 4.1.0.
- Managed profile dùng PFX RSA ký/mã hóa riêng, Data Protection ring bọc bằng certificate riêng, một đăng ký OAuth public có callback HTTPS chính xác và SQL Server chung cho hai migration owners. Development proof giữ cấu hình riêng. **0 patch Serenity core**.

## Kết quả local

| Acceptance ID | Quan sát trên dữ liệu synthetic | Kết quả |
| --- | --- | --- |
| ACC-OPS-001 | Sáu tiến trình Kestrel dùng cùng HTTPS issuer và SQL. Sau khi kill tiến trình, cookie được dùng lại trực tiếp cho authorize. Bearer và refresh còn hợp lệ hoạt động, family gốc và absolute expiry giữ nguyên. Khi SQL từ chối cập nhật grant/token, dấu thu hồi commit trước cleanup. Tiến trình thay thế vẫn chặn cả access lẫn refresh đã thu hồi. Worker giữ backlog và hoàn tất thu hồi trong SQL sau khi bỏ lỗi tạo chủ đích. | PASS · LOCAL_VERIFIED |
| ACC-OPS-002 | Host cấp token bằng khóa mới trong overlap và vẫn chấp nhận token cũ. Loại riêng signing key hoặc encryption key cũ đều làm access/refresh cũ bị từ chối. Cookie tiếp tục đọc được nhờ giữ DP wrapping credential cần thiết. Startup thiếu signing key hoặc thiếu ring đã cấp phát dừng trước khi mở cổng. Regression riêng từ chối ring lưu plaintext. | PASS · LOCAL_VERIFIED |
| ACC-OPS-003 | SQL Server chạy `BACKUP ... COPY_ONLY, CHECKSUM`, `RESTORE VERIFYONLY`, restore khác tên và `DBCC CHECKDB`. Snapshot cũ còn chứa phiên đã thu hồi ở nguồn. Trên TestServer cô lập, gate yêu cầu đúng database và chế độ `RESTRICTED_USER`, tăng account revision và thu hồi browser login/family trong một giao dịch. Access, refresh, authorization code chưa đổi và cookie cũ bị từ chối dù vẫn dùng bộ khóa cũ. Đăng nhập mới đọc đúng Warehouse phục hồi. Worker hoàn tất cleanup account/family và protocol store. | PASS · LOCAL_VERIFIED |
| ACC-OPS-004 | Khi mất bảng account authority, liveness vẫn 200, readiness và API phụ thuộc trả 503 rồi phục hồi. Readiness từ chối khi trigger thu hồi tắt. Lệch redirect đăng ký và mất DP key ring khi Kestrel đang chạy làm readiness và đường xác thực tương ứng từ chối request. Sau khi khôi phục các phụ thuộc, readiness trở lại 200. Worker ghi cảnh báo tuổi backlog và dọn tiếp khi sửa lỗi SQL. Với 10 probe HTTPS loopback trên máy test cùng SQL cục bộ, readiness đạt 10/10, median 9,1 ms, max 903,3 ms, kể cả mẫu đầu. | PASS · LOCAL_VERIFIED |
| ACC-OPS-005 | Đi qua login đúng/sai, code exchange, refresh, replay revoke và lỗi SQL. Capture trong bộ nhớ và console Kestrel không chứa marker password/hash, cookie, code, verifier hoặc token. Quan sát login outcome, refresh và revoke đã commit, lỗi SQL có trace ID, cleanup pending/recovery có metadata an toàn. [Quyền đọc log và cấu hình collector](../../operations/sapi-04a-recovery.md#tín-hiệu-và-diễn-tập) | PASS · LOCAL_VERIFIED |

Fresh managed migration chạy FluentMigrator rồi EF Core từ bản publish. Suite SQL còn kiểm tra upgrade Warehouse giữ phạm vi, bản ghi và phiên bản, bổ sung refresh/client permissions và bảo toàn dấu thu hồi cũ trên dữ liệu synthetic. Max lifetime phiên 30 ngày, refresh idle 7 ngày, access 5 phút, refresh strict. Runner tiến trình đặt ngưỡng cảnh báo backlog 1 giây để quan sát warning trong chu kỳ worker 30 giây. Host giữ mặc định 300 giây.

## Lệnh và artifact

```powershell
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
./scripts/Publish-SapiHost.ps1
node scripts/operations-process-proof.mjs

$env:SAPI_SQL_TEST_CONNECTION = 'Server=tcp:localhost,1433;Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-method '*RestoredSnapshotRequiresOfflineInvalidationBeforeReopeningTraffic' --explicit only
dotnet test --project tests/SerenityApi.SdkTests/SerenityApi.SdkTests.csproj --no-restore --no-build
npm --prefix clients/typescript-sdk test
npm --prefix clients/web-probe test
node --test scripts/api-contract.test.mjs
node scripts/api-contract.mjs check
node scripts/sdk-fixture.mjs check
```

Publish framework-dependent sinh 140 file. Đã đối chiếu SHA-256 của từng file với manifest và kiểm tra manifest trỏ tới source sạch. OpenAPI Development xuất từ host khớp từng byte với snapshot 1.2.0. Build có 0 warning và 0 error. Suite SQL/TestServer đạt 196 PASS, 0 fail và 1 explicit case được loại khỏi lượt mặc định. Ca restore explicit chạy riêng đạt 1/1 trên SQL thật. SDK .NET 19/19, SDK TypeScript 20/20, web 3/3 và tooling 6/6.

Các artifact cục bộ đặt tại `artifacts/sapi-04a/`.

Các biên nhận đã rà soát được lưu trong PR để đối chiếu trực tiếp. Bản chia sẻ chuẩn hóa text sang LF và che đường dẫn workspace trong output TestServer. Manifest lưu cả SHA-256 nguyên bản và bản chia sẻ. Process và restore tiếp tục mang provenance `LOCAL_VERIFIED`. [Process receipt](receipts/process-run.txt) · [Restore receipt](receipts/restore-final.txt) · [Manifest biên nhận](receipts/manifest.json)

| Artifact | SHA-256 |
| --- | --- |
| `package-manifest.json` | `cc632820588dd42a682838d9e8cdc3ec8ad80091f2e58a5aac2fcebdb669fe54` |
| `process-run.txt` | `307c396e1e3b20efd46c0186e3ba4022ebc15cbc04a8d501cc1d53e775a21b42` |
| `restore-final.txt` | `be336bab648b4487d123cbfad8825f02e30946a9ac121f66244d840acd7ee14e` |
| `integration-run.txt` | `3079ad4818c2291e9722eea50faddf893610281b29b5597672b0964703388e48` |

CI PR có bước publish và lưu package cùng manifest. [CI của commit triển khai](https://github.com/chung6a8m/serenity-api/actions/runs/47455066663)

## Kiểm chứng sau review

Source `de8260a556cfafa01ec8a2e6ea481d55e3a09966` bổ sung kiểm tra quyền ghi hiệu lực và tùy chọn browser CORS cho managed profile. Test SQL dùng một runtime login riêng. `DENY INSERT` trên token store và `DENY UPDATE` trên token family đều làm readiness trả 503 trong khi liveness vẫn 200. Cấp lại từng quyền phục hồi readiness.

Bản publish ở commit này đã chạy lại qua sáu tiến trình Kestrel. Preflight và code exchange qua HTTPS thật cho phép đúng origin của callback khi bật tùy chọn. Origin khác và origin `null` không được cấp CORS. Profile mặc định giữ CORS tắt. Ca restore explicit chạy lại trên SQL Server thật đạt 1/1. Các biên nhận thuộc `LOCAL_VERIFIED`. [Process sau review](receipts/review-process-run.txt) · [Restore sau review](receipts/review-restore-run.txt) · [Manifest sau review](receipts/review-manifest.json)

OpenAPI Development xuất từ host vẫn khớp snapshot 1.2.0. [CI của commit sửa review](https://github.com/chung6a8m/serenity-api/actions/runs/47457237996)

## Giới hạn và bàn giao

Overlap được mở và đóng chủ đích trong rehearsal với token còn hạn. Lịch lưu và loại khóa dựa vào cửa sổ hiệu lực của môi trường. Restore SQL dùng TestServer, key ring đã bọc và Development OpenIddict credentials. Kestrel process proof kiểm riêng managed profile. Hướng dẫn restore yêu cầu giữ ingress đóng và đối chiếu độc lập các thay đổi account, password, quyền và client mất sau watermark.

Kết quả áp dụng cho Windows loopback và dữ liệu synthetic. RTO/RPO, topology, ingress, log sink ACL và retention production còn cần kiểm chứng trong môi trường đích. `ACC-MUTATION-005` tiếp tục theo dõi tại SAPI-04B. [Runbook và lệnh tái lập](../../operations/sapi-04a-recovery.md)

## Closeout sau tích hợp

Main CI trên đúng merge SHA xác nhận build, publish host, OpenAPI, SDK, web build và SQL/TestServer regression. [Artifact `sapi-bootstrap`](https://github.com/chung6a8m/serenity-api/actions/runs/47458688140/artifacts/15906766573) có digest metadata SHA-256 `338f8295d373781f363ca97ac0a94a121aa56648348311dc1c14b4febec37608`; [`sapi-host`](https://github.com/chung6a8m/serenity-api/actions/runs/47458688140/artifacts/15906771550) có digest `9c88d53409f7e73ad3f53622a273c5e57c44bed7f1b8d8b28f042f7283ba384d`. Ca restore explicit 1/1 SQL thật thuộc local proof; không có trong 196 ca CI đã chạy. Các findings về DML readiness, browser CORS và truy xuất receipts đã được xử lý trong PR #13; ba review threads được resolved. [Milestone SAPI-04](../SAPI-04/closeout.md).

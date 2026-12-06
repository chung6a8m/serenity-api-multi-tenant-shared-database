# SAPI-05A — Evidence cho managed client registry

Source kiểm chứng `6de3b7ed7efa7c6daba9f0172bcf6ff011d93c09`, nhánh `codex/managed-client-registry`, base `68eaf919149a90fbe4e7632d26b390577f194852`. Môi trường ngày 05/12/2026 ICT gồm Windows x64 10.0.26300, .NET SDK 10.0.404, runtime 10.0.15, Node 26.13.1, Chrome 158.0.8127.108, SQL Server 14.0.2150.2 và Windows Integrated Security. Test SQL dùng database synthetic riêng; Chromium qua Kestrel HTTPS loopback dùng chứng chỉ riêng cho lần chạy. Serenity 10.12.0 và OpenIddict 7.10.1 giữ nguyên.

| Acceptance | Evidence trên laptop |
| --- | --- |
| ACC-MCLIENT-001 | `LOCAL_VERIFIED` cho manifest Web/Native, field không hỗ trợ, ID proof, kind, scope, URI và conflict với application ngoài quyền quản lý. |
| ACC-MCLIENT-002 | `LOCAL_VERIFIED` cho S256, callback Web và Native loopback động, từ chối path/scheme/port sai và PKCE plain qua HTTP thật. `SOURCE_REVIEWED` đối với so khớp callback native của [OpenIddict 7.10.1][oidc]. |
| ACC-MCLIENT-003 | `LOCAL_VERIFIED` cho plan không ghi, create/no-op/display/security update/disable/remove/recreate, rollback official application khi gặp conflict sau một thao tác, và cleanup intent cùng commit. |
| ACC-MCLIENT-004 | `LOCAL_VERIFIED` cho migration từ `AccountSessionRevision`, giữ ID official, từ chối adoption ngầm, chuyển family cũ sang chờ cleanup và chuyển từ singular sang manifest tương đương. HTTP proof ghi readiness 503 khi cấu hình running khác DB rồi phục hồi khi reconcile đúng. |
| ACC-MCLIENT-005 | `LOCAL_VERIFIED` cho đổi tên giữ family, disable→enable, remove→recreate, stale code/access/refresh và client Native độc lập trong tiến trình Kestrel. |
| ACC-MCLIENT-006 | `LOCAL_VERIFIED` cho SQL lock tại code issuance, exchange, refresh và Warehouse write, cả thứ tự write trước và sau ranh giới thu hồi. Trigger SQL gây lỗi cleanup thật, durable revocation vẫn có hiệu lực và retry hoàn tất sau khi gỡ trigger. |
| ACC-MCLIENT-007 | `LOCAL_VERIFIED` cho browser token và bearer response cách ly theo origin, union preflight, Native không có origin và không cấp quyền credentials. Regression cookie/CSRF chạy trong suite baseline. |

Lệnh targeted và browser từ root. Đặt `SAPI_SQL_TEST_CONNECTION` tới SQL synthetic có quyền tạo database, qua Windows Integrated Security trên laptop này. Dùng đường dẫn tới `playwright-core@1.57.0` đã cài và Chrome trên máy.

```powershell
dotnet tool restore
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-class '*ManagedClient*'
node scripts/managed-client-host-proof.mjs (Join-Path $env:TEMP 'sapi-00b-playwright/node_modules/playwright-core')
```

Targeted suite đạt 16/16, không skip. Integration suite mặc định cùng source đạt 224 PASS, 0 FAIL và 1 bài restore explicit được lọc theo cấu hình baseline. Browser runner trả `PASS`. OpenAPI export byte-match snapshot hiện có, SDK và fixture generation checks đạt, EF báo model khớp migration. Test .NET SDK đạt 19/19, TypeScript SDK 20/20, web probe 4/4 và contract tooling 6/6. Runbook trình bày plan/apply, explicit adoption và giới hạn rollback. [Runbook managed clients](../../operations/managed-clients.md)

Evidence tiến trình dùng IPv4 loopback. Đường IPv6, downgrade binary, restart giữa các lượt thu hồi managed và SQL mất kết nối riêng trong managed profile chưa được chạy ở increment này. SQL failure đã diễn tập tại bước cleanup. Rehearsal restore explicit của baseline không nằm trong lượt regression mặc định. GitHub CI không nằm trong tiêu chí chờ của lượt local này.

[oidc]: https://github.com/openiddict/openiddict-core/blob/7.10.1/src/OpenIddict.Core/Managers/OpenIddictApplicationManager.cs#L1420

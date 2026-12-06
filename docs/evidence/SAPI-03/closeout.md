# Milestone SAPI-03 — Warehouse CRUD và hai client độc lập

**CLOSED — 05/12/2026 (Asia/Bangkok), phạm vi Development proof một host với SQL synthetic.** Mã nguồn tích hợp cuối là [`fe553ec1f3c416c10de802c73fc2b46aac81fca3`](https://github.com/chung6a8m/serenity-api/commit/fe553ec1f3c416c10de802c73fc2b46aac81fca3). Đây **không phải production release**, không xác nhận protected CI. Chức năng được kiểm chứng dùng Serenity 10.12.0, OpenIddict 7.10.1, .NET SDK 10.0.404; source ứng dụng không patch Serenity core (0 patch theo kiểm kê increment).

## Đầu ra đã tích hợp

| Increment | Pull request / Main merge SHA | Phần bàn giao / proof nguồn |
| --- | --- | --- |
| SAPI-03A | [#10](https://github.com/chung6a8m/serenity-api/pull/10) · `d8f6114a1a80e62f77792e9514e2329c47c5300f` | Warehouse Create/List/Retrieve/Update/Delete bằng Serenity handlers, Row/UoW, audit và record scope, concurrency/sparse update, migration `20261205100000`, OpenAPI 1.2.0. [03A proof](../SAPI-03A/closeout.md) |
| SAPI-03B | [#11](https://github.com/chung6a8m/serenity-api/pull/11) · `fe553ec1f3c416c10de802c73fc2b46aac81fca3` | Web + CLI .NET độc lập với `@serenity-is/corelib`, CRUD, refresh/logout, phân biệt lỗi và giữ draft khi kết quả mutation chưa rõ. Web dùng family theo tab; native Windows dùng vault DPAPI. [03B proof](../SAPI-03B/closeout.md) |

Review threads của PR #10: 0; PR #11: 2, đều đã resolved. Hai finding P2 (Web HTTP 408 sau mutation có thể đã commit; CLI `new/edit` ghi đè draft) đã được sửa tại `fa25cb6f901b14452da6a5833b4a86e1263aaa48`, được review lại trên HEAD PR `aaa8947dc0f0532359e6b9594e7a79cdfe0f9583`. Các regression Chrome/Kestrel được ghi PASS local với hash log trong [hồ sơ 03B](../SAPI-03B/closeout.md). Không suy luận review thread resolved là bằng chứng chạy test.

## Main CI sau từng merge

| Merge | Workflow push | SQL Server/TestServer | SDK và tooling | Artifact |
| --- | --- | --- | --- | --- |
| 03A `d8f6114a1a80e62f77792e9514e2329c47c5300f` | [47396907691](https://github.com/chung6a8m/serenity-api/actions/runs/47396907691) · job `145264751901` | **186/186 PASS** | .NET 18/18; TypeScript 20/20; tooling 6/6; web/.NET probe build PASS | [15876565640](https://github.com/chung6a8m/serenity-api/actions/runs/47396907691/artifacts/15876565640) |
| 03B `fe553ec1f3c416c10de802c73fc2b46aac81fca3` | [47404201637](https://github.com/chung6a8m/serenity-api/actions/runs/47404201637) · job `145290292888` | **186/186 PASS** | .NET 19/19; TypeScript 20/20; web tests 3/3; tooling 6/6; web/.NET probe build PASS | [15878792038](https://github.com/chung6a8m/serenity-api/actions/runs/47404201637/artifacts/15878792038) |

Đã đối chiếu raw job logs của cả hai Main runs: mỗi job kết luận `success`, suite báo **0 failed, 0 skipped**; locked restore, build, OpenAPI regeneration/byte comparison, SDK test, probe build và SQL Server integration đều success. Build .NET **0 warnings, 0 errors**. **186/186 là số test của mỗi suite trên commit tích hợp, không cộng 186 + 186.** Snapshot OpenAPI từ host khớp `docs/contracts/api-v1.openapi.json`, hash SHA-256 local `375d92e7da0bde65774326110dc4f8ac32535d449e2f74a94b879251cc2f8b9d` theo [03B](../SAPI-03B/closeout.md).

| Artifact CI | Digest SHA-256 do GitHub Actions báo | Hết hạn (UTC) |
| --- | --- | --- |
| 03A `15876565640` | `d254a3bf5bc90ca56364c22e599bcd8d42182d19611421361a143383c90cddf3` | 2026-12-18 18:25:18 |
| 03B `15878792038` | `df0c8b1183acbabc43667e73588bcb74e5ec8bdb72671463a08dcf4d6578fa43` | 2026-12-18 19:06:34 |

Main runner là Ubuntu 24.04, .NET SDK 10.0.404, Node.js 26.13.1 và SQL Server 2022 Developer CU28 `16.0.4325.4` từ image `mcr.microsoft.com/mssql/server:2022-CU28-ubuntu-22.04@sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f`. Cách chạy được định nghĩa trong [workflow](../../../.github/workflows/bootstrap.yml) và [bootstrap runbook](../../operations/bootstrap.md). **Đã tải trực tiếp cả hai ZIP artifacts, kiểm tra tính toàn vẹn từng entry và tính lại SHA-256 từ bytes ZIP**: 03A có 15 entry, khớp digest `d254a3bf5bc90ca56364c22e599bcd8d42182d19611421361a143383c90cddf3`; 03B có 16 entry, khớp digest `df0c8b1183acbabc43667e73588bcb74e5ec8bdb72671463a08dcf4d6578fa43`. Đã đọc `tests.txt`, `.NET SDK`, TypeScript/web results và `build.txt` ngay trong ZIP, đối chiếu 186/186, 18/18 hoặc 19/19, 20/20, 3/3 khi có, 0 failed/skip và 0 warning/error. Hai tệp `api-v1.openapi.json` trong ZIP cùng có SHA-256 `375d92e7da0bde65774326110dc4f8ac32535d449e2f74a94b879251cc2f8b9d`. Đây là xác minh độc lập **artifact bytes và nội dung receipts**, không phải tự chạy lại SQL/Windows E2E. Nhánh `main` không bật branch protection ở lần kiểm tra, nên đây là `CI_VERIFIED`, không phải `PROTECTED CI VERIFIED`.

## Nghiệm thu được phép kết luận

| Nhóm | Mã | Kết luận |
| --- | --- | --- |
| Warehouse CRUD, phạm vi bản ghi, transaction/concurrency | `ACC-WH-001`–`004` | **4 PASS · LOCAL_VERIFIED** theo [03A](../SAPI-03A/closeout.md) |
| Revoke đi cùng giao dịch ghi | `ACC-REVOKE-012` | **1 PASS · LOCAL_VERIFIED** theo [03A](../SAPI-03A/closeout.md) |
| Web + native workflow, refresh, logout, token safety | `ACC-CLIENT-003`–`006` | **4 PASS · LOCAL_VERIFIED** theo [03B](../SAPI-03B/closeout.md) |
| Kiểm tra hiệu lực test bằng mutant có chủ đích | `ACC-MUTATION-005` (dùng chung 02A/03A) | **NOT_VERIFIED** · không tính vào 9 ID PASS |

Tổng cộng **9/9 acceptance ID chức năng trong lát cắt 03A/03B có PASS local**; Main CI xác nhận source đã merge và bộ regression tương ứng, **không nâng proof Chrome/SQL Windows/DPAPI thành CI E2E**. Mục `ACC-MUTATION-005` là kiểm thử đối kháng nhằm đo sức mạnh phát hiện lỗi của suite, không phải một finding bảo mật đã quan sát; chưa có raw mutant run. Giữ nguyên `NOT_VERIFIED` và yêu cầu hoàn thành trước khi xét đóng baseline SAPI-04B; milestone này chỉ đóng phạm vi functional Development proof, không tuyên bố toàn bộ backlog verification hoàn tất.

## Giới hạn và ranh giới

- Local E2E của hai client chạy Chrome/Playwright, Kestrel HTTPS, SQL Server Developer 14.0.2150.2 và Windows 11; raw logs ở thư mục `artifacts/sapi03b/`/`artifacts/sapi03b-review/` trên máy chạy, các hash đã ghi ở child closeouts. Không có chứng cứ tự chạy Chrome, vault Windows DPAPI hay PKCE browser E2E trong Main CI.
- `503` của web client được giả lập ở browser; lỗi security authority trả `503` thật đã được kiểm tra riêng bằng SQL/TestServer. Hành vi CLI nhận `503` trực tiếp từ Kestrel và lost refresh ACK của native qua SQL/Kestrel vẫn **NOT_VERIFIED**. TLS fixture của native không phải bằng chứng thay thế cả hai tình huống đó.
- Mutation command sau timeout/HTTP 408 phải **đối chiếu kết quả** trước khi phát lại, theo contract hiện có; không có cơ chế idempotency nghiệp vụ chung. Draft được giữ theo subject, và thay đổi người dùng không thừa kế session/draft cũ.
- API giới hạn trong Development, một host, SQL synthetic; chưa có production key lifecycle, restore security state, HA, load/soak, telemetry vận hành hay hướng dẫn nâng cấp thực nghiệm. Những đầu ra thuộc SAPI-04; không gộp vào số PASS của SAPI-03.
- OpenAPI **1.2.0** có mười operation, SDK TypeScript/.NET độc lập. File/upload/export, admin/demo và DynamicData ngoài phạm vi vẫn đóng; không tự mở khi đưa Warehouse vào sản phẩm.

## Bàn giao SAPI-04A

Tiếp theo triển khai [SAPI-04A](../../roadmap/increments.md#sapi-04a--recovery-và-vận-hành-một-host) từ `main` đã tích hợp: restart giữ trạng thái phiên và khóa, key rollover, restore không hồi sinh session đã thu hồi, lỗi SQL/revocation worker, telemetry và đóng gói. Tiếp tục theo dõi `ACC-MUTATION-005` (bắt buộc giải quyết trước final baseline closeout SAPI-04B) và các giới hạn native E2E trong roadmap/backlog phù hợp. Nếu hành vi sai được phát hiện, mở increment sửa riêng, không hồi tố chuyển NOT_VERIFIED thành PASS.

**Phân biệt cuối cùng:** mã nguồn đã merge, local E2E đạt, Main CI đạt và production readiness là bốn kết luận khác nhau. Closeout này là thay đổi Markdown; mọi runtime claim ở trên vẫn trỏ đến hai source merge SHAs, không trỏ đến commit tài liệu về sau.

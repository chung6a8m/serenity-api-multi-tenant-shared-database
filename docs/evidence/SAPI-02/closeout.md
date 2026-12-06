# Milestone SAPI-02 — API boundary, OpenAPI và SDK closeout

**CLOSED — 05/12/2026 (Asia/Bangkok).** Phạm vi: một host Development, SQL synthetic; **không phải production release**. Source tích hợp cuối: [`a13c08159eddfd4cb8e07115564e6d597b17ac79`](https://github.com/chung6a8m/serenity-api/commit/a13c08159eddfd4cb8e07115564e6d597b17ac79). Serenity 10.12.0, OpenIddict 7.10.1, EF Core 10.0.15, .NET SDK 10.0.404. Diff từ SAPI-01 main tới SAPI-02 main chỉ thay đổi mã ứng dụng, clients, tests, tooling và tài liệu; không có patch Serenity core.

## Các increment đã tích hợp

| Increment | PR | Phạm vi bàn giao | Hồ sơ |
| --- | --- | --- | --- |
| SAPI-02A | [#7](https://github.com/chung6a8m/serenity-api/pull/7) | HTTP 401/403/error envelope, bearer-only API, route-scoped CSRF, CORS, `/me` và session `no-store` | [02A](../SAPI-02A/closeout.md) |
| SAPI-02B | [#8](https://github.com/chung6a8m/serenity-api/pull/8) | Host OpenAPI 3.1, SDK TypeScript/.NET độc lập, JSON number/nullable/presence, transport HTTPS và cookie/redirect isolation | [02B](../SAPI-02B/closeout.md) |
| SAPI-02C | [#9](https://github.com/chung6a8m/serenity-api/pull/9) | Lookup scoped, paging/body/filter/sort bounds, endpoint inventory, owner hard-delete policy | [02C](../SAPI-02C/closeout.md) |

Review threads của PR #7–#9 đều đã resolved tại thời điểm closeout. PR #8 có ba thread được resolved sau khi đối chiếu SDK transport HTTPS và local Chrome/.NET probe evidence trên source sau fix; không coi trạng thái thread là bằng chứng thay cho runtime checks.

## Main CI sau từng merge

| Increment | Main merge SHA | Push workflow | SQL/TestServer | SDK và tooling trên Main | Artifact |
| --- | --- | --- | --- | --- | --- |
| 02A | `d52a868d427f96f5ca3736e658fca230d1b9be4c` | [47369603343](https://github.com/chung6a8m/serenity-api/actions/runs/47369603343) | **125/125 PASS**, 0 fail/skip | Chưa có bước SDK/tooling 02B | [15857922755](https://github.com/chung6a8m/serenity-api/actions/runs/47369603343/artifacts/15857922755) |
| 02B | `8b7da11dd91281730785d44e223a3c49d084bdf1` | [47381179602](https://github.com/chung6a8m/serenity-api/actions/runs/47381179602) | **140/140 PASS**, 0 fail/skip | .NET SDK 17/17, TypeScript SDK 19/19, tooling 5/5 PASS | [15863667953](https://github.com/chung6a8m/serenity-api/actions/runs/47381179602/artifacts/15863667953) |
| 02C | `a13c08159eddfd4cb8e07115564e6d597b17ac79` | [47389967984](https://github.com/chung6a8m/serenity-api/actions/runs/47389967984) | **170/170 PASS**, 0 fail/skip | .NET SDK 17/17, TypeScript SDK 19/19, tooling 6/6 PASS | [15868309487](https://github.com/chung6a8m/serenity-api/actions/runs/47389967984/artifacts/15868309487) |

Đã đọc raw GitHub Actions job logs `145168606252`, `145209409529`, `145240376482`: cả ba job kết luận success, checkout đúng full merge SHA, restore/build và các bước có mặt trong workflow đều success. Ở 02C, snapshot OpenAPI tái xuất khớp byte theo `cmp`, SHA-256 `c6e8621a20c1649c583becc914571b32c325b1f16d9ee24747bd5dd18d91fff1`; build host và .NET probe không lỗi/cảnh báo, web probe build thành công. Test chạy SQL Server thật từ Docker, không dùng EF in-memory làm bằng chứng thay thế.

Main runner: Ubuntu 24.04, .NET SDK 10.0.404, Node.js 26.13.1, SQL Server 2022 Developer CU28 (ProductVersion `16.0.4325.4`), OCI image pin `sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f`. Mệnh lệnh và bước chạy nằm trong [bootstrap.yml](../../../.github/workflows/bootstrap.yml): locked restore, build, OpenAPI snapshot/comparator, SDK suites, web/.NET probe builds và SQL integration tests. **170/170 là suite tích hợp cuối, không cộng 125 + 140 + 170.**

| Artifact | SHA-256 GitHub Actions metadata | Expires (UTC) |
| --- | --- | --- |
| `15857922755` | `7db967936f2143dc74c6e9b8fed368da63cb775be10838d059d63b4b73d35ef8` | `2026-12-18T15:55:20Z` |
| `15863667953` | `6c98539122598a0053388f25925cc55a3ac8cd2b4ea99e6ee95ebba335266148` | `2026-12-18T16:57:27Z` |
| `15868309487` | `a12d93f41dbeff2a84bd43621bc089d09c38cc5cd8739eec9ea5269bb2957797` | `2026-12-18T17:45:57Z` |

**Giới hạn verification:** job logs và artifact metadata/digests đã được đối chiếu; ZIP artifacts chưa được tải, giải nén và băm lại độc lập. Chrome/Kestrel HTTPS, process/refresh và local SQL trên Windows 11 (SQL Server 14.0.2150.2) là LOCAL_VERIFIED theo child closeouts; Main CI chỉ chạy browser/.NET probe **build**, không chạy lại toàn bộ browser PKCE E2E. Branch `main` không có branch-protection tại lần kiểm tra; không gọi đây là Protected CI. Closeout này thay đổi Markdown, nên các runtime results trỏ về source đã chạy `a13c081`, không tự gắn run cũ vào commit docs.

## Acceptance và hợp đồng đã bàn giao

| Nhóm | Các ID | Trạng thái trong phạm vi đã kiểm chứng |
| --- | --- | --- |
| HTTP boundary | `ACC-BOUNDARY-001`–`005` | **5 PASS · LOCAL_VERIFIED** — bearer/cookie isolation, challenge, 401/403, CSRF, CORS, lỗi OAuth và `503` security authority |
| OpenAPI/SDK | `ACC-CONTRACT-001`–`006` | **6 PASS · LOCAL_VERIFIED** — JSON/presence, số và ngày, actual host schema, hai SDK, cache isolation, breaking diff |
| Lookup và limits | `ACC-BOUNDARY-006`, `ACC-FILES-001`, `ACC-FILES-003` | **3 PASS · LOCAL_VERIFIED** — giới hạn query và lookup quyền đọc, endpoint/field/criteria allowlist |
| File capability | `ACC-FILES-002` | **NOT_APPLICABLE · LOCAL_VERIFIED** — upload/download và static file paths không được publish |
| Mutation shared | `ACC-MUTATION-005` | **NOT_VERIFIED** — marker chung SAPI-02A/SAPI-03A, chưa hoàn tất mutation proof cho record scope/CSRF |

Trong 15 acceptance ID chính của SAPI-02: **14 PASS và 1 NOT_APPLICABLE**; không tính `ACC-MUTATION-005` là PASS. Giữ nguyên status/provenance từng hàng ở [acceptance matrix](../../verification/acceptance-matrix.md). SQL write sparse update, transaction rollback, write/revoke race `ACC-REVOKE-012` và các mục `ACC-WH-*` thuộc SAPI-03A, hiện NOT_VERIFIED. CI SQL suite không tự nâng các proof browser và mutation local lên CI_VERIFIED.

### Contract cho client độc lập

- [OpenAPI v1](../../contracts/api-v1.openapi.json) phiên bản **1.1.0**, bảy operation đang publish; generated TypeScript/.NET clients không cần `@serenity-is/corelib` hoặc assembly Serenity UI. API giữ JSON PascalCase, error envelope, omitted/null distinction và explicit bearer scheme.
- `/api/v1/Warehouse/Lookup` áp dụng cùng quyền `Warehouse:Read` và read scope với List/Retrieve; trả ID/tên, `More` và `Cache-Control: no-store`. List default 50, max 200; body JSON mặc định 16 KiB, SQL command timeout 5 giây theo Development proof. Kiểm kê các endpoint mẫu/file/export/DynamicData/DynJS đã đóng ở [endpoint inventory](../SAPI-02C/endpoint-inventory.md).
- SDK transport chỉ nhận HTTPS; TypeScript gửi `credentials: omit`, `redirect: error`; .NET sở hữu HTTP handler với cookie và tự redirect tắt. Lỗi non-JSON/redirect/ambiguous refresh không được biến thành retry mutation tự động.
- Migration `20261204160000` bắt buộc trước khi chạy host 02C. Khi Warehouse đã gán `ReadOwnerUserId`, hard-delete user sở hữu bị chặn bởi FK NO ACTION (SQL 547); chính sách đã chọn là deactivate để giữ scope và revoke, **không** tự SET NULL làm bản ghi riêng thành shared. Xem [hướng dẫn nâng cấp](../../operations/bootstrap.md#nâng-cấp-proof-lên-sapi-02c) và [owner deletion policy](../../operations/bootstrap.md#vô-hiệu-hóa-hoặc-xóa-tài-khoản-có-warehouse).

## Giới hạn và handoff SAPI-03A

- Profile đã kiểm chứng là **Development synthetic one-host**, không có production signing-key rollover, topology nhiều host, backing store backup/restore hay deployment hardening; các việc này vẫn thuộc SAPI-04.
- `ACC-MUTATION-005` chưa đủ bằng chứng mutation; `ACC-REVOKE-012`, `ACC-WH-001`–`004` còn NOT_VERIFIED. Không đổi acceptance row để làm đẹp closeout.
- File/upload/export, admin/demo và DynamicData routes đóng, không suy ra hỗ trợ sản phẩm; mở lại phải có inventory, quyền, giới hạn, contract và tests tương ứng.
- **Tiếp theo: SAPI-03A — Warehouse CRUD** (NOT_STARTED), triển khai trên PR độc lập từ `main` mới nhất: native Serenity Create/Update/Delete, audit/server-owned fields, sparse update, uniqueness/concurrency, rollback, record-scope và race revoke–write. Sau đó mới SAPI-03B hai client nghiệp vụ đầy đủ.

Closeout chỉ cập nhật tài liệu và links. Kết quả runtime vẫn gắn với source đã chạy; việc merge source, status trên roadmap và CI evidence là ba thông tin khác nhau.

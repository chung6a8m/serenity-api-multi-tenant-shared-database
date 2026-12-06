# serenity-api-multi-tenant-shared-database

**Repository chính:** https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database

Dự án kế thừa nguyên trạng baseline `serenity-api` tại commit `288a1c714e9f9d206705ef6227654c017e6a33fd` để phát triển Web API + independent clients đa tenant **trên một SQL Server shared database**. Xem [Multi-tenant project index](docs/tenancy/README.md), [ADR](docs/tenancy/ADR-001-shared-database.md), [roadmap](docs/tenancy/roadmap.md) và [acceptance](docs/tenancy/acceptance.md).

> **Trạng thái MTSD:** luồng hai tenant có trên profile Development proof, gồm tenant auth, Warehouse, Administration, OpenAPI v2 và SDK. Default và managed giữ v2 đóng. Xem trạng thái kiểm chứng và quyết định activation trong [roadmap MTSD](docs/tenancy/roadmap.md). Các hồ sơ SAPI bên dưới là bằng chứng lịch sử của repository nguồn.

---

# serenity-api

Web API trên .NET 10, tái sử dụng Serenity và Serene, phục vụ các client phát triển độc lập.

**[SAPI-10 — Cached Reference Lookup](docs/roadmap/cached-reference-lookups.md)** thêm `POST /api/v1/Administration/Role/Reference` và helper cache bộ nhớ tùy chọn cho SDK TS/.NET 1.10.0. Danh mục Role giới hạn 500 bản ghi, phục vụ sau kiểm tra quyền hiện hành. [Kết quả kiểm chứng](docs/evidence/SAPI-10/closeout.md). [ADR-006](docs/decisions/ADR-006-cached-reference-lookups.md) · [Contract](docs/contracts/cached-reference-lookup-api.md) · [Acceptance](docs/verification/cached-reference-lookups-acceptance.md) · [Codex plan](docs/superpowers/plans/2026-12-06-sapi-10-cached-reference-lookups.md).

**[SAPI-09 — Permission Tree Catalog API/SDK](docs/roadmap/permission-tree.md)** bổ sung `Permission/Tree` từ Serenity permission catalog và SDK 1.9.0. Kết quả theo acceptance ID nằm trong [closeout](docs/evidence/SAPI-09/closeout.md). [ADR-005](docs/decisions/ADR-005-permission-tree-catalog.md) · [Contract](docs/contracts/permission-tree-api.md).

**[SAPI-08 — Reusable Lookup Infrastructure](docs/roadmap/reusable-lookups.md)** đã merge vào main qua PR #35, thêm Role Lookup và giữ Warehouse Lookup. Xem [closeout](docs/evidence/SAPI-08/closeout.md) để biết evidence thực tế; merge không tương đương production acceptance. [ADR-004](docs/decisions/ADR-004-reusable-lookup-api.md).

**[SAPI-05–07 — Managed clients và Administration API/SDK](docs/roadmap/managed-clients-and-administration.md)** đã merge vào `main` qua PR #21–#28, kết thúc tại [`5ad38d3`](https://github.com/chung6a8m/serenity-api/commit/5ad38d3239f0c0c0a2824b79e56c874d84c8fc95). Bằng chứng cho tám increment giữ mức `LOCAL_VERIFIED`. SAPI-07F đã merge qua PR #31. SQL CI đã phục hồi; PR #32 và [Main CI #47545388352](https://github.com/chung6a8m/serenity-api/actions/runs/47545388352) tại `74ac9e67` đều đạt `CI_VERIFIED` ở phạm vi regression (281 PASS, 0 FAIL, 1 explicit skip). [Hồ sơ phục hồi CI](docs/evidence/SAPI-05-07/ci-recovery.md). [Closeout và phạm vi kiểm chứng của 46 acceptance ID](docs/evidence/SAPI-05-07/closeout.md).

**[Baseline SAPI-00–04 đã CLOSED](docs/evidence/SAPI-00-04/closeout.md)** — 05/12/2026, trong phạm vi Development/synthetic một host (không phải production). [SAPI-04 milestone](docs/evidence/SAPI-04/closeout.md) đóng sau PR [#13](https://github.com/chung6a8m/serenity-api/pull/13) và [#14](https://github.com/chung6a8m/serenity-api/pull/14) merge. Source tại closeout baseline `72c6fe602227439c97ca7d156823b28f1a5d0d17`; [Main CI #47477817573](https://github.com/chung6a8m/serenity-api/actions/runs/47477817573) SUCCESS: SQL/TestServer **197 PASS**, **1 explicit skipped** (restore riêng **1/1 local**), .NET SDK **19/19**, TypeScript **20/20**, web **3/3**, tooling **6/6**. Vẫn giữ mục tiêu **0 patch Serenity core**; evidence Windows/Chrome/SQL rehearsal là `LOCAL_VERIFIED`, Main CI là `CI_VERIFIED` không protected.

**[SAPI-03 đã CLOSED](docs/evidence/SAPI-03/closeout.md)** trong phạm vi Development proof: PR #10–#11 đã merge; Main CI trên `fe553ec1f3c416c10de802c73fc2b46aac81fca3` đạt SQL/TestServer 186/186, .NET SDK/native 19/19, TypeScript 20/20, web 3/3 và tooling 6/6, 0 fail/skip. Warehouse CRUD sử dụng Serenity handlers/UoW, OpenAPI 1.2.0 và hai client độc lập. Chín acceptance ID chức năng đạt PASS · LOCAL_VERIFIED; mutation `ACC-MUTATION-005` có bằng chứng record scope tại [SAPI-04B](docs/evidence/SAPI-04B/closeout.md#acc-mutation-005--oracle-phạm-vi-bản-ghi). [Hồ sơ milestone](docs/evidence/SAPI-03/closeout.md).

**[SAPI-02 đã CLOSED](docs/evidence/SAPI-02/closeout.md) trong phạm vi Development proof** sau khi PR #7–#9 merge và Main CI đạt lần lượt 125/125, 140/140, 170/170 SQL/TestServer tests. Host công bố OpenAPI 3.1 phiên bản 1.1.0 (bảy operation), SDK TypeScript/.NET độc lập và Lookup Warehouse có giới hạn, cùng phạm vi đọc với List/Retrieve. Xem [hồ sơ milestone](docs/evidence/SAPI-02/closeout.md), [kiểm kê endpoint](docs/evidence/SAPI-02C/endpoint-inventory.md) và [hướng dẫn bootstrap](docs/operations/bootstrap.md).

## Quyết định nền

- Một ASP.NET Core host, chia module; Serenity phụ trách Rows, handlers, behaviors, transaction và quyền nghiệp vụ.
- Serenity framework `10.12.0`; Serene source lấy từ cùng commit được pin. Phiên bản package template được xác minh riêng, không suy ra từ phiên bản framework.
- OpenIddict Authorization Code + PKCE, JWT access token ngắn hạn và refresh token; giữ user/role/permission của Serene.
- Store chính thức của OpenIddict dùng một EF Core `AuthDbContext` riêng; dữ liệu nghiệp vụ tiếp tục dùng Serenity.
- Business API chọn bearer scheme rõ ràng; giữ một giao diện đăng nhập phía server và có thể dùng Serene administration.
- Client gọi HTTP/JSON qua hợp đồng được kiểm chứng, không bắt buộc dùng `@serenity-is/corelib`.
- Mục tiêu **0 patch Serenity core** đã được chứng minh trong [baseline SAPI-00–04](docs/evidence/SAPI-00-04/closeout.md); tiếp tục giữ và kiểm chứng ở các increment sau.

## Đọc theo thứ tự

| Tài liệu | Nội dung |
| --- | --- |
| [Quyết định của chủ dự án](docs/decisions/owner-decisions.md) | Phạm vi đã chấp thuận và các lựa chọn triển khai ban đầu |
| [Kiến trúc](docs/architecture/overview.md) | Ranh giới module, dependencies và chiến lược tái sử dụng |
| [Roadmap](docs/roadmap/README.md) | Thứ tự triển khai và trạng thái hiện tại |
| [Các increment](docs/roadmap/increments.md) | Mục tiêu, phạm vi, đầu ra và điều kiện hoàn thành từng bước |
| [Managed clients và Administration](docs/roadmap/managed-clients-and-administration.md) | Phạm vi/parity, thiết kế API/SDK và dependency SAPI-05–07 |
| [Xác thực và vòng đời phiên](docs/security/authentication-lifecycle.md) | JWT, refresh, thu hồi, password hashing và account state |
| [API contract](docs/contracts/api-contract.md) | Routes, serialization, errors, quyền và giới hạn |
| [Client integration](docs/contracts/client-integration.md) | SPA, desktop, SDK và xử lý lỗi/refresh |
| [Acceptance matrix](docs/verification/acceptance-matrix.md) | Các tình huống nghiệm thu và trạng thái bằng chứng |
| [Evidence policy](docs/verification/evidence-policy.md) | Cách ghi nhận kết quả, provenance và giới hạn xác nhận |
| [Deployment và nâng cấp](docs/operations/deployment-and-upgrades.md) | Migration, khóa, restart, CI và compatibility |
| [Upstream baseline](docs/references/upstream-baseline.md) | Nguồn đã đối chiếu, phiên bản và các điểm chưa kiểm chứng |
| [Milestone SAPI-04](docs/evidence/SAPI-04/closeout.md) | Main post-merge CI, 04A/04B, upgrade/restore evidence và giới hạn |
| [Baseline SAPI-00–04](docs/evidence/SAPI-00-04/closeout.md) | Tổng hợp cả năm milestone, acceptance và handoff |
| [Kế hoạch SAPI-00](docs/superpowers/plans/2026-12-04-sapi-00-proof.md) | Công việc cụ thể cho ba increment chứng minh kiến trúc |

## ADR

- [ADR-001: Tái sử dụng Serenity](docs/decisions/ADR-001-serenity-reuse.md).
- [ADR-002: Xác thực bằng OpenIddict](docs/decisions/ADR-002-authentication.md).
- [ADR-003: Hợp đồng cho client độc lập](docs/decisions/ADR-003-independent-api-contract.md).
- [ADR-004: Reusable paged lookup](docs/decisions/ADR-004-reusable-lookup-api.md).
- [ADR-005: Permission Tree Catalog](docs/decisions/ADR-005-permission-tree-catalog.md).
- [ADR-006: Cached Reference Lookup chọn lọc](docs/decisions/ADR-006-cached-reference-lookups.md).

## Baseline và các increment tiếp theo

**SAPI-00A** thiết lập host từ Serene source đã pin và toolchain tái lập. **SAPI-00B** chứng minh luồng đăng nhập → principal → quyền → Warehouse/List. [**SAPI-00C**](docs/evidence/SAPI-00C/closeout.md) chứng minh contract đọc Warehouse và luồng PKCE từ hai client độc lập.

**[SAPI-01A — Membership và password policies](docs/evidence/SAPI-01A/closeout.md)**, **[SAPI-01B — Token, refresh và thời hạn phiên](docs/evidence/SAPI-01B/closeout.md)** và **[SAPI-01C — Thu hồi phiên và trạng thái tài khoản](docs/evidence/SAPI-01C/closeout.md)** đã CLOSED sau khi PR #4–#6 merge và Main CI lần lượt đạt 60/60, 84/84, 110/110. Xem [hồ sơ milestone SAPI-01](docs/evidence/SAPI-01/closeout.md) để phân biệt CI và local proofs. Từng increment ứng dụng có PR riêng theo [AGENTS.md](AGENTS.md).

**SAPI-02A — HTTP/CSRF**, **SAPI-02B — OpenAPI/SDK** và **SAPI-02C — Lookup/limits/inventory** đã CLOSED theo [hồ sơ SAPI-02](docs/evidence/SAPI-02/closeout.md). CI trên source tích hợp cuối xác nhận SQL/TestServer 170/170, .NET SDK 17/17, TypeScript SDK 19/19 và tooling 6/6. Các chứng minh Chrome/Kestrel HTTPS của SAPI-02 giữ mức LOCAL_VERIFIED.

**SAPI-03A và SAPI-03B đã CLOSED** theo [closeout tích hợp](docs/evidence/SAPI-03/closeout.md). [Warehouse CRUD](docs/evidence/SAPI-03A/closeout.md) sử dụng Serenity handlers, optimistic concurrency, audit và record scope. [Web client](clients/web-probe/README.md) và [CLI .NET](clients/dotnet-probe/README.md) dùng OpenAPI 1.2.0, xử lý refresh, phân quyền và bản nháp theo subject; chi tiết local E2E tại [SAPI-03B](docs/evidence/SAPI-03B/closeout.md).

**[SAPI-04A CLOSED](docs/evidence/SAPI-04A/closeout.md)** trong phạm vi synthetic, gồm bản publish một host, restart Kestrel, rollover khóa, backup/restore SQL và khôi phục cleanup; Main CI đã đạt sau PR #13 merge. [Hồ sơ SAPI-04A](docs/evidence/SAPI-04A/closeout.md) · [Runbook](docs/operations/sapi-04a-recovery.md).

**[SAPI-04B CLOSED](docs/evidence/SAPI-04B/closeout.md)** với rehearsal OpenIddict, rollback package/schema trên SQL thật, kiểm chứng lại Warehouse web/CLI .NET, review evidence và Main CI sau PR #14 merge. [Hồ sơ SAPI-04B](docs/evidence/SAPI-04B/closeout.md) · [Runbook bàn giao](docs/operations/sapi-04b-handoff.md).

## Phạm vi repository

- Repo baseline nguồn (tài liệu lịch sử): [chung6a8m/serenity-api](https://github.com/chung6a8m/serenity-api). Repo chính cho MTSD: [serenity-api-multi-tenant-shared-database](https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database).
- Bối cảnh dự án nguồn: `serenity-v10-api`; các increment multi-tenant theo `docs/tenancy/roadmap.md`.
- Tài liệu chính viết bằng tiếng Việt; API identifiers và tên lớp dùng tiếng Anh.
- Mọi thông tin kiểm chứng runtime được ghi theo commit cụ thể; không suy ra kết quả từ việc tài liệu đã được commit.

Repository này chưa công bố giấy phép riêng cho mã của chủ dự án. Khi đưa source từ upstream vào, giữ nguyên các thông báo giấy phép tương ứng; không mặc định gói Pro/StartSharp nằm trong phạm vi mã nguồn công khai.

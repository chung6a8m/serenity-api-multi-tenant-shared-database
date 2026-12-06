# Closeout toàn bộ baseline SAPI-00–04

**CLOSED — 05/12/2026 (Asia/Bangkok).** Đây là **development/synthetic one-host baseline**, không phải phê duyệt sản phẩm hay production rollout. Đã triển khai và tích hợp **13 increment** từ SAPI-00A đến SAPI-04B (5 milestone); các PR nghiệp vụ #1–#11 và #13–#14 đã merge, PR #12 đóng hồ sơ SAPI-03. Thay đổi tài liệu closeout này không làm thay đổi source chạy thử.

**Source ứng dụng đã tích hợp cuối:** [`72c6fe602227439c97ca7d156823b28f1a5d0d17`](https://github.com/chung6a8m/serenity-api/commit/72c6fe602227439c97ca7d156823b28f1a5d0d17), từ [PR #14](https://github.com/chung6a8m/serenity-api/pull/14). [Main workflow #47477817573](https://github.com/chung6a8m/serenity-api/actions/runs/47477817573) **success** trên đúng SHA này.

## Năm milestone và mốc chứng cứ

| Milestone | Các increment, PR | Source tích hợp có proof | Main CI ở mốc cuối | Hồ sơ |
| --- | --- | --- | --- | --- |
| **SAPI-00 · CLOSED** — kiến trúc, host, auth và hai read probes | 00A–00C, PR [#1](https://github.com/chung6a8m/serenity-api/pull/1)–[#3](https://github.com/chung6a8m/serenity-api/pull/3) | `02fea5886b108fba25ef2668de24354c2a26878e` | [#47323277653](https://github.com/chung6a8m/serenity-api/actions/runs/47323277653): SQL **42/42** | [00](../SAPI-00/closeout.md) |
| **SAPI-01 · CLOSED** — membership, refresh, revoke | 01A–01C, PR [#4](https://github.com/chung6a8m/serenity-api/pull/4)–[#6](https://github.com/chung6a8m/serenity-api/pull/6) | `7f25cf28e82a944134d1599e7419ca9586e8580a` | [#47357404185](https://github.com/chung6a8m/serenity-api/actions/runs/47357404185): SQL **110/110** | [01](../SAPI-01/closeout.md) |
| **SAPI-02 · CLOSED** — HTTP boundary, OpenAPI/SDK, lookup/limits | 02A–02C, PR [#7](https://github.com/chung6a8m/serenity-api/pull/7)–[#9](https://github.com/chung6a8m/serenity-api/pull/9) | `a13c08159eddfd4cb8e07115564e6d597b17ac79` | [#47389967984](https://github.com/chung6a8m/serenity-api/actions/runs/47389967984): SQL **170/170** | [02](../SAPI-02/closeout.md) |
| **SAPI-03 · CLOSED** — Warehouse CRUD và web/.NET clients | 03A–03B, PR [#10](https://github.com/chung6a8m/serenity-api/pull/10), [#11](https://github.com/chung6a8m/serenity-api/pull/11); docs PR [#12](https://github.com/chung6a8m/serenity-api/pull/12) | `fe553ec1f3c416c10de802c73fc2b46aac81fca3` | [#47404201637](https://github.com/chung6a8m/serenity-api/actions/runs/47404201637): SQL **186/186**, SDK/web/tooling xanh | [03](../SAPI-03/closeout.md) |
| **SAPI-04 · CLOSED** — recovery, nâng cấp/rollback và handoff | 04A–04B, PR [#13](https://github.com/chung6a8m/serenity-api/pull/13), [#14](https://github.com/chung6a8m/serenity-api/pull/14) | `72c6fe602227439c97ca7d156823b28f1a5d0d17` | [#47477817573](https://github.com/chung6a8m/serenity-api/actions/runs/47477817573): SQL **197 PASS**, **1 explicit skipped** | [04](../SAPI-04/closeout.md) |

Các số SQL là snapshot hồi quy trên từng commit, **không cộng dồn** thành số test độc lập. Main run cuối: `dotnet build` 0 warning/0 error; SQL/TestServer **197 PASS / 0 fail / 1 explicit skipped**; .NET SDK **19/19**, TypeScript **20/20**, web **3/3**, tooling **6/6**; OpenAPI 1.2.0 so byte thành công. Ca restore explicit kiểm tra riêng **1/1 PASS local**, không tính vào Main CI. Run và artifacts của GitHub là **CI_VERIFIED** ở mốc code; Chrome/Windows/SQL rehearsal/mutation ghi `LOCAL_VERIFIED`. `main` không có branch protection trong lần kiểm tra này.

## Những năng lực baseline đã bàn giao

- **0 patch Serenity core** theo inventory: một .NET 10 host dùng Serene membership, Serenity Rows/handlers/UoW/permission và official OpenIddict EF Core store; không fork core, không làm lại CRUD engine.
- **OpenIddict Authorization Code + PKCE** với bearer JWT 5 phút, refresh rotation, idle 7 ngày, absolute session 30 ngày, revocation và account/security revision bền vững; kiểm chứng session/revoke/recovery trên SQL thật. Các thời hạn là baseline configuration, không phải cam kết topology production.
- **Contract client độc lập:** OpenAPI **3.1 / contract 1.2.0**, 10 operations, PascalCase, omitted/null semantics, HTTP 401/403, giới hạn lọc/truy vấn/lookup; SDK TypeScript/.NET không cần `@serenity-is/corelib`.
- **Warehouse vertical slice:** native Serenity Create/List/Retrieve/Update/Delete, audit, optimistic concurrency, record scope, sparse update, permission, transaction rollback và xử lý race revoke/write.
- **Hai client:** web Chrome/PKCE và Windows CLI .NET với vault DPAPI, cùng API/SDK, refresh/logout, giữ draft và không replay blind mutation sau timeout; phạm vi E2E theo [03B](../SAPI-03B/closeout.md).
- **Handoff/operations:** restart managed host, key overlap/rollover, backup/restore với invalidation trước khi mở traffic, readiness/fail-closed, logging không lộ bí mật, package manifests, rollback rehearsal OpenIddict **7.10.1 → 8.0.0-preview.8.3250 → 7.10.1**. Preview **không** được đưa vào baseline production pin.

## Acceptance và ranh giới diễn giải

Theo [acceptance matrix](../../verification/acceptance-matrix.md) và closeout năm milestone: **69 ID chức năng có PASS theo phạm vi local đã ghi**, gồm SAPI-00: 11, SAPI-01: 27, SAPI-02: 14, SAPI-03: 9, SAPI-04: 8; **1 ID `ACC-FILES-002` NOT_APPLICABLE** vì file surface đóng. Đây là số lượng **acceptance IDs**, không phải test case, cũng không đồng nghĩa 69 E2E trên Main CI.

Các mutant `ACC-MUTATION-001/002/003/006` được ghi PASS local trong hồ sơ con. `ACC-MUTATION-004` có bằng chứng nhánh **cache quyền**, nhưng **mutant username chưa kiểm chứng**. `ACC-MUTATION-005` có bằng chứng **record-scope mutant** (đỏ khi bỏ guard, xanh khi khôi phục), còn **mutant CSRF riêng chưa chạy**; các regression CSRF âm thông thường đã PASS. Bổ sung [hồi quy HTTP trên SQL Server thật](../auth-defensive-regressions/closeout.md) cho username (`1/1`) và login, consent, logout (`3/3`), đều `LOCAL_VERIFIED`. Chín đối chứng âm tại lớp test có `LOCAL_VERIFIED` trong cùng hồ sơ. Hai mutant riêng tiếp tục `NOT_VERIFIED`.

Phạm vi closure **không bao gồm**: production readiness, protected CI, hệ thống multi-host/HA, RTO/RPO ở hạ tầng đích, ingress forwarding và login throttling sau reverse proxy, ACL/retention của kho key/log; native `503` thực qua SQL/Kestrel và mất ACK refresh của native ở SQL/Kestrel; file/upload/export đang đóng, SSO ngoài và idempotency nghiệp vụ tổng quát. Đây là technical backlog hoặc công việc trước cutover, **không phải lỗi đã chứng minh là PASS**. [Backlog và cách tái lập](../../operations/sapi-04b-handoff.md#backlog-kỹ-thuật).

## Bàn giao và điều kiện cho increment kế tiếp

- [Kiến trúc và owner decisions](../../architecture/overview.md) · [API contract](../../contracts/api-contract.md) · [Client integration](../../contracts/client-integration.md) · [Token lifecycle](../../security/authentication-lifecycle.md).
- [Runbook bootstrap](../../operations/bootstrap.md) · [04A recovery](../../operations/sapi-04a-recovery.md) · [04B handoff](../../operations/sapi-04b-handoff.md) · [Source/asset inventory](../SAPI-04B/inventory.md).
- [GitHub Release evidence v1](https://github.com/chung6a8m/serenity-api/releases/tag/sapi-04b-evidence-v1) gồm hai bundles, SQL Down, sanitized snapshots và receipts; checksum ghi ở [manifest](../SAPI-04B/artifact-manifest.json). CI artifacts có hạn lưu ngắn hơn, được ghi rõ ở [milestone 04](../SAPI-04/closeout.md).

**Baseline SAPI-00–04 được CLOSED cho Development proof.** Tạo các increment mới trên `main` đã tích hợp; nếu mở surface/host topology hoặc nâng pin mới thì phải cập nhật acceptance, hợp đồng và chứng cứ tương ứng. Closeout này chỉ thay Markdown và giữ nguyên tất cả kết luận gắn với SHA code trước đó.

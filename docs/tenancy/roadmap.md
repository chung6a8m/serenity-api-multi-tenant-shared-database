# Roadmap — MTSD-00..06

Repo chính: [serenity-api-multi-tenant-shared-database](https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database). Baseline pin: `288a1c714e9f9d206705ef6227654c017e6a33fd`. Quy tắc: mỗi increment một PR độc lập, xuất phát từ HEAD mới nhất của `main` sau khi increment trước được chấp nhận. Không auto-merge.

| Increment | Mục tiêu và thay đổi chính | Gate / trạng thái |
| --- | --- | --- |
| **MTSD-00** | Import nguyên trạng baseline API, auth, SDK, tests, CI; giữ notices/provenance; thêm ADR/roadmap và chính sách không coi evidence nguồn là evidence đích. | **SOURCE_IMPORTED** vào review branch, 412/412 Git blobs giống nguồn. Build/CI trên đích **NOT_VERIFIED** khi tạo tài liệu. |
| **MTSD-01A** | Shared DB catalog: Organizations, Tenants, TenantMemberships; SQL keys, unique, audit, active/revision và migrations fresh-install. | Fresh SQL schema + 2 tenant fixtures; FK/unique/invalid memberships; real SQL PASS. |
| **MTSD-01B** | Upgrade path một tenant hiện hữu; gắn TenantId cho Warehouse và chuẩn bị bảng role/grant; cross-table FK, tenant indexes; reversible rehearsal. | Migration/backfill/rollback/restore; zero NULL/ambiguous ownership; production data không bị auto-assign. |
| **MTSD-02A** | `ITenantContext` fail-closed, tenant selection/issuance trong PKCE/OpenIddict, token `tenant_id`, authority checks, refresh binding. | 2-tenant HTTP/token matrix; tampered claim/header, revoked membership, restart. |
| **MTSD-02B** | `/me`: danh sách tenant được phép, active tenant và capability theo tenant; platform/tenant auth policy phân biệt. | Cấm lộ membership/capability chéo tenant; client switching yêu cầu authorized flow mới. |
| **MTSD-03A** | Warehouse row + read/List/Retrieve/Lookup/Reference scope theo TenantId đồng thời giữ owner scope. | Real SQL A/B read/lookup matrix, pagination/count/filter, no leaked ID. |
| **MTSD-03B** | Create/Update/Delete concurrency, lock/probe, lookup/editor writes, audit và protection khỏi mass-assignment. | Cross-tenant guessing & race tests; rollback/isolation; không rò write. |
| **MTSD-04A** | Role/permission/membership theo tenant; tenant admin, protected platform policy, permission generation/revision. | User A+B different roles; admin A không grant B; 2-tenant permission oracle. |
| **MTSD-04B** | Tenant-aware Role Lookup/Reference, permission/user caches; eviction khi grant/revoke và membership change. | Cache key phải có tenant/subject/revision hoặc disable; warm cache A→B không bleed. |
| **MTSD-05** | OpenAPI/SDK Web/.NET/TypeScript, auth tenant selection, `/me` tenant capabilities, cache clearing and draft isolation. | Integration contract/SDK, two tenant E2E, browser/native, no cross-tenant draft state. |
| **MTSD-06** | SQL restore/upgrade, revoke/recovery, load/perf index qualification, source/CI/provenance closeout. | Independent raw SQL/HTTP receipts, CI on final HEAD, explicit LOCALLY/CI VERIFIED scope. |

## Sequencing and dependencies

`MTSD-00 → 01A → 01B → 02A → 02B → 03A → 03B → 04A → 04B → 05 → 06`.

Tenant-bound endpoints ở repository mới **không được công bố là tenant-safe** cho đến khi các enforcement path liên quan đều có test thực. Mỗi PR cần nêu vùng dữ liệu mới/đổi, migration ownership, threat model, acceptance IDs và SDK compatibility. Có thể tách PR nhỏ hơn nếu gate không yếu đi.

## Quyết định cần đóng bằng evidence trong từng increment

- User directory dùng chung: username globally unique trong baseline, user có thể thuộc nhiều tenant; nếu muốn mỗi tenant được trùng username, phải đổi identity model bằng ADR trước MTSD-02.
- Phạm vi platform role so với tenant role, và quan hệ giữa `Roles/RolePermissions/UserRoles/UserPermissions` phải được chốt bằng schema + proof, không chỉ nói "thêm TenantId".
- Legacy `/api/v1` contract: ưu tiên version `v2` cho tenant-bound endpoints; công bố compatibility/test.
- Permission caching + SAPI-10 reference: không bật shared cached tenant results khi chưa có isolation key, invalidation và test.
- Bất kỳ yêu cầu SQL Server RLS nào phải chứng minh đóng/mở `SESSION_CONTEXT` an toàn qua pooled connections; không mặc định cần thêm RLS vào MVP.

## Dấu mốc hoàn thành

- **MTSD-00:** source fidelity và tài liệu.
- **MTSD-03:** bước đầu chứng minh data-plane isolation của Warehouse trên SQL thật.
- **MTSD-04:** chứng minh đầy đủ security-plane isolation.
- **MTSD-06:** mới đánh giá end-to-end và khả năng triển khai; không suy ra production readiness từ baseline nguồn.

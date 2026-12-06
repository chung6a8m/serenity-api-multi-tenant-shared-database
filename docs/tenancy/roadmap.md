# Roadmap — MTSD-00..06

Repo chính: [serenity-api-multi-tenant-shared-database](https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database). Baseline pin: `288a1c714e9f9d206705ef6227654c017e6a33fd`. Quy tắc: mỗi increment một PR độc lập, xuất phát từ HEAD mới nhất của `main` sau khi increment trước được chấp nhận. Không auto-merge.

| Increment | Mục tiêu và thay đổi chính | Gate / trạng thái |
| --- | --- | --- |
| **MTSD-00** | Import baseline API, auth, SDK, tests, CI; giữ provenance; phân biệt evidence nguồn/đích. | **SOURCE_IMPORTED**; so sánh độc lập: 410/412 source blobs không đổi trên PR HEAD `726d0728` (2 file nhận diện repo sửa, 6 tài liệu mới). CI baseline ở HEAD đó **PASS**: [run #47619418344](https://github.com/chung6a8m/serenity-api-multi-tenant-shared-database/actions/runs/47619418344), 308/309 SQL integration tests (1 explicit skip). CI final HEAD phải xác minh riêng; tenant isolation **NOT_VERIFIED**. |
| **MTSD-01A** | Shared DB catalog: Organizations, Tenants, TenantMemberships; SQL keys, unique, audit, active/revision và migration fresh-install. | **LOCAL_VERIFIED** MT-DB-01 trên SQL Server thật: fresh schema, hai tenant synthetic, FK/unique/invalid memberships. [Hồ sơ kiểm chứng](../evidence/MTSD-01A/closeout.md). |
| **MTSD-01B** | Inventory/rehearsal nâng cấp single-tenant; chuẩn bị cột TenantId tương thích, backfill Warehouse sau phê duyệt; thiết kế role/grant và tenant indexes. **Chưa ép TenantId NOT NULL hoặc kích hoạt tenant thứ hai** trước khi write handlers tương thích. | **LOCAL_VERIFIED — PREPARE ONLY:** backup/restore, checksum/count, orphan detection và Create/Update legacy trên SQL Server synthetic. Cutover thuộc MTSD-03B. [Runbook](upgrade-rehearsal.md) · [Hồ sơ kiểm chứng](../evidence/MTSD-01B/closeout.md). |
| **MTSD-02A** | `ITenantContext` fail-closed, tenant selection/issuance trong PKCE/OpenIddict, token `tenant_id`, authority checks, refresh binding. | **LOCAL_VERIFIED — ISOLATION IN PROGRESS:** HTTP A/B, token/header, thu hồi, race và restart trên SQL Server synthetic. [Runbook](tenant-auth-proof.md) · [Hồ sơ kiểm chứng](../evidence/MTSD-02A/closeout.md). |
| **MTSD-02B** | `/me`: danh sách tenant được phép, active tenant và capability theo tenant; platform/tenant auth policy phân biệt. | **LOCAL_VERIFIED** trong Development proof trên SQL Server thật. Capability hiện gồm `/me` và context probe. Quyền nghiệp vụ theo tenant thuộc MTSD-04A. [Hồ sơ kiểm chứng](../evidence/MTSD-02B/closeout.md). |
| **MTSD-03A** | Warehouse row + read/List/Retrieve/Lookup scope theo TenantId đồng thời giữ owner scope. | **LOCAL_VERIFIED** trong Development proof trên SQL Server thật. Có đối chứng paging/count/filter, guessed IDs và đường đọc v1. Warehouse dùng Lookup. Role Reference thuộc MTSD-04B. [Hồ sơ kiểm chứng](../evidence/MTSD-03A/closeout.md). |
| **MTSD-03B** | Warehouse Create/Update/Delete theo tenant, khóa theo owner và tenant, audit, chống mass-assignment và cutover TenantId NOT NULL. | **LOCAL_VERIFIED** trong Development proof trên SQL Server thật. Có đối chứng backup/restore, composite FK, unique theo tenant và xung đột version. Activation vẫn thuộc MTSD-06. [Hồ sơ kiểm chứng](../evidence/MTSD-03B/closeout.md). |
| **MTSD-04A** | Role/permission/membership theo tenant, tenant admin, quyền operator riêng và permission revision. | **LOCAL_VERIFIED** trong Development proof trên SQL Server thật. User A+B có quyền khác nhau, direct deny có hiệu lực ngay và tenant admin A bị chặn với ID thuộc B. [Hồ sơ kiểm chứng](../evidence/MTSD-04A/closeout.md). |
| **MTSD-04B** | Tenant-scoped Role Lookup/Reference, kiểm quyền và membership trong từng request. | **LOCAL_VERIFIED** trong Development proof trên SQL Server thật. Tenant reference và permission dùng truy vấn trực tiếp, với revision của reference ràng buộc tenant. [Hồ sơ kiểm chứng](../evidence/MTSD-04B/closeout.md). |
| **MTSD-05** | OpenAPI/SDK Web/.NET/TypeScript, chọn tenant bằng PKCE, `/me` và tách state client. | **LOCAL_VERIFIED** bằng SQL, Kestrel HTTPS, Chrome và .NET native loopback. [Hồ sơ kiểm chứng](../evidence/MTSD-05/closeout.md). |
| **MTSD-06** | SQL restore/upgrade, revoke/recovery, load/perf index qualification, route inventory và provenance. | **LOCAL_VERIFIED** trên laptop, 337/337 integration và E2E cutover Chrome/.NET. **CI_VERIFIED** tại commit merge PR #12, 333/337 integration, 4 **EXPLICIT_NOT_RUN_IN_CI**, 0 FAIL. Activation ngoài fixture chưa được phê duyệt. [Hồ sơ local](../evidence/MTSD-06/closeout.md) · [Hồ sơ CI sau merge](../evidence/MTSD-06/post-merge-verification.md). |

## Sequencing and dependencies

`MTSD-00 → 01A → 01B → 02A → 02B → 03A → 03B → 04A → 04B → 05 → 06`.

Tenant-bound endpoints ở repository mới **không được công bố là tenant-safe** cho đến khi các enforcement path liên quan đều có test thực. Mỗi PR cần nêu vùng dữ liệu mới/đổi, migration ownership, threat model, acceptance IDs và SDK compatibility. Có thể tách PR nhỏ hơn nếu gate không yếu đi.

## Release barrier và thứ tự cutover

- **MTSD-01A/01B = PREPARE ONLY:** schema/catalog và backfill rehearsal không tự bật multi-tenant; không tạo constraint khiến Create/Update single-tenant thất bại. Nếu buộc phải phá tương thích, phải khóa endpoint và có kế hoạch cutover/restore được duyệt.
- **MTSD-02/03 = ISOLATION IN PROGRESS:** kiểm chứng tenant context, auth và Warehouse read/write trong môi trường giới hạn. `NOT NULL`, FK/unique composite và write handlers phải cutover cùng nhau; **không nhận tenant thứ hai cho traffic thực** khi Administration/permission/cache còn global.
- **MTSD-04/05 = SECURITY + CLIENT GATE:** role/grant, reference caches, `/me`, SDK và client state phải cô lập theo tenant trước khi mở luồng đa tenant. Route hoặc dữ liệu chưa phân loại rõ phải deny/đóng.
- **MTSD-06 = ACTIVATION DECISION:** chỉ mở multi-tenant ngoài fixture khi có full method/path inventory qua `EndpointDataSource`, real SQL + HTTP matrix và recovery proof tại final HEAD. Các route `/Services/*`, `/DynamicData/*`, `/DynJS.axd/*`, `/File/*`, export và UI/Serene admin đã đóng trong baseline phải vẫn đóng hoặc có tenant-scope oracle độc lập. Kiểm tra default, Development proof, managed host profiles; route mới mặc định BLOCKED cho đến khi phân loại.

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

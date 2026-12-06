# MTSD-06 — Kiểm chứng phát hành

Hai tenant A/B được kiểm chứng trên SQL Server synthetic trong Development proof. Lượt chạy trên laptop đạt `LOCAL_VERIFIED` với 337/337 integration, gồm bốn ca restore explicit. Commit merge PR #12 đạt `CI_VERIFIED` với 333 PASS, 0 FAIL và 4 `EXPLICIT_NOT_RUN_IN_CI` trên 337 ca integration. Activation cho traffic ngoài fixture chưa được phê duyệt. [Hồ sơ local](../evidence/MTSD-06/closeout.md) · [Hồ sơ CI sau merge](../evidence/MTSD-06/post-merge-verification.md). [Roadmap](roadmap.md) · [Acceptance](acceptance.md) · [Runbook backfill và cutover](upgrade-rehearsal.md).

## Profiles và inventory

| Profile | Route và authority |
| --- | --- |
| Default | `GET /health/live`. Auth, Warehouse, Administration và OpenAPI proof đóng. |
| Development proof | Bearer v1 cho Warehouse legacy và chính sách global hiện có. `/Account` và OpenIddict phục vụ các luồng cookie, authorization và token đã có. OpenAPI v1 công khai trong profile. |
| Managed | Auth và v1 theo hợp đồng và scope của managed clients. Tenant proof và OpenAPI development đóng. |
| Development tenant proof | Thêm context, `/api/v2/me`, Warehouse reads, Administration theo tenant và OpenAPI v2. Tenant endpoints dùng tenant bearer. Warehouse v1 chỉ thấy row chưa gán tenant. |
| Development tenant cutover | Thêm Warehouse Create/Update/Delete v2. Warehouse v1 và OpenAPI v1 đóng trong profile này. Readiness kiểm migration, FK, unique keys, index và trigger. |

Inventories gồm method/path từ `EndpointDataSource`. Các route baseline `Services`, `DynamicData`, `DynJS.axd`, File, export và Serene admin được kiểm GET/POST. Discovery và JWKS của OpenIddict phục vụ bởi middleware, được kiểm riêng bằng HTTP. [Hồ sơ kiểm chứng](../evidence/MTSD-06/closeout.md).

## Phục hồi

Giữ ingress và mọi writer đóng. Restore backup đã kiểm checksum vào database cách ly, chạy `DBCC CHECKDB`, đối chiếu migration version, row count, checksum và assignment. Chuyển database restore sang `RESTRICTED_USER` rồi chạy `Invalidate-RestoredSessions.sql` với `ExpectedDatabase` đúng đích. Kiểm số account revision được tăng và số token family được thu hồi. Trả database về `MULTI_USER` khi đã đối chiếu, rồi xác nhận token cũ bị từ chối và một authorization mới thành công. Duy trì cùng điều kiện cách ly nếu rollback schema phải phục hồi backup. [Runbook recovery](../operations/sapi-04a-recovery.md#restore-từ-snapshot-cũ).

## Phạm vi hiệu năng

Index `(TenantId, Name, WarehouseId)` phục vụ thứ tự Lookup và mang theo `ReadOwnerUserId`, `Code`. SQL đo truy vấn đại diện cho trang đầu có tenant filter và owner filter, đối chiếu với cùng truy vấn ép clustered index. Đối chứng HTTP song song A/B chạy riêng, qua một lần restart và dùng vị trí trang giống nhau. Các phép đo này là dữ liệu sizing synthetic cho laptop. Chưa có benchmark SLA, execution plan của từng query phát sinh từ Serenity hay dữ liệu production.

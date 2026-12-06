# Codex implementation brief — MTSD

## Context

Repository **đích**: `chung6a8m/serenity-api-multi-tenant-shared-database`. Nguồn **chỉ đọc**: `chung6a8m/serenity-api` @ `288a1c714e9f9d206705ef6227654c017e6a33fd`. Đọc `AGENTS.md`, `docs/tenancy/README.md`, [ADR](ADR-001-shared-database.md), [roadmap](roadmap.md), [acceptance](acceptance.md), và các ADR/source docs nhập từ baseline trước khi sửa.

## Nhiệm vụ theo increment

1. Chọn **một** increment chưa triển khai trong [roadmap](roadmap.md) theo dependency, tạo PR độc lập base từ `main` HEAD mới.
2. Inventory tất cả file/SQL table/endpoint liên quan, nhất là `src/SerenityApi.Web/Authentication`, `Modules/Administration`, `Modules/Warehouse`, `Migrations/DefaultDB`, `clients` và `tests`. Snapshot `EndpointDataSource` theo từng host profile; thử negative routes đã đóng (`/Services`, DynamicData/DynJS, File, export, Serene admin), không chỉ `/api/v1`.
3. Thiết kế tenant scope end-to-end, không chỉ thêm field `TenantId`. Tái sử dụng Serenity handlers, Row, query/behaviors, OpenIddict; giữ 0 patch core.
4. Thêm real SQL tests cho integrity + 2-tenant oracle cùng HTTP/token tests, kể cả negative paths. Không làm yếu timeout, assertion hoặc quyền truy cập chỉ để suite xanh.
5. Cập nhật contract/OpenAPI/SDK nếu wire payload thay đổi; bảo toàn web/native/TypeScript/.NET test và semantics version.
6. Cập nhật ADR, migration/runbook/evidence theo thực tế, ghi SOURCE_REVIEWED/LOCAL_VERIFIED/CI_VERIFIED/NOT_VERIFIED chính xác.
7. Dừng và ghi BLOCKED nếu không thể chứng minh tenant isolation, data migration/restore hoặc cần sửa Serenity core ngoài thiết kế. Không tự merge.
8. MTSD-01B chỉ schema preparation/rehearsal; không ép `TenantId NOT NULL` khi write handlers cũ chưa tương thích. MTSD-03B cutover DB+handler đồng bộ, MTSD-06 quyết định activation. Không mở tenant thứ hai trong host thực trước admin/permissions/cache/client isolation gate.

## Mẫu PR description

- Increment + base/head SHA; source baseline provenance.
- Changed tenant-owned/global tables, unique/FK indexes và migration ownership.
- Authentication/authorization boundary; operation/handler/list/lookup/cache coverage.
- Compatibility (OpenAPI + SDK + deprecation).
- Evidence table: acceptance ID, command, real SQL/HTTP oracle, verdict, artifacts, limitations.
- Findings/risks và recommendation merge/no merge.

## Kỷ luật an toàn

Không migrate production dữ liệu thật tự động. Không lộ secret/token/credentials trong PR artifact. Không tin TenantId từ client; không bật cache dữ liệu tenant khi chưa tách key; không dùng mock-only cho SQL races. Không sửa repository nguồn.

# Multi-tenant shared-database — hồ sơ dự án

> **Phạm vi đã chọn:** nhiều tenant cùng một SQL Server database. Baseline mã nguồn đến từ `chung6a8m/serenity-api` tại commit `288a1c714e9f9d206705ef6227654c017e6a33fd`. Tenant authority, Warehouse và Administration v2 dùng profile Development proof. Các profile default và managed giữ các route tenant đóng.

## Điểm bắt đầu

1. [ADR-001 — Shared database và tenant isolation](ADR-001-shared-database.md): ranh giới dữ liệu, auth, permissions, SQL, migrations, cache và compatibility.
2. [Roadmap MTSD-00..06](roadmap.md): thứ tự PR, dependency, phạm vi và gate.
3. [Acceptance/security matrix](acceptance.md): các oracle chống rò rỉ và bằng chứng tối thiểu.
4. [Codex implementation brief](codex-brief.md): chỉ dẫn triển khai increment độc lập.
5. [Warehouse upgrade rehearsal](upgrade-rehearsal.md): inventory single-tenant, backfill và phục hồi trước cutover.
6. [Tenant authority proof](tenant-auth-proof.md): PKCE, bearer, refresh và SQL authority trong MTSD-02A.

7. [Release verification](release-verification.md): kiểm chứng local, release barrier, restore, kiểm kê route và giới hạn của lần kiểm chứng.

Đây là repo **độc lập**. Không sửa `chung6a8m/serenity-api`; các tài liệu `docs/evidence/SAPI-*` được import là **lịch sử kiểm chứng của repo nguồn**, không phải kết quả tenant isolation của repo này.

## Các thuộc tính cần giữ

- ASP.NET Core 10; Serenity/Serene 10.12.0; mục tiêu 0 patch Serenity core.
- Một host; OpenIddict + PKCE + JWT access token/refresh; official OpenIddict EF Core stores dưới `auth`.
- Business/membership dùng Serenity DAL/FluentMigrator, không đổi sang EF Core tùy ý.
- Client Web/.NET/TypeScript độc lập, OpenAPI được chứng minh bằng HTTP payload thật.
- Không phá cơ chế revocation, admin permissions, warehouse concurrency, idempotency và audit đã được chứng minh ở repo nguồn.
- Tenant boundary áp dụng mọi endpoint có dữ liệu tenant: List/Retrieve/Create/Update/Delete, lookup/reference, admin, cache, export/file nếu được thêm sau này.

**Release barrier:** MTSD-01 chỉ chuẩn bị schema/backfill rehearsal, MTSD-03B đồng bộ cutover constraint + write handlers, MTSD-06 mới quyết định mở tenant thứ hai ngoài môi trường kiểm chứng sau khi Admin/permission/cache/SDK và toàn bộ route inventory đều đạt oracle. Không coi host multi-tenant an toàn chỉ vì có `TenantId`.

**Không đánh dấu MTSD-01..06 PASS nếu chỉ có tài liệu hoặc test giả lập.** Phân biệt SOURCE_REVIEWED, LOCAL_VERIFIED, CI_VERIFIED, NOT_VERIFIED và BLOCKED.

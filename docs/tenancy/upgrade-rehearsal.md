# MTSD-01B — Nâng cấp Warehouse single-tenant

Phạm vi **PREPARE ONLY**. FluentMigrator migration `20261206130000` thêm `dbo.Warehouses.TenantId uniqueidentifier NULL`. Migration chạy cho cả database mới và database đã ở MTSD-01A. Operator chạy backfill riêng trong cửa sổ bảo trì sau khi duyệt mapping. Mọi bước rehearsal của increment dùng bản sao hoặc dữ liệu synthetic. [ADR shared database](ADR-001-shared-database.md) · [Roadmap](roadmap.md).

## Inventory trước triển khai

| Dữ liệu và đường truy cập | Bằng chứng cần đối chiếu trước khi backfill |
| --- | --- |
| `dbo.Warehouses` qua Warehouse List/Retrieve/Lookup/Create/Update/Delete, native Serenity handlers và guard/probe giao dịch | Cùng một tenant sở hữu toàn bộ tập legacy. Giữ WarehouseId, Code, Name, Note, ReadOwnerUserId, IsActive, Version và bốn audit fields. `ReadOwnerUserId` là owner theo global Users và có FK riêng. Các ID audit là lịch sử, có thể còn sau khi actor bị xóa. |
| `dbo.Organizations`, `Tenants`, `TenantMemberships` | Chốt organization và một TenantId từ catalog, cùng danh sách membership được duyệt. Catalog có thể giữ tenant ở trạng thái inactive trong rehearsal. Membership được dùng ở các increment authority về sau. |
| `dbo.Users`, `Roles`, `RolePermissions`, `UserRoles`, `UserPermissions` | Đối chiếu FK, role trùng tên theo collation, role–user, permission keys và grant/deny trực tiếp. Phân loại nguồn quyền platform/tenant theo từng role và grant. Thiếu owner hoặc mapping mơ hồ thì dừng trước khi chuyển quyền. |
| `dbo.PermissionGeneration`, Administration audit, cache quyền và Role Lookup/Reference | Bản ghi generation hiện là global. Ghi nhận các nguồn quyền, audit và cache phục vụ đối chiếu, để MTSD-04A/04B thiết kế chuyển đổi và invalidation. |
| `auth` OpenIddict stores, ManagedClients, TokenFamilies và BrowserLoginSessions | Cùng physical backup với `dbo`. Tiếp tục đối chiếu session/revocation và key ring theo runbook restore. Không đưa token, cookie, password hay credential vào hồ sơ inventory. |
| Administration, `/Services/*`, DynamicData/DynJS, File/export, client SDK | Dùng inventory method/path và negative tests hiện có cho default, Development proof và managed. Phân loại bề mặt tenant trước lần activation sau này. Warehouse `/api/v1` tiếp tục dùng permissions và owner scope legacy. |

Cho database đích, lưu server/database, source SHA, migration version, catalog target, số dòng theo bảng, role/grant chưa phân loại và kết quả đối chiếu. FK mồ côi trong role/grant là blocker. Có thể tổng hợp các đối chứng chỉ đọc sau trên bản sao:

```sql
SELECT N'RolePermissions → Roles' AS Relationship, COUNT_BIG(*) AS Orphans
FROM dbo.RolePermissions p LEFT JOIN dbo.Roles r ON r.RoleId = p.RoleId WHERE r.RoleId IS NULL
UNION ALL
SELECT N'UserRoles → Roles/Users', COUNT_BIG(*)
FROM dbo.UserRoles ur LEFT JOIN dbo.Roles r ON r.RoleId = ur.RoleId
LEFT JOIN dbo.Users u ON u.UserId = ur.UserId WHERE r.RoleId IS NULL OR u.UserId IS NULL
UNION ALL
SELECT N'UserPermissions → Users', COUNT_BIG(*)
FROM dbo.UserPermissions p LEFT JOIN dbo.Users u ON u.UserId = p.UserId WHERE u.UserId IS NULL;

SELECT RoleName, COUNT_BIG(*) AS RoleCount
FROM dbo.Roles
GROUP BY RoleName HAVING COUNT_BIG(*) > 1;
```

## Trình tự rehearsal và rollback

1. Dừng ingress, host, jobs và writer khác. Ghi nhận snapshot trước nâng cấp bằng `BACKUP DATABASE … WITH COPY_ONLY, CHECKSUM`. Chạy `RESTORE VERIFYONLY … WITH CHECKSUM`, restore vào database riêng với `MOVE`, chạy `DBCC CHECKDB` và so receipt dưới đây giữa nguồn và bản restore. Hướng dẫn xử lý hồi quy trạng thái xác thực sau restore nằm trong [runbook recovery](../operations/sapi-04a-recovery.md#restore-từ-snapshot-cũ).

   ```sql
   SELECT MAX(Version) AS MigrationVersion FROM dbo.VersionInfo;
   SELECT COUNT_BIG(*) AS WarehouseCount,
          HASHBYTES('SHA2_256', COALESCE((
              SELECT WarehouseId, Code, Name, Note, ReadOwnerUserId, IsActive, Version,
                     CreatedAtUtc, CreatedByUserId, UpdatedAtUtc, UpdatedByUserId
              FROM dbo.Warehouses ORDER BY WarehouseId FOR JSON PATH, INCLUDE_NULL_VALUES
          ), N'[]')) AS WarehouseSha256
   FROM dbo.Warehouses;
   ```
2. Chạy `--migrate` theo [runbook deployment](../operations/deployment-and-upgrades.md). Đối chiếu cột nullable và giữ unique toàn cục `UQ_Warehouses_Code`. Chạy thử Create/Update bằng bearer trên bản sao để xác nhận compatibility. Trước rehearsal backfill, dừng lại tất cả writer và dùng `RESTRICTED_USER` trên database đang rehearsal. Chế độ này vẫn cho phép một số login đặc quyền, nên bước dừng writer áp dụng cả với các login đó.
3. Kết nối đúng instance và database bằng phiên chuyên dụng. Chạy batch dưới đây trong SQLCMD Mode từ repo root hoặc dùng đường dẫn tuyệt đối cho `:r`. Thay tên database và tenant fixture. Dùng phiên có IMPLICIT_TRANSACTIONS OFF và cùng một batch cho hai lượt. Lượt đầu `@Apply = 0` trả receipt theo database/tenant, đếm dòng và SHA-256 trên toàn bộ trường legacy của Warehouse, cùng ApprovalSha256 ràng buộc checksum với instance, database và TenantId. Batch khóa bảng suốt lúc đọc. Đối chiếu với inventory; owner xác nhận đích và receipt trước khi ghi. Lượt hai `@Apply = 1`, điền hai giá trị `WarehouseCount` và `ApprovalSha256` đã duyệt (SHA-256 dùng literal `0x…` 32 byte). Dừng khi khác count/hash, thấy owner/tenant mồ côi hoặc dữ liệu đã thuộc tenant khác.

   ```sql
   DECLARE @ExpectedDatabase sysname = N'SapiSynthetic01B',
           @ApprovedTenantId uniqueidentifier = '11111111-1111-4111-8111-111111111111',
           @Apply bit = 0,
           @ExpectedWarehouseCount bigint = NULL,
           @ExpectedApprovalSha256 varbinary(32) = NULL;
   :r scripts/Prepare-WarehouseTenantBackfill.sql
   GO
   ```

4. So lại receipt với lượt preview. Sau commit, `PendingWarehouseCount` phải bằng 0 và số dòng cập nhật phải khớp số dòng chờ trước đó. SQL thực hiện kiểm tra lại count/hash sau update trong cùng transaction và rollback khi lệch. Chạy lại cùng receipt trên snapshot không đổi phải trả `UpdatedWarehouseCount = 0`. Checksum gồm JSON UTF-16 với NULL hiển thị và thứ tự `WarehouseId`. Đo lock duration, kích thước JSON và log growth trên bản sao có cỡ dữ liệu đích trước khi lên lịch. Khi hoàn tất hoặc hủy rehearsal, đóng phiên chạy batch và đưa database về `MULTI_USER` trước khi mở lại writer được phép. Khi legacy writer chạy lại, Create mới vẫn tạo `TenantId = NULL`; phải lấy inventory mới trong cửa sổ cutover MTSD-03B.
5. Rollback binary giữ cột và assignment. Nếu cần rollback dữ liệu/schema, dùng bản backup trước nâng cấp và đối chiếu các ghi phát sinh theo runbook recovery trước khi mở traffic. Không dùng lệnh đặt lại toàn bộ `TenantId` về NULL vì có thể xóa assignment đã tồn tại. Ghi kết quả rollback vào hồ sơ. Tenant thứ hai chỉ có trong fixture kiểm chứng tới activation gate MTSD-06.

## Thiết kế khóa và phân quyền cho increment sau

| Increment | Thiết kế cần kiểm chứng khi triển khai |
| --- | --- |
| MTSD-03A/03B | Dùng khóa `(TenantId, WarehouseId)` cho probe, join và FK từ child. Unique `(TenantId, Code)` thay unique Code global ở cutover đồng bộ, giữ PK WarehouseId cho identity hiện có. FK TenantId đến catalog. Xem xét index phục vụ List/Lookup `(TenantId, ReadOwnerUserId, Name, WarehouseId)`, so execution plan và logical reads với pagination, owner scope kết hợp tenant và các bộ lọc phổ biến. Chọn key/include và rollout sau kiểm chứng trên SQL thật. |
| MTSD-04A | Namespace platform tiếp tục riêng với bảng legacy trong giai đoạn tương thích. Namespace tenant dùng bảng tenant roles với PK `(TenantId, RoleId)` và unique `(TenantId, NormalizedRoleName)`. Bảng tenant role permissions dùng key `(TenantId, RoleId, PermissionKey)` và FK composite đến role. Bảng tenant user roles dùng key `(TenantId, UserId, RoleId)`, FK composite đến membership và role, thêm index `(TenantId, RoleId, UserId)` cho chiều tra ngược. Bảng tenant user permissions dùng key `(TenantId, UserId, PermissionKey)`, FK đến membership và lưu `Granted` gồm grant lẫn deny. Mọi quyền cần membership đang hiệu lực; các FK bảo đảm quan hệ, còn service kiểm trạng thái và policy. |
| MTSD-04A/04B | Map role/assignment theo manifest đã duyệt từng nguồn. Tách permission platform khỏi role hỗn hợp trước khi tạo tenant role. Giữ direct deny và parity evaluation trong một tenant. Đối chiếu grant/deny, chống role ID của tenant khác, revision/eviction và lookup/cache theo tenant trước khi phục vụ traffic. |

01B chỉ triển khai phần mở rộng nullable của Warehouse. Quyền global hiện hữu, API/SDK baseline và hiện trạng activation tiếp tục theo luồng single-tenant.

## Cutover Warehouse MTSD-03B

Chạy trên database synthetic cách ly. Áp dụng `--migrate` trước để có schema chuẩn bị và auth. Dừng host, ingress và jobs, tạo backup `COPY_ONLY, CHECKSUM` rồi kiểm chứng bản restore. Đặt database rehearsal ở `RESTRICTED_USER`, duyệt mapping và chạy batch backfill phía trên. Cổng migration từ chối database còn mở `MULTI_USER` hoặc còn Warehouse chưa gán tenant.

Chạy binary mới với `--migrate-tenant-warehouse --environment Development --Authentication:EnableProofClient=true --Authentication:EnableTenantProof=true --Warehouse:EnableTenantCutover=true`. Command áp các migration Warehouse có tag cutover trong một transaction FluentMigrator. Migration `20261206150000` đổi nullability và constraints. Migration `20261206170000` thêm index Lookup sau bước đổi nullability. Auth vẫn có migration owner riêng. Sau khi xác nhận migration, trả database về `MULTI_USER` rồi khởi động cùng profile cutover. Readiness và các mutation v2 kiểm schema. `Warehouse` v1 vắng mặt trong profile cutover. Route tenant vẫn bị ẩn trong default và managed profiles.

SQL áp `TenantId NOT NULL`, khóa tenant tới `Tenants`, khóa tham chiếu `(TenantId, WarehouseId)`, unique `(TenantId, Code)` và trigger giữ tenant trên update. Warehouse chưa có bảng con runtime. Composite FK được kiểm chứng bằng child table chỉ tạo trong database test. Khi rollback, giữ ingress đóng, restore backup pre-cutover vào database riêng, kiểm checksum, TenantId đúng mapping và schema nullable. Đối chiếu cách xử lý ghi phát sinh sau backup và invalidation session trước khi mở lại. [Hồ sơ kiểm chứng](../evidence/MTSD-03B/closeout.md).

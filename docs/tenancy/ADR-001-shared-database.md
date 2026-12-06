# ADR-001 — Multi-tenant trong shared SQL Server database

Ngày: 2026-12-06 (Asia/Bangkok)  
Trạng thái: **ACCEPTED — mô hình shared database theo yêu cầu chủ dự án**; chi tiết mapping bên dưới là thiết kế triển khai đề xuất, còn phải kiểm chứng và có thể điều chỉnh bằng ADR tiếp theo.  
Nguồn: [serenity-api](https://github.com/chung6a8m/serenity-api) tại `288a1c714e9f9d206705ef6227654c017e6a33fd`.

## 1. Nguyên tắc không thay đổi

Một **physical SQL Server database** phục vụ nhiều tenant trên cùng schema (không `database-per-tenant`/`schema-per-tenant`). `TenantId` là khóa phân vùng logic bắt buộc cho dữ liệu thuộc tenant. Một host ASP.NET Core/OpenIddict; giữ Serenity Rows/handlers/behaviors, Serene permission system, API/SDK và migration ownership hiện hành. Mục tiêu **0 patch Serenity core**.

Không coi JWT hợp lệ, quyền Serenity, `OrganizationId`, field UI ẩn hoặc SQL row-level security tùy chọn là bằng chứng đủ để vượt qua tenant boundary.

## 2. Phân loại dữ liệu và hệ thống

| Vùng | Phân loại | Quy tắc |
| --- | --- | --- |
| `dbo.Users`, credential, canonical username, account security revision | Global identity | `UserId`/`sub` ổn định; một user có thể thuộc nhiều tenant; username hiện có duy nhất toàn hệ thống. |
| `dbo.Organizations` (mới), `dbo.Tenants` (mới) | Platform catalog | Organization nhóm tenant; membership/permission vẫn xét **TenantId**, không tự suy diễn quyền toàn organization. |
| `dbo.TenantMemberships` (mới) | Tenant-bound association | Khóa duy nhất (`TenantId`, `UserId`), trạng thái thành viên, audit, version/revision; cấp quyền theo tenant phải qua membership đang hiệu lực. |
| `dbo.Warehouses` và bảng nghiệp vụ tương lai | Tenant-owned | `TenantId NOT NULL`; insert lấy tenant từ server; mọi query/write phải có điều kiện tenant; unique business code theo tenant. |
| `dbo.Roles`, `RolePermissions`, `UserRoles`, `UserPermissions` | Scope-aware security | Cần mở rộng nhất quán theo tenant, tách rõ quyền platform và tenant, không để cùng role/permission của tenant A dùng được tại B. |
| `auth.OpenIddict*`, client registration | Global auth infrastructure | Hạ tầng chung, nhưng issuance, grant và refresh dùng cho resource tenant phải ràng buộc tenant ID và kiểm tra membership. |
| `auth.TokenFamilies`/browser session và các revision | Security state | Phải gắn tenant context hoặc có bằng chứng cơ chế tương đương; revocation, refresh và cache không được chuyển tenant ngầm. |

Mô hình tổ chức ưu tiên: `System → Organization → Tenant`. Đây là nhóm quản trị, **không phải** đường tắt cấp quyền. Người vận hành platform chỉ truy cập tenant qua đường hỗ trợ riêng có ủy quyền, lý do và audit; không có superuser bypass âm thầm.

### Schema đề xuất (không tự coi là migration đã chạy)

- MTSD-01A dùng `uniqueidentifier` cho `OrganizationId` và `TenantId`, do bên ghi phía server cấp. `Organizations.Code` duy nhất toàn catalog. `Tenants.Code` duy nhất trong từng `OrganizationId`, theo collation của database.
- `TenantMemberships` dùng khóa chính `(TenantId, UserId)` và index `(UserId, TenantId)` để tra tenant theo global user ID. FK tới organization, tenant và user đều chặn xóa khi còn bản ghi tham chiếu.
- Cả ba bảng có `IsActive` mặc định tắt. `Tenants` và `TenantMemberships` có `SecurityRevision` kiểu `bigint`, mặc định `0` và cấm giá trị âm. Phần ghi cập nhật trạng thái và revision theo quy tắc của increment thực thi authority.
- Audit mỗi bảng dùng `InsertDate` UTC do SQL mặc định, cùng `InsertUserId`, `UpdateDate` và `UpdateUserId` tùy chọn do bên ghi điền. Audit actor lưu ID tại thời điểm ghi, không tham gia khóa ngoại membership.
- `Warehouses.TenantId uniqueidentifier NOT NULL` với FK về `Tenants`; thay unique `Code` toàn cục bằng unique `(TenantId, Code)`; bổ sung index `(TenantId, WarehouseId)` phục vụ kiểm chứng liên kết.
- Với bảng cha–con, FK phải đồng thời kiểm soát `TenantId` và key cha; chỉ kiểm tra FK theo ID toàn cục là chưa đủ.
- Các bảng role/grant phải có quy tắc schema rõ ràng giữa *platform-only* và *tenant-bound*, including unique indexes, FK và chống role/grant cross-tenant. Không áp dụng nullable `TenantId` bừa bãi vào từng bảng mà không chứng minh được tính nhất quán tham chiếu.

MTSD-04A dùng bảng `TenantRoles`, `TenantRolePermissions`, `TenantUserRoles` và `TenantUserPermissions` riêng, với FK composite đến role và membership. Các bảng global hiện có tiếp tục phục vụ v1. Tenant admin cần grant trực tiếp `Tenant:Admin` do operator cấp ngoài tenant API. Tenant API chỉ phân quyền bốn key Warehouse và có thể đặt active state cho membership đã tồn tại trong tenant. Việc tạo membership mới và cấp quyền operator dùng quy trình quản trị catalog. Direct deny thắng role grant. Mỗi mutation hợp lệ ghi audit và tăng `Tenants.PermissionRevision` trong cùng transaction. Xem [hợp đồng tenant](tenant-auth-proof.md).

## 3. Tenant context và token binding

1. Người dùng xác thực bằng OpenIddict Authorization Code + PKCE tại host hiện tại.
2. Phương thức chọn tenant tại authorization phải kiểm tra `TenantMemberships` còn hiệu lực (chống giả mạo yêu cầu từ client).
3. Access token phục vụ tenant API mang claim `tenant_id` đã được server phê duyệt; refresh/session liên kết với tenant ban đầu. Chuyển tenant qua vòng authorization được kiểm tra lại, không hoán đổi `X-Tenant-Id` cho cùng token.
4. Request tenant-bound tạo `ITenantContext` bất biến từ principal hợp lệ, user hiện hành và security authority/membership; thiếu tenant, inactive tenant hoặc membership không phù hợp → **deny by default**.
5. Nếu có header/route `X-Tenant-Id`/tenant selector, nó chỉ là request assertion/locator, **không phải authority**; nếu khác claim, reject. Không tin `TenantId` do payload List/Create/Update/criteria cung cấp.
6. `/me` nên trả danh sách tenant user được phép truy cập, active tenant, revision và operation capabilities trong tenant hiện hành; không trả quyền của tenant khác.
7. Tenant-bound endpoints đòi bearer, không tự chấp nhận cookie admin. Platform-only endpoints nằm trên authorization policy riêng, có audit.

Duy trì cơ chế token family, strict refresh reuse, session revocation, account-state và membership invalidation từ baseline. Refresh sau khi bị xóa membership/khóa tenant phải bị từ chối; access token còn hạn cũng không được tiếp tục đọc/ghi nếu authority đã thu hồi quyền.

MTSD-02A kiểm chứng authorization trong profile Development cách ly với scope/audience riêng. Tenant bearer tạo `ITenantContext` từ tenant đã duyệt và authority SQL hiện hành. `auth.TokenFamilies` lưu binding và phiên bản authority, gồm membership stamp do SQL cấp để phân biệt row được tạo lại. Token proof chỉ truy cập probe context. [Hợp đồng và ranh giới tenant proof](tenant-auth-proof.md).

## 4. SQL/Serenity enforcement

Mọi `List`, `Retrieve`, `Create`, `Update`, `Delete`, `Lookup`, `Reference`, admin operation, export và thao tác batch phải nhận tenant context server-side. Không chấp nhận `TenantId` từ request như tiêu chí lọc được user quyền tự ý sửa.

- Serenity Row/handler hoặc ứng dụng behavior lọc `T0.TenantId = @activeTenant` bằng SQL parameter; không dựa vào client criteria. `WarehouseReadScope.Apply` **phải kết hợp** tenant scope với `ReadOwnerUserId` hiện hữu, không thay thế owner rule.
- Mutation lock/probe phải bao gồm TenantId trong cùng transaction với handler write; không thực hiện check ngoài transaction rồi update bằng ID trần. Trả NotFound có chủ đích cho ID thuộc tenant khác, không tiết lộ sự tồn tại record.
- SQL indexes/FKs/uniques phải tính đến tenant; nếu dùng connection pool, tuyệt đối không để context của request A tồn tại trong B. SQL Server RLS có thể đánh giá như lớp defense-in-depth sau này, **không thay** application-level filters và chưa được mặc định kích hoạt.
- Query/cache permission hiện tại đang dùng global user/role service: phải mở rộng cache key ít nhất theo (`TenantId`, `UserId`, security/permission revision), chống data bleed. `Administration/Role/Reference` và mọi bounded lookup phải được scope; **disable cache** nếu chưa thể chứng minh tenant isolation/invalidation.

### Route/profile inventory phải fail-closed

Baseline hiện **đóng** nhiều bề mặt Serene (`/Services/Administration/*`, dynamic lookup, file/export và UI routes), nhưng đó chỉ là bằng chứng của baseline, không bảo đảm an toàn khi increment mở controllers/middleware mới. Mỗi thay đổi routing phải kiểm kê mọi method/path qua `EndpointDataSource`, đối chiếu allowlist theo profile (default, Development proof, managed), kiểm thử negative GET/POST và phân loại mỗi route tenant-owned/platform-only/public/closed. Không chỉ kiểm tra `/api/v1/*`. Route chưa chứng minh authority + isolation phải giữ 404/deny; cookie admin/role global không tự cấp quyền tenant.

### Trạng thái chuyển tiếp triển khai

`SCHEMA_PREPARED` (MTSD-01) khác `TENANT_RUNTIME_READY` (sau MTSD-04/05). Thêm `Organizations`, `Tenants` hoặc `TenantId` không được tự làm host nhận tenant thứ hai. Trước khi auth, Warehouse, Administration, permission, cache, SDK và route inventory đều bảo vệ, tenant thứ hai chỉ dùng trong fixture kiểm chứng bị cô lập; deploy phục vụ traffic phải fail-closed. Cutover chính thức cần activation gate và evidence MTSD-06, không mặc định enable vì migration thành công.

## 5. Schema upgrade và data migration

Giữ FluentMigrator sở hữu `dbo`; EF Core chỉ quản lý OpenIddict/auth schema. Không sửa migration lịch sử đã chạy; thêm migration tiến hóa mới.

- Fresh install tạo platform catalog + tenant membership + tenant-owned rows theo thứ tự an toàn; seed synthetic tách biệt.
- Migration `DefaultDB_20261206_1200_TenantCatalog` của MTSD-01A chỉ thêm catalog rỗng. Rollback phiên bản ứng dụng giữ các bảng catalog và dữ liệu đã ghi. Test SQL tạo fixture trong database riêng, hủy database sau khi chạy.
- Migration `DefaultDB_20261206_1300_WarehouseTenantPreparation` của MTSD-01B thêm `TenantId` nullable, không default, giữ unique Code global. Backfill Warehouse là batch offline riêng có xác nhận target, row count và SHA-256. Rollback binary giữ cột và assignment. Inventory và thiết kế role/grant, index nằm trong [runbook upgrade rehearsal](upgrade-rehearsal.md).
- Existing single-tenant **chỉ** backfill vào một tenant được chỉ định sau khi owner/DB inventory được xác nhận. **MTSD-01B chỉ chuẩn bị/rehearsal** `ADD TenantId NULL → backfill → validate` trong trạng thái tương thích Create/Update hiện tại. `ALTER NOT NULL`, tenant composite FK/unique và release tenant-aware handlers phải cùng một **MTSD-03B cutover được gate** (maintenance/quiesce hoặc expand–migrate–contract có chứng cứ). Không áp constraint sớm hơn write-path tương thích; kiểm chứng restore và zero NULL/orphan trước khi mở endpoint.
- Không âm thầm gán dữ liệu production vào tenant mặc định hoặc làm schema destructive khi chưa có backup/rollback rehearsal.
- Xử lý historical roles/grants và token families trước khi cho phép cấp token tenant mới; orphan/ambiguous rows phải STOP với evidence.
- Sau upgrade, không cho legacy token không có `tenant_id` truy cập tenant API.

## 6. Tương thích API/SDK

Không thay đổi âm thầm contract `/api/v1` đã công bố. Chọn một trong hai khi triển khai: version `v2` cho tenant-bound surface (ưu tiên), hoặc major contract/SDK version có migration path được ghi rõ. Bắt buộc regression OpenAPI ↔ JSON thật, TypeScript SDK và .NET SDK. Tenant change phải xóa cache và state phụ thuộc tenant trên client, không tự phát lại mutation không idempotent sau timeout.

## 7. Điều kiện chấp nhận

Hai tenant A/B cùng database, user A-only, B-only, A+B và platform operator. Test bằng SQL thật + HTTP/token thật: không đọc/ghi/quản trị chéo tenant, kể cả guessed ID, lookup, cache, refresh, stale membership, race, list criteria, export và upgrade. Ma trận tại [acceptance](acceptance.md).

**Trạng thái runtime tại lúc viết: NOT_VERIFIED.** Không đưa vào production cho đến khi hoàn thành MTSD-01..06 và nguồn bằng chứng phù hợp.

# Acceptance matrix — Shared DB tenant isolation

Quy ước: mỗi ID bắt đầu ở **NOT_VERIFIED**. Phải lưu commit SHA, môi trường SQL Server/test host, command, raw HTTP/SQL receipts, assertion, và giới hạn kết luận. Đối chứng nội dung catalog cần Tenant A, Tenant B cùng physical SQL Server database và user A-only, B-only, A+B. Đối chứng quyền runtime cần thêm tenant admin A và platform operator.

| ID | Thử nghiệm tối thiểu | Oracle bắt buộc |
| --- | --- | --- |
| MT-DB-01 | Fresh install hai tenant và thành viên khác nhau (MTSD-01A) | Tenant IDs không trùng, unique/FK và membership đúng trên SQL thật. [Hồ sơ kiểm chứng](../evidence/MTSD-01A/closeout.md). |
| MT-DB-02 | Mã Warehouse.Code giống nhau ở A/B; trùng Code trong cùng tenant | A/B được phép, cùng tenant bị unique từ chối. |
| MT-DB-03 | Insert/Update child tham chiếu parent thuộc tenant khác | FK/composite authority reject, không ghi dữ liệu mồ côi. |
| MT-DB-04 | Upgrade single-tenant → TenantId non-null, restore và rollback rehearsal | **LOCAL_VERIFIED** trên SQL synthetic. Backup, approved backfill, cutover, restore về schema nullable và checksum/count được đối chiếu. [MTSD-01B](../evidence/MTSD-01B/closeout.md) · [MTSD-03B](../evidence/MTSD-03B/closeout.md). |
| MT-DB-05 | Deploy MTSD-01B preparation rồi Create/Update bằng handler cũ; tiếp đến MTSD-03B cutover đồng bộ handler + constraint | **LOCAL_VERIFIED** trên SQL synthetic. Legacy Create/Update trước backfill đạt. Sau cutover, v2 ghi tenant phía server và SQL chặn hàng NULL. [MTSD-01B](../evidence/MTSD-01B/closeout.md) · [MTSD-03B](../evidence/MTSD-03B/closeout.md). |
| MT-AUTH-01 | Bearer thiếu tenant/claim sai/header khác tenant/token bị sửa | 401/403 theo contract; không có data query được phép. **LOCAL_VERIFIED** cho probe Development, gồm sáu ca token ký hợp lệ với ngữ nghĩa tenant sai và đối chứng tách bearer v1/v2. [Hồ sơ](../evidence/MTSD-02A/closeout.md). |
| MT-AUTH-02 | Access/refresh của A dùng dưới B hoặc tenant inactive | Không đổi tenant ngầm, refresh từ chối khi membership revoked. **LOCAL_VERIFIED** trên SQL synthetic trong profile proof. [Hồ sơ](../evidence/MTSD-02A/closeout.md). |
| MT-AUTH-03 | User A+B đổi tenant qua authorized flow, session/token restart | Context đúng tenant, prior tenant cache/claims không được tái sử dụng. **LOCAL_VERIFIED** cho context/token family sau restart. Cache nghiệp vụ thuộc các increment sau. [Hồ sơ](../evidence/MTSD-02A/closeout.md). |
| MT-AUTH-04 | Khóa tenant/xóa membership sau khi phát token | API fail-closed trong thời hạn revocation contract, không còn read/write. **LOCAL_VERIFIED** cho auth và probe, gồm thu hồi trước refresh commit. Warehouse tenant read/write chưa đến cutover. [Hồ sơ](../evidence/MTSD-02A/closeout.md). |
| MT-DATA-01 | User A List/Retrieve Warehouse B bằng ID đoán được, kể cả paging/search | Không thấy entity, count hay metadata B; 404/deny theo contract. |
| MT-DATA-02 | A gọi Warehouse Lookup/Role Reference (warm cache B), criteria injection | Không có item hoặc hit cache của B; cache key/invalidation chứng minh độc lập. |
| MT-DATA-03 | A Create/Update/Delete Warehouse với TenantId=B trong JSON | Không mass-assign; tenant được server set; write B không xảy ra. |
| MT-DATA-04 | A Update/Delete guessed ID của B cùng race transaction/rowversion | Lock/probe có tenant scope; không thay B, không tiết lộ bản ghi. |
| MT-DATA-05 | Warehouse ReadOwnerUserId ở A + TenantId ở A/B | Owner scope **AND** tenant scope; không mất rule cũ. |
| MT-ADMIN-01 | Tenant Admin A list/grant role, user, permission cho B | Read/write deny; grant hiệu lực chỉ ở A; platform key bị chặn. |
| MT-ADMIN-02 | Permission grants khác nhau theo tenant với cùng UserId | /me và API capability khác nhau đúng; sửa/revoke A không làm B có thêm quyền. |
| MT-ADMIN-03 | Permission/role reference cache đổi tenant, grant/revoke, user disable | No stale privilege, no cross-tenant rows; revision/eviction proof. |
| MT-SDK-01 | Web/.NET/TS SDK với cùng user A+B chuyển tenant | Token/context/lookup cache/draft state phân lập, OpenAPI khớp payload. |
| MT-HTTP-01 | Inventory method/path qua EndpointDataSource theo default/proof/managed; GET/POST route baseline closed và route mới/cookie admin | `/Services/*`, `/DynamicData/*`, `/DynJS.axd/*`, `/File/*`, export, UI/Serene admin không mở lại vô ý; mọi tenant-owned route có tenant scope + auth hoặc fail-closed. |
| MT-OPS-01 | Parallel requests A/B, fail/retry, connection pooling, host restart | Không bleed context/session/cache; audit ghi đúng TenantId. |
| MT-OPS-02 | SQL data integrity, migration provenance và source HEAD | **LOCAL_VERIFIED** cho SQL/HTTP receipts, package digests và Release binary gắn source SHA. **CI_VERIFIED** cho các ca đã chạy trên commit merge PR #12, với 333 PASS và 4 **EXPLICIT_NOT_RUN_IN_CI**. [Hồ sơ local](../evidence/MTSD-06/closeout.md) · [Hồ sơ CI sau merge](../evidence/MTSD-06/post-merge-verification.md). |
| MT-OPS-03 | Deploy một phần MTSD-01/02/03 khi admin/permissions/cache còn global; thử kích hoạt tenant thứ hai ngoài fixture | Multi-tenant runtime bị chặn tới activation gate MTSD-06; không có traffic thật vào tenant B hoặc route có security-plane chưa phân vùng. |

**Blocker nghiêm trọng:** bất kỳ lộ B qua List, Retrieve, Lookup, Admin, Role Reference, refresh hoặc cache; schema thiếu ràng buộc tenant trên mutation path; quyền platform cấp ngầm; SQL false PASS; hoặc tiếp tục khi security authority không sẵn sàng; kích hoạt tenant thứ hai trước activation gate; hoặc áp `NOT NULL` trước khi write handlers tương thích. Khi blocker xuất hiện, giữ PR chưa merge và ghi evidence.

MTSD-02B bổ sung đối chứng profile cho MT-AUTH-01/03/04 và phần capability ban đầu của MT-ADMIN-02. [Hồ sơ kiểm chứng](../evidence/MTSD-02B/closeout.md).

Các phần chưa có bằng chứng giữ trạng thái **NOT_VERIFIED**.

MTSD-03A có bằng chứng cho MT-DATA-01/05 và phần Warehouse Lookup của MT-DATA-02. Role Reference, cache và các đường ghi được kiểm chứng ở increment riêng. [Hồ sơ kiểm chứng](../evidence/MTSD-03A/closeout.md).

MTSD-03B có bằng chứng Development proof cho MT-DB-02/03/04/05 và MT-DATA-03/04. [Hồ sơ kiểm chứng](../evidence/MTSD-03B/closeout.md).

MTSD-04A có bằng chứng cho MT-ADMIN-01/02 và phần membership revocation của MT-AUTH-04. [Hồ sơ kiểm chứng](../evidence/MTSD-04A/closeout.md).

MTSD-04B có bằng chứng cho Role Reference trong MT-DATA-02 và cho MT-ADMIN-03. [Hồ sơ kiểm chứng](../evidence/MTSD-04B/closeout.md).

MTSD-05 có bằng chứng MT-SDK-01 qua OpenAPI, SDK và Chrome/native với cùng user trong hai tenant của database synthetic. [Hồ sơ kiểm chứng](../evidence/MTSD-05/closeout.md).

MTSD-06 có bằng chứng local cho MT-HTTP-01 và MT-OPS-01/02/03 trong fixture: inventory các profile, backup/restore và invalidation, tải song song A/B, SQL execution plan và provenance. Quyết định activation ngoài fixture giữ đóng. [Hồ sơ kiểm chứng](../evidence/MTSD-06/closeout.md).

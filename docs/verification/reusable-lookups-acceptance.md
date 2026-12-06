# SAPI-08 — Acceptance matrix cho Reusable Lookup Infrastructure

Ma trận dưới đây mô tả oracle của SAPI-08. Kết quả observed theo từng ID, source SHA, lệnh chạy và provenance nằm trong [closeout SAPI-08](../evidence/SAPI-08/closeout.md).

[Roadmap](../roadmap/reusable-lookups.md) · [Contract](../contracts/lookup-api.md) · [Evidence policy](evidence-policy.md).

| ID | Case phải chứng minh | Expected (không phải observed) | Bằng chứng tối thiểu |
| --- | --- | --- | --- |
| ACC-RLOOK-001 | Refactor Warehouse trên final HEAD | Từng field request/response, defaults, sort/tie-break, operationId, status, no-store như SAPI-02C; không breaking diff | HTTP golden specimens + contract comparator |
| ACC-RLOOK-002 | Nhiều lookup dùng chung core | Warehouse và Role đều đi qua một normalization/paging/execution abstraction; thêm lookup không copy implementation này | Source review + unit/integration tests từng adapter |
| ACC-RLOOK-003 | Bearer vs cookie và scope | Cookie-only/anonymous 401; thiếu warehouse.read hoặc administration.read/Serenity permission 403; bearer hợp lệ 200 | TestServer/HTTPS HTTP receipts, denial codes |
| ACC-RLOOK-004 | Warehouse record scope A/B/A | Hai user cùng quyền nhưng owner khác chỉ thấy dữ liệu đúng scope trên Search, Skip/Take và warm calls A/B/A | SQL synthetic fixture + HTTP + negative oracle |
| ACC-RLOOK-005 | Fresh permission/session authority | Permission removal hoặc revoke hoàn tất => request mới cùng token bị chặn; không cần refresh mới để cập nhật quyền | Real SQL/HTTP sequencing, source SHA |
| ACC-RLOOK-006 | Bounded queries và payload | Search quá 100, Skip/Take âm, unknown/forbidden fields, malformed body => 400; oversize => 413. Role `Skip > int.MaxValue - 201` => 400 trước SQL; Warehouse `Skip = int.MaxValue` vẫn trả page rỗng; Role `Take = 0` => 50, `Take > 200` => 200 | Boundary matrix, SQL no-query oracle cho rejected inputs, OpenAPI Role max-Skip schema |
| ACC-RLOOK-007 | Stable deterministic paging | Nhiều bản ghi trùng tên; sort Name/Id hoặc RoleName/RoleId; page1,page2 và More không trùng/bỏ trên static dataset; offset lớn không overflow | SQL 205+ Warehouse rows (có tên trùng) + Role có tên khác nhau hợp lệ |
| ACC-RLOOK-008 | Role lookup typed và không rò field | Role chỉ trả RoleId:int32, RoleName:string, Skip, Take, More; không có Version, grants, User/Password fields; search RoleName | HTTP exact property set + schema check |
| ACC-RLOOK-009 | Không tự mở public surface | `[LookupScript]` trên UserRow/RoleRow không sinh thêm route; unknown key/path 404; DynJS/DynamicData vẫn 404 | EndpointDataSource inventory + GET/POST negative tests |
| ACC-RLOOK-010 | OpenAPI và /me nhất quán | Role operationId, request/response/status/body/requirements đồng nhất; /me chỉ chứa AdminRoleLookup khi đủ client scope và quyền hiện tại | Contract export+comparator + capability matrix |
| ACC-RLOOK-011 | TypeScript/.NET SDK độc lập | Generated TS/.NET gọi Warehouse cũ và Role mới; compile, handle paging/no-store/error và auth refresh theo transport chung; không corelib | SDK test, build, one consumer probe |
| ACC-RLOOK-012 | Profiles và compatibility | Default closed profile không lộ API; Development proof và managed admin-enabled theo policies hiện hữu; legacy SDK/API vẫn hoạt động | Host profile tests + golden SDK/runtime |
| ACC-RLOOK-013 | Upstream / performance / closeout | 0 patch Serenity core, không Pro, không thêm migration/dependency không cần thiết; query bounded, không cross-user cache; Role Lookup có SQL command timeout 5 giây thực sự, không thay đổi AdminRoleList; evidence đúng HEAD | Diff/dependency inventory + SQL command-level timeout evidence + closeout |

## Oracle và fixtures yêu cầu

### Warehouse

Giữ các synthetic tests đã có trong `AuthenticationProofTests.WarehouseLookup.cs`: creator/owner A/B, shared Warehouse, search Code/Name, text Unicode, bad input, các page và `Cache-Control: no-store`. Bổ sung test chứng minh cả hai lookup dùng chung core bằng adapter thật; **không** thay oracle record scope hiện hữu bằng mock hoặc bằng kiểm tra class call.

### Role

Seed ít nhất ba Role hợp lệ với tên phân biệt, vì migration `DefaultDB_20261205_1900_AdministrationContract` có unique index `UQ_Roles_RoleNameKey` trên tên role chuẩn hóa. Không seed hai `RoleName` trùng nhau. Kiểm role paging ổn định theo `RoleName,RoleId`; kiểm tie-break thực tế với các Warehouse có Name trùng nhau; dùng một admin có `administration.read` + `Administration:Security`, một user có bearer nhưng thiếu quyền và một client chỉ có Warehouse scopes. Assert property set chính xác từ HTTP, ID luôn int32, `More`/page boundaries, `Take = 0`/`501`, `Skip = int.MaxValue` và dữ liệu không lộ extra fields. Cleanup Role phải tuân thủ association/last-root guards; không sửa permanent/real user records.

### Permission change, caches, host profiles

Giữ bearer cũ trong test; thay quyền của caller theo Administration API hoặc SQL transactional authority được phép, đợi commit rồi gọi lại. Không khẳng định token revoke chỉ qua số row trong DB; phải chứng minh request mới. So A/B/A có cùng query để phát hiện leak khi cache warm. Host profile không được expose thông qua route mới hoặc middleware DynamicData ngoài inventory. Nếu test có concurrency thì dùng deterministic barriers và raw SQL state phù hợp.

## Ghi nhận kết quả và closeout

- Mỗi ID có tình trạng PASS/FAIL/BLOCKED/NOT_VERIFIED, command, môi trường, source full SHA, observed result và artifact; không suy ra PASS từ checklist.
- Trước khi xin merge: targeted tests cho cả hai adapter, full SQL/TestServer suite, .NET SDK, TypeScript SDK, web probes bị ảnh hưởng, contract export/generator/check/comparator và route inventory.
- CI có thể ghi CI_VERIFIED cho job thực chạy đúng SHA; browser/SQL local độc lập ghi LOCAL_VERIFIED; production vẫn ngoài phạm vi.
- Nếu một case thiếu SQL/capability, giữ BLOCKED/NOT_VERIFIED và không gọi SAPI-08 CLOSED.
- Cần lưu golden baseline Warehouse ở commit base và so với candidate, không thay baseline golden cùng lúc rồi tự xác nhận tương thích.

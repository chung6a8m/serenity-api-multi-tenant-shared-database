# Roadmap triển khai

Ngày lập baseline **04/12/2026**; **[closeout toàn bộ SAPI-00–04](../evidence/SAPI-00-04/closeout.md) ngày 05/12/2026** trong phạm vi Development/synthetic one-host. Cả năm milestone [00](../evidence/SAPI-00/closeout.md), [01](../evidence/SAPI-01/closeout.md), [02](../evidence/SAPI-02/closeout.md), [03](../evidence/SAPI-03/closeout.md), [04](../evidence/SAPI-04/closeout.md) đều **CLOSED**; không tương đương production readiness.

Tài liệu này là mục lục và thứ tự thực hiện; [increment cards](increments.md) là nguồn chi tiết về phạm vi, đầu ra và điều kiện hoàn thành. Các yêu cầu kỹ thuật nằm trong [architecture](../architecture/overview.md), [authentication lifecycle](../security/authentication-lifecycle.md) và [API contract](../contracts/api-contract.md).

## Kết quả chương trình

Một API .NET 10 tái sử dụng Serenity, xác thực bằng JWT/refresh token qua OpenIddict, sử dụng được từ ít nhất hai client không phụ thuộc runtime frontend Serenity. Kết quả 0 patch core trong phạm vi baseline được ghi ở [inventory SAPI-04B](../evidence/SAPI-04B/inventory.md). Warehouse là vertical slice đã dùng để kiểm chứng các ranh giới này.

## Managed clients và Administration API/SDK — SAPI-05–07

PR #21–#28 đã merge tuần tự vào `main`, kết thúc tại [`5ad38d3`](https://github.com/chung6a8m/serenity-api/commit/5ad38d3239f0c0c0a2824b79e56c874d84c8fc95) ngày 05/12/2026 ICT. Bằng chứng giữ mức `LOCAL_VERIFIED` trên laptop. GitHub CI giữ `NOT_VERIFIED`. [Roadmap Web API/Client SDK](managed-clients-and-administration.md) · [Closeout SAPI-05–07](../evidence/SAPI-05-07/closeout.md)

| Milestone | Kết quả | Increment | Bằng chứng |
| --- | --- | --- | --- |
| SAPI-05 | Managed public Web/Native registration, lifecycle và cấu hình SDK | 05A, 05B | [LOCAL_VERIFIED](../evidence/SAPI-05/closeout.md) |
| SAPI-06 | `/me` công bố quyền và Operations theo scopes/client/current permissions | 06A | [LOCAL_VERIFIED](../evidence/SAPI-06/closeout.md) |
| SAPI-07 | User/Role/Permission APIs, SDK và integrated qualification | 07A, 07B, 07C, 07D, 07E | [LOCAL_VERIFIED](../evidence/SAPI-07/closeout.md) |
| SAPI-07F | Administration security, permission audit delta và evidence | 07F | [Hồ sơ SAPI-07F](../evidence/SAPI-07F/closeout.md) |

Thứ tự tích hợp là 05A → 05B → 06A → 07A → 07B → 07C → 07D → 07E. Phạm vi parity là public Serene 10.12.0 User/Role/Permission, có hardening được ghi riêng. [Implementation plan](../superpowers/plans/2026-12-05-managed-clients-and-administration.md) · [Ma trận 46 acceptance ID](../verification/managed-clients-and-administration-acceptance.md)


## Reusable Lookup Infrastructure — SAPI-08

[SAPI-08](reusable-lookups.md) triển khai lookup core dùng chung cho Warehouse và Administration Role. OpenAPI và SDK 1.8.0 bổ sung Role Lookup. Trạng thái kiểm chứng được ghi theo SHA trong [closeout](../evidence/SAPI-08/closeout.md). [ADR-004](../decisions/ADR-004-reusable-lookup-api.md) · [Contract](../contracts/lookup-api.md) · [Acceptance](../verification/reusable-lookups-acceptance.md) · [Codex plan](../superpowers/plans/2026-12-06-sapi-08-reusable-lookups.md).


## Permission Tree Catalog API/SDK — SAPI-09

[SAPI-09](permission-tree.md) bổ sung `POST /api/v1/Administration/Permission/Tree` từ Serenity `IPermissionKeyLister`, `/me` và hai SDK 1.9.0. [Closeout theo SHA](../evidence/SAPI-09/closeout.md). [ADR-005](../decisions/ADR-005-permission-tree-catalog.md) · [Contract](../contracts/permission-tree-api.md) · [Acceptance](../verification/permission-tree-acceptance.md) · [Codex plan](../superpowers/plans/2026-12-06-sapi-09-permission-tree.md).

## Cached Reference Lookup — SAPI-10

[SAPI-10](cached-reference-lookups.md) bổ sung snapshot RoleId/RoleName, invalidation sau commit, kiểm tra quyền trên mỗi HTTP request và SDK 1.10.0. [Kết quả kiểm chứng](../evidence/SAPI-10/closeout.md). [ADR-006](../decisions/ADR-006-cached-reference-lookups.md) · [Contract](../contracts/cached-reference-lookup-api.md) · [18 acceptance IDs](../verification/cached-reference-lookups-acceptance.md) · [Codex plan](../superpowers/plans/2026-12-06-sapi-10-cached-reference-lookups.md) · [Runbook](../operations/cached-reference-lookups.md).

## Các increment

| Increment | Mục tiêu độc lập | Phụ thuộc | Trạng thái ứng dụng |
| --- | --- | --- | --- |
| SAPI-00A | Host, nguồn và toolchain có thể tái lập | Bộ tài liệu nền | [CLOSED](../evidence/SAPI-00A/closeout.md) |
| SAPI-00B | Chứng minh login → bearer → principal → permission → Warehouse/List | 00A | [CLOSED](../evidence/SAPI-00B/closeout.md) |
| SAPI-00C | Chứng minh JSON contract và client không dùng corelib | 00B | [CLOSED](../evidence/SAPI-00C/closeout.md) |
| SAPI-01A | Membership, password hashing và account policies thống nhất | 00C | [CLOSED](../evidence/SAPI-01A/closeout.md) |
| SAPI-01B | Refresh rotation, expiry và persistence có semantics rõ | 01A | [CLOSED](../evidence/SAPI-01B/closeout.md) |
| SAPI-01C | Thu hồi và account-state enforcement có bằng chứng | 01B | [CLOSED](../evidence/SAPI-01C/closeout.md) |
| SAPI-02A | HTTP/authentication/CSRF boundary nhất quán | 01C | [CLOSED](../evidence/SAPI-02A/closeout.md) |
| SAPI-02B | OpenAPI và SDK phản ánh contract thực tế | 02A | [CLOSED](../evidence/SAPI-02B/closeout.md) |
| SAPI-02C | Lookup, giới hạn truy vấn và phạm vi endpoints phụ được kiểm soát | 02B | [CLOSED](../evidence/SAPI-02C/closeout.md) |
| SAPI-03A | Warehouse CRUD hoàn chỉnh qua Serenity handlers | 02C | [CLOSED](../evidence/SAPI-03/closeout.md) · [local proof](../evidence/SAPI-03A/closeout.md) |
| SAPI-03B | Web và .NET client dùng cùng API xuyên suốt | 03A | [CLOSED](../evidence/SAPI-03/closeout.md) · [local proof](../evidence/SAPI-03B/closeout.md) |
| SAPI-04A | Restart, khóa, migration và lỗi hạ tầng có recovery | 03B | [CLOSED](../evidence/SAPI-04A/closeout.md) · [Main CI](https://github.com/chung6a8m/serenity-api/actions/runs/47458688140) |
| SAPI-04B | Kiểm chứng nâng cấp và bàn giao baseline | 04A | [CLOSED](../evidence/SAPI-04B/closeout.md) · [Main CI](https://github.com/chung6a8m/serenity-api/actions/runs/47477817573) |

SAPI-00 đóng với 11 acceptance IDs đã có PASS theo ma trận (giữ provenance gốc), Main CI của các PR #1–#3 lần lượt đạt 8/8, 22/22, 42/42. Browser proofs giữ mức LOCAL_VERIFIED; lifecycle, SDK và Warehouse writes được hoàn tất ở các milestone 01–03 bên dưới, còn production nằm ngoài baseline. Xem [hồ sơ milestone](../evidence/SAPI-00/closeout.md).

SAPI-01 đóng với 27 ID chức năng PASS theo ma trận, bốn dòng mutation thuộc riêng 01A–01C đã ghi PASS và nhánh cache quyền của ACC-MUTATION-004 có bằng chứng local (nhánh mutant username chưa kiểm chứng). PR #4–#6 đã merge; Main CI lần lượt đạt 60/60, 84/84, 110/110. Giữ nguyên provenance của browser/process/mutation proofs và các giới hạn chưa kiểm chứng. Xem [hồ sơ milestone SAPI-01](../evidence/SAPI-01/closeout.md).

SAPI-02 đóng với PR #7–#9 đã merge, Main CI trên ba commit tích hợp đạt lần lượt 125/125, 140/140, 170/170 SQL/TestServer tests. Kết quả cuối còn .NET SDK 17/17, TypeScript SDK 19/19 và contract tooling 6/6. Theo [closeout SAPI-02](../evidence/SAPI-02/closeout.md), 14 acceptance ID PASS (LOCAL_VERIFIED), ACC-FILES-002 NOT_APPLICABLE do file capability đóng; nhánh record scope của ACC-MUTATION-005 được hoàn tất ở [SAPI-04B](../evidence/SAPI-04B/closeout.md#acc-mutation-005--oracle-phạm-vi-bản-ghi), và các acceptance Warehouse writes thuộc SAPI-03A. Không suy diễn local browser proof thành CI hay production proof.

SAPI-03 đã đóng sau PR #10–#11 và Main CI tại `fe553ec1f3c416c10de802c73fc2b46aac81fca3`: SQL/TestServer **186/186**, .NET SDK/native **19/19**, TypeScript **20/20**, web **3/3** và tooling **6/6** PASS, không fail/skip. Chín acceptance ID chức năng ở 03A/03B có proof `LOCAL_VERIFIED`, không suy diễn thành browser E2E trên CI. `ACC-MUTATION-005` đã có bằng chứng mutation phạm vi bản ghi ở [SAPI-04B](../evidence/SAPI-04B/closeout.md#acc-mutation-005--oracle-phạm-vi-bản-ghi). Xem [hồ sơ milestone SAPI-03](../evidence/SAPI-03/closeout.md).

SAPI-04 đã [CLOSED](../evidence/SAPI-04/closeout.md) sau PR #13–#14 merge và Main CI trên `72c6fe602227439c97ca7d156823b28f1a5d0d17` SUCCESS: SQL **197 PASS, 0 fail, 1 explicit skipped**; SDK .NET **19/19**, TypeScript **20/20**, web **3/3**, tooling **6/6**. Năm ID `ACC-OPS-001..005` và ba ID `ACC-UPGRADE-001..003` có proof local; mutation record scope `ACC-MUTATION-005` đã được kiểm chứng. Ca restore explicit chạy riêng 1/1 PASS local; rehearsal/upstream/DPAPI không phải CI E2E. [Hồ sơ toàn baseline](../evidence/SAPI-00-04/closeout.md).

## Trình tự và cách chia PR

1. **SAPI-00A–00C:** chứng minh các ranh giới khó trước khi mở rộng nghiệp vụ.
2. **SAPI-01A–01C:** hoàn thiện identity/token/session. Prototype trước đó chưa đủ để kết luận security acceptance.
3. **SAPI-02A–02C:** đóng contract và phạm vi API để client có thể phát triển độc lập.
4. **SAPI-03A–03B:** hoàn thiện nghiệp vụ mẫu và hai client sử dụng thật.
5. **SAPI-04A–04B:** bằng chứng recovery, nâng cấp và bàn giao.

Mỗi increment ưu tiên một PR từ nhánh mặc định mới nhất. Khi một increment cần chia tiếp, giữ mã cha, thêm hậu tố và chỉ tách nếu có đầu ra kiểm chứng độc lập. Có thể nghiên cứu/soạn test song song, nhưng không tuyên bố increment sau hoàn tất khi dependency chức năng của nó chưa có bằng chứng.

## Trạng thái và việc cập nhật

- `NOT_STARTED`: chưa triển khai.
- `IN_PROGRESS`: đã bắt đầu trên một nhánh/PR cụ thể.
- `IMPLEMENTED_CANDIDATE`: source đã có nhưng thiếu một hoặc nhiều bằng chứng bắt buộc.
- `VERIFIED`: các điều kiện của increment đã được chứng minh trên HEAD được ghi nhận; ghi rõ LOCAL_VERIFIED/CI_VERIFIED.
- `MERGED`: source/evidence tương ứng đã được merge hoặc commit theo chỉ thị; không đồng nghĩa kiểm chứng sau merge đã chạy.
- `CLOSED`: closeout liên kết commit đã tích hợp và các kiểm chứng cần thiết cho trạng thái đó.
- `BLOCKED`: còn trở ngại cụ thể, có reproduction/thiếu capability được ghi rõ.

Không đổi `NOT_VERIFIED` thành PASS bằng việc thêm một dòng vào tài liệu. Sử dụng [acceptance matrix](../verification/acceptance-matrix.md), [evidence policy](../verification/evidence-policy.md) và [closeout template](../templates/increment-closeout.md).

## Sau closeout baseline

Các increment SAPI-00A–04B đều **CLOSED** ở phạm vi đã duyệt. Các increment Web API/SDK [SAPI-05–07](managed-clients-and-administration.md) đã tích hợp vào `main`. Bài kiểm chứng mất ACK refresh Native qua Kestrel, SQL Server và vault DPAPI đã merge vào `main` qua [PR #29](https://github.com/chung6a8m/serenity-api/pull/29) tại [`749c930`](https://github.com/chung6a8m/serenity-api/commit/749c930041ed0a03b1a8a1208d9f29f02ec26e34). Kết quả giữ mức `LOCAL_VERIFIED`. Bài kiểm chứng ingress một hop và login quota cho hai nguồn TCP đã merge vào `main` qua [PR #30](https://github.com/chung6a8m/serenity-api/pull/30) tại [`721e8e1`](https://github.com/chung6a8m/serenity-api/commit/721e8e1edfca400aaeb0d68a1a826a1d21bb4a91). Hai lượt trên laptop giữ mức `LOCAL_VERIFIED`. Các mục còn mở gồm ingress và RTO/RPO ở topology đích, cùng các surface chưa bật. [Closeout ingress](../evidence/ingress-login-quota/closeout.md) · [Proof Native mất ACK](../evidence/native-refresh-lost-ack/closeout.md) · [Backlog bàn giao](../operations/sapi-04b-handoff.md#backlog-kỹ-thuật) **Không hồi tố nâng LOCAL_VERIFIED lên CI_VERIFIED hoặc production acceptance.**

## Ngoài baseline hiện tại

Nghiệp vụ bán hàng/kho vận đầy đủ, mô hình multi-tenant sản phẩm, SSO với nhà cung cấp ngoài, BFF cho sản phẩm, server nhiều node, ứng dụng mobile sản phẩm và production deployment được bổ sung khi có yêu cầu thực tế. Các kiến trúc này không được giả định là đã triển khai hoặc là điều kiện xin phép lại cho local/CI proof hiện tại.

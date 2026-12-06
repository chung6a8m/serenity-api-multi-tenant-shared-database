# SAPI-09 — Permission Tree acceptance matrix

Bảng dưới ghi tiêu chí nghiệm thu. Kết quả quan sát, source SHA, môi trường và receipts nằm tại [closeout SAPI-09](../evidence/SAPI-09/closeout.md) theo [evidence policy](evidence-policy.md). [Roadmap](../roadmap/permission-tree.md) · [Contract](../contracts/permission-tree-api.md).

| ID | Case | Expected (không phải observed) | Evidence tối thiểu |
| --- | --- | --- | --- |
| ACC-PTREE-001 | Warehouse/Administration registration | `[NestedPermissionKeys]` + bốn Warehouse keys trong flat catalog và Tree | Source review + HTTP |
| ACC-PTREE-002 | Full flat catalog parity | Leaf keys/metadata Tree trùng tất cả trang `Permission/List` và unpaged `IPermissionKeyLister`; không duplicate hoặc mất key | Integration + paging comparator |
| ACC-PTREE-003 | Nested/group collision | `Warehouse:`, `Administration:`, `A:` → `A:B:` → leaf `A:B:Read`, tách `A:B` leaf; group non-grantable | Builder unit tests + integration |
| ACC-PTREE-004 | Deterministic JSON | Required fields, `Children:[]` cho leaf, `Implies:[]` cho group, sorted ordinal, no null | Strict HTTP/schema assertions |
| ACC-PTREE-005 | Localization | Leaf `Title` đúng bằng flat list ở cùng culture; group localizer/fallback; không trộn culture cache | Localized fixtures + HTTP |
| ACC-PTREE-006 | Immediate `Implies` | Implication một cấp giữ đúng map Serenity, không tự thêm transitive edge, không dùng nó làm hierarchy | Synthetic chain + evaluator comparison |
| ACC-PTREE-007 | Actor-specific `CanGrant` | A/B/A cùng catalog nhưng grantability đúng từng caller; sau committed grant change cùng bearer nhận state mới | SQL fixture + A/B/A + mutation |
| ACC-PTREE-008 | Auth boundary | Anonymous/cookie-only/revoked 401, thiếu scope/Serenity permission 403, qualified 200 | HTTP status/error matrix |
| ACC-PTREE-009 | Request/boundary | `{}` 200, malformed/null/unknown/empty 400, media 415, >64KiB 413, wrong method 405, no-store | HTTP exact status+headers |
| ACC-PTREE-010 | Read-only/full-replace/legacy | Tree không ghi mutation/audit hoặc lộ target/role/direct grants; retired key không tự thành leaf. Full-replace giữ key retired không đổi, chỉ gỡ có chủ ý qua guard/Version; thêm mới group ảo hoặc key retired bị từ chối | SQL before/after, full-replace roundtrip, negative writes |
| ACC-PTREE-011 | `/me` operation | `AdminPermissionTree` chỉ xuất hiện khi caller đủ scope+permission; revoke/change role hiệu lực trên request mới | /me + HTTP same bearer |
| ACC-PTREE-012 | OpenAPI additive | New opId/recursive schemas/status đúng actual HTTP; existing endpoints/schemas không breaking | Host export + comparator/transition |
| ACC-PTREE-013 | TS/.NET SDK | Generated clients compile + deserialize depth >= 3, độc lập corelib, đọc Tree/associations | SDK tests + consumer probe |
| ACC-PTREE-014 | Regressions/closeout | DynamicData/DynJS vẫn đóng; no core patch/Pro/migration; SQL/CI regression theo final HEAD và provenance đầy đủ | Endpoint inventory + diff + closeout |

## Fixture và trình tự kiểm chứng

- **Warehouse/Administration:** test `Warehouse:Read`, `Warehouse:Create`, `Warehouse:Update`, `Warehouse:Delete`, `Administration:Security` và `Administration:Credentials`. Không hardcode exact total count nếu có module mới.
- **Deep hierarchy và collision:** test-only lister/`ITypeSource` nếu khả thi, keys `A:B`/`A:B:Read`/`A:C:Write`; không đăng ký các keys giả lên public production catalog.
- **Implication:** tạo `P:Grant→P:Read`, `P:Read→P:Delete`, chứng minh Tree giữ direct map và evaluator sử dụng đúng semantics hiện hữu.
- **Localization:** ít nhất hai culture và missing text fallback; bảo đảm parallel tests không thay global locale gây nhiễm.
- **A/B/A:** hai admin cùng quyền đọc nhưng grant tier khác; gọi Tree A→B→A, change permissions committed rồi gọi lại token cũ. Kiểm PermissionGeneration cache invalidation.
- **Associations:** target có direct deny, role grant và retired permission; Tree vẫn chỉ là catalog. Với cả User/Role, lấy full association set + Version rồi gửi lại không đổi: key retired vẫn tồn tại, không phát audit mutation. Gỡ retired key là case riêng có chủ ý, phải qua existing grant/role-source guard và version check; thử thêm mới `Warehouse:` (virtual group) và retired key vắng trong assignment, kỳ vọng `PermissionNotListed`/không đổi SQL. Không lược key retired khỏi payload chỉ vì không có trong Tree.
- **Security/host:** default/proof/managed profiles, cookie+bearer, unknown request fields, `/DynamicData` và `/DynJS.axd` GET/POST 404.

Chỉ kết luận `LOCAL_VERIFIED`/`CI_VERIFIED` khi có raw receipt ở final code HEAD. SQL/CI unavailable là `NOT_VERIFIED/BLOCKED`, không thay bằng mock hoặc bỏ test. Không điều chỉnh oracle cũ để làm Tree xanh.

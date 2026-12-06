# SAPI-09 — Permission Tree Catalog API/SDK

| Thuộc tính | Giá trị |
| --- | --- |
| Ngày lập | 2026-12-06 |
| Quyết định | [ADR-005](../decisions/ADR-005-permission-tree-catalog.md) — ACCEPTED |
| Trạng thái implementation | **IMPLEMENTED** · [Evidence local và CI](../evidence/SAPI-09/closeout.md) |
| Planning baseline | `main 8023ac8b7e756367bd0aca7aef528f72b8f6e87d` (sau SAPI-08) |
| Phụ thuộc | SAPI-06A `/me`, SAPI-07A/07D Admin API/grants, SAPI-08 SDK/OpenAPI — đã có |
| Phạm vi | Web API, TypeScript/.NET SDK, integration tests, closeout; không có UI sản phẩm |
| Liên kết | [Contract](../contracts/permission-tree-api.md) · [Acceptance](../verification/permission-tree-acceptance.md) · [Codex plan](../superpowers/plans/2026-12-06-sapi-09-permission-tree.md) |

## Mục tiêu

Dùng nguyên `NestedPermissionKeys` và permission metadata của Serenity/Serene để cung cấp cây quyền typed cho React/Avalonia và các client độc lập sau này. Không yêu cầu runtime frontend Serenity, không patch core, không thay đổi quy tắc cấp quyền nghiệp vụ.

## Đầu ra và gate

| Workstream | Đầu ra | Điều kiện hoàn thành |
| --- | --- | --- |
| Catalog tree | Group/leaf deterministic từ `IPermissionKeyLister`, bao gồm bốn quyền Warehouse | Full catalog parity, nested+collision fixtures |
| Metadata | Leaf titles đúng localizer, `Implies` trực tiếp, `CanGrant` theo caller; group không grantable | Culture + A/B/A + permission change tests |
| HTTP security | `POST /api/v1/Administration/Permission/Tree`, strict `{}`, read-only, bearer-only, no-store | 200/400/401/403/405/413/415, session revoke |
| Composition | Tree tách khỏi direct grants, roles, effective và write API | Regression so các API quản trị hiện có |
| OpenAPI/SDK | `AdminPermissionTree`, `/me` capability, recursive schema + TS/.NET generated | Host export, comparator, SDK/client probe |
| Verification | Tạo hồ sơ `docs/evidence/SAPI-09/closeout.md` trên final code HEAD | 14 acceptance IDs có receipts/limitations rõ |

## Phạm vi không triển khai

Không xây React/Avalonia UI, không thêm endpoint cấp quyền mới, không đổi Grant/Deny/Inherit, không mở DynamicScripts/DynamicData, không thêm migration/Pro, không làm distributed cache, tenant filtering hay public anonymous permission catalog. `Permission/List` không đổi. Cây không có server search/pagination trong increment này.

## Definition of Done và trình tự

Codex thực hiện **một PR code độc lập từ main mới nhất sau khi docs PR merge**. Thứ tự: failing tests cho tree → builder/DTO → endpoint/security → parity + A/B/A → /me/OpenAPI/SDK → full tests/receipts → review/closeout. Không tự merge. Các kết quả SQL/test/browser gắn final code SHA; merge không đồng nghĩa production acceptance.

DoD là đủ `ACC-PTREE-001..014` theo [acceptance](../verification/permission-tree-acceptance.md), không breaking diff cho existing API, không cross-user `CanGrant` cache, no core patch, DynamicData/DynJS đóng. Thiếu SQL/CI ghi `NOT_VERIFIED/BLOCKED` thay vì tự gắn PASS.

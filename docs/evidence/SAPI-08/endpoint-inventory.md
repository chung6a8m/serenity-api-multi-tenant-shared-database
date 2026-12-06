# SAPI-08 — Inventory đường dẫn lookup

| Profile | Method và path | Chính sách |
| --- | --- | --- |
| Development proof, managed Administration | POST `/api/v1/Warehouse/Lookup` | `WarehouseLookup`, `warehouse.read`, `Warehouse:Read`, phạm vi bản ghi Warehouse |
| Development proof, managed Administration | POST `/api/v1/Administration/Role/Lookup` | `AdminRoleLookup`, `administration.read`, `Administration:Security` |
| Profile mặc định đóng | POST `/api/v1/Administration/Role/Lookup` | Không ánh xạ route, trả 404 |

Các đường dẫn dưới đây nằm trong negative inventory của GET và POST.

- `/DynJS.axd/Lookup.Administration.Role.js`
- `/DynamicData/Lookup.Administration.Role`
- `/DynamicData/Lookup.Administration.User`
- `/api/v1/Lookups/Administration.Role`
- `/api/v1/Administration/User/Lookup`

[EndpointInventoryTests](../../../tests/SerenityApi.IntegrationTests/EndpointInventoryTests.cs) đối chiếu cả method lẫn route qua EndpointDataSource. [OpenAPI](../../contracts/api-v1.openapi.json) công bố 31 operation. [Closeout](closeout.md) ghi kết quả thực thi theo SHA.

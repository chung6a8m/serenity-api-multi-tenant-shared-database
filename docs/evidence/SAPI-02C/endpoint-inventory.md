# SAPI-02C — Kiểm kê bề mặt HTTP

Host khởi động mặc định chỉ có `GET /health/live`. Các route còn lại trong bảng cần đồng thời môi trường `Development` và `Authentication:EnableProofClient=true`. Hai điều kiện này cũng áp dụng cho middleware OpenIddict và tài liệu OpenAPI qua HTTP. [Khởi động host](../../../src/SerenityApi.Web/Initialization/Program.cs)

| Method | Đường dẫn | Phạm vi và kiểm chứng |
| --- | --- | --- |
| GET | `/health/live` | Liveness anonymous. Snapshot kiểm tra ở cả ba cấu hình host và `BootstrapTests` kiểm tra response. |
| GET, POST | `/Account/Login` | Trang đăng nhập và nhận form có CSRF. Proof đăng nhập trong `AuthenticationProofTests` và `RefreshLifecycleTests`. |
| GET, POST | `/Account/Logout` | Xác nhận và đăng xuất trình duyệt bằng cookie hiện hành. POST yêu cầu CSRF. Proof trong `RefreshLifecycleTests`. |
| GET, POST | `/Account/ChangePassword` | Trang đổi mật khẩu và nhận form bằng cookie hiện hành. POST yêu cầu CSRF. Proof trong `RefreshLifecycleTests`. |
| GET, POST | `/connect/authorize` | Authorization Code, cookie login, redirect URI và PKCE của client đã đăng ký. Proof trong `AuthenticationProofTests`. |
| POST | `/connect/token` | Token exchange và refresh. Proof trong `AuthenticationProofTests` và `RefreshLifecycleTests`. |
| GET | `/.well-known/openid-configuration`, `/.well-known/jwks` | Metadata và khóa công khai của OpenIddict qua middleware. `EndpointInventoryTests` kiểm tra discovery, các endpoint được quảng bá và JWKS. |
| GET | `/api/v1/me`, `/api/v1/sessions` | Bearer và chính sách hiện hành. Các response có `Cache-Control: no-store`. Proof trong `AuthenticationProofTests` và `RefreshLifecycleTests`. |
| POST | `/api/v1/sessions/revoke`, `/api/v1/sessions/revoke-all` | Bearer và quyền trên phiên của người gọi. Proof trong `RefreshLifecycleTests`. |
| POST | `/api/v1/Warehouse/List`, `/api/v1/Warehouse/Retrieve`, `/api/v1/Warehouse/Lookup` | Bearer, policy WarehouseRead, quyền Serenity và phạm vi dữ liệu do server áp dụng. Lookup trả ID và nhãn, có giới hạn và `Cache-Control: no-store`. Xem [API contract](../../contracts/api-contract.md). |
| GET | `/openapi/api-v1.json` | Catalog v1 sinh từ endpoint metadata. `OpenApiContractTests` đối chiếu artifact, schema và operation. |
| GET | `/openapi/warehouse-proof.json` | Artifact proof lịch sử giữ cho probe SAPI-00C. `ContractProofTests` kiểm tra artifact và payload của proof. |

CORS preflight dùng chính sách gắn trên endpoint. Proof kiểm tra origin, method và header của browser client. [Kiểm chứng HTTP boundary](../../../tests/SerenityApi.IntegrationTests/AuthenticationProofTests.HttpBoundary.cs)

## Bề mặt đóng

| Bề mặt | Cách host giữ đóng | Ví dụ GET và POST trả 404 |
| --- | --- | --- |
| Lookup script và DynamicData | Startup bỏ đăng ký middleware Serenity DynamicScript. | `/DynJS.axd/Lookup.Warehouse-Warehouse.js`, `/DynamicData/Lookup.Warehouse-Warehouse`, `/DynamicData/UserData` |
| File upload/download và đường tĩnh | Host chỉ ánh xạ controller thuộc assembly ứng dụng, trong đó không có bộ điều khiển file. Startup bỏ đăng ký middleware static files. | `/File/Upload`, `/File/TemporaryUpload`, `/upload/temporary/example.txt`, `/upload/Warehouse/1/example.txt`, `/api/v1/Warehouse/Upload`, `/api/v1/Warehouse/Download` |
| Export | Catalog và endpoint data source không có action export hoặc Excel. | `/api/v1/Warehouse/Export`, `/api/v1/Warehouse/ListExcel` |
| Administration và demo | Bootstrap chỉ dùng application part cho assembly host và chỉ ánh xạ controller có attribute routing. Các lớp Row quản trị phục vụ cơ chế membership và quyền. | `/Administration/User`, `/Services/Administration/User/List`, `/Services/BasicSamples/Orders/List`, `/Northwind/Order`, `/BasicSamples` |
| Lifecycle của controller | MVC application model loại action kế thừa khỏi controller `ServiceEndpoint`, trước khi MVC tạo route. | `/api/v1/Warehouse/Dispose`, `/api/v1/Warehouse/DisposeAsync` |

Bản SAPI-02B khai báo route Warehouse với token `[action]`. MVC phát hiện phương thức `Dispose` kế thừa và tạo route. Kiểm tra hồi quy trước khi sửa nhận 401 cho GET `/api/v1/Warehouse/Dispose` với người gọi anonymous. Convention của ứng dụng loại phương thức kế thừa khỏi application model, giữ nguyên vòng đời `ServiceEndpoint` do framework quản lý. [Convention](../../../src/SerenityApi.Web/Initialization/ServiceEndpointActionConvention.cs)

[EndpointInventoryTests](../../../tests/SerenityApi.IntegrationTests/EndpointInventoryTests.cs) so sánh đầy đủ method và path do `EndpointDataSource` công bố trong proof, chạy GET và POST với các đường đã đóng, xác minh endpoint middleware OpenIddict, và khởi động hai cấu hình đóng proof để kiểm tra điều kiện môi trường lẫn cờ bật. Proof file chỉ xác nhận các đường đã đóng. Khi bật file capability, kiểm tra ownership, kích thước, loại file và retention theo [acceptance matrix](../../verification/acceptance-matrix.md).

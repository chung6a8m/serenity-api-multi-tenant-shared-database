# Hồ sơ kiểm chứng SAPI-01A

**Trạng thái** `VERIFIED` · `LOCAL_VERIFIED` trên nhánh `codex/sapi-01a`. Source kiểm chứng sau review là `e5f287d97ceb9fd13689562528c1cd72cd34ef60` trên [PR #4](https://github.com/chung6a8m/serenity-api/pull/4). Phạm vi theo [thẻ increment](../../roadmap/increments.md#sapi-01a--membership-và-password-policies) và [ma trận nghiệm thu](../../verification/acceptance-matrix.md).

Ứng dụng lưu hash có tiền tố `v1$` từ ASP.NET Core Identity V3 `PasswordHasher`. Migration `20261204140000` mở rộng `Users.PasswordHash` từ 86 lên 256 ký tự, đồng bộ với `UserRow`. Login đọc tài khoản hiện hành từ SQL và chỉ nâng hash Serene legacy sau khi xác minh thành công. Cập nhật so khớp credential cũ theo byte cùng ID, username, nguồn và trạng thái. Form `/Account/ChangePassword` dùng cookie, CSRF và mật khẩu hiện tại. Sau khi đổi, form xóa cookie phiên đang sử dụng và yêu cầu đăng nhập lại.

Account hiện hành, `IPasswordSignInPolicy` và `IAccountSetupRequirement` được kiểm tra ở login, authorize, lúc đổi code và trước khi cookie được tự gia hạn. Throttle trong tiến trình giới hạn 50 lượt/30 phút theo ID tài khoản, dùng username chuẩn hóa cho tài khoản chưa tìm thấy. Đăng nhập giới hạn riêng 300 lượt/30 phút theo địa chỉ kết nối.

## Kết quả

| Acceptance | Kết quả quan sát trên SQL Server và TestServer | Trạng thái |
| --- | --- | --- |
| ACC-MEMBER-001 | Mật khẩu sai giữ nguyên hash legacy. Login đúng đổi sang `v1$`; login lại giữ nguyên hash mới. Đổi hoa thường trong digest mới làm login bị từ chối. | PASS · LOCAL_VERIFIED |
| ACC-MEMBER-002 | Form đổi mật khẩu yêu cầu CSRF và mật khẩu hiện tại. Reset gọi `UserCredentials.SetPassword` cho tài khoản hiện hữu. Mật khẩu cũ bị từ chối sau đổi hoặc reset và mật khẩu mới đăng nhập được. Cả hai đường được kiểm tra hash `v1$` trong SQL trước lần login kế tiếp. Metadata Row khớp kích thước SQL. Tạo user qua admin/signup và reset công khai thuộc phần route đóng. | PASS · LOCAL_VERIFIED |
| ACC-MEMBER-003 | Sai mật khẩu, inactive, tài khoản thiếu và lượt bị throttle cùng trả thông báo chung, không cấp cookie đăng nhập. Ca SQL collation chứng minh hai username quy về một ID dùng cùng bộ đếm. Một IP đạt hạn không khóa IP khác. | PASS · LOCAL_VERIFIED |
| ACC-MEMBER-004 | Policy và yêu cầu setup từ fixture được thử riêng. Login mới bị từ chối. Cookie qua nửa vòng đời không được gia hạn. GET authorize và consent POST không cấp code cho cookie bị từ chối. Form đổi mật khẩu trả 403 với cookie đó. Code có trước khi áp dụng yêu cầu không đổi được token. Fixture gỡ yêu cầu để xác nhận gate cho phép lại. Password grant trả lỗi giao thức. | PASS · LOCAL_VERIFIED |
| ACC-MEMBER-005 | Đọc credential cũ từ SQL, giữ rehash tại barrier, cho reset commit trong SQL rồi thả lần ghi có điều kiện của rehash. Rehash cập nhật 0 hàng; chỉ mật khẩu reset còn đăng nhập được. Snapshot cũ bị từ chối cả khi hash đã lưu chỉ đổi hoa thường. | PASS · LOCAL_VERIFIED |
| ACC-MEMBER-006 | GET/POST signup, forgot/reset và các route quản trị user được thử đều trả 404. Validator từ chối đăng nhập bằng hash cache của tài khoản LDAP. | PASS · LOCAL_VERIFIED |

## Tái lập

Lần chạy ban đầu trên source `84b4eb7f610b918380fdb2bb7e8591dff2c24fb8` diễn ra ngày 04/12/2026 lúc 18:37 ICT trên Windows 11 x64, SDK .NET 10.0.404, ASP.NET Core/.NET runtime 10.0.15 và SQL Server Developer 14.0.2150.2, collation `SQL_Latin1_General_CP1_CI_AS`. Serenity 10.12.0, OpenIddict 7.10.1 và các lock file giữ nguyên. Host chạy profile proof, seed synthetic và tạo database riêng cho fixture. Đặt `SAPI_SQL_TEST_CONNECTION` bằng kết nối tới SQL Server synthetic có quyền tạo database. Lần chạy local dùng Windows Integrated Security.

```powershell
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build
```

Lần chạy sau review ngày 04/12/2026 lúc 19:19 ICT trên cùng môi trường có build 0 warning, 0 error và suite đạt 60/60, 0 failed, 0 skipped. Log của lần chạy ban đầu nằm trong thư mục bỏ qua khỏi Git `artifacts/SAPI-01A/local-verification.txt`, SHA-256 `C9AB1B58DED9FA6D8A4627A1385DE005E817803A12BAE0E33603AAB2B4FEF62B`. [Workflow PR](https://github.com/chung6a8m/serenity-api/actions/workflows/bootstrap.yml?query=branch%3Acodex%2Fsapi-01a) lưu kết quả SQL, build và probes riêng.

## Giới hạn và trạng thái tích hợp

- Admin UI, signup, directory và reset công khai giữ trạng thái đóng. User synthetic được seed để kiểm chứng form đổi mật khẩu và dịch vụ reset nội bộ cho tài khoản hiện hữu. Đường tạo user nằm ngoài phạm vi PASS.
- Baseline chưa thể bật `IAccountSetupRequirement` cho người dùng thực tế. Kiểm thử hiện tại chứng minh hành vi của gate khi fixture bật hoặc gỡ yêu cầu. Increment mở setup phải cung cấp và kiểm thử luồng hoàn tất với quyền giới hạn. [Vòng đời xác thực](../../security/authentication-lifecycle.md#4-mật-khẩu-và-khả-năng-nâng-cấp-membership)
- Quota IP dùng địa chỉ kết nối trực tiếp mà host thấy trong proof. Hành vi qua reverse proxy chưa được kiểm chứng. Việc mở login qua ingress cần cấu hình trusted forwarded headers và kiểm chứng hai nguồn client trên ingress thật. [Điều kiện triển khai HTTPS và proxy](../../operations/deployment-and-upgrades.md#5-https-proxy-và-ranh-giới-webapi)
- TestServer chạy migration thật trên database fixture mới và sau đó thêm hash legacy để kiểm chứng tương thích. Migration giữ chiều rộng cột khi chạy xuống. Binary legacy cần được nâng cấp để đọc credential đã chuyển sang định dạng mới.
- SAPI-01C sở hữu revision và thu hồi các phiên hoặc token khác sau khi đổi/reset mật khẩu. SAPI-01A chỉ kiểm chứng việc vô hiệu hóa mật khẩu cũ và xóa cookie của form đổi mật khẩu hiện tại.
- Thay đổi nằm trong mã ứng dụng với 0 patch Serenity core. Trạng thái `CLOSED` cần bằng chứng của bản tích hợp vào nhánh mặc định theo [evidence policy](../../verification/evidence-policy.md).

## Tích hợp và closeout — 04/12/2026 (Asia/Bangkok)

**CLOSED** trong phạm vi proof synthetic. [PR #4](https://github.com/chung6a8m/serenity-api/pull/4) đã merge; source tích hợp `c6fb9fb90448a6837b57d38f07cef50a4926c149`. [Main CI 47334549616](https://github.com/chung6a8m/serenity-api/actions/runs/47334549616) (job `145046467381`) checkout đúng SHA này, restore/build server và hai probe thành công, 0 warning/error, SQL/TestServer **60/60 PASS**, 0 fail, 0 skip. Runner Ubuntu 24.04, .NET SDK 10.0.404 và SQL Server 2022 Developer CU28 16.0.4325.4 theo workflow đã pin. [Artifact 15840531908](https://github.com/chung6a8m/serenity-api/actions/runs/47334549616/artifacts/15840531908) (`sapi-bootstrap`, SHA-256 theo metadata GitHub: `2c19205853ec840384ce3c913b70dc586bacead50316b9830c929ea84068028c`, hết hạn `2026-12-18T12:30:09Z`). Reviewer đối chiếu raw job log và metadata, không tái giải nén archive hoặc chạy lại local proofs. Các bằng chứng local ở trên giữ nguyên provenance, không suy ra production/Protected CI. Xem [closeout SAPI-01](../SAPI-01/closeout.md) và các giới hạn đã ghi.

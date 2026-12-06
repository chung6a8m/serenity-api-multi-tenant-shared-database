# Kiểm chứng hồi quy định danh và CSRF

Lượt chạy 05/12/2026, 13:31–13:32 (UTC+07:00), trên Windows 11 x64 với SDK .NET `10.0.404`, runtime ASP.NET Core `10.0.15`, SQL Server Developer `14.0.2150.2` và Node `26.13.1`. Source kiểm thử `d2490d7e597f51d652793a34bc2f501b6ad839b1`, từ `main` tại `c8e6faba5529ee04ae82306b20f1fbbbb869bcb6`. Mỗi lệnh SQL integration bên dưới khởi tạo database synthetic riêng qua `AuthenticationFixture` và dọn database sau khi chạy. HTTP đi qua pipeline ứng dụng thật trong ASP.NET Core TestServer.

| Acceptance | Hồi quy trên source chuẩn | Mutant riêng |
| --- | --- | --- |
| `ACC-MUTATION-004` | `1/1 PASS · LOCAL_VERIFIED`. Sau khi tên cũ được cấp cho B có ID khác và không có `Warehouse:Read`, token cũ, token refresh và token đăng nhập mới của A đều trả subject, NameIdentifier, canonical username và quyền của A. Warehouse/List chỉ trả bản ghi dùng chung, loại bản ghi riêng của B. | Username `NOT_VERIFIED` |
| `ACC-MUTATION-005` | `3/3 PASS · LOCAL_VERIFIED`. Login, consent và logout chạy độc lập với cookie/form thật, từ chối các lần gửi thiếu hoặc sai antiforgery có và không có header cũ. Login vẫn yêu cầu xác thực, consent chưa cấp authorization/token và logout giữ bearer hoạt động. Form có antiforgery hợp lệ hoàn thành từng action. | CSRF `NOT_VERIFIED` |

Không có pha mutant build, FAIL hay restore. Provenance của [nhánh cache quyền](../SAPI-01C/closeout.md) và [nhánh record scope](../SAPI-04B/closeout.md#acc-mutation-005--oracle-phạm-vi-bản-ghi) áp dụng theo hồ sơ gốc. Kết quả HTTP ở đây dùng TestServer. Chrome/Kestrel nằm ngoài lượt chạy này.

## Lệnh tái lập

Đặt `SAPI_SQL_TEST_CONNECTION` trỏ tới SQL Server thử nghiệm với tài khoản có quyền tạo và xóa database synthetic. Lượt local dùng Windows Integrated Authentication trên máy local.

```powershell
dotnet tool restore
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx --no-restore
$project = 'tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj'
dotnet test --project $project --no-restore --no-build -- --filter-method '*RefreshKeepsTheStableSubjectWhenUsernameIsReassigned'
dotnet test --project $project --no-restore --no-build -- --filter-method '*RequiresAntiforgeryEvenWithLegacyHeader'
dotnet test --project $project --no-restore --no-build
```

## Đối chứng âm ở lớp test

Lượt chạy 05/12/2026 lúc 13:48 (UTC+07:00) trên Windows 11 và .NET SDK `10.0.404`. Source test `b4f0849e89ce48ce68225ba889e8eafc84d6956d`. Cả **9/9 ca đạt PASS · LOCAL_VERIFIED**, 0 fail, 0 skip. Các ca dùng lại assertion của regression HTTP với dữ liệu quan sát tổng hợp trong bộ nhớ.

| Acceptance | Đối chứng | Kết quả quan sát |
| --- | --- | --- |
| `ACC-MUTATION-004` | Sai subject, permission, NameIdentifier, canonical username hoặc có thêm bản ghi ngoài phạm vi. Mỗi ca thay đổi một quan sát. | 5/5 ca xác nhận assertion tương ứng báo lỗi. |
| `ACC-MUTATION-005` | HTTP `400` kèm cookie đăng nhập tổng hợp, có authorization hoặc access token sau consent, hoặc mất truy cập bearer sau logout. | 4/4 ca xác nhận assertion về tác dụng phụ báo lỗi dù status của POST vẫn là `400`. |

Đối chứng này kiểm tra assertion trên phản hồi và state tổng hợp. Phạm vi kết quả dừng ở lớp test. Các ca đối chứng chạy không cần SQL hay host, còn regression HTTP tiếp tục dùng TestServer và SQL Server thật. Cả hai mutation proof riêng giữ `NOT_VERIFIED`.

```powershell
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj --no-restore --no-build -- --filter-class '*AuthenticationOracleTests'
```

Phạm vi owner chấp thuận cho PR #17 gồm regression HTTP và đối chứng âm ở lớp test. Hai mutation proof còn thiếu được theo dõi riêng, với trạng thái `NOT_VERIFIED` cho nhánh username của `ACC-MUTATION-004` và nhánh CSRF của `ACC-MUTATION-005`. [Issue #18](https://github.com/chung6a8m/serenity-api/issues/18).

## CI của PR #17

Lượt chạy ngày 05/12/2026, 13:49–13:52 (UTC+07:00), xác nhận suite chuẩn trên PR HEAD `dbd653eaabe9293a5455746d3488e50b54a677c8`. Runner checkout merge ref `78dbad8632c16f8a78d18d366d5f2ce9cbff71d1`, có cùng cây Git với PR HEAD (`4f7472c3730cdbabefd527532d43496d90857277`). [PR #17](https://github.com/chung6a8m/serenity-api/pull/17) · [GitHub Actions run #47490884380](https://github.com/chung6a8m/serenity-api/actions/runs/47490884380).

**CI_VERIFIED** cho suite integration gồm **208 PASS, 0 FAIL, 1 skip**. Ca `RestoredSnapshotRequiresOfflineInvalidationBeforeReopeningTraffic` được đánh dấu explicit nên nằm ngoài lượt chạy mặc định. Kết quả này bao gồm 9 đối chứng âm ở lớp test. Cả hai mutation proof riêng vẫn `NOT_VERIFIED`.

Log suite nằm trong `tests.txt` của artifact `sapi-bootstrap`, hạn lưu đến 19/12/2026 lúc 13:51:56 (UTC+07:00). Thay đổi tài liệu bổ sung liên kết này giữ nguyên source và cấu hình kiểm thử của lượt chạy. [Artifact `sapi-bootstrap`](https://github.com/chung6a8m/serenity-api/actions/runs/47490884380/artifacts/15920710885).

Lượt chạy tiếp theo ngày 05/12/2026, 14:34–14:37 (UTC+07:00), xác nhận PR HEAD `295b79e5321cba08f6de8e5bb62718ecb3018305`. Runner checkout `299fd1fa3aa53eacba41d7f132a38a838f82c826`, có cùng cây Git với HEAD (`f00d953bdf08f15600004391965674efc29d52e7`). Suite integration đạt **208 PASS, 0 FAIL, 1 skip** cho cùng ca restore explicit. Artifact `sapi-bootstrap` lưu đến 19/12/2026 lúc 14:37:45 (UTC+07:00). [GitHub Actions run #47494697890](https://github.com/chung6a8m/serenity-api/actions/runs/47494697890) · [Artifact `sapi-bootstrap`](https://github.com/chung6a8m/serenity-api/actions/runs/47494697890/artifacts/15921494945).

# SAPI-01C — Thu hồi phiên và trạng thái tài khoản

| Thuộc tính | Giá trị |
| --- | --- |
| Kết quả | `VERIFIED · LOCAL_VERIFIED` |
| Source đã chạy | `44156a20c5abc93a090c1c9afa67e24bbb2fdecf` trên `codex/sapi-01c` |
| Ngày và múi giờ | 2026-12-04, Asia/Bangkok |
| Môi trường | Windows 11 10.0.26300, SDK .NET 10.0.404, runtime 10.0.15, SQL Server 14.0.2150.2 Developer |
| Package | Serenity 10.12.0, OpenIddict 7.10.1, EF Core SQL Server 10.0.15 theo lock files |

## Đường ghi và điểm thực thi

| Thao tác | Dữ liệu có thẩm quyền |
| --- | --- |
| Chọn một phiên qua bearer | Cập nhật `auth.TokenFamilies.RevokedAt` theo chủ sở hữu, ID và revision của caller. Family cùng revision được kiểm tra ở access/refresh. |
| Logout UI | Form có antiforgery kết thúc bản ghi `auth.BrowserLoginSessions` và các family gắn với lần đăng nhập đó trong một transaction EF Core. |
| Revoke-all qua bearer hoặc bridge `IAccountTokenRevoker` | Ghi revision mới và công việc `dbo.AccountTokenRevocations` cùng transaction Default. Revoke-all từ API đối chiếu revision đã xác thực. |
| Đổi mật khẩu qua form, reset qua `UserCredentials.SetPassword` | So sánh snapshot credential. Ghi hash, revision và công việc cleanup cùng transaction Default. Rehash giữ nguyên revision. |
| Deactivate, activate lại, hard-delete | Trigger trên `dbo.Users` cập nhật revision hoặc tạo công việc ở revision kế tiếp khi row bị xóa. Hàng đợi tồn tại qua hard-delete. Host proof dùng fixture SQL cho các thao tác trạng thái. |
| Gán vai trò, cấp/từ chối quyền qua user và role | Trigger ghi permission generation trong cùng transaction. Cache của Serenity dùng generation đã commit. TTL thu dọn các khóa cache cũ. |

Ở luồng code exchange, transaction cấp token giữ khóa đọc revision và phiên trình duyệt trước khi chèn family. Sau khi mutation giữ khóa ghi hoàn tất, cùng credential cũ không thể gắn với revision mới. Refresh nối tiếp giữ nguyên revision trong principal. Một response đã được phép phát hành ngay trước khi đổi revision có thể đến sau commit và bị từ chối ở lần sử dụng tiếp theo. Ràng buộc tương tự với thao tác ghi Warehouse thuộc ACC-REVOKE-012 ở SAPI-03A.

## Kết quả SQL và HTTP

| Acceptance | Quan sát |
| --- | --- |
| ACC-REVOKE-001 | Danh sách trả ID opaque, family hiện tại và metadata đúng phạm vi. Đánh dấu thu hồi đã commit trước HTTP 200. Gọi lại cùng family đã thu hồi trả 200. ID lạ và ID của tài khoản khác cùng trả 404. Family còn lại tiếp tục access/refresh. |
| ACC-REVOKE-002 | Revoke-all chặn tất cả family và cookie cũ của caller. Logout UI chặn các family cùng lần đăng nhập trình duyệt và bảo toàn lần đăng nhập độc lập. Fixture gọi `AccountSessionManager` từ package thật với store native chỉ dùng trong test. Native `End` và lý do `Replaced` giữ bearer hiện tại. `EndAll` gọi bridge SQL và thu hồi bearer của cả session ngoại lệ native. |
| ACC-REVOKE-003/004 | Form đổi mật khẩu, service reset, deactivate và delete chặn access/refresh/cookie/code cũ theo từng fixture. Đăng nhập lại với mật khẩu mới hoạt động sau đổi/reset. Kích hoạt lại giữ credential trước thu hồi ở trạng thái bị chặn. |
| ACC-REVOKE-005 | Constraint SQL 547 ở ghi revision và ghi outbox làm rollback thay đổi password/status, revision và work item trước commit. Kiểm tra kết quả cuối bằng SQL. |
| ACC-REVOKE-006 | SQL 547 chặn bàn giao sang family và lần thu hồi grant/token OpenIddict ở hai pha riêng. HTTP vẫn từ chối bộ token cũ khi bản ghi giao thức còn valid. Sau restart, SQL giữ hàng đợi pending. Retry đánh dấu family cũ, cập nhật grant/token và ghi hoàn tất. Family cấp ở revision mới vẫn access/refresh được. |
| ACC-REVOKE-008/010 | Khi cache đã nóng, vô hiệu hóa khả năng đọc bảng thẩm quyền trên SQL trả 503 cho bearer, refresh, authorize và trang cookie nhạy cảm. Hành động Warehouse và phát hành token dừng. Cookie cũ còn nguyên trên client bị từ chối ở authorize, đổi mật khẩu và submit consent. |
| ACC-REVOKE-009 | Barrier OpenIddict giữ request refresh trước cập nhật family hoặc sau commit phát hành. SQL và HTTP chứng minh response cạnh tranh giữ revision cũ. Barrier MVC riêng chứng minh revoke-all đã qua middleware không thể tăng tiếp revision mới hoặc thu hồi family mới. |
| ACC-REVOKE-011 | Ba biến thể giữ nguyên bearer và làm nóng cache quyền trước khi ghi. Cấp quyền trả 200, thu hồi trả 403, cấp lại trả 200 sau commit. SQL đối chiếu generation cho quyền user, quyền role và gán role. Rollback giữ quyền và generation đã commit. |

Quy tắc native `End`/`EndAll` được đối chiếu ở Serenity 10.12.0. Host Development dùng registry phiên trình duyệt của ứng dụng cùng bridge SQL, với reset từ mã tin cậy và thao tác trạng thái trong fixture. Mức thay đổi Serenity core là 0 patch. [Nguồn AccountSessionManager](https://github.com/serenity-is/Serenity/blob/96f7432b8a8616bc545c010dcc47346d38a6c21b/common-features/src/extensions/Modules/AccountSessions/AccountSessionManager.cs)

Ca migration sử dụng schema auth trước 01C và seed hai family. Family thiếu revision vào hàng đợi, trạng thái family đã thu hồi được giữ, và registry trình duyệt bắt đầu rỗng. Cutover với client thực đã đăng nhập qua binary 01B và topology production vẫn `NOT_VERIFIED`. Xem [hướng dẫn chuyển phiên bản](../../operations/deployment-and-upgrades.md#6-migration-và-bootstrap).

## Tái lập

```powershell
$env:SAPI_SQL_TEST_CONNECTION = 'Server=localhost;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
dotnet restore SerenityApi.slnx --locked-mode
dotnet build SerenityApi.slnx -c Release --no-restore
dotnet test --project tests/SerenityApi.IntegrationTests/SerenityApi.IntegrationTests.csproj -c Release --no-restore --no-build
```

Build Release đạt 0 lỗi và 0 cảnh báo. Toàn bộ suite SQL đạt **108/108**, 0 skip. Các test cấp database synthetic cho fixture, chạy migration thật và dọn sau khi hoàn tất.

```powershell
dotnet build src/SerenityApi.Web/SerenityApi.Web.csproj --no-restore
dotnet restore clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --locked-mode
dotnet build clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --no-restore
npm --prefix clients/web-probe ci --ignore-scripts
npm --prefix clients/web-probe run build
node scripts/contract-client-proof.mjs
```

Chrome 158.0.8127.89 và probe .NET kiểm chứng reader 200, denied 403, validation của state, refresh cạnh tranh và sử dụng token qua restart Kestrel theo [bootstrap](../../operations/bootstrap.md#chạy-proof-sapi-00c). Web probe cũng kiểm chứng mất ACK refresh và nhập credential lại.

Kiểm tra process chạy `pwsh -File artifacts/SAPI-01C/process-recovery.ps1` trên bản Release. Runner tạo một database synthetic, seed family và làm SQL từ chối ghi dấu chặn family trong lần bàn giao đầu tiên. Sau khi worker ghi nhận attempt, runner dừng cưỡng bức Kestrel bằng `Stop-Process -Force` và xác nhận account work vẫn pending trong SQL. Sau khi bỏ constraint, Kestrel có PID mới và worker tự hoàn tất bàn giao lẫn cleanup. Runner dùng một family synthetic cho phần process. Ca TestServer trong bảng trên kiểm tra thêm access/refresh thật và trạng thái grant/token.

## Kiểm tra hồi quy có chủ đích

| ID | Phép kiểm tra trên bản local tạm thời |
| --- | --- |
| ACC-MUTATION-001 | Tắt so sánh revision ở bearer. Cả hai biến thể đổi/reset mật khẩu phát hiện HTTP 200 thay cho 401. |
| ACC-MUTATION-004 | Nhánh cache quyền của 01C dùng generation cố định. Cả ba biến thể phát hiện quyền vừa cấp vẫn trả 403 với cùng bearer. |
| ACC-MUTATION-006 | Bỏ ghi công việc durable trong trigger. Biến thể lỗi ghi outbox phát hiện mutation trả thành công thay cho exception SQL và rollback. |

Suite chuẩn chạy lại trên mã đã khôi phục. Bản kiểm tra tạm thời build vào thư mục riêng.

| Artifact local trong `artifacts/SAPI-01C/` | SHA-256 |
| --- | --- |
| `build.txt` | `8633889336ec059669a877860c0a363b2665947b769f8f47ed306107bf4afcdf` |
| `suite.txt` | `9ec67b0ce9c99f6897856d18428b8aad3df45ad660aff8bde7c06cf37a80d2f1` |
| `client-flow.txt` | `ad09bb4a093df99487af99a5a1e120c625ed928b087d822498e99141803537dd` |
| `mutation-001.txt` | `2efa6f5945449d03a5e00abb9142dfde9abd2cc631ed97fbf6fe3092cbd2b3f9` |
| `mutation-004.txt` | `18c71378ded3bb61c1b8f68a9227466842493f1c8d09c195e46527249a673ec1` |
| `mutation-006.txt` | `50f069185771af3ce9fb9b34c24ae07e43d0d01e5f97897522ab695752a300c5` |
| `process-recovery.ps1` | `f248207bf8dfbbdce194fb693786f01576772dfb363e8fed274ce60500529b31` |
| `process-recovery.txt` | `186f7d183ad3d17626aca9063413b170bad56aad43a79e1e4bde806318409b9f` |

## Kiểm chứng sau review PR #6

Source `2b7ab4be3b32f4b36e70d5f823ddededbfd8e731` chạy ngày 2026-12-04 tại Asia/Bangkok, cùng môi trường và lệnh build/test ở trên. Toàn bộ suite SQL đạt **110/110**, 0 skip. Build Release đạt 0 lỗi và 0 cảnh báo. Runner web và .NET chạy lại thành công.

| Finding | Hồi quy đã kiểm chứng |
| --- | --- |
| P1 · Thu hồi family và cookie gốc | Bản trước sửa đổi được code cấp trước khi thu hồi. Bản sửa trả `invalid_grant` cho code đó và yêu cầu đăng nhập ở lần authorize tiếp theo của client đó. Client khác dùng cùng cookie giữ được token đang có và cấp được family mới. Đăng nhập lại cho phép client đã thu hồi lấy token mới. Code exchange và revoke giữ khóa trên cùng bản ghi browser login để tuần tự hóa kiểm tra với lần ghi thu hồi. [Finding P1](https://github.com/chung6a8m/serenity-api/pull/6#discussion_r4801037854) |
| P2 · Hạn tuyệt đối của cookie | Bản trước sửa vẫn trả 200 cho trang đổi mật khẩu khi chạm 30 ngày. Với cookie đã được gia hạn trước đó, bản sửa trả 403 tại mốc này, không phát cookie mới và từ chối code cũ. Test SQL riêng xác nhận hạn trong registry được thực thi ngay cả khi hạn trong cookie còn hiệu lực. Code exchange dùng mốc sớm hơn giữa SQL đã khóa và ticket để giới hạn phát hành. [Finding P2](https://github.com/chung6a8m/serenity-api/pull/6#discussion_r4801037864) |

| Artifact local trong `artifacts/SAPI-01C/review/` | SHA-256 |
| --- | --- |
| `build.txt` | `a0184c6585c9d7e01ad61c1e1501a99c737b6958055e670988db4ca0c7e744a9` |
| `suite.txt` | `02e36c63852b5ee70cead9a8512e21ca078e87006108d37ccb4afeaca159353d` |
| `client-flow.txt` | `ad09bb4a093df99487af99a5a1e120c625ed928b087d822498e99141803537dd` |

## Tích hợp và closeout — 04/12/2026 (Asia/Bangkok)

**CLOSED** trong phạm vi proof synthetic. [PR #6](https://github.com/chung6a8m/serenity-api/pull/6) đã merge; source tích hợp `7f25cf28e82a944134d1599e7419ca9586e8580a`. [Main CI 47357404185](https://github.com/chung6a8m/serenity-api/actions/runs/47357404185) (job `145125492254`) checkout đúng SHA này, restore/build server và hai probe thành công, 0 warning/error, SQL/TestServer **110/110 PASS**, 0 fail, 0 skip. Runner Ubuntu 24.04, .NET SDK 10.0.404 và SQL Server 2022 Developer CU28 16.0.4325.4 theo workflow đã pin. [Artifact 15851218654](https://github.com/chung6a8m/serenity-api/actions/runs/47357404185/artifacts/15851218654) (`sapi-bootstrap`, SHA-256 theo metadata GitHub: `f4789105e18e0bda1e47a107b0bbbf12b2309c8122806bb88bb135328bd95f77`, hết hạn `2026-12-18T14:48:53Z`). Reviewer đối chiếu raw job log và metadata, không tái giải nén archive hoặc chạy lại local proofs. Các bằng chứng local ở trên giữ nguyên provenance, không suy ra production/Protected CI. Xem [closeout SAPI-01](../SAPI-01/closeout.md) và các giới hạn đã ghi.

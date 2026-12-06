# Client .NET Warehouse

Probe dùng [SDK sinh từ OpenAPI](../dotnet-sdk/Generated.cs) để gọi Warehouse, `/me` và session list, kiểm tra payload PascalCase và giải mã service errors. Duende.IdentityModel 8.1.0 tạo request authorize và đổi code. Kestrel chỉ lắng nghe loopback để nhận callback của system browser. Probe có lockfile riêng và chạy độc lập với solution server.

## Làm việc với Warehouse

Sau khi chuẩn bị host Development ở mục dưới, chạy client:

```powershell
dotnet run --project clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --no-build -- warehouse
```

Đăng nhập bằng browser hệ thống và chấp thuận `warehouse.read warehouse.write offline_access`. Nhập `help` để xem lệnh tại dấu nhắc `Ready.`. Các lệnh dùng cùng SDK 1.2.0 và quyền thực thi do server kiểm tra.

| Thao tác | Lệnh |
| --- | --- |
| Đọc theo trang, mở chi tiết | `list [skip] [take]`, `show <WarehouseId>`. Mặc định 50, tối đa 200 bản ghi mỗi trang. |
| Tạo bản nháp mới | `new`, `set code WH-001`, `set name Warehouse One`, `set note Example`, `save`. |
| Sửa bản ghi | `edit <WarehouseId>`, `set name Updated name`, `save`. Lệnh chỉ gửi các trường đã chỉnh cùng phiên bản đã đọc. `clear-note` ghi `null`. Bỏ qua Note giữ nguyên giá trị. |
| Xem hoặc bỏ nội dung nhập | `draft`, `discard`. Lưu hoặc chạy `discard` trước khi dùng `new` hay `edit` để thay bản nháp đã chỉnh sửa. Khi có xung đột phiên bản, dùng `show <WarehouseId>` để đối chiếu. Dùng `rebase` nếu muốn tiếp tục với phiên bản vừa xem. |
| Xóa bản ghi | `show <WarehouseId>` rồi `delete <WarehouseId>`, hoặc gửi `delete <WarehouseId> <Version>` với phiên bản đã kiểm tra. |
| Quản lý phiên | `sessions`, `revoke <SessionId>`, `logout` hoặc `logout-all`. |
| Kiểm tra refresh và đổi tài khoản | `refresh` chạy hai lần lấy token đồng thời trong một family. `signin` mở lượt authorization tương tác mới. |

Khi API trả 401 hoặc xoay refresh mất phản hồi, nhập `signin` để tiếp tục. Nếu dịch vụ tạm thời gián đoạn trong bước kiểm tra hồ sơ sau khi đổi code, dùng `signin` để thử lại bước kiểm tra với phiên đang chờ xác nhận. Client giữ bản nháp trong bộ nhớ và chỉ hiển thị lại sau khi server xác nhận cùng subject. Khi thao tác ghi mất phản hồi, dùng `list` hoặc `show` để xác định trạng thái trước khi gửi thao tác mới. Khi logout offline, CLI xóa trạng thái cục bộ và báo chưa xác nhận thu hồi ở server. Cookie SSO thuộc browser hệ thống.

Access token chỉ ở bộ nhớ. Trên Windows, vault mặc định dùng DPAPI CurrentUser với refresh file theo HTTPS authority, public client ID và subject đã xác nhận qua `/me` ở `%LOCALAPPDATA%\SerenityApi\DotnetProbe`. Một tiến trình Windows giữ lease độc quyền theo authority và client ID, kể cả khi tiến trình chỉ đang chờ lệnh. `exit` giữ refresh đã mã hóa để có thể tiếp tục phiên khi chạy lại. Logout xóa file refresh. Client xóa refresh đã lưu trước mỗi lần gọi rotation, rồi lưu refresh mới sau phản hồi hợp lệ. Đặt `SAPI_PROBE_MEMORY_ONLY=1` để chạy tiến trình có family độc lập. Mỗi tiến trình chế độ này cần đăng nhập khi chạy lại. Các nền tảng ngoài Windows cũng dùng chế độ bộ nhớ. Ở managed profile, mỗi lượt đăng nhập bind một cổng loopback động. Proof Development dùng port 4174. Vault từ bản cũ cần đăng nhập lại để tạo partition mới.


## Build và chạy thủ công

Cần .NET SDK **10.0.404** và host Development HTTPS với database synthetic theo [hướng dẫn bootstrap](../../docs/operations/bootstrap.md). Migration đăng ký `sapi-dotnet-probe` với callback `http://127.0.0.1:4174/callback`.

Từ thư mục repository:

```powershell
$env:SAPI_PROBE_AUTHORITY = 'https://localhost:5081'
dotnet restore clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --locked-mode
dotnet build clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --no-restore
dotnet run --project clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --no-build -- reader
dotnet run --project clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --no-build -- reader --refresh
dotnet run --project clients/dotnet-probe/SerenityApi.DotnetProbe.csproj --no-build -- denied
```

Với mỗi lệnh `run`, đăng nhập tài khoản synthetic tương ứng trong browser và xác nhận **Allow**. Dùng phiên riêng hoặc xóa cookie của authority trước lượt tiếp theo nếu browser giữ phiên đăng nhập trước đó. Probe chờ callback tối đa năm phút. Transport SDK gửi access token trong header Bearer qua HTTPS. Transport sở hữu handler với cookie và redirect tự động bị tắt. Token và code chỉ ở bộ nhớ.

Kỳ vọng `reader` đọc đúng fixture bằng List/Retrieve và xác nhận field selection. `reader --refresh` yêu cầu hai lần lấy access token đồng thời, chờ cùng một lần xoay refresh token rồi kiểm tra kết quả đọc. Kỳ vọng `denied` nhận 403 và `AccessDenied` từ cả hai action. Xem [web probe](../web-probe/README.md#chạy-lại-cả-hai-probe-qua-chrome) để chạy cả hai tự động, gồm ca callback sai state.

Probe xin `warehouse.read offline_access` và giữ token trong bộ nhớ của từng tiến trình. Nếu refresh lỗi hoặc mất phản hồi, probe bỏ cặp token và thoát với mã `3`. Chạy lại để bắt đầu một lượt đăng nhập tương tác với `prompt=login` và PKCE mới.


## Managed profile

Đăng ký public Native client theo [runbook](../../docs/operations/managed-clients.md). Cấu hình các biến bên dưới cùng lúc. Đặt callback với IP literal và path giống manifest. Probe lấy port từ listener đang lắng nghe, dùng system browser và gửi nguyên callback đó khi đổi code.

```powershell
$env:SAPI_PROBE_AUTHORITY = 'https://localhost:5081'
$env:SAPI_PROBE_CLIENT_ID = 'warehouse-native'
$env:SAPI_PROBE_REDIRECT_URI = 'http://127.0.0.1/callback'
$env:SAPI_PROBE_SCOPES = 'warehouse.read offline_access'
dotnet run --project clients/dotnet-probe -- reader --refresh
```

Dùng `warehouse.read warehouse.write offline_access` với registration cho phép ghi nếu thử mutation. Probe phân biệt HTTP 503 của token endpoint với credential không hợp lệ. Một refresh đã gửi có thể đã được dùng, nên tiến trình bỏ credential cũ và yêu cầu đăng nhập lại sau khi authority phục hồi.

# Web client Warehouse

Client chạy TypeScript trong Chrome và gọi Warehouse, `/me` và session API qua [SDK sinh từ OpenAPI 1.2.0](../typescript-sdk/src/generated.ts). Client dùng `oauth4webapi` 3.8.9 cho PKCE, kiểm tra callback state và đổi authorization code. Source và dependency graph của client độc lập với assembly server và Serenity corelib.

## Build và chạy thủ công

Cần Node.js **26.13.1**, Chrome, và host Development với chứng chỉ HTTPS được máy và Chrome tin cậy. Chuẩn bị database synthetic, áp dụng migration, chạy host và tạo dữ liệu thử như mô tả trong [hướng dẫn bootstrap](../../docs/operations/bootstrap.md). Migration đăng ký `sapi-web-probe` với callback `http://127.0.0.1:4173/callback`.

Từ thư mục repository:

```powershell
$env:SAPI_PROBE_AUTHORITY = 'https://localhost:5081'
npm --prefix clients/web-probe ci --ignore-scripts
npm --prefix clients/web-probe run build
npm --prefix clients/web-probe test
npm --prefix clients/web-probe start
```

Mở [client loopback](http://127.0.0.1:4173/) và chọn **Sign in to Warehouse**. Luồng này xin `warehouse.read warehouse.write offline_access`. Chọn **Sign in as another user** để yêu cầu nhập lại tài khoản khi cookie đăng nhập vẫn còn hiệu lực. Mỗi lượt cấp phiên có bước xác nhận **Allow** tại authority.

- Chọn kích thước trang, dùng **Previous** và **Next**, hoặc mở một mục trong danh sách để đọc chi tiết. Dùng **New warehouse** để tạo và **Save** để lưu. Chọn **Clear note (set to null)** để xóa giá trị ghi chú. Khi sửa, client gửi những trường đã thay đổi và phiên bản của bản ghi đã đọc. Tác vụ ghi trả về theo quyền `Warehouse:Create`, `Warehouse:Update` hoặc `Warehouse:Delete` của tài khoản.
- Dùng **Reload list** sau khi ghi thành công. Với lỗi trùng Code, sửa bản nháp rồi lưu. Với lỗi xung đột phiên bản hoặc kết quả ghi chưa rõ, dùng **Compare saved data** để đối chiếu. Với Create chưa rõ kết quả, Compare tra Code đã gửi và giữ nguyên nội dung đang nhập. Save vẫn khóa kể cả khi truy vấn trả về rỗng trong phạm vi đọc. Dùng **Discard draft** và xác nhận để kết thúc đối soát. Trường hợp máy chủ trả lỗi quyền hoặc lỗi xác minh trạng thái bảo mật, client hiển thị mã lỗi và giữ bản nháp.
- Dùng **Refresh access** để hai request chia sẻ một lần xoay refresh token trong tab. Mỗi tab có family riêng, kể cả khi dùng chung cookie tại authority. Nếu lần xoay mất phản hồi hoặc API trả `401`, client yêu cầu đăng nhập lại. Khi chủ động chọn **Sign in again**, bản nháp chưa lưu đi cùng transaction PKCE trong `sessionStorage` tối đa năm phút. Callback xóa transaction và chỉ khôi phục bản nháp khi `/me` xác nhận cùng `Subject`. Access token và refresh token chỉ nằm trong bộ nhớ từng tab.
- Khi tải hồ sơ sau đăng nhập bị lỗi tạm thời, dùng **Retry loading profile** để tiếp tục với phiên đã cấp. Bản nháp chờ trong bộ nhớ đến khi xác nhận được tài khoản.
- Dùng **Revoke session** để thu hồi một phiên khác của cùng tài khoản, **Log out this session** để thu hồi phiên hiện tại, hoặc **Revoke all sessions** để thu hồi toàn bộ. Nếu không xác nhận được thu hồi, client dọn dữ liệu cục bộ và hiển thị trạng thái chưa xác nhận. Cookie đăng nhập tại authority có vòng đời riêng theo thao tác đã chọn.

## Kiểm tra tương thích đường đọc

Chọn **Check Warehouse reads** với tài khoản có `Warehouse:Read` và **Check access denial** với tài khoản thiếu quyền đó. Mở phiên Chrome riêng cho từng tài khoản để cookie tại authority tương ứng với tài khoản muốn thử.

Kết quả reader xác nhận `List` và `Retrieve` trả 200, đọc đúng record synthetic, trả số phân trang và bỏ `Note` khi gửi `ExcludeColumns`. Kết quả denied xác nhận SDK giải mã 403 cùng `Error.Code = AccessDenied` từ cả hai action. Cả hai lượt kiểm tra quyền công khai trong `/me` và phiên hiện tại. Token chỉ ở bộ nhớ. `sessionStorage` giữ state, PKCE verifier và thời hạn trong thời gian chuyển trang, rồi xóa transaction khi nhận callback.

Chọn **Refresh session and check Warehouse** để kiểm tra hai yêu cầu lấy access token cùng chờ một lần refresh. Probe thay cả cặp token sau phản hồi hợp lệ. Mỗi trang giữ family riêng, kể cả khi các tab dùng cùng cookie tại authority. Lần mở trang mới thực hiện authorization riêng. Nếu refresh lỗi hoặc mất phản hồi, probe bỏ cặp token và hiển thị **Sign in again** để bắt đầu PKCE mới với `prompt=login`.

## Chạy lại cả hai probe qua Chrome

Build [probe .NET](../dotnet-probe/README.md) ở cấu hình Debug. Cung cấp `SAPI_PROBE_AUTHORITY`, `SAPI_PROBE_READER_USER`, `SAPI_PROBE_READER_PASSWORD`, `SAPI_PROBE_DENIED_USER` và `SAPI_PROBE_DENIED_PASSWORD` trong môi trường tiến trình. Dùng tài khoản synthetic và giữ biến mật khẩu ngoài file cấu hình, command history và evidence.

```powershell
npm --prefix clients/web-probe run proof
```

Driver Playwright 1.57.0 tự mở web probe, điều khiển Chrome qua login, consent và callback, rồi thực hiện quy trình tương tự cho .NET probe trong phiên Chrome mới. Hai probe cùng kiểm tra từ chối callback sai state. Ca mất phản hồi chuyển một refresh thật đến authority, giữ lại response thành công, đợi timeout của trình duyệt và kiểm tra đăng nhập tương tác lại. Runner `scripts/contract-client-proof.mjs` còn khởi động lại tiến trình Kestrel trên cùng origin để kiểm tra access và refresh token đã cấp trước restart. Driver chỉ công bố phiên bản Chrome, kết quả assertion và bước thất bại nếu có. Khi chạy driver, để trống các cổng loopback 4173 và 4174.

Proof tương thích yêu cầu database chỉ chứa một Warehouse `00000000-0000-4000-8000-000000000001` với `Code = SAPI-DEMO`, `Name = Synthetic Warehouse` và `Note = Synthetic note`. Luồng này xin `warehouse.read offline_access` qua authorization code có PKCE S256.


## Managed profile

Đăng ký public Web client theo [runbook](../../docs/operations/managed-clients.md). Server probe hỗ trợ HTTPS trên IPv4 loopback với một port được cấu hình trước. Dùng callback đã đăng ký chính xác và khai báo origin của callback trong `BrowserOrigins`. Certificate và private key PEM lấy từ cấu hình local và giữ ngoài repository.

```powershell
$env:SAPI_PROBE_AUTHORITY = 'https://localhost:5081'
$env:SAPI_PROBE_CLIENT_ID = 'warehouse-web'
$env:SAPI_PROBE_REDIRECT_URI = 'https://127.0.0.1:4443/callback'
$env:SAPI_PROBE_SCOPES = 'warehouse.read offline_access'
$env:SAPI_PROBE_TLS_CERT = '<absolute PEM certificate path>'
$env:SAPI_PROBE_TLS_KEY = '<absolute PEM private key path>'
npm --prefix clients/web-probe run build
node clients/web-probe/server.mjs
```

Web probe giữ access và refresh trong bộ nhớ. OAuth state và PKCE transaction có hạn và gắn với authority, client và callback. Warehouse draft chỉ được khôi phục cho subject ban đầu sau khi đọc lại `/me`.

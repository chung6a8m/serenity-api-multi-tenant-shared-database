# Vận hành managed clients

Managed profile dùng một manifest với `Authentication:Clients`. Xem [manifest mẫu](managed-clients.example.json) và [cách cấu hình chứng chỉ, SQL và key ring](sapi-04a-recovery.md#publish-migration-và-start). `ClientId` là public ID cố định. Web dùng callback HTTPS chính xác và danh sách HTTPS origins riêng. Native dùng callback HTTP với địa chỉ IP literal `127.0.0.1` hoặc `[::1]`, path chính xác và port tạm thời do listener bind. Cả hai dùng Authorization Code với S256 PKCE.

## Cài mới hoặc cập nhật manifest

1. Đóng ingress và dừng host trong cửa sổ bảo trì. Cấu hình manifest, keys và kết nối đúng database.
2. Chạy `dotnet $sapiHost --migrate`. Host áp dụng schema và seed scopes nghiệp vụ. Bước này không cấp registrations managed.
3. Chạy `dotnet $sapiHost --reconcile-clients plan`. So khớp diff với thay đổi dự kiến. Entry vắng mặt trong manifest sinh `Remove`. `Enabled=false` giữ application đã đăng ký nhưng từ chối yêu cầu protocol và bearer.
4. Chạy `dotnet $sapiHost --reconcile-clients apply`, rồi chạy lại `plan` để kiểm tra. `Unchanged` không tạo generation mới. Đổi chỉ `DisplayName` giữ generation hiện tại.
5. Khởi động host với cùng manifest và kiểm tra `/health/ready`. Startup và readiness chỉ đọc, các sai khác phải được xử lý bằng reconcile. Kiểm thử login và API từ từng client được thay đổi trước khi mở ingress.

Plan chỉ in action, public client ID và generation. Apply chỉ quản lý inventory do host sở hữu. Application trùng ID bên ngoài inventory làm giao dịch thất bại. Một client ID đã xóa vẫn có tombstone để khi dùng lại không tái sử dụng generation.

## Nâng cấp từ cấu hình đơn

Giữ cấu hình `Authentication:Client` cũ ở lần nâng cấp đầu tiên, gồm `Id`, `RedirectUri` và lựa chọn `EnableBrowserCors`. Sau `--migrate`, chạy `--reconcile-clients plan --adopt-legacy` rồi `--reconcile-clients apply --adopt-legacy` nếu application và chính sách chính thức khớp cấu hình đơn. Lệnh chỉ được áp dụng cho ID cũ đã xác định. Nếu có sai khác, xác minh bản đăng ký và cấu hình đã triển khai trước khi tiếp tục.

Lần adopt đầu tiên chặn credential chưa có generation và đánh dấu các family cũ để cleanup. Lên lịch đăng nhập lại. Sau đó thay cấu hình đơn bằng một entry Web trong manifest, giữ ID, callback, hai scope Warehouse, refresh và origin cũ nếu trước đó đã bật. Chạy plan để kiểm tra trước khi áp dụng. Chỉ cấu hình một trong hai dạng. Rollback manifest bằng reconcile tạo generation mới khi chính sách bảo mật đổi. Giữ bảng generation/tombstone khi downgrade binary. Khi downgrade binary hoặc khôi phục backup, thực hiện [quy trình vô hiệu hóa phiên](sapi-04a-recovery.md#restore-từ-snapshot-cũ) trước khi mở ingress. Gate tăng generation cho mọi đăng ký managed và tombstone được khôi phục, đồng thời giữ các dòng đó để reconcile tiếp.

## Giao dịch và phạm vi origin

Reconcile khóa inventory trước khi chạm official application hoặc family. Phát hành giữ khóa đọc trên registration qua commit, sau đó khóa account và browser login hoặc family theo luồng hiện có. Warehouse write đọc registration → account → family trong cùng transaction nghiệp vụ. Giao dịch đến trước có thể commit trước ranh giới thu hồi. Giao dịch đến sau kiểm tra lại generation và bị từ chối nếu credential đã cũ. Apply commit thay đổi application, generation/tombstone và `RevokedAt` trong một transaction. Worker hiện có dọn authorization/token theo family đã thu hồi.

Preflight dùng hợp của origins Web còn bật và khớp DB. Actual token response dùng chính sách client đã qua kiểm tra registration. Actual API response dùng client của bearer token đã xác minh. Native không thêm origins. Quy tắc CSRF ở browser login và consent tiếp tục áp dụng.

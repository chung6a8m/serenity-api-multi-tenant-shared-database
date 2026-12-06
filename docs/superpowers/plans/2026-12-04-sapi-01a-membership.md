# Kế hoạch triển khai SAPI-01A

[Thẻ increment](../../roadmap/increments.md#sapi-01a--membership-và-password-policies) và [vòng đời xác thực](../../security/authentication-lifecycle.md) là đặc tả. Checkout tại chỗ trên nhánh riêng từ `origin/main`. Giữ nguyên các gói baseline và không sửa Serenity core.

## Credential và SQL

- Giữ cách đọc hash Serene cũ để chuyển tiếp. Ghi format có version từ Microsoft PasswordHasher và mở rộng cột SQL cùng metadata Row. Dùng một contract cho đổi mật khẩu, reset do ứng dụng gọi cho user hiện hữu và rehash. Tạo user qua admin hoặc signup đang đóng.
- Đọc account từ SQL. Ghi rehash có điều kiện theo ID, trạng thái và các byte của credential đã đọc. Kiểm chứng trường hợp reset commit trước một lần rehash đã đọc hash cũ.
- Thử login sai/đúng với cả hai format, lưu và đọc lại từ SQL. Thử hash mới bị đổi hoa thường và trường hợp so sánh SQL thông thường coi giá trị đã thay đổi là bằng.

## HTTP và policy

- Dùng cùng gate kiểm tra account, password sign-in policy và account setup tại login, authorize với cookie cũ và đổi code lấy token.
- Giữ lỗi login chung và throttle trên đường login thực. Mở form đổi mật khẩu tương tác yêu cầu cookie, mật khẩu hiện tại và CSRF. Giữ admin UI, signup, directory và reset công khai ngoài tập route.
- Thử từ chối account thiếu, inactive, directory, hoặc đang bị policy/setup chặn. Xác minh grant mật khẩu bị từ chối, cookie cũ không cấp code khi account bị chặn, và đổi mật khẩu thành công vô hiệu hóa mật khẩu cũ.

## Bằng chứng và bàn giao

- Chạy integration suite trên SQL Server thật, ghi phiên bản, lệnh, SHA và giới hạn. Cập nhật acceptance matrix, roadmap và hồ sơ 01A. Chuẩn bị PR độc lập.

# Serene source provenance

Seed được chọn từ [Serene.Web tại Serenity commit `96f7432b8a8616bc545c010dcc47346d38a6c21b`](https://github.com/serenity-is/Serenity/tree/96f7432b8a8616bc545c010dcc47346d38a6c21b/serene/src/Serene.Web).

- `Modules/Administration` và `Modules/Common/AppServices` giữ các Row, permission keys, user model/validator và dịch vụ người dùng, vai trò, quyền. Các tệp giữ path tương ứng upstream và đổi namespace sang `SerenityApi`. Trong bản seed của ứng dụng, `UserHelper.IsValidUsername` từ chối chuỗi rỗng và kiểm tra cả ký tự cuối.
- `Migrations/DefaultDB` giữ các migration Initial, Permissions và NormalizedUsernameAndEmail. Initial dùng tài khoản synthetic bất hoạt, không khởi tạo tài khoản admin mặc định của template. UserPreferences và ExceptionLog thuộc phần UI/logging chưa có trong baseline.
- `Initialization/` áp dụng phần cần dùng của Serene Startup cho host tối thiểu. Migration được gọi riêng qua `--migrate`. Bề mặt HTTP chỉ ánh xạ controller của ứng dụng và `GET /health/live`. Chưa nạp Account pages, quản trị UI, lookup qua DynamicData, upload, reporting, assets UI hay demo Northwind/BasicSamples.

[Giấy phép MIT của Serene](Serene-LICENSE.md) và [Serenity notices](Serenity-NOTICE.md) đi kèm bản seed. Xem [đối chiếu package và source](../../../docs/references/upstream-baseline.md).

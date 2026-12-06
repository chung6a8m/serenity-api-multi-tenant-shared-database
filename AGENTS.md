# Hướng dẫn bổ sung dành cho repository multi-tenant

Repo chính là `chung6a8m/serenity-api-multi-tenant-shared-database`, **không phải** `chung6a8m/serenity-api`. Baseline nguồn đã pin `288a1c714e9f9d206705ef6227654c017e6a33fd`; tuyệt đối không push/sửa repository nguồn. Đọc `docs/tenancy/README.md`, ADR, roadmap và acceptance trước khi triển khai một increment. Shared SQL Server database, mọi tenant-owned row bắt buộc có TenantId do server kiểm soát. Security/auth/lookup/cache/admin/SDK phải giữ tenant isolation end-to-end, ưu tiên 0 patch Serenity core. Evidence của SAPI nguồn không thay thế bằng chứng MTSD; không tuyên bố PASS khi chưa kiểm chứng SQL thật.

Các quy tắc nguồn còn áp dụng dưới đây, ngoại trừ tên repository/bối cảnh được thay bằng yêu cầu multi-tenant ở trên.

---

# Hướng dẫn làm việc trong serenity-api

## Bối cảnh và phạm vi

Repository thuộc dự án `serenity-v10-api`. Đọc [README](README.md), [owner decisions](docs/decisions/owner-decisions.md), [architecture](docs/architecture/overview.md), increment đang được giao và các ADR liên quan trước khi sửa.

Chủ dự án đã chấp thuận kiến trúc nền. Tiếp tục thực hiện các bước cần thiết nằm trong nhiệm vụ được giao, gồm phân tích, sửa, kiểm chứng, commit và chuẩn bị PR khi phù hợp; không xin lại phép cho các quyết định đã được chấp thuận. Một yêu cầu cập nhật tài liệu không tự mở rộng thành yêu cầu triển khai toàn bộ roadmap.

## Nguyên tắc kỹ thuật

1. Mục tiêu 0 patch Serenity core. Ưu tiên cấu hình, DI, interface, subclass, behavior và mã ứng dụng. Giữ chứng cứ khi điểm mở rộng thực sự không đủ; không fork diện rộng để bỏ qua lỗi tích hợp.
2. Serenity framework 10.12.0 và Serene source cùng commit là baseline nguồn; package template được xác minh riêng. OpenIddict 7.10.1 là candidate pin. Xem [upstream baseline](docs/references/upstream-baseline.md) trước khi chọn package/toolchain.
3. Dùng một host và các module rõ trách nhiệm. Giữ người dùng/quyền của Serene, official OpenIddict EF Core stores riêng; không tự thay DAL nghiệp vụ hoặc đưa thêm authentication microservice.
4. Business API yêu cầu bearer scheme rõ ràng. Cookie chỉ theo chính sách cho login/admin/BFF nếu có. Không vô hiệu hóa CSRF toàn host để làm một request chạy được.
5. Resolve user bằng subject ID ổn định, sau đó tạo NameIdentifier và canonical username phù hợp Serenity. Không tin username cũ trong token như nguồn định danh duy nhất.
6. Giữ semantics Serenity JSON: PascalCase output, strict unknown members, Row assignment tracking và phân biệt thiếu trường/null. Contract và SDK phải được kiểm chứng từ payload thật.
7. Quyền và phạm vi bản ghi phải được thực thi phía server, gồm lookup, file và export khi có. UI ẩn nút không phải bằng chứng bảo vệ API.
8. Theo [authentication lifecycle](docs/security/authentication-lifecycle.md) cho expiry, rotation, revocation, account-state và hash migration. Token/secret/password không đi vào log, fixture, ảnh chụp hay evidence công khai.
9. Không gọi mutation nghiệp vụ lại một cách tự động sau timeout/mất ACK nếu chưa có idempotency/outcome contract cho thao tác đó.
10. Không thêm middleware/framework/lớp repository chỉ để bọc lại các khả năng Serenity đã có. Ghi trade-off nếu thay đổi ranh giới kiến trúc đã duyệt.

## Quy trình increment

- Mỗi PR MTSD ưu tiên một increment trong [roadmap multi-tenant](docs/tenancy/roadmap.md); roadmap [SAPI nguồn](docs/roadmap/increments.md) chỉ là lịch sử baseline. Có thể chia nhỏ khi đầu ra được review độc lập, cập nhật dependency và acceptance mapping cùng lúc.
- Bắt đầu từ HEAD mới của nhánh mặc định; bảo toàn thay đổi đang có. Không force-push, ghi đè lịch sử hay bỏ điều kiện bảo vệ nhánh để hoàn thành công việc.
- Yêu cầu triển khai một increment bao gồm các sửa chữa và kiểm chứng cần thiết cho increment đó. Việc merge theo yêu cầu của người dùng và chính sách repository hiện hành; không suy diễn thành tự động merge mọi increment tương lai.
- Tài liệu nền ban đầu được commit vào `main` theo yêu cầu tạo repository của chủ dự án. Các increment ứng dụng đi qua PR độc lập.
- Không nhúng review/approval phát sinh thành điều kiện kinh doanh hoặc yêu cầu nghiệm thu production ngoài phạm vi đã giao.

## Kiểm chứng và báo cáo

- Tuân thủ [evidence policy](docs/verification/evidence-policy.md). Phân biệt SOURCE_REVIEWED, LOCAL_VERIFIED, CI_VERIFIED, NOT_VERIFIED và BLOCKED.
- Đối với auth/security/transaction, viết test chứng minh hành vi và hồi quy cụ thể; dùng SQL thực cho rotation/race/migration. Không thay bằng mock rồi ghi nhận là integration PASS.
- Thay đổi tài liệu kiểm tra liên kết, tính nhất quán và diff; không yêu cầu chạy suite ứng dụng chưa tồn tại hoặc viết test chỉ lặp lại nội dung tài liệu.
- Gắn bằng chứng với source HEAD, command, môi trường, kết quả và giới hạn. Mã nguồn được đọc, build thành công và test PASS là ba loại bằng chứng khác nhau.
- Không nới timeout/retry, bỏ assertion, thay oracle hoặc đánh dấu case bị skip thành PASS để đạt kết quả xanh.
- Cập nhật roadmap và closeout theo evidence thực tế. Khi tắc vì thiếu capability/access, ghi rõ phần hoàn tất, blocker cụ thể và bước mở khóa; không tạo kết quả giả.

## Quy ước mã và tệp

- Theo `.editorconfig` và `.gitattributes`: C#/Markdown ưu tiên UTF-8 BOM và CRLF khi checkout; tệp tooling và web client dùng UTF-8 không BOM/LF theo override.
- Tên namespace dự kiến `SerenityApi`; exact SDK/tool versions và cấu trúc solution được xác nhận ở SAPI-00A.
- Dùng `rg` khi tìm nội dung. Giữ patch có phạm vi, tránh commit binary build, package cache, credentials và raw evidence nhạy cảm.
- Khi bổ sung source upstream, ghi provenance và giữ license/notice tương ứng. Không tự cấp giấy phép mới cho toàn repository.

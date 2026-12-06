# Closeout: <increment>

> Template, không phải kết quả kiểm chứng. Thay toàn bộ placeholder bằng thông tin quan sát được trước khi dùng.

## Phạm vi và trạng thái

- Increment / mục tiêu:
- PR và source commit SHA:
- Commit đã tích hợp nếu khác:
- Trạng thái increment:
- Người/môi trường kiểm chứng, thời gian có timezone:
- Reference tới card trong roadmap và acceptance IDs:

## Thay đổi và hành vi đạt được

Giải thích vấn đề, thay đổi cần thiết, hành vi quan sát được. Phân biệt core upstream patch với application-owned integration.

## Kết quả

| Acceptance ID | Expected | Observed | PASS/FAIL/NOT_VERIFIED/BLOCKED | LOCAL_VERIFIED/CI_VERIFIED | Artifact/log |
| --- | --- | --- | --- | --- | --- |
| <ID> | <expectation> | <observation> | <result> | <provenance> | <location> |

## Khả năng tái lập

- Exact command/script:
- SDK/runtime/packages:
- SQL version/image digest, schema version:
- Authentication/lifetime/leeway/limits settings có ảnh hưởng:
- Fixture/seed identity (không ghi password/token):
- Raw artifact manifest và hash:

## Rủi ro và phần chưa chứng minh

Ghi case skip/block, lỗi chưa xử lý, limitation và ảnh hưởng tới dependency kế tiếp. Không gọi một ngoại lệ là được chủ dự án chấp thuận nếu chưa có chỉ thị cụ thể.

## Quyết định closeout

- Điều kiện card đã đạt/chưa đạt:
- Patch register: 0 hoặc liên kết record cụ thể:
- Roadmap cập nhật:
- Bước tiếp theo có dependency đủ:

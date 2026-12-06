# Milestone SAPI-00 — Architecture proof closeout

**CLOSED — 04/12/2026 (Asia/Bangkok).** Phạm vi là proof đọc Warehouse trên Development với dữ liệu synthetic, không phải release production. Kết quả tổng hợp: **0 patch Serenity core**, host .NET 10 và hai client độc lập hoạt động theo proof đã định. Source tích hợp cuối: [`02fea5886b108fba25ef2668de24354c2a26878e`](https://github.com/chung6a8m/serenity-api/commit/02fea5886b108fba25ef2668de24354c2a26878e).

## Các increment đã tích hợp

| Increment | PR | Kết quả card | Hồ sơ |
| --- | --- | --- | --- |
| SAPI-00A | [#1](https://github.com/chung6a8m/serenity-api/pull/1) | CLOSED — host, pin dependency, SQL bootstrap | [00A](../SAPI-00A/closeout.md) |
| SAPI-00B | [#2](https://github.com/chung6a8m/serenity-api/pull/2) | CLOSED — OpenIddict code/PKCE, bearer principal và quyền | [00B](../SAPI-00B/closeout.md) |
| SAPI-00C | [#3](https://github.com/chung6a8m/serenity-api/pull/3) | CLOSED — native List/Retrieve, JSON/OpenAPI specimen và hai probe | [00C](../SAPI-00C/closeout.md) |

## Main CI sau mỗi merge

| Increment | Merge SHA | Push workflow | SQL/TestServer suite | Artifact |
| --- | --- | --- | --- | --- |
| 00A | `ef4f8a6c8e388ca5a7ad33420d395b65003e90d0` | [47313169989](https://github.com/chung6a8m/serenity-api/actions/runs/47313169989) | 8/8 PASS, 0 fail, 0 skip | [Artifact 15828074731](https://github.com/chung6a8m/serenity-api/actions/runs/47313169989/artifacts/15828074731) |
| 00B | `3db846b5546c03316c120f391e89fa6500d8350e` | [47318562874](https://github.com/chung6a8m/serenity-api/actions/runs/47318562874) | 22/22 PASS, 0 fail, 0 skip | [Artifact 15832760442](https://github.com/chung6a8m/serenity-api/actions/runs/47318562874/artifacts/15832760442) |
| 00C | `02fea5886b108fba25ef2668de24354c2a26878e` | [47323277653](https://github.com/chung6a8m/serenity-api/actions/runs/47323277653) | 42/42 PASS, 0 fail, 0 skip | [Artifact 15834936772](https://github.com/chung6a8m/serenity-api/actions/runs/47323277653/artifacts/15834936772) |

Reviewer đã đọc raw CI job logs tương ứng (jobs 144973422740, 144991817852, 145007898318), kiểm tra commit/run provenance và artifact metadata. Cả ba run success, build 0 warning/error. Các số suite là kết quả từng mốc, **không cộng thành 72 ca độc lập**. Suite cuối 42/42 là regression trên main đã tích hợp, Ubuntu 24.04, .NET SDK 10.0.404, SQL Server 2022 Developer CU28 16.0.4325.4 với image digest pin theo [workflow](../../../.github/workflows/bootstrap.yml). Node 26.13.1; npm install theo lock và TypeScript build PASS, .NET probe locked restore/build PASS. Artifacts được lưu 14 ngày, link có thể hết hạn; digest và thông tin mốc có trong các closeout con.

## Đối chiếu acceptance

Giữ các ID và tiêu chí trong [ma trận nghiệm thu](../../verification/acceptance-matrix.md#2-baseline-và-các-proof-quyết-định-kiến-trúc). 11/11 ID trong phạm vi SAPI-00 đã ghi PASS theo evidence đã có; đây là số ID nghiệm thu, không phải số test tự động.

| Nhóm | ID | Phạm vi đã chứng minh |
| --- | --- | --- |
| Bootstrap | ACC-BASE-001–003 | Restore/build pin, Serenity core nguyên package, host và migration membership với SQL thật |
| Auth | ACC-BASE-004; ACC-PRINCIPAL-001–005 | Official OpenIddict EF Core store, PKCE/bearer, principal ID ổn định và permission module, không fallback cookie, CSRF cho cookie surface; fixture synthetic |
| Independent contract | ACC-CLIENT-001–002 | Hai public client với đăng ký riêng, code/PKCE, JSON List/Retrieve, 200/403 đúng quyền, callback sai state bị từ chối; HTTP snapshots và schema thí điểm |

LOCAL_VERIFIED vẫn là provenance cho browser/CLI và local scenarios. Main CI bổ sung CI_VERIFIED cho server SQL/TestServer và build, không nâng browser E2E thành CI_VERIFIED. [Client-flow stdout](../SAPI-00C/client-flow.txt) và [manifest](../SAPI-00C/client-flow.manifest.json) được kiểm tra SHA-256; source browser `189bce5fe5b60d02bdfa7abf54fff372388919d3` khác merge SHA chỉ ở workflow/evidence/gitattributes, không đổi runtime/probes. Reviewer không tự chạy lại browser, không xác nhận branch protection và không tái giải nén archive CI.

## Kết luận kiến trúc và các giới hạn

- Giữ Serenity/Serene, native async handlers, permission service và JSON conventions; dùng application-owned integration thay cho upstream patch.
- OpenIddict Authorization Code + PKCE, access token ngắn hạn, official EF Core stores và principal adapter hoạt động trong proof một host. Không suy ra refresh rotation, durable revocation, password migration/policies hoặc key lifecycle hoàn chỉnh.
- Warehouse read-only proof và hai probe không cần runtime Serenity frontend; chưa phải generated SDK/contract release, record-level isolation hoặc write/transaction acceptance.
- Không có yêu cầu production acceptance; không mở thêm phạm vi hoặc ngoại lệ. Các acceptance sau SAPI-00 giữ NOT_VERIFIED.

## Handoff

[Roadmap](../../roadmap/README.md) và [increment cards](../../roadmap/increments.md) đã đồng bộ trạng thái. Bước tiếp theo là **SAPI-01A — Membership và password policies**; trạng thái NOT_STARTED. Không triển khai increment đó trong closeout này.

Closeout chỉ sửa tài liệu Markdown, không thay đổi application source, dependencies, tests hay workflow. Theo [evidence policy](../../verification/evidence-policy.md#final-head-và-tích-hợp), evidence runtime vẫn gắn với commit thực tế đã chạy, không dùng docs SHA như SHA của run trước đó.

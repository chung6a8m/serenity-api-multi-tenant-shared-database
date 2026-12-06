# Closeout SAPI-05–07 — Managed clients và Administration API

Ngày 05/12/2026 ICT, PR #21–#28 đã merge tuần tự vào `main`, kết thúc tại [`5ad38d3`](https://github.com/chung6a8m/serenity-api/commit/5ad38d3239f0c0c0a2824b79e56c874d84c8fc95). Chuỗi triển khai bắt đầu tại `68eaf919149a90fbe4e7632d26b390577f194852`. Cây Git của commit tích hợp khớp chính xác với cây ở `fb54b1182ac65caae18a7684630f6aa025e5a29e`. SHA đã chạy từng proof vẫn được ghi trong hồ sơ tương ứng. [Kế hoạch](../../superpowers/plans/2026-12-05-managed-clients-and-administration.md) · [Ma trận nghiệm thu](../../verification/managed-clients-and-administration-acceptance.md)

| Increment | PR đã merge | Trạng thái và bằng chứng |
| --- | --- | --- |
| 05A, 05B | [#21](https://github.com/chung6a8m/serenity-api/pull/21), [#22](https://github.com/chung6a8m/serenity-api/pull/22) | `LOCAL_VERIFIED` · [10 ID về managed clients và SDK](../SAPI-05/closeout.md) |
| 06A | [#23](https://github.com/chung6a8m/serenity-api/pull/23) | `LOCAL_VERIFIED` · [6 ID về capabilities](../SAPI-06/closeout.md) |
| 07A–07E | [#24](https://github.com/chung6a8m/serenity-api/pull/24), [#25](https://github.com/chung6a8m/serenity-api/pull/25), [#26](https://github.com/chung6a8m/serenity-api/pull/26), [#27](https://github.com/chung6a8m/serenity-api/pull/27), [#28](https://github.com/chung6a8m/serenity-api/pull/28) | `LOCAL_VERIFIED` · [30 ID về quản trị, packed SDK và vận hành](../SAPI-07/closeout.md) |

Tại closeout gốc, GitHub CI giữ `NOT_VERIFIED` do lỗi hạ tầng ở SQL gate. Kết quả từ SQL Server trên laptop là bằng chứng nghiệm thu theo quyết định của chủ dự án.

**Bổ sung sau PR #32:** regression tích hợp SAPI-05–07F đạt `CI_VERIFIED` trên PR final HEAD với 281 PASS, 0 FAIL, 1 explicit skip. Main merge có cùng Git tree; [Main CI #47545388352](https://github.com/chung6a8m/serenity-api/actions/runs/47545388352) tại `74ac9e6747d8e6ecdd21e4c25d2800b5417eacf0` cũng đạt 281 PASS, 0 FAIL, 1 explicit skip, với raw bootstrap/host artifacts đã đối chiếu độc lập. CI regression tích hợp đạt `CI_VERIFIED` (không xác nhận protected CI). Xem [provenance, raw artifacts và giới hạn](ci-recovery.md). Kết quả và SHA của từng proof local ở trên giữ nguyên.

Managed Web/Native và API dùng một host, identity/quyền Serene và official OpenIddict stores. Contract 1.7.0 có 30 operation. App diff có 0 patch Serenity core. Hai package được cài local trong proof.

## Bàn giao

- SAPI-07F bổ sung bằng chứng riêng cho các nhánh còn thiếu và migration audit delta. Xem SHA, phạm vi oracle mới và trạng thái từng nhánh trong hồ sơ mới. [SAPI-07F](../SAPI-07F/closeout.md)
- Triển khai host trước SDK, chạy migrate rồi plan/apply registration. Khi nâng từ singular, giữ client ID/callback và thông báo đăng nhập lại khi family chưa bind. [Registry runbook](../../operations/managed-clients.md) · [Client rollout](../../contracts/client-integration.md)
- Kiểm readiness bằng runtime principal và cấp phát root offline khi bật administration. Khi restore, đối chiếu security events sau backup, dùng gate offline để thu hồi phiên và tăng generation cho cả tombstones có trong backup. [Hợp đồng admin](../../contracts/administration-api.md) · [Runbook phục hồi](../../operations/sapi-04a-recovery.md)
- Native 503 SQL/Kestrel đã có bằng chứng 05B. Mất ACK refresh Native qua Kestrel, SQL Server và DPAPI đã đạt `LOCAL_VERIFIED` trong hai lượt bổ sung sau SAPI-07. Source mutants username/CSRF và diễn tập trên topology đích vẫn ở backlog. [05B](../SAPI-05B/closeout.md) · [Proof Native mất ACK](../native-refresh-lost-ack/closeout.md) · [Backlog](../../operations/sapi-04b-handoff.md#backlog-kỹ-thuật)

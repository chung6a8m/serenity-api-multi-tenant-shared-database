# Milestone SAPI-04 — Recovery, nâng cấp và bàn giao

**CLOSED — 05/12/2026 (Asia/Bangkok).** Phạm vi nghiệm thu: một host ASP.NET Core/.NET 10, SQL Server và dữ liệu **synthetic**, kiểm chứng local trên Windows và hồi quy Main CI trên Linux. **Không phải production acceptance, không phải protected CI.** Milestone này đóng sau khi SAPI-04A và SAPI-04B đã merge và được kiểm chứng trên Main; baseline tổng hợp tại [SAPI-00–04](../SAPI-00-04/closeout.md).

## Increment, merge và bằng chứng Main

| Increment | Pull request, source Main | Main push workflow | Kết quả Main |
| --- | --- | --- | --- |
| [SAPI-04A](../SAPI-04A/closeout.md) — một host, restart, key rollover, restore, readiness và telemetry | [PR #13](https://github.com/chung6a8m/serenity-api/pull/13), [`56dd089313f0ae54e5f3b3bfa26fd6ab4b0820b3`](https://github.com/chung6a8m/serenity-api/commit/56dd089313f0ae54e5f3b3bfa26fd6ab4b0820b3) | [Run #47458688140](https://github.com/chung6a8m/serenity-api/actions/runs/47458688140), job `145478517773`, success | SQL/TestServer **196 PASS**, 0 fail; 1 ca restore `Explicit` tách khỏi suite mặc định |
| [SAPI-04B](../SAPI-04B/closeout.md) — rehearsal upstream, SQL Down, oracle, source/package inventory và handoff | [PR #14](https://github.com/chung6a8m/serenity-api/pull/14), [`72c6fe602227439c97ca7d156823b28f1a5d0d17`](https://github.com/chung6a8m/serenity-api/commit/72c6fe602227439c97ca7d156823b28f1a5d0d17) | [Run #47477817573](https://github.com/chung6a8m/serenity-api/actions/runs/47477817573), job `145541350176`, success | SQL/TestServer **197 PASS**, 0 fail; 1 ca restore `Explicit` tách khỏi suite mặc định |

Đã đối chiếu **raw job log**, trạng thái từng job/step và checkout SHA của Main run #47477817573: `dotnet build` đạt **0 warning, 0 error**; .NET SDK **19/19**, TypeScript SDK **20/20**, web test **3/3**, contract tooling **6/6**, SQL/TestServer **197/197 trong các ca đã chạy**, `skipped: 1` (explicit). Đây là năm suite độc lập; không cộng số lượng của các run phiên bản trước thành các test mới. OpenAPI xuất từ host khớp byte với snapshot **1.2.0**, SHA-256 `375d92e7da0bde65774326110dc4f8ac32535d449e2f74a94b879251cc2f8b9d`.

Main CI chạy trên Ubuntu 24.04, .NET SDK 10.0.404, Node 26.13.1 và SQL Server 2022 Developer CU28 theo [workflow đã pin](../../../.github/workflows/bootstrap.yml). Ca restore explicit được chạy **1/1 PASS trên SQL thật ở local** theo [SAPI-04A](../SAPI-04A/closeout.md) và [SAPI-04B](../SAPI-04B/closeout.md); **không nhận là CI PASS**. Các process/rehearsal/Chrome/DPAPI/mutation proofs tiếp tục mang nhãn `LOCAL_VERIFIED`.

## Kết luận acceptance

| ID | Kết quả có chứng cứ | Nơi kiểm chứng |
| --- | --- | --- |
| `ACC-OPS-001`–`005` (5 ID) | **PASS · LOCAL_VERIFIED**: restart/revoke, key rollover, restore chống hồi sinh phiên, readiness/fail-closed và log an toàn | [04A: local results](../SAPI-04A/closeout.md#kết-quả-local), [runbook](../../operations/sapi-04a-recovery.md) |
| `ACC-UPGRADE-001`–`003` (3 ID) | **PASS · LOCAL_VERIFIED**: diff/version/lock, nâng cấp và rollback với SQL/keys thật trong synthetic rehearsal, review/handoff có asset và digest | [04B](../SAPI-04B/closeout.md), [release evidence v1](https://github.com/chung6a8m/serenity-api/releases/tag/sapi-04b-evidence-v1) |
| `ACC-MUTATION-005` (dùng chung 02A/03A) | **PASS · LOCAL_VERIFIED cho mutant record scope**: bản mutant làm SQL test đỏ, bản gốc lại xanh. Regression CSRF âm nằm trong suite; **chưa có mutant riêng cho nhánh CSRF** | [04B: mutation](../SAPI-04B/closeout.md#acc-mutation-005--oracle-phạm-vi-bản-ghi) |

Tất cả **8 ID chức năng của SAPI-04** có kết quả PASS theo ma trận. Mutation là phép thử sức mạnh oracle dùng chung, không tính thành ID chức năng thứ chín. Đóng milestone theo đúng [evidence policy](../../verification/evidence-policy.md) và phạm vi [increment cards](../../roadmap/increments.md); không thay đổi expected result, số skip hoặc provenance để đạt trạng thái CLOSED.

## Artifacts, review và khả năng tái lập

- Main CI #47477817573 lưu [`sapi-bootstrap`](https://github.com/chung6a8m/serenity-api/actions/runs/47477817573/artifacts/15914916795), SHA-256 do GitHub báo `bc2f8993555c977faf164410a6a48e4b2dde7ac7a734c76c0deee621955cc290` (hết hạn 19/12/2026 04:20:30 UTC), và [`sapi-host`](https://github.com/chung6a8m/serenity-api/actions/runs/47477817573/artifacts/15914566774), SHA-256 `70362e9a13f85be4179a62d9bd1074a25bd576d36540f41a4e4e25beb118e3bb` (hết hạn 19/12/2026 04:20:32 UTC). Đây là **digest metadata của GitHub**, không phải tuyên bố đã tải và hash lại archive.
- [Release `sapi-04b-evidence-v1`](https://github.com/chung6a8m/serenity-api/releases/tag/sapi-04b-evidence-v1) chứa **9 assets**: hai bản publish, EF SQL Down, hai receipts, hai snapshots, negative probes và mutation receipt. Metadata size/digest khớp [manifest phiên bản](../SAPI-04B/artifact-manifest.json); replay một lượt độc lập trên Windows đã được ghi trong [04B closeout](../SAPI-04B/closeout.md). Reviewer vòng hai đọc source/metadata và xác nhận hai findings P1/P2 đã sửa; không đồng nghĩa reviewer trong phiên closeout này trực tiếp tải và chạy lại hai ZIP.
- Review threads P1/P2 của PR #14 và ba threads P2 của PR #13 được resolved sau khi đối chiếu các sửa đổi và receipts. Main `main` hiện không có branch protection; `CI_VERIFIED` không phải `PROTECTED CI VERIFIED`.

## Version, giới hạn và handoff

Baseline bàn giao **Serenity 10.12.0 + OpenIddict 7.10.1 + .NET 10** và dùng official OpenIddict EF Core stores. Candidate **OpenIddict 8.0.0-preview.8.3250** chỉ có trên [nhánh rehearsal](https://github.com/chung6a8m/serenity-api/tree/codex/sapi-04b-rehearsal), không đổi pin baseline. Kiểm kê giữ mục tiêu **0 patch Serenity core**. Dữ liệu, vòng đời refresh/revoke, các khóa và Warehouse được kiểm tra xuyên qua nâng cấp và rollback trên SQL synthetic.

Đã đóng **development baseline**, **chưa đóng production readiness**: ingress/forwarded headers, ACL/retention của key và log store, RTO/RPO, topology nhiều host, load/soak; native CLI SQL/Kestrel `503` và mất ACK refresh chưa có E2E tương ứng; mutant username của `ACC-MUTATION-004` chưa có proof. Không hồi tố chuyển các khoảng trống này thành PASS. [Runbook 04A](../../operations/sapi-04a-recovery.md) · [Handoff/runbook 04B và backlog](../../operations/sapi-04b-handoff.md#backlog-kỹ-thuật).

**Đây là closeout chỉ tài liệu.** Kết quả chạy được gắn với full SHA code trên Main, không gắn với commit tài liệu về sau. Mọi thay đổi source/config có ảnh hưởng phải được kiểm chứng ở HEAD mới.

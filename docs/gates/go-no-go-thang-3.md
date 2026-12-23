# Go/no-go tháng 3

- **Ngày:** 23-12-2026 | **Người quyết định:** Nguyễn Tấn Mạnh | **Kết quả:** Go

## Số liệu

| Tiêu chí | Ngưỡng mục tiêu | Số đo thực tế | Kết quả |
| :--- | :--- | :--- | :--- |
| **Tiến độ việc P0 tháng 3 (Tuần 9–12)** | >= 90% có bằng chứng | Hoàn thành 100% lõi học tập SM-2, Hàng đợi, Múi giờ, Thống kê/Streak, Placement và Quản trị P0: `Sm2Scheduler` + `Sm2EngineService` (`FR-003 AC-01..AC-05`), `DailyQueuePolicy` + `DailyQueueService` (`FR-004 AC-01..AC-03`), `StatsService` + `StreakService`/`StreakFreeze` (`FR-006 AC-01..AC-03`), `PlacementService` 25 câu gợi ý (`FR-002`), cổng kiểm tra đủ media/phiên âm trước `Published` (`FR-005 AC-01`, `FR-010`) và cổng quản trị Blazor `Renmei.AdminWeb` kèm Admin Users Lock/Unlock thu hồi Refresh Token & chặn tự khóa/tự xóa/tự hạ quyền (`FR-011 AC-01, AC-03`) | Go |
| **Chất lượng Build & CI** | `0 Warning, 0 Error` ở `Release`, Pass 100% | `dotnet test Renmei.Backend.slnx -c Release` (`TreatWarningsAsErrors=true`) đạt **`426/426 Passed`** (`0 Failed, 0 Skipped`) trên 6 dự án kiểm thử (tăng từ `158` bài cuối tháng 2 lên `426` bài) + Postman Auth `14/14` + Postman ReviewFlow `21/21` | Go |
| **Tổng kết kiểm thử SM-2 (`ADR-005`, `ADR-007`)** | `>= 10` ca biên đơn vị + tích hợp API & Postman E2E | Đạt **`86` phương thức / `126` lượt chạy xUnit** riêng cho hệ sinh thái SM-2 & Learning (`16` nhóm ca biên `Sm2SchedulerTests` = `31` lượt chạy, `LearningDomainTests` = `40` lượt, `Sm2EngineServiceTests` = `8` kịch bản idempotent/concurrency/batch, đa múi giờ & DST, HTTP Integration) + **`21/21` kịch bản Postman E2E** (`TC-REV-01`..`TC-REV-21`) | Go |
| **Đồng bộ Thiết kế – CSDL – RTM** | `0` chênh lệch giữa SDD, `schema.sql`, OpenAPI, RTM và EF Core | Đã chốt `CR-007`, hiện thực `7` EF Core Migrations (`20` bảng CSDL), đồng bộ `sdd.md` (`v1.3`), `schema.sql`, `admin.yaml`, `rtm.md` (`v1.2`), `TC-UNIT-SM2.md` (`v1.3`) và báo cáo `23-12-2026-sm2-test-summary-report.md` | Go |
| **Trả nợ kỹ thuật tuần đệm** | `0` `TODO`/`FIXME`/`HACK`, `0` test bị `Skip` | Quét toàn bộ `src/` và `tests/` xác nhận `0` mã tạm, `0` test bị bỏ qua; dọn chuẩn định dạng `Sm2EngineService` và bảo vệ RBAC hai lớp trên cả `Renmei.WebApi` lẫn `Renmei.AdminWeb` | Go |
| **Sức lực & Nhịp độ** | Ổn định, tuần đệm hấp thụ hết độ trễ | Duy trì đều nhịp nhánh theo ngày và Conventional Commits, không tồn đọng lỗi mở trong `bug-log.md`, sẵn sàng bước sang Tháng 4 | Go |

## Tổng kết kiểm thử thuật toán SM-2 & luồng học tập tháng 3

Báo cáo chi tiết đã được lưu trữ tại [`docs/03-testing/reports/23-12-2026-sm2-test-summary-report.md`](../03-testing/reports/23-12-2026-sm2-test-summary-report.md) và đối chiếu trực tiếp với đặc tả [`docs/03-testing/test-cases/TC-UNIT-SM2.md`](../03-testing/test-cases/TC-UNIT-SM2.md):

| Phân lớp kiểm thử | Phạm vi xác minh cốt lõi | Số lượng đã chạy | Kết quả |
| :--- | :--- | :---: | :---: |
| **Toán học & Biên SM-2 (`Renmei.Domain.Tests`)** | 4 nút đánh giá (`Quên=1`, `Khó=3`, `Nhớ=4`, `Dễ=5`), sàn `EF = 1.30`, làm tròn `.5` `AwayFromZero`, biên kép `Mastered` (`Reps >= 3` & `Interval >= 21`), bù ngày ôn trễ `(Interval cũ + N) × EF`, `IsLeech >= 8`, trần `36.500` ngày, quy đổi `StudyDateResolver` đa múi giờ & DST 23h/25h, thứ tự ưu tiên hàng đợi `Overdue -> Review -> New` | `48` phương thức (`88` lượt chạy) | `88/88 Pass` |
| **Động cơ & Điều phối (`Renmei.Application.Tests`)** | Ghi đúng 1 dòng bất biến `ReviewLogs` (`AC-03`), idempotent `ClientEventId`, xử lý tranh chấp đồng thời `IX_ReviewLogs_ClientEventId`, đồng bộ lô offline `SubmitBatchAsync`, kẹp `ReviewedAt` tương lai, điều tiết giảm `50%` / dừng `0` thẻ mới khi tồn đọng nặng & khôi phục tự động | `18` phương thức (`18` lượt chạy) | `18/18 Pass` |
| **Lưu trữ & Bất biến (`Renmei.Infrastructure.Tests`)** | Ràng buộc bảng `UserKanjiProgress` / `ReviewLogs`, `UtcDateTimeMaterializationInterceptor` luôn đọc ra `DateTimeKind.Utc` và chặn cứng `UPDATE`/`DELETE` trên `ReviewLogs` | `3` phương thức (`3` lượt chạy) | `3/3 Pass` |
| **API HTTP & Postman E2E (`Renmei.Architecture.Tests`)** | Vòng đời HTTP nhiều ngày `POST /api/v1/reviews` & `/batch`, bắn đồng thời 6 request trùng `clientEventId`, kiểm thử đa múi giờ `Asia/Ho_Chi_Minh` vs `America/Los_Angeles` qua HTTP, chuỗi `StreakFreeze` 3/tháng và thực thi tự động toàn bộ `21` request Postman (`TC-REV-01`..`TC-REV-21`) | `17` phương thức (`17` lượt chạy + `21` bước Postman) | `17/17 Pass` (`21/21 Postman`) |

## Nợ kỹ thuật & đồng bộ tài liệu đã xử lý trong tuần đệm tháng 3

| Hạng mục | Hiện trạng trước khi rà soát | Hành động xử lý trong tuần đệm | Bằng chứng |
| :--- | :--- | :--- | :--- |
| **Độ trễ cập nhật Ma trận Truy vết (`rtm.md`)** | `FR-001`..`FR-006`, `NFR-003.2`, `NFR-005.1` vẫn để trạng thái `In Implementation` / `Chưa viết` từ mốc đóng băng cuối tháng 11 dù code và test tháng 3 đã hoàn tất | Cập nhật `docs/rtm.md` lên `v1.2`, ánh xạ đầy đủ trạng thái `Implemented` và đường dẫn tới các tệp test thực tế cho toàn bộ AC đã hoàn thành | `docs/rtm.md` |
| **Phân nhóm bảng đã cài đặt trong `sdd.md` & `schema.sql`** | Bảng `DailyQueues` và 4 bảng `Placement*` vẫn nằm ở mục "dự kiến cài đặt" dù đã có Migrations `AddDailyQueues` và `AddPlacementTest` | Chuyển `DailyQueues` và 4 bảng `Placement*` về nhóm `20` bảng EF Core đã hiện thực (`7` migrations), chỉ giữ `Chat*`, `Feedbacks`, `DailyMetrics` cho tháng 4 | `docs/02-design/sdd.md`, `src/Renmei.Infrastructure/Persistence/Scripts/schema.sql` |
| **Tổng hợp bằng chứng kiểm thử SM-2** | `TC-UNIT-SM2.md` dừng ở mốc giữa tháng (`11-12-2026`), chưa có báo cáo tổng hợp nối kết với đa múi giờ, hàng đợi ưu tiên, streak và Postman 21 bước | Nâng `TC-UNIT-SM2.md` lên `v1.3`, lập báo cáo tổng kết `23-12-2026-sm2-test-summary-report.md` và liên kết vào `test-plan.md` | `docs/03-testing/test-cases/TC-UNIT-SM2.md`, `docs/03-testing/reports/23-12-2026-sm2-test-summary-report.md` |
| **Rà soát mã nguồn & định dạng** | Quét `TODO`/`FIXME`/`HACK`/`Skip` trên toàn bộ `6` dự án `src/` và `6` dự án `tests/`; phát hiện lệch thụt lề nhỏ trong vòng lặp retry tại `Sm2EngineService` | Chuẩn hóa định dạng `Sm2EngineService.cs`, xác nhận `0` nợ mã tạm, `0` test bị `Skip` và `0` cảnh báo biên dịch ở cấu hình `Release` | `src/Renmei.Application/Features/Learning/Sm2EngineService.cs` |

## Kiểm soát phạm vi
- **Xác nhận giữ nguyên ranh giới đóng băng R1:** Toàn bộ các yêu cầu Đấu trường Kanji (`FR-016`, `FR-017`, `FR-020`–`FR-032`) và Kết nối xã hội (`FR-018`, `FR-033`–`FR-039`) tiếp tục giữ ở phạm vi R2–R4, không làm phình khối lượng công việc tháng cuối của R1.
- **Trọng tâm Tháng 4 (Tuần 13–16):**
  1. Hoàn thiện các phân hệ Quản trị còn lại của R1 trên Backend & cổng Blazor `Renmei.AdminWeb`: giao diện biên tập & xuất bản Kanji (`FR-010`), tiếp nhận & xử lý phản hồi báo lỗi `Feedback` (`FR-012`), ngân hàng câu hỏi đầu vào (`FR-014`), tra cứu `AuditLogs` (`FR-013`) và bảng chỉ số `Analytics` / Kanji khó nhớ (`FR-015`).
  2. Triển khai luồng hội thoại tình huống ngắn `FR-007` (có nút bỏ qua theo `NFR-005.2`) và ghép nối giao diện học tập ngoại tuyến trên ứng dụng di động `.NET MAUI` (`NFR-003.1`, `NFR-012`).
  3. Bổ sung Rate Limiting (`429 Too Many Requests`) và chạy kiểm thử hiệu năng `NFR-001` (`p95 < 300ms`) trước cổng nghiệm thu `R1-G3` / `R1-G4`.

## Việc tiếp tục giữ theo lộ trình

| Việc | Lý do | Mốc thực hiện |
| :--- | :--- | :--- |
| Rate Limiting (`429 Too Many Requests`) & kiểm thử tải `k6` (`NFR-001`) | Thực hiện khi toàn bộ các endpoint R1 hoàn chỉnh để đo chính xác độ trễ `p95 < 300ms` | Tháng 4 (trước cổng `R1-G4`) |
| Các bảng `Feedbacks`, `DailyMetrics` và `ChatScenarios`/`ChatSessions`/`ChatMessages` | Thuộc cụm tính năng hoàn thiện sản phẩm & quản trị vận hành sau khi lõi học tập SM-2 đã khóa cứng | Tuần 13–15 (Tháng 4) |
| Bộ Media chính thức cho 80 chữ Kanji N5 & màn hình ghi công `NFR-012` | Cổng kiểm tra `KanjiPublishPolicy` đã sẵn sàng chặn chữ thiếu media; tập trung hoàn tất tài nguyên chuẩn trước phát hành | Tuần 17–18 |
| Xác minh giấy phép `TANOS_JLPT` | `KANJIDIC2` đang đáp ứng đầy đủ dữ liệu cấp độ N5; tiếp tục giữ `licenseCheckedAt = ""` để Importer chặn an toàn | Sau R1 nếu mở rộng nguồn |

## Rủi ro tháng 4 và cách giảm

1. **Rủi ro xung đột ghi đè đồng thời (`ETag` / `If-Match` `412`/`428`) khi nối giao diện biên tập Kanji trên Blazor `Renmei.AdminWeb`:**
   - *Cách giảm:* Bọc xử lý header `ETag` và `If-Match` tập trung trong lớp typed HTTP client của `Renmei.AdminWeb` (tương tự mô hình `AdminUsersClient` + `AdminUserManagementState`), hiển thị cảnh báo nạp lại bản mới rõ ràng khi nhận mã `412 Precondition Failed`.
2. **Rủi ro lệch trạng thái khi đồng bộ hàng đợi SQLite ngoại tuyến từ `.NET MAUI` lên `POST /api/v1/reviews/batch`:**
   - *Cách giảm:* Sinh `ClientEventId` (`Guid.NewGuid()`) ngay thời điểm người học bấm nút trên thiết bị và lưu bền vào SQLite trước khi gửi mạng; tận dụng cơ chế idempotent & kẹp giờ Server đã kiểm chứng trong `Sm2EngineService` để an toàn tuyệt đối khi gửi lại nhiều lần.
3. **Rủi ro truy vấn thống kê Kanji khó nhớ & Retention (`FR-015`) làm tăng tải bảng `ReviewLogs`:**
   - *Cách giảm:* Tuân thủ thiết kế bảng tổng hợp `DailyMetrics` và các chỉ mục sẵn có `IX_ReviewLogs_UserId_ReviewedAt`, `IX_UserKanjiProgress_UserId_State` đã tạo từ `CR-007`, kiểm chứng bằng truy vấn phân trang giới hạn kích thước.

## Bài học tháng 3
- Việc tách bạch hoàn toàn công thức toán học thuần (`Sm2Scheduler`, `StudyDateResolver`, `DailyQueuePolicy`, `LearningStatsCalculator`) khỏi EF Core và HTTP giúp viết hàng trăm lượt kiểm thử biên chạy dưới `300 ms`, phát hiện triệt để các ca hiểm hóc như làm tròn `.5`, biên kép `Mastered` (`15 < 21` ngày ở lượt 3) và lệch ngày qua nửa đêm giữa các múi giờ.
- Biến bộ Postman Collection 21 bước (`Renmei.ReviewFlow.postman_collection.json`) thành bài kiểm thử tự động chạy trực tiếp trong xUnit (`ReviewFlowPostmanIntegrationTests`) giúp đảm bảo tài liệu kiểm thử API không bao giờ bị lỗi thời so với code Backend trên mỗi lần chạy CI.

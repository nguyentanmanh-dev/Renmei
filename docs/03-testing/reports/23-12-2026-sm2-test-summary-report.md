# Báo cáo Tổng kết Kiểm thử Thuật toán SM-2 & Hệ sinh thái Ôn tập Tháng 3 (`FR-003`, `FR-004`, `FR-006`, `ADR-005`, `ADR-007`)

| Ngày tổng kết | Môi trường kiểm chứng | Phạm vi yêu cầu | Kết quả thực thi | Người duyệt |
|---|---|---|---|---|
| 23-12-2026 | `.NET 10 SDK` (`Release`, `TreatWarningsAsErrors=true`) + InMemory / SQL Server Schema (`CR-007`) | `FR-002`..`FR-006`, `NFR-002`, `NFR-003`, `NFR-005`, `ADR-005`, `ADR-007` | **126 / 126 lượt test xUnit SM-2 & Learning + 21 / 21 Postman E2E (Tổng solution: 426 / 426 Passed, 0 Warnings)** | Nguyễn Tấn Mạnh |

---

## 1. Mục tiêu & Phạm vi tổng kết cuối Tháng 3

Báo cáo này tổng kết toàn bộ bằng chứng kiểm thử tự động đã xây dựng trong Tháng 3 (Tuần 9–12) cho lõi lặp lại ngắt quãng **SM-2** và các phân hệ gắn kết trực tiếp (Hàng đợi học hằng ngày, Xử lý múi giờ UTC/`User.TimeZone`, Chuỗi ngày học `Streak`/`StreakFreeze` và Thống kê tỷ lệ nhớ):

- **Đặc tả kịch bản đối chiếu:** [`docs/03-testing/test-cases/TC-UNIT-SM2.md`](../test-cases/TC-UNIT-SM2.md) (`v1.3`)
- **Bộ Postman E2E toàn luồng ôn tập:** [`tests/Postman/Renmei.ReviewFlow.postman_collection.json`](../../../tests/Postman/Renmei.ReviewFlow.postman_collection.json) (`5` nhóm / `21` request `TC-REV-01`..`TC-REV-21`)

---

## 2. Thống kê số lượng bài kiểm thử theo tầng kiến trúc

| Tầng kiến trúc | Bộ kiểm thử (`Test Class`) | Số phương thức (`[Fact]`/`[Theory]`) | Số lượt chạy thực tế (`Runs`) | Trạng thái | Trọng tâm kiểm chứng |
|---|---|---:|---:| :---: |---|
| **Domain — Toán học SM-2** | `Sm2SchedulerTests` | `16` | `31` | Pass | 4 nút UI (`Quên=1`, `Khó=3`, `Nhớ=4`, `Dễ=5`), sàn `EF=1.30`, làm tròn `.5` `AwayFromZero`, biên kép `Mastered` (`Reps >= 3` & `Interval >= 21`), bù ngày ôn trễ `(Interval + N) * EF`, `IsLeech >= 8`, trần `36.500` ngày, `PreviewButtons` không đột biến |
| **Domain — Thực thể & Bất biến** | `LearningDomainTests` | `19` | `40` | Pass | Bất biến `UserKanjiProgress`, `ReviewLog` (`ClientEventId != Guid.Empty`, `MatchesContext`), `ReviewQuality`, chuẩn hóa `DateTimeKind.Utc` và tính đơn điệu của `LastReviewedAt` |
| **Domain — Múi giờ & Lịch học** | `TimeZoneDueDateDomainTests` | `4` | `8` | Pass | Quy đổi `StudyDateResolver` trên `Asia/Ho_Chi_Minh`, `Asia/Saigon`, `Asia/Tokyo`, `UTC`, `America/Los_Angeles`, ngày chuyển giờ mùa hè DST `23h` / `25h` và căn chỉnh thẻ mới chưa ôn |
| **Domain — Ưu tiên Hàng đợi** | `DailyQueuePriorityPolicyTests` | `2` | `2` | Pass | Phân loại & sắp xếp tất định `Overdue (Quên hôm nay + quá hạn cũ) -> DueTodayReview -> New` kèm tie-breaker theo mức độ trễ, `LapseCount`, `IntervalDays` và cấp JLPT |
| **Domain — Thống kê & Streak** | `LearningStatsCalculatorTests`, `UserStreakDomainTests` | `7` | `7` | Pass | Tỷ lệ nhớ 7 ngày & toàn thời gian, tiến độ `N5..N1`, cộng `+1` `CurrentStreak`, cấp `3` `StreakFreeze`/tháng, tiêu thụ tự động khi nghỉ và reset chuỗi khi cạn |
| **Application — Động cơ SM-2** | `Sm2EngineServiceTests` | `8` | `8` | Pass | Ghi đúng `1` dòng `ReviewLogs` (`AC-03`), idempotent `ClientEventId`, phục hồi khi đua song song `IX_ReviewLogs_ClientEventId` (`Error 2601`), đồng bộ lô offline `SubmitBatchAsync`, kẹp `ReviewedAt` tương lai chống gian lận ngày trễ `N`, chặn xung đột `ClientEventConflict` |
| **Application — Hàng đợi & Thống kê** | `DailyQueueServiceTests`, `StatsAndStreakServiceTests`, `FluentValidatorsTests` (nhóm Review) | `10` | `10` | Pass | Mở khóa chữ mới theo level người dùng, giảm `50%` hoặc tạm dừng `0` thẻ mới khi tồn đọng nặng & phục hồi khi dọn xong backlog, đồng bộ bảng `DailyQueues` và kiểm tra biên `FluentValidation` |
| **Infrastructure — Lưu trữ** | `LearningPersistenceTests` | `3` | `3` | Pass | Cấu hình EF Core `UserKanjiProgress` & `ReviewLogs`, chỉ mục duy nhất `ClientEventId`, chuẩn hóa `UtcDateTimeMaterializationInterceptor` và khóa bất biến append-only chặn `UPDATE`/`DELETE` trên `ReviewLogs` |
| **WebApi — Tích hợp HTTP & Bảo mật** | `ReviewIntegrationTests`, `TimeZoneDueDateIntegrationTests`, `StartLearningIntegrationTests`, `StatsAndStreakIntegrationTests`, `EndpointSecurityTests` (nhóm Learning) | `15` | `15` | Pass | Vòng đời HTTP nhiều ngày `POST /api/v1/reviews` & `/batch`, bắn đồng thời 6 request trùng `clientEventId`, kiểm tra đa múi giờ trực tiếp qua HTTP, chặn thiếu `"rating"`, `403 kanji-level-locked`, `[Authorize]` chặt và ẩn PII trên Serilog |
| **WebApi — Postman E2E** | `ReviewFlowPostmanIntegrationTests` (`Renmei.ReviewFlow.postman_collection.json`) | `2` | `2` *(21 bước HTTP)* | Pass | Kiểm tra schema Postman v2.1 không chứa secret và thực thi tuần tự toàn bộ `21` request `TC-REV-01`..`TC-REV-21` trên `TestWebApiHost` sống |
| **Tổng cộng phân hệ SM-2 & Learning** | **17 tệp kiểm thử** | **`86`** | **`126` (+ `21` bước Postman)** | **100% Pass** | **Toàn bộ giải pháp `Renmei.Backend.slnx`: `426 / 426 Passed` (`0 Warning`, `0 Error`)** |

---

## 3. Ma trận đối chiếu Tiêu chí Nghiệm thu (`FR-003`, `FR-004`, `FR-006`, `NFR-003`)

| Yêu cầu / AC | Quy tắc nghiệp vụ & Công thức đã khóa cứng | Kết quả xác minh | Bằng chứng kiểm thử tiêu biểu |
|---|---| :---: |---|
| **`FR-003 AC-01` & `ADR-007`** | Đánh giá nhớ (`Rating >= 3`): `Khó (3)` giảm `EF -0.14`, `Nhớ (4)` giữ `EF`, `Dễ (5)` tăng `EF +0.10` (sàn `1.30`); bước nhớ 1 = `1` ngày, bước 2 = `6` ngày, từ bước 3 nhân `round(Interval * EF, AwayFromZero)` | Đạt | `CA-02`..`CA-08` (`Sm2SchedulerTests`), `WEB-SM2-01` (`ReviewIntegrationTests`) |
| **`FR-003 AC-02`** | Đánh giá quên (`Rating < 3`, nút `Quên = 1`): giảm `EF -0.54` (không dưới `1.30`), reset `Repetitions = 0`, `IntervalDays = 1`, `State = Learning`, `DueDate = studyDate` và đưa ngay lên nhóm đầu hàng đợi cùng ngày (`Kind = Overdue`) | Đạt | `CA-01`, `CA-06`, `CA-10` (`Sm2SchedulerTests`), `DailyQueueServiceTests`, `TC-REV-12`..`13` |
| **`FR-003 AC-03`** | Mỗi lượt chấm hợp lệ ghi đúng `1` dòng bất biến vào `ReviewLogs` (`Rating`, `PrevInterval`/`NewInterval`, `PrevEase`/`NewEase`, `TimeTakenMs`, `ClientEventId`, `ReviewedAt` UTC); chặn sửa/xóa ở `ApplicationDbContext` | Đạt | `APP-SM2-01`, `APP-SM2-02` (`Sm2EngineServiceTests`), `LearningPersistenceTests` |
| **`FR-003 AC-04`** | Chỉ thăng hạng `Mastered` khi thỏa đồng thời hai điều kiện `Repetitions >= 3` **và** `IntervalDays >= 21` (ví dụ bấm `Nhớ` chuẩn ở lượt 3 đạt `15` ngày vẫn giữ `Review`, sang lượt 4 đạt `38` ngày mới lên `Mastered`); quên hạ ngay về `Learning` | Đạt | `CA-09`, `CA-10` (`Sm2SchedulerTests`), `APP-SM2-03` (`Sm2EngineServiceTests`) |
| **`FR-003 AC-05`** | Ôn trễ `N > 0` ngày (từ lần nhớ thứ 3 trở đi) mà vẫn nhớ (`Rating >= 3`) được cộng bù thời gian thực tế: `Interval mới = round((Interval cũ + N) * EaseFactor)`; ôn sớm trước hạn kẹp `OverdueDays = 0` và kẹp `ReviewedAt` tương lai về giờ Server | Đạt | `CA-11` (`Sm2SchedulerTests`), `TimeZoneDueDateDomainTests`, `APP-SM2-04` (`Sm2EngineServiceTests`) |
| **`FR-004 AC-01..AC-03`** | Hàng đợi hằng ngày xếp đúng thứ tự `Chữ quên/quá hạn (Overdue) -> Ôn đúng hạn hôm nay (Review) -> Chữ mới theo mục tiêu ngày (New)`, tự giảm `50%` hoặc dừng `0` thẻ mới khi tồn đọng quá hạn cao và cập nhật tức thì `remainingNew`/`remainingReview` | Đạt | `DailyQueuePriorityPolicyTests`, `DailyQueueServiceTests`, `StartLearningIntegrationTests`, `TC-REV-09`..`17` |
| **`FR-006 AC-01..AC-03`** | Tự động cộng `+1` `CurrentStreak` (kèm cờ `streakIncreasedNow = true` đúng 1 lần/ngày theo `User.TimeZone`), cấp `3` `StreakFreeze`/tháng tự động giữ chuỗi khi nghỉ lẻ ngày và reset về `0` khi hết `StreakFreeze` | Đạt | `UserStreakDomainTests`, `StatsAndStreakServiceTests`, `StatsAndStreakIntegrationTests` |
| **`NFR-003.2` (Idempotency & Offline Sync)** | Gửi lặp tuần tự, đồng bộ lô `POST /api/v1/reviews/batch` hoặc bắn đua đồng thời cùng `ClientEventId` đều idempotent (`Duplicate = true`, `1` dòng `ReviewLogs`); dùng lại `ClientEventId` sang chữ/người dùng khác bị chặn `409 review-client-event-conflict` | Đạt | `APP-SM2-05`..`07`, `WEB-SM2-02`, `TC-REV-15`..`18` (`ReviewFlowPostmanIntegrationTests`) |

---

## 4. Kết luận đánh giá chất lượng SM-2

1. **Độ tin cậy toán học & múi giờ:** Toàn bộ công thức SM-2 chuẩn và mở rộng (`ADR-005`, `ADR-007`) đã được đóng gói thuần túy không phụ thuộc hạ tầng trong `Renmei.Domain.Learning`, tách biệt hoàn toàn mốc lưu trữ vật lý (`DateTime` chuẩn UTC) với ngày học lịch địa phương (`DateOnly` theo IANA `User.TimeZone`).
2. **Sẵn sàng cho đồng bộ Mobile Offline ở Tháng 4:** Cơ chế chống gửi trùng hai lớp (`SemaphoreSlim` phân mảnh theo người dùng + xử lý phục hồi `DbUpdateException` trên chỉ mục duy nhất `IX_ReviewLogs_ClientEventId`) cùng endpoint `POST /api/v1/reviews/batch` đã vượt qua cả bài bắn tải đồng thời lẫn kịch bản Postman 21 bước, sẵn sàng ghép nối với hàng đợi SQLite ngoại tuyến trên ứng dụng `.NET MAUI`.

# Đặc tả Kịch bản Kiểm thử Đơn vị: Thuật toán Lặp lại Ngắt quãng SM-2 (`TC-UNIT-SM2`)

| Phiên bản | Ngày | Trạng thái | Yêu cầu liên kết | Công cụ |
|---|---|---|---|---|
| 1.2 | 11-12-2026 | Active | `FR-003` (`AC-01..AC-05`), `FR-004`, `FR-005`, `NFR-002`, `NFR-003`, `ADR-005`, `ADR-007` | xUnit (`.NET 10`, `Release`) |

## 1. Mục tiêu kiểm thử
Khóa chặt toàn bộ công thức toán học và bất biến miền của thuật toán lặp lại ngắt quãng **SM-2** trong tầng `Renmei.Domain.Learning` (`Sm2Scheduler`, `ReviewQuality`, `StudyDateResolver`, `UserKanjiProgress`, `ReviewLog`):
1. **4 nút đánh giá giao diện (`ADR-007`):**
   - **Quên** (`ButtonForgot = 1`): giảm `EaseFactor` đi `-0.54`, reset `Repetitions = 0`, `IntervalDays = 1`, tăng `LapseCount`, đưa thẻ về `Learning` và hẹn ôn lại ngay trong ngày (`DueDate = studyDate`).
   - **Khó** (`ButtonHard = 3`): vẫn tính là nhớ (`IsRecall = true`), giảm `EaseFactor` đi `-0.14` mỗi lượt để khoảng cách ngày tăng thận trọng.
   - **Nhớ** (`ButtonGood = 4`): giữ nguyên `EaseFactor` (`delta = 0.00`), nhân khoảng cách ngày theo lộ trình chuẩn SM-2 (`1 -> 6 -> 15 -> 38 -> 95`).
   - **Dễ** (`ButtonEasy = 5`): cộng `+0.10` vào `EaseFactor` mỗi lượt, giãn nhanh khoảng cách ngày cho các chữ đã thuộc vững (`1 -> 6 -> 16 -> 45 -> 131`).
2. **Toàn bộ điều kiện biên & bất biến miền (`FR-003 AC-01..AC-05`, `ADR-005`):** Ranh giới `RecallThreshold = 3` (`rating = 2` so với `3`), sàn `MinEaseFactor = 1.30` & phục hồi khỏi sàn, làm tròn `.5` theo `MidpointRounding.AwayFromZero`, biên kép trạng thái `Mastered` (`Repetitions >= 3` và `IntervalDays >= 21`), tụt hạng từ `Mastered` khi quên, bù ngày ôn trễ `N` ngày / ôn sớm trước hạn, ngưỡng chữ khó `LeechLapseThreshold = 8`, trần `MaxIntervalDays = 36.500` / `DateOnly.MaxValue`, biên nửa đêm theo múi giờ người học (`Asia/Ho_Chi_Minh`) và kiểm tra ngoại lệ đầu vào.

## 2. Danh mục 16 Ca Kiểm thử SM-2 Trọng tâm (`Sm2SchedulerTests`)

| Mã ca | Nhóm | Phương thức kiểm thử | Yêu cầu | Nội dung & Giá trị biên kiểm chứng |
|---|---|---|---|---|
| `CA-01` | Nút **Quên** (`1`) | `CA01_ButtonForgot_drops_EaseFactor_by_0_54_resets_interval_to_1_and_returns_card_to_same_day_queue` | `FR-003 AC-02, AC-03`, `ADR-007` | Thẻ `Review` (`EF = 2.50, Interval = 15, Reps = 3`) bấm `Quên (1)` -> `EF = 1.96`, `Reps = 0`, `Interval = 1`, `LapseCount = 1`, `State = Learning`, `DueDate = studyDate` và sinh `ReviewLog` khớp trước/sau |
| `CA-02` | Nút **Khó** (`3`) | `CA02_ButtonHard_counts_as_recall_while_reducing_EaseFactor_by_0_14_and_growing_intervals_conservatively` | `FR-003 AC-01, AC-04`, `ADR-007` | Chuỗi 5 lượt bấm `Khó (3)` liên tiếp: `LapseCount = 0`, `EF` giảm dần `2.36 -> 2.22 -> 2.08 -> 1.94 -> 1.80`, `IntervalDays` tăng chậm `1 -> 6 -> 13 -> 27 -> 52`, lên `Mastered` ở lượt 4 |
| `CA-03` | Nút **Nhớ** (`4`) | `CA03_ButtonGood_preserves_EaseFactor_at_2_50_and_follows_standard_SM2_progression` | `FR-003 AC-01, AC-04`, `ADR-007` | Chuỗi 5 lượt bấm `Nhớ (4)` liên tiếp: `EF` bất biến tại `2.50`, `IntervalDays` tăng chuẩn `1 -> 6 -> 15 -> 38 -> 95`, lên `Mastered` ở lượt 4 |
| `CA-04` | Nút **Dễ** (`5`) | `CA04_ButtonEasy_increases_EaseFactor_by_0_10_per_review_and_accelerates_interval_growth` | `FR-003 AC-01, AC-04`, `ADR-007` | Chuỗi 5 lượt bấm `Dễ (5)` liên tiếp: giữ bước cố định `1` và `6` ngày đầu, `EF` tăng `2.60 -> 2.70 -> 2.80 -> 2.90 -> 3.00`, `IntervalDays` giãn nhanh `1 -> 6 -> 16 -> 45 -> 131` |
| `CA-05` | Đối chiếu 4 nút & Preview | `CA05_Comparing_all_four_UI_buttons_from_identical_Review_card_produces_monotonic_divergence_and_non_mutating_preview` | `FR-003 AC-01, AC-02`, `ADR-007` | Trên cùng thẻ `Review`, kiểm chứng `PreviewButtonOutcomes` không làm đổi trạng thái gốc, `NextEaseFactor` tăng đơn điệu `1.96 < 2.36 < 2.50 < 2.60` và khoảng cách lượt 4 phân kỳ `35 < 38 < 39` |
| `CA-06` | Biên ngưỡng Nhớ/Quên | `CA06_RecallThreshold_boundary_rating_2_resets_from_any_state_whereas_rating_3_advances_schedule` | `FR-003 AC-01, AC-02` | Sát biên dưới `rating = 2` (`EF = 2.18`, reset từ mọi trạng thái `New`/`Learning`/`Review`/`Mastered`) đối lập với đúng biên `rating = 3` (`IsRecall = true`, lùi `DueDate`) |
| `CA-07` | Biên sàn `EaseFactor` | `CA07_EaseFactor_floor_boundary_clamps_at_1_30_and_recovers_on_ButtonEasy` | `FR-003`, `ADR-005` | Chạm đúng sàn `1.30` (`1.44 + Khó`, `1.84 + Quên`), kẹp chống thủng sàn (`1.43 + Khó`, `1.83 + Quên`, `1.30 + rating 0`) và phục hồi lên `1.40` khi bấm `Dễ (5)` |
| `CA-08` | Biên làm tròn `.5` | `CA08_Fractional_interval_rounding_uses_MidpointRounding_AwayFromZero_at_half_day_boundaries` | `FR-003 AC-01, AC-05` | Kiểm chứng `MidpointRounding.AwayFromZero` tại các tích số lẻ `.5` (`10 * 1.45 = 14.5 -> 15` khác `ToEven = 14`; `13.5 -> 14`; `17.5 -> 18`; `14.4 -> 14`; `13.44 -> 13`) |
| `CA-09` | Biên kép `Mastered` | `CA09_Mastered_dual_boundary_requires_both_Repetitions_at_least_3_and_IntervalDays_at_least_21` | `FR-003 AC-04` | `Reps = 3, Interval = 20` -> `Review`; `Reps = 3, Interval = 21` -> `Mastered`; `Reps = 2, Interval = 21..30` -> `Review`; chuỗi `EF = 1.30` (`1 -> 6 -> 8 -> 10 -> 13 -> 17 -> 22`) lên `Mastered` ở đúng lượt 7 |
| `CA-10` | Biên tụt hạng `Mastered` | `CA10_Mastered_card_demotes_to_Learning_on_ButtonForgot_and_must_rebuild_streak_and_interval_to_regain_Mastered` | `FR-003 AC-02, AC-04` | Thẻ `Mastered` bấm `Quên (1)` hạ ngay về `Learning` (`DueDate` hôm nay, `EF = 1.96`), học lại `1 -> 6 -> 12` (lượt 3 vẫn `Review` vì `12 < 21`) -> `24` (lượt 4 mới đạt lại `Mastered`) |
| `CA-11` | Biên ôn trễ `N` ngày & ôn sớm | `CA11_Overdue_and_early_review_boundaries_apply_late_bonus_only_from_third_recall_onward` | `FR-003 AC-05` | `N = 0` (`25d`), `N = 1` (`round(11 * 2.5) = 28d`), `N = 30` (`100d`), ôn sớm `-3` ngày (`OverdueDays = 0 -> 25d`), và trễ `10` ngày ở lượt nhớ thứ 2 vẫn giữ cố định `6` ngày |
| `CA-12` | Biên từ khó `IsLeech` | `CA12_Leech_threshold_boundary_flips_at_exact_8th_lapse_and_remains_sticky_after_subsequent_recalls` | `FR-003`, `FR-015` | Lần quên thứ `7` giữ `IsLeech = false`; chạm đúng lần quên thứ `8` (`LeechLapseThreshold`) bật `IsLeech = true` và giữ nguyên cờ khi nhớ lại sau đó |
| `CA-13` | Biên trần `MaxIntervalDays` | `CA13_Upper_ceiling_clamps_IntervalDays_at_MaxIntervalDays_and_saturates_at_DateOnly_MaxValue` | `FR-003` | Chuỗi 40 lượt bấm `Dễ (5)` kẹp tại `36.500` ngày và bão hòa an toàn tại `DateOnly.MaxValue` không gây tràn số |
| `CA-14` | Biên nửa đêm múi giờ | `CA14_StudyDateResolver_handles_exact_midnight_boundary_in_Asia_Ho_Chi_Minh_Local_DateTimeKind_and_UTC_fallback` | `FR-003`, `FR-004` | `16:59:59Z` (`23:59:59 UTC+7` -> ngày cũ) so với đúng `17:00:00Z` (`00:00:00 UTC+7` -> ngày mới) tại `Asia/Ho_Chi_Minh`, chuẩn hóa `DateTimeKind.Local` và fallback về `UTC` khi múi giờ rỗng/lỗi |
| `CA-15` | Biên hạn ôn `IsDueOnOrBefore` | `CA15_IsDueOnOrBefore_and_StartLearning_enforce_exact_due_date_boundaries_and_idempotency` | `FR-003`, `FR-004` | Thẻ `New` (`DueDate = null` -> `false`), biên `DueDate - 1` (`false`), đúng `DueDate` (`true`), `DueDate + 1` (`true`) và tính idempotent của `StartLearning` |
| `CA-16` | Biên ngoại lệ đầu vào | `CA16_Guard_clauses_reject_out_of_range_ratings_invalid_EaseFactor_and_negative_parameters` | `FR-003`, `NFR-003` | Từ chối `rating` tại `-1` và `6`, `EaseFactor = 1.2999` / `NaN` / `±Infinity`, tham số âm, `ClientEventId = Guid.Empty` và `timeTakenMs = -1` |

> **Bộ kiểm thử bổ trợ cùng phân hệ:** `LearningDomainTests` (`13` phương thức kiểm thử bất biến thực thể `ReviewQuality`, `ReviewLog.MatchesContext`, `UserKanjiProgress` chuẩn hóa `UTC` & đơn điệu `LastReviewedAt`) và `LearningPersistenceTests` (kiểm thử tích hợp EF Core cho ràng buộc `CK_UserKanjiProgress_*`, `CK_ReviewLogs_*`, chỉ mục duy nhất `IX_ReviewLogs_ClientEventId` và chặn sửa/xóa `ReviewLogs`).

## 3. Danh mục Kịch bản Động cơ SM-2 Mở rộng ở Tầng Application (`Sm2EngineServiceTests`)

| Mã ca | Phương thức kiểm thử | Yêu cầu | Nội dung kiểm chứng trọng tâm |
|---|---|---|---|
| `APP-SM2-01` | `AC03_SubmitReviewAsync_writes_exact_single_ReviewLog_row_with_all_SM2_metrics_and_deduplicates_retries` | `FR-003 AC-03`, `NFR-003` | Ghi đúng 1 dòng `ReviewLogs` với đầy đủ `Rating`, `PrevInterval`/`NewInterval`, `PrevEase`/`NewEase`, `TimeTakenMs`, `ClientEventId`, `ReviewedAt`; gửi lặp lại cùng `ClientEventId` trả `Duplicate = true`, không sinh dòng thứ 2 và không lộ email PII ra log |
| `APP-SM2-02` | `AC03_SubmitReviewAsync_persists_null_TimeTakenMs_cleanly_in_single_ReviewLog_row` | `FR-003 AC-03` | Hỗ trợ `TimeTakenMs = null` hợp lệ trong `ReviewLogs` khi thiết bị không đo thời gian phản hồi |
| `APP-SM2-03` | `AC04_SubmitReviewAsync_promotes_to_Mastered_only_when_Repetitions_at_least_3_and_Interval_at_least_21_and_syncs_KanjiDetail` | `FR-003 AC-02, AC-04`, `FR-005` | Chuỗi nhớ `1 -> 6 -> 15` giữ `Review` ở lượt 3 (`15 < 21`), lên `Mastered` ở lượt 4 (`38 >= 21`), đồng bộ sang `KanjiQueryService.GetAsync` và hạ ngay về `Learning` (`RemainingReview = 1`) khi bấm `Quên` |
| `APP-SM2-04` | `AC05_Overdue_recall_persists_late_adjusted_interval_and_clamps_future_client_timestamps` | `FR-003 AC-03..AC-05` | Ôn trễ `N = 5` ngày tính `round((6 + 5) * 2.5) = 28` ngày (lên `Mastered` và lưu `NewInterval = 28` vào `ReviewLogs`), đồng thời kẹp `ReviewedAt` tương lai về giờ Server chống gian lận số ngày trễ `N` |
| `APP-SM2-05` | `SubmitBatchAsync_processes_same_kanji_lapse_and_recovery_deduplicates_within_batch_and_preserves_offline_study_dates` | `FR-003 AC-02, AC-03`, `NFR-003` | Đồng bộ lô offline gồm `Quên` rồi `Nhớ` lại cùng một chữ trong ngày, khử phần tử trùng `ClientEventId` ngay trong batch và bảo toàn ngày học theo múi giờ `Asia/Ho_Chi_Minh` |
| `APP-SM2-06` | `SubmitReviewAsync_recovers_gracefully_from_concurrent_unique_index_race_and_keeps_single_ReviewLog` | `FR-003 AC-03`, `NFR-003` | Bắt `DbUpdateException` (`Error 2601` / `IX_ReviewLogs_ClientEventId`) khi đua song song, xóa `ChangeTracker` và trả kết quả idempotent `Duplicate = true` với đúng 1 dòng trong `ReviewLogs` |
| `APP-SM2-07` | `SubmitReview_and_Batch_reject_ClientEventId_reused_across_different_users_or_kanji_without_mutating_state` | `FR-003`, `NFR-003` | Chặn tái sử dụng `ClientEventId` cho người dùng khác hoặc chữ Kanji khác (`ClientEventConflict`) kể cả trong cùng 1 batch mà không ghi dữ liệu |
| `APP-SM2-08` | `SubmitReview_and_Batch_enforce_active_authenticated_user_Published_kanji_and_valid_payloads` | `FR-003`, `NFR-002` | Chặn tài khoản chưa đăng nhập / bị `Locked`, Kanji chưa `Published` (`Draft` / không tồn tại) và đầu vào lỗi (`FluentValidation`), đảm bảo ghi `0` dòng vào CSDL |

## 4. Danh mục Kịch bản API & Tích hợp HTTP `POST /api/v1/reviews` (`ReviewIntegrationTests`, `EndpointSecurityTests`)

| Mã ca | Phương thức kiểm thử | Yêu cầu | Nội dung kiểm chứng trọng tâm |
|---|---|---|---|
| `WEB-SM2-01` | `PostReviews_computes_next_review_schedule_across_multi_day_SM2_lifecycle_and_syncs_KanjiDetail_over_HTTP` | `FR-003 AC-01..AC-05`, `FR-005` | Vòng đời HTTP nhiều ngày theo múi giờ `Asia/Ho_Chi_Minh` (`23:50 -> 00:10 -> ôn trễ N = 4 ngày -> Quên`): kiểm chứng JSON hợp đồng `ReviewResult` (`state` chuỗi enum, `intervalDays`, `easeFactor`, `nextReviewDate`, `remainingReview`, `duplicate`) và đồng bộ `Mastered` trên `GET /api/v1/kanji/{id}` |
| `WEB-SM2-02` | `PostReviews_is_idempotent_on_duplicate_retries_and_concurrent_burst_and_returns_409_on_context_mismatch` | `FR-003 AC-03`, `NFR-003` | Gửi lặp tuần tự 3 lần và bắn đồng thời 6 request cùng `clientEventId` qua HTTP đều trả `200 OK`, giữ nguyên `nextReviewDate` và ghi đúng 1 dòng `ReviewLogs`; dùng lại `clientEventId` khác chữ/khác người dùng trả `409 Conflict` (`review-client-event-conflict`) |
| `WEB-SM2-03` | `PostReviews_enforces_authentication_missing_rating_protection_validation_404_and_pii_hygiene` | `FR-003`, `NFR-002` | `401` khi thiếu JWT hoặc tài khoản bị khóa, `400` khi JSON thiếu trường bắt buộc `"rating"` (không ngầm chấm `0` điểm), `200` khi gửi tường minh `"rating": 0`, gom đủ khóa lỗi `FluentValidation` camelCase + `correlationId`, `404` cho Kanji `Draft`/không tồn tại và không lộ PII trên Serilog |
| `WEB-SM2-04` | `ReviewController_maps_all_LearningError_codes_to_expected_ProblemDetails` | `FR-003` | Unit test cô lập trên `ReviewController` kiểm chứng ánh xạ đầy đủ 4 mã `LearningError` sang `ProblemDetails` (`401`, `404`, `409`, `400`) |
| `WEB-SM2-05` | `ReviewController_requires_authentication_without_AllowAnonymous` | `FR-003`, `NFR-002` | Ràng buộc kiến trúc `[Authorize]` trên `ReviewController`, không gắn `[AllowAnonymous]` |

## 5. Lệnh thực thi kiểm chứng
```powershell
dotnet test Renmei.Backend.slnx -c Release --verbosity normal
```

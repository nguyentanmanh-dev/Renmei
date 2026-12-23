# SDD: Software Design Document

| Phiên bản : 1.3 | Ngày : 23-12-2026 | Trạng thái : Frozen (Updated via CR-003..CR-007) | Cổng : R1-G2 / Go-No-Go T3 | Người duyệt : Nguyễn Tấn Mạnh |

## 1. Sơ đồ ERD tổng thể

![Renmei Database ERD Schema](./erd.svg)

## 2. Danh sách các phân hệ bảng CSDL (Release 1)

### 2.1. Các bảng đã hiện thực bằng EF Core Migrations (`7` migrations, `20` bảng `PascalCase`, chuẩn 3NF theo `CR-003`..`CR-007`)
1. **Xác thực, Phân quyền & Chuỗi ngày học (`FR-001`, `FR-006`, `FR-011`):**
   - `Users`, `Roles`, `UserRoles`, `RefreshTokens` (kèm `TokenFamilyId` xoay vòng), `UserTokens`, `UserStreaks`.
2. **Nội dung Kanji, Nguồn dữ liệu & Phiên bản (`FR-005`, `FR-010`):**
   - `ContentSources`, `ImportBatches`, `Kanji` (chứa trực tiếp `MnemonicImageUrl`, `StrokeOrderAnimationUrl`, `AudioUrl`, `Version`, `RowVersion`, kiểm tra xuất bản qua `KanjiPublishPolicy`), `KanjiReadings`, `KanjiMeanings` (hỗ trợ `vi`/`en`), `ExampleWords` (kèm `SentenceJa`), `KanjiRevisions`.
3. **Tiến độ SM-2, Hàng đợi ngày & Kiểm toán quản trị (`FR-003`, `FR-004`, `FR-013`):**
   - `UserKanjiProgress` (kèm `LastReviewedAt`, chỉ mục `(UserId, DueDate)` & `(UserId, State)`), `ReviewLogs` (bất biến append-only, chống gửi trùng qua `UNIQUE (ClientEventId)` khác `Guid.Empty`), `DailyQueues` (chỉ mục duy nhất `(UserId, Date)`), `AuditLogs` (bất biến append-only).
4. **Kiểm tra trình độ đầu vào (`FR-002`, `FR-014`):**
   - `PlacementQuestions` (seed sẵn 25 câu cố định N5–N1), `PlacementOptions`, `PlacementAttempts`, `PlacementAttemptAnswers`.

### 2.2. Các bảng dự kiến cài đặt ở Tháng 4 của R1
- **Hội thoại tình huống (`FR-007`):** `ChatScenarios`, `ChatSessions`, `ChatMessages`.
- **Phản hồi & Chỉ số (`FR-012`, `FR-015`):** `Feedbacks`, `DailyMetrics`.

## 3. Thiết kế `Sm2EngineService` (`ADR-005`, `ADR-007`)
- **Input:** `kanjiId` (`int`), `clientEventId` (`Guid`), `rating` (`int` từ `0..5`), `timeTakenMs` (`int?`).
- **Processing Logic:**
  - Tiếp nhận `rating` từ API. Ánh xạ 4 nút bấm UI: `ButtonForgot = 1`, `ButtonHard = 3`, `ButtonGood = 4`, `ButtonEasy = 5`.
  - Kiểm tra điều kiện (`ReviewQuality.IsRecall(rating)` <=> `rating >= 3`):
    - **Nếu `rating >= 3` (Nhớ):** Tăng `Repetitions = Repetitions + 1`.
      - Lần đúng 1: `IntervalDays = 1`.
      - Lần đúng 2: `IntervalDays = 6`.
      - Lần đúng > 2 (kể cả ôn trễ `N >= 0` ngày): `IntervalDays = round((IntervalDays + N) * EaseFactor)`.
      - Cập nhật trạng thái sang `Mastered` khi `IntervalDays >= 21` và `Repetitions >= 3`, ngược lại là `Learning` / `Review`.
    - **Nếu `rating < 3` (Quên):** Tăng `LapseCount`, reset `Repetitions = 0`, `IntervalDays = 1`, trạng thái `Learning`.
  - Cập nhật hệ số dễ theo công thức chuẩn SM-2:
    `EF' = max(1.3, EF + (0.1 - (5 - q) * (0.08 + (5 - q) * 0.02)))`
    *(trong đó: `q = 5` tăng `+0.10`, `q = 4` giữ nguyên `0.00`, `q = 3` giảm `-0.14`)*.
  - Ghi đúng 1 bản ghi bất biến vào `ReviewLogs` (chống trùng qua `ClientEventId`).

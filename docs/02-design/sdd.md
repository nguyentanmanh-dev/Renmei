# SDD: Software Design Document

| Phiên bản : 1.4 | Ngày : 31-12-2026 | Trạng thái : Frozen (Updated via CR-003..CR-007 & R1-G3) | Cổng : R1-G2 / R1-G3 | Người duyệt : Nguyễn Tấn Mạnh |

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

## 4. Thiết kế Cổng Quản trị Blazor `Renmei.AdminWeb` (P0 — Nghiệm thu R1-G3)
- **Mô hình thực thi:** Blazor Web App (`.NET 10` Interactive Server) tách độc lập với `Renmei.Domain` / `Renmei.Infrastructure`, giao tiếp hoàn toàn qua REST API `/api/v1/*` của `Renmei.WebApi`.
- **Xác thực JWT & Phân quyền RBAC hai lớp (`FR-001`, `FR-011`, `NFR-002`):**
  - `AdminAuthService` đăng nhập qua `POST /api/v1/auth/login`, giải mã cấu trúc JWT qua `JwtTokenParser` để xác nhận tài khoản có vai trò `Editor` hoặc `Admin` (chặn tài khoản `User` thường ngay tại cổng `/login`), lưu phiên vào `ProtectedSessionStorage` và kiểm tra chống Open Redirect qua `ReturnUrlValidator`.
  - `AdminBearerTokenHandler` tự động gắn header `Authorization: Bearer <token>` và tự động xoay vòng `RefreshToken` (`POST /api/v1/auth/refresh`) khi gặp `401 Unauthorized`.
  - Phân quyền đồng bộ với Backend qua hai policy `EditorOrAdmin` (trang `/`, `/kanji`) và `AdminOnly` (trang `/users`) bằng `AdminAuthorizeRouteView` và `AdminRoleGuard`.
- **Phân hệ Quản lý Nội dung Kanji (`/kanji` — `FR-010 AC-01..AC-03`, `FR-005 AC-01`):**
  - Danh sách phân trang kết hợp lọc cấp độ JLPT `N5–N1`, lọc trạng thái `Draft`/`InReview`/`Published`/`Archived`, tìm kiếm chữ Hán/Hán Việt/nghĩa và cờ kiểm tra đủ `3/3` media `FR-005`.
  - Biểu mẫu `AdminKanjiEditFormDraft` cho phép tạo nháp mới hoặc chỉnh sửa thông tin cơ bản, 3 URL media và các tập con động `Readings` (kiểm tra ký tự Hiragana/Katakana), `Meanings` (tự đánh `SortOrder`), `ExampleWords`, đồng thời điều khiển luồng `Draft ⇄ InReview → Published` / `Archived` và khôi phục lịch sử `KanjiRevisions` với cơ chế đồng bộ lạc quan `ETag` (`If-Match`).
- **Phân hệ Quản lý Người dùng (`/users` — `FR-011 AC-01..AC-03`):**
  - Liệt kê, lọc trạng thái/vai trò, khóa/mở khóa tài khoản (thu hồi toàn bộ Refresh Token active khi khóa) và chặn tự khóa/tự xóa/tự hạ quyền đối với chính tài khoản Admin đang đăng nhập.

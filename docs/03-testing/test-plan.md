# Test Plan: Kế hoạch Kiểm thử

| Phiên bản | Ngày | Trạng thái | Cổng | Người duyệt |
|---|---|---|---|---|
| 1.0 | 28-11-2026 | Approved | R1-G2 / R1-G4 | Nguyễn Tấn Mạnh |

## 1. Phạm vi và Môi trường kiểm thử
- **Phạm vi:** Toàn bộ yêu cầu chức năng và phi chức năng thuộc phạm vi Release 1 (`FR-001` đến `FR-015` và `NFR-001` đến `NFR-012`), bao gồm API Backend `.NET 10 WebApi`, Pipeline `Importer`, thuật toán lặp lại ngắt quãng SM-2 và ứng dụng di động `.NET MAUI`.
- **Môi trường kiểm thử:**
  - **Unit, Architecture & Importer Test:** xUnit trên `.NET 10 SDK` (`Renmei.Backend.slnx`), chạy tự động ở cấu hình `Release` (`TreatWarningsAsErrors=true`) qua GitHub Actions CI (`.github/workflows/ci.yml`).
  - **Cơ sở dữ liệu:** SQL Server 2022 Docker Container hoặc LocalDB áp dụng EF Core Migrations chuẩn UTC.
  - **API & Mobile:** Local Development Server `http://localhost:5000/api/v1` và Android Emulator API 34+.

## 2. Nhóm Kịch bản Kiểm thử trọng tâm ánh xạ từ RTM (`docs/rtm.md`)

| Mã nhóm / TC | Yêu cầu liên kết | Mô tả kịch bản kiểm thử | Loại kiểm thử | Bộ test hiện có |
| :--- | :--- | :--- | :--- | :--- |
| `TC-FR001-AC01..AC02`, `TC-NFR002-AC01..AC03` | `FR-001`, `FR-011`, `NFR-002`, `ADR-004` | Đăng ký, đăng nhập đúng/sai, chống dò email theo thời gian, JWT hết hạn (`ClockSkew = 30s`), xoay vòng/thu hồi Refresh Token, Policy `EditorOrAdmin`/`AdminOnly` và khóa tài khoản `Locked` | Unit / Integration / Postman | `UserDomainTests`, `TokenDomainTests`, `AuthServiceTests`, `TokenServiceTests`, `AdminUserServiceTests`, `RefreshTokenStoreTests`, `JwtAndSecretsTests`, `IdentityPasswordHasherTests`, `AdminSeederTests`, `AuthAndAuditControllerUnitTests`, `AuthorizationIntegrationTests`, `tests/Postman/Renmei.Auth.postman_collection.json` |
| `TC-FR005-AC01..AC02` | `FR-005`, `ADR-006` | Tra cứu danh sách & chi tiết Kanji `Published` theo cấp độ/từ khóa, kiểm tra Hán Việt, cách đọc, ví dụ `SentenceJa` và `StrokeOrderAnimationUrl` | Unit / Integration | `KanjiQueryServiceTests`, `ListKanjiRequestValidationTests` |
| `TC-FR003-AC01..AC05` | `FR-003`, `ADR-005`, `ADR-007` | API `POST /api/v1/reviews` (`ReviewController`), chấm điểm ôn tập `rating` `0..5` (`ReviewQuality`), 16 ca SM-2 cho 4 nút `Quên`/`Khó`/`Nhớ`/`Dễ` và biên (`Sm2Scheduler`, `StudyDateResolver`), động cơ `Sm2EngineService` tính bù ngày ôn trễ `(Interval cũ + N) × EaseFactor` (`AC-05`), gắn `Mastered` (`AC-04`), ghi đúng 1 dòng bất biến `ReviewLogs` (`AC-03`) và idempotent `ClientEventId` | Unit / Integration | `Sm2SchedulerTests`, `LearningDomainTests`, `Sm2EngineServiceTests`, `ReviewIntegrationTests`, `LearningPersistenceTests` (`docs/03-testing/test-cases/TC-UNIT-SM2.md`) |
| `TC-FR004-AC01..AC03` | `FR-004`, `FR-005`, `NFR-005` | Hàng đợi hằng ngày `GET /api/v1/queue/today` (`QueueController`) & học mới `POST /api/v1/learning/start` (`LearningController`, `DailyQueueService`, bảng `DailyQueues`): kết hợp thẻ ôn + thẻ mới theo thứ tự `Overdue -> Review -> New`, điều chỉnh/tạm dừng thẻ mới khi tồn đọng (`DailyQueuePolicy`), mở khóa theo cấp độ người dùng (`403 kanji-level-locked`) và đồng bộ `remainingNew`/`remainingReview` theo thời gian thực | Unit / Integration | `DailyQueueServiceTests`, `StartLearningIntegrationTests`, `LearningDomainTests`, `LearningPersistenceTests`, `UserDomainTests` |
| `TC-FR002-AC01..AC03`, `TC-FR014-AC01..AC02` | `FR-002`, `FR-014`, `NFR-005` | Bài kiểm tra trình độ đầu vào 25 câu cố định (`20–30` câu N5–N1, bảng `PlacementQuestions`, `PlacementOptions`, `PlacementAttempts`, `PlacementAttemptAnswers`), chấm điểm trả về "điểm bắt đầu gợi ý" (không phải đánh giá chính thức, không ép cứng `CurrentLevel`), người dùng tự chọn level bắt đầu `N5–N1` (`PUT /api/v1/me/level`) hoặc bỏ qua về `N5` (`POST /api/v1/placement-test/skip`) | Unit / Integration | `PlacementDomainTests`, `PlacementServiceTests`, `PlacementIntegrationTests`, `LearningPersistenceTests`, `EndpointSecurityTests` |
| `TC-FR010-AC01..AC03`, `TC-FR013-AC01..AC02`, `TC-NFR004-AC01..AC02` | `FR-010`, `FR-013`, `NFR-004`, `CR-004`, `CR-005` | Luồng quản trị Kanji `Draft -> InReview -> Published -> Archived`, `ETag`/`If-Match`, `KanjiRevisions`, ghi vết 100% thao tác ghi Admin vào `AuditLogs` (append-only, `GET /api/v1/admin/audit-logs` chỉ đọc) và kiểm tra Pipeline `Importer` | Unit / Architecture / Integration | `AuditLogDomainTests`, `AuditLogServiceTests`, `AuthAndAuditControllerUnitTests`, `AuditLogIntegrationTests`, `AdminKanjiServiceTests`, `KanjiDomainTests`, `KanjiValidatorTests` |
| `TC-NFR012-AC01` | `NFR-012` | Mở màn hình "Giới thiệu và ghi công" từ menu chính trong tối đa 2 thao tác chạm và kiểm tra khớp nội dung `data/ATTRIBUTION.md` | UI / Manual | *Dự kiến trước G4* |

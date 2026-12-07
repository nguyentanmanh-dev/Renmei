# Change Request Log (Nhật ký Yêu cầu Thay đổi)

| Phiên bản : 1.0 | Ngày : 28-11-2026 | Trạng thái : Active | Cổng : Sau R1-G2 | Người duyệt : Nguyễn Tấn Mạnh |

## 1. Quy tắc quản lý thay đổi sau đóng băng

- **Mốc đóng băng thiết kế R1 Baseline:** `17-11-2026`, Cổng [R1-G2.md](../gates/R1-G2.md), Tag Git: `r1-design-frozen`.
- **Phân tầng thay đổi:**
  - **Tầng 1 — Không đổi hành vi/hợp đồng:** Sửa lỗi chính tả, cú pháp YAML, bổ sung ví dụ minh họa, thêm ghi chú giải thích hoặc sửa lỗi code để khớp thiết kế đã duyệt -> Thực hiện trực tiếp qua PR.
  - **Tầng 2 — Đổi hành vi hoặc hợp đồng:** Thêm, xóa, sửa bảng, cột, kiểu dữ liệu, endpoint OpenAPI, mã lỗi hoặc luật nghiệp vụ -> Bắt buộc tạo mã **CR-xxx** trong tệp này, đánh giá tác động và cập nhật đồng bộ `srs.md`, `sdd.md`, `schema.sql`, `OpenAPI` và `rtm.md`.

## 2. Danh sách Change Request

| Mã CR | Ngày đề xuất | Tiêu đề và Mô tả thay đổi | Lý do | Tác động | Trạng thái | Bản phát hành |
| :---: | :---: | :--- | :--- | :--- | :---: | :---: |
| **CR-001** | 06-11-2026 | Bổ sung phân hệ Đấu trường Kanji (`FR-016`, `FR-017`, `FR-020`..`FR-032`, `NFR-006`, `NFR-007`, `NFR-009`) | Mở rộng cơ chế luyện phản xạ Kanji qua các mini-game thi đấu bất đồng bộ và Boss Raid | `srs.md`, `learner.yaml`, `erd.svg`, `rtm.md` | Approved | R2 / R3 |
| **CR-002** | 06-11-2026 | Bổ sung phân hệ Kết nối và thi đấu cùng bạn bè (`FR-018`, `FR-033`..`FR-039`, `NFR-008`, `NFR-010`, `NFR-011`) | Cho phép kết bạn qua `FriendCode`, nhắn tin riêng tư an toàn và lập phòng chơi cùng bạn | `srs.md`, `learner.yaml`, `erd.svg`, `rtm.md` | Approved | R4 |
| **CR-003** | 19-11-2026 | Chuẩn hóa mô hình CSDL Kanji sang các bảng quan hệ 3NF (`KanjiReadings`, `KanjiMeanings`, `ExampleWords`), bổ sung `ImportBatches`, `UserTokens` và gộp 3 cột URL Media vào bảng `Kanji` (quy ước tên `PascalCase` theo EF Core) | Đảm bảo chuẩn 3NF thay cho các cột chuỗi `*_json` khó truy vấn, giảm phép `JOIN` 1-1 không cần thiết với `kanji_media` và đồng bộ với EF Core Migrations | `Renmei.Domain`, `Renmei.Infrastructure`, `schema.sql`, `sdd.md`, `rtm.md` | Approved | R1 |
| **CR-004** | 25-11-2026 | Bổ sung Optimistic Concurrency (`ETag` / `If-Match` -> `412`/`428`), thay `DELETE` cứng Kanji bằng xóa mềm `POST /archive`, dùng khung phân trang `PagedResult` thống nhất và trả `hanViet` dạng mảng `string[]` | Chống xung đột ghi đè dữ liệu giữa các Admin/Editor theo `ADR-003`, bảo toàn khóa ngoại lịch sử học tập `ReviewLogs`/`UserKanjiProgress` và chuẩn hóa JSON cho Mobile/Admin | `AdminKanjiController`, `KanjiDtos`, `AdminKanjiDtos`, `admin.yaml`, `learner.yaml` | Approved | R1 |
| **CR-005** | 28-11-2026 | Hiện thực hóa bảng `KanjiRevisions` + cột `Version` trên `Kanji`, cho phép cập nhật Kanji đang `Published` (tự động chụp JSON trước khi sửa), chặn sửa Kanji `Archived`, bổ sung các endpoint `submit-review`, `publish`, `revisions` và ghi `AuditLogs` trong cùng transaction | Đáp ứng trọn vẹn `FR-010 AC-02`, `FR-010 AC-03`, `FR-013 AC-01` và `NFR-004.1` ngay trong R1 | `Kanji.cs`, `KanjiRevision.cs`, `AdminKanjiService.cs`, `AdminKanjiController.cs`, `admin.yaml`, `schema.sql` | Approved | R1 |
| **CR-006** | 28-11-2026 | Chuẩn hóa `Users.CurrentLevel` sang kiểu số nguyên `int?` (`1..5`, `null` khi chưa kiểm tra trình độ) và thống nhất tên trường `DisplayName` thay cho `FullName`, vai trò mặc định `User`/`Editor`/`Admin` | Đồng bộ kiểu dữ liệu với `Kanji.JlptLevel` (`1..5`), phản ánh đúng trạng thái người học mới theo `NFR-005` và thống nhất schema giữa User/Admin API | `Users.cs`, `AuthDtos.cs`, `schema.sql`, `learner.yaml`, `admin.yaml` | Approved | R1 |
| **CR-007** | 07-12-2026 | Bổ sung cột `LastReviewedAt` (`datetime2 NULL`, khớp `last_reviewed_at` trên `erd.svg`), chỉ mục `IX_UserKanjiProgress_UserId_State`, ràng buộc `CHECK` trạng thái/biên SM-2/chặn `ClientEventId` rỗng trên `UserKanjiProgress` & `ReviewLogs`, và khóa bất biến append-only cho `ReviewLogs` | Khớp 100% ERD `erd.svg`, tăng tốc thống kê trạng thái học tập (`FR-004`, `FR-015`) và bảo vệ toàn vẹn idempotency `ClientEventId` ở cả tầng Domain lẫn SQL Server (`FR-003`, `NFR-003.2`) | `UserKanjiProgress.cs`, `ReviewLog.cs`, `ApplicationDbContext.cs`, Migration `HardenLearningProgressAndReviewLogs`, `schema.sql`, `sdd.md` | Approved | R1 |

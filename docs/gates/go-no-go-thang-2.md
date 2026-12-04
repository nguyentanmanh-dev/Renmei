# Go/no-go tháng 2

- **Ngày:** 04-12-2026 | **Người quyết định:** Nguyễn Tấn Mạnh | **Kết quả:** Go

## Số liệu

| Tiêu chí | Ngưỡng mục tiêu | Số đo thực tế | Kết quả |
| :--- | :--- | :--- | :--- |
| **Tiến độ việc P0 tháng 2 (Tuần 5–8)** | >= 90% có bằng chứng | Hoàn thành 100% các thẻ nền tảng Backend: Clean Architecture `.NET 10`, EF Core (`4` migrations), Auth JWT + Refresh Token xoay vòng (`FR-001`), Policy `EditorOrAdmin`/`AdminOnly` & bảo vệ Admin (`FR-011`, `NFR-002`), Kanji Learner/Admin CRUD + `ETag` + `KanjiRevisions` (`FR-005`, `FR-010`), `AuditLogs` append-only (`FR-013`, `NFR-004`), Importer CLI và Serilog structured logging | Go |
| **Chất lượng Build & CI** | `0 Warning, 0 Error` ở `Release`, Pass 100% | `dotnet test Renmei.Backend.slnx -c Release` (`TreatWarningsAsErrors=true`) đạt `158/158 Passed` (`0 Failed, 0 Skipped`) trên 5 dự án test + Postman Auth `14/14 Passed` | Go |
| **Đồng bộ Thiết kế – CSDL – Code** | `0` chênh lệch giữa ERD, OpenAPI và EF Core | Đã chốt `CR-003`..`CR-006`, `schema.sql`, `learner.yaml`, `admin.yaml` và `ApplicationDbContextModelSnapshot` khớp 100% | Go |
| **Trả nợ kỹ thuật tuần đệm** | Không còn filter tạm, test bị `Skip` hoặc mã lặp | Đã gỡ `DevelopmentOnlyAttribute`, bật toàn bộ test bảo mật, chuẩn hóa `.editorconfig`, gom `TestWebApiHost`, sửa chuẩn hóa Unicode `NFC` và `TokenFamilyId` | Go |
| **Dữ liệu học liệu N5** | Nạp sạch 80 chữ N5 qua Importer | Importer CLI đạt `80 Published, 0 Rejected, 0 Skipped`; giữ chặn tự động `LICENSE_UNVERIFIED` với nguồn `TANOS_JLPT` | Go |
| **Sức lực & Nhịp độ** | Ổn định, tuần đệm hấp thụ hết độ trễ | Duy trì đều nhịp 1 nhánh/ngày theo Conventional Commits, không phát sinh nợ tồn đọng sang tháng 3 | Go |

## Nợ kỹ thuật đã xử lý dứt điểm trong tuần đệm

| Hạng mục | Hiện trạng trước khi dọn | Hành động xử lý | Bằng chứng |
| :--- | :--- | :--- | :--- |
| **Filter tạm & Test bị `Skip`** | `AdminKanjiController` dùng `[DevelopmentOnly]`, 3 bài test trong `EndpointSecurityTests` để `Skip` từ tuần 6 | Gỡ bỏ hoàn toàn `DevelopmentOnlyAttribute`, gắn Policy `EditorOrAdmin` / `AdminOnly` và bật xanh toàn bộ kiểm thử kiến trúc | `src/Renmei.WebApi/Controllers/`, `tests/Renmei.Architecture.Tests/EndpointSecurityTests.cs` |
| **Lệch chuẩn hóa Unicode khi tìm kiếm Kanji** | `AdminKanjiService` chuẩn hóa `NFC` nhưng `KanjiQueryService` của người học chỉ `.Trim()`, gây trượt kết quả khi bàn phím gửi chuỗi tiếng Việt tổ hợp rời `NFD` | Bổ sung `.Normalize(NormalizationForm.FormC)` tại `KanjiQueryService.ListAsync` và thêm unit test kiểm chứng chuỗi `NFD` | `src/Renmei.Application/Features/Kanji/KanjiQueryService.cs`, `BUG-001` |
| **Truy vết `TokenFamilyId` & `TimeProvider` trên `RefreshToken`** | `TokenService` sinh `TokenFamilyId` mới ở mỗi lần refresh và để `RefreshToken` tự gọi `DateTime.UtcNow` thay vì `TimeProvider` | Truyền `TimeProvider`, `CreatedByIp` và giữ nguyên `TokenFamilyId` xuyên suốt chuỗi xoay vòng token | `src/Renmei.Application/Features/Auth/TokenService.cs`, `BUG-002` |
| **Trùng lặp khởi tạo máy chủ kiểm thử tích hợp** | 3 tệp kiểm thử tích hợp HTTP lặp lại ~85 dòng cấu hình `WebApplication` + InMemory DB | Gom về lớp dùng chung `TestWebApiHost` kèm `InMemoryRowVersionInterceptor` sẵn sàng tái sử dụng cho các API tháng 3 | `tests/Renmei.Architecture.Tests/Support/TestWebApiHost.cs` |
| **Quy chuẩn mã nguồn & Tài liệu** | `.editorconfig` rỗng `0 byte`, trộn tab/space trong `.csproj`, đường dẫn tuyệt đối cục bộ trong `cr-log.md` | Thiết lập `.editorconfig` chuẩn `.NET 10`, đồng bộ XML 2-space, sửa liên kết tương đối và cập nhật `README.md` | `.editorconfig`, `docs/05-maintenance/cr-log.md`, `README.md` |

## Kiểm soát phạm vi
- **Xác nhận giữ vững ranh giới R1 khi bước sang tháng 3:** Toàn bộ các yêu cầu thuộc Đấu trường Kanji (`FR-016`, `FR-017`, `FR-020`–`FR-032`) và Kết nối xã hội (`FR-018`, `FR-033`–`FR-039`) tiếp tục giữ nguyên ở phạm vi R2–R4.
- **Trọng tâm tháng 3 (Tuần 9–12):** Tập trung 100% vào lõi học tập lặp lại ngắt quãng của R1: động cơ chấm điểm `Sm2EngineService` (`FR-003`), hàng đợi học hằng ngày `DailyQueueService` (`FR-004`), chuỗi ngày học & `StreakFreeze` (`FR-006`), bài kiểm tra trình độ đầu vào `Placement` (`FR-002`, `FR-014`), phản hồi báo lỗi `Feedback` (`FR-012`), chỉ số `Analytics` (`FR-015`) và ghép nối màn hình cốt lõi trên `.NET MAUI`.

## Việc tiếp tục giữ theo lộ trình

| Việc | Lý do | Mốc thực hiện |
| :--- | :--- | :--- |
| Rate Limiting (`429 Too Many Requests`) trên nhóm Auth & API công khai | Triển khai đồng bộ cùng các endpoint học tập R1 trước cổng kiểm thử tải `NFR-001` | Tháng 3 (trước cổng R1-G3/G4) |
| Chuẩn bị bộ Media chính thức cho 80 chữ N5 | Giữ đúng kế hoạch đã chốt từ Go/No-Go tháng 1 sau khi luồng dữ liệu và API ổn định | Tuần 17–18 |
| Xác minh giấy phép `TANOS_JLPT` | Đã có trường `jlpt` của `KANJIDIC2` làm nguồn chính; giữ `licenseCheckedAt = ""` để Importer tiếp tục chặn an toàn | Sau R1 nếu cần mở rộng nguồn |

## Rủi ro tháng 3 và cách giảm

1. **Rủi ro sai lệch ngày học khi người dùng ở múi giờ khác UTC (`FR-004`, `FR-006`):**
   - *Cách giảm:* Quy đổi mốc sang ngày mới dựa trên cột `Users.TimeZone` kết hợp `TimeProvider` trừu tượng hóa hoàn toàn trong `DailyQueueService` và `StreakService`; viết bộ unit test kiểm chứng ranh giới `23:59` → `00:01` theo múi giờ `Asia/Ho_Chi_Minh` (`UTC+7`).
2. **Rủi ro ghi trùng lượt ôn tập khi ứng dụng Mobile đồng bộ lại sau khi mất mạng (`FR-003`, `NFR-003.2`):**
   - *Cách giảm:* Tận dụng ràng buộc duy nhất `IX_ReviewLogs_ClientEventId` đã tạo sẵn trong CSDL; xử lý idempotent tại `Sm2EngineService` để trả về kết quả đã lưu mà không cộng lặp `Repetitions` hay `IntervalDays` khi nhận lại cùng `ClientEventId`.
3. **Rủi ro độ trễ tích hợp giữa Backend Web API và ứng dụng `.NET MAUI` Android:**
   - *Cách giảm:* Chốt sớm DTO hợp đồng từ `learner.yaml`, tái sử dụng `TestWebApiHost` và Postman Collection để khóa cứng hành vi API trước khi nối giao diện `.NET MAUI`.

## Bài học tháng 2
- Việc khóa chặt `TreatWarningsAsErrors=true` trên cấu hình `Release` kết hợp bộ kiểm thử kiến trúc (`ArchitectureTests`, `EndpointSecurityTests`, `DotNetVersionTests`) giúp phát hiện sớm mọi sai lệch phân tầng hoặc thiếu `[Authorize]` ngay lúc build.
- Dành riêng tuần đệm cuối tháng để rà soát đồng bộ giữa thiết kế đóng băng, CSDL và code thực tế giúp giải phóng hoàn toàn gánh nặng bảo trì trước khi bước vào giai đoạn cài đặt thuật toán lõi SM-2 ở tháng 3.

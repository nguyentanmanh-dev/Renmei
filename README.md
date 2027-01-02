# Renmei Backend (`.NET 10` Clean Architecture)

Hệ thống Backend Web API và công cụ nạp học liệu `Importer` cho ứng dụng học Kanji lặp lại ngắt quãng **Renmei** (Release 1).

## 1. Kiến trúc Solution (`Renmei.Backend.slnx`)

Solution tách biệt độc lập Backend & CLI `Importer` với ứng dụng di động (`.NET MAUI`) để đảm bảo kiểm thử tự động và CI nhanh, chặt chẽ (`TreatWarningsAsErrors=true` ở cấu hình `Release`):

```text
Renmei.AdminWeb (Blazor Web App Interactive Server: Cổng Quản trị JWT, Layout, RBAC Policies EditorOrAdmin / AdminOnly)
     └──► Kết nối qua REST API (/api/v1/*) tới Renmei.WebApi
Renmei.WebApi (Presentation: Controllers /api/v1/*, JWT & RBAC Policies, Serilog, ProblemDetails)
     ├──► Renmei.Application (Use Cases: Auth, Placement, Learning/SM-2, Stats/Streak, Kanji, KanjiAdmin, UserAdmin, Auditing, DTOs)
     │         └──► Renmei.Domain (Entities, Placement Policy, SM-2 Scheduler, Value Rules, DomainException — không phụ thuộc hạ tầng)
     └──► Renmei.Infrastructure (EF Core SQL Server, Migrations, PBKDF2-SHA512, JWT, Seeding)
Importer (CLI Pipeline: Kiểm tra bản quyền nguồn, đối chiếu Hán Việt, kiểm tra đủ media & nạp Kanji)
```

### Các dự án kiểm thử (`tests/`)
- `Renmei.AdminWeb.Tests`: Kiểm thử cổng Quản trị Blazor (giải mã JWT, xoay vòng Refresh Token, chặn tài khoản `User` thường, render `AdminMainLayout`/`AdminNavMenu`, bảo vệ trang theo `EditorOrAdmin`/`AdminOnly`, phân hệ Quản lý Kanji `/kanji` — danh sách, lọc cấp độ JLPT/trạng thái biên tập, tìm kiếm chữ Hán/Hán Việt/nghĩa, biểu mẫu tạo & sửa Kanji gồm Câu chuyện gợi nhớ, Hình minh họa, Nét viết `.mp4`/`.gif`, Âm thanh `.mp3`/`.opus` có xem trước trực tiếp & gợi ý đường dẫn Unicode Hex `ADR-006`, cùng `Readings`/`Meanings`/`ExampleWords`, luân chuyển trạng thái `Draft ⇄ InReview → Published` / `Archived` kiểm tra điều kiện đủ 3/3 media + phiên âm Kana theo `FR-005 AC-01`, xem bản chụp `KanjiRevisions` & Rollback kèm `If-Match` `FR-010 AC-03`, và phân hệ Quản lý Người dùng `/users` — danh sách, lọc, xác nhận Lock/Unlock thu hồi Refresh Token, phân quyền & chặn tự khóa/tự xóa/tự hạ quyền `AC-03`).
- `Renmei.Domain.Tests`: Kiểm thử bất biến thực thể `Kanji`, `User`, `UserStreak`, `PlacementQuestion`, `PlacementAttempt`, `PlacementPolicy`, `UserKanjiProgress`, `ReviewLog`, `ReviewQuality`, `Sm2Scheduler`, `StudyDateResolver`.
- `Renmei.Application.Tests`: Kiểm thử dịch vụ `AuthService`, `TokenService`, `PlacementService`, `Sm2EngineService`, `DailyQueueService`, `KanjiQueryService`, `AdminKanjiService`, `AdminUserService`, `AuditLogQueryService`.
- `Renmei.Infrastructure.Tests`: Kiểm thử `JwtAccessTokenGenerator`, `IdentityPasswordHasher` (`210k` vòng), `AdminSeeder`.
- `Renmei.Architecture.Tests`: Kiểm thử ranh giới Clean Architecture, khóa phiên bản `.NET 10`, bảo mật Endpoint/Policy, Serilog redaction và tích hợp HTTP toàn luồng.
- `Renmei.Integration.Tests`: Kiểm thử tích hợp đầu-cuối trên **SQL Server thật** (`WebApplicationFactory<Program>` + SQL Server 2022 Docker Container qua `Testcontainers.MsSql` / `docker-compose.test.yml`, tự động fallback LocalDB trên Windows khi không bật Docker) cho 7 nhóm cốt lõi `Auth`, `Authorization` (ma trận phân quyền `User`/`Editor`/`Admin` gọi từng nhóm endpoint), `Placement` (bỏ qua placement mặc định `N5` & tự chọn level `N5–N1` theo `FR-002 AC-02, AC-03`, `NFR-005`), `Auditing` (`AuditLog` ghi cùng transaction với thao tác Admin — rollback không còn bản ghi lẻ — và bất biến không tồn tại `PUT`/`PATCH`/`DELETE`), `KanjiRevision` (tự chụp JSON + tăng `Version` + `Rollback` theo `FR-010 AC-03`), `Review` (SM-2) và `Queue`.
- `Importer.Tests`: Kiểm thử bộ nạp và xác thực bản quyền học liệu Kanji.
- `Postman/`: Bộ Postman Collection v2.1 kiểm thử tự động vòng đời xác thực & JWT (`Renmei.Auth.postman_collection.json`) và toàn luồng học mới, hàng đợi hằng ngày & ôn tập SM-2 (`Renmei.ReviewFlow.postman_collection.json`).

## 2. Khởi chạy & Kiểm thử nhanh

### 2.1 Khởi chạy trọn bộ API + SQL Server bằng Docker Compose

```powershell
# (Tùy chọn) Tạo tệp .env từ mẫu để tùy chỉnh mật khẩu SQL Server / khóa ký JWT / tài khoản Admin seed
Copy-Item .env.example .env

# Dựng image multi-stage .NET 10 (non-root) cho Renmei.WebApi + SQL Server 2022, tự động chạy EF Core Migrations
docker compose up --build -d

# Kiểm tra trạng thái healthy và endpoint /health (mặc định http://localhost:5000/health)
docker compose ps
curl http://localhost:5000/health

# Dừng stack (thêm -v nếu muốn xóa sạch dữ liệu volume SQL Server)
docker compose down
```

### 2.2 Biên dịch & Chạy kiểm thử cục bộ trên .NET 10 SDK

```powershell
# Khôi phục gói, biên dịch Release (cảnh báo = lỗi) và chạy toàn bộ bộ test
dotnet restore Renmei.Backend.slnx
dotnet build Renmei.Backend.slnx -c Release --no-restore
dotnet test Renmei.Backend.slnx -c Release --no-build

# (Tùy chọn) Khởi chạy SQL Server 2022 Container độc lập qua Docker Compose cho Renmei.Integration.Tests
docker compose -f docker-compose.test.yml up -d
$env:RENMEI_TEST_SQLSERVER_CONNECTION="Server=127.0.0.1,14333;Database=master;User Id=sa;Password=Renmei_IntTest#2026!;TrustServerCertificate=true"
dotnet test tests/Renmei.Integration.Tests -c Release

# Cấu hình User Secrets cho môi trường phát triển cục bộ
dotnet user-secrets set "Jwt:Issuer" "renmei-api" --project src/Renmei.WebApi
dotnet user-secrets set "Jwt:Audience" "renmei-clients" --project src/Renmei.WebApi
dotnet user-secrets set "Jwt:SigningKey" "<base64-key-toi-thieu-32-bytes>" --project src/Renmei.WebApi

# Chạy API tại http://localhost:5000
dotnet run --project src/Renmei.WebApi --launch-profile http

# Chạy Importer kiểm chứng bộ 80 chữ Kanji N5 (áp dụng cổng chặn media FR-005 AC-01)
dotnet run --project src/Importer
```

## 3. Tài liệu dự án
Xem mục lục đầy đủ SRS, SDD, ERD, OpenAPI (`learner.yaml`, `admin.yaml`), ADRs (`ADR-001`..`ADR-007`), Ma trận truy vết (`rtm.md`) và các biên bản nghiệm thu cổng (`R1-G1`..`R1-G3`, `Go/No-Go`) tại [`docs/README.md`](docs/README.md).

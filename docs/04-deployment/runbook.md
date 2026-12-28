# Runbook Triển khai & Vận hành Hệ thống

| Phiên bản | Ngày | Trạng thái | Cổng | Người duyệt |
|---|---|---|---|---|
| 0.3 | 28-12-2026 | Draft | R1-G5 | Nguyễn Tấn Mạnh |

---

## 1. Cấu hình Nhật ký có cấu trúc (Serilog Structured Logging)

`Renmei.WebApi` sử dụng **Serilog** (`Serilog.AspNetCore` `10.0.0`) làm bộ ghi nhật ký tập trung phía sau `ILogger<T>` của .NET:

- **Định dạng đầu ra:**
  - **Production / Staging (`LoggingOptions:ConsoleJson = true`):** Kết xuất chuẩn **NDJSON / CLEF** (`RenderedCompactJsonFormatter`) ra `stdout` (phù hợp Docker, Azure Container Apps, Seq, Grafana Loki) và ghi tệp xoay vòng theo ngày tại `logs/renmei-api-YYYYMMDD.json` (lưu tối đa 14 ngày).
  - **Development (`LoggingOptions:ConsoleJson = false`):** Hiển thị dòng log có cấu trúc dễ đọc trên Console kèm `[CorrelationId]` và `{Properties:j}`, đồng thời ghi JSON xoay vòng tại `logs/renmei-api-dev-YYYYMMDD.json`.
- **Ngữ cảnh truy vết tự động trên mỗi Request:**
  - `CorrelationIdMiddleware` đọc header `X-Correlation-Id` (kiểm tra ký tự ASCII an toàn tối đa 64 ký tự chống Log Forging / CRLF Injection; tự sinh mã mới nếu thiếu), phản hồi lại qua header `X-Correlation-Id`, đính kèm `correlationId` vào mọi phản hồi lỗi `ProblemDetails` và đẩy vào `LogContext`.
  - `UseRenmeiRequestLogging()` ghi 1 dòng tổng kết cho mỗi HTTP request kèm các trường cấu trúc: `Application`, `Environment`, `CorrelationId`, `TraceId`, `ClientIp`, `EndpointName`, `RequestMethod`, `RequestPath`, `StatusCode`, `Elapsed` và `UserId` (`Guid` từ claim `sub` nếu đã xác thực).
  - Các yêu cầu kiểm tra sức khỏe `GET /health` trả `200 OK` được hạ xuống mức `Debug` để tránh gây nhiễu log vận hành.
- **Bảo vệ dữ liệu nhạy cảm & Quyền riêng tư (`ADR-004`, `NFR-002`, `NFR-008.6`):**
  - `SensitiveDataDestructuringPolicy` tự động thay thế bằng `"[REDACTED]"` đối với mọi thuộc tính nhạy cảm (`Password`, `PasswordHash`, `AccessToken`, `RefreshToken`, `TokenHash`, `SigningKey`, `Secret`, `Email`, `MessageText`, `MessageBody`, `MessageContent`) khi destructure đối tượng `{@Object}`.


---

## 2. Đóng gói & Triển khai Container (`Dockerfile` + `docker-compose.yml`: API + SQL Server)

### 2.1 Kiến trúc Container
- **`Dockerfile` (`Renmei.WebApi`):**
  - **Multi-stage build `.NET 10`:** Tầng `build` dùng `mcr.microsoft.com/dotnet/sdk:10.0` (tách lớp `dotnet restore` theo `Directory.Packages.props` trước khi `dotnet publish -c Release`), tầng `runtime` dùng `mcr.microsoft.com/dotnet/aspnet:10.0`.
  - **An toàn vận hành (`NFR-002`):** Lắng nghe cổng không đặc quyền `8080` (`ASPNETCORE_URLS=http://+:8080`), chạy dưới tài khoản non-root `$APP_UID`, loại trừ toàn bộ tệp `.env`/`tests`/`docs`/`.git` qua `.dockerignore`, và khai báo `HEALTHCHECK` kiểm tra `http://127.0.0.1:8080/health`.
- **`docker-compose.yml` (`api` + `sqlserver`):**
  - **`sqlserver`:** `mcr.microsoft.com/mssql/server:2022-latest`, lưu bền vững dữ liệu tại volume `renmei-sqlserver-data` (`/var/opt/mssql`) và kiểm tra sẵn sàng bằng `sqlcmd` (`SELECT 1`).
  - **`api`:** Chỉ khởi động sau khi `sqlserver` đạt `service_healthy`, ánh xạ cổng mặc định `5000:8080`, lưu nhật ký xoay vòng tại volume `renmei-api-logs` (`/app/logs`), và tự động áp dụng EF Core Migrations khi `Database__AutoMigrateOnStartup=true` (`RENMEI_AUTO_MIGRATE=true`).

### 2.2 Quy trình khởi chạy & Vận hành

```bash
# 1. Tạo tệp biến môi trường .env (không commit vào Git) và thay mật khẩu SQL + khóa JWT thật
cp .env.example .env
# Sinh khóa ký JWT ngẫu nhiên 48 bytes Base64:
#   openssl rand -base64 48

# 2. Build image và khởi chạy nền cả SQL Server 2022 lẫn Renmei.WebApi
docker compose up --build -d

# 3. Kiểm tra trạng thái container và endpoint sức khỏe
docker compose ps
curl -i http://localhost:5000/health

# 4. Theo dõi nhật ký cấu trúc NDJSON (Serilog) trực tiếp từ stdout của API
docker compose logs -f api

# 5. Dừng dịch vụ (giữ nguyên dữ liệu SQL Server trong volume renmei-sqlserver-data)
docker compose down
```

### 2.3 Lưu ý khi triển khai Staging / Production
- **Khóa bí mật (`ADR-004`):** Bắt buộc ghi đè `RENMEI_SQL_SA_PASSWORD` và `RENMEI_JWT_SIGNING_KEY` (`>= 32 bytes` Base64) thông qua `.env` hoặc trình quản lý Secret của hạ tầng; không sử dụng khóa mẫu local dev.
- **Kiểm soát Migration (`Database__AutoMigrateOnStartup`):** Mặc định trong `docker-compose.yml` bật `RENMEI_AUTO_MIGRATE=true` để môi trường Docker cục bộ tự khởi tạo schema. Trên môi trường Production nhiều replica, đặt `RENMEI_AUTO_MIGRATE=false` và chạy script migration SQL kiểm soát trước khi nâng cấp container API.

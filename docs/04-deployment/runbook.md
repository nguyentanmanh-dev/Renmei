# Runbook Triển khai & Vận hành Hệ thống

| Phiên bản | Ngày | Trạng thái | Cổng | Người duyệt |
|---|---|---|---|---|
| 0.2 | 02-12-2026 | Draft | R1-G5 | Nguyễn Tấn Mạnh |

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

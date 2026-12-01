# Báo cáo Thực thi Kiểm thử Postman: Xác thực & Vòng đời Token (`FR-001`, `NFR-002`)

| Ngày thực thi | Môi trường | Bộ Collection | Kết quả | Người thực hiện |
|---|---|---|---|---|
| 01-12-2026 | `.NET 10.0.14` (`Release`) + SQL Server LocalDB (`210k` PBKDF2) | `tests/Postman/Renmei.Auth.postman_collection.json` | **14 / 14 Passed (100%)** | Automated & Live Verification |

## 1. Phạm vi kiểm chứng
- **Đặc tả kịch bản:** `docs/03-testing/test-cases/TC-AUTH-POSTMAN.md`
- **Postman Collection & Environment:**
  - `tests/Postman/Renmei.Auth.postman_collection.json`
  - `tests/Postman/Renmei.Local.postman_environment.json`
- **Kiểm thử tích hợp CI song hành:** `tests/Renmei.Architecture.Tests/AuthorizationIntegrationTests.cs` (`dotnet test Renmei.Backend.slnx -c Release`: **146/146 Passed, 0 Warnings**)

## 2. Kết quả chạy thực tế trên `Renmei.WebApi` + SQL Server LocalDB

| Mã TC | Kịch bản kiểm thử | Phương thức & Endpoint | Mã HTTP thực tế | Độ trễ (ms) | Chi tiết xác minh / Header bảo mật | Kết quả |
|---|---|---|---:|---:|---|---:|
| `TC-AUTH-01` | Đăng ký tài khoản kiểm thử | `POST /api/v1/auth/register` | `201` | `262` | Trả `id` (UUID) và `status = "Created"` | Pass |
| `TC-AUTH-02` | Đăng nhập đúng Email & Mật khẩu (`FR-001 AC-01`) | `POST /api/v1/auth/login` | `200` | `476` | JWT `HS256`, `expiresInSeconds = 900`, `refreshToken` 43 ký tự, payload chỉ chứa `sub`, `jti`, `iat`, `nbf`, `exp`, `iss`, `aud`, `role` (không chứa PII) | Pass |
| `TC-AUTH-03` | Xem hồ sơ với Access Token hợp lệ | `GET /api/v1/me` | `200` | `81` | Khớp `id`, `email`, `roles = ["User"]` | Pass |
| `TC-AUTH-04` | Tra cứu Kanji với Access Token hợp lệ | `GET /api/v1/kanji?page=1&pageSize=5` | `200` | `88` | Trả cấu trúc phân trang `PagedResult` hợp lệ | Pass |
| `TC-AUTH-05` | Đăng nhập sai mật khẩu (`FR-001 AC-02`) | `POST /api/v1/auth/login` | `401` | `165` | `application/problem+json`, `type = "auth-invalid-credentials"`, không cấp token | Pass |
| `TC-AUTH-06` | Đăng nhập Email không tồn tại | `POST /api/v1/auth/login` | `401` | `283` | Cùng `type = "auth-invalid-credentials"` và băm giả chống dò tài khoản theo thời gian | Pass |
| `TC-AUTH-07` | Đăng nhập Email / Mật khẩu rỗng | `POST /api/v1/auth/login` | `400` | `6` | `ValidationProblemDetails` chặn ngay ở tầng Model Validation | Pass |
| `TC-AUTH-08` | Gọi `/api/v1/me` với Access Token hết hạn (`NFR-002.2`) | `GET /api/v1/me` | `401` | `22` | `WWW-Authenticate: Bearer error="invalid_token", error_description="The token expired at ..."` | Pass |
| `TC-AUTH-09` | Gọi `/api/v1/kanji` với Access Token hết hạn | `GET /api/v1/kanji` | `401` | `1` | `WWW-Authenticate: Bearer error="invalid_token", error_description="The token expired at ..."` | Pass |
| `TC-AUTH-10` | Gọi `/api/v1/me` thiếu header `Authorization` | `GET /api/v1/me` | `401` | `1` | `WWW-Authenticate: Bearer` | Pass |
| `TC-AUTH-11` | Tấn công hạ cấp thuật toán `alg: none` | `GET /api/v1/me` | `401` | `2` | `WWW-Authenticate: Bearer error="invalid_token", error_description="The signature is invalid"` | Pass |
| `TC-AUTH-12` | Làm mới phiên bằng Refresh Token hợp lệ | `POST /api/v1/auth/refresh` | `200` | `82` | Xoay vòng sang `refreshToken` mới và cấp `accessToken` mới | Pass |
| `TC-AUTH-13` | Đăng xuất thu hồi Refresh Token | `POST /api/v1/auth/logout` | `204` | `15` | Cập nhật `RevokedAt` trong bảng `RefreshTokens` | Pass |
| `TC-AUTH-14` | Làm mới bằng Refresh Token đã thu hồi | `POST /api/v1/auth/refresh` | `401` | `4` | `type = "auth-invalid-refresh"` | Pass |

## 3. Nhận xét an toàn bảo mật
- Không có khóa ký JWT (`jwtSigningKey`) hoặc mật khẩu thật nào được lưu cứng trong Collection hay Environment đưa lên Git.
- JWT hết hạn vượt ngưỡng `ClockSkew = 30s` bị `JwtBearerHandler` chặn ngay ở tầng Middleware (`1–22 ms`) mà không chạm tới CSDL, đúng quyết định kiến trúc tại `ADR-004`.

# Đặc tả Kịch bản Kiểm thử Postman: Xác thực & Vòng đời Token (`TC-AUTH-POSTMAN`)

| Phiên bản | Ngày | Trạng thái | Yêu cầu liên kết | Công cụ |
|---|---|---|---|---|
| 1.0 | 01-12-2026 | Active | `FR-001` (`AC-01`, `AC-02`), `NFR-002` (`NFR-002.2`), `ADR-004` | Postman Collection v2.1 / Newman |

## 1. Mục tiêu kiểm thử
Kiểm chứng thực tế qua giao thức HTTP trên `Renmei.WebApi` (`http://localhost:5000`) cho 3 nhóm kịch bản trọng tâm:
1. **Đăng nhập đúng (`FR-001 AC-01`, `ADR-004`):** Cấp phát cặp `accessToken` (`HS256`, sống 15 phút, không chứa PII) + `refreshToken` xoay vòng (43 ký tự Base64Url) và gọi thành công các endpoint yêu cầu `[Authorize]`.
2. **Đăng nhập sai (`FR-001 AC-02`, `NFR-002`):** Từ chối sai mật khẩu, email không tồn tại (trả cùng mã lỗi `401` chống dò tài khoản) và dữ liệu đầu vào rỗng (`400`).
3. **Token hết hạn & Token không hợp lệ (`NFR-002.2`, `ADR-004`):** Từ chối JWT đã quá hạn `exp` (vượt ngưỡng `ClockSkew = 30s`), thiếu token, giả mạo `alg: none`, xoay vòng `refreshToken` hợp lệ và từ chối `refreshToken` đã hết hiệu lực/thu hồi.

## 2. Danh mục Test Case chi tiết

| Mã TC | Nhóm | Tên kịch bản | Endpoint | Đầu vào chính | Kỳ vọng kết quả |
|---|---|---|---|---|---|
| `TC-AUTH-01` | Đăng nhập đúng | Đăng ký tài khoản kiểm thử tự động | `POST /api/v1/auth/register` | Email duy nhất theo `runId`, mật khẩu `>= 8` ký tự | `201 Created`, trả `id` (UUID) và `status = "Created"` |
| `TC-AUTH-02` | Đăng nhập đúng | Đăng nhập đúng Email & Mật khẩu (`TC-FR001-AC01`) | `POST /api/v1/auth/login` | `email` & `password` hợp lệ | `200 OK`; trả `accessToken` (`HS256`, chỉ chứa `sub`, `jti`, `iat`, `nbf`, `exp`, `iss`, `aud`, `role`, không lộ `email`/`displayName`), `refreshToken` (43 ký tự), `expiresInSeconds = 900` |
| `TC-AUTH-03` | Đăng nhập đúng | Gọi `/api/v1/me` với Access Token hợp lệ | `GET /api/v1/me` | Header `Authorization: Bearer {{accessToken}}` | `200 OK`; khớp `id`, `email`, `roles = ["User"]` |
| `TC-AUTH-04` | Đăng nhập đúng | Gọi `/api/v1/kanji` với Access Token hợp lệ | `GET /api/v1/kanji?page=1&pageSize=5` | Header `Authorization: Bearer {{accessToken}}` | `200 OK`; trả cấu trúc phân trang `PagedResult` |
| `TC-AUTH-05` | Đăng nhập sai | Đăng nhập sai mật khẩu (`TC-FR001-AC02`) | `POST /api/v1/auth/login` | `email` đúng, `password` sai | `401 Unauthorized` (`application/problem+json`), `type = "auth-invalid-credentials"` |
| `TC-AUTH-06` | Đăng nhập sai | Đăng nhập Email không tồn tại | `POST /api/v1/auth/login` | `email` chưa đăng ký, `password` bất kỳ | `401 Unauthorized`, cùng `type = "auth-invalid-credentials"` và `title` như `TC-AUTH-05` |
| `TC-AUTH-07` | Đăng nhập sai | Đăng nhập dữ liệu rỗng / không hợp lệ | `POST /api/v1/auth/login` | `email = ""`, `password = ""` | `400 Bad Request` (`ValidationProblemDetails`) |
| `TC-AUTH-08` | Token hết hạn | Gọi `/api/v1/me` bằng Access Token hết hạn (`TC-NFR002-AC02`) | `GET /api/v1/me` | JWT ký `HS256` có `exp = now - 600s` (`> ClockSkew 30s`) | `401 Unauthorized`; header `WWW-Authenticate` chứa `Bearer`, `invalid_token`, `expired` |
| `TC-AUTH-09` | Token hết hạn | Gọi `/api/v1/kanji` bằng Access Token hết hạn | `GET /api/v1/kanji` | JWT ký `HS256` có `exp = now - 600s` | `401 Unauthorized`; header `WWW-Authenticate` chứa `expired` |
| `TC-AUTH-10` | Token không hợp lệ | Gọi `/api/v1/me` không đính kèm token | `GET /api/v1/me` | Không có header `Authorization` | `401 Unauthorized`; có header `WWW-Authenticate: Bearer` |
| `TC-AUTH-11` | Token không hợp lệ | Tấn công hạ cấp thuật toán `alg: none` | `GET /api/v1/me` | JWT header `{"alg":"none","typ":"JWT"}` không chữ ký | `401 Unauthorized` (bị chặn bởi `ValidAlgorithms = [HS256]`) |
| `TC-AUTH-12` | Vòng đời Refresh | Cấp lại Access Token mới bằng Refresh Token | `POST /api/v1/auth/refresh` | `refreshToken` đang hoạt động | `200 OK`; trả cặp token mới (`refreshToken` mới khác token cũ) |
| `TC-AUTH-13` | Vòng đời Refresh | Đăng xuất thu hồi Refresh Token | `POST /api/v1/auth/logout` | `Bearer {{rotatedAccessToken}}` + `rotatedRefreshToken` | `204 No Content` |
| `TC-AUTH-14` | Token hết hiệu lực | Làm mới bằng Refresh Token đã thu hồi / hết hiệu lực | `POST /api/v1/auth/refresh` | `rotatedRefreshToken` đã thu hồi ở `TC-AUTH-13` | `401 Unauthorized`, `type = "auth-invalid-refresh"` |

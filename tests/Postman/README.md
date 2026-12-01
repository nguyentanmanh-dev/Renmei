# Kiểm thử Postman — Xác thực & Vòng đời Token (`FR-001`, `NFR-002`)

Thư mục này chứa bộ **Postman Collection v2.1** và **Environment** để kiểm thử tự động các luồng:
1. **Đăng nhập đúng (`TC-AUTH-01`..`04`):** Tự động đăng ký tài khoản kiểm thử, đăng nhập nhận `accessToken` + `refreshToken`, giải mã kiểm tra header/claims JWT (`HS256`, không lộ PII) và gọi `GET /api/v1/me`, `GET /api/v1/kanji`.
2. **Đăng nhập sai (`TC-AUTH-05`..`07`):** Kiểm tra sai mật khẩu (`401`), email không tồn tại (`401` đồng nhất thông báo chống dò tài khoản) và dữ liệu rỗng (`400`).
3. **Token hết hạn & Token không hợp lệ (`TC-AUTH-08`..`14`):** Sinh động JWT đã quá hạn (`exp = now - 600s`, vượt ngưỡng `ClockSkew = 30s`), kiểm tra phản hồi `401 Unauthorized` kèm header `WWW-Authenticate: Bearer error="invalid_token", error_description="The token expired..."`, kiểm tra thiếu token, tấn công `alg: none`, xoay vòng `refreshToken` và từ chối `refreshToken` đã thu hồi.

## 1. Cấu trúc tệp
- `Renmei.Auth.postman_collection.json`: Collection chuẩn v2.1 gồm 3 thư mục / 14 kịch bản kèm Pre-request Script & Post-response Tests.
- `Renmei.Local.postman_environment.json`: Biến môi trường mặc định cho `http://localhost:5000` (không lưu cứng khóa bí mật trong Git).

## 2. Khởi chạy `Renmei.WebApi` ở môi trường Local
Đảm bảo đã cấu hình User Secrets cho `Renmei.WebApi` (tối thiểu 32 byte Base64 cho `Jwt:SigningKey`):

```powershell
dotnet user-secrets set "Jwt:Issuer" "renmei-api" --project src/Renmei.WebApi
dotnet user-secrets set "Jwt:Audience" "renmei-clients" --project src/Renmei.WebApi
dotnet user-secrets set "Jwt:SigningKey" "<chuoi-base64-toi-thieu-32-bytes>" --project src/Renmei.WebApi

dotnet run --project src/Renmei.WebApi --launch-profile http
```

## 3. Chạy trên Postman Desktop / Web
1. Chọn **Import** và nạp cả 2 tệp `Renmei.Auth.postman_collection.json` và `Renmei.Local.postman_environment.json`.
2. Chọn môi trường **Renmei Local Development** ở góc trên bên phải.
3. *(Khuyến nghị)* Dán giá trị `Jwt:SigningKey` từ `dotnet user-secrets list --project src/Renmei.WebApi` vào cột **Current Value** của biến `jwtSigningKey` (không lưu vào Initial Value để tránh lộ khóa). Khi có `jwtSigningKey`, Pre-request Script ở `TC-AUTH-08` sẽ ký chữ ký `HS256` thật với `exp` quá hạn để xác minh chính xác lỗi `SecurityTokenExpiredException` (`The token expired at...`).
4. Bấm chuột phải vào Collection -> **Run collection** -> **Run Renmei API v1 — Auth & JWT Lifecycle** để chạy tuần tự toàn bộ 14 request.

## 4. Chạy tự động qua Newman CLI (nếu có Node.js)
```powershell
npx newman run tests/Postman/Renmei.Auth.postman_collection.json `
  -e tests/Postman/Renmei.Local.postman_environment.json `
  --env-var "jwtSigningKey=<chuoi-base64-cua-local-dev>"
```

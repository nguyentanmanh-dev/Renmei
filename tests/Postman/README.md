# Kiểm thử Postman — Xác thực JWT & Toàn luồng Ôn tập SM-2

Thư mục này chứa hai bộ **Postman Collection v2.1** và một **Environment** dùng chung cho môi trường phát triển cục bộ (`http://localhost:5000`) và CI/Newman:

## 1. Danh mục tệp

1. **`Renmei.Auth.postman_collection.json`** *(3 thư mục / 14 kịch bản — `FR-001`, `NFR-002`, `ADR-004`)*:
   - **01. Đăng nhập đúng (`TC-AUTH-01`..`04`):** Đăng ký tài khoản kiểm thử, đăng nhập nhận `accessToken` + `refreshToken`, giải mã kiểm tra JWT `HS256` không chứa PII, gọi `GET /api/v1/me` và `GET /api/v1/kanji`.
   - **02. Đăng nhập sai (`TC-AUTH-05`..`07`):** Sai mật khẩu (`401`), email không tồn tại (`401` đồng nhất thông báo chống dò tài khoản) và payload rỗng (`400`).
   - **03. Token hết hạn & Token không hợp lệ (`TC-AUTH-08`..`14`):** Sinh động JWT quá hạn (`exp = now - 600s` > `ClockSkew = 30s`), kiểm tra `WWW-Authenticate`, thiếu token, tấn công `alg: none`, xoay vòng và thu hồi `refreshToken`.

2. **`Renmei.ReviewFlow.postman_collection.json`** *(5 thư mục / 21 kịch bản — `FR-001`..`FR-005`, `NFR-002`, `NFR-003`, `NFR-005`)*:
   - **01. Khởi tạo Học viên & Định hướng Trình độ (`TC-REV-01`..`04`):** Tự động đăng ký & đăng nhập học viên mới, bắt đầu Placement Test 20–30 câu cố định (`201 Created`, không rò rỉ `isCorrect`) và nộp bài nhận **điểm bắt đầu gợi ý** (`isOfficialAssessment = false`, không ép cứng `currentLevel`).
   - **02. Tra cứu Kanji, Mở khóa Học mới & Hàng đợi Hằng ngày (`TC-REV-05`..`09`):** Tra cứu Kanji N5 `Published`, kiểm tra chi tiết thẻ ở trạng thái `New`, mở khóa tường minh 3 thẻ mới qua `POST /api/v1/learning/start`, tự chọn cấp độ `N5` qua `PUT /api/v1/me/level` và xác minh thứ tự hàng đợi `Overdue -> Review -> New` trên `GET /api/v1/queue/today`.
   - **03. Chấm điểm Ôn tập SM-2 & Cập nhật Hàng đợi Thời gian thực (`TC-REV-10`..`14`):** Chấm điểm `POST /api/v1/reviews` cho 3 nút **Nhớ (`Rating = 4`)**, **Dễ (`Rating = 5`)**, **Quên (`Rating = 1`)**; kiểm chứng thẻ Nhớ/Dễ lên lịch ngày kế tiếp (`intervalDays = 1`, `state = Learning`) và rút khỏi hàng đợi hôm nay, thẻ Quên giữ lịch ôn trong ngày và đứng đầu hàng đợi với `kind = Overdue`, đồng thời `GET /api/v1/kanji/{id}` đồng bộ trạng thái tiến độ thực tế.
   - **04. Chống Gửi trùng Idempotent & Đồng bộ Lô Ngoại tuyến (`TC-REV-15`..`17`):** Gửi lặp lại cùng `clientEventId` (`duplicate = true`, không nhân đôi `intervalDays`), đồng bộ lô ngoại tuyến `POST /api/v1/reviews/batch` (gồm bản tin trùng, ôn vượt qua thẻ Quên và nâng thẻ #1 sang `state = Review`, `intervalDays = 6`) và xác nhận hàng đợi hôm nay sạch `reviewCardsCount = 0`.
   - **05. Kiểm soát Ràng buộc Nghiệp vụ, Xung đột & Bảo mật (`TC-REV-18`..`21`):** Chặn tái sử dụng `clientEventId` cho chữ Kanji khác (`409 review-client-event-conflict`), `rating` ngoài biên `0..5` (`400`), `kanjiId` không tồn tại (`404 kanji-not-found`) và thiếu Bearer token (`401 Unauthorized`).

3. **`Renmei.Local.postman_environment.json`**:
   - Biến môi trường mặc định cho `http://localhost:5000` (tuyệt đối không lưu cứng khóa bí mật `jwtSigningKey` trong Git).

---

## 2. Chuẩn bị & Khởi chạy `Renmei.WebApi` ở Local

```powershell
# 1. Cấu hình User Secrets cho Renmei.WebApi (Jwt:SigningKey tối thiểu 32 byte Base64)
dotnet user-secrets set "Jwt:Issuer" "renmei-api" --project src/Renmei.WebApi
dotnet user-secrets set "Jwt:Audience" "renmei-clients" --project src/Renmei.WebApi
dotnet user-secrets set "Jwt:SigningKey" "<chuoi-base64-toi-thieu-32-bytes>" --project src/Renmei.WebApi

# 2. Nạp bộ 80 chữ Kanji N5 Published (cần tối thiểu 3 chữ N5 Published cho luồng ôn tập)
dotnet run --project src/Importer

# 3. Khởi chạy Web API tại http://localhost:5000
dotnet run --project src/Renmei.WebApi --launch-profile http
```

---

## 3. Chạy trên Postman Desktop / Web

1. Chọn **Import** và nạp các tệp trong `tests/Postman/`:
   - `Renmei.Local.postman_environment.json`
   - `Renmei.Auth.postman_collection.json`
   - `Renmei.ReviewFlow.postman_collection.json`
2. Chọn môi trường **Renmei Local Development** ở góc trên bên phải.
3. Chuột phải vào Collection **Renmei API v1 — Toàn luồng Học & Ôn tập SM-2** -> **Run collection** -> **Run** để thực thi tự động tuần tự toàn bộ 21 request (`TC-REV-01` đến `TC-REV-21`).

---

## 4. Chạy tự động qua Newman CLI hoặc xUnit

```powershell
# Chạy qua Newman CLI (khi WebApi đang mở tại http://localhost:5000)
npx newman run tests/Postman/Renmei.ReviewFlow.postman_collection.json `
  -e tests/Postman/Renmei.Local.postman_environment.json

npx newman run tests/Postman/Renmei.Auth.postman_collection.json `
  -e tests/Postman/Renmei.Local.postman_environment.json `
  --env-var "jwtSigningKey=<chuoi-base64-cua-local-dev>"

# Hoặc chạy kiểm thử tự động tích hợp thực thi toàn bộ 21 request Postman ngay trong xUnit (không cần mở server thủ công)
dotnet test Renmei.Backend.slnx -c Release --filter "FullyQualifiedName~ReviewFlowPostmanIntegrationTests"
```

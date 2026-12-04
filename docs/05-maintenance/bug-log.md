# Bug Log (Nhật ký Lỗi)

| Phiên bản | Ngày | Trạng thái | Cổng | Người duyệt |
|---|---|---|---|---|
| 1.0 | 04-12-2026 | Active | R1-G4 | Nguyễn Tấn Mạnh |

---

| Mã lỗi | Ngày phát hiện | Mức độ | Mô-đun | Mô tả hiện tượng & Nguyên nhân gốc | Cách khắc phục & Kiểm thử hồi quy | Trạng thái |
| :---: | :---: | :---: | :--- | :--- | :--- | :---: |
| **BUG-001** | 04-12-2026 | Medium | `KanjiQueryService` (`FR-005`) | Tìm kiếm Kanji phía người học (`GET /api/v1/kanji?q=...`) chỉ gọi `.Trim()` mà chưa chuẩn hóa Unicode `NFC`, dẫn tới không khớp âm Hán Việt/nghĩa lưu trữ khi bộ gõ gửi chuỗi tiếng Việt tổ hợp rời (`NFD`). | Chuẩn hóa `.Normalize(NormalizationForm.FormC)` tại `KanjiQueryService.ListAsync`; bổ sung kiểm thử chuỗi `NFD` trong `KanjiQueryServiceTests`. | Closed |
| **BUG-002** | 04-12-2026 | Low | `TokenService` (`FR-001`, `NFR-002`) | Khi xoay vòng `RefreshToken` tại `RefreshAsync`, dịch vụ tạo mới `TokenFamilyId` ngẫu nhiên thay vì kế thừa `TokenFamilyId` của chuỗi phiên hiện tại và chưa truyền `TimeProvider` / `CreatedByIp` vào thực thể `RefreshToken`. | Truyền `TimeProvider`, `CreatedByIp` và bảo toàn `TokenFamilyId` qua `IssueCoreAsync`; bổ sung xác minh trong `TokenServiceTests`. | Closed |

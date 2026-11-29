# ADR-007: Thang chấm SM-2 và Ánh xạ Giao diện Nút bấm Ôn tập

* **Trạng thái**: Accepted
* **Người quyết định**: Nguyễn Tấn Mạnh
* **Ngày quyết định**: 07-11-2026

## 1. Bối cảnh
Thuật toán ôn tập lặp lại ngắt quãng SM-2 dựa trên đánh giá phản hồi của người học theo thang điểm chất lượng (`quality` / `q`) từ `0` đến `5`.

## 2. Quyết định
1. **Lưu trữ CSDL:** Cột `Rating` trong bảng `ReviewLogs` lưu trực tiếp giá trị số nguyên từ `0` đến `5`.
2. **Nguyên tắc SRS:** Điểm `rating >= 3` được tính là **Nhớ**, điểm `rating < 3` được tính là **Quên**.
3. **Công thức cập nhật hệ số dễ (`EaseFactor`):**
   `EF' = max(1.3, EF + (0.1 - (5 - q) * (0.08 + (5 - q) * 0.02)))`
4. **Ánh xạ 4 nút bấm UI sang thang điểm SM-2 (`ReviewQuality`):**
   - **Nút Quên (`ButtonForgot = 1`, hoặc `0..2`):** Đánh dấu Quên, reset `Repetitions = 0` và `IntervalDays = 1` ngày, giảm `EaseFactor` (giới hạn tối thiểu `1.3`).
   - **Nút Khó (`ButtonHard = 3`):** Đánh dấu Nhớ, tăng `IntervalDays` nhưng giảm `EaseFactor` đi `0.14`.
   - **Nút Nhớ (`ButtonGood = 4`):** Đánh dấu Nhớ, `IntervalDays` tính theo công thức SM-2 tiêu chuẩn, giữ nguyên `EaseFactor` (`+0.00`).
   - **Nút Dễ (`ButtonEasy = 5`):** Đánh dấu Nhớ, tăng `EaseFactor` thêm `+0.10` (giúp giãn nhanh khoảng cách ôn tập về sau).
5. **Thu thập dữ liệu phụ:** Lưu `TimeTakenMs` vào `ReviewLogs` để phục vụ phân tích Analytics (nhận biết trường hợp nhớ ngập ngừng để hỗ trợ thống kê Kanji khó ở `FR-015`).

## 3. Hệ quả
- **Tích cực:** Giảm tải nhận thức cho người học khi chỉ cần chọn 1 trong 4 nút bấm rõ ràng, đồng thời giữ nguyên tính chính xác toán học của công thức SM-2 chuẩn ở Backend.
- **Thách thức:** Frontend `.NET MAUI` cần gửi chính xác mã `rating` (`1`, `3`, `4`, `5`) tương ứng với 4 nút bấm về API `POST /api/v1/reviews`.

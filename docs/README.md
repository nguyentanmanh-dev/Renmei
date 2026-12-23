# Mục lục Tài liệu Dự án Renmei

| Phiên bản : 1.1 | Ngày : 23-12-2026 | Trạng thái : Active | Cổng : R1-G2 / Go-No-Go T3 | Người duyệt : Nguyễn Tấn Mạnh |

## 1. Cấu trúc tài liệu
- **`00-plan/`**: Thư mục lưu trữ kế hoạch tổng thể, ảnh baseline MS Project, Notion Board.
- **`01-requirements/srs.md`**: Đặc tả yêu cầu phần mềm.
- **`02-design/`**: Thiết kế phần mềm (`sdd.md`), sơ đồ ERD (`erd.svg`), đặc tả nạp dữ liệu (`Content_Import.md`, `Content_Sources.md`, `Media_Plan_N5.md`), OpenAPI specs (`openapi/learner.yaml`, `openapi/admin.yaml`) và ADRs (`adr/ADR-001`..`ADR-007`).
- **`03-testing/`**: Kế hoạch kiểm thử (`test-plan.md`), đặc tả test cases (`TC-AUTH-POSTMAN.md`, `TC-UNIT-AUTH-AUDIT.md`, `TC-UNIT-SM2.md`) và báo cáo tổng kết (`01-12-2026-postman-auth-report.md`, `23-12-2026-sm2-test-summary-report.md`).
- **`04-deployment/`**: Hướng dẫn vận hành (`runbook.md`) và Release Notes.
- **`05-maintenance/`**: Quản lý thay đổi (`cr-log.md`), theo dõi lỗi (`bug-log.md`) và nhật ký cập nhật dữ liệu (`data-update-log.md`).
- **`gates/`**: Biên bản nghiệm thu qua các cổng (`R1-G1.md`, `R1-G2.md`, `go-no-go-thang-1.md`, `go-no-go-thang-2.md`, `go-no-go-thang-3.md`).
- **`rtm.md`**: Ma trận truy vết yêu cầu.

## 2. Quy ước Đặt mã truy vết
- **FR-xxx**: Functional Requirement, ví dụ: `FR-001`.
- **NFR-xxx**: Non-Functional Requirement, ví dụ: `NFR-001`.
- **CR-xxx**: Change Request, ví dụ: `CR-001`.
- **TC-FRxxx-ACxx / TC-NFRxxx-ACxx**: Test Case ID, ví dụ: `TC-FR001-AC01`.
- **ADR-xxx**: Architectural Decision Record, ví dụ: `ADR-001`.

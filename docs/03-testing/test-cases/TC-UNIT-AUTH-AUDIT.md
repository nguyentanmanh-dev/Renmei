# Đặc tả Kịch bản Kiểm thử Đơn vị: Xác thực, Phân quyền & Nhật ký Kiểm toán (`TC-UNIT-AUTH-AUDIT`)

| Phiên bản | Ngày | Trạng thái | Yêu cầu liên kết | Công cụ |
|---|---|---|---|---|
| 1.0 | 06-12-2026 | Active | `FR-001`, `FR-011`, `FR-013`, `NFR-002`, `NFR-004`, `ADR-004` | xUnit (`.NET 10`, `Release`) |

## 1. Mục tiêu kiểm thử
Khóa chặt toàn bộ logic nghiệp vụ, bất biến miền, lưu trữ băm token, ánh xạ mã lỗi `ProblemDetails` và cơ chế nhật ký kiểm toán bất biến (`AuditLogs`) bằng kiểm thử đơn vị cô lập trên cả 4 tầng kiến trúc (`Domain`, `Application`, `Infrastructure`, `WebApi`):
1. **Xác thực & Quản trị tài khoản (`FR-001`, `FR-011`, `NFR-002`, `ADR-004`):** Đăng ký chống trùng email (kể cả race condition `DbUpdateException`), PBKDF2-HMAC-SHA512 (`210.000` vòng mặc định, tự động nâng cấp hash cũ, dummy verify chống timing side-channel), JWT `HS256` không lộ PII, xoay vòng Refresh Token theo `TokenFamilyId` kèm biên `ReuseGraceSeconds` và bảo vệ Admin tự khóa / tự hạ quyền / Admin cuối cùng.
2. **Nhật ký kiểm toán quản trị (`FR-013`, `NFR-004`):** Chuẩn hóa trường dữ liệu & giới hạn IP (`<= 45` ký tự), ghi vết JSON không escape ký tự Kanji/tiếng Việt, truy vấn phân trang `AsNoTracking` thứ tự mới nhất trước (tie-break theo `Id` giảm dần), chặn cứng sửa/xóa ở mức `ApplicationDbContext` và đảm bảo các thao tác thất bại không sinh bản ghi rác trong `AuditLogs`.

## 2. Danh mục Test Suite & Kịch bản chi tiết

| Mã TC | Tầng | Lớp kiểm thử | Yêu cầu | Kịch bản kiểm chứng trọng tâm |
|---|---|---|---|---|
| `TC-U-DOM-01` | Domain | `UserDomainTests` | `FR-001`, `FR-011`, `NFR-002` | Bất biến khởi tạo `User`, chặn Admin tự khóa/tự đổi quyền/tự xóa (`admin-self-*`), yêu cầu định danh người thực thi khác `Guid.Empty`, `SoftDelete` idempotent và kiểm tra `ChangePasswordHash` |
| `TC-U-DOM-02` | Domain | `TokenDomainTests` | `FR-001`, `NFR-002` | Khởi tạo `RefreshToken` & `UserToken`, tự sinh/bảo toàn `TokenFamilyId`, biên `IsActive` tại đúng mốc `ExpiresAt` và tính idempotent của `RefreshToken.Revoke` |
| `TC-U-DOM-03` | Domain | `AuditLogDomainTests` | `FR-013`, `NFR-004` | Bắt buộc `Action`/`EntityType`/`EntityId`, tự động `.Trim()`, hỗ trợ `ActorUserId = null` và cắt an toàn `IpAddress` vượt `45` ký tự |
| `TC-U-APP-01` | Application | `AuthServiceTests` | `FR-001`, `NFR-002` | Đăng ký chuẩn hóa email chữ thường, bắt `DbUpdateException` (`2601`/`2627`/`UNIQUE`) trả `EmailTaken`, dummy PBKDF2 cho email lạ / mật khẩu rỗng / quá dài, ẩn `AccountLocked` khi sai mật khẩu (kể cả `Deleted`), nâng cấp hash và không lộ PII ra log |
| `TC-U-APP-02` | Application | `TokenServiceTests` | `FR-001`, `NFR-002` | Lưu `SHA-256` hash thay vì token thô, bảo toàn `TokenFamilyId`, giới hạn `CreatedByIp <= 50` ký tự, phân giải đa vai trò theo thứ tự `Id`, kiểm chứng biên `ExpiresAt`, biên `ReuseGraceSeconds` (`10s` so với `10s + 1 tick`), chống đua song song và thu hồi toàn bộ khi tài khoản `Locked`/`Deleted` |
| `TC-U-APP-03` | Application | `AdminUserServiceTests` | `FR-011`, `FR-013`, `NFR-004` | Khóa tài khoản thu hồi toàn bộ Refresh Token active + ghi `LOCK_USER`, mở khóa ghi `UNLOCK_USER`, đổi quyền áp dụng ở lượt refresh kế tiếp + ghi `UPDATE_USER_ROLES`, chặn tự khóa/tự đổi quyền và bảo vệ Admin hoạt động cuối cùng |
| `TC-U-APP-04` | Application | `AuditLogServiceTests` | `FR-013`, `NFR-004` | `AuditLogRecorder.Stage` ưu tiên `explicitActorUserId` & tuần tự hóa Kanji/tiếng Việt/Enum sạch, `AuditLogQueryService.ListAsync` lọc/phân trang/tie-break `Id` với `AsNoTracking`, chặn `Modified`/`Deleted` trên `ApplicationDbContext` và xác nhận mọi thao tác quản trị thất bại ghi `0` dòng `AuditLogs` |
| `TC-U-APP-05` | Application | `FluentValidatorsTests` | `FR-001`, `FR-011`, `FR-013` | Ràng buộc `FluentValidation` cho `RegisterRequest`, `LoginRequest`, `RefreshRequest`, `UpdateUserRolesRequest`, `UpdateUserStatusRequest` và `ListAuditLogsRequest` |
| `TC-U-INF-01` | Infrastructure | `IdentityPasswordHasherTests`, `JwtAndSecretsTests` | `FR-001`, `NFR-002`, `ADR-004` | Sinh 1.000 `RefreshTokenSecrets` duy nhất (`43` ký tự raw / `64` ký tự hex SHA-256), băm mật khẩu salt ngẫu nhiên hỗ trợ Unicode/128 ký tự, sinh/xác thực JWT `HS256` không chứa PII, sinh `jti` duy nhất và từ chối khóa Base64 lỗi |
| `TC-U-INF-02` | Infrastructure | `RefreshTokenStoreTests`, `AdminSeederTests` | `FR-001`, `FR-011`, `NFR-002` | Lưu và truy vấn `AsNoTracking` theo `TokenHash`, `TryRevokeAsync` một lần duy nhất, `RevokeAllActiveAsync` cô lập đúng người dùng mà không ghi đè mốc thu hồi cũ, và `AdminSeeder` idempotent |
| `TC-U-WEB-01` | WebApi | `AuthAndAuditControllerUnitTests` | `FR-001`, `FR-011`, `FR-013`, `NFR-002` | `CurrentUser` đọc `sub`/`NameIdentifier`/`RemoteIpAddress`, ánh xạ mã lỗi `ProblemDetails` trên `AuthController`, `MeController`, `AdminUserController` (đủ 8 mã `AdminUserError`), `AdminAuditLogController` và kiểm tra `AddInfrastructure` (`IterationCount = 210.000`, `ValidateOnStart` khóa JWT `>= 32 bytes`) |

## 3. Lệnh thực thi kiểm chứng
```powershell
dotnet test Renmei.Backend.slnx -c Release --verbosity normal
```

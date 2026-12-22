using Renmei.Application.Features.Auditing;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.Kanji;
using Renmei.Application.Features.KanjiAdmin;
using Renmei.Application.Features.Learning;
using Renmei.Application.Features.UserAdmin;
using Renmei.Domain.Enums;

namespace Renmei.Application.Tests.Features.Validation;

public sealed class FluentValidatorsTests
{
    [Theory]
    [InlineData("hocvien@renmei.vn", "StrongPass123", "Minh Anh", true)]
    [InlineData("  HocVien@Renmei.VN  ", "12345678", null, true)]
    [InlineData("", "StrongPass123", null, false)]
    [InlineData("khong-co-a-cong.vn", "StrongPass123", null, false)]
    [InlineData("co khoang trang@renmei.vn", "StrongPass123", null, false)]
    [InlineData("user@.renmei.vn", "StrongPass123", null, false)]
    [InlineData("user@renmei.vn.", "StrongPass123", null, false)]
    [InlineData("hocvien@renmei.vn", "1234567", null, false)]
    public void RegisterRequestValidator_validates_email_and_password_rules(
        string email,
        string password,
        string? displayName,
        bool expectedValid)
    {
        var validator = new RegisterRequestValidator();
        var result = validator.Validate(new RegisterRequest(email, password, displayName));

        Assert.Equal(expectedValid, result.IsValid);
    }

    [Fact]
    public void RegisterRequestValidator_rejects_displayName_longer_than_100_chars()
    {
        var validator = new RegisterRequestValidator();
        var result = validator.Validate(new RegisterRequest("user@renmei.vn", "StrongPass123", new string('a', 101)));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(RegisterRequest.DisplayName));
    }

    [Fact]
    public void Login_and_Refresh_validators_reject_empty_fields()
    {
        var loginValidator = new LoginRequestValidator();
        var loginResult = loginValidator.Validate(new LoginRequest("", ""));
        Assert.False(loginResult.IsValid);
        Assert.Contains(loginResult.Errors, e => e.PropertyName == nameof(LoginRequest.Email));
        Assert.Contains(loginResult.Errors, e => e.PropertyName == nameof(LoginRequest.Password));

        var refreshValidator = new RefreshRequestValidator();
        var refreshResult = refreshValidator.Validate(new RefreshRequest("   "));
        Assert.False(refreshResult.IsValid);
        Assert.Single(refreshResult.Errors, e => e.PropertyName == nameof(RefreshRequest.RefreshToken));
    }

    [Fact]
    public void Pagination_and_query_validators_enforce_bounds()
    {
        var kanjiValidator = new ListKanjiRequestValidator();
        var invalidKanji = kanjiValidator.Validate(new ListKanjiRequest
        {
            Page = 0,
            PageSize = 101,
            Level = 6,
            Q = new string('x', 51)
        });
        Assert.False(invalidKanji.IsValid);
        Assert.Equal(4, invalidKanji.Errors.Count);

        var adminKanjiValidator = new ListAdminKanjiRequestValidator();
        var invalidAdminKanji = adminKanjiValidator.Validate(new ListAdminKanjiRequest
        {
            Page = -1,
            PageSize = 0,
            Level = 0,
            Status = (KanjiStatus)999
        });
        Assert.False(invalidAdminKanji.IsValid);
        Assert.Equal(4, invalidAdminKanji.Errors.Count);

        var usersValidator = new ListAdminUsersRequestValidator();
        Assert.False(usersValidator.Validate(new ListAdminUsersRequest { Page = 0, PageSize = 500 }).IsValid);
        Assert.False(usersValidator.Validate(new ListAdminUsersRequest { Role = "SuperRoot" }).IsValid);
        Assert.False(usersValidator.Validate(new ListAdminUsersRequest { Q = new string('q', 101) }).IsValid);
        Assert.True(usersValidator.Validate(new ListAdminUsersRequest
        {
            Page = 1,
            PageSize = 20,
            Status = UserStatus.Locked,
            Role = "Editor",
            Q = "renmei.vn"
        }).IsValid);

        var auditValidator = new ListAuditLogsRequestValidator();
        Assert.False(auditValidator.Validate(new ListAuditLogsRequest
        {
            Page = 0,
            PageSize = 200,
            EntityType = new string('e', 101)
        }).IsValid);
    }

    [Fact]
    public void SaveKanjiRequestValidator_accepts_surrogate_pair_single_rune_and_valid_media_urls()
    {
        var validator = new SaveKanjiRequestValidator();
        // U+20BB7 '𠮷' (Tsuchiyoshi) gồm 2 char UTF-16 nhưng đúng 1 Unicode Rune hợp lệ
        var request = new SaveKanjiRequest(
            Character: "𠮷",
            JlptLevel: 1,
            StrokeCount: 6,
            Radical: "士",
            MnemonicVi: "Chữ Cát biến thể",
            MnemonicImageUrl: "/media/n1/image/20bb7.webp",
            StrokeOrderAnimationUrl: "https://cdn.renmei.app/media/n1/stroke/20bb7.mp4",
            AudioUrl: null,
            SourceId: 1,
            Readings: [new SaveReadingRequest(ReadingType.Kun, "よし", "yoshi")],
            Meanings: [new SaveMeaningRequest("vi", MeaningType.HanViet, "cát", 0)],
            ExampleWords: [new SaveExampleWordRequest("𠮷野家", "よしのや", "Yoshinoya", null)]);

        var result = validator.Validate(request);
        Assert.True(result.IsValid);

        // Chặn phiên âm không phải Hiragana/Katakana chuẩn (ví dụ chữ Latin Romaji hoặc chữ Kanji)
        var nonKanaReadingReq = request with
        {
            Readings = [new SaveReadingRequest(ReadingType.Kun, "yoshi", "yoshi")]
        };
        var nonKanaResult = validator.Validate(nonKanaReadingReq);
        Assert.False(nonKanaResult.IsValid);
        Assert.Contains(nonKanaResult.Errors, e => e.PropertyName == "Readings[0].Kana");
    }

    [Fact]
    public void SaveKanjiRequestValidator_reports_nested_child_and_media_errors_accurately()
    {
        var validator = new SaveKanjiRequestValidator();
        var request = new SaveKanjiRequest(
            Character: "学生",
            JlptLevel: 9,
            StrokeCount: 0,
            Radical: "12345",
            MnemonicVi: null,
            MnemonicImageUrl: "http://insecure.example.com/a.webp",
            StrokeOrderAnimationUrl: "//protocol-relative.example.com/b.mp4",
            AudioUrl: "javascript:alert(1)",
            SourceId: null,
            Readings: [new SaveReadingRequest(ReadingType.On, "   ", null)],
            Meanings: [new SaveMeaningRequest("jp", MeaningType.Meaning, "", 0)],
            ExampleWords: [new SaveExampleWordRequest("", "よみ", "nghĩa", null)]);

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        var props = result.Errors.Select(e => e.PropertyName).ToHashSet(StringComparer.Ordinal);
        Assert.Contains(nameof(SaveKanjiRequest.Character), props);
        Assert.Contains(nameof(SaveKanjiRequest.JlptLevel), props);
        Assert.Contains(nameof(SaveKanjiRequest.StrokeCount), props);
        Assert.Contains(nameof(SaveKanjiRequest.Radical), props);
        Assert.Contains(nameof(SaveKanjiRequest.MnemonicImageUrl), props);
        Assert.Contains(nameof(SaveKanjiRequest.StrokeOrderAnimationUrl), props);
        Assert.Contains(nameof(SaveKanjiRequest.AudioUrl), props);
        Assert.Contains("Readings[0].Kana", props);
        Assert.Contains("Meanings[0].Language", props);
        Assert.Contains("Meanings[0].Text", props);
        Assert.Contains("ExampleWords[0].Word", props);
    }

    [Fact]
    public void AdminUserValidators_enforce_non_empty_positive_roles_and_Active_or_Locked_status()
    {
        var rolesValidator = new UpdateUserRolesRequestValidator();
        Assert.False(rolesValidator.Validate(new UpdateUserRolesRequest(null)).IsValid);
        Assert.False(rolesValidator.Validate(new UpdateUserRolesRequest([])).IsValid);
        Assert.False(rolesValidator.Validate(new UpdateUserRolesRequest([1, 0])).IsValid);
        Assert.True(rolesValidator.Validate(new UpdateUserRolesRequest([1, 2])).IsValid);

        var statusValidator = new UpdateUserStatusRequestValidator();
        Assert.False(statusValidator.Validate(new UpdateUserStatusRequest(null)).IsValid);
        Assert.False(statusValidator.Validate(new UpdateUserStatusRequest(UserStatus.Deleted)).IsValid);
        Assert.True(statusValidator.Validate(new UpdateUserStatusRequest(UserStatus.Active)).IsValid);
        Assert.True(statusValidator.Validate(new UpdateUserStatusRequest(UserStatus.Locked)).IsValid);
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void ReviewValidators_enforce_non_empty_ClientEventId_rating_range_non_negative_time_and_batch_limits()
    {
        var singleValidator = new ReviewRequestValidator();
        Assert.True(singleValidator.Validate(new ReviewRequest(Guid.NewGuid(), 1, 0, null)).IsValid);
        Assert.True(singleValidator.Validate(new ReviewRequest(Guid.NewGuid(), 1, 5, 0)).IsValid);

        Assert.False(singleValidator.Validate(new ReviewRequest(Guid.Empty, 1, 4, 500)).IsValid);
        Assert.False(singleValidator.Validate(new ReviewRequest(Guid.NewGuid(), 0, 4, 500)).IsValid);
        Assert.False(singleValidator.Validate(new ReviewRequest(Guid.NewGuid(), 1, -1, 500)).IsValid);
        Assert.False(singleValidator.Validate(new ReviewRequest(Guid.NewGuid(), 1, 6, 500)).IsValid);
        Assert.False(singleValidator.Validate(new ReviewRequest(Guid.NewGuid(), 1, 4, -1)).IsValid);

        var batchValidator = new ReviewBatchRequestValidator();
        Assert.False(batchValidator.Validate(new ReviewBatchRequest(null)).IsValid);
        Assert.False(batchValidator.Validate(new ReviewBatchRequest([])).IsValid);

        var oversized = Enumerable.Range(1, ReviewBatchRequestValidator.MaxBatchSize + 1)
            .Select(i => new ReviewRequest(Guid.NewGuid(), i, 4, 500))
            .ToList();
        Assert.False(batchValidator.Validate(new ReviewBatchRequest(oversized)).IsValid);

        var nestedInvalid = new ReviewBatchRequest([new ReviewRequest(Guid.NewGuid(), 1, 4, 500), new ReviewRequest(Guid.Empty, 2, 9, -5)]);
        var nestedResult = batchValidator.Validate(nestedInvalid);
        Assert.False(nestedResult.IsValid);
        Assert.Contains(nestedResult.Errors, e => e.PropertyName == "Reviews[1].ClientEventId");
        Assert.Contains(nestedResult.Errors, e => e.PropertyName == "Reviews[1].Rating");
        Assert.Contains(nestedResult.Errors, e => e.PropertyName == "Reviews[1].TimeTakenMs");

        var startValidator = new StartLearningRequestValidator();
        Assert.True(startValidator.Validate(new StartLearningRequest(null)).IsValid);
        Assert.True(startValidator.Validate(new StartLearningRequest([])).IsValid);
        Assert.True(startValidator.Validate(new StartLearningRequest([1, 2, 3])).IsValid);
        Assert.False(startValidator.Validate(new StartLearningRequest([1, 0])).IsValid);
        Assert.False(startValidator.Validate(new StartLearningRequest([-5])).IsValid);
        Assert.False(startValidator.Validate(new StartLearningRequest(Enumerable.Range(1, StartLearningRequestValidator.MaxRequestedCards + 1).ToList())).IsValid);
    }
}

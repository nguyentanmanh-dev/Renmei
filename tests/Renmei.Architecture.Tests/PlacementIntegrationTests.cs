using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.Learning;
using Renmei.Application.Features.Placement;
using Renmei.Architecture.Tests.Support;
using Renmei.Domain.Content;
using Renmei.Domain.Enums;
using Renmei.Domain.Placement;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Persistence;

namespace Renmei.Architecture.Tests;

public sealed class PlacementIntegrationTests
{
    private static readonly DateTime SeedTimeUtc = new(2026, 12, 14, 8, 0, 0, DateTimeKind.Utc);
    private const string TestPassword = "PlacementUser#2026";

    private static HttpClient CreateBearerClient(TestWebApiHost host, string accessToken)
    {
        var client = new HttpClient { BaseAddress = host.Client.BaseAddress };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private static async Task SeedPublishedKanjiPerLevelAsync(TestWebApiHost host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var kanjiSamples = new (int Level, string Character, string HanViet)[]
        {
            (5, "日", "NHẬT"),
            (5, "本", "BẢN"),
            (4, "経", "KINH"),
            (4, "験", "NGHIỆM"),
            (3, "影", "ẢNH"),
            (3, "響", "HƯỞNG"),
            (2, "妥", "THỎA"),
            (2, "協", "HIỆP"),
            (1, "曖", "ÁI"),
            (1, "昧", "MUỘI")
        };

        foreach (var (level, character, hanViet) in kanjiSamples)
        {
            var kanji = new Kanji(character, level, 1, null, SeedTimeUtc);
            kanji.ReplaceReadings([new KanjiReading(0, ReadingType.On, "オン", "on", isPrimary: true, sortOrder: 0)]);
            kanji.ReplaceMeanings([new KanjiMeaning(0, MeaningType.HanViet, hanViet, isPrimary: true, sortOrder: 0)]);
            kanji.ReplaceExampleWords([new ExampleWord(0, character, "よみ", hanViet, 1, level, null, 0, "例文です。")]);
            typeof(Kanji).GetProperty(nameof(Kanji.Status))!.SetValue(kanji, KanjiStatus.Published);
            db.Kanji.Add(kanji);
        }

        await db.SaveChangesAsync();
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "NFR-005")]
    public async Task Placement_test_end_to_end_delivers_25_fixed_questions_returns_non_official_suggestion_and_lets_user_choose_any_level_N5_to_N1()
    {
        await using var host = await TestWebApiHost.StartAsync();
        await SeedPublishedKanjiPerLevelAsync(host);

        var learner = await host.SeedUserAsync("placement-e2e@renmei.vn", TestPassword, RoleIds.User);
        var auth = await host.LoginAsync(learner.Email, TestPassword);
        using var client = CreateBearerClient(host, auth.AccessToken);

        // 1. Bắt đầu bài Placement Test -> 201 Created, đúng 25 câu cố định (20..30 câu), không rò rỉ cờ isCorrect
        using var startRes = await client.PostAsync("/api/v1/placement-test/attempts", content: null);
        Assert.Equal(HttpStatusCode.Created, startRes.StatusCode);

        var rawJson = await startRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain("isCorrect", rawJson, StringComparison.OrdinalIgnoreCase);

        var attempt = JsonSerializer.Deserialize<PlacementAttemptDto>(rawJson, TestWebApiHost.JsonOptions);
        Assert.NotNull(attempt);
        Assert.InRange(attempt.Questions.Count, PlacementPolicy.MinFixedQuestions, PlacementPolicy.MaxFixedQuestions);
        Assert.Equal(25, attempt.Questions.Count);
        Assert.Equal([5, 4, 3, 2, 1], attempt.Questions.Select(q => q.Level).Distinct());

        // 2. Nộp bài: trả lời đúng N5, N4, N3 (15/25 câu), bỏ trống N2 & N1 -> hệ thống gợi ý N2 (2)
        Dictionary<int, int> correctOptionByQuestion;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            correctOptionByQuestion = await db.PlacementOptions
                .AsNoTracking()
                .Where(o => o.IsCorrect)
                .ToDictionaryAsync(o => o.QuestionId, o => o.Id);
        }

        var submitPayload = new PlacementSubmitRequest(
            attempt.Questions
                .Where(q => q.Level >= 3)
                .Select(q => new PlacementAnswerItemRequest(q.Id, correctOptionByQuestion[q.Id]))
                .ToList());

        using var submitRes = await client.PostAsJsonAsync(
            $"/api/v1/placement-test/attempts/{attempt.AttemptId}/submit",
            submitPayload);
        Assert.Equal(HttpStatusCode.OK, submitRes.StatusCode);

        var result = await submitRes.Content.ReadFromJsonAsync<PlacementResultDto>(TestWebApiHost.JsonOptions);
        Assert.NotNull(result);
        Assert.Equal(15, result.Score);
        Assert.Equal(25, result.Total);
        Assert.Equal(2, result.SuggestedLevel); // Gợi ý N2
        Assert.False(result.IsOfficialAssessment);
        Assert.Contains("điểm bắt đầu gợi ý", result.Note, StringComparison.OrdinalIgnoreCase);

        // 3. Xác minh GET /api/v1/me vẫn giữ CurrentLevel = null (không bị bài test ép cứng trình độ)
        var profileBeforeChoice = await client.GetFromJsonAsync<UserProfileDto>("/api/v1/me", TestWebApiHost.JsonOptions);
        Assert.NotNull(profileBeforeChoice);
        Assert.Equal(learner.Id, profileBeforeChoice.Id);
        Assert.Null(profileBeforeChoice.CurrentLevel);

        // 4. Người dùng TỰ CHỌN cấp độ bắt đầu khác với gợi ý (ví dụ chọn N3 = 3 thay vì N2 = 2, sau đó thử đủ N5..N1)
        foreach (var chosenLevel in new[] { 3, 5, 4, 2, 1 })
        {
            using var chooseRes = await client.PutAsJsonAsync("/api/v1/me/level", new ChooseLevelRequest(chosenLevel));
            Assert.Equal(HttpStatusCode.OK, chooseRes.StatusCode);

            var updatedProfile = await chooseRes.Content.ReadFromJsonAsync<UserProfileDto>(TestWebApiHost.JsonOptions);
            Assert.NotNull(updatedProfile);
            Assert.Equal(chosenLevel, updatedProfile.CurrentLevel);

            var meAfter = await client.GetFromJsonAsync<UserProfileDto>("/api/v1/me", TestWebApiHost.JsonOptions);
            Assert.Equal(chosenLevel, meAfter!.CurrentLevel);

            var todayQueue = await client.GetFromJsonAsync<DailyQueueDto>("/api/v1/queue/today", TestWebApiHost.JsonOptions);
            Assert.NotNull(todayQueue);
            Assert.Contains(todayQueue.Items, i => i.Kanji.JlptLevel == chosenLevel);
            Assert.All(todayQueue.Items, i => Assert.True(i.Kanji.JlptLevel >= chosenLevel));
        }
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "NFR-002")]
    public async Task Placement_endpoints_enforce_skip_to_N5_validation_rules_and_cross_user_isolation()
    {
        await using var host = await TestWebApiHost.StartAsync();
        await SeedPublishedKanjiPerLevelAsync(host);

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.PostAsync("/api/v1/placement-test/attempts", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.PostAsync("/api/v1/placement-test/skip", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.PutAsJsonAsync("/api/v1/me/level", new ChooseLevelRequest(5))).StatusCode);

        var userA = await host.SeedUserAsync("learner-a@renmei.vn", TestPassword, RoleIds.User);
        var userB = await host.SeedUserAsync("learner-b@renmei.vn", TestPassword, RoleIds.User);

        var authA = await host.LoginAsync(userA.Email, TestPassword);
        var authB = await host.LoginAsync(userB.Email, TestPassword);

        using var clientA = CreateBearerClient(host, authA.AccessToken);
        using var clientB = CreateBearerClient(host, authB.AccessToken);

        var startA = await (await clientA.PostAsync("/api/v1/placement-test/attempts", null))
            .Content.ReadFromJsonAsync<PlacementAttemptDto>(TestWebApiHost.JsonOptions);
        Assert.NotNull(startA);

        // User B nộp bài của User A -> 403 placement-attempt-forbidden
        using var crossSubmit = await clientB.PostAsJsonAsync(
            $"/api/v1/placement-test/attempts/{startA.AttemptId}/submit",
            new PlacementSubmitRequest([]));
        Assert.Equal(HttpStatusCode.Forbidden, crossSubmit.StatusCode);
        var forbiddenProblem = await crossSubmit.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions);
        Assert.Equal("placement-attempt-forbidden", forbiddenProblem!.Type);

        // Gửi OptionId không thuộc QuestionId -> 400 validation-error
        var q1 = startA.Questions[0];
        var q2 = startA.Questions[1];
        using var badOptionRes = await clientA.PostAsJsonAsync(
            $"/api/v1/placement-test/attempts/{startA.AttemptId}/submit",
            new PlacementSubmitRequest([new PlacementAnswerItemRequest(q1.Id, q2.Options[0].Id)]));
        Assert.Equal(HttpStatusCode.BadRequest, badOptionRes.StatusCode);

        // Chọn level ngoài biên 1..5 -> 400 ProblemDetails
        using var badLevelRes = await clientA.PutAsJsonAsync("/api/v1/me/level", new ChooseLevelRequest(6));
        Assert.Equal(HttpStatusCode.BadRequest, badLevelRes.StatusCode);

        // User A bấm "Bỏ qua / Bắt đầu từ đầu" -> CurrentLevel = 5 (N5), attempt cũ chuyển sang Abandoned
        using var skipRes = await clientA.PostAsync("/api/v1/placement-test/skip", null);
        Assert.Equal(HttpStatusCode.OK, skipRes.StatusCode);
        var skippedProfile = await skipRes.Content.ReadFromJsonAsync<UserProfileDto>(TestWebApiHost.JsonOptions);
        Assert.Equal(5, skippedProfile!.CurrentLevel);

        var n5Queue = await clientA.GetFromJsonAsync<DailyQueueDto>("/api/v1/queue/today", TestWebApiHost.JsonOptions);
        Assert.NotEmpty(n5Queue!.Items);
        Assert.All(n5Queue.Items, i => Assert.Equal(5, i.Kanji.JlptLevel));

        // Cố nộp lại attempt đã bị Abandoned sau khi Skip -> 409 placement-attempt-not-in-progress
        using var staleSubmit = await clientA.PostAsJsonAsync(
            $"/api/v1/placement-test/attempts/{startA.AttemptId}/submit",
            new PlacementSubmitRequest([]));
        Assert.Equal(HttpStatusCode.Conflict, staleSubmit.StatusCode);
        var staleProblem = await staleSubmit.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions);
        Assert.Equal("placement-attempt-not-in-progress", staleProblem!.Type);
    }
}

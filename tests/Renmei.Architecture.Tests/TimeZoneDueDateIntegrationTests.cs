using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.Learning;
using Renmei.Application.Features.Profile;
using Renmei.Architecture.Tests.Support;
using Renmei.Domain.Content;
using Renmei.Domain.Enums;
using Renmei.Domain.Learning;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Persistence;

namespace Renmei.Architecture.Tests;

public sealed class TimeZoneDueDateIntegrationTests
{
    private const string TestPassword = "TimeZoneUser#2026";

    private sealed class MutableClock(DateTimeOffset initialUtcNow) : TimeProvider
    {
        public DateTimeOffset CurrentUtcNow { get; set; } = initialUtcNow;
        public override DateTimeOffset GetUtcNow() => CurrentUtcNow;
    }

    private static HttpClient CreateBearerClient(TestWebApiHost host, string token)
    {
        var client = new HttpClient { BaseAddress = host.Client.BaseAddress };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<int> SeedPublishedN5KanjiAsync(TestWebApiHost host, string character, string hanViet)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var seedTime = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        var kanji = new Kanji(character, 5, 1, null, seedTime);
        kanji.ReplaceReadings([new KanjiReading(0, ReadingType.On, "ニチ", "nichi", isPrimary: true, sortOrder: 0)]);
        kanji.ReplaceMeanings([new KanjiMeaning(0, MeaningType.HanViet, hanViet, isPrimary: true, sortOrder: 0)]);
        kanji.ReplaceExampleWords([new ExampleWord(0, character, "ひ", hanViet, 1, 5, null, 0, "毎日勉強します。")]);
        typeof(Kanji).GetProperty(nameof(Kanji.Status))!.SetValue(kanji, KanjiStatus.Published);

        db.Kanji.Add(kanji);
        await db.SaveChangesAsync();
        return kanji.Id;
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "FR-004")]
    public async Task Identical_UTC_review_instant_persists_UTC_timestamps_while_computing_distinct_DueDates_and_DailyQueues_per_user_TimeZone()
    {
        // Đồng hồ Server: 2026-12-15T18:15:00Z
        // -> Tại Việt Nam (Asia/Ho_Chi_Minh, UTC+7): đã sang ngày mới 2026-12-16 01:15
        // -> Tại Los Angeles (America/Los_Angeles, UTC-8): vẫn là ngày 2026-12-15 10:15
        var serverUtc = new DateTimeOffset(2026, 12, 15, 18, 15, 0, TimeSpan.Zero);
        var clock = new MutableClock(serverUtc);

        await using var host = await TestWebApiHost.StartAsync(clock: clock);
        var kanjiId = await SeedPublishedN5KanjiAsync(host, "日", "NHẬT");

        // 1. Học viên Việt Nam đăng ký truyền trực tiếp timeZone = "Asia/Ho_Chi_Minh"
        using var regVnRes = await host.Client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest("vn.learner@renmei.vn", TestPassword, "Học Viên VN", "Asia/Ho_Chi_Minh"));
        Assert.Equal(HttpStatusCode.Created, regVnRes.StatusCode);

        // 2. Học viên Mỹ đăng ký mặc định UTC rồi cập nhật hồ sơ qua PATCH /api/v1/me sang "America/Los_Angeles"
        using var regUsRes = await host.Client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest("us.learner@renmei.vn", TestPassword, "US Learner"));
        Assert.Equal(HttpStatusCode.Created, regUsRes.StatusCode);

        var authVn = await host.LoginAsync("vn.learner@renmei.vn", TestPassword);
        var authUs = await host.LoginAsync("us.learner@renmei.vn", TestPassword);
        Assert.Equal("Asia/Ho_Chi_Minh", authVn.User.TimeZone);
        Assert.Equal("UTC", authUs.User.TimeZone);

        var wallUtc = DateTime.UtcNow;
        var vnBearer = host.CreateCustomAccessToken(authVn.User.Id, wallUtc.AddMinutes(-1), wallUtc.AddHours(1), RoleNames.User);
        var usBearer = host.CreateCustomAccessToken(authUs.User.Id, wallUtc.AddMinutes(-1), wallUtc.AddHours(1), RoleNames.User);

        using var clientVn = CreateBearerClient(host, vnBearer);
        using var clientUs = CreateBearerClient(host, usBearer);

        // Học viên Mỹ mở khóa thẻ khi còn ở UTC (DueDate = 2026-12-15), sau đó đổi sang America/Los_Angeles
        using var patchUsRes = await clientUs.PatchAsJsonAsync(
            "/api/v1/me",
            new UpdateProfileRequest(
                DisplayName: "US West Learner",
                DailyNewCardGoal: 15,
                TimeZone: "America/Los_Angeles",
                PreferredStudyTime: "20:30"));
        Assert.Equal(HttpStatusCode.OK, patchUsRes.StatusCode);
        var updatedUsProfile = await patchUsRes.Content.ReadFromJsonAsync<UserProfileDto>(TestWebApiHost.JsonOptions);
        Assert.NotNull(updatedUsProfile);
        Assert.Equal("America/Los_Angeles", updatedUsProfile.TimeZone);
        Assert.Equal(15, updatedUsProfile.DailyNewCardGoal);
        Assert.Equal("20:30", updatedUsProfile.PreferredStudyTime);

        // 3. Kiểm tra ngày hàng đợi hôm nay của hai học viên tại cùng thời điểm 18:15Z
        var queueVn = await clientVn.GetFromJsonAsync<DailyQueueDto>("/api/v1/queue/today", TestWebApiHost.JsonOptions);
        var queueUs = await clientUs.GetFromJsonAsync<DailyQueueDto>("/api/v1/queue/today", TestWebApiHost.JsonOptions);

        Assert.Equal(new DateOnly(2026, 12, 16), queueVn!.Date);
        Assert.Equal(new DateOnly(2026, 12, 15), queueUs!.Date);

        // 4. Cả hai cùng bấm "Nhớ" (Rating = 4) ở đúng cùng một thời điểm UTC 2026-12-15T18:15:00Z
        var vnReview = await (await clientVn.PostAsJsonAsync(
                "/api/v1/reviews",
                new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, 950)))
            .Content.ReadFromJsonAsync<ReviewResultDto>(TestWebApiHost.JsonOptions);

        var usReview = await (await clientUs.PostAsJsonAsync(
                "/api/v1/reviews",
                new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, 950)))
            .Content.ReadFromJsonAsync<ReviewResultDto>(TestWebApiHost.JsonOptions);

        // Lịch hẹn ôn kế tiếp (Interval = 1 ngày) phải tính theo ngày cục bộ từng người học
        Assert.Equal(new DateOnly(2026, 12, 17), vnReview!.NextReviewDate);
        Assert.Equal(new DateOnly(2026, 12, 16), usReview!.NextReviewDate);

        // 5. Xác minh CSDL lưu ReviewedAt và LastReviewedAt bằng đúng mốc chuẩn UTC (DateTimeKind.Utc) cho cả hai
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var expectedUtc = new DateTime(2026, 12, 15, 18, 15, 0, DateTimeKind.Utc);

            var logs = await db.ReviewLogs.AsNoTracking().ToListAsync();
            Assert.Equal(2, logs.Count);
            Assert.All(logs, log =>
            {
                Assert.Equal(DateTimeKind.Utc, log.ReviewedAt.Kind);
                Assert.Equal(expectedUtc, log.ReviewedAt);
            });

            var progresses = await db.UserKanjiProgress.AsNoTracking().ToListAsync();
            Assert.Equal(2, progresses.Count);
            Assert.All(progresses, p =>
            {
                Assert.Equal(DateTimeKind.Utc, p.LastReviewedAt!.Value.Kind);
                Assert.Equal(expectedUtc, p.LastReviewedAt);
            });
        }

        // 6. Tua đồng hồ sang 2026-12-16T08:30:00Z:
        // -> Tại Los Angeles đã sang 00:30 sáng ngày 16/12 (đến hạn thẻ của US Learner!)
        // -> Tại Việt Nam vẫn là 15:30 chiều ngày 16/12 (thẻ của VN Learner hẹn 17/12 nên CHƯA đến hạn!)
        clock.CurrentUtcNow = new DateTimeOffset(2026, 12, 16, 8, 30, 0, TimeSpan.Zero);

        var nextQueueVn = await clientVn.GetFromJsonAsync<DailyQueueDto>("/api/v1/queue/today", TestWebApiHost.JsonOptions);
        var nextQueueUs = await clientUs.GetFromJsonAsync<DailyQueueDto>("/api/v1/queue/today", TestWebApiHost.JsonOptions);

        Assert.Equal(0, nextQueueVn!.ReviewCardsCount);
        Assert.Empty(nextQueueVn.Items);

        Assert.Equal(1, nextQueueUs!.ReviewCardsCount);
        Assert.Single(nextQueueUs.Items, i => i.KanjiId == kanjiId && i.Kind == QueueItemKind.Review);
    }

    [Fact]
    [Trait("Requirement", "FR-004")]
    public async Task Invalid_TimeZone_is_rejected_with_400_BadRequest_on_Register_and_PatchMe_and_realigns_untouched_cards_when_valid()
    {
        // 2026-12-16T02:00:00Z = ngày 16/12 ở UTC nhưng vẫn là 18:00 tối ngày 15/12 ở America/Los_Angeles
        var clock = new MutableClock(new DateTimeOffset(2026, 12, 16, 2, 0, 0, TimeSpan.Zero));
        await using var host = await TestWebApiHost.StartAsync(clock: clock);
        var kanjiId = await SeedPublishedN5KanjiAsync(host, "月", "NGUYỆT");

        // Đăng ký với TimeZone không tồn tại -> 400 Bad Request
        using var badRegister = await host.Client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest("bad.tz@renmei.vn", TestPassword, "Bad TZ", "Mars/Olympus"));
        Assert.Equal(HttpStatusCode.BadRequest, badRegister.StatusCode);

        var user = await host.SeedUserAsync("traveler@renmei.vn", TestPassword, RoleIds.User);
        var wallUtc = DateTime.UtcNow;
        var travelerBearer = host.CreateCustomAccessToken(user.Id, wallUtc.AddMinutes(-1), wallUtc.AddHours(1), RoleNames.User);
        using var client = CreateBearerClient(host, travelerBearer);

        // Mở khóa thẻ mới khi còn ở UTC -> DueDate ban đầu là 2026-12-16
        var initialQueue = await client.GetFromJsonAsync<DailyQueueDto>("/api/v1/queue/today", TestWebApiHost.JsonOptions);
        Assert.Single(initialQueue!.Items, i => i.KanjiId == kanjiId && i.DueDate == new DateOnly(2026, 12, 16));

        // Cập nhật TimeZone không hợp lệ qua PATCH /api/v1/me -> 400 Bad Request
        using var badPatch = await client.PatchAsJsonAsync("/api/v1/me", new UpdateProfileRequest(TimeZone: "Invalid/Zone"));
        Assert.Equal(HttpStatusCode.BadRequest, badPatch.StatusCode);

        // Cập nhật sang America/Los_Angeles (ngày cục bộ 2026-12-15) -> thẻ mới chưa ôn tự căn chỉnh DueDate về 2026-12-15 để không bị biến mất khỏi hàng đợi hôm nay!
        using var okPatch = await client.PatchAsJsonAsync("/api/v1/me", new UpdateProfileRequest(TimeZone: "America/Los_Angeles"));
        Assert.Equal(HttpStatusCode.OK, okPatch.StatusCode);

        var realignedQueue = await client.GetFromJsonAsync<DailyQueueDto>("/api/v1/queue/today", TestWebApiHost.JsonOptions);
        Assert.Equal(new DateOnly(2026, 12, 15), realignedQueue!.Date);
        Assert.Single(realignedQueue.Items, i => i.KanjiId == kanjiId && i.DueDate == new DateOnly(2026, 12, 15));
    }
}

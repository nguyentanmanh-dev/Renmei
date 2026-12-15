using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Application.Common;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.Kanji;
using Renmei.Application.Features.Learning;
using Renmei.Application.Features.Placement;
using Renmei.Architecture.Tests.Support;
using Renmei.Domain.Content;
using Renmei.Domain.Enums;
using Renmei.Domain.Learning;
using Renmei.Domain.Placement;
using Renmei.Infrastructure.Persistence;

namespace Renmei.Architecture.Tests;

public sealed partial class ReviewFlowPostmanIntegrationTests
{
    private static readonly DateTime SeedTimeUtc = new(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc);

    [GeneratedRegex(@"\{\{([a-zA-Z0-9_]+)\}\}")]
    private static partial Regex PostmanVariableRegex();

    private static string ResolveRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Renmei.Backend.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return dir.FullName;
    }

    private static string SubstituteVariables(string template, IReadOnlyDictionary<string, string> vars)
        => PostmanVariableRegex().Replace(template, match =>
        {
            var key = match.Groups[1].Value;
            return vars.TryGetValue(key, out var val) ? val : match.Value;
        });

    private static async Task SeedPublishedN5KanjiAsync(TestWebApiHost host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var n5Kanji = new (string Character, string HanViet, string OnReading, string Romaji, string Word, string WordReading, string MeaningVi)[]
        {
            ("日", "NHẬT", "ニチ", "nichi", "日本", "にほん", "Nhật Bản"),
            ("月", "NGUYỆT", "ゲツ", "getsu", "今月", "こんげつ", "Tháng này"),
            ("火", "HỎA", "カ", "ka", "火曜日", "かようび", "Thứ Ba"),
            ("水", "THỦY", "スイ", "sui", "水曜日", "すいようび", "Thứ Tư"),
            ("木", "MỘC", "モク", "moku", "木曜日", "もくようび", "Thứ Năm")
        };

        foreach (var item in n5Kanji)
        {
            var kanji = new Kanji(item.Character, 5, 1, null, SeedTimeUtc);
            kanji.UpdateContent(
                jlptLevel: 5,
                strokeCount: 4,
                radical: item.Character,
                mnemonicVi: $"Gợi nhớ âm Hán Việt {item.HanViet}",
                imageUrl: $"/media/n5/image/{item.Character}.webp",
                animationUrl: $"/media/n5/stroke/{item.Character}.mp4",
                audioUrl: $"/media/n5/audio/{item.Character}.mp3",
                sourceId: 1,
                by: null,
                nowUtc: SeedTimeUtc);
            kanji.ReplaceReadings([new KanjiReading(0, ReadingType.On, item.OnReading, item.Romaji, isPrimary: true, sortOrder: 0)]);
            kanji.ReplaceMeanings([new KanjiMeaning(0, MeaningType.HanViet, item.HanViet, isPrimary: true, sortOrder: 0)]);
            kanji.ReplaceExampleWords([new ExampleWord(0, item.Word, item.WordReading, item.MeaningVi, 1, 5, null, 0, $"{item.Word}を勉強します。")]);
            typeof(Kanji).GetProperty(nameof(Kanji.Status))!.SetValue(kanji, KanjiStatus.Published);
            db.Kanji.Add(kanji);
        }

        await db.SaveChangesAsync();
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "FR-004")]
    [Trait("Requirement", "FR-005")]
    [Trait("Requirement", "NFR-003")]
    public void ReviewFlow_postman_collection_is_valid_v2_1_json_uses_api_v1_contains_no_secrets_and_has_tests_on_every_request()
    {
        var root = ResolveRepoRoot();
        var collectionPath = Path.Combine(root, "tests", "Postman", "Renmei.ReviewFlow.postman_collection.json");
        Assert.True(File.Exists(collectionPath));

        using var doc = JsonDocument.Parse(File.ReadAllText(collectionPath));
        var info = doc.RootElement.GetProperty("info");
        Assert.Equal(
            "https://schema.getpostman.com/json/collection/v2.1.0/collection.json",
            info.GetProperty("schema").GetString());

        var folders = doc.RootElement.GetProperty("item").EnumerateArray().ToList();
        Assert.Equal(5, folders.Count);

        var requests = folders.SelectMany(f => f.GetProperty("item").EnumerateArray()).ToList();
        Assert.Equal(21, requests.Count);

        foreach (var req in requests)
        {
            var name = req.GetProperty("name").GetString();
            Assert.False(string.IsNullOrWhiteSpace(name));

            var rawUrl = req.GetProperty("request").GetProperty("url").GetProperty("raw").GetString();
            Assert.NotNull(rawUrl);
            Assert.StartsWith("{{baseUrl}}/api/v1/", rawUrl, StringComparison.Ordinal);

            var events = req.GetProperty("event").EnumerateArray().ToList();
            var testEvent = Assert.Single(events, e => e.GetProperty("listen").GetString() == "test");
            var execLines = string.Join(
                "\n",
                testEvent.GetProperty("script").GetProperty("exec").EnumerateArray().Select(l => l.GetString()));
            Assert.Contains("pm.test(", execLines, StringComparison.Ordinal);
        }

        foreach (var variable in doc.RootElement.GetProperty("variable").EnumerateArray())
        {
            var key = variable.GetProperty("key").GetString();
            var val = variable.GetProperty("value").GetString();
            if (key is "accessToken" or "refreshToken" or "jwtSigningKey")
            {
                Assert.Equal(string.Empty, val);
            }
        }
    }

    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "FR-004")]
    [Trait("Requirement", "FR-005")]
    [Trait("Requirement", "NFR-002")]
    [Trait("Requirement", "NFR-003")]
    [Trait("Requirement", "NFR-005")]
    public async Task ReviewFlow_postman_collection_executes_all_21_requests_end_to_end_against_live_WebApi_host()
    {
        await using var host = await TestWebApiHost.StartAsync();
        await SeedPublishedN5KanjiAsync(host);

        var root = ResolveRepoRoot();
        var collectionPath = Path.Combine(root, "tests", "Postman", "Renmei.ReviewFlow.postman_collection.json");
        var envPath = Path.Combine(root, "tests", "Postman", "Renmei.Local.postman_environment.json");

        using var collectionDoc = JsonDocument.Parse(File.ReadAllText(collectionPath));
        using var envDoc = JsonDocument.Parse(File.ReadAllText(envPath));

        var vars = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var v in collectionDoc.RootElement.GetProperty("variable").EnumerateArray())
        {
            vars[v.GetProperty("key").GetString()!] = v.GetProperty("value").GetString() ?? string.Empty;
        }

        foreach (var v in envDoc.RootElement.GetProperty("values").EnumerateArray())
        {
            if (v.GetProperty("enabled").GetBoolean())
            {
                var key = v.GetProperty("key").GetString()!;
                var val = v.GetProperty("value").GetString() ?? string.Empty;
                if (!string.IsNullOrEmpty(val))
                {
                    vars[key] = val;
                }
            }
        }

        // Khởi tạo biến động tương đương Pre-request Script của TC-REV-01 và gán baseUrl thật của TestWebApiHost
        var runId = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-e2e";
        vars["baseUrl"] = host.Client.BaseAddress!.ToString().TrimEnd('/');
        vars["runId"] = runId;
        vars["learnerEmail"] = $"postman.review.{runId}@renmei.vn";
        vars["reviewEventId1"] = Guid.NewGuid().ToString();
        vars["reviewEventId2"] = Guid.NewGuid().ToString();
        vars["reviewEventId3"] = Guid.NewGuid().ToString();
        vars["batchRecoveryEventId3"] = Guid.NewGuid().ToString();
        vars["batchGraduateEventId1"] = Guid.NewGuid().ToString();
        vars["invalidRatingEventId"] = Guid.NewGuid().ToString();
        vars["missingKanjiEventId"] = Guid.NewGuid().ToString();

        var requests = collectionDoc.RootElement
            .GetProperty("item")
            .EnumerateArray()
            .SelectMany(folder => folder.GetProperty("item").EnumerateArray())
            .ToList();

        Assert.Equal(21, requests.Count);

        foreach (var item in requests)
        {
            var name = item.GetProperty("name").GetString()!;
            var reqElement = item.GetProperty("request");
            var method = new HttpMethod(reqElement.GetProperty("method").GetString()!);
            var rawUrl = SubstituteVariables(reqElement.GetProperty("url").GetProperty("raw").GetString()!, vars);

            // Chốt chặn không còn placeholder {{...}} nào bị sót trước khi bắn HTTP
            Assert.DoesNotMatch(@"\{\{[a-zA-Z0-9_]+\}\}", rawUrl);

            using var httpReq = new HttpRequestMessage(method, rawUrl);

            if (reqElement.TryGetProperty("auth", out var authElement)
                && authElement.GetProperty("type").GetString() == "bearer")
            {
                var bearerEntry = authElement.GetProperty("bearer").EnumerateArray().First();
                var tokenVal = SubstituteVariables(bearerEntry.GetProperty("value").GetString()!, vars);
                Assert.False(string.IsNullOrWhiteSpace(tokenVal));
                httpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenVal);
            }

            if (reqElement.TryGetProperty("body", out var bodyElement)
                && bodyElement.GetProperty("mode").GetString() == "raw")
            {
                var rawBody = SubstituteVariables(bodyElement.GetProperty("raw").GetString()!, vars);
                Assert.DoesNotMatch(@"\{\{[a-zA-Z0-9_]+\}\}", rawBody);
                httpReq.Content = new StringContent(rawBody, Encoding.UTF8, "application/json");
            }

            using var resp = await host.Client.SendAsync(httpReq);
            var respBody = await resp.Content.ReadAsStringAsync();

            // Thực thi kiểm chứng & trích xuất biến theo đúng từng bước TC-REV-01..TC-REV-21
            var tcCode = name.Split(':')[0];
            switch (tcCode)
            {
                case "TC-REV-01":
                {
                    Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
                    using var json = JsonDocument.Parse(respBody);
                    vars["userId"] = json.RootElement.GetProperty("id").GetGuid().ToString();
                    Assert.Equal("Created", json.RootElement.GetProperty("status").GetString());
                    break;
                }
                case "TC-REV-02":
                {
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    var auth = JsonSerializer.Deserialize<AuthResponseDto>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.Null(auth.User.CurrentLevel);
                    vars["accessToken"] = auth.AccessToken;
                    vars["refreshToken"] = auth.RefreshToken;
                    break;
                }
                case "TC-REV-03":
                {
                    Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
                    Assert.DoesNotContain("isCorrect", respBody, StringComparison.OrdinalIgnoreCase);
                    var attempt = JsonSerializer.Deserialize<PlacementAttemptDto>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.InRange(attempt.Questions.Count, PlacementPolicy.MinFixedQuestions, PlacementPolicy.MaxFixedQuestions);
                    vars["placementAttemptId"] = attempt.AttemptId.ToString();
                    var sampleAnswers = attempt.Questions
                        .Take(5)
                        .Select(q => new { questionId = q.Id, optionId = q.Options[0].Id })
                        .ToList();
                    vars["placementAnswersJson"] = JsonSerializer.Serialize(sampleAnswers);
                    break;
                }
                case "TC-REV-04":
                {
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    var placementResult = JsonSerializer.Deserialize<PlacementResultDto>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.False(placementResult.IsOfficialAssessment);
                    Assert.InRange(placementResult.SuggestedLevel, 1, 5);
                    vars["suggestedLevel"] = placementResult.SuggestedLevel.ToString();
                    break;
                }
                case "TC-REV-05":
                {
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    var page = JsonSerializer.Deserialize<PagedResult<KanjiSummaryDto>>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.True(page.Items.Count >= 3);
                    vars["kanjiId1"] = page.Items[0].Id.ToString();
                    vars["kanjiId2"] = page.Items[1].Id.ToString();
                    vars["kanjiId3"] = page.Items[2].Id.ToString();
                    break;
                }
                case "TC-REV-06":
                {
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    var detail = JsonSerializer.Deserialize<KanjiDetailDto>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.Equal(KanjiProgressState.New, detail.State);
                    break;
                }
                case "TC-REV-07":
                {
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    var startedQueue = JsonSerializer.Deserialize<DailyQueueDto>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.Equal(3, startedQueue.NewCardsCount);
                    Assert.Equal(0, startedQueue.ReviewCardsCount);
                    Assert.All(startedQueue.Items, i => Assert.Equal(QueueItemKind.New, i.Kind));
                    vars["queueDate"] = startedQueue.Date.ToString("yyyy-MM-dd");
                    break;
                }
                case "TC-REV-08":
                {
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    var profile = JsonSerializer.Deserialize<UserProfileDto>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.Equal(5, profile.CurrentLevel);
                    break;
                }
                case "TC-REV-09":
                {
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    var queue = JsonSerializer.Deserialize<DailyQueueDto>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.True(queue.NewCardsCount >= 3);
                    Assert.Equal(0, queue.CompletedToday);
                    vars["queueDate"] = queue.Date.ToString("yyyy-MM-dd");
                    break;
                }
                case "TC-REV-10":
                {
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    var r1 = JsonSerializer.Deserialize<ReviewResultDto>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.Equal(KanjiProgressState.Learning, r1.State);
                    Assert.Equal(1, r1.IntervalDays);
                    Assert.Equal(2.5, r1.EaseFactor);
                    Assert.False(r1.Duplicate);
                    vars["expectedNextReviewDate1"] = r1.NextReviewDate.ToString("yyyy-MM-dd");
                    break;
                }
                case "TC-REV-11":
                {
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    var r2 = JsonSerializer.Deserialize<ReviewResultDto>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.Equal(KanjiProgressState.Learning, r2.State);
                    Assert.Equal(2.6, r2.EaseFactor, precision: 3);
                    Assert.False(r2.Duplicate);
                    break;
                }
                case "TC-REV-12":
                {
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    var r3 = JsonSerializer.Deserialize<ReviewResultDto>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.Equal(KanjiProgressState.Learning, r3.State);
                    Assert.Equal(vars["queueDate"], r3.NextReviewDate.ToString("yyyy-MM-dd"));
                    Assert.True(r3.RemainingReview >= 1);
                    break;
                }
                case "TC-REV-13":
                {
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    var qAfter = JsonSerializer.Deserialize<DailyQueueDto>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.Equal(3, qAfter.CompletedToday);
                    Assert.Equal(1, qAfter.ReviewCardsCount);
                    Assert.Equal(int.Parse(vars["kanjiId3"]), qAfter.Items[0].KanjiId);
                    Assert.Equal(QueueItemKind.Overdue, qAfter.Items[0].Kind);
                    break;
                }
                case "TC-REV-14":
                {
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    var detailAfter = JsonSerializer.Deserialize<KanjiDetailDto>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.Equal(KanjiProgressState.Learning, detailAfter.State);
                    break;
                }
                case "TC-REV-15":
                {
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    var dup = JsonSerializer.Deserialize<ReviewResultDto>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.True(dup.Duplicate);
                    Assert.Equal(1, dup.IntervalDays);
                    Assert.Equal(vars["expectedNextReviewDate1"], dup.NextReviewDate.ToString("yyyy-MM-dd"));
                    break;
                }
                case "TC-REV-16":
                {
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    var batch = JsonSerializer.Deserialize<ReviewBatchResultDto>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.Equal(3, batch.Results.Count);
                    Assert.True(batch.Results[0].Duplicate);
                    Assert.False(batch.Results[1].Duplicate);
                    Assert.Equal(KanjiProgressState.Learning, batch.Results[1].State);
                    Assert.Equal(1, batch.Results[1].IntervalDays);
                    Assert.False(batch.Results[2].Duplicate);
                    Assert.Equal(KanjiProgressState.Review, batch.Results[2].State);
                    Assert.Equal(6, batch.Results[2].IntervalDays);
                    Assert.Equal(0, batch.Results[2].RemainingReview);
                    break;
                }
                case "TC-REV-17":
                {
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    var cleanQueue = JsonSerializer.Deserialize<DailyQueueDto>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.Equal(0, cleanQueue.ReviewCardsCount);
                    Assert.DoesNotContain(cleanQueue.Items, i => i.KanjiId == int.Parse(vars["kanjiId3"]));
                    break;
                }
                case "TC-REV-18":
                {
                    Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
                    var conflict = JsonSerializer.Deserialize<ProblemDetails>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.Equal("review-client-event-conflict", conflict.Type);
                    break;
                }
                case "TC-REV-19":
                {
                    Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
                    break;
                }
                case "TC-REV-20":
                {
                    Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
                    var notFound = JsonSerializer.Deserialize<ProblemDetails>(respBody, TestWebApiHost.JsonOptions)!;
                    Assert.Equal("kanji-not-found", notFound.Type);
                    break;
                }
                case "TC-REV-21":
                {
                    Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
                    break;
                }
                default:
                    throw new InvalidOperationException($"Unexpected Postman request code: {tcCode}");
            }
        }

        // Xác minh trạng thái bền vững trong CSDL sau khi chạy xong toàn bộ 21 request Postman
        using var verifyScope = host.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var learnerGuid = Guid.Parse(vars["userId"]);

        var savedUser = await verifyDb.Users.AsNoTracking().SingleAsync(u => u.Id == learnerGuid);
        Assert.Equal(5, savedUser.CurrentLevel);

        var savedAttempt = await verifyDb.PlacementAttempts
            .AsNoTracking()
            .Include(a => a.Answers)
            .SingleAsync(a => a.UserId == learnerGuid);
        Assert.Equal(PlacementAttemptStatus.Completed, savedAttempt.Status);
        Assert.Equal(25, savedAttempt.Answers.Count);

        // Dù gửi retry (TC-REV-15), batch kèm bản tin trùng (TC-REV-16), xung đột (TC-REV-18) và lỗi validation (TC-REV-19),
        // bảng bất biến ReviewLogs chỉ ghi đúng 5 dòng thực tế (2 lần Nhớ liên tiếp cho thẻ #1 -> Review 6 ngày, 1 cho thẻ #2, 2 cho thẻ #3: Quên -> Khó).
        var savedLogs = await verifyDb.ReviewLogs
            .AsNoTracking()
            .Where(r => r.UserId == learnerGuid)
            .ToListAsync();
        Assert.Equal(5, savedLogs.Count);

        var kanji1Id = int.Parse(vars["kanjiId1"]);
        var kanji2Id = int.Parse(vars["kanjiId2"]);
        var kanji3Id = int.Parse(vars["kanjiId3"]);
        var reviewedKanjiIds = new[] { kanji1Id, kanji2Id, kanji3Id };

        var progressByKanji = await verifyDb.UserKanjiProgress
            .AsNoTracking()
            .Where(p => p.UserId == learnerGuid && reviewedKanjiIds.Contains(p.KanjiId))
            .ToDictionaryAsync(p => p.KanjiId);

        Assert.Equal(3, progressByKanji.Count);
        Assert.Equal(KanjiProgressState.Review, progressByKanji[kanji1Id].State);
        Assert.Equal(6, progressByKanji[kanji1Id].IntervalDays);
        Assert.Equal(KanjiProgressState.Learning, progressByKanji[kanji2Id].State);
        Assert.Equal(1, progressByKanji[kanji2Id].IntervalDays);
        Assert.Equal(KanjiProgressState.Learning, progressByKanji[kanji3Id].State);
        Assert.Equal(1, progressByKanji[kanji3Id].IntervalDays);
    }
}

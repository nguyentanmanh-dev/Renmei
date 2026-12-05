using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.KanjiAdmin;
using Renmei.Architecture.Tests.Support;
using Renmei.Domain.Enums;
using Renmei.Domain.Exceptions;
using Renmei.Domain.Users;
using Renmei.WebApi.ErrorHandling;
using Renmei.WebApi.Logging;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Renmei.Architecture.Tests;

public sealed class ValidationAndExceptionHandlingTests
{
    private sealed class InMemoryLogSink : ILogEventSink
    {
        private readonly ConcurrentQueue<LogEvent> _events = new();
        public IReadOnlyList<LogEvent> Events => _events.ToArray();
        public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);
    }

    [Fact]
    public void Domain_remains_free_of_FluentValidation_while_all_Application_validators_are_sealed()
    {
        var domainRefs = typeof(Renmei.Domain.AssemblyMarker).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(domainRefs, r => r.Name?.StartsWith("FluentValidation", StringComparison.OrdinalIgnoreCase) == true);

        var validatorTypes = typeof(Renmei.Application.DependencyInjection).Assembly
            .GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.GetInterfaces().Any(i => i == typeof(IValidator)))
            .ToList();

        Assert.NotEmpty(validatorTypes);
        Assert.All(validatorTypes, t => Assert.True(t.IsSealed, $"{t.FullName} should be sealed."));
    }

    [Theory]
    [InlineData("Email", "email")]
    [InlineData("RefreshToken", "refreshToken")]
    [InlineData("Readings[0].Kana", "readings[0].kana")]
    [InlineData("ExampleWords[2].MeaningVi", "exampleWords[2].meaningVi")]
    [InlineData("$.jlptLevel", "jlptLevel")]
    [InlineData("$", "request")]
    [InlineData("", "request")]
    [InlineData(null, "request")]
    public void ProblemDetailsHelper_normalizes_property_paths_to_camelCase(string? raw, string expected)
    {
        Assert.Equal(expected, ProblemDetailsHelper.ToCamelCasePropertyPath(raw));
    }

    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "NFR-002")]
    public async Task FluentValidation_filter_and_model_binding_return_ProblemDetails_with_camelCase_errors_and_correlationId()
    {
        var sink = new InMemoryLogSink();
        const string leakedPassword = "Short1!";
        const string badEmail = "not-a-valid-email";

        await using (var host = await TestWebApiHost.StartAsync(sink))
        {
            const string adminPass = "StrongPassword#2026";
            await host.SeedUserAsync("admin@renmei.vn", adminPass, RoleIds.Admin);
            var learner = await host.SeedUserAsync("learner@renmei.vn", adminPass, RoleIds.User);
            var adminAuth = await host.LoginAsync("admin@renmei.vn", adminPass);

            // 1. Register với email sai định dạng + mật khẩu ngắn (< 8 ký tự)
            var registerReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
            {
                Content = JsonContent.Create(new RegisterRequest(badEmail, leakedPassword, "Test"))
            };
            registerReq.Headers.Add(CorrelationIdMiddleware.HeaderName, "corr-val-register-01");

            var registerResp = await host.Client.SendAsync(registerReq);
            Assert.Equal(HttpStatusCode.BadRequest, registerResp.StatusCode);
            Assert.Equal("application/problem+json", registerResp.Content.Headers.ContentType?.MediaType);

            using (var doc = JsonDocument.Parse(await registerResp.Content.ReadAsStringAsync()))
            {
                var root = doc.RootElement;
                Assert.Equal(400, root.GetProperty("status").GetInt32());
                Assert.Equal(ProblemDetailsHelper.ValidationErrorType, root.GetProperty("type").GetString());
                Assert.Equal("/api/v1/auth/register", root.GetProperty("instance").GetString());
                Assert.Equal("corr-val-register-01", root.GetProperty("correlationId").GetString());

                var errors = root.GetProperty("errors");
                Assert.True(errors.TryGetProperty("email", out _));
                Assert.True(errors.TryGetProperty("password", out _));
            }

            // 2. Admin Kanji: gom đồng thời toàn bộ lỗi cha + con + URL không an toàn trong 1 phản hồi duy nhất
            var badKanji = new SaveKanjiRequest(
                Character: "学生",
                JlptLevel: 9,
                StrokeCount: 0,
                Radical: "12345",
                MnemonicVi: null,
                MnemonicImageUrl: "http://insecure.example.com/a.webp",
                StrokeOrderAnimationUrl: null,
                AudioUrl: null,
                SourceId: null,
                Readings: [new SaveReadingRequest(ReadingType.On, "", null)],
                Meanings: [new SaveMeaningRequest("fr", MeaningType.HanViet, "", 0)],
                ExampleWords: null);

            var kanjiResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
                HttpMethod.Post,
                "/api/v1/admin/kanji",
                adminAuth.AccessToken,
                JsonContent.Create(badKanji)));
            Assert.Equal(HttpStatusCode.BadRequest, kanjiResp.StatusCode);
            Assert.Equal("application/problem+json", kanjiResp.Content.Headers.ContentType?.MediaType);

            using (var doc = JsonDocument.Parse(await kanjiResp.Content.ReadAsStringAsync()))
            {
                var errors = doc.RootElement.GetProperty("errors");
                Assert.True(errors.TryGetProperty("character", out _));
                Assert.True(errors.TryGetProperty("jlptLevel", out _));
                Assert.True(errors.TryGetProperty("strokeCount", out _));
                Assert.True(errors.TryGetProperty("radical", out _));
                Assert.True(errors.TryGetProperty("mnemonicImageUrl", out _));
                Assert.True(errors.TryGetProperty("readings[0].kana", out _));
                Assert.True(errors.TryGetProperty("meanings[0].language", out _));
                Assert.True(errors.TryGetProperty("meanings[0].text", out _));
            }

            // 3. Admin Users: PATCH status = Deleted bị chặn ngay tại tầng FluentValidation với 400 ProblemDetails
            var badStatusResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
                HttpMethod.Patch,
                $"/api/v1/admin/users/{learner.Id}/status",
                adminAuth.AccessToken,
                JsonContent.Create(new { status = "Deleted" })));
            Assert.Equal(HttpStatusCode.BadRequest, badStatusResp.StatusCode);
            using (var doc = JsonDocument.Parse(await badStatusResp.Content.ReadAsStringAsync()))
            {
                Assert.True(doc.RootElement.GetProperty("errors").TryGetProperty("status", out _));
            }

            // 4. Malformed JSON và body = null đều trả chuẩn ValidationProblemDetails (application/problem+json)
            var malformedReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
            {
                Content = new StringContent("{ \"email\": ", Encoding.UTF8, "application/json")
            };
            malformedReq.Headers.Add(CorrelationIdMiddleware.HeaderName, "corr-malformed-json");
            var malformedResp = await host.Client.SendAsync(malformedReq);
            Assert.Equal(HttpStatusCode.BadRequest, malformedResp.StatusCode);
            Assert.Equal("application/problem+json", malformedResp.Content.Headers.ContentType?.MediaType);
            using (var doc = JsonDocument.Parse(await malformedResp.Content.ReadAsStringAsync()))
            {
                Assert.Equal(ProblemDetailsHelper.ValidationErrorType, doc.RootElement.GetProperty("type").GetString());
                Assert.Equal("corr-malformed-json", doc.RootElement.GetProperty("correlationId").GetString());
                Assert.Equal(JsonValueKind.Object, doc.RootElement.GetProperty("errors").ValueKind);
            }

            var nullBodyReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
            {
                Content = new StringContent("null", Encoding.UTF8, "application/json")
            };
            var nullBodyResp = await host.Client.SendAsync(nullBodyReq);
            Assert.Equal(HttpStatusCode.BadRequest, nullBodyResp.StatusCode);
            Assert.Equal("application/problem+json", nullBodyResp.Content.Headers.ContentType?.MediaType);
        }

        // Đảm bảo mật khẩu/email lỗi không bao giờ bị ghi ra Serilog
        var formatter = new RenderedCompactJsonFormatter();
        foreach (var evt in sink.Events)
        {
            using var sw = new StringWriter();
            formatter.Format(evt, sw);
            var line = sw.ToString();
            Assert.DoesNotContain(leakedPassword, line, StringComparison.Ordinal);
            Assert.DoesNotContain(badEmail, line, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    [Trait("Requirement", "NFR-002")]
    public async Task GlobalExceptionHandler_maps_Validation_Domain_Concurrency_NotFound_Unauthorized_and_500_to_safe_ProblemDetails()
    {
        var sink = new InMemoryLogSink();
        const string sensitiveInternalDetail = "SqlConnection Password=UltraSecretDbPass#2026 timed out";
        const string sensitiveAttemptedValue = "SensitiveTokenValueShouldNeverAppear";

        await using (var host = await TestWebApiHost.StartAsync(
            sink,
            configureEndpoints: endpoints =>
            {
                endpoints.MapGet("/test-errors/validation", string () =>
                    throw new ValidationException([
                        new ValidationFailure("DailyNewCardGoal", "DailyNewCardGoal must be between 1 and 100.", sensitiveAttemptedValue)
                    ]));

                endpoints.MapGet("/test-errors/domain-conflict", string () =>
                    throw new DomainException("kanji-invalid-status-transition", "Kanji in status Draft cannot be published."));

                endpoints.MapGet("/test-errors/domain-bad-request", string () =>
                    throw new DomainException("kanji-incomplete-content", "Kanji requires at least one reading."));

                endpoints.MapGet("/test-errors/domain-not-found", string () =>
                    throw new DomainException("deck-not-found", "Deck does not exist."));

                endpoints.MapGet("/test-errors/concurrency", string () =>
                    throw new DbUpdateConcurrencyException("Simulated rowversion conflict."));

                endpoints.MapGet("/test-errors/not-found", string () =>
                    throw new KeyNotFoundException("Internal key details"));

                endpoints.MapGet("/test-errors/unauthorized", string () =>
                    throw new UnauthorizedAccessException("Internal auth details"));

                endpoints.MapGet("/test-errors/unhandled", string () =>
                    throw new InvalidOperationException(sensitiveInternalDetail));
            },
            environmentName: "Production"))
        {
            // 1. FluentValidation.ValidationException -> 400 ValidationProblemDetails (không rò rỉ AttemptedValue)
            var valReq = new HttpRequestMessage(HttpMethod.Get, "/test-errors/validation");
            valReq.Headers.Add(CorrelationIdMiddleware.HeaderName, "corr-ex-val");
            var valResp = await host.Client.SendAsync(valReq);
            Assert.Equal(HttpStatusCode.BadRequest, valResp.StatusCode);
            Assert.Equal("application/problem+json", valResp.Content.Headers.ContentType?.MediaType);
            var valRaw = await valResp.Content.ReadAsStringAsync();
            Assert.DoesNotContain(sensitiveAttemptedValue, valRaw, StringComparison.Ordinal);
            using (var doc = JsonDocument.Parse(valRaw))
            {
                Assert.Equal(400, doc.RootElement.GetProperty("status").GetInt32());
                Assert.Equal("validation-error", doc.RootElement.GetProperty("type").GetString());
                Assert.Equal("corr-ex-val", doc.RootElement.GetProperty("correlationId").GetString());
                Assert.True(doc.RootElement.GetProperty("errors").TryGetProperty("dailyNewCardGoal", out _));
            }

            // 2. DomainException -> 409 / 400 / 404 theo mã nghiệp vụ
            var domConflictResp = await host.Client.GetAsync("/test-errors/domain-conflict");
            Assert.Equal(HttpStatusCode.Conflict, domConflictResp.StatusCode);
            using (var doc = JsonDocument.Parse(await domConflictResp.Content.ReadAsStringAsync()))
            {
                Assert.Equal("kanji-invalid-status-transition", doc.RootElement.GetProperty("type").GetString());
                Assert.Equal("Kanji in status Draft cannot be published.", doc.RootElement.GetProperty("detail").GetString());
            }

            var domBadReqResp = await host.Client.GetAsync("/test-errors/domain-bad-request");
            Assert.Equal(HttpStatusCode.BadRequest, domBadReqResp.StatusCode);
            using (var doc = JsonDocument.Parse(await domBadReqResp.Content.ReadAsStringAsync()))
            {
                Assert.Equal("kanji-incomplete-content", doc.RootElement.GetProperty("type").GetString());
            }

            var domNotFoundResp = await host.Client.GetAsync("/test-errors/domain-not-found");
            Assert.Equal(HttpStatusCode.NotFound, domNotFoundResp.StatusCode);
            using (var doc = JsonDocument.Parse(await domNotFoundResp.Content.ReadAsStringAsync()))
            {
                Assert.Equal("deck-not-found", doc.RootElement.GetProperty("type").GetString());
            }

            // 3. DbUpdateConcurrencyException -> 412 Precondition Failed
            var concResp = await host.Client.GetAsync("/test-errors/concurrency");
            Assert.Equal(HttpStatusCode.PreconditionFailed, concResp.StatusCode);
            using (var doc = JsonDocument.Parse(await concResp.Content.ReadAsStringAsync()))
            {
                Assert.Equal(412, doc.RootElement.GetProperty("status").GetInt32());
                Assert.Equal("precondition-failed", doc.RootElement.GetProperty("type").GetString());
            }

            // 4. KeyNotFoundException -> 404, UnauthorizedAccessException -> 401 (ẩn message nội bộ)
            var nfResp = await host.Client.GetAsync("/test-errors/not-found");
            Assert.Equal(HttpStatusCode.NotFound, nfResp.StatusCode);
            Assert.DoesNotContain("Internal key details", await nfResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            var unauthResp = await host.Client.GetAsync("/test-errors/unauthorized");
            Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);
            Assert.DoesNotContain("Internal auth details", await unauthResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            // 5. Unhandled Exception (Production) -> 500 ProblemDetails ẩn toàn bộ chuỗi bí mật & stack trace
            var errReq = new HttpRequestMessage(HttpMethod.Get, "/test-errors/unhandled");
            errReq.Headers.Add(CorrelationIdMiddleware.HeaderName, "corr-ex-500");
            var errResp = await host.Client.SendAsync(errReq);
            Assert.Equal(HttpStatusCode.InternalServerError, errResp.StatusCode);
            Assert.Equal("application/problem+json", errResp.Content.Headers.ContentType?.MediaType);
            var errRaw = await errResp.Content.ReadAsStringAsync();

            Assert.DoesNotContain(sensitiveInternalDetail, errRaw, StringComparison.Ordinal);
            Assert.DoesNotContain("UltraSecretDbPass", errRaw, StringComparison.Ordinal);
            Assert.DoesNotContain("InvalidOperationException", errRaw, StringComparison.Ordinal);

            using (var doc = JsonDocument.Parse(errRaw))
            {
                Assert.Equal(500, doc.RootElement.GetProperty("status").GetInt32());
                Assert.Equal("internal-server-error", doc.RootElement.GetProperty("type").GetString());
                Assert.Equal("An unexpected error occurred.", doc.RootElement.GetProperty("title").GetString());
                Assert.Equal("/test-errors/unhandled", doc.RootElement.GetProperty("instance").GetString());
                Assert.Equal("corr-ex-500", doc.RootElement.GetProperty("correlationId").GetString());
            }
        }

        // GlobalExceptionHandler phải ghi nhận lỗi 500 ở mức Error kèm CorrelationId
        Assert.Contains(sink.Events, e =>
            e.Level == LogEventLevel.Error
            && e.Exception is InvalidOperationException
            && e.Properties.TryGetValue("CorrelationId", out var cid)
            && cid is ScalarValue { Value: "corr-ex-500" });
    }
}

using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Renmei.AdminWeb.Kanji;
using Renmei.AdminWeb.Users;

namespace Renmei.AdminWeb.Tests.Kanji;

public sealed class AdminKanjiClientAndStateTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed class RecordingHttpHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri? Uri, string? IfMatch, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            var ifMatch = request.Headers.TryGetValues("If-Match", out var values)
                ? string.Join(",", values)
                : null;
            Requests.Add((request.Method, request.RequestUri, ifMatch, body));
            return responder(request);
        }
    }

    private sealed class SingleClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
            => new(handler, disposeHandler: false)
            {
                BaseAddress = new Uri("http://localhost:5000/")
            };
    }

    private sealed class FakeAdminKanjiClient : IAdminKanjiClient
    {
        public List<AdminKanjiQuery> Queries { get; } = [];
        public List<ApiSaveKanjiRequest> Creates { get; } = [];
        public List<(int KanjiId, string ETag, ApiSaveKanjiRequest Request)> Updates { get; } = [];
        public List<(int KanjiId, string ETag)> SubmitReviews { get; } = [];
        public List<(int KanjiId, string ETag, string? Reason)> ReturnDrafts { get; } = [];
        public List<(int KanjiId, string ETag)> Publishes { get; } = [];
        public List<(int KanjiId, string ETag)> Archives { get; } = [];
        public List<(int KanjiId, int Version, string ETag, string? Reason)> Rollbacks { get; } = [];

        public AdminKanjiQuery? LastQuery => Queries.Count == 0 ? null : Queries[^1];

        public Func<AdminKanjiQuery, AdminKanjiOperationResult<AdminPagedKanjiDto>> OnList { get; set; } =
            q => AdminKanjiOperationResult<AdminPagedKanjiDto>.Success(
                new AdminPagedKanjiDto([], q.Page, q.PageSize, 0, 0));

        public Func<int, AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> OnGetDetail { get; set; } =
            _ => AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.NotFound, "Not found", "kanji-not-found");

        public Func<ApiSaveKanjiRequest, AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> OnCreate { get; set; } =
            _ => AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ApiUnavailable, "Not configured", "not-configured");

        public Func<int, string, ApiSaveKanjiRequest, AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> OnUpdate { get; set; } =
            (_, _, _) => AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ApiUnavailable, "Not configured", "not-configured");

        public Func<int, string, AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> OnSubmitReview { get; set; } =
            (_, _) => AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ApiUnavailable, "Not configured", "not-configured");

        public Func<int, string, string?, AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> OnReturnDraft { get; set; } =
            (_, _, _) => AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ApiUnavailable, "Not configured", "not-configured");

        public Func<int, string, AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> OnPublish { get; set; } =
            (_, _) => AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ApiUnavailable, "Not configured", "not-configured");

        public Func<int, string, AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> OnArchive { get; set; } =
            (_, _) => AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ApiUnavailable, "Not configured", "not-configured");

        public Func<int, AdminKanjiOperationResult<IReadOnlyList<AdminKanjiRevisionItemDto>>> OnListRevisions { get; set; } =
            _ => AdminKanjiOperationResult<IReadOnlyList<AdminKanjiRevisionItemDto>>.Success([]);

        public Func<int, int, string, string?, AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> OnRollback { get; set; } =
            (_, _, _, _) => AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.RevisionNotFound, "Not found", "kanji-revision-not-found");

        public Task<AdminKanjiOperationResult<AdminPagedKanjiDto>> ListKanjiAsync(
            AdminKanjiQuery query,
            CancellationToken ct = default)
        {
            Queries.Add(query);
            return Task.FromResult(OnList(query));
        }

        public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> GetKanjiDetailAsync(
            int id,
            CancellationToken ct = default)
            => Task.FromResult(OnGetDetail(id));

        public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> CreateKanjiAsync(
            ApiSaveKanjiRequest request,
            CancellationToken ct = default)
        {
            Creates.Add(request);
            return Task.FromResult(OnCreate(request));
        }

        public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> UpdateKanjiAsync(
            int id,
            string eTag,
            ApiSaveKanjiRequest request,
            CancellationToken ct = default)
        {
            Updates.Add((id, eTag, request));
            return Task.FromResult(OnUpdate(id, eTag, request));
        }

        public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> SubmitReviewAsync(
            int id,
            string eTag,
            CancellationToken ct = default)
        {
            SubmitReviews.Add((id, eTag));
            return Task.FromResult(OnSubmitReview(id, eTag));
        }

        public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> ReturnToDraftAsync(
            int id,
            string eTag,
            string? reason = null,
            CancellationToken ct = default)
        {
            ReturnDrafts.Add((id, eTag, reason));
            return Task.FromResult(OnReturnDraft(id, eTag, reason));
        }

        public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> PublishKanjiAsync(
            int id,
            string eTag,
            CancellationToken ct = default)
        {
            Publishes.Add((id, eTag));
            return Task.FromResult(OnPublish(id, eTag));
        }

        public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> ArchiveKanjiAsync(
            int id,
            string eTag,
            CancellationToken ct = default)
        {
            Archives.Add((id, eTag));
            return Task.FromResult(OnArchive(id, eTag));
        }

        public Task<AdminKanjiOperationResult<IReadOnlyList<AdminKanjiRevisionItemDto>>> ListRevisionsAsync(
            int id,
            CancellationToken ct = default)
            => Task.FromResult(OnListRevisions(id));

        public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> RollbackRevisionAsync(
            int id,
            int targetVersion,
            string eTag,
            string? reason = null,
            CancellationToken ct = default)
        {
            Rollbacks.Add((id, targetVersion, eTag, reason));
            return Task.FromResult(OnRollback(id, targetVersion, eTag, reason));
        }
    }

    private static HttpResponseMessage JsonResponse<T>(
        HttpStatusCode status,
        T payload,
        string mediaType = "application/json")
        => new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, mediaType)
        };

    [Fact]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "FR-005")]
    public async Task AdminKanjiClient_ListKanjiAsync_sends_expected_query_parameters_for_pagination_level_status_and_search()
    {
        var item1 = new AdminKanjiSummaryItemDto(
            Id: 101,
            Character: "日",
            JlptLevel: 5,
            Status: "Published",
            Version: 3,
            HanViet: ["NHẬT", "NHỰT"],
            HasImage: true,
            HasStrokeAnimation: true,
            HasAudio: true);

        var item2 = new AdminKanjiSummaryItemDto(
            Id: 102,
            Character: "川",
            JlptLevel: 5,
            Status: "InReview",
            Version: 1,
            HanViet: [],
            HasImage: true,
            HasStrokeAnimation: false,
            HasAudio: false);

        var handler = new RecordingHttpHandler(_ => JsonResponse(
            HttpStatusCode.OK,
            new AdminPagedKanjiDto([item1, item2], Page: 2, PageSize: 10, TotalItems: 25, TotalPages: 0)));

        var sut = new AdminKanjiClient(
            new SingleClientFactory(handler),
            NullLogger<AdminKanjiClient>.Instance);

        // 1. Truy vấn mặc định không kèm bộ lọc
        var defaultRes = await sut.ListKanjiAsync(new AdminKanjiQuery());
        Assert.True(defaultRes.IsSuccess);
        Assert.Equal("/api/v1/admin/kanji?page=1&pageSize=20", handler.Requests[0].Uri!.PathAndQuery);
        Assert.Equal(3, defaultRes.Value!.TotalPages);

        // 2. Truy vấn kết hợp phân trang + level + status (chuẩn hóa chữ hoa/thường) + từ khóa Hán Việt có dấu
        var filteredRes = await sut.ListKanjiAsync(new AdminKanjiQuery(
            Page: 2,
            PageSize: 10,
            Level: 5,
            Status: "inreview",
            Q: "  NHẬT  "));
        Assert.True(filteredRes.IsSuccess);
        Assert.Equal(
            "/api/v1/admin/kanji?page=2&pageSize=10&level=5&status=InReview&q=NH%E1%BA%ACT",
            handler.Requests[1].Uri!.PathAndQuery);

        // 3. Truy vấn tìm trực tiếp theo ký tự chữ Hán Unicode
        var charSearchRes = await sut.ListKanjiAsync(new AdminKanjiQuery(Page: 1, PageSize: 20, Q: "日"));
        Assert.True(charSearchRes.IsSuccess);
        Assert.Equal(
            "/api/v1/admin/kanji?page=1&pageSize=20&q=%E6%97%A5",
            handler.Requests[2].Uri!.PathAndQuery);

        var first = charSearchRes.Value!.Items[0];
        Assert.Equal("N5", first.JlptLevelLabel);
        Assert.Equal("NHẬT, NHỰT", first.HanVietDisplay);
        Assert.Equal("v3", first.VersionLabel);
        Assert.True(first.HasCompleteMedia);
        Assert.Equal(3, first.CompletedMediaCount);
        Assert.True(first.IsPublished);

        var second = charSearchRes.Value.Items[1];
        Assert.Equal("—", second.HanVietDisplay);
        Assert.False(second.HasCompleteMedia);
        Assert.Equal(1, second.CompletedMediaCount);
        Assert.True(second.IsInReview);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task AdminKanjiClient_validates_pagination_level_status_and_search_length_without_network_calls()
    {
        var handler = new RecordingHttpHandler(_ =>
            throw new InvalidOperationException("Must not call HTTP when client validation fails."));

        var sut = new AdminKanjiClient(
            new SingleClientFactory(handler),
            NullLogger<AdminKanjiClient>.Instance);

        var badPage = await sut.ListKanjiAsync(new AdminKanjiQuery(Page: 0));
        Assert.False(badPage.IsSuccess);
        Assert.Equal("invalid-pagination", badPage.ErrorCode);

        var badPageSize = await sut.ListKanjiAsync(new AdminKanjiQuery(PageSize: 101));
        Assert.False(badPageSize.IsSuccess);
        Assert.Equal("invalid-pagination", badPageSize.ErrorCode);

        var badLevelLow = await sut.ListKanjiAsync(new AdminKanjiQuery(Level: 0));
        Assert.False(badLevelLow.IsSuccess);
        Assert.Equal("invalid-jlpt-level", badLevelLow.ErrorCode);

        var badLevelHigh = await sut.ListKanjiAsync(new AdminKanjiQuery(Level: 6));
        Assert.False(badLevelHigh.IsSuccess);
        Assert.Equal("invalid-jlpt-level", badLevelHigh.ErrorCode);

        var badStatus = await sut.ListKanjiAsync(new AdminKanjiQuery(Status: "PendingApproval"));
        Assert.False(badStatus.IsSuccess);
        Assert.Equal("invalid-kanji-status", badStatus.ErrorCode);

        var tooLongQuery = await sut.ListKanjiAsync(new AdminKanjiQuery(Q: new string('あ', 51)));
        Assert.False(tooLongQuery.IsSuccess);
        Assert.Equal("search-query-too-long", tooLongQuery.ErrorCode);

        Assert.Empty(handler.Requests);
    }

    [Theory]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "NFR-002")]
    [InlineData(HttpStatusCode.BadRequest, "validation-error", AdminKanjiOperationError.ValidationFailed)]
    [InlineData(HttpStatusCode.BadRequest, "kanji-incomplete-content", AdminKanjiOperationError.IncompleteContent)]
    [InlineData(HttpStatusCode.Unauthorized, null, AdminKanjiOperationError.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, null, AdminKanjiOperationError.Forbidden)]
    [InlineData(HttpStatusCode.NotFound, "kanji-not-found", AdminKanjiOperationError.NotFound)]
    [InlineData(HttpStatusCode.Conflict, "kanji-duplicate", AdminKanjiOperationError.Duplicate)]
    [InlineData(HttpStatusCode.Conflict, "kanji-not-editable", AdminKanjiOperationError.NotEditable)]
    [InlineData(HttpStatusCode.Conflict, "kanji-invalid-status-transition", AdminKanjiOperationError.InvalidStatusTransition)]
    [InlineData(HttpStatusCode.PreconditionFailed, "precondition-failed", AdminKanjiOperationError.PreconditionFailed)]
    [InlineData(HttpStatusCode.PreconditionRequired, "precondition-required", AdminKanjiOperationError.PreconditionRequired)]
    [InlineData(HttpStatusCode.InternalServerError, "server-error", AdminKanjiOperationError.ApiUnavailable)]
    public async Task AdminKanjiClient_maps_RFC7807_ProblemDetails_errors_accurately(
        HttpStatusCode statusCode,
        string? problemType,
        AdminKanjiOperationError expectedError)
    {
        var handler = new RecordingHttpHandler(_ => JsonResponse(
            statusCode,
            new ApiProblemDetailsDto(problemType, "Error", (int)statusCode, "Chi tiết lỗi Kanji từ máy chủ"),
            "application/problem+json"));

        var sut = new AdminKanjiClient(
            new SingleClientFactory(handler),
            NullLogger<AdminKanjiClient>.Instance);

        var res = await sut.ListKanjiAsync(new AdminKanjiQuery());
        Assert.False(res.IsSuccess);
        Assert.Equal(expectedError, res.Error);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task AdminKanjiClient_handles_HttpRequestException_gracefully()
    {
        var handler = new RecordingHttpHandler(_ => throw new HttpRequestException("Connection refused"));
        var sut = new AdminKanjiClient(
            new SingleClientFactory(handler),
            NullLogger<AdminKanjiClient>.Instance);

        var res = await sut.ListKanjiAsync(new AdminKanjiQuery());
        Assert.False(res.IsSuccess);
        Assert.Equal(AdminKanjiOperationError.ApiUnavailable, res.Error);
        Assert.Equal("api-unavailable", res.ErrorCode);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task AdminKanjiManagementState_handles_initial_query_filters_quick_status_pagination_and_reset()
    {
        var sampleItems = new[]
        {
            new AdminKanjiSummaryItemDto(1, "水", 4, "Draft", 1, ["THỦY"], true, true, false)
        };

        var fakeClient = new FakeAdminKanjiClient
        {
            OnList = q => AdminKanjiOperationResult<AdminPagedKanjiDto>.Success(
                new AdminPagedKanjiDto(sampleItems, q.Page, q.PageSize, TotalItems: 35, TotalPages: 2))
        };

        var state = new AdminKanjiManagementState(fakeClient);

        // 1. Khởi tạo từ query string trên URL (/kanji?level=N4&status=draft&q=thủy&page=2)
        await state.InitializeAsync(
            initialLevel: "N4",
            initialStatus: "draft",
            initialQuery: "  thủy  ",
            initialPage: 2);

        Assert.True(state.HasLoadedOnce);
        Assert.True(state.HasActiveFilters);
        Assert.Equal(2, state.Page);
        Assert.Equal(4, state.AppliedLevel);
        Assert.Equal("Draft", state.AppliedStatus);
        Assert.Equal("thủy", state.AppliedSearchText);
        Assert.Equal(new AdminKanjiQuery(2, 20, 4, "Draft", "thủy"), fakeClient.LastQuery);
        Assert.True(state.HasPreviousPage);
        Assert.False(state.HasNextPage);

        // 2. Thay đổi bộ lọc và bấm Lọc -> tự động quay về trang 1
        state.LevelFilter = "5";
        state.StatusFilter = "Published";
        state.SearchText = "日";
        await state.ApplyFiltersAsync();

        Assert.Equal(1, state.Page);
        Assert.Equal(new AdminKanjiQuery(1, 20, 5, "Published", "日"), fakeClient.LastQuery);
        Assert.False(state.HasPreviousPage);
        Assert.True(state.HasNextPage);

        // 3. Chuyển sang trang 2 vẫn giữ nguyên toàn bộ bộ lọc đang áp dụng
        await state.LoadPageAsync(2);
        Assert.Equal(new AdminKanjiQuery(2, 20, 5, "Published", "日"), fakeClient.LastQuery);

        // 4. Bấm pill lọc nhanh trạng thái InReview -> đổi Status về InReview và quay về trang 1
        await state.FilterByStatusQuickAsync("InReview");
        Assert.Equal("InReview", state.AppliedStatus);
        Assert.Equal(new AdminKanjiQuery(1, 20, 5, "InReview", "日"), fakeClient.LastQuery);

        // 5. Đặt lại toàn bộ bộ lọc -> xóa sạch Level, Status, SearchText và tải lại trang 1
        await state.ResetFiltersAsync();
        Assert.False(state.HasActiveFilters);
        Assert.Null(state.AppliedLevel);
        Assert.Null(state.AppliedStatus);
        Assert.Null(state.AppliedSearchText);
        Assert.Equal(new AdminKanjiQuery(1, 20, null, null, null), fakeClient.LastQuery);

        // 6. Chặn giá trị lọc không hợp lệ ngay tại State
        state.LevelFilter = "N9";
        await state.ApplyFiltersAsync();
        Assert.Equal("invalid-jlpt-level", state.ErrorCode);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task AdminKanjiClient_and_State_handle_revisions_list_ETag_capture_and_rollback_end_to_end()
    {
        var nowUtc = new DateTime(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc);
        var rev1Json = "{\"id\":101,\"character\":\"日\",\"jlptLevel\":5,\"version\":1,\"mnemonicVi\":\"Mặt trời v1\",\"mnemonicImageUrl\":\"/img.webp\",\"strokeOrderAnimationUrl\":\"/a.gif\",\"audioUrl\":\"/a.mp3\",\"readings\":[{\"type\":\"On\",\"kana\":\"ニチ\"}],\"meanings\":[{\"language\":\"vi\",\"type\":\"HanViet\",\"text\":\"NHẬT\",\"sortOrder\":0}],\"exampleWords\":[{\"word\":\"日本\",\"reading\":\"にほん\",\"meaningVi\":\"Nhật Bản\"}]}";

        var detailV2 = new AdminKanjiDetailDto(
            101, "日", 4, "Published", 2, 4, "日", "Mặt trời v2", "/img.webp", "/a.gif", "/a.mp3", 1,
            null, nowUtc, nowUtc, nowUtc,
            [new AdminKanjiReadingDto("On", "ニチ", "nichi")],
            [new AdminKanjiMeaningDto("vi", "HanViet", "NHẬT V2")],
            []);

        var detailV3RolledBack = detailV2 with
        {
            JlptLevel = 5,
            Version = 3,
            MnemonicVi = "Mặt trời v1",
            Meanings = [new AdminKanjiMeaningDto("vi", "HanViet", "NHẬT")]
        };

        var rev1 = new AdminKanjiRevisionItemDto(Guid.NewGuid(), 101, 1, rev1Json, null, nowUtc);
        var rev2 = new AdminKanjiRevisionItemDto(Guid.NewGuid(), 101, 2, "{\"id\":101,\"character\":\"日\",\"jlptLevel\":4,\"version\":2,\"mnemonicVi\":\"Mặt trời v2\"}", null, nowUtc.AddMinutes(5));

        var handler = new RecordingHttpHandler(req =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/v1/admin/kanji/101")
            {
                var resp = JsonResponse(HttpStatusCode.OK, detailV2);
                resp.Headers.TryAddWithoutValidation("ETag", "\"AAAAAAAAB9E=\"");
                return resp;
            }

            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/v1/admin/kanji/101/revisions")
            {
                return JsonResponse(HttpStatusCode.OK, new[] { rev1 });
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == "/api/v1/admin/kanji/101/revisions/1/rollback")
            {
                var resp = JsonResponse(HttpStatusCode.OK, detailV3RolledBack);
                resp.Headers.TryAddWithoutValidation("ETag", "\"AAAAAAAAB9F=\"");
                return resp;
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var httpClient = new AdminKanjiClient(new SingleClientFactory(handler), NullLogger<AdminKanjiClient>.Instance);

        var detailRes = await httpClient.GetKanjiDetailAsync(101);
        Assert.True(detailRes.IsSuccess);
        Assert.Equal("\"AAAAAAAAB9E=\"", detailRes.Value!.ETag);

        var revListRes = await httpClient.ListRevisionsAsync(101);
        Assert.True(revListRes.IsSuccess);
        var preview = revListRes.Value![0].TryParsePreview();
        Assert.NotNull(preview);
        Assert.Equal("NHẬT", preview.HanVietDisplay);
        Assert.True(preview.HasCompleteMedia);

        var rollbackRes = await httpClient.RollbackRevisionAsync(101, 1, "\"AAAAAAAAB9E=\"", "Sửa nhầm v2");
        Assert.True(rollbackRes.IsSuccess);
        Assert.Equal(3, rollbackRes.Value!.Detail.Version);
        Assert.Equal("\"AAAAAAAAB9F=\"", rollbackRes.Value.ETag);
        Assert.Equal("\"AAAAAAAAB9E=\"", handler.Requests[2].IfMatch);
        var sentRollbackBody = JsonSerializer.Deserialize<ApiRollbackKanjiRevisionRequest>(handler.Requests[2].Body!, JsonOptions);
        Assert.Equal("Sửa nhầm v2", sentRollbackBody!.Reason);

        // Kiểm tra State: mở lịch sử -> xác nhận rollback -> cập nhật row Version lên v3 & tải lại danh sách bản chụp [v2, v1]
        var listCallCount = 0;
        var fakeClient = new FakeAdminKanjiClient
        {
            OnList = q => AdminKanjiOperationResult<AdminPagedKanjiDto>.Success(
                new AdminPagedKanjiDto([detailV2.ToSummaryItem()], q.Page, q.PageSize, 1, 1)),
            OnGetDetail = _ => AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Success(
                new AdminKanjiDetailWithETagDto(detailV2, "\"AAAAAAAAB9E=\"")),
            OnListRevisions = _ =>
            {
                listCallCount++;
                return AdminKanjiOperationResult<IReadOnlyList<AdminKanjiRevisionItemDto>>.Success(
                    listCallCount == 1 ? [rev1] : [rev2, rev1]);
            },
            OnRollback = (_, _, _, _) => AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Success(
                new AdminKanjiDetailWithETagDto(detailV3RolledBack, "\"AAAAAAAAB9F=\""))
        };

        var state = new AdminKanjiManagementState(fakeClient);
        await state.InitializeAsync();
        await state.OpenRevisionsAsync(state.Items[0]);

        Assert.Equal("\"AAAAAAAAB9E=\"", state.SelectedKanjiETag);
        Assert.Single(state.Revisions);

        state.OpenRollbackConfirmation(state.Revisions[0]);
        state.RollbackReason = "Khôi phục v1";
        await state.ConfirmRollbackAsync();

        Assert.Null(state.PendingRollbackRevision);
        Assert.Equal(3, state.Items[0].Version);
        Assert.Equal(5, state.Items[0].JlptLevel);
        Assert.Equal("NHẬT", state.Items[0].HanVietDisplay);
        Assert.Equal([2, 1], state.Revisions.Select(r => r.Version));
        Assert.Contains("v3", state.SuccessMessage, StringComparison.Ordinal);
        Assert.Single(fakeClient.Rollbacks);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "FR-005")]
    public async Task AdminKanjiClient_Create_Update_and_Workflow_endpoints_send_expected_payloads_and_IfMatch_ETags()
    {
        var nowUtc = new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);
        var baseDetail = new AdminKanjiDetailDto(
            Id: 205,
            Character: "月",
            JlptLevel: 5,
            Status: "Draft",
            Version: 1,
            StrokeCount: 4,
            Radical: "月",
            MnemonicVi: "Mặt trăng khuyết",
            MnemonicImageUrl: "/media/tsuki.webp",
            StrokeOrderAnimationUrl: "/media/tsuki.gif",
            AudioUrl: "/media/tsuki.mp3",
            SourceId: 1,
            CreatedBy: null,
            CreatedAt: nowUtc,
            UpdatedAt: nowUtc,
            PublishedAt: null,
            Readings: [new AdminKanjiReadingDto("On", "ゲツ", "getsu"), new AdminKanjiReadingDto("Kun", "つき", "tsuki")],
            Meanings: [new AdminKanjiMeaningDto("vi", "HanViet", "NGUYỆT"), new AdminKanjiMeaningDto("vi", "Meaning", "Mặt trăng, tháng")],
            ExampleWords: [new AdminKanjiExampleWordDto("月曜日", "げつようび", "Thứ Hai", "月曜日に会いましょう。")]);

        var handler = new RecordingHttpHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            (AdminKanjiDetailDto dto, string etag, HttpStatusCode code) reply = (req.Method.Method, path) switch
            {
                ("POST", "/api/v1/admin/kanji") => (baseDetail, "\"ETAG-1\"", HttpStatusCode.Created),
                ("PUT", "/api/v1/admin/kanji/205") => (baseDetail with { MnemonicVi = "Mặt trăng tròn sáng" }, "\"ETAG-2\"", HttpStatusCode.OK),
                ("POST", "/api/v1/admin/kanji/205/submit-review") => (baseDetail with { Status = "InReview" }, "\"ETAG-3\"", HttpStatusCode.OK),
                ("POST", "/api/v1/admin/kanji/205/return-draft") => (baseDetail with { Status = "Draft" }, "\"ETAG-4\"", HttpStatusCode.OK),
                ("POST", "/api/v1/admin/kanji/205/publish") => (baseDetail with { Status = "Published", PublishedAt = nowUtc }, "\"ETAG-5\"", HttpStatusCode.OK),
                ("POST", "/api/v1/admin/kanji/205/archive") => (baseDetail with { Status = "Archived" }, "\"ETAG-6\"", HttpStatusCode.OK),
                _ => throw new InvalidOperationException($"Unexpected HTTP call {req.Method} {path}")
            };

            var resp = JsonResponse(reply.code, reply.dto);
            resp.Headers.TryAddWithoutValidation("ETag", reply.etag);
            return resp;
        });

        var sut = new AdminKanjiClient(new SingleClientFactory(handler), NullLogger<AdminKanjiClient>.Instance);

        var saveReq = new ApiSaveKanjiRequest(
            Character: "月",
            JlptLevel: 5,
            StrokeCount: 4,
            Radical: "月",
            MnemonicVi: "Mặt trăng khuyết",
            MnemonicImageUrl: "/media/tsuki.webp",
            StrokeOrderAnimationUrl: "/media/tsuki.gif",
            AudioUrl: "/media/tsuki.mp3",
            SourceId: null,
            Readings: [new ApiSaveReadingRequest("On", "ゲツ", "getsu"), new ApiSaveReadingRequest("Kun", "つき", "tsuki")],
            Meanings: [new ApiSaveMeaningRequest("vi", "HanViet", "NGUYỆT", 0), new ApiSaveMeaningRequest("vi", "Meaning", "Mặt trăng, tháng", 1)],
            ExampleWords: [new ApiSaveExampleWordRequest("月曜日", "げつようび", "Thứ Hai", "月曜日に会いましょう。")]);

        // 1. Create (POST, không có If-Match)
        var createRes = await sut.CreateKanjiAsync(saveReq);
        Assert.True(createRes.IsSuccess);
        Assert.Equal("\"ETAG-1\"", createRes.Value!.ETag);
        Assert.Null(handler.Requests[0].IfMatch);
        var sentCreate = JsonSerializer.Deserialize<ApiSaveKanjiRequest>(handler.Requests[0].Body!, JsonOptions);
        Assert.Equal(2, sentCreate!.Readings.Count);
        Assert.Equal(1, sentCreate.Meanings[1].SortOrder);
        Assert.Single(sentCreate.ExampleWords);

        // 2. Update (PUT + If-Match)
        var updateRes = await sut.UpdateKanjiAsync(205, "\"ETAG-1\"", saveReq with { MnemonicVi = "Mặt trăng tròn sáng" });
        Assert.True(updateRes.IsSuccess);
        Assert.Equal("\"ETAG-2\"", updateRes.Value!.ETag);
        Assert.Equal("\"ETAG-1\"", handler.Requests[1].IfMatch);

        // 3. SubmitReview (POST + If-Match)
        var submitRes = await sut.SubmitReviewAsync(205, "\"ETAG-2\"");
        Assert.True(submitRes.IsSuccess);
        Assert.Equal("InReview", submitRes.Value!.Detail.Status);
        Assert.Equal("\"ETAG-2\"", handler.Requests[2].IfMatch);

        // 4. ReturnToDraft (POST + If-Match + reason)
        var returnRes = await sut.ReturnToDraftAsync(205, "\"ETAG-3\"", "  Bổ sung thêm câu ví dụ  ");
        Assert.True(returnRes.IsSuccess);
        Assert.Equal("Draft", returnRes.Value!.Detail.Status);
        Assert.Equal("\"ETAG-3\"", handler.Requests[3].IfMatch);
        var sentReason = JsonSerializer.Deserialize<ApiReturnDraftKanjiRequest>(handler.Requests[3].Body!, JsonOptions);
        Assert.Equal("Bổ sung thêm câu ví dụ", sentReason!.Reason);

        // 5. Publish (POST + If-Match)
        var publishRes = await sut.PublishKanjiAsync(205, "\"ETAG-4\"");
        Assert.True(publishRes.IsSuccess);
        Assert.Equal("Published", publishRes.Value!.Detail.Status);
        Assert.Equal("\"ETAG-4\"", handler.Requests[4].IfMatch);

        // 6. Archive (POST + If-Match)
        var archiveRes = await sut.ArchiveKanjiAsync(205, "\"ETAG-5\"");
        Assert.True(archiveRes.IsSuccess);
        Assert.Equal("Archived", archiveRes.Value!.Detail.Status);
        Assert.Equal("\"ETAG-5\"", handler.Requests[5].IfMatch);

        // 7. Chặn sớm ở client khi thiếu ETag hoặc lý do vượt 500 ký tự (không gọi HTTP)
        var countBefore = handler.Requests.Count;
        var missingETag = await sut.UpdateKanjiAsync(205, "   ", saveReq);
        Assert.False(missingETag.IsSuccess);
        Assert.Equal(AdminKanjiOperationError.PreconditionRequired, missingETag.Error);

        var longReason = await sut.ReturnToDraftAsync(205, "\"ETAG-5\"", new string('a', 501));
        Assert.False(longReason.IsSuccess);
        Assert.Equal("invalid-return-draft-reason", longReason.ErrorCode);
        Assert.Equal(countBefore, handler.Requests.Count);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "FR-005")]
    public void AdminKanjiEditFormDraft_validates_kana_readings_meanings_examples_media_urls_and_published_invariants()
    {
        var draft = AdminKanjiEditFormDraft.CreateNewDraft();
        draft.Character = "日本";
        Assert.False(draft.TryValidateForSave(out var code, out _));
        Assert.Equal("invalid-kanji-character", code);

        draft.Character = "火";
        draft.MnemonicImageUrl = "http://insecure.example.com/hi.webp";
        Assert.False(draft.TryValidateForSave(out code, out _));
        Assert.Equal("invalid-media-url", code);

        draft.MnemonicImageUrl = "/media/hi.webp";
        draft.AddReading("On", "ka-latin", "ka");
        Assert.False(draft.TryValidateForSave(out code, out _));
        Assert.Equal("invalid-reading-kana", code);

        draft.Readings[0].Kana = "カ";
        draft.AddReading("Kun", "ひ.び", "hi");
        draft.AddMeaning("HanViet", "vi", "   ");
        Assert.False(draft.TryValidateForSave(out code, out _));
        Assert.Equal("invalid-meaning-text", code);

        draft.Meanings[0].Text = "HỎA";
        draft.AddMeaning("Meaning", "vi", "Lửa");
        draft.AddExampleWord("火曜日", "かようび", "");
        Assert.False(draft.TryValidateForSave(out code, out _));
        Assert.Equal("invalid-example-meaning", code);

        draft.ExampleWords[0].MeaningVi = "Thứ Ba";
        Assert.True(draft.TryValidateForSave(out code, out _));
        Assert.Null(code);
        Assert.True(draft.IsReadyForReview);
        Assert.False(draft.IsReadyForPublish);
        Assert.Equal(["GIF nét viết", "Âm thanh"], draft.GetMissingPublishItemsVi());

        var payload = draft.ToApiSaveRequest();
        Assert.Equal([0, 1], payload.Meanings.Select(m => m.SortOrder));

        // Khi chữ đã ở trạng thái Published: xóa bất kỳ media nào đều bị chặn ngay trước khi gửi PUT
        var nowUtc = new DateTime(2026, 12, 30, 11, 0, 0, DateTimeKind.Utc);
        var publishedDetail = new AdminKanjiDetailDto(
            88, "火", 5, "Published", 2, 4, "火", "Ngọn lửa", "/hi.webp", "/hi.gif", "/hi.mp3", 1,
            null, nowUtc, nowUtc, nowUtc,
            [new AdminKanjiReadingDto("On", "カ", "ka")],
            [new AdminKanjiMeaningDto("vi", "HanViet", "HỎA")],
            [new AdminKanjiExampleWordDto("火曜日", "かようび", "Thứ Ba", null)]);

        var publishedDraft = AdminKanjiEditFormDraft.FromDetail(publishedDetail, "\"ETAG-PUB\"");
        Assert.False(publishedDraft.HasUnsavedChanges);
        Assert.True(publishedDraft.IsReadyForPublish);

        publishedDraft.AudioUrl = "";
        Assert.True(publishedDraft.HasUnsavedChanges);
        Assert.False(publishedDraft.TryValidateForSave(out code, out _));
        Assert.Equal("kanji-incomplete-content", code);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "FR-005")]
    public async Task AdminKanjiManagementState_creates_edits_and_transitions_Draft_InReview_Published_with_FR005_media_gate()
    {
        var nowUtc = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        AdminKanjiDetailDto? serverState = null;

        static AdminKanjiDetailDto ApplySaveToDetail(
            AdminKanjiDetailDto current,
            ApiSaveKanjiRequest req,
            int nextVersion)
            => current with
            {
                JlptLevel = req.JlptLevel,
                Version = nextVersion,
                StrokeCount = req.StrokeCount,
                Radical = req.Radical,
                MnemonicVi = req.MnemonicVi,
                MnemonicImageUrl = req.MnemonicImageUrl,
                StrokeOrderAnimationUrl = req.StrokeOrderAnimationUrl,
                AudioUrl = req.AudioUrl,
                Readings = req.Readings.Select(r => new AdminKanjiReadingDto(r.Type, r.Kana, r.Romaji)).ToList(),
                Meanings = req.Meanings.OrderBy(m => m.SortOrder).Select(m => new AdminKanjiMeaningDto(m.Language, m.Type, m.Text)).ToList(),
                ExampleWords = req.ExampleWords.Select(e => new AdminKanjiExampleWordDto(e.Word, e.Reading, e.MeaningVi, e.SentenceJa)).ToList()
            };

        var fakeClient = new FakeAdminKanjiClient
        {
            OnList = q => AdminKanjiOperationResult<AdminPagedKanjiDto>.Success(
                new AdminPagedKanjiDto([], q.Page, q.PageSize, 0, 0)),
            OnCreate = req =>
            {
                serverState = new AdminKanjiDetailDto(
                    301, req.Character, req.JlptLevel, "Draft", 1, req.StrokeCount, req.Radical, req.MnemonicVi,
                    req.MnemonicImageUrl, req.StrokeOrderAnimationUrl, req.AudioUrl, 1, null, nowUtc, nowUtc, null,
                    req.Readings.Select(r => new AdminKanjiReadingDto(r.Type, r.Kana, r.Romaji)).ToList(),
                    req.Meanings.Select(m => new AdminKanjiMeaningDto(m.Language, m.Type, m.Text)).ToList(),
                    req.ExampleWords.Select(e => new AdminKanjiExampleWordDto(e.Word, e.Reading, e.MeaningVi, e.SentenceJa)).ToList());
                return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Success(
                    new AdminKanjiDetailWithETagDto(serverState, "\"E1\""));
            },
            OnGetDetail = _ => AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Success(
                new AdminKanjiDetailWithETagDto(serverState!, "\"E1\"")),
            OnUpdate = (_, etag, req) =>
            {
                var nextVer = serverState!.Status == "Published" ? serverState.Version + 1 : serverState.Version;
                serverState = ApplySaveToDetail(serverState, req, nextVer);
                return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Success(
                    new AdminKanjiDetailWithETagDto(serverState, $"\"{etag.Trim('"')}-U\""));
            },
            OnSubmitReview = (_, etag) =>
            {
                serverState = serverState! with { Status = "InReview" };
                return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Success(
                    new AdminKanjiDetailWithETagDto(serverState, $"\"{etag.Trim('"')}-IR\""));
            },
            OnReturnDraft = (_, etag, _) =>
            {
                serverState = serverState! with { Status = "Draft" };
                return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Success(
                    new AdminKanjiDetailWithETagDto(serverState, $"\"{etag.Trim('"')}-DR\""));
            },
            OnPublish = (_, etag) =>
            {
                serverState = serverState! with { Status = "Published", PublishedAt = nowUtc };
                return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Success(
                    new AdminKanjiDetailWithETagDto(serverState, $"\"{etag.Trim('"')}-PUB\""));
            }
        };

        var state = new AdminKanjiManagementState(fakeClient);
        await state.InitializeAsync();

        // 1. Tạo mới bản nháp Draft chưa có media nhưng có đủ Readings, Meanings, ExampleWords
        state.OpenCreateForm();
        Assert.NotNull(state.EditDraft);
        Assert.True(state.EditDraft.IsCreateMode);

        state.EditDraft.Character = "川";
        state.EditDraft.JlptLevel = 5;
        state.EditDraft.StrokeCount = 3;
        state.EditDraft.Radical = "巛";
        state.EditDraft.MnemonicVi = "Ba dòng nước chảy thành dòng sông";
        state.EditDraft.AddReading("On", "セン", "sen");
        state.EditDraft.AddReading("Kun", "かわ", "kawa");
        state.EditDraft.AddMeaning("HanViet", "vi", "XUYÊN");
        state.EditDraft.AddMeaning("Meaning", "vi", "Con sông");
        state.EditDraft.AddExampleWord("川岸", "かわぎし", "Bờ sông", "川岸を散歩する。");

        await state.SaveEditFormAsync();
        Assert.Null(state.ErrorMessage);
        Assert.False(state.EditDraft.IsCreateMode);
        Assert.Equal(301, state.EditDraft.Id);
        Assert.Equal("Draft", state.EditDraft.Status);
        Assert.Single(state.Items);
        Assert.Equal("XUYÊN", state.Items[0].HanVietDisplay);

        // 2. Gửi duyệt Draft -> InReview (thành công dù chưa có media)
        await state.SubmitForReviewAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Equal("InReview", state.EditDraft.Status);
        Assert.Equal("InReview", state.Items[0].Status);

        // 3. Thử Xuất bản InReview -> Published khi đang thiếu cả 3 media -> BỊ CHẶN theo FR-005 AC-01, giữ nguyên InReview
        await state.PublishCurrentKanjiAsync();
        Assert.Equal("kanji-incomplete-content", state.ErrorCode);
        Assert.Equal("InReview", state.EditDraft.Status);
        Assert.Equal("InReview", state.Items[0].Status);
        Assert.Empty(fakeClient.Publishes);

        // 4. Trả về nháp InReview -> Draft kèm lý do
        state.OpenReturnToDraftDialog();
        Assert.True(state.ShowReturnDraftDialog);
        state.ReturnDraftReason = "Cần đính kèm đủ Hình minh họa, GIF nét viết và Âm thanh";
        await state.ConfirmReturnToDraftAsync();

        Assert.False(state.ShowReturnDraftDialog);
        Assert.Equal("Draft", state.EditDraft.Status);
        Assert.Single(fakeClient.ReturnDrafts);

        // 5. Bổ sung đủ 3 học liệu media ngay trên form rồi bấm Gửi duyệt -> tự động flush PUT rồi chuyển sang InReview
        state.EditDraft.MnemonicImageUrl = "/media/kawa.webp";
        state.EditDraft.StrokeOrderAnimationUrl = "/media/kawa.gif";
        state.EditDraft.AudioUrl = "/media/kawa.mp3";
        Assert.True(state.EditDraft.HasUnsavedChanges);
        Assert.True(state.EditDraft.IsReadyForPublish);

        await state.SubmitForReviewAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Single(fakeClient.Updates);
        Assert.Equal("InReview", state.EditDraft.Status);
        Assert.True(state.Items[0].HasCompleteMedia);

        // 6. Đủ 3/3 media + phiên âm Kana + nghĩa -> Xuất bản InReview -> Published thành công
        await state.PublishCurrentKanjiAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Single(fakeClient.Publishes);
        Assert.Equal("Published", state.EditDraft.Status);
        Assert.Equal("Published", state.Items[0].Status);

        // 7. Chỉnh sửa chữ đã Published -> tự động nâng Version v1 -> v2 và báo lưu bản chụp KanjiRevisions
        state.EditDraft.MnemonicVi = "Ba dòng nước song song tạo thành dòng sông lớn";
        state.EditDraft.RemoveExampleWordAt(0);
        state.EditDraft.AddExampleWord("小川", "おがわ", "Con suối nhỏ", null);

        await state.SaveEditFormAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Equal(2, state.EditDraft.Version);
        Assert.Equal(2, state.Items[0].Version);
        Assert.Contains("KanjiRevisions", state.SuccessMessage, StringComparison.Ordinal);
        Assert.Contains("v2", state.SuccessMessage, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "FR-005")]
    public void AdminKanjiEditFormDraft_supports_story_stroke_count_and_ADR006_unicode_media_suggestions_and_preview_classification()
    {
        var draft = AdminKanjiEditFormDraft.CreateNewDraft();
        draft.Character = "学";
        draft.JlptLevel = 5;
        draft.StrokeCount = 8;
        draft.Radical = "子";
        draft.MnemonicVi = "Đứa trẻ đội mái nhà chăm chỉ học tập";
        draft.AddExampleWord("学生", "がくせい", "Học sinh", "私は学生です。");

        Assert.Equal("5b66", draft.UnicodeHex);
        Assert.Equal("U+5B66", draft.UnicodeCodePointLabel);
        Assert.True(draft.CanSuggestAdr006MediaPaths);
        Assert.True(draft.HasMnemonicStory);
        Assert.Equal(36, draft.MnemonicCharacterCount);
        Assert.True(draft.HasValidStrokeCount);
        Assert.Equal(0, draft.CompletedMediaCount);
        Assert.Equal("学生 (がくせい) — Học sinh", draft.PrimaryExampleSummary);

        // 1. Tự động điền đường dẫn chuẩn ADR-006 cho các ô trống (không ghi đè ô đã tùy chỉnh sẵn)
        draft.MnemonicImageUrl = "https://cdn.renmei.app/custom/gaku.webp";
        draft.AutofillMissingAdr006MediaUrls();
        Assert.Equal("https://cdn.renmei.app/custom/gaku.webp", draft.MnemonicImageUrl);
        Assert.Equal("/media/n5/stroke/5b66.mp4", draft.StrokeOrderAnimationUrl);
        Assert.Equal("/media/n5/audio/5b66-1.mp3", draft.AudioUrl);
        Assert.Equal(3, draft.CompletedMediaCount);
        Assert.Equal(AdminKanjiStrokeMediaKind.Video, draft.StrokeMediaKind);

        // 2. Gợi ý từng trường sang định dạng thay thế (.webp, .gif, .opus)
        draft.ApplySuggestedImageUrl();
        draft.ApplySuggestedStrokeAnimationUrl("gif");
        draft.ApplySuggestedAudioUrl("opus");
        Assert.Equal("/media/n5/image/5b66.webp", draft.MnemonicImageUrl);
        Assert.Equal("/media/n5/stroke/5b66.gif", draft.StrokeOrderAnimationUrl);
        Assert.Equal("/media/n5/audio/5b66-1.opus", draft.AudioUrl);
        Assert.Equal(AdminKanjiStrokeMediaKind.AnimatedImage, draft.StrokeMediaKind);

        // 3. Phân giải URL xem trước an toàn (chống http://, javascript:, //)
        Assert.Equal(
            "http://localhost:5000/media/n5/image/5b66.webp",
            AdminKanjiContentRules.ResolveSafePreviewUrl(draft.MnemonicImageUrl, "http://localhost:5000/"));
        Assert.Equal(
            "https://cdn.renmei.app/audio/5b66.mp3",
            AdminKanjiContentRules.ResolveSafePreviewUrl("https://cdn.renmei.app/audio/5b66.mp3", "http://localhost:5000"));
        Assert.Null(AdminKanjiContentRules.ResolveSafePreviewUrl("http://insecure.example/a.mp3", "http://localhost:5000"));
        Assert.Null(AdminKanjiContentRules.ResolveSafePreviewUrl("javascript:alert(1)", "http://localhost:5000"));
        Assert.Null(AdminKanjiContentRules.ResolveSafePreviewUrl("//evil.example/a.webp", "http://localhost:5000"));

        // 4. Thông báo lỗi trực tiếp trên từng trường Câu chuyện, Số nét, Hình, Nét viết, Âm thanh
        draft.StrokeCount = 65;
        draft.MnemonicVi = new string('あ', 501);
        draft.MnemonicImageUrl = "http://bad/img.webp";
        draft.StrokeOrderAnimationUrl = "//bad/anim.gif";
        draft.AudioUrl = "javascript:bad()";

        Assert.NotNull(draft.GetStrokeCountValidationError());
        Assert.NotNull(draft.GetMnemonicValidationError());
        Assert.NotNull(draft.GetImageUrlValidationError());
        Assert.NotNull(draft.GetStrokeAnimationUrlValidationError());
        Assert.NotNull(draft.GetAudioUrlValidationError());
        Assert.False(draft.TryValidateForSave(out var errCode, out _));
        Assert.Equal("invalid-stroke-count", errCode);
    }
}

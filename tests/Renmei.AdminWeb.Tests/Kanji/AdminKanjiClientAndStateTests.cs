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
        public List<(int KanjiId, int Version, string ETag, string? Reason)> Rollbacks { get; } = [];

        public AdminKanjiQuery? LastQuery => Queries.Count == 0 ? null : Queries[^1];

        public Func<AdminKanjiQuery, AdminKanjiOperationResult<AdminPagedKanjiDto>> OnList { get; set; } =
            q => AdminKanjiOperationResult<AdminPagedKanjiDto>.Success(
                new AdminPagedKanjiDto([], q.Page, q.PageSize, 0, 0));

        public Func<int, AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> OnGetDetail { get; set; } =
            id => AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.NotFound, "Not found", "kanji-not-found");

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
    [InlineData(HttpStatusCode.Unauthorized, null, AdminKanjiOperationError.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, null, AdminKanjiOperationError.Forbidden)]
    [InlineData(HttpStatusCode.NotFound, "kanji-not-found", AdminKanjiOperationError.NotFound)]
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
}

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
        public List<(HttpMethod Method, Uri? Uri)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.RequestUri));
            return Task.FromResult(responder(request));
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

        public AdminKanjiQuery? LastQuery => Queries.Count == 0 ? null : Queries[^1];

        public Func<AdminKanjiQuery, AdminKanjiOperationResult<AdminPagedKanjiDto>> OnList { get; set; } =
            q => AdminKanjiOperationResult<AdminPagedKanjiDto>.Success(
                new AdminPagedKanjiDto([], q.Page, q.PageSize, 0, 0));

        public Task<AdminKanjiOperationResult<AdminPagedKanjiDto>> ListKanjiAsync(
            AdminKanjiQuery query,
            CancellationToken ct = default)
        {
            Queries.Add(query);
            return Task.FromResult(OnList(query));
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
}

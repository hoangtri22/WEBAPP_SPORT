using System.Net;
using System.Net.Http.Json;
using SportShop.Contracts.Catalog;
using SportShop.Contracts.Common;
using SportShop.Contracts.Customer;
using SportShop.Mobile.Services;
using SportShop.Mobile.ViewModels;
using Xunit;

namespace SportShop.Mobile.Tests;

// Test API và ViewModel của khuyến mãi, trang thông tin, đánh giá.
public sealed class ContentTests
{
    // Kiểm tra nội dung công khai không dùng client đăng nhập và slug được mã hóa.
    [Fact]
    public async Task PublicContentNeverUsesAuthorizedClientAndSlugsAreEncoded()
    {
        var publicHandler = new Handler(_ => Json(new ContentPageDetail("HỖ TRỢ", "Size", "Chọn size", [])));
        var privateHandler = new Handler(_ => throw new InvalidOperationException("Public content cannot require authentication."));
        var api = new ContentApi(Client(publicHandler), Client(privateHandler));
        var result = await api.GetPageAsync("chon size/?");
        Assert.Equal("Size", result.Title);
        Assert.EndsWith("api/v1/pages/chon%20size%2F%3F", publicHandler.Paths.Single(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(privateHandler.Paths);
    }

    // Kiểm tra phản hồi cá nhân dùng client đăng nhập và lọc theo sản phẩm trước khi phân trang.
    [Fact]
    public async Task FeedbackUsesPrivateClientAndFiltersHistoryBeforePaging()
    {
        var publicHandler = new Handler(_ => throw new InvalidOperationException("Feedback must use authorized client."));
        var privateHandler = new Handler(_ => Json(new PagedResponse<FeedbackResponse>([], 2, 20, 35)));
        var api = new ContentApi(Client(publicHandler), Client(privateHandler));
        await api.GetMyFeedbackAsync(7, 2);
        Assert.Contains("productId=7&page=2&pageSize=20", privateHandler.Paths.Single());
    }

    // Kiểm tra JSON hỏng và máy chủ 503 đều thành lỗi có thể thử lại.
    [Fact]
    public async Task InvalidJsonAndUnavailableServerProduceRetryableContentErrors()
    {
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{bad-json") });
        var api = new ContentApi(Client(handler), Client(handler));
        Assert.Contains("chưa hợp lệ", (await Assert.ThrowsAsync<ContentException>(() => api.GetPromotionsAsync())).Message);
        handler.Response = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        Assert.Contains("thử lại", (await Assert.ThrowsAsync<ContentException>(() => api.GetPagesAsync())).Message);
    }

    // Kiểm tra dữ liệu đánh giá sai thì báo lỗi, không làm hỏng trang.
    [Theory]
    [InlineData("{\"items\":null,\"page\":1,\"pageSize\":20,\"totalItems\":0,\"averageStars\":null}")]
    [InlineData("{\"items\":[{\"id\":1,\"author\":\"Khách\",\"stars\":99,\"content\":\"Tốt\",\"sentAt\":\"2026-11-08T00:00:00Z\"}],\"page\":1,\"pageSize\":20,\"totalItems\":1,\"averageStars\":5}")]
    [InlineData("{\"items\":[null],\"page\":1,\"pageSize\":20,\"totalItems\":1,\"averageStars\":5}")]
    public async Task MalformedReviewPayloadIsReportedWithoutCrashingPage(string payload)
    {
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json") });
        var api = new ContentApi(Client(handler), Client(handler));
        Assert.Contains("chưa hợp lệ", (await Assert.ThrowsAsync<ContentException>(() => api.GetReviewsAsync(7, 1))).Message);
    }

    // Kiểm tra trang thông tin thiếu mục hoặc đoạn văn thì báo lỗi.
    [Theory]
    [InlineData("{\"eyebrow\":\"Hỗ trợ\",\"title\":\"Size\",\"intro\":\"Nội dung\",\"sections\":null}")]
    [InlineData("{\"eyebrow\":\"Hỗ trợ\",\"title\":\"Size\",\"intro\":\"Nội dung\",\"sections\":[{\"heading\":\"Giày\",\"paragraphs\":null}]}")]
    public async Task MalformedPageSectionsAreReportedAsContentErrors(string payload)
    {
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json") });
        var api = new ContentApi(Client(handler), Client(handler));
        Assert.Contains("chưa hợp lệ", (await Assert.ThrowsAsync<ContentException>(() => api.GetPageAsync("chon-size"))).Message);
    }

    // Kiểm tra khách chưa đăng nhập xem và tải thêm đánh giá, không gọi API cá nhân.
    [Fact]
    public async Task GuestCanReadAndPaginatePublicReviewsWithoutAccountRequests()
    {
        var api = new FakeContent();
        var vm = new ReviewsViewModel(api, new Session(false));
        await vm.LoadAsync(7, "Giày chạy");
        Assert.Single(vm.Reviews);
        Assert.True(vm.HasMore);
        Assert.True(vm.IsGuest);
        Assert.False(vm.CanSend);
        Assert.Equal(0, api.AccountCalls);
        await vm.LoadMoreAsync();
        Assert.Equal(2, vm.Reviews.Count);
        Assert.False(vm.HasMore);
        Assert.Equal([1, 2], api.ReviewPages);
    }

    // Kiểm tra tải thêm lỗi thì giữ đánh giá đang có và thử lại đúng trang đó.
    [Fact]
    public async Task FailedAppendPreservesExistingReviewsAndRetriesTheSamePage()
    {
        var api = new FakeContent();
        var vm = new ReviewsViewModel(api, new Session(false));
        await vm.LoadAsync(7, "Giày");
        api.FailAppend = true;
        await vm.LoadMoreAsync();
        Assert.True(vm.HasError);
        Assert.Single(vm.Reviews);
        api.FailAppend = false;
        await vm.LoadMoreAsync();
        Assert.Equal([1, 2, 2], api.ReviewPages);
        Assert.Equal(2, vm.Reviews.Count);
    }

    // Kiểm tra chưa mua thì không gửi được nhưng vẫn xem được phản hồi cũ của mình.
    [Fact]
    public async Task NotPurchasedCannotSendAndHistoryStillShowsPrivateReview()
    {
        var api = new FakeContent { Eligible = false };
        var vm = new ReviewsViewModel(api, new Session(true));
        await vm.LoadAsync(7, "Giày");
        Assert.False(vm.IsEligible);
        Assert.Single(vm.MyReviews);
        vm.Content = "Đánh giá";
        await vm.SendAsync();
        Assert.Null(api.Sent);
        Assert.True(vm.HasError);
    }

    // Kiểm tra số sao hoặc nội dung sai thì không gửi lên API.
    [Theory]
    [InlineData(0, "Đánh giá")]
    [InlineData(6, "Đánh giá")]
    [InlineData(5, "   ")]
    public async Task InvalidReviewDoesNotReachServer(int stars, string content)
    {
        var api = new FakeContent();
        var vm = new ReviewsViewModel(api, new Session(true));
        await vm.LoadAsync(7, "Giày");
        (vm.Stars, vm.Content) = (stars, content);
        await vm.SendAsync();
        Assert.Null(api.Sent);
        Assert.True(vm.HasError);
    }

    // Kiểm tra gửi xong thì xóa form, tải lại lỗi cũng không mời gửi lại.
    [Fact]
    public async Task SentReviewClearsFormAndDoesNotInviteDuplicateSubmissionWhenRefreshFails()
    {
        var api = new FakeContent { FailPublicAfterSend = true };
        var vm = new ReviewsViewModel(api, new Session(true));
        await vm.LoadAsync(7, "Giày");
        vm.Content = "  Sản phẩm tốt  ";
        vm.Stars = 4;
        await vm.SendAsync();
        Assert.Equal(new FeedbackRequest(7, 4, "Sản phẩm tốt"), api.Sent);
        Assert.Equal("", vm.Content);
        Assert.True(vm.HasStatus);
        Assert.False(vm.HasError);
        Assert.Single(vm.MyReviews);
    }

    // Kiểm tra gửi lỗi thì giữ nội dung đang viết; lỗi dữ liệu cá nhân không che đánh giá công khai.
    [Fact]
    public async Task FailedSendKeepsDraftAndAccountNetworkErrorDoesNotHidePublicReviews()
    {
        var api = new FakeContent { SendFailure = true };
        var vm = new ReviewsViewModel(api, new Session(true));
        await vm.LoadAsync(7, "Giày");
        vm.Content = "Nội dung đang viết";
        await vm.SendAsync();
        Assert.Equal("Nội dung đang viết", vm.Content);
        Assert.True(vm.HasError);
        api.AccountFailure = true;
        await vm.RefreshAsync();
        Assert.Single(vm.Reviews);
        Assert.True(vm.HasAccountError);
        Assert.False(vm.HasError);
        Assert.Contains("Chưa kiểm tra", vm.EligibilityText);
    }

    // Kiểm tra lỗi đánh giá công khai không chặn xem phản hồi của mình.
    [Fact]
    public async Task PublicReviewOutageDoesNotPreventReadingPrivateHistory()
    {
        var api = new FakeContent { PublicFailure = true };
        var vm = new ReviewsViewModel(api, new Session(true));
        await vm.LoadAsync(7, "Giày");
        Assert.True(vm.HasError);
        Assert.True(vm.IsEligible);
        Assert.Single(vm.MyReviews);
    }

    // Kiểm tra mở trang thông tin khác bị lỗi thì giữ trang đang xem.
    [Fact]
    public async Task InfoFailureDoesNotReplaceAnAlreadyVisiblePage()
    {
        var api = new FakeContent();
        var vm = new InfoPagesViewModel(api);
        await vm.LoadAsync("chon-size");
        api.PageFailure = true;
        await vm.LoadAsync("doi-tra");
        Assert.Equal("chon-size", vm.CurrentSlug);
        Assert.Equal("Size", vm.Current!.Title);
        Assert.True(vm.HasError);
    }

    // Kiểm tra trang khuyến mãi có trạng thái trống và lỗi, không dùng dữ liệu mẫu.
    [Fact]
    public async Task PromotionsExposeEmptyAndRetryStatesWithoutDemoData()
    {
        var api = new FakeContent();
        var vm = new PromotionsViewModel(api);
        await vm.LoadAsync();
        Assert.True(vm.ShowEmpty);
        api.PromoFailure = true;
        await vm.LoadAsync();
        Assert.True(vm.HasError);
        Assert.False(vm.ShowEmpty);
        Assert.Empty(vm.Promotions);
        Assert.Empty(vm.Campaigns);
    }

    // Kiểm tra PromotionsViewModel hiển thị đủ 3 nhóm chiến dịch (voucher, mức đơn, SP giảm trực tiếp) và CartLineItem giữ giá gốc khi giảm SP.
    [Fact]
    public async Task PromotionsAndCartItemsExposeThreePartCampaignsAndProductDiscounts()
    {
        var now = DateTimeOffset.UtcNow;
        var prod = new ProductSummaryDto(7, "Giày chạy Sport", 1, "Giày", "đôi", "/images/g.jpg", 800000m, 800000m, true, "VND", 1000000m, 1000000m, 20m);
        var card = new ProductCard(prod);
        Assert.True(card.HasDiscount);
        Assert.Equal("-20%", card.SaleBadgeText);
        Assert.Equal("1.000.000 ₫", card.OriginalPriceText);

        var line = new CartLineItem(new SportShop.Contracts.Commerce.CartItemDto(11, 7, "Giày chạy Sport", "42", "Đen", null, 800000m, 2, 5, 1600000m, true, 1000000m, 20m));
        Assert.True(line.HasDiscount);
        Assert.Equal("-20%", line.SaleBadgeText);
        Assert.Equal("1.000.000 ₫", line.OriginalUnitPriceText);

        var api = new FakeContent
        {
            Campaigns =
            [
                new PromotionCampaignDto(1, "Siêu hội thể thao", now.AddDays(-1), now.AddDays(5), 100000m, "vang", 2, 10,
                    [new PromotionDto(1, "SPORT15", "Siêu hội thể thao", 15m, 100000m, "vang", 2, now.AddDays(-1), now.AddDays(5))],
                    [new PromotionOrderTierDto(1000000m, 10m)],
                    [prod])
            ]
        };
        var vm = new PromotionsViewModel(api);
        await vm.LoadAsync();
        Assert.True(vm.HasCampaigns);
        Assert.False(vm.ShowEmpty);
        var campaign = Assert.Single(vm.Campaigns);
        Assert.True(campaign.HasVouchers);
        Assert.True(campaign.HasOrderTiers);
        Assert.True(campaign.HasProducts);
        Assert.Equal("SPORT15", campaign.Vouchers[0].Code);
        Assert.Equal("Đơn từ 1.000.000₫", campaign.OrderTiers[0].Title);
        Assert.Equal("-20%", campaign.Products[0].SaleBadgeText);
    }

    private static HttpClient Client(HttpMessageHandler handler) => new(handler) { BaseAddress = new Uri("https://shop.test/") };
    private static HttpResponseMessage Json<T>(T body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    // HttpMessageHandler giả ghi lại đường dẫn đã gọi.
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Response { get; set; } = response;
        public List<string> Paths { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Paths.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(Response(request));
        }
    }

    // IContentApi giả, giả lỗi theo cài đặt.
    private sealed class FakeContent : IContentApi
    {
        public List<int> ReviewPages { get; } = [];
        public int AccountCalls { get; private set; }
        public bool Eligible { get; set; } = true;
        public bool FailAppend { get; set; }
        public bool FailPublicAfterSend { get; set; }
        public bool PublicFailure { get; set; }
        public bool AccountFailure { get; set; }
        public bool SendFailure { get; set; }
        public bool PageFailure { get; set; }
        public bool PromoFailure { get; set; }
        public IReadOnlyList<PromotionCampaignDto> Campaigns { get; set; } = [];
        public FeedbackRequest? Sent { get; private set; }
        public Task<IReadOnlyList<PromotionDto>> GetPromotionsAsync(CancellationToken cancellationToken = default)
            => PromoFailure ? throw new ContentException("Mất mạng") : Task.FromResult<IReadOnlyList<PromotionDto>>([]);
        public Task<IReadOnlyList<PromotionCampaignDto>> GetPromotionCampaignsAsync(CancellationToken cancellationToken = default)
            => PromoFailure ? throw new ContentException("Mất mạng") : Task.FromResult(Campaigns);
        public Task<IReadOnlyList<ContentPageSummary>> GetPagesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ContentPageSummary>>([]);
        public Task<ContentPageDetail> GetPageAsync(string slug, CancellationToken cancellationToken = default)
            => PageFailure ? throw new ContentException("Mất mạng") : Task.FromResult(new ContentPageDetail("HỖ TRỢ", "Size", "Chọn size", []));
        public Task<ProductReviewsResponse> GetReviewsAsync(int productId, int page, CancellationToken cancellationToken = default)
        {
            ReviewPages.Add(page);
            if (PublicFailure || FailAppend && page == 2 || FailPublicAfterSend && Sent is not null) throw new ContentException("Mất mạng");
            return Task.FromResult(new ProductReviewsResponse([new ProductReviewDto(page, "Khách hàng", 5, "Tốt", DateTimeOffset.UtcNow, null)], page, 1, 2, 5));
        }
        public Task<IReadOnlyList<EligibleProductResponse>> GetEligibleProductsAsync(CancellationToken cancellationToken = default)
        {
            AccountCalls++;
            if (AccountFailure) throw new ContentException("Mất mạng");
            return Task.FromResult<IReadOnlyList<EligibleProductResponse>>(Eligible ? [new(7, "Giày")] : []);
        }
        public Task<PagedResponse<FeedbackResponse>> GetMyFeedbackAsync(int productId, int page, CancellationToken cancellationToken = default)
        {
            AccountCalls++;
            return Task.FromResult(new PagedResponse<FeedbackResponse>([new(88, productId, "Giày", 5, "Riêng tư", DateTimeOffset.UtcNow, "moi", null)], page, 20, 1));
        }
        public Task SendFeedbackAsync(FeedbackRequest request, CancellationToken cancellationToken = default)
        {
            if (SendFailure) throw new ContentException("Gửi thất bại");
            Sent = request;
            return Task.CompletedTask;
        }
    }

    // ISessionManager giả theo trạng thái đăng nhập.
    private sealed class Session(bool signedIn) : ISessionManager
    {
        public bool IsSignedIn => signedIn;
        public event Action? Expired { add { } remove { } }
        public Task<bool> RestoreAsync(CancellationToken cancellationToken) => Task.FromResult(signedIn);
        public Task StartAsync(TokenResponse tokens) => Task.CompletedTask;
        public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);
        public Task<string?> RenewAsync(string rejectedAccessToken, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
        public Task SignOutAsync() => Task.CompletedTask;
    }
}

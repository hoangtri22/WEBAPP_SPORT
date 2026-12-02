using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SportShop.Application.Catalog;
using SportShop.Application.Health;
using SportShop.Contracts.Catalog;
using SportShop.Contracts.Common;

namespace SportShop.Api.Tests;

// Dựng API test dùng catalog giả.
internal sealed class CatalogApiFactory(
    bool replaceDatabaseServices = true,
    string environment = "Development",
    string mediaBaseUrl = "http://localhost:5080") : WebApplicationFactory<SportShop.Api.Controllers.ProductsController>
{
    public FakeCatalogReader Reader { get; } = new();
    public FakeDatabaseReadiness Readiness { get; } = new();

    // Thay dịch vụ thật bằng bản giả và cấu hình test.
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = "",
                ["Media:PublicBaseUrl"] = mediaBaseUrl,
                ["Database:TimeZoneId"] = "Asia/Ho_Chi_Minh"
            }));
        if (replaceDatabaseServices)
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ICatalogReader>();
                services.RemoveAll<IDatabaseReadiness>();
                services.AddSingleton<ICatalogReader>(Reader);
                services.AddSingleton<IDatabaseReadiness>(Readiness);
            });
        }
    }

    // Tạo HttpClient không tự chuyển hướng.
    public HttpClient Client() => CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        BaseAddress = new Uri(environment == "Production" ? "https://localhost:5081" : "http://localhost:5080")
    });
}

// ICatalogReader giả trả dữ liệu cố định.
internal sealed class FakeCatalogReader : ICatalogReader
{
    public Exception? Failure { get; set; }
    public ProductSearch? LastSearch { get; private set; }
    public int ProductListCalls { get; private set; }
    public bool? LastOptionsInStockOnly { get; private set; }
    public string? ImagePath { get; set; } = "/images/giay-pegasus.jpg";
    public string? VariantImagePath { get; set; } = "/uploads/unavailable-test-fixture-731a9820.jpg";

    CatalogProduct Product => new(7, "Giày chạy bộ", 2, "Giày", "đôi", "Mô tả sản phẩm", ImagePath, 1200000m, 1300000m, 4);

    // Ném lỗi đã cài sẵn để thử xử lý lỗi.
    void ThrowIfFailed()
    {
        if (Failure is not null) throw Failure;
    }

    // Trả danh mục giả.
    public Task<IReadOnlyList<CategoryDto>> CategoriesAsync(CancellationToken cancellationToken)
    {
        ThrowIfFailed();
        return Task.FromResult<IReadOnlyList<CategoryDto>>([new(2, "Giày", 1)]);
    }

    // Trả danh sách sản phẩm giả và ghi lại điều kiện tìm.
    public Task<PagedResponse<CatalogProduct>> ProductsAsync(ProductSearch search, CancellationToken cancellationToken)
    {
        ThrowIfFailed();
        ProductListCalls++;
        LastSearch = search;
        if (search.ExcludeProductId.HasValue)
        {
            CatalogProduct[] candidates = [Product, Product with { Id = 8 }, Product with { Id = 9, CategoryId = 3 }];
            var related = candidates.Where(product => product.Id != search.ExcludeProductId
                && product.CategoryId == search.CategoryId).Take(search.PageSize).ToArray();
            return Task.FromResult(new PagedResponse<CatalogProduct>(related, search.Page, search.PageSize, related.Length));
        }
        IReadOnlyList<CatalogProduct> products = search.Page == 1 ? [Product] : [];
        return Task.FromResult(new PagedResponse<CatalogProduct>(products, search.Page, search.PageSize, 23));
    }

    // Ghi nhận lựa chọn tồn kho và trả size/màu cho kiểm thử contract HTTP.
    public Task<ProductFilterOptionsDto> FilterOptionsAsync(bool inStockOnly, CancellationToken cancellationToken)
    {
        ThrowIfFailed();
        LastOptionsInStockOnly = inStockOnly;
        return Task.FromResult(new ProductFilterOptionsDto(["42", "43"], ["Xanh", "Đen"]));
    }

    // Trả chi tiết sản phẩm giả.
    public Task<CatalogProductDetail?> ProductAsync(int productId, CancellationToken cancellationToken)
    {
        ThrowIfFailed();
        return Task.FromResult(productId == 7
            ? new CatalogProductDetail(Product,
                [new(12, "42", "Xanh", 1200000m, 4, VariantImagePath), new(13, "43", "Đen", 1300000m, 0, null)])
            : null);
    }

    // Trả khuyến mãi giả.
    public Task<IReadOnlyList<CatalogPromotion>> PromotionsAsync(CancellationToken cancellationToken)
    {
        ThrowIfFailed();
        return Task.FromResult<IReadOnlyList<CatalogPromotion>>(
            [new(3, "SPORT5", "Ưu đãi thể thao", 5m, 50000m, null, 1,
                new DateTime(2026, 10, 1), new DateTime(2026, 10, 31, 23, 59, 59))]);
    }

    // Trả danh sách chiến dịch khuyến mãi hợp nhất giả.
    public Task<IReadOnlyList<CatalogPromotionCampaign>> PromotionCampaignsAsync(CancellationToken cancellationToken)
    {
        ThrowIfFailed();
        var start = new DateTime(2026, 10, 1);
        var end = new DateTime(2026, 10, 31, 23, 59, 59);
        return Task.FromResult<IReadOnlyList<CatalogPromotionCampaign>>(
            [new(3, "Ưu đãi thể thao", start, end, 50000m, null, 1, 9,
                [new(3, "SPORT5", "Ưu đãi thể thao", 5m, 50000m, null, 1, start, end)],
                [new(1000000m, 8m)],
                [Product])]);
    }

    // Trả sở thích giả.
    public Task<IReadOnlyList<InterestDto>> InterestsAsync(CancellationToken cancellationToken)
    {
        ThrowIfFailed();
        return Task.FromResult<IReadOnlyList<InterestDto>>([new(1, "Chạy bộ")]);
    }

    // Trả phương thức thanh toán giả.
    public Task<IReadOnlyList<PaymentMethodDto>> PaymentMethodsAsync(CancellationToken cancellationToken)
    {
        ThrowIfFailed();
        return Task.FromResult<IReadOnlyList<PaymentMethodDto>>([new(1, "cod", "Thanh toán khi nhận hàng")]);
    }
}

// IDatabaseReadiness giả để thử CSDL lỗi.
internal sealed class FakeDatabaseReadiness : IDatabaseReadiness
{
    public Exception? Failure { get; set; }

    // Ném lỗi đã cài sẵn hoặc báo thành công.
    public Task CheckAsync(CancellationToken cancellationToken) => Failure is not null
        ? Task.FromException(Failure)
        : Task.CompletedTask;
}

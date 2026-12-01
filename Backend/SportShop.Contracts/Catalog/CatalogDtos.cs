namespace SportShop.Contracts.Catalog;

// Danh mục và số sản phẩm.
public sealed record CategoryDto(int Id, string Name, int ProductCount);
// Giá trị size/màu thực tế từ biến thể của sản phẩm công khai.
public sealed record ProductFilterOptionsDto(IReadOnlyList<string> Sizes, IReadOnlyList<string> Colors);
// Một sở thích thể thao.
public sealed record InterestDto(int Id, string Name);
// Một phương thức thanh toán.
public sealed record PaymentMethodDto(int Id, string Code, string Name);

// Sản phẩm trong danh sách trả cho app.
public sealed record ProductSummaryDto(
    int Id, string Name, int CategoryId, string CategoryName, string Unit,
    string? ImageUrl, decimal? MinPrice, decimal? MaxPrice, bool InStock,
    string Currency = "VND", decimal? OriginalMinPrice = null, decimal? OriginalMaxPrice = null,
    decimal SalePercent = 0m);

// Một biến thể trong chi tiết sản phẩm trả cho app.
public sealed record ProductVariantDto(
    int Id, string? Size, string? Color, decimal Price, int Stock, string? ImageUrl,
    decimal? OriginalPrice = null, decimal SalePercent = 0m);

// Chi tiết sản phẩm trả cho app.
public sealed record ProductDetailDto(
    int Id, string Name, int CategoryId, string CategoryName, string Unit,
    string? Description, string? ImageUrl, decimal? MinPrice, decimal? MaxPrice,
    bool InStock, IReadOnlyList<ProductVariantDto> Variants, string Currency = "VND",
    decimal? OriginalMinPrice = null, decimal? OriginalMaxPrice = null, decimal SalePercent = 0m);

// Chương trình khuyến mãi trả cho app.
public sealed record PromotionDto(
    int PromotionId, string Code, string Name, decimal Percent, decimal? MaxDiscount,
    string? RequiredTier, int? PerCustomerLimit, DateTimeOffset StartsAt,
    DateTimeOffset EndsAt);

// Mức giảm theo giá trị đơn hàng trong một CTKM.
public sealed record PromotionOrderTierDto(decimal MinOrderAmount, decimal Percent);

// Chiến dịch khuyến mãi hợp nhất gồm 3 nhóm ưu đãi: voucher, mức đơn và sản phẩm giảm trực tiếp.
public sealed record PromotionCampaignDto(
    int Id, string Name, DateTimeOffset StartsAt, DateTimeOffset EndsAt,
    decimal? MaxDiscount, string? RequiredTier, int? PerCustomerLimit, int? RemainingUses,
    IReadOnlyList<PromotionDto> Vouchers,
    IReadOnlyList<PromotionOrderTierDto> OrderTiers,
    IReadOnlyList<ProductSummaryDto> Products);

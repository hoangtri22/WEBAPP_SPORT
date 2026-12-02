using SportShop.Api.Media;
using SportShop.Application.Catalog;
using SportShop.Contracts.Catalog;

namespace SportShop.Api.Catalog;

// Đổi dữ liệu ICatalogReader sang DTO trả cho app.
internal static class CatalogMapping
{
    // Đổi CatalogProduct sang ProductSummaryDto, đường dẫn ảnh qua MediaUrlResolver.Resolve().
    public static ProductSummaryDto Summary(CatalogProduct product, MediaUrlResolver media) => new(
        product.Id, product.Name, product.CategoryId, product.CategoryName, product.Unit,
        media.Resolve(product.ImagePath), product.MinPrice, product.MaxPrice, product.Stock > 0,
        "VND", product.OriginalMinPrice, product.OriginalMaxPrice, product.SalePercent);

    // Đổi CatalogProductDetail sang ProductDetailDto kèm biến thể, đường dẫn ảnh qua MediaUrlResolver.Resolve().
    public static ProductDetailDto Detail(CatalogProductDetail detail, MediaUrlResolver media)
    {
        var product = detail.Product;
        return new(product.Id, product.Name, product.CategoryId, product.CategoryName, product.Unit,
            product.Description, media.Resolve(product.ImagePath), product.MinPrice, product.MaxPrice,
            product.Stock > 0, detail.Variants.Select(variant => new ProductVariantDto(
                variant.Id, variant.Size, variant.Color, variant.Price, variant.Stock,
                media.Resolve(variant.ImagePath), variant.OriginalPrice, variant.SalePercent)).ToArray(),
            "VND", product.OriginalMinPrice, product.OriginalMaxPrice, product.SalePercent);
    }

    // Đổi CatalogPromotion sang PromotionDto.
    public static PromotionDto Promotion(CatalogPromotion promotion, ICatalogClock clock) => new(
        promotion.PromotionId, promotion.Code, promotion.Name, promotion.Percent,
        promotion.MaxDiscount, promotion.RequiredTier, promotion.PerCustomerLimit,
        clock.WithOffset(promotion.StartsAt), clock.WithOffset(promotion.EndsAt));

    // Đổi CatalogPromotionCampaign sang PromotionCampaignDto (gồm voucher, mức đơn và sản phẩm giảm trực tiếp).
    public static PromotionCampaignDto Campaign(CatalogPromotionCampaign campaign, MediaUrlResolver media, ICatalogClock clock) => new(
        campaign.Id, campaign.Name, clock.WithOffset(campaign.StartsAt), clock.WithOffset(campaign.EndsAt),
        campaign.MaxDiscount, campaign.RequiredTier, campaign.PerCustomerLimit, campaign.RemainingUses,
        campaign.Vouchers.Select(v => Promotion(v, clock)).ToArray(),
        campaign.OrderTiers.Select(t => new PromotionOrderTierDto(t.MinOrderAmount, t.Percent)).ToArray(),
        campaign.Products.Select(p => Summary(p, media)).ToArray());
}

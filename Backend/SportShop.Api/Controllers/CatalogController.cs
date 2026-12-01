using Microsoft.AspNetCore.Mvc;
using SportShop.Api.Catalog;
using SportShop.Api.Media;
using SportShop.Application.Catalog;
using SportShop.Contracts.Catalog;

namespace SportShop.Api.Controllers;

// API danh mục, sở thích, phương thức thanh toán, khuyến mãi; đọc qua ICatalogReader.
[ApiController, Route("api/v1")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
public sealed class CatalogController(ICatalogReader reader, ICatalogClock clock, MediaUrlResolver media) : ControllerBase
{
    /// <summary>Danh mục và số sản phẩm đang bán còn tồn kho, đọc qua ICatalogReader.CategoriesAsync().</summary>
    [HttpGet("categories")]
    [ProducesResponseType<IReadOnlyList<CategoryDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<CategoryDto>>> Categories(CancellationToken cancellationToken)
        => Ok(await reader.CategoriesAsync(cancellationToken));

    /// <summary>Voucher đang hiệu lực và còn lượt, đọc qua ICatalogReader.PromotionsAsync(); chưa xác nhận điều kiện riêng của khách.</summary>
    [HttpGet("promotions")]
    [ProducesResponseType<IReadOnlyList<PromotionDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PromotionDto>>> Promotions(CancellationToken cancellationToken)
    {
        var promotions = await reader.PromotionsAsync(cancellationToken);
        return Ok(promotions.Select(promotion => CatalogMapping.Promotion(promotion, clock)).ToArray());
    }

    /// <summary>Các chương trình khuyến mãi đang hiệu lực kèm 3 nhóm ưu đãi (voucher, mức hóa đơn, sản phẩm giảm giá).</summary>
    [HttpGet("promotions/campaigns")]
    [ProducesResponseType<IReadOnlyList<PromotionCampaignDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PromotionCampaignDto>>> PromotionCampaigns(CancellationToken cancellationToken)
    {
        var campaigns = await reader.PromotionCampaignsAsync(cancellationToken);
        return Ok(campaigns.Select(campaign => CatalogMapping.Campaign(campaign, media, clock)).ToArray());
    }

    /// <summary>Danh sách sở thích thể thao cho hồ sơ khách hàng, đọc qua ICatalogReader.InterestsAsync().</summary>
    [HttpGet("interests")]
    [ProducesResponseType<IReadOnlyList<InterestDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<InterestDto>>> Interests(CancellationToken cancellationToken)
        => Ok(await reader.InterestsAsync(cancellationToken));

    /// <summary>Các phương thức thanh toán đang hoạt động, đọc qua ICatalogReader.PaymentMethodsAsync() (thanh toán mô phỏng như web).</summary>
    [HttpGet("payment-methods")]
    [ProducesResponseType<IReadOnlyList<PaymentMethodDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PaymentMethodDto>>> PaymentMethods(CancellationToken cancellationToken)
        => Ok(await reader.PaymentMethodsAsync(cancellationToken));
}

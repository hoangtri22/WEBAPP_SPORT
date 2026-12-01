using SportShop.Api.Media;
using SportShop.Application.Catalog;
using SportShop.Contracts.Commerce;
using SportShop.CustomerWeb.Models;

namespace SportShop.Api.Controllers;

// Đổi dữ liệu ShopStore sang DTO giỏ hàng, voucher, đơn hàng trả cho app.
internal static class CommerceMapping
{
    // Đổi các dòng ShopStore.CartLines() sang CartDto, đường dẫn ảnh qua MediaUrlResolver.Resolve().
    internal static CartDto Cart(IReadOnlyList<CartLine> lines, MediaUrlResolver media,
        AppliedOrderPromo? promo = null, CartUpsell? upsell = null) => new(
        lines.Select(line => new CartItemDto(line.VariantId, line.ProductId, line.Name, line.Size, line.Color,
            media.Resolve(line.Image), line.Price, line.Qty, line.Stock, line.Amount, line.Enough,
            line.OriginalPrice, line.SalePercent)).ToArray(),
        lines.Sum(line => line.Qty),
        lines.Sum(line => line.Amount),
        OrderPromo(promo),
        Upsell(upsell, media));
    // Đổi AppliedOrderPromo của ShopStore sang AppliedOrderPromoDto.
    internal static AppliedOrderPromoDto? OrderPromo(AppliedOrderPromo? promo) =>
        promo is null ? null : new(promo.Name, promo.Discount);
    // Đổi CartUpsell của ShopStore sang CartUpsellDto, đường dẫn ảnh qua MediaUrlResolver.Resolve().
    internal static CartUpsellDto? Upsell(CartUpsell? upsell, MediaUrlResolver media) =>
        upsell is null ? null : new(
            upsell.Name,
            upsell.Missing,
            upsell.Percent,
            upsell.Discount,
            upsell.Items.Select(p => new UpsellItemDto(p.ProductId, p.Name, media.Resolve(p.Image), p.Price, p.VariantId)).ToArray());
    // Đổi UsablePromo của ShopStore sang EligibleVoucherDto.
    internal static EligibleVoucherDto Voucher(UsablePromo item, ICatalogClock clock) => new(item.Promo.Code, item.Promo.Name,
        item.Promo.Percent, item.Promo.MaxDiscount, item.Promo.Tier, clock.WithOffset(item.Promo.End), item.Discount);
    // Đổi MyOrder (ShopStore.Orders()) sang OrderDto, đường dẫn ảnh qua MediaUrlResolver.Resolve().
    internal static OrderDto Order(MyOrder order, MediaUrlResolver media, ICatalogClock clock) => new(order.Id, order.Code, clock.WithOffset(order.Date),
        order.Status, order.StatusText, order.PayStatus, order.PayMethod,
        new(order.Receiver, order.Phone, order.Address), order.CancelReason, order.Carrier, order.Tracking,
        order.Subtotal, order.Discount, order.Ship, order.Total, order.Invoice, order.CanCancel,
        order.Lines.Select(line => new OrderItemDto(line.ProductId, line.Name, line.Label, line.Qty,
            line.Price, line.Amount, media.Resolve(line.Image))).ToArray());
}

using System.Globalization;
using SportShop.Contracts.Catalog;

namespace SportShop.Mobile.ViewModels;

// Một thẻ sản phẩm hiển thị trên MainPage.
public sealed class ProductCard(ProductSummaryDto product)
{
    public int Id => product.Id;
    public string Name => product.Name;
    public string CategoryName => product.CategoryName;
    public string? ImageUrl => product.ImageUrl;
    public bool InStock => product.InStock;
    public bool IsSoldOut => !product.InStock;
    public string StockText => product.InStock ? "Còn hàng" : "Tạm hết hàng";
    public string AccessibilityDescription => $"{Name}, {PriceText}, {StockText}";
    public string PriceText => product.MinPrice is { } price
        ? price.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " ₫"
        : "Liên hệ";
    public bool HasDiscount => product.SalePercent > 0 && product.OriginalMinPrice is { } orig && product.MinPrice is { } cur && cur < orig;
    public string OriginalPriceText => HasDiscount && product.OriginalMinPrice is { } orig
        ? orig.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " ₫"
        : "";
    public string SaleBadgeText => HasDiscount ? $"-{product.SalePercent:0.#}%" : "";
}

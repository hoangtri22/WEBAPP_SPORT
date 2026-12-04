namespace SportShop.CustomerWeb.Models;


// Loại sản phẩm kèm số sản phẩm.
public record ShopCategory(int Id, string Name, int Count);

// Sản phẩm hiển thị ở cửa hàng.
public record ShopProduct(int Id, string Name, string Category, string Unit, string? Description, string? Image, decimal? MinPrice, decimal? MaxPrice, int Stock,
    decimal? OriginalMinPrice = null, decimal? OriginalMaxPrice = null, decimal SalePercent = 0)
{
    public string PriceText => MinPrice == null ? "Liên hệ"
        : MinPrice == MaxPrice ? Fmt.Money(MinPrice.Value) : "Từ " + Fmt.Money(MinPrice.Value);
    public bool HasSale => SalePercent > 0 && OriginalMinPrice is decimal orig && MinPrice is decimal sale && orig > sale;
    public string OriginalPriceText => OriginalMinPrice == null ? ""
        : OriginalMinPrice == OriginalMaxPrice ? Fmt.Money(OriginalMinPrice.Value) : "Từ " + Fmt.Money(OriginalMinPrice.Value);
    public string SaleBadgeText => HasSale ? $"-{SalePercent:0.#}%" : "";
}

// Biến thể sản phẩm hiển thị ở cửa hàng.
public record ShopVariant(int Id, string? Size, string? Color, decimal Price, int Stock, string? Image = null,
    decimal? OriginalPrice = null, decimal SalePercent = 0)
{
    public string Label => string.Join(" / ", new[] { Size, Color }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public decimal OriginalUnitPrice => OriginalPrice ?? Price;
    public bool HasSale => SalePercent > 0 && OriginalUnitPrice > Price;
    public string OriginalPriceText => HasSale ? Fmt.Money(OriginalUnitPrice) : "";
}

// Một dòng giỏ hàng đã đọc giá và tồn kho.
public record CartLine(int VariantId, int ProductId, string Name, string? Size, string? Color, string? Image, decimal Price, int Qty, int Stock,
    decimal? OriginalPrice = null, decimal SalePercent = 0, bool OnSale = true)
{
    public decimal Amount => Price * Qty;
    public string Label => string.Join(" / ", new[] { Size, Color }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public bool Enough => Qty <= Stock;
    public decimal OriginalUnitPrice => OriginalPrice ?? Price;
    public bool HasSale => SalePercent > 0 && OriginalUnitPrice > Price;
    public string OriginalPriceText => HasSale ? Fmt.Money(OriginalUnitPrice) : "";
}

// Một dòng sản phẩm trong đơn của khách.
public record OrderLineView(string Name, string Label, int Qty, decimal Price, decimal Amount, string? Image, int ProductId);

// Đơn hàng hiện ở trang cá nhân của khách.
public class MyOrder
{
    public int Id { get; init; }
    public string Code => "DH" + Id.ToString("D5");
    public DateTime Date { get; init; }
    public string Status { get; init; } = "";
    public string PayStatus { get; init; } = "";
    public string PayMethod { get; init; } = "";
    public string Receiver { get; init; } = "";
    public string Phone { get; init; } = "";
    public string Address { get; init; } = "";
    public string? CancelReason { get; init; }
    public string? Carrier { get; init; }
    public string? Tracking { get; init; }
    public decimal Subtotal { get; init; }
    public decimal Discount { get; init; }
    public decimal Ship { get; init; }
    public decimal Total { get; init; }
    public string? Invoice { get; init; }
    public List<OrderLineView> Lines { get; init; } = [];

    public string StatusText => Status switch
    {
        "cho_xac_nhan" => "Chờ xác nhận",
        "dang_chuan_bi" => "Đang chuẩn bị hàng",
        "dang_giao" => "Đang giao hàng",
        "da_giao" => "Đã giao",
        _ => "Đã hủy",
    };
    public string StatusTone => Status switch { "da_giao" => "p-g", "da_huy" => "p-r", "dang_giao" => "p-b", _ => "p-o" };
    public string PayText => PayStatus == "da_thanh_toan" ? "Đã thanh toán" : "Chưa thanh toán";
    public bool CanCancel => Status == "cho_xac_nhan" && PayStatus != "da_thanh_toan";
    public int Step => Status switch { "cho_xac_nhan" => 0, "dang_chuan_bi" => 1, "dang_giao" => 2, "da_giao" => 3, _ => -1 };
}

// Thông tin một voucher.
public record PromoInfo(string Code, string Name, decimal Percent, decimal? MaxDiscount, string? Tier, DateTime End);
// Voucher khách dùng được kèm số tiền giảm.
public record UsablePromo(PromoInfo Promo, decimal Discount);
// Voucher đang chạy nhưng khách chưa dùng được cho đơn hiện tại, kèm lý do (thiếu tiền đơn, sai hạng, không còn là khách mới...).
public record UnavailablePromo(PromoInfo Promo, string Reason);

// Một mã voucher trong chiến dịch khuyến mãi tổng hợp.
public record CampaignVoucherView(string Code, decimal Percent);
// Một mức giảm theo giá trị hóa đơn trong chiến dịch khuyến mãi tổng hợp.
public record CampaignTierView(decimal Threshold, decimal Percent);
// Một chương trình khuyến mãi tổng hợp đang diễn ra (gồm đủ 3 phần: voucher, mức hóa đơn, sản phẩm giảm giá).
public record CampaignView(int Id, string Name, DateTime Start, DateTime End, decimal? MaxDiscount, string? Tier, int? PerCustomerLimit,
    List<CampaignVoucherView> Vouchers, List<CampaignTierView> Tiers, List<ShopProduct> Products);

// Mức giảm theo đơn của một chương trình khuyến mãi.
public record OrderPromo(int CtkmId, string Name, decimal Threshold, decimal Percent, decimal? MaxDiscount);

// Mức giảm theo đơn đang áp dụng.
public record AppliedOrderPromo(int CtkmId, string Name, decimal Discount);

// Sản phẩm gợi ý mua thêm ở giỏ hàng: VariantId chỉ có khi sản phẩm còn đúng 1 biến thể (app mobile dùng); AddVariantId là biến thể còn hàng rẻ nhất, web dùng cho nút Thêm vào giỏ.
public record UpsellItem(int ProductId, string Name, string? Image, decimal Price, int? VariantId, int AddVariantId = 0);

// Gợi ý mua thêm để đạt mức giảm kế tiếp.
public record CartUpsell(string Name, decimal Missing, decimal Percent, decimal Discount, List<UpsellItem> Items);

// Dữ liệu trang giỏ hàng (Views/Cart/Index.cshtml).
public record CartPageVm(List<CartLine> Lines, AppliedOrderPromo? Applied, CartUpsell? Upsell);

// Phương thức thanh toán.
public record PaymentMethod(int Id, string Name);

// Thông tin người nhận.
public record ReceiverInfo(string Name, string Phone, string Address);

// Lỗi nghiệp vụ khi đặt hàng, thông báo được hiện nguyên cho khách.
public class OrderError(string message) : Exception(message);

// Các hàm định dạng dữ liệu hiển thị ở web khách.
public static class Fmt
{
    static readonly System.Globalization.CultureInfo Vi = new("vi-VN");
    // Định dạng số tiền kiểu 1.000₫.
    public static string Money(decimal v) => string.Format(Vi, "{0:N0}₫", v);
    // Định dạng ngày dd/MM/yyyy.
    public static string Date(DateTime d) => d.ToString("dd/MM/yyyy", Vi);
    // Định dạng giờ và ngày.
    public static string Stamp(DateTime d) => d.ToString("HH:mm, dd/MM/yyyy", Vi);
}

// Một đánh giá công khai của sản phẩm (tên khách, số sao, nội dung, ngày gửi, trả lời của cửa hàng) cho trang chi tiết.
public record ProductReview(string Customer, int Stars, string Content, DateTime SentAt, string? Reply);

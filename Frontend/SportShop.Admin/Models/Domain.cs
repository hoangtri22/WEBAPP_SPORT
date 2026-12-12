using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Html;

namespace SportShop.Admin.Models;


// Loại sản phẩm (LOAI_SP).
public record Category(int Id, string Name);
// Một đơn dùng cho thẻ số liệu và biểu đồ của trang Báo cáo.
public record ReportOrder(DateTime Date, decimal Revenue, decimal Cost);
// Số liệu bán của một sản phẩm trên trang Báo cáo.
public record ReportProduct(string Name, int Qty, decimal Revenue, decimal Cost);
// Một hóa đơn dùng cho trang Thống kê doanh thu; EmpId null là đơn đặt online chưa gán nhân viên.
public record InvoiceRow(string Number, DateTime Date, decimal Total, string Employee, string Customer, int? EmpId = null, int CusId = 0);
// Một dòng hóa đơn dùng cho bảng theo sản phẩm, bảng theo danh mục và Top 10 sản phẩm bán chạy của trang Thống kê doanh thu; Cost là giá vốn cả dòng.
public record InvoiceLine(DateTime Date, string Product, decimal Amount, int Qty, string Category, decimal Cost = 0);
// Một phiếu nhập dùng để tính tổng chi.
public record ImportRow(DateTime Date, decimal Total);

// Biến thể sản phẩm (BIEN_THE_SP).
public record Variant(int Id, int ProductId, string? Size, string? Color, decimal Price, decimal Cost, int Stock);

// Sản phẩm (SAN_PHAM).
public record Product(int Id, string Category, string Name, string Unit, bool Visible, string Description, string? Image = null);

// Một dòng sản phẩm trong đơn (CHI_TIET_DON_HANG).
public record OrderLine(int VariantId, int Qty, decimal Price, decimal Discount, decimal Cost)
{
    public decimal Amount => Qty * Price - Discount;
}

// Đơn hàng (DON_HANG) kèm các dòng sản phẩm.
public record Order(
    int Id, string Code, int CustomerId, int? EmployeeId, DateTime Date,
    string Status, string PayStatus, string PayMethod,
    string Carrier, string TrackingCode, decimal ShipFee, decimal Discount,
    string? Voucher, decimal Total, bool Invoiced,
    string Receiver, string ReceiverPhone, string Address, string? CancelReason,
    List<OrderLine> Lines)
{
    public decimal Subtotal => Lines.Sum(l => l.Price * l.Qty);
    public decimal Cost => Lines.Sum(l => l.Cost * l.Qty);
    public int Quantity => Lines.Sum(l => l.Qty);
}

// Nhân viên (NHAN_VIEN).
public record Employee(int Id, string LastName, string FirstName, string Gender, DateTime? Birth, string Position, decimal BaseSalary, bool Working, string Username, string Phone, string Email, string Role);

// Tài khoản đăng nhập (TAI_KHOAN).
public record Account(string Username, string Role, string Email, string Phone, string Status, int Id = 0);

// Nhóm khách hàng (NHOM_KHACH_HANG).
public record CustomerGroup(int Id, string Name, string Criterion, string Value, int Count);

// Nhà cung cấp (NHA_CUNG_CAP).
public record Supplier(int Id, string Name, string Phone, string Email, string Address, bool Active);

// Phiếu nhập hàng (PHIEU_NHAP_HANG).
public record ImportSlip(int Id, string Supplier, DateTime Date, int Quantity, string Employee, decimal Total, string Items = "");

// Chi tiết giảm giá trực tiếp theo sản phẩm thuộc một CTKM (KM_THEO_SP).
public record PromoProductItem(int ProductId, string ProductName, string Category, decimal OriginalPrice, decimal DiscountPercent)
{
    public decimal SalePrice => DiscountPercent > 0
        ? Math.Max(0m, OriginalPrice - Math.Round(OriginalPrice * DiscountPercent / 100m, 0, MidpointRounding.AwayFromZero))
        : OriginalPrice;
}

// Mức giảm theo giá trị đơn hàng thuộc một CTKM (KM_THEO_DH).
public record PromoOrderTier(decimal Threshold, decimal DiscountPercent);

// Mã voucher thuộc một CTKM (KM_THEO_VOUCHER).
public record PromoVoucherItem(string Code, decimal DiscountPercent);

// Lượt áp dụng thực tế của một CTKM trên đơn hàng (từ DON_HANG / LUOT_SU_DUNG_KHUYEN_MAI).
public record PromoAppliedOrder(int OrderId, string Code, int CustomerId, string CustomerName, DateTime Date, decimal OrderTotal, decimal DiscountAmount, string OrderStatus, bool IsOrderLevel);

// Chương trình khuyến mãi (CTKM), chứa đồng thời tối đa 3 nhóm ưu đãi: theo sản phẩm, theo mức đơn, theo voucher.
public record Promotion(
    int Id,
    string Name,
    string Type,
    DateTime Start,
    DateTime End,
    string Discount,
    string Status,
    int Uses,
    decimal? MaxDiscount = null,
    string? Tier = null,
    int? Limit = null,
    int? PerCustomer = null,
    List<PromoProductItem>? ProductItems = null,
    List<PromoOrderTier>? OrderTiers = null,
    List<PromoVoucherItem>? Vouchers = null)
{
    public IReadOnlyList<PromoProductItem> Products => ProductItems ?? [];
    public IReadOnlyList<PromoOrderTier> Tiers => OrderTiers ?? [];
    public IReadOnlyList<PromoVoucherItem> VoucherItems => Vouchers ?? [];
    // Các loại ưu đãi chương trình còn thiếu so với quy định phải có đủ 3 loại (sản phẩm, mức đơn, voucher).
    public List<string> MissingGroups => [.. new[] { (Products.Count, "Sản phẩm"), (Tiers.Count, "Mức đơn"), (VoucherItems.Count, "Voucher") }.Where(g => g.Item1 == 0).Select(g => g.Item2)];
}

// Chiến dịch thông báo (CHIEN_DICH_THONG_BAO); SentAt là cột thoi_gian_gui, chỉ có khi trạng thái Đã gửi.
public record Campaign(string Title, string Channel, string Group, string Promotion, string Creator, bool Sent, int Id = 0, DateTime? SentAt = null);

// Khảo sát (KHAO_SAT) kèm số liệu gửi và hoàn thành.
public record Survey(int Id, string Title, int Questions, int Sent, int Completed, DateTime End, string Status, DateTime Start = default);

// Ghi chú chăm sóc khách (LICH_SU_CHAM_SOC).
public record CareNote(int CustomerId, int EmployeeId, string Channel, string Content, DateTime Date, DateTime? FollowUp);
// Thiết bị dùng app với tư cách khách (MOBILE_GUEST_DEVICE).
public record GuestDevice(string Name, string Model, string Os, DateTime FirstSeen, DateTime LastSeen, int Visits);

// Phản hồi của khách (PHAN_HOI).
public record FeedbackItem(
    int Id, int CustomerId, string Type, int? Stars, string Title, string Body, DateTime SentAt,
    string? Target, string Status, bool Visible, string? Reply, DateTime? ReplyAt, int? ReplyEmployeeId)
{
    public bool Answered => Status == "da_tra_loi" || Reply != null;
}

// Khách hàng (KHACH_HANG) kèm tài khoản, địa chỉ, sở thích, nhóm.
public class Customer
{
    public int Id { get; init; }
    public string LastName { get; init; } = "";
    public string FirstName { get; init; } = "";
    public string Gender { get; init; } = "";
    public DateTime? Birth { get; init; }
    public string Phone { get; init; } = "";
    public string Email { get; init; } = "";
    public string Username { get; init; } = "";
    public string Password { get; init; } = "";
    public bool Locked { get; init; }
    public bool Deleted { get; init; }
    public string[] Interests { get; init; } = [];
    public string[] Addresses { get; init; } = [];
    public string[] Groups { get; init; } = [];
    public decimal TotalSpent { get; init; }
    public int Points { get; init; }
    public string Tier { get; init; } = "";

    public string FullName => $"{LastName} {FirstName}".Trim();
    public int? Age => Birth is DateTime b ? DateTime.Today.Year - b.Year - (DateTime.Today.DayOfYear < b.DayOfYear ? 1 : 0) : null;
}

// Các hàm định dạng dữ liệu hiển thị ở Web Admin.
public static class Fmt
{
    static readonly CultureInfo Vi = new("vi-VN");

    // Định dạng số tiền kiểu 1.000đ.
    public static string Money(decimal v) => string.Format(Vi, "{0:N0}đ", v);

    // Rút gọn số tiền (tỷ đ, tr) để hiển thị.
    public static string Compact(decimal v) => v switch
    {
        >= 1_000_000_000 => string.Format(Vi, "{0:0.##} tỷ đ", v / 1_000_000_000),
        >= 1_000_000 => string.Format(Vi, "{0:0.#} tr", v / 1_000_000),
        _ => Money(v)
    };

    // Định dạng ngày dd/MM/yyyy.
    public static string Date(DateTime d) => d.ToString("dd/MM/yyyy", Vi);
    // Định dạng ngày giờ dd/MM/yyyy HH:mm.
    public static string DateTimeS(DateTime d) => d.ToString("dd/MM/yyyy HH:mm", Vi);
    // Định dạng ngày và giờ cách nhau bằng dấu chấm giữa.
    public static string DateTimeDot(DateTime d) => d.ToString("dd/MM/yyyy", Vi) + " · " + d.ToString("HH:mm", Vi);

    // Đọc số tiền thành chữ tiếng Việt cho dòng "Bằng chữ" trên hóa đơn in (Views/Orders/Print.cshtml), ví dụ 1.005.000 → "Một triệu không trăm linh năm nghìn đồng".
    public static string MoneyWords(decimal v)
    {
        long n = (long)Math.Round(Math.Abs(v));
        if (n == 0) return "Không đồng";
        var groups = new List<int>();
        while (n > 0) { groups.Add((int)(n % 1000)); n /= 1000; }
        if (groups.Count > 4) return Money(v);
        string[] units = ["", " nghìn", " triệu", " tỷ"];
        var parts = new List<string>();
        for (int i = groups.Count - 1; i >= 0; i--)
            if (groups[i] > 0) parts.Add(ReadThree(groups[i], i < groups.Count - 1) + units[i]);
        var text = string.Join(" ", parts) + " đồng";
        return char.ToUpper(text[0]) + text[1..];
    }

    // Đọc một nhóm 3 chữ số; full = true khi đứng sau nhóm lớn hơn nên phải đọc cả "không trăm", "linh".
    static string ReadThree(int g, bool full)
    {
        string[] d = ["không", "một", "hai", "ba", "bốn", "năm", "sáu", "bảy", "tám", "chín"];
        int h = g / 100, t = g / 10 % 10, u = g % 10;
        var w = new List<string>();
        if (h > 0 || full) w.Add(d[h] + " trăm");
        if (t > 1)
        {
            w.Add(d[t] + " mươi");
            if (u > 0) w.Add(u == 1 ? "mốt" : u == 4 ? "tư" : u == 5 ? "lăm" : d[u]);
        }
        else if (t == 1)
        {
            w.Add("mười");
            if (u > 0) w.Add(u == 5 ? "lăm" : d[u]);
        }
        else if (u > 0)
        {
            if (h > 0 || full) w.Add("linh");
            w.Add(d[u]);
        }
        return string.Join(" ", w);
    }

    // Định dạng phần trăm.
    public static string Pct(decimal v) => string.Format(Vi, "{0:0.#}%", v);

    // Đổi thời điểm thành chữ "x phút trước", "Hôm qua"...
    public static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalMinutes < 1) return "Vừa xong";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} phút trước";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours} giờ trước";
        if (d.TotalDays < 2) return "Hôm qua";
        return $"{(int)d.TotalDays} ngày trước";
    }

    // Dựng HTML cho ô bảng: tiền tố [l] là danh sách, [x] là nhãn màu, còn lại là chữ; nội dung luôn được encode.
    public static IHtmlContent Cell(string s)
    {
        if (s.StartsWith("[l]"))
        {
            const int Shown = 3;
            var items = s[3..].Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var html = new System.Text.StringBuilder("<ul class=\"item-list\">");
            foreach (var item in items.Take(Shown)) html.Append("<li>").Append(WebUtility.HtmlEncode(item)).Append("</li>");
            if (items.Length > Shown)
            {
                html.Append("<li class=\"more\" title=\"").Append(WebUtility.HtmlEncode(string.Join("\n", items))).Append("\">+ ")
                    .Append(items.Length - Shown).Append(" mặt hàng khác</li>");
                foreach (var item in items.Skip(Shown)) html.Append("<li hidden>").Append(WebUtility.HtmlEncode(item)).Append("</li>");
            }
            return new HtmlString(html.Append("</ul>").ToString());
        }
        if (s.StartsWith("[a]") && s.IndexOf('|') is > 3 and var bar)
            return new HtmlString($"<a class=\"cell-link\" href=\"{WebUtility.HtmlEncode(s[3..bar])}\">{WebUtility.HtmlEncode(s[(bar + 1)..])}</a>");
        if (s.Length > 3 && s[0] == '[' && s[2] == ']')
            return new HtmlString($"<span class=\"pill p-{s[1]}\"><i></i>{WebUtility.HtmlEncode(s[3..])}</span>");
        return new HtmlString(WebUtility.HtmlEncode(s));
    }

    // Đổi mã trạng thái đơn sang nhãn hiển thị.
    public static string OrderStatus(string s) => s switch
    {
        "cho_xac_nhan" => "[o]Chờ xác nhận",
        "dang_chuan_bi" => "[b]Đang chuẩn bị",
        "dang_giao" => "[p]Đang giao",
        "da_giao" => "[g]Đã giao",
        "da_huy" => "[r]Đã hủy",
        _ => s
    };

    // Nhãn trạng thái thanh toán.
    public static string PayStatus(string s) => s == "da_thanh_toan" ? "[g]Đã thanh toán" : "[x]Chưa thanh toán";

    // Nhãn loại phản hồi.
    public static string FeedbackType(string t) => t switch { "danh_gia" => "Đánh giá", "gop_y" => "Góp ý", "khieu_nai" => "Khiếu nại", _ => t };

    // Nhãn hình thức chăm sóc.
    public static string Channel(string c) => c switch { "goi_dien" => "Gọi điện", "email" => "Email", "tin_nhan" => "Tin nhắn", "gap_truc_tiep" => "Gặp trực tiếp", _ => c };
}

// Thống kê một câu hỏi khảo sát.
public record QuestionStat(string Text, string Type, List<(string Label, int Count)> Options, List<string> Texts)
{
    public int Total => Options.Sum(o => o.Count);
    public double? Average => Type == "thang_diem" && Total > 0
        ? Options.Where(o => int.TryParse(o.Label, out _)).Sum(o => int.Parse(o.Label) * o.Count) / (double)Total : null;
}

// Thống kê một khảo sát kèm các câu hỏi.
public record SurveyStats(int Id, string Title, string? Description, DateTime Start, DateTime End, string Status, int Sent, int Completed, List<QuestionStat> Questions);

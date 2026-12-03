using Microsoft.AspNetCore.Mvc;
using SportShop.Admin.Models;

namespace SportShop.Admin.Controllers;

// Quản lý khuyến mãi và chiến dịch; đọc qua ShopData, ghi qua ShopCommands.
public class PromotionsController(ShopData db, ShopCommands cmd) : Controller
{
    // Giao diện Khuyến mãi & Marketing: ô trạng thái kiêm bộ lọc, bên trái danh sách CTKM, bên phải chi tiết 3 nhóm ưu đãi (SP, mức đơn, voucher) theo tab; bên dưới là bảng Chiến dịch thông báo.
    public IActionResult Index(int? id = null, string? status = null, string? q = null)
    {
        ViewBag.Menu = "promotions";
        var promos = db.Promotions;
        var selected = (id.HasValue ? promos.FirstOrDefault(p => p.Id == id.Value) : null)
            ?? promos.FirstOrDefault(p => StatusKey(p) == "dang_dien_ra")
            ?? promos.FirstOrDefault();
        var detail = selected == null ? null : BuildDetailVm(selected);
        return View(new PromotionsIndexVm(promos, selected, detail, db.Campaigns, status ?? "", q ?? ""));
    }

    // Trả HTML khung chi tiết bên phải để chuyển nhanh giữa các CTKM mà không cần tải lại cả trang.
    [HttpGet]
    public IActionResult DetailPane(int id)
    {
        var p = db.Promotions.FirstOrDefault(x => x.Id == id);
        if (p == null) return NotFound();
        return PartialView("_DetailPane", BuildDetailVm(p));
    }

    // Chi tiết độc lập một chương trình khuyến mãi (Views/Promotions/Detail.cshtml) từ ShopData.Promotions.
    public IActionResult Detail(int id)
    {
        ViewBag.Menu = "promotions";
        var p = db.Promotions.FirstOrDefault(x => x.Id == id);
        if (p == null) return NotFound();
        return View(BuildDetailVm(p));
    }

    // Chi tiết chiến dịch thông báo (Views/Promotions/CampaignDetail.cshtml) từ ShopData.Campaigns; nội dung đọc bằng ShopCommands.Load("campaign").
    public IActionResult CampaignDetail(int id)
    {
        ViewBag.Menu = "promotions";
        var c = db.Campaigns.FirstOrDefault(x => x.Id == id);
        if (c == null) return NotFound();
        return View(new CampaignDetailVm(c, cmd.Load("campaign", c.Id).GetValueOrDefault("noi_dung") ?? "",
            db.Promotions.FirstOrDefault(p => p.Name == c.Promotion), db.CustomerGroups.FirstOrDefault(g => g.Name == c.Group)));
    }

    // Mã trạng thái chuẩn dùng cho bộ lọc chip.
    public static string StatusKey(Promotion p) =>
        p.Status == "ngung" ? "ngung"
        : p.Status == "het_han" || p.End < DateTime.Now ? "het_han"
        : p.Start > DateTime.Now ? "sap_dien_ra"
        : "dang_dien_ra";

    // Nhãn trạng thái chương trình theo ngày bắt đầu, kết thúc và trạng thái đã lưu.
    public static string StatusOf(Promotion p) => StatusKey(p) switch
    {
        "ngung" => "[x]Đã ngừng",
        "het_han" => "[r]Hết hạn",
        "sap_dien_ra" => "[b]Sắp diễn ra",
        _ => "[g]Đang diễn ra",
    };

    // Nhãn loại chương trình: đủ 3 nhóm ưu đãi theo quy định, hoặc ghi rõ nhóm còn thiếu.
    public static string KindLabel(Promotion p) => p.MissingGroups is { Count: > 0 } miss ? "Thiếu " + string.Join(", ", miss).ToLowerInvariant() : "Đủ 3 nhóm ưu đãi";

    // Nhãn hạng thành viên áp dụng.
    public static string TierLabel(string? tier) => MemberTier.RequirementLabel(tier);

    PromotionDetailVm BuildDetailVm(Promotion p) =>
        new(p, db.PromoAppliedOrders(p.Id), db.Campaigns.Where(c => c.Promotion == p.Name).ToList());
}

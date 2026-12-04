using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using SportShop.CustomerWeb.Models;
using SportShop.CustomerWeb.Services;

namespace SportShop.CustomerWeb.Controllers;

// Trang chủ và trang lỗi của web khách.
public class HomeController(DbStatus db, ShopStore shop, CustomerStore store) : Controller
{
    // Trang chủ cửa hàng: lấy danh mục (ShopStore.Categories()) và 8 sản phẩm nổi bật (CustomerStore.FeaturedProducts()), chưa kết nối CSDL thì dùng StoreData mẫu; truyền sang Home/Index.cshtml qua HomeVm.
    public IActionResult Index()
    {
        bool live = db.IsConnected;
        return View(new HomeVm(live, live ? shop.Categories() : [], StoreData.Categories, live ? store.FeaturedProducts(8) : StoreData.Products));
    }

    // Trang lỗi chung (Views/Shared/Error.cshtml).
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() => View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });

    // Trang báo lỗi theo mã HTTP (Views/Home/StatusPage.cshtml), Program.cs gọi lại qua UseStatusCodePagesWithReExecute(); ảnh, CSS, JS thiếu thì giữ phản hồi rỗng để không trả HTML cho thẻ img.
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult StatusPage(int code)
    {
        string path = HttpContext.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodeReExecuteFeature>()?.OriginalPath ?? "";
        if (Path.HasExtension(path)) return new EmptyResult();
        ViewBag.Code = code;
        return View();
    }
}

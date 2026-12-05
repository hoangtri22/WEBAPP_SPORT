using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using SportShop.CustomerWeb.Models;
using SportShop.CustomerWeb.Services;

namespace SportShop.CustomerWeb.Controllers;

// Trang chủ và trang lỗi của web khách.
public class HomeController(DbStatus db, ShopStore shop, CustomerStore store) : Controller
{
    // Trang chủ: danh mục (ShopStore.Categories()), 8 sản phẩm nổi bật (CustomerStore.FeaturedProducts()), chưa có CSDL thì dùng StoreData; ViewBag.CatImages là ảnh sản phẩm mã nhỏ nhất mỗi loại.
    public IActionResult Index()
    {
        bool live = db.IsConnected;
        ViewBag.CatImages = live
            ? shop.Products().Where(p => !string.IsNullOrEmpty(p.Image)).GroupBy(p => p.Category).ToDictionary(g => g.Key, g => g.MinBy(p => p.Id)!.Image!)
            : new Dictionary<string, string>();
        return View(new HomeVm(live, live ? shop.Categories() : [], StoreData.Categories, live ? store.FeaturedProducts(8) : StoreData.Products));
    }

    // Lọc sản phẩm nổi bật theo danh mục cho các tab trên trang chủ (Views/Home/_FeaturedProducts.cshtml).
    [HttpGet]
    public IActionResult Featured(int? cat = null)
    {
        var items = db.IsConnected ? store.FeaturedProducts(8, cat) : StoreData.Products;
        return PartialView("_FeaturedProducts", items);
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

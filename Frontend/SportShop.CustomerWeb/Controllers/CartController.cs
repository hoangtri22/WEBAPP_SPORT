using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using SportShop.CustomerWeb.Models;
using SportShop.CustomerWeb.Services;

namespace SportShop.CustomerWeb.Controllers;

// Giỏ hàng và thanh toán của web khách, xử lý qua ShopStore.
public class CartController(DbStatus db, ShopStore shop, GuestStore guests) : Controller
{
    int CustomerId => HttpContext.Session.GetInt32("customer_id") ?? 0;
    bool LoggedIn => !string.IsNullOrEmpty(HttpContext.Session.GetString("customer")) && CustomerId > 0;
    // Khách chưa đăng nhập mua hàng bằng số điện thoại: hồ sơ giỏ hàng tạm (GuestStore) lưu ở session; ShopperId là khách đăng nhập hoặc hồ sơ tạm này, 0 nếu chưa có giỏ.
    int GuestId => HttpContext.Session.GetInt32("guest_id") ?? 0;
    int ShopperId => LoggedIn ? CustomerId : GuestId;

    // Khách chưa đăng nhập thêm sản phẩm đầu tiên thì tạo hồ sơ giỏ tạm (GuestStore.CreatePlaceholder()) và nhớ trong session.
    void EnsureShopper()
    {
        if (ShopperId == 0) HttpContext.Session.SetInt32("guest_id", guests.CreatePlaceholder());
    }

    // Trang giỏ: dòng giỏ từ ShopStore.CartLines(), mức giảm đang đạt từ BestOrderPromo(), gợi ý mua thêm từ OrderUpsell(); khách chưa đăng nhập xem giỏ của hồ sơ tạm.
    public IActionResult Index()
    {
        if (!db.IsConnected) return View("~/Views/Shop/NoDb.cshtml");
        ViewData["Guest"] = !LoggedIn;
        var lines = shop.CartLines(HttpContext.Session);
        decimal subtotal = lines.Sum(l => l.Amount);
        return lines.Count == 0 ? View(new CartPageVm(lines, null, null))
            : View(new CartPageVm(lines, shop.BestOrderPromo(ShopperId, subtotal), shop.OrderUpsell(ShopperId, lines, subtotal)));
    }

    // Thêm vào giỏ: số lượng không phải số thì báo lỗi, còn lại gọi ShopStore.AddToCart() kiểm tra tồn kho; kết quả đưa vào TempData["CartAdded"] / TempData["CartAddError"], buyNow thì sang Checkout.
    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult Add(int variantId, int qty = 1, bool buyNow = false, string? back = null)
    {
        if (!db.IsConnected) return View("~/Views/Shop/NoDb.cshtml");
        EnsureShopper();
        var error = ModelState.TryGetValue("qty", out var qtyState) && qtyState.Errors.Count > 0
            ? "Số lượng không hợp lệ." : shop.AddToCart(HttpContext.Session, variantId, qty);
        if (error == null && buyNow)
        {
            TempData["ShopNotice"] = "Đã thêm vào giỏ hàng.";
            return RedirectToAction(nameof(Checkout));
        }
        if (error != null) TempData["CartAddError"] = error;
        else
        {
            var line = shop.CartLines(HttpContext.Session).FirstOrDefault(l => l.VariantId == variantId);
            string text = line == null ? "" : line.Name + (string.IsNullOrEmpty(line.Label) ? "" : " (" + line.Label + ")") + " × " + qty;
            TempData["CartAdded"] = System.Text.Json.JsonSerializer.Serialize(new { text, image = line?.Image ?? "" });
        }
        return Url.IsLocalUrl(back) ? Redirect(back) : RedirectToAction(nameof(Index));
    }

    // Thêm nhanh từ thẻ sản phẩm: chọn biến thể còn hàng có giá thấp nhất của sản phẩm rồi gọi ShopStore.AddToCart() với số lượng 1; quay lại đúng trang và vị trí thẻ vừa bấm (back).
    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult QuickAdd(int productId, string? back = null)
    {
        // Gọi từ nút giỏ trên thẻ sản phẩm bằng fetch (shop.js): trả JSON { ok, message, count } để trang không phải tải lại.
        bool ajax = Request.Headers["X-Requested-With"] == "XMLHttpRequest";
        if (!db.IsConnected) return ajax ? Json(new { ok = false, message = "Chưa kết nối cơ sở dữ liệu.", count = 0 }) : View("~/Views/Shop/NoDb.cshtml");
        EnsureShopper();
        var variant = shop.Product(productId)?.Variants.Where(v => v.Stock > 0).OrderBy(v => v.Price).ThenBy(v => v.Id).FirstOrDefault();
        var error = variant == null ? "Sản phẩm đã hết hàng." : shop.AddToCart(HttpContext.Session, variant.Id, 1);
        if (ajax) return Json(new { ok = error == null, message = error ?? "Đã thêm vào giỏ hàng.", count = shop.CartCount(HttpContext.Session) });
        if (error != null) TempData["ShopError"] = error;
        else TempData["ShopNotice"] = "Đã thêm vào giỏ hàng.";
        return Url.IsLocalUrl(back) ? Redirect(back) : RedirectToAction(nameof(Index));
    }

    // Sửa số lượng một dòng giỏ: vượt tồn kho thì đưa về mức tồn và báo qua TempData["StockError"] (_Layout hiện khung thông báo), rồi gọi ShopStore.SetQty().
    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult Update(int variantId, int qty)
    {
        if (ShopperId == 0) return RedirectToAction(nameof(Index));
        var line = shop.CartLines(HttpContext.Session).FirstOrDefault(l => l.VariantId == variantId);
        if (line != null && qty > line.Stock)
        {
            TempData["StockError"] = $"\"{line.Name}{(string.IsNullOrEmpty(line.Label) ? "" : " (" + line.Label + ")")}\" chỉ còn {line.Stock} sản phẩm trong kho, số lượng trong giỏ đã được đưa về {line.Stock}.";
            qty = line.Stock;
        }
        shop.SetQty(HttpContext.Session, variantId, qty);
        return RedirectToAction(nameof(Index));
    }

    // Bỏ một sản phẩm khỏi giỏ: gọi ShopStore.SetQty() với số lượng 0.
    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult Remove(int variantId)
    {
        if (ShopperId == 0) return RedirectToAction(nameof(Index));
        shop.SetQty(HttpContext.Session, variantId, 0);
        return RedirectToAction(nameof(Index));
    }


    // Kiểm tra giỏ (tồn đọc lại từ BIEN_THE_SP qua ShopStore.CartLines()) mỗi lần mở, tải lại hoặc gửi trang thanh toán: ngừng bán hoặc vượt tồn thì trả câu báo để quay về giỏ, vì Web Admin có thể vừa hạ tồn.
    static string? CartProblem(List<CartLine> lines)
    {
        if (lines.FirstOrDefault(l => !l.OnSale) is { } stopped)
            return $"Sản phẩm \"{stopped.Name}\" đã ngừng bán, vui lòng xóa khỏi giỏ hàng trước khi đặt hàng.";
        if (lines.FirstOrDefault(l => !l.Enough) is { } over)
            return $"Vượt quá tồn kho: \"{over.Name}{(string.IsNullOrEmpty(over.Label) ? "" : " (" + over.Label + ")")}\" chỉ còn {over.Stock} sản phẩm, giỏ hàng đang có {over.Qty}. Vui lòng giảm số lượng trước khi đặt hàng.";
        return null;
    }

    // Trang thanh toán (giỏ vượt tồn hoặc có hàng ngừng bán thì quay về giỏ qua CartProblem()): lấy giỏ hàng và người nhận mặc định qua ShopStore.Receiver() (SO_DIA_CHI/KHACH_HANG), dựng dữ liệu bằng BuildCheckout().
    public IActionResult Checkout()
    {
        if (!db.IsConnected) return View("~/Views/Shop/NoDb.cshtml");
        if (ShopperId == 0) return RedirectToAction(nameof(Index));
        var lines = shop.CartLines(HttpContext.Session);
        if (lines.Count == 0) return RedirectToAction(nameof(Index));
        if (CartProblem(lines) is string problem) { TempData["StockError"] = problem; return RedirectToAction(nameof(Index)); }
        var receiver = shop.Receiver(ShopperId);
        // Khách chưa để lại số điện thoại thì để trống thông tin nhận hàng (không điền tên hồ sơ tạm).
        if (!LoggedIn && string.IsNullOrEmpty(receiver.Phone)) receiver = new ReceiverInfo("", "", "");
        return View(BuildCheckout(lines, receiver, 0, null, pickBest: true));
    }

    // Đặt hàng: nút "Áp dụng" (apply) chỉ tính lại mã giảm giá; giỏ có sản phẩm ngừng bán hoặc vượt tồn thì quay lại giỏ báo lý do; ngược lại gọi ShopStore.PlaceOrder() ghi đơn vào MySQL, xóa giỏ rồi chuyển sang trang Done.
    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult Checkout(string name, string phone, string address, int payMethod, string? voucher, string? apply, string? voucherCode)
    {
        if (!db.IsConnected) return View("~/Views/Shop/NoDb.cshtml");
        if (ShopperId == 0) return RedirectToAction(nameof(Index));
        var lines = shop.CartLines(HttpContext.Session);
        if (lines.Count == 0) return RedirectToAction(nameof(Index));
        var to = new ReceiverInfo(name ?? "", phone ?? "", address ?? "");
        if (CartProblem(lines) is string problem) { TempData["StockError"] = problem; return RedirectToAction(nameof(Index)); }

        if (apply != null)
        {
            // Khách tự gõ mã rồi bấm "Áp dụng": dùng mã gõ thay cho mã đang chọn trong danh sách.
            if (!string.IsNullOrWhiteSpace(voucherCode)) voucher = voucherCode.Trim().ToUpperInvariant();
            var vm = BuildCheckout(lines, to, payMethod, voucher);
            return View(vm);
        }

        int? orderId; string? error;
        if (LoggedIn) (orderId, error, _) = shop.PlaceCartOrder(CustomerId, to, payMethod, voucher, Guid.NewGuid().ToString("N"), orderPromo: true);
        else (orderId, error) = PlaceAsGuest(to, payMethod);
        if (orderId == null)
        {
            var vm = BuildCheckout(lines, to, payMethod, voucher);
            vm.Error = error;
            return View(vm);
        }
        return RedirectToAction(nameof(Done), new { id = orderId });
    }

    // Trang đặt hàng thành công: đọc lại đơn vừa đặt qua ShopStore.Orders(customerId, id).
    public IActionResult Done(int id)
    {
        if (ShopperId == 0) return RedirectToAction(nameof(Index));
        var order = shop.Orders(ShopperId, id).FirstOrDefault();
        if (order == null) return NotFound();
        ViewData["Guest"] = !LoggedIn;
        return View(order);
    }

    // Đặt hàng không tài khoản: kiểm tra người nhận, chọn hồ sơ theo số điện thoại qua GuestStore.Resolve(), ghi đơn qua ShopStore.PlaceGuestOrder() rồi xóa hồ sơ tạm thừa.
    (int? OrderId, string? Error) PlaceAsGuest(ReceiverInfo to, int payMethod)
    {
        string phone = to.Phone.Trim();
        if (string.IsNullOrWhiteSpace(to.Name) || to.Name.Length > 100 || string.IsNullOrWhiteSpace(to.Address) || to.Address.Length > 255)
            return (null, "Vui lòng nhập họ tên (tối đa 100 ký tự) và địa chỉ (tối đa 255 ký tự).");
        if (!Regex.IsMatch(phone, @"^0\d{9}$")) return (null, "Số điện thoại cần gồm 10 chữ số, bắt đầu bằng 0.");
        int owner = guests.Resolve(GuestId, to.Name, phone);
        int previous = GuestId;
        var (orderId, error) = shop.PlaceGuestOrder(previous, owner, to, payMethod);
        // Đã để lại số điện thoại mà đặt chưa được (ví dụ hết hàng): giỏ chuyển sang hồ sơ của số này để giữ lại, sau này đăng ký bằng số đó vẫn còn.
        if (orderId == null && previous != owner) guests.MoveCart(previous, owner);
        HttpContext.Session.SetInt32("guest_id", owner);
        if (previous != owner) guests.DiscardPlaceholder(previous);
        return (orderId, orderId == null ? error : null);
    }

    // Lưu thông báo vào TempData["LoginNotice"] rồi chuyển sang Account/Login.
    IActionResult LoginRequired(string action)
    {
        TempData["LoginNotice"] = $"Vui lòng đăng nhập để {action}. Nếu chưa có tài khoản, hãy đăng ký.";
        return RedirectToAction("Login", "Account");
    }

    // Dữ liệu cho Checkout.cshtml: giảm giá qua ShopStore.PreviewVoucher() hoặc BestOrderPromo(), mã qua PromoChoices(), phí ship qua ShippingFor(); mới vào trang (pickBest) thì tự chọn mã giảm nhiều nhất.
    CheckoutVm BuildCheckout(List<CartLine> lines, ReceiverInfo to, int payMethod, string? voucher, bool pickBest = false)
    {
        decimal subtotal = lines.Sum(l => l.Amount), discount = 0; string? voucherError = null;
        AppliedOrderPromo? orderPromo = null, auto = shop.BestOrderPromo(ShopperId, subtotal);
        var (promos, unavailable) = LoggedIn ? shop.PromoChoices(CustomerId, subtotal) : ([], []);
        bool picked = pickBest && promos.Count > 0 && promos[0].Discount > (auto?.Discount ?? 0);
        if (picked) voucher = promos[0].Promo.Code;
        string? typed = null;
        if (LoggedIn && !string.IsNullOrWhiteSpace(voucher)) (discount, voucherError) = shop.PreviewVoucher(CustomerId, voucher, subtotal);
        // Mã không dùng được: báo lỗi, giữ mã trong ô nhập để khách sửa, đơn quay về mức giảm tự động như khi không dùng mã.
        if (voucherError != null) { typed = voucher; voucher = null; }
        if (string.IsNullOrWhiteSpace(voucher) && (orderPromo = auto) != null) discount = orderPromo.Discount;
        return new CheckoutVm
        {
            Lines = lines, To = to, Methods = shop.PaymentMethods(), PayMethod = payMethod, Voucher = voucher, TypedCode = typed,
            Subtotal = subtotal, Discount = discount, Ship = ShopStore.ShippingFor(subtotal), VoucherError = voucherError, OrderPromo = orderPromo, AutoPromo = auto,
            Promos = promos, Unavailable = unavailable, IsGuest = !LoggedIn, BestPicked = picked,
        };
    }
}

// Dữ liệu trang thanh toán (Views/Cart/Checkout.cshtml).
public class CheckoutVm
{
    public List<CartLine> Lines { get; init; } = [];
    public ReceiverInfo To { get; init; } = new("", "", "");
    public List<PaymentMethod> Methods { get; init; } = [];
    public int PayMethod { get; init; }
    public string? Voucher { get; init; }
    // Mã khách tự gõ nhưng không dùng được, giữ lại trong ô nhập kèm thông báo lỗi.
    public string? TypedCode { get; init; }
    public bool IsGuest { get; init; }
    public decimal Subtotal { get; init; }
    public decimal Discount { get; init; }
    public decimal Ship { get; init; }
    public string? VoucherError { get; init; }
    public AppliedOrderPromo? OrderPromo { get; init; }
    // Mức giảm theo tiền hóa đơn khách được tự áp khi không dùng mã (hiện ở lựa chọn "Không dùng mã" kể cả khi đang chọn mã khác).
    public AppliedOrderPromo? AutoPromo { get; init; }
    public List<UsablePromo> Promos { get; init; } = [];
    // Mã đang chạy nhưng chưa dùng được cho đơn này, hiện mờ kèm lý do.
    public List<UnavailablePromo> Unavailable { get; init; } = [];
    // Mã đang chọn do hệ thống tự chọn vì giảm nhiều nhất (lần đầu vào trang thanh toán).
    public bool BestPicked { get; init; }
    public string? Error { get; set; }
    public decimal Total => Math.Max(0, Subtotal - Discount) + Ship;
}

using System.Globalization;
using Dapper;
using MySqlConnector;
using SportShop.CustomerWeb.Models;

namespace SportShop.CustomerWeb.Services;

// Nghiệp vụ cửa hàng: sản phẩm, giỏ hàng, voucher, đặt và hủy đơn; dùng chung cho web khách và API.
public class ShopStore(IConfiguration config, CartStore carts, CatalogCache catalog)
{
    readonly string _cs = config.GetConnectionString("Default") ?? "";
    // Mở kết nối MySQL qua StoreDatabase.Connection().
    MySqlConnection Open() => StoreDatabase.Connection(_cs);

    public const decimal FreeShipFrom = 500_000;
    public const decimal ShipFee = 30_000;


    // Danh mục sản phẩm (LOAI_SP) kèm số sản phẩm đang bán còn hàng; bỏ loại lưu trữ Catalog.ArchivedCategory. Lấy từ CatalogCache (nạp MySQL, giữ 10 phút).
    public List<ShopCategory> Categories()
    {
        var snap = catalog.Get();
        return snap.Categories.Select(l => new ShopCategory(l.Id, l.Name,
            snap.Products.Count(p => p.CategoryId == l.Id && p.Variants.Any(v => v.Visible && v.Stock > 0)))).ToList();
    }

    // Tìm kiếm / lọc sản phẩm theo kiểu cũ (loại, từ khóa, sắp xếp): chuyển sang Search() để mọi nơi dùng chung một cách tìm.
    public List<ShopProduct> Products(int? category = null, string? keyword = null, string sort = "new", int? take = null)
        => Search(new ProductQuery { Category = category, Keyword = keyword, Sort = sort, Take = take });

    // Chữ thường và bỏ dấu thanh / dấu mũ (giữ nguyên "đ") để so khớp như collation utf8mb4_unicode_ci của MySQL: không phân biệt hoa thường và dấu.
    static string Fold(string? s) => new string((s ?? "").Normalize(System.Text.NormalizationForm.FormD)
        .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray()).Normalize(System.Text.NormalizationForm.FormC).ToLowerInvariant();

    // Khóa sắp xếp: như Fold nhưng "đ" đứng cùng "d" (cách MySQL xếp tên và màu: Cam, Đen, Đỏ, Hồng).
    static string SortKey(string? s) => Fold(s).Replace('đ', 'd');

    // Tìm sản phẩm theo ProductQuery trên CatalogCache để không truy vấn MySQL: từ khóa kết hợp VÀ hoặc HOẶC (AnyWord), tự động áp khuyến mãi theo sản phẩm (KM_THEO_SP); giá, size, màu áp lên biến thể còn bán và còn hàng.
    public List<ShopProduct> Search(ProductQuery q)
    {
        if (q.MinPrice > 0 && q.MaxPrice > 0 && q.MinPrice > q.MaxPrice) (q.MinPrice, q.MaxPrice) = (q.MaxPrice, q.MinPrice);
        var words = q.Words.Select(Fold).ToArray();
        var notWords = q.NotWords.Select(Fold).ToArray();
        string size = Fold(q.Size?.Trim()), color = Fold(q.Color?.Trim());
        var snap = catalog.Get();

        var found = new List<(CatalogProduct P, decimal? Min, decimal? Max, int Stock, decimal? OrigMin, decimal? OrigMax, decimal SalePct)>();
        foreach (var p in snap.Products)
        {
            if (q.Category is int category && (p.CategoryId == category) == q.NotCategory) continue;
            var text = Fold(p.Name) + "\n" + Fold(p.Category);
            bool keywordMiss = q.AnyWord ? words.Length > 0 && !words.Any(text.Contains) : words.Any(w => !text.Contains(w));
            if (keywordMiss || notWords.Any(text.Contains)) continue;
            decimal salePct = snap.ActivePromo(p.Id)?.Percent ?? 0m;
            decimal SaleOf(decimal orig) => CatalogCache.SalePrice(orig, salePct);
            bool Has(Func<CatalogVariant, bool> match) => p.Variants.Any(v => v.Visible && v.Stock > 0 && match(v));
            if (q.NotSize && size.Length > 0 && Has(v => Fold(v.Size) == size)) continue;
            if (q.NotColor && color.Length > 0 && Has(v => Fold(v.Color) == color)) continue;
            if (q.HasVariantFilter && !p.Variants.Any(v => v.Visible && v.Stock > 0
                && !(q.MinPrice is > 0 && SaleOf(v.Price) < q.MinPrice) && !(q.MaxPrice is > 0 && SaleOf(v.Price) > q.MaxPrice)
                && (size.Length == 0 || q.NotSize || Fold(v.Size) == size) && (color.Length == 0 || q.NotColor || Fold(v.Color) == color))) continue;
            var visible = p.Variants.Where(v => v.Visible).ToList();
            decimal? origMin = visible.Count == 0 ? null : visible.Min(v => v.Price);
            decimal? origMax = visible.Count == 0 ? null : visible.Max(v => v.Price);
            decimal? min = origMin is decimal m1 ? SaleOf(m1) : null;
            decimal? max = origMax is decimal m2 ? SaleOf(m2) : null;
            found.Add((p, min, max, visible.Sum(v => v.Stock), origMin, origMax, salePct));
        }

        IEnumerable<(CatalogProduct P, decimal? Min, decimal? Max, int Stock, decimal? OrigMin, decimal? OrigMax, decimal SalePct)> sorted = q.Sort switch
        {
            "price_asc" => found.OrderBy(x => x.Min == null).ThenBy(x => x.Min).ThenByDescending(x => x.P.Id),
            "price_desc" => found.OrderByDescending(x => x.Max).ThenByDescending(x => x.P.Id),
            "name" => found.OrderBy(x => SortKey(x.P.Name), StringComparer.Ordinal),
            _ => found.OrderByDescending(x => x.P.Id),
        };
        return sorted.Take(q.Take ?? 1000).Select(x => new ShopProduct(x.P.Id, x.P.Name, x.P.Category, x.P.Unit, x.P.Description,
            x.P.Variants.Where(v => v.Image != null).OrderBy(v => !v.Visible).ThenBy(v => v.Id).FirstOrDefault()?.Image,
            x.Min, x.Max, x.Stock, x.OrigMin, x.OrigMax, x.SalePct)).ToList();
    }

    // Các size và màu đang có bán (biến thể hiện, còn hàng) để khách chọn trong tìm kiếm nâng cao.
    public (List<string> Sizes, List<string> Colors) FilterOptions()
    {
        var sellable = catalog.Get().Products.SelectMany(p => p.Variants).Where(v => v.Visible && v.Stock > 0).ToList();
        // Lọc giá trị khác rỗng, gộp giá trị trùng và sắp xếp.
        List<string> Distinct(IEnumerable<string?> values) => values.Where(s => !string.IsNullOrEmpty(s)).Select(s => s!)
            .GroupBy(Fold).Select(g => g.First()).OrderBy(SortKey, StringComparer.Ordinal).ToList();
        return (Distinct(sellable.Select(v => v.Size)), Distinct(sellable.Select(v => v.Color)));
    }

    // Chi tiết một sản phẩm đang hiện và các biến thể (size, màu, giá đã áp KM_THEO_SP, giá gốc, tồn kho, ảnh) trong BIEN_THE_SP.
    public (ShopProduct Product, List<ShopVariant> Variants)? Product(int id)
    {
        using var c = Open();
        var r = c.Query("""
            SELECT sp.ma_san_pham, sp.ten_san_pham, l.ten_loai, sp.don_vi_tinh, sp.mo_ta,
                   (SELECT b2.hinh_anh FROM BIEN_THE_SP b2 WHERE b2.ma_san_pham = sp.ma_san_pham AND b2.hinh_anh IS NOT NULL
                    ORDER BY b2.trang_thai = 'an', b2.ma_bien_the LIMIT 1) AS hinh_anh,
                   MIN(bt.gia_ban) AS gia_min, MAX(bt.gia_ban) AS gia_max, IFNULL(SUM(bt.so_luong_ton), 0) AS ton
            FROM SAN_PHAM sp
            JOIN LOAI_SP l ON l.ma_loai = sp.ma_loai
            LEFT JOIN BIEN_THE_SP bt ON bt.ma_san_pham = sp.ma_san_pham AND bt.trang_thai = 'hien'
            WHERE sp.ma_san_pham = @id AND sp.trang_thai = 'hien'
            GROUP BY sp.ma_san_pham, sp.ten_san_pham, l.ten_loai, sp.don_vi_tinh, sp.mo_ta
            """, new { id }).Cast<IDictionary<string, object?>>().FirstOrDefault();
        if (r == null) return null;
        decimal salePct = c.ExecuteScalar<decimal?>("""
            SELECT k.phan_tram_giam FROM KM_THEO_SP k
            JOIN CTKM ct ON ct.ma_ctkm = k.ma_ctkm
            WHERE k.ma_san_pham = @id AND ct.trang_thai = 'hoat_dong' AND NOW() BETWEEN ct.ngay_bat_dau AND ct.ngay_ket_thuc
            ORDER BY k.phan_tram_giam DESC, k.ma_ctkm LIMIT 1
            """, new { id }) ?? 0m;
        var variants = c.Query("SELECT ma_bien_the, kich_co, mau_sac, gia_ban, so_luong_ton, hinh_anh FROM BIEN_THE_SP WHERE ma_san_pham=@id AND trang_thai='hien' ORDER BY gia_ban, ma_bien_the", new { id })
            .Cast<IDictionary<string, object?>>()
            .Select(v =>
            {
                decimal orig = D(v, "gia_ban");
                decimal sale = CatalogCache.SalePrice(orig, salePct);
                return new ShopVariant(I(v, "ma_bien_the"), NS(v, "kich_co"), NS(v, "mau_sac"), sale, I(v, "so_luong_ton"), NS(v, "hinh_anh"), orig, salePct);
            }).ToList();
        return (ToProduct(r, salePct), variants);
    }

    // Voucher đang hiệu lực và còn lượt dùng (KM_THEO_VOUCHER JOIN CTKM).
    public List<PromoInfo> Promos()
    {
        using var c = Open();
        return c.Query("""
            SELECT v.ma_voucher, ct.ten_ctkm, v.phan_tram_giam, ct.gia_tri_giam_toi_da, ct.hang_ap_dung, ct.ngay_ket_thuc
            FROM KM_THEO_VOUCHER v JOIN CTKM ct ON ct.ma_ctkm = v.ma_ctkm
            WHERE ct.trang_thai = 'hoat_dong' AND NOW() BETWEEN ct.ngay_bat_dau AND ct.ngay_ket_thuc
              AND (ct.so_luong_gioi_han IS NULL OR ct.so_luot_da_dung < ct.so_luong_gioi_han)
            ORDER BY v.phan_tram_giam DESC, v.ma_voucher
            """, new { archived = Catalog.ArchivedCategory }).Cast<IDictionary<string, object?>>()
            .Select(r => new PromoInfo(S(r, "ma_voucher"), S(r, "ten_ctkm"), D(r, "phan_tram_giam"), ND(r, "gia_tri_giam_toi_da"), NS(r, "hang_ap_dung"), T(r, "ngay_ket_thuc"))).ToList();
    }

    // Các mã khách dùng được cho đơn hiện tại (app mobile dùng), lấy từ PromoChoices().
    public List<UsablePromo> UsablePromos(int customerId, decimal subtotal) => PromoChoices(customerId, subtotal).Usable;

    // Chia voucher đang hiệu lực (Promos()) theo kết quả ApplyVoucher(): mã dùng được sắp theo số tiền giảm nhiều nhất, mã chưa dùng được kèm lý do để trang thanh toán hiện mờ.
    public (List<UsablePromo> Usable, List<UnavailablePromo> Unavailable) PromoChoices(int customerId, decimal subtotal)
    {
        var usable = new List<UsablePromo>();
        var unavailable = new List<UnavailablePromo>();
        using var c = Open();
        foreach (var p in Promos())
        {
            try { usable.Add(new UsablePromo(p, ApplyVoucher(c, null, p.Code, customerId, subtotal).Discount)); }
            catch (OrderError e) { unavailable.Add(new UnavailablePromo(p, e.Message)); }
        }
        // Mã chỉ cần mua thêm (thiếu tiền đơn) đứng trước, các lý do khác (hạng, sinh nhật, khách mới...) xếp sau.
        return (usable.OrderByDescending(x => x.Discount).ThenBy(x => x.Promo.Code).ToList(),
                unavailable.OrderBy(x => x.Reason.Contains("mua thêm") ? 0 : 1).ToList());
    }

    // Đánh giá đang hiện của một sản phẩm cho trang Views/Shop/Detail.cshtml: PHAN_HOI (loai = danh_gia, an_hien = 1) kèm trả lời mới nhất trong TRA_LOI_PHAN_HOI, tối đa 20 dòng mới nhất.
    public List<ProductReview> Reviews(int productId)
    {
        using var c = Open();
        return c.Query("""
            SELECT kh.ten, ph.so_sao, ph.noi_dung, ph.ngay_gui,
                   (SELECT t.noi_dung FROM TRA_LOI_PHAN_HOI t WHERE t.ma_phan_hoi = ph.ma_phan_hoi ORDER BY t.ma_tra_loi DESC LIMIT 1) AS tra_loi
            FROM PHAN_HOI ph LEFT JOIN KHACH_HANG kh ON kh.ma_khach_hang = ph.ma_khach_hang
            WHERE ph.ma_san_pham = @productId AND ph.an_hien = 1 AND ph.loai = 'danh_gia' AND ph.so_sao BETWEEN 1 AND 5
            ORDER BY ph.ngay_gui DESC, ph.ma_phan_hoi DESC LIMIT 20
            """, new { productId }).Cast<IDictionary<string, object?>>()
            .Select(r => new ProductReview(S(r, "ten") is { Length: > 0 } name ? name : "Khách hàng", I(r, "so_sao"), S(r, "noi_dung"),
                Convert.ToDateTime(r["ngay_gui"], CultureInfo.InvariantCulture), NS(r, "tra_loi"))).ToList();
    }

    // Các chương trình khuyến mãi tổng hợp đang diễn ra (gồm cả 3 phần: mã voucher, mức giảm hóa đơn, sản phẩm giảm giá).
    public List<CampaignView> ActiveCampaigns()
    {
        using var c = Open();
        var camps = c.Query("""
            SELECT ma_ctkm, ten_ctkm, ngay_bat_dau, ngay_ket_thuc, gia_tri_giam_toi_da, hang_ap_dung, gioi_han_khach_hang
            FROM CTKM
            WHERE trang_thai = 'hoat_dong' AND NOW() BETWEEN ngay_bat_dau AND ngay_ket_thuc
              AND (so_luong_gioi_han IS NULL OR so_luot_da_dung < so_luong_gioi_han)
            ORDER BY ngay_bat_dau DESC, ma_ctkm DESC
            """).Cast<IDictionary<string, object?>>().ToList();
        if (camps.Count == 0) return [];

        var ids = camps.Select(x => I(x, "ma_ctkm")).ToArray();
        var vouchersByCtkm = c.Query("""
            SELECT ma_ctkm, ma_voucher, phan_tram_giam
            FROM KM_THEO_VOUCHER
            WHERE ma_ctkm IN @ids
            ORDER BY phan_tram_giam DESC, ma_voucher
            """, new { ids }).Cast<IDictionary<string, object?>>()
            .ToLookup(r => I(r, "ma_ctkm"), r => new CampaignVoucherView(S(r, "ma_voucher"), D(r, "phan_tram_giam")));
        var tiersByCtkm = c.Query("""
            SELECT ma_ctkm, muc_tien_don_hang, phan_tram_giam
            FROM KM_THEO_DH
            WHERE ma_ctkm IN @ids
            ORDER BY muc_tien_don_hang
            """, new { ids }).Cast<IDictionary<string, object?>>()
            .ToLookup(r => I(r, "ma_ctkm"), r => new CampaignTierView(D(r, "muc_tien_don_hang"), D(r, "phan_tram_giam")));
        var productsByCtkm = c.Query("""
            SELECT ma_ctkm, ma_san_pham, phan_tram_giam
            FROM KM_THEO_SP
            WHERE ma_ctkm IN @ids
            ORDER BY phan_tram_giam DESC, ma_san_pham
            """, new { ids }).Cast<IDictionary<string, object?>>()
            .ToLookup(r => I(r, "ma_ctkm"), r => (ProductId: I(r, "ma_san_pham"), Percent: D(r, "phan_tram_giam")));

        var catalogById = catalog.Get().Products.ToDictionary(p => p.Id);
        var result = new List<CampaignView>();
        foreach (var row in camps)
        {
            int id = I(row, "ma_ctkm");
            var vouchers = vouchersByCtkm[id].ToList();
            var tiers = tiersByCtkm[id].ToList();
            var products = new List<ShopProduct>();
            foreach (var (productId, pct) in productsByCtkm[id])
            {
                if (!catalogById.TryGetValue(productId, out var cp)) continue;
                var visible = cp.Variants.Where(v => v.Visible).ToList();
                decimal? origMin = visible.Count == 0 ? null : visible.Min(v => v.Price);
                decimal? origMax = visible.Count == 0 ? null : visible.Max(v => v.Price);
                decimal? min = origMin is decimal m1 ? CatalogCache.SalePrice(m1, pct) : null;
                decimal? max = origMax is decimal m2 ? CatalogCache.SalePrice(m2, pct) : null;
                var img = cp.Variants.Where(v => v.Image != null).OrderBy(v => !v.Visible).ThenBy(v => v.Id).FirstOrDefault()?.Image;
                products.Add(new ShopProduct(cp.Id, cp.Name, cp.Category, cp.Unit, cp.Description, img, min, max, visible.Sum(v => v.Stock), origMin, origMax, pct));
            }
            if (vouchers.Count == 0 && tiers.Count == 0 && products.Count == 0) continue;
            result.Add(new CampaignView(
                id,
                S(row, "ten_ctkm"),
                T(row, "ngay_bat_dau"),
                T(row, "ngay_ket_thuc"),
                ND(row, "gia_tri_giam_toi_da"),
                NS(row, "hang_ap_dung"),
                NI(row, "gioi_han_khach_hang"),
                vouchers,
                tiers,
                products));
        }
        return result;
    }


    // Lấy mã khách từ session: khách đăng nhập (customer_id), chưa đăng nhập thì dùng hồ sơ khách mua không tài khoản (guest_id, tạo bởi GuestStore), không có thì trả 0.
    static int CustomerOf(ISession s) => s.GetInt32("customer_id") ?? s.GetInt32("guest_id") ?? 0;

    // Lấy giỏ của khách trong session.
    public Dictionary<int, int> GetCart(ISession s) => CustomerOf(s) is > 0 and var id ? GetCart(id) : [];
    // Lấy giỏ của khách qua CartStore.Get().
    public Dictionary<int, int> GetCart(int customerId) => carts.Get(customerId);
    // Xóa giỏ của khách trong session.
    public void ClearCart(ISession s) { if (CustomerOf(s) > 0) ClearCart(CustomerOf(s)); }
    // Xóa hết giỏ của khách qua CartStore.Save().
    public void ClearCart(int customerId) => carts.Save(customerId, []);
    // Tổng số lượng trong giỏ.
    public int CartCount(ISession s) => GetCart(s).Values.Sum();

    // Thêm vào giỏ của khách trong session.
    public string? AddToCart(ISession session, int variantId, int qty) => AddToCart(CustomerOf(session), variantId, qty);

    // Thêm vào giỏ (web và API cùng gọi): kiểm tra tồn kho trong BIEN_THE_SP, khóa khách qua CartStore.Mutate() để không mất cập nhật.
    public string? AddToCart(int customerId, int variantId, int qty)
    {
        if (customerId <= 0) return "Vui lòng đăng nhập để thêm sản phẩm vào giỏ hàng.";
        if (qty is <= 0 or > 999 || variantId <= 0) return "Số lượng không hợp lệ.";
        return carts.Mutate<string?>(customerId, cart =>
        {
            using var c = Open();
            var stock = c.ExecuteScalar<int?>("""
                SELECT bt.so_luong_ton FROM BIEN_THE_SP bt JOIN SAN_PHAM sp ON sp.ma_san_pham=bt.ma_san_pham
                WHERE bt.ma_bien_the=@variantId AND bt.trang_thai='hien' AND sp.trang_thai='hien'
                """, new { variantId });
            if (stock is null) return "Sản phẩm này hiện không bán.";
            long want = (long)cart.GetValueOrDefault(variantId) + qty;
            if (want > 999) return "Mỗi biến thể được mua tối đa 999 sản phẩm.";
            if (want > stock)
            {
                int have = cart.GetValueOrDefault(variantId);
                return stock == 0 ? "Sản phẩm đã hết hàng."
                    : have == 0 ? $"Vượt quá tồn kho: sản phẩm này chỉ còn {stock} sản phẩm."
                    : have >= stock ? $"Vượt quá tồn kho: giỏ hàng đã có {have}, bằng toàn bộ {stock} sản phẩm còn trong kho."
                    : $"Vượt quá tồn kho: kho còn {stock}, giỏ hàng đã có {have} nên chỉ thêm được tối đa {stock - have} sản phẩm.";
            }
            cart[variantId] = (int)want;
            return null;
        });
    }

    // Đổi số lượng dòng giỏ của khách trong session.
    public void SetQty(ISession session, int variantId, int qty)
    {
        if (CustomerOf(session) > 0) SetQty(CustomerOf(session), variantId, qty);
    }

    // Đổi số lượng dòng giỏ qua CartStore.Mutate(): 0 là xóa, không vượt tồn kho BIEN_THE_SP hoặc 999.
    public string? SetQty(int customerId, int variantId, int qty) => carts.Mutate<string?>(customerId, cart =>
    {
        if (!cart.ContainsKey(variantId)) return "Không tìm thấy sản phẩm trong giỏ hàng.";
        if (qty <= 0) { cart.Remove(variantId); return null; }
        if (qty > 999) return "Số lượng không hợp lệ.";
        using var c = Open();
        var stock = c.ExecuteScalar<int?>("""
            SELECT bt.so_luong_ton FROM BIEN_THE_SP bt JOIN SAN_PHAM sp ON sp.ma_san_pham=bt.ma_san_pham
            WHERE bt.ma_bien_the=@variantId AND bt.trang_thai='hien' AND sp.trang_thai='hien'
            """, new { variantId });
        if (stock is null || stock < qty) return "Sản phẩm không còn bán hoặc không đủ tồn kho.";
        cart[variantId] = qty;
        return null;
    });

    // Lấy các dòng giỏ của khách trong session.
    public List<CartLine> CartLines(ISession session) => CustomerOf(session) > 0 ? CartLines(CustomerOf(session)) : [];

    // Dòng giỏ: số lượng từ CartStore, giá gốc và % giảm giá từ KM_THEO_SP đang hiệu lực, OnSale = false khi sản phẩm đã ẩn; giữ dòng hết hàng đến khi checkout từ chối hoặc khách xóa.
    public List<CartLine> CartLines(int customerId)
    {
        var cart = GetCart(customerId);
        if (cart.Count == 0) return [];
        var ids = cart.Keys.ToArray();
        using var c = Open();
        var rows = c.Query("""
            SELECT bt.ma_bien_the, sp.ma_san_pham, sp.ten_san_pham, bt.kich_co, bt.mau_sac, bt.hinh_anh, bt.gia_ban,
                   CASE WHEN bt.trang_thai='hien' AND sp.trang_thai='hien' THEN bt.so_luong_ton ELSE 0 END AS stock,
                   bt.trang_thai='hien' AND sp.trang_thai='hien' AS on_sale
            FROM BIEN_THE_SP bt JOIN SAN_PHAM sp ON sp.ma_san_pham=bt.ma_san_pham WHERE bt.ma_bien_the IN @ids
            """, new { ids }).Cast<IDictionary<string, object?>>().ToList();
        if (rows.Count == 0) return [];

        var prodIds = rows.Select(r => I(r, "ma_san_pham")).Distinct().ToArray();
        var saleMap = c.Query("""
            SELECT k.ma_san_pham, k.phan_tram_giam
            FROM KM_THEO_SP k JOIN CTKM ct ON ct.ma_ctkm = k.ma_ctkm
            WHERE k.ma_san_pham IN @prodIds AND ct.trang_thai = 'hoat_dong' AND NOW() BETWEEN ct.ngay_bat_dau AND ct.ngay_ket_thuc
            ORDER BY k.phan_tram_giam DESC, k.ma_ctkm
            """, new { prodIds }).Cast<IDictionary<string, object?>>()
            .GroupBy(r => I(r, "ma_san_pham"))
            .ToDictionary(g => g.Key, g => D(g.First(), "phan_tram_giam"));

        return rows.Select(r =>
        {
            int prodId = I(r, "ma_san_pham");
            decimal orig = D(r, "gia_ban");
            decimal pct = saleMap.GetValueOrDefault(prodId);
            decimal sale = CatalogCache.SalePrice(orig, pct);
            return new CartLine(I(r, "ma_bien_the"), prodId, S(r, "ten_san_pham"), NS(r, "kich_co"), NS(r, "mau_sac"), NS(r, "hinh_anh"),
                sale, cart[I(r, "ma_bien_the")], I(r, "stock"), orig, pct, I(r, "on_sale") == 1);
        }).OrderBy(l => l.Name).ToList();
    }

    // Phương thức thanh toán mô phỏng từ PHUONG_THUC_THANH_TOAN (migration 003 tạo sẵn).
    public List<PaymentMethod> PaymentMethods()
    {
        using var c = Open();
        return c.Query<PaymentMethod>("""
            SELECT ma_phuong_thuc_thanh_toan AS Id,ten_phuong_thuc_thanh_toan AS Name
            FROM PHUONG_THUC_THANH_TOAN WHERE trang_thai='hoat_dong' ORDER BY ma_phuong_thuc_thanh_toan
            """).ToList();
    }

    // Người nhận mặc định khi thanh toán: lấy từ SO_DIA_CHI (ưu tiên địa chỉ mặc định), không có thì lấy họ tên và SĐT trong KHACH_HANG.
    public ReceiverInfo Receiver(int customerId)
    {
        using var c = Open();
        var a = c.Query("SELECT ten_nguoi_nhan, sdt_nguoi_nhan, dia_chi_chi_tiet FROM SO_DIA_CHI WHERE ma_khach_hang=@customerId ORDER BY la_mac_dinh DESC, ma_dia_chi LIMIT 1", new { customerId })
            .Cast<IDictionary<string, object?>>().FirstOrDefault();
        if (a != null) return new ReceiverInfo(S(a, "ten_nguoi_nhan"), S(a, "sdt_nguoi_nhan"), S(a, "dia_chi_chi_tiet"));
        var k = c.Query("SELECT CONCAT(ho_lot, ' ', ten) AS ten, so_dien_thoai FROM KHACH_HANG WHERE ma_khach_hang=@customerId", new { customerId })
            .Cast<IDictionary<string, object?>>().FirstOrDefault();
        return new ReceiverInfo(k == null ? "" : S(k, "ten"), k == null ? "" : S(k, "so_dien_thoai"), "");
    }

    // Kiểm tra voucher (KM_THEO_VOUCHER, CTKM): còn hạn, đúng hạng, mã khách mới ở lần mua đầu, mã sinh nhật trong tháng sinh, còn lượt theo Catalog.VoucherUseLimit(), đơn đạt mức tiền thấp nhất của chương trình; trả mã CTKM và số tiền giảm.
    (int CtkmId, decimal Discount) ApplyVoucher(MySqlConnection c, MySqlTransaction? tx, string code, int customerId, decimal subtotal)
    {
        // Đang đặt hàng (có giao dịch): khóa dòng chương trình để nhiều khách đặt cùng lúc lần lượt kiểm tra lượt dùng, không vượt giới hạn.
        string lockRow = tx != null ? " FOR UPDATE OF ct" : "";
        var km = c.Query($"""
            SELECT k.ma_ctkm, ct.ten_ctkm, k.phan_tram_giam, ct.gia_tri_giam_toi_da, ct.hang_ap_dung, ct.so_luong_gioi_han, ct.so_luot_da_dung, ct.gioi_han_khach_hang
            FROM KM_THEO_VOUCHER k JOIN CTKM ct ON ct.ma_ctkm = k.ma_ctkm
            WHERE k.ma_voucher = @code AND ct.trang_thai = 'hoat_dong' AND NOW() BETWEEN ct.ngay_bat_dau AND ct.ngay_ket_thuc{lockRow}
            """, new { code }, tx).Cast<IDictionary<string, object?>>().FirstOrDefault()
            ?? throw new OrderError("Mã giảm giá không hợp lệ hoặc đã hết hạn.");
        var member = c.Query("SELECT hang_thanh_vien, tong_chi_tieu FROM KHACH_HANG WHERE ma_khach_hang=@customerId", new { customerId }, tx).Cast<IDictionary<string, object?>>().First();
        string tier = MemberTier.Effective(S(member, "hang_thanh_vien"), D(member, "tong_chi_tieu"));
        string? needTier = NS(km, "hang_ap_dung");
        if (Catalog.IsBirthdayPromo(S(km, "ten_ctkm")) && !Catalog.IsBirthdayMonth(c.ExecuteScalar<DateTime?>("SELECT ngay_sinh FROM KHACH_HANG WHERE ma_khach_hang=@customerId", new { customerId }, tx), DateTime.Today))
            throw new OrderError("Mã sinh nhật chỉ dùng được trong tháng sinh của bạn. Vui lòng kiểm tra ngày sinh trong hồ sơ.");
        if (!MemberTier.Satisfies(tier, needTier)) throw new OrderError($"Mã này áp dụng cho: {MemberTier.RequirementLabel(needTier)}.");
        bool newCustomerOnly = Catalog.IsNewCustomerPromo(S(km, "ten_ctkm"));
        if (newCustomerOnly && c.ExecuteScalar<int>("SELECT COUNT(*) FROM DON_HANG WHERE ma_khach_hang=@customerId AND trang_thai_don_hang <> 'da_huy'", new { customerId }, tx) > 0)
            throw new OrderError("Mã dành cho khách mới chỉ dùng được ở lần mua hàng đầu tiên.");
        if (NI(km, "so_luong_gioi_han") is int lim && I(km, "so_luot_da_dung") >= lim) throw new OrderError("Mã giảm giá đã hết lượt sử dụng.");
        int ctId = I(km, "ma_ctkm");
        int? perLimit = Catalog.VoucherUseLimit(newCustomerOnly, needTier) ?? NI(km, "gioi_han_khach_hang");
        if (perLimit is int per
            && c.ExecuteScalar<int>("""
                SELECT COUNT(*) FROM LUOT_SU_DUNG_KHUYEN_MAI l
                JOIN DON_HANG d ON d.ma_don_hang = l.ma_don_hang
                WHERE l.ma_ctkm=@ctId AND l.ma_khach_hang=@customerId AND d.ma_ctkm = l.ma_ctkm
                """, new { ctId, customerId }, tx) >= per)
            throw new OrderError($"Bạn đã dùng hết số lần cho phép của nhóm mã này (tối đa {per} lần).");
        // Mã thuộc chương trình có mức tiền hóa đơn (KM_THEO_DH) chỉ dùng khi đơn đạt mức thấp nhất của chương trình đó.
        if (c.ExecuteScalar<decimal?>("SELECT MIN(muc_tien_don_hang) FROM KM_THEO_DH WHERE ma_ctkm=@ctId", new { ctId }, tx) is decimal minOrder && subtotal < minOrder)
            throw new OrderError($"Áp dụng cho đơn từ {Fmt.Money(minOrder)}, mua thêm {Fmt.Money(minOrder - subtotal)} để dùng mã này.");
        decimal discount = Math.Round(subtotal * D(km, "phan_tram_giam") / 100, 0);
        if (ND(km, "gia_tri_giam_toi_da") is decimal max) discount = Math.Min(discount, max);
        return (ctId, discount);
    }

    // Xem trước số tiền giảm ở trang thanh toán (gọi ApplyVoucher(), không ghi CSDL).
    public (decimal Discount, string? Error) PreviewVoucher(int customerId, string code, decimal subtotal)
    {
        try { using var c = Open(); return (ApplyVoucher(c, null, code.Trim(), customerId, subtotal).Discount, null); }
        catch (OrderError e) { return (0, e.Message); }
    }

    // Mức giảm theo đơn còn dùng được cho khách: KM_THEO_DH JOIN CTKM, lọc còn hạn, còn lượt, đúng hạng và chưa vượt giới hạn mỗi khách; chương trình sinh nhật chỉ áp trong tháng sinh, chương trình khách mới chỉ áp khi chưa có đơn (như ApplyVoucher()); đang đặt hàng thì khóa dòng chương trình.
    List<OrderPromo> OrderPromos(MySqlConnection c, MySqlTransaction? tx, int customerId)
    {
        var member = c.Query("""
            SELECT hang_thanh_vien, tong_chi_tieu, ngay_sinh,
                   (SELECT COUNT(*) FROM DON_HANG WHERE ma_khach_hang = @customerId AND trang_thai_don_hang <> 'da_huy') AS so_don
            FROM KHACH_HANG WHERE ma_khach_hang=@customerId
            """, new { customerId }, tx).Cast<IDictionary<string, object?>>().First();
        string tier = MemberTier.Effective(S(member, "hang_thanh_vien"), D(member, "tong_chi_tieu"));
        bool birthdayMonth = Catalog.IsBirthdayMonth(member["ngay_sinh"] as DateTime?, DateTime.Today);
        bool firstOrder = Convert.ToInt64(member["so_don"]) == 0;
        string lockRow = tx != null ? " FOR UPDATE OF ct" : "";
        return c.Query($"""
            SELECT d.ma_ctkm, ct.ten_ctkm, d.muc_tien_don_hang, d.phan_tram_giam, ct.gia_tri_giam_toi_da
            FROM KM_THEO_DH d JOIN CTKM ct ON ct.ma_ctkm = d.ma_ctkm
            WHERE ct.trang_thai = 'hoat_dong' AND NOW() BETWEEN ct.ngay_bat_dau AND ct.ngay_ket_thuc
              AND (ct.so_luong_gioi_han IS NULL OR ct.so_luot_da_dung < ct.so_luong_gioi_han)
              AND (ct.hang_ap_dung IS NULL OR ct.hang_ap_dung = @tier OR (ct.hang_ap_dung = 'bac' AND @tier = 'vang'))
              AND (ct.gioi_han_khach_hang IS NULL OR ct.gioi_han_khach_hang >
                   (SELECT COUNT(*) FROM LUOT_SU_DUNG_KHUYEN_MAI l
                    JOIN DON_HANG dh ON dh.ma_don_hang = l.ma_don_hang
                    WHERE l.ma_ctkm = ct.ma_ctkm AND l.ma_khach_hang = @customerId AND dh.ma_ctkm = l.ma_ctkm))
            ORDER BY d.muc_tien_don_hang{lockRow}
            """, new { tier, customerId }, tx).Cast<IDictionary<string, object?>>()
            .Where(r => (birthdayMonth || !Catalog.IsBirthdayPromo(S(r, "ten_ctkm"))) && (firstOrder || !Catalog.IsNewCustomerPromo(S(r, "ten_ctkm"))))
            .Select(r => new OrderPromo(I(r, "ma_ctkm"), S(r, "ten_ctkm"), D(r, "muc_tien_don_hang"), D(r, "phan_tram_giam"), ND(r, "gia_tri_giam_toi_da"))).ToList();
    }

    // Tính tiền giảm của một mức giảm theo đơn, không vượt mức giảm tối đa.
    static decimal PromoDiscount(OrderPromo p, decimal subtotal)
    {
        decimal discount = Math.Round(subtotal * p.Percent / 100, 0);
        return p.MaxDiscount is decimal max ? Math.Min(discount, max) : discount;
    }

    // Mức giảm lớn nhất mà tạm tính hiện tại đã đạt; gọi từ BestOrderPromo(), OrderUpsell() và WriteOrder().
    static AppliedOrderPromo? BestOf(List<OrderPromo> promos, decimal subtotal) => promos.Where(p => p.Threshold <= subtotal)
        .Select(p => new AppliedOrderPromo(p.CtkmId, p.Name, PromoDiscount(p, subtotal))).MaxBy(x => x.Discount);

    // Mức giảm theo đơn đang đạt cho trang giỏ hàng và thanh toán (CartController), không ghi CSDL.
    public AppliedOrderPromo? BestOrderPromo(int customerId, decimal subtotal)
    {
        using var c = Open();
        return BestOf(OrderPromos(c, null, customerId), subtotal);
    }

    // Gợi ý mua thêm ở giỏ hàng: tìm mức giảm gần nhất chưa đạt (cao hơn mức đang có), rồi chọn tối đa 4 sản phẩm còn hàng từ CatalogCache (tính giá sau giảm KM_THEO_SP), ưu tiên món rẻ nhất đủ bù phần thiếu; mỗi món kèm biến thể còn hàng rẻ nhất để nút Thêm vào giỏ thêm thẳng.
    public CartUpsell? OrderUpsell(int customerId, List<CartLine> lines, decimal subtotal)
    {
        using var c = Open();
        var promos = OrderPromos(c, null, customerId);
        decimal current = BestOf(promos, subtotal)?.Discount ?? 0;
        var next = promos.Where(p => p.Threshold > subtotal && PromoDiscount(p, p.Threshold) > current).OrderBy(p => p.Threshold).FirstOrDefault();
        if (next == null) return null;
        decimal missing = next.Threshold - subtotal;
        var inCart = lines.Select(l => l.ProductId).ToHashSet();
        var snap = catalog.Get();
        var items = snap.Products.Where(p => !inCart.Contains(p.Id)).Select(p => (Product: p, Sellable: p.Variants.Where(v => v.Visible && v.Stock > 0).ToList()))
            .Where(x => x.Sellable.Count > 0)
            .Select(x =>
            {
                decimal pct = snap.ActivePromo(x.Product.Id)?.Percent ?? 0m;
                var cheapest = x.Sellable.OrderBy(v => v.Price).ThenBy(v => v.Id).First();
                decimal price = CatalogCache.SalePrice(cheapest.Price, pct);
                return new UpsellItem(x.Product.Id, x.Product.Name, x.Product.Variants.FirstOrDefault(v => v.Image != null)?.Image, price, x.Sellable.Count == 1 ? x.Sellable[0].Id : null, cheapest.Id);
            })
            .ToList();
        var chosen = items.Where(i => i.Price >= missing).OrderBy(i => i.Price).Concat(items.Where(i => i.Price < missing).OrderByDescending(i => i.Price)).Take(4).ToList();
        return new CartUpsell(next.Name, missing, next.Percent, PromoDiscount(next, next.Threshold), chosen);
    }

    // Phí vận chuyển: miễn phí từ FreeShipFrom (500.000đ), còn lại ShipFee (30.000đ).
    public static decimal ShippingFor(decimal subtotal) => subtotal >= FreeShipFrom || subtotal == 0 ? 0 : ShipFee;

    // Đặt đơn từ giỏ cho mobile trong một transaction: gửi lại cùng Idempotency-Key thì trả đơn cũ, không đọc hay xóa giỏ mới hơn.
    public (int? OrderId, string? Error, bool Replayed) PlaceCartOrder(int customerId, ReceiverInfo to, int payMethod, string? voucher, string requestKey, bool orderPromo = false)
    {
        if (string.IsNullOrWhiteSpace(requestKey) || requestKey.Length > 128 || requestKey.Any(ch => ch < 33 || ch > 126))
            return (null, "Idempotency-Key phải gồm 1–128 ký tự ASCII hiển thị.", false);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            System.Text.Json.JsonSerializer.Serialize(new { Name = to.Name.Trim(), Phone = to.Phone.Trim(), Address = to.Address.Trim(), payMethod, Voucher = voucher?.Trim() ?? "" }))));
        using var c = Open();
        c.Open();
        using var tx = c.BeginTransaction();
        try
        {
            CartStore.LockCustomer(c, tx, customerId);
            var prior = c.QueryFirstOrDefault<OrderRequestRow>(
                "SELECT request_hash AS Hash,order_id AS Id FROM MOBILE_ORDER_REQUEST WHERE customer_id=@customerId AND request_key=@requestKey",
                new { customerId, requestKey }, tx);
            if (prior is { } old)
                return old.Hash == hash ? (old.Id, null, true) : (null, "Idempotency-Key đã được sử dụng với nội dung khác.", false);
            var cart = carts.ReadLocked(c, tx, customerId);
            var orderId = WriteOrder(c, tx, customerId, to, payMethod, voucher, cart, orderPromo);
            c.Execute("INSERT INTO MOBILE_ORDER_REQUEST(customer_id,request_key,request_hash,order_id) VALUES (@customerId,@requestKey,@hash,@orderId)",
                new { customerId, requestKey, hash, orderId }, tx);
            CartStore.WriteLocked(c, tx, customerId, []);
            tx.Commit();
            catalog.Clear();
            return (orderId, null, false);
        }
        catch (OrderError error) { return (null, error.Message, false); }
    }

    // Đặt đơn của khách mua bằng số điện thoại trong một transaction: đọc giỏ của hồ sơ đang dùng (guestId), ghi đơn cho hồ sơ theo số điện thoại (customerId, có thể là hồ sơ cũ của cùng số), áp mức giảm theo đơn rồi xóa giỏ; không dùng mã giảm giá.
    public (int? OrderId, string? Error) PlaceGuestOrder(int guestId, int customerId, ReceiverInfo to, int payMethod)
    {
        using var c = Open();
        c.Open();
        using var tx = c.BeginTransaction();
        try
        {
            foreach (var id in new[] { guestId, customerId }.Distinct().Order()) CartStore.LockCustomer(c, tx, id);
            var cart = carts.ReadLocked(c, tx, guestId);
            var order = WriteOrder(c, tx, customerId, to, payMethod, null, cart, orderPromo: true);
            CartStore.WriteLocked(c, tx, guestId, []);
            tx.Commit();
            catalog.Clear();
            return (order, null);
        }
        catch (OrderError error) { return (null, error.Message); }
    }

    // Đặt đơn cho web với giỏ truyền vào; dùng chung WriteOrder().
    public (int? OrderId, string? Error) PlaceOrder(int customerId, ReceiverInfo to, int payMethod, string? voucher, Dictionary<int, int> cart)
    {
        using var c = Open();
        c.Open();
        using var tx = c.BeginTransaction();
        try
        {
            CartStore.LockCustomer(c, tx, customerId);
            var order = WriteOrder(c, tx, customerId, to, payMethod, voucher, cart);
            tx.Commit();
            catalog.Clear();
            return (order, null);
        }
        catch (OrderError error) { return (null, error.Message); }
    }

    // Ghi đơn trong transaction: kiểm tra giỏ và người nhận, ghi DON_HANG, CHI_TIET_DON_HANG, VAN_CHUYEN, LUOT_SU_DUNG_KHUYEN_MAI, SO_DIA_CHI và trừ tồn kho; orderPromo = true (web) thì đơn không dùng mã được áp mức giảm theo đơn.
    int WriteOrder(MySqlConnection c, MySqlTransaction tx, int customerId, ReceiverInfo to, int payMethod, string? voucher, Dictionary<int, int> cart, bool orderPromo = false)
    {
        if (cart.Count == 0) throw new OrderError("Giỏ hàng đang trống.");
        if (cart.Any(x => x.Key <= 0 || x.Value is <= 0 or > 999)) throw new OrderError("Số lượng không hợp lệ.");
        if (string.IsNullOrWhiteSpace(to.Name) || to.Name.Length > 100 || string.IsNullOrWhiteSpace(to.Address) || to.Address.Length > 255)
            throw new OrderError("Vui lòng nhập họ tên (tối đa 100 ký tự) và địa chỉ (tối đa 255 ký tự).");
        if (!System.Text.RegularExpressions.Regex.IsMatch(to.Phone.Trim(), @"^0\d{9}$"))
            throw new OrderError("Số điện thoại cần gồm 10 chữ số, bắt đầu bằng 0.");
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM PHUONG_THUC_THANH_TOAN WHERE ma_phuong_thuc_thanh_toan=@payMethod AND trang_thai='hoat_dong'", new { payMethod }, tx) != 1)
            throw new OrderError("Phương thức thanh toán không hợp lệ hoặc đã ngừng hoạt động.");
        var lockedVariants = new List<(int Variant, int ProductId, int Qty, decimal OrigPrice)>();
        foreach (var (variant, qty) in cart.OrderBy(k => k.Key))
        {
            var row = c.Query("""
                SELECT bt.ma_san_pham, bt.gia_ban, bt.so_luong_ton, sp.ten_san_pham
                FROM BIEN_THE_SP bt JOIN SAN_PHAM sp ON sp.ma_san_pham=bt.ma_san_pham
                WHERE bt.ma_bien_the=@variant AND bt.trang_thai='hien' AND sp.trang_thai='hien' FOR UPDATE
                """, new { variant }, tx).Cast<IDictionary<string, object?>>().FirstOrDefault()
                ?? throw new OrderError("Có sản phẩm trong giỏ không còn bán, vui lòng kiểm tra lại giỏ hàng.");
            if (qty > I(row, "so_luong_ton")) throw new OrderError($"{S(row, "ten_san_pham")} không đủ tồn kho.");
            lockedVariants.Add((variant, I(row, "ma_san_pham"), qty, D(row, "gia_ban")));
        }

        // Tầng 1: Khuyến mãi trực tiếp theo sản phẩm (KM_THEO_SP đang hiệu lực, chọn % cao nhất).
        var prodIds = lockedVariants.Select(x => x.ProductId).Distinct().ToArray();
        var prodPromos = prodIds.Length == 0
            ? new Dictionary<int, (int CtkmId, decimal Percent)>()
            : c.Query("""
                SELECT k.ma_san_pham, k.ma_ctkm, k.phan_tram_giam
                FROM KM_THEO_SP k JOIN CTKM ct ON ct.ma_ctkm = k.ma_ctkm
                WHERE k.ma_san_pham IN @prodIds AND ct.trang_thai = 'hoat_dong' AND NOW() BETWEEN ct.ngay_bat_dau AND ct.ngay_ket_thuc
                ORDER BY k.phan_tram_giam DESC, k.ma_ctkm
                """, new { prodIds }, tx).Cast<IDictionary<string, object?>>()
                .GroupBy(r => I(r, "ma_san_pham"))
                .ToDictionary(g => g.Key, g => (CtkmId: I(g.First(), "ma_ctkm"), Percent: D(g.First(), "phan_tram_giam")));

        decimal grossSubtotal = 0, afterProductSubtotal = 0, totalProductDiscount = 0;
        var priced = new List<(int Variant, int Qty, decimal OrigPrice, decimal LineDiscount, decimal LineAmount)>();
        var discountByCtkm = new Dictionary<int, decimal>();
        foreach (var (variant, productId, qty, origPrice) in lockedVariants)
        {
            var hasPromo = prodPromos.TryGetValue(productId, out var pp);
            decimal saleUnit = hasPromo ? CatalogCache.SalePrice(origPrice, pp.Percent) : origPrice;
            decimal lineDiscount = Math.Max(0m, origPrice - saleUnit) * qty;
            decimal lineAmount = saleUnit * qty;
            grossSubtotal += origPrice * qty;
            afterProductSubtotal += lineAmount;
            totalProductDiscount += lineDiscount;
            priced.Add((variant, qty, origPrice, lineDiscount, lineAmount));
            if (hasPromo && lineDiscount > 0)
                discountByCtkm[pp.CtkmId] = discountByCtkm.GetValueOrDefault(pp.CtkmId) + lineDiscount;
        }

        // Tầng 2: Trên tổng tiền hàng sau giảm SP, áp Voucher hoặc Mức tiền hóa đơn (không cộng dồn hai loại cấp đơn).
        int? orderCtkm = null; decimal orderDiscount = 0;
        if (!string.IsNullOrWhiteSpace(voucher))
        {
            var promotion = ApplyVoucher(c, tx, voucher.Trim(), customerId, afterProductSubtotal);
            orderCtkm = promotion.CtkmId; orderDiscount = Math.Clamp(promotion.Discount, 0, afterProductSubtotal);
        }
        else if (orderPromo && BestOf(OrderPromos(c, tx, customerId), afterProductSubtotal) is { } auto)
        {
            orderCtkm = auto.CtkmId; orderDiscount = Math.Clamp(auto.Discount, 0, afterProductSubtotal);
        }
        if (orderCtkm is int usedOrderCtkm && orderDiscount > 0)
            discountByCtkm[usedOrderCtkm] = discountByCtkm.GetValueOrDefault(usedOrderCtkm) + orderDiscount;

        decimal totalDiscount = totalProductDiscount + orderDiscount;
        decimal ship = ShippingFor(afterProductSubtotal), total = Math.Max(0, afterProductSubtotal - orderDiscount) + ship;
        int order = c.ExecuteScalar<int>("""
            INSERT INTO DON_HANG(ma_khach_hang,ma_nhan_vien,ngay_dat,ten_nguoi_nhan,sdt_nguoi_nhan,dia_chi_giao_hang,ma_ctkm,
                tam_tinh,tong_tien_giam_gia,tong_thanh_toan,ma_phuong_thuc_thanh_toan,trang_thai_thanh_toan,trang_thai_don_hang)
            VALUES (@customerId,NULL,NOW(),@name,@phone,@address,@orderCtkm,@grossSubtotal,@totalDiscount,@total,@payMethod,'chua_thanh_toan','cho_xac_nhan');
            SELECT LAST_INSERT_ID();
            """, new { customerId, name = to.Name.Trim(), phone = to.Phone.Trim(), address = to.Address.Trim(), orderCtkm, grossSubtotal, totalDiscount, total, payMethod }, tx);
        foreach (var (variant, qty, origPrice, lineDiscount, lineAmount) in priced)
        {
            c.Execute("UPDATE BIEN_THE_SP SET so_luong_ton=so_luong_ton-@qty WHERE ma_bien_the=@variant", new { qty, variant }, tx);
            c.Execute("INSERT INTO CHI_TIET_DON_HANG(ma_don_hang,ma_bien_the,so_luong,don_gia,giam_gia,thanh_tien) VALUES (@order,@variant,@qty,@origPrice,@lineDiscount,@lineAmount)",
                new { order, variant, qty, origPrice, lineDiscount, lineAmount }, tx);
        }
        c.Execute("INSERT INTO VAN_CHUYEN(ma_don_hang,ma_nhan_vien,ten_don_vi_van_chuyen,ma_van_don,phi_van_chuyen,trang_thai) VALUES (@order,NULL,'Giao hàng tiêu chuẩn',NULL,@ship,'cho_lay_hang')", new { order, ship }, tx);
        foreach (var (ctkmId, amt) in discountByCtkm.OrderBy(x => x.Key))
        {
            if (amt <= 0) continue;
            c.Execute("INSERT INTO LUOT_SU_DUNG_KHUYEN_MAI(ma_ctkm,ma_khach_hang,ma_don_hang,so_tien_giam,ngay_su_dung) VALUES (@ctkmId,@customerId,@order,@amt,NOW())",
                new { ctkmId, customerId, order, amt }, tx);
        }
        if (orderCtkm is int ctkmToCount)
            c.Execute("UPDATE CTKM SET so_luot_da_dung=so_luot_da_dung+1 WHERE ma_ctkm=@ctkmToCount", new { ctkmToCount }, tx);
        if(c.ExecuteScalar<int>("SELECT COUNT(*) FROM SO_DIA_CHI WHERE ma_khach_hang=@customerId",new {customerId},tx)==0)
            c.Execute("INSERT INTO SO_DIA_CHI(ma_khach_hang,ten_nguoi_nhan,sdt_nguoi_nhan,dia_chi_chi_tiet,la_mac_dinh) VALUES (@customerId,@name,@phone,@address,1)",
                new {customerId,name=to.Name.Trim(),phone=to.Phone.Trim(),address=to.Address.Trim()},tx);
        return order;
    }

    // Đơn hàng của khách (DON_HANG, PHUONG_THUC_THANH_TOAN, VAN_CHUYEN, HOA_DON) kèm các dòng CHI_TIET_DON_HANG; truyền orderId để lấy một đơn.
    public List<MyOrder> Orders(int customerId, int? orderId = null, int? page = null, int pageSize = 20, string? status = null)
    {
        using var c = Open();
        var orders = c.Query("""
            SELECT dh.ma_don_hang, dh.ngay_dat, dh.trang_thai_don_hang, dh.trang_thai_thanh_toan, p.ten_phuong_thuc_thanh_toan,
                   dh.ten_nguoi_nhan, dh.sdt_nguoi_nhan, dh.dia_chi_giao_hang, dh.ly_do_huy, vc.ten_don_vi_van_chuyen, vc.ma_van_don,
                   dh.tam_tinh, dh.tong_tien_giam_gia, IFNULL(vc.phi_van_chuyen, 0) AS phi_ship, dh.tong_thanh_toan, hd.so_hoa_don
            FROM DON_HANG dh
            JOIN PHUONG_THUC_THANH_TOAN p ON p.ma_phuong_thuc_thanh_toan = dh.ma_phuong_thuc_thanh_toan
            LEFT JOIN VAN_CHUYEN vc ON vc.ma_don_hang = dh.ma_don_hang
            LEFT JOIN HOA_DON hd ON hd.ma_don_hang = dh.ma_don_hang
            WHERE dh.ma_khach_hang = @customerId AND (@orderId IS NULL OR dh.ma_don_hang = @orderId)
              AND (@status IS NULL OR dh.trang_thai_don_hang=@status)
            ORDER BY dh.ma_don_hang DESC
            """ + (page.HasValue ? " LIMIT @pageSize OFFSET @offset" : ""),
            new { customerId, orderId, status, pageSize, offset = ((long)(page ?? 1)-1)*pageSize }).Cast<IDictionary<string, object?>>().ToList();
        if (orders.Count == 0) return [];

        var ids = orders.Select(o => I(o, "ma_don_hang")).ToArray();
        var lines = c.Query("""
            SELECT ct.ma_don_hang, sp.ma_san_pham, sp.ten_san_pham, bt.kich_co, bt.mau_sac, ct.so_luong, ct.don_gia, ct.thanh_tien, bt.hinh_anh
            FROM CHI_TIET_DON_HANG ct JOIN BIEN_THE_SP bt ON bt.ma_bien_the = ct.ma_bien_the JOIN SAN_PHAM sp ON sp.ma_san_pham = bt.ma_san_pham
            WHERE ct.ma_don_hang IN @ids ORDER BY sp.ten_san_pham
            """, new { ids }).Cast<IDictionary<string, object?>>()
            .ToLookup(r => I(r, "ma_don_hang"), r => new OrderLineView(S(r, "ten_san_pham"),
                string.Join(" / ", new[] { NS(r, "kich_co"), NS(r, "mau_sac") }.Where(s => !string.IsNullOrWhiteSpace(s))),
                I(r, "so_luong"), D(r, "don_gia"), D(r, "thanh_tien"), NS(r, "hinh_anh"), I(r, "ma_san_pham")));

        return orders.Select(o => new MyOrder
        {
            Id = I(o, "ma_don_hang"), Date = T(o, "ngay_dat"), Status = S(o, "trang_thai_don_hang"), PayStatus = S(o, "trang_thai_thanh_toan"),
            PayMethod = S(o, "ten_phuong_thuc_thanh_toan"), Receiver = S(o, "ten_nguoi_nhan"), Phone = S(o, "sdt_nguoi_nhan"), Address = S(o, "dia_chi_giao_hang"),
            CancelReason = NS(o, "ly_do_huy"), Carrier = NS(o, "ten_don_vi_van_chuyen"), Tracking = NS(o, "ma_van_don"),
            Subtotal = D(o, "tam_tinh"), Discount = D(o, "tong_tien_giam_gia"), Ship = D(o, "phi_ship"), Total = D(o, "tong_thanh_toan"), Invoice = NS(o, "so_hoa_don"),
            Lines = lines[I(o, "ma_don_hang")].ToList(),
        }).ToList();
    }

    // Đếm đơn của khách trong DON_HANG, lọc theo trạng thái; OrdersController của API dùng để phân trang.
    public long OrderCount(int customerId, string? status = null)
    {
        using var c = Open();
        return c.ExecuteScalar<long>("SELECT COUNT(*) FROM DON_HANG WHERE ma_khach_hang=@customerId AND (@status IS NULL OR trang_thai_don_hang=@status)",new {customerId,status});
    }

    // Khách hủy đơn: chỉ khi đơn còn cho_xac_nhan; trong transaction cộng lại tồn kho BIEN_THE_SP, chuyển DON_HANG sang da_huy và VAN_CHUYEN sang that_bai.
    public string? CancelOrder(int customerId, int orderId)
    {
        using var c = Open();
        c.Open();
        using var tx = c.BeginTransaction();
        CartStore.LockCustomer(c, tx, customerId);
        var status = c.ExecuteScalar<string>("SELECT trang_thai_don_hang FROM DON_HANG WHERE ma_don_hang=@orderId AND ma_khach_hang=@customerId FOR UPDATE", new { orderId, customerId }, tx);
        if (status == null) return "Không tìm thấy đơn hàng.";
        if (status != "cho_xac_nhan") return "Đơn hàng đã được cửa hàng xử lý nên không thể tự hủy. Vui lòng liên hệ cửa hàng.";
        if (c.ExecuteScalar<string>("SELECT trang_thai_thanh_toan FROM DON_HANG WHERE ma_don_hang=@orderId", new { orderId }, tx) == "da_thanh_toan")
            return "Đơn hàng đã thanh toán. Vui lòng liên hệ cửa hàng để hủy và hoàn tiền.";
        c.Execute("UPDATE BIEN_THE_SP bt JOIN CHI_TIET_DON_HANG ct ON ct.ma_bien_the = bt.ma_bien_the SET bt.so_luong_ton = bt.so_luong_ton + ct.so_luong WHERE ct.ma_don_hang = @orderId", new { orderId }, tx);
        c.Execute("UPDATE DON_HANG SET trang_thai_don_hang='da_huy', ly_do_huy='Khách hàng tự hủy đơn' WHERE ma_don_hang=@orderId", new { orderId }, tx);
        c.Execute("UPDATE VAN_CHUYEN SET trang_thai='that_bai' WHERE ma_don_hang=@orderId", new { orderId }, tx);
        RefundVoucher(c, tx, orderId);
        tx.Commit();
        catalog.Clear();
        return null;
    }

    // Đơn bị hủy: hoàn lại lượt dùng voucher / mức đơn đã áp dụng (l.ma_ctkm = d.ma_ctkm) và xóa lượt dùng của đơn.
    static void RefundVoucher(MySqlConnection c, MySqlTransaction tx, int orderId)
    {
        c.Execute("""
            UPDATE CTKM ct JOIN (
                SELECT l.ma_ctkm, COUNT(*) AS n
                FROM LUOT_SU_DUNG_KHUYEN_MAI l
                JOIN DON_HANG d ON d.ma_don_hang = l.ma_don_hang
                WHERE l.ma_don_hang = @orderId AND d.ma_ctkm = l.ma_ctkm
                GROUP BY l.ma_ctkm
            ) u ON u.ma_ctkm = ct.ma_ctkm
            SET ct.so_luot_da_dung = GREATEST(ct.so_luot_da_dung - u.n, 0)
            """, new { orderId }, tx);
        c.Execute("DELETE FROM LUOT_SU_DUNG_KHUYEN_MAI WHERE ma_don_hang = @orderId", new { orderId }, tx);
    }


    // Dòng yêu cầu đặt đơn đọc từ MOBILE_ORDER_REQUEST bằng Dapper.
    sealed class OrderRequestRow
    {
        public string Hash { get; set; } = "";
        public int Id { get; set; }
    }

    // Đổi một dòng truy vấn thành ShopProduct (áp % giảm giá theo sản phẩm nếu có).
    static ShopProduct ToProduct(IDictionary<string, object?> r, decimal salePercent = 0m)
    {
        decimal? origMin = ND(r, "gia_min"), origMax = ND(r, "gia_max");
        decimal? min = origMin is decimal m1 ? CatalogCache.SalePrice(m1, salePercent) : null;
        decimal? max = origMax is decimal m2 ? CatalogCache.SalePrice(m2, salePercent) : null;
        return new(I(r, "ma_san_pham"), S(r, "ten_san_pham"), S(r, "ten_loai"), S(r, "don_vi_tinh"), NS(r, "mo_ta"), NS(r, "hinh_anh"),
            min, max, I(r, "ton"), origMin, origMax, salePercent);
    }

    // Kiểm tra giá trị CSDL là null.
    static bool IsNull(object? v) => v is null or DBNull;
    // Đọc cột dạng số nguyên.
    static int I(IDictionary<string, object?> r, string k) => Convert.ToInt32(r[k], CultureInfo.InvariantCulture);
    // Đọc cột dạng số nguyên, cho phép null.
    static int? NI(IDictionary<string, object?> r, string k) => IsNull(r[k]) ? null : Convert.ToInt32(r[k], CultureInfo.InvariantCulture);
    // Đọc cột dạng tiền, null thì trả 0.
    static decimal D(IDictionary<string, object?> r, string k) => IsNull(r[k]) ? 0 : Convert.ToDecimal(r[k], CultureInfo.InvariantCulture);
    // Đọc cột dạng tiền, cho phép null.
    static decimal? ND(IDictionary<string, object?> r, string k) => IsNull(r[k]) ? null : Convert.ToDecimal(r[k], CultureInfo.InvariantCulture);
    // Đọc cột dạng chuỗi, null thì trả chuỗi rỗng.
    static string S(IDictionary<string, object?> r, string k) => IsNull(r[k]) ? "" : Convert.ToString(r[k], CultureInfo.InvariantCulture)!;
    // Đọc cột dạng chuỗi, cho phép null.
    static string? NS(IDictionary<string, object?> r, string k) => IsNull(r[k]) ? null : Convert.ToString(r[k], CultureInfo.InvariantCulture);
    // Đọc cột dạng ngày giờ.
    static DateTime T(IDictionary<string, object?> r, string k) => Convert.ToDateTime(r[k], CultureInfo.InvariantCulture);
}

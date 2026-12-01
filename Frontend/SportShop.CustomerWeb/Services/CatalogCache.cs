using System.Globalization;
using Dapper;
using MySqlConnector;
using SportShop.CustomerWeb.Models;

namespace SportShop.CustomerWeb.Services;

// Biến thể trong bộ nhớ đệm catalog.
public record CatalogVariant(int Id, string? Size, string? Color, decimal Price, int Stock, bool Visible, string? Image);

// Sản phẩm trong bộ nhớ đệm catalog.
public record CatalogProduct(int Id, int CategoryId, string Name, string Category, string Unit, string? Description, List<CatalogVariant> Variants);

// Khuyến mãi theo sản phẩm đang hoạt động (KM_THEO_SP + CTKM) trong bộ nhớ đệm catalog.
public record CatalogProductPromo(int ProductId, int CtkmId, string CampaignName, decimal Percent, DateTime Start, DateTime End);

// Toàn bộ danh mục, sản phẩm và khuyến mãi theo sản phẩm trong bộ nhớ đệm.
public record CatalogSnapshot(List<(int Id, string Name)> Categories, List<CatalogProduct> Products, List<CatalogProductPromo>? ProductPromos = null)
{
    // Lấy chương trình giảm giá theo sản phẩm đang hiệu lực có phần trăm giảm cao nhất tại thời điểm at.
    public CatalogProductPromo? ActivePromo(int productId, DateTime? at = null)
    {
        if (ProductPromos == null || ProductPromos.Count == 0) return null;
        var now = at ?? DateTime.Now;
        return ProductPromos
            .Where(x => x.ProductId == productId && x.Start <= now && x.End >= now)
            .OrderByDescending(x => x.Percent)
            .ThenBy(x => x.CtkmId)
            .FirstOrDefault();
    }
}

// Bộ nhớ đệm danh mục (singleton, dùng chung web khách và API): giữ LOAI_SP, SAN_PHAM, BIEN_THE_SP, KM_THEO_SP 10 phút; đặt, hủy đơn gọi Clear(); Web Admin ghi file StampFile sau khi lưu để nạp lại ngay.
public class CatalogCache(IConfiguration config, IWebHostEnvironment? env = null)
{
    // Tên file dấu trong thư mục Uploads; trang quản trị ghi lại file này (ShopCommands.TouchCatalogStamp) mỗi khi dữ liệu thay đổi.
    public const string StampFile = ".catalog-stamp";

    // Tính giá sau khi áp dụng phần trăm giảm của KM_THEO_SP (làm tròn đồng).
    public static decimal SalePrice(decimal originalPrice, decimal percent) =>
        percent > 0 ? Math.Max(0m, originalPrice - Math.Round(originalPrice * percent / 100m, 0, MidpointRounding.AwayFromZero)) : originalPrice;

    static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);
    readonly string _cs = config.GetConnectionString("Default") ?? "";
    readonly string? _stampPath = env == null ? null : Path.Combine(Path.GetFullPath(Path.Combine(env.ContentRootPath, config["Paths:Uploads"] ?? "../Uploads")), StampFile);
    readonly object _lock = new();
    CatalogSnapshot? _snapshot;
    long _loadedAt;
    DateTime _loadedStamp;

    // Trả bản danh mục trong bộ nhớ; nạp lại qua Load() khi quá 10 phút hoặc khi trang quản trị vừa ghi lại file dấu (chỉ đọc giờ sửa file, không truy vấn MySQL).
    public CatalogSnapshot Get()
    {
        lock (_lock)
        {
            var stamp = _stampPath == null ? default : File.GetLastWriteTimeUtc(_stampPath);
            if (_snapshot == null || stamp != _loadedStamp || Environment.TickCount64 - _loadedAt >= (long)MaxAge.TotalMilliseconds)
            {
                _snapshot = Load();
                _loadedAt = Environment.TickCount64;
                _loadedStamp = stamp;
            }
            return _snapshot;
        }
    }

    // Xóa bản đã nạp để lần sau nạp lại. Gọi từ ShopStore khi đặt / hủy đơn.
    public void Clear()
    {
        lock (_lock) _snapshot = null;
    }

    // Nạp danh mục, biến thể và sản phẩm từ MySQL. Gọi từ Get().
    CatalogSnapshot Load()
    {
        using var c = new MySqlConnection(_cs);
        var categories = c.Query("SELECT ma_loai, ten_loai FROM LOAI_SP WHERE ten_loai <> @archived ORDER BY ma_loai", new { archived = Catalog.ArchivedCategory })
            .Cast<IDictionary<string, object?>>().Select(r => (Id: I(r, "ma_loai"), Name: S(r, "ten_loai"))).ToList();
        var variants = c.Query("SELECT ma_bien_the, ma_san_pham, kich_co, mau_sac, gia_ban, so_luong_ton, trang_thai, hinh_anh FROM BIEN_THE_SP ORDER BY ma_bien_the")
            .Cast<IDictionary<string, object?>>()
            .ToLookup(r => I(r, "ma_san_pham"), r => new CatalogVariant(I(r, "ma_bien_the"), NS(r, "kich_co"), NS(r, "mau_sac"), D(r, "gia_ban"), I(r, "so_luong_ton"), S(r, "trang_thai") == "hien", NS(r, "hinh_anh")));
        var products = c.Query("""
            SELECT sp.ma_san_pham, sp.ma_loai, sp.ten_san_pham, l.ten_loai, sp.don_vi_tinh, sp.mo_ta
            FROM SAN_PHAM sp JOIN LOAI_SP l ON l.ma_loai = sp.ma_loai
            WHERE sp.trang_thai = 'hien' ORDER BY sp.ma_san_pham
            """).Cast<IDictionary<string, object?>>()
            .Select(r => new CatalogProduct(I(r, "ma_san_pham"), I(r, "ma_loai"), S(r, "ten_san_pham"), S(r, "ten_loai"), S(r, "don_vi_tinh"), NS(r, "mo_ta"), variants[I(r, "ma_san_pham")].ToList())).ToList();
        var productPromos = c.Query("""
            SELECT k.ma_san_pham, k.ma_ctkm, ct.ten_ctkm, k.phan_tram_giam, ct.ngay_bat_dau, ct.ngay_ket_thuc
            FROM KM_THEO_SP k JOIN CTKM ct ON ct.ma_ctkm = k.ma_ctkm
            WHERE ct.trang_thai = 'hoat_dong'
            ORDER BY k.phan_tram_giam DESC, k.ma_ctkm
            """).Cast<IDictionary<string, object?>>()
            .Select(r => new CatalogProductPromo(I(r, "ma_san_pham"), I(r, "ma_ctkm"), S(r, "ten_ctkm"), D(r, "phan_tram_giam"), T(r, "ngay_bat_dau"), T(r, "ngay_ket_thuc"))).ToList();
        return new CatalogSnapshot(categories, products, productPromos);
    }

    // Kiểm tra giá trị CSDL là null.
    static bool IsNull(object? v) => v is null or DBNull;
    // Đọc cột dạng số nguyên.
    static int I(IDictionary<string, object?> r, string k) => Convert.ToInt32(r[k], CultureInfo.InvariantCulture);
    // Đọc cột dạng tiền, null thì trả 0.
    static decimal D(IDictionary<string, object?> r, string k) => IsNull(r[k]) ? 0 : Convert.ToDecimal(r[k], CultureInfo.InvariantCulture);
    // Đọc cột dạng chuỗi, null thì trả chuỗi rỗng.
    static string S(IDictionary<string, object?> r, string k) => IsNull(r[k]) ? "" : Convert.ToString(r[k], CultureInfo.InvariantCulture)!;
    // Đọc cột dạng chuỗi, cho phép null.
    static string? NS(IDictionary<string, object?> r, string k) => IsNull(r[k]) ? null : Convert.ToString(r[k], CultureInfo.InvariantCulture);
    // Đọc cột dạng ngày giờ.
    static DateTime T(IDictionary<string, object?> r, string k) => Convert.ToDateTime(r[k], CultureInfo.InvariantCulture);
}

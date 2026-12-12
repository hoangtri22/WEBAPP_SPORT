using System.Globalization;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.AspNetCore.Http;
using MySqlConnector;

namespace SportShop.Admin.Models;

// Kết quả một thao tác ghi, trả về admin.js dạng JSON.
public record Result(bool Ok, string Message);

// Người đang thao tác, lấy từ cookie đăng nhập.
public record Ctx(int EmployeeId, string Username, string Role)
{
    public bool IsManager => Role == "Quản lý";
}

// Một lựa chọn của ô select; Data chứa thông tin phụ cho admin.js.
public record Opt(string Value, string Label, string? Data = null);

// Chi tiết 3 nhóm ưu đãi của một CTKM khi mở form chỉnh sửa.
public record PromoEditData(
    List<(int ProductId, decimal Percent)> Products,
    List<(decimal Threshold, decimal Percent)> Tiers,
    List<(string Code, decimal Percent)> Vouchers)
{
    public static readonly PromoEditData Empty = new([], [], []);
}

// Lỗi nghiệp vụ, thông báo được hiện nguyên cho người dùng.
public class UserError(string message) : Exception(message);

// Đọc giá trị đã làm sạch từ form gửi lên CrudController.
public class Form(IFormCollection f)
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    // Đọc chuỗi đã cắt khoảng trắng.
    public string S(string k) => f[k].ToString().Trim();
    // Đọc file tải lên.
    public IFormFile? File(string k) => f.Files.GetFile(k);
    // Đọc chuỗi, rỗng thì trả null.
    public string? N(string k) { var v = S(k); return v.Length == 0 ? null : v; }
    // Đọc số nguyên, sai định dạng thì trả 0.
    public int I(string k) => int.TryParse(S(k), NumberStyles.Integer, Inv, out var n) ? n : 0;
    // Đọc số nguyên, sai định dạng thì trả null.
    public int? NI(string k) => int.TryParse(S(k), NumberStyles.Integer, Inv, out var n) ? n : null;
    // Đọc số thập phân, sai định dạng thì trả 0.
    public decimal D(string k) => ND(k) ?? 0;
    // Đọc số thập phân, sai định dạng thì trả null.
    public decimal? ND(string k) => decimal.TryParse(S(k).Replace(',', '.'), NumberStyles.Number, Inv, out var d) ? d : null;
    // Đọc ngày, sai định dạng thì trả null.
    public DateTime? Date(string k) => DateTime.TryParse(S(k), Inv, DateTimeStyles.None, out var d) ? d : null;
    // Đọc nhiều giá trị, bỏ giá trị rỗng.
    public string[] Many(string k) => f[k].Select(v => (v ?? "").Trim()).Where(v => v.Length > 0).ToArray();
    // Đọc nhiều giá trị, giữ cả giá trị rỗng để khớp vị trí dòng.
    public string[] All(string k) => f[k].Select(v => (v ?? "").Trim()).ToArray();
}

// Xử lý mọi thao tác ghi của Web Admin vào MySQL trong transaction qua Run().
public class ShopCommands
{
    // Số chương trình khuyến mãi tối đa được diễn ra cùng một thời điểm; trigger trg_ctkm_gioi_han_* trong migration 014 giữ cùng con số này.
    public const int MaxConcurrentPromotions = 2;

    readonly string _cs;
    readonly string _imagesDir;
    readonly string _uploadsDir;
    readonly DataCache _cache;

    // Nhận cấu hình kết nối, thư mục web và DataCache.
    public ShopCommands(IConfiguration config, IWebHostEnvironment env, DataCache cache)
    {
        _cs = config.GetConnectionString("Default") ?? "";
        _cache = cache;
        _imagesDir = Path.GetFullPath(Path.Combine(env.ContentRootPath, config["Paths:Images"] ?? "../../Backend/Images"));
        _uploadsDir = Path.GetFullPath(Path.Combine(env.ContentRootPath, config["Paths:Uploads"] ?? "../Uploads"));
    }
    // Lựa chọn cho ô select của biểu mẫu: chuỗi cố định "giá trị|nhãn;..." hoặc "lookup:..." đọc từ MySQL (vai trò, loại, sản phẩm, NCC, khách, biến thể...) hay thư mục ảnh (ImageOptions()).
    public List<Opt> Options(string? spec)
    {
        if (string.IsNullOrEmpty(spec)) return [];
        if (!spec.StartsWith("lookup:"))
            return spec.Split(';').Select(p => { var a = p.Split('|', 2); return new Opt(a[0], a.Length > 1 ? a[1] : a[0]); }).ToList();

        using var c = new MySqlConnection(_cs);
        // Chạy truy vấn và đổi kết quả thành danh sách lựa chọn.
        List<Opt> Q(string sql, string v, string l, string? d = null, bool blank = false)
        {
            var list = c.Query(sql).Cast<IDictionary<string, object?>>()
                .Select(r => new Opt(Convert.ToString(r[v])!, Convert.ToString(r[l])!, d == null ? null : Convert.ToString(r[d]))).ToList();
            if (blank) list.Insert(0, new Opt("", "(Không chọn)"));
            return list;
        }
        return spec[7..] switch
        {
            "vaitro" => Q("SELECT ma_vai_tro v, ten_vai_tro l FROM VAI_TRO ORDER BY ma_vai_tro", "v", "l"),
            "vaitro_nv" => Q("SELECT ma_vai_tro v, ten_vai_tro l FROM VAI_TRO WHERE ten_vai_tro <> 'Khách hàng' ORDER BY ma_vai_tro", "v", "l"),
            "loai" => Q($"SELECT ma_loai v, ten_loai l FROM LOAI_SP WHERE ten_loai <> '{Catalog.ArchivedCategory}' ORDER BY ten_loai", "v", "l"),
            "sanpham" => Q($"""
                SELECT sp.ma_san_pham v, sp.ten_san_pham l,
                       CAST(COALESCE((SELECT MIN(CASE WHEN b.trang_thai='hien' THEN b.gia_ban END) FROM BIEN_THE_SP b WHERE b.ma_san_pham=sp.ma_san_pham),
                                     (SELECT MIN(b.gia_ban) FROM BIEN_THE_SP b WHERE b.ma_san_pham=sp.ma_san_pham), 0) AS CHAR) d
                FROM SAN_PHAM sp JOIN LOAI_SP lo ON lo.ma_loai = sp.ma_loai
                WHERE lo.ten_loai <> '{Catalog.ArchivedCategory}' ORDER BY sp.ten_san_pham
                """, "v", "l", "d"),
            "ncc" => Q("SELECT ma_ncc v, ten_ncc l FROM NHA_CUNG_CAP WHERE trang_thai = 'hop_tac' ORDER BY ten_ncc", "v", "l"),
            "sothich" => Q("SELECT ma_so_thich v, ten_so_thich l FROM SO_THICH ORDER BY ten_so_thich", "v", "l", blank: true),
            "ctkm" => Q("SELECT ma_ctkm v, ten_ctkm l FROM CTKM ORDER BY ngay_bat_dau DESC", "v", "l", blank: true),
            "nhom" => [new Opt("", "Tất cả khách"), .. Q("SELECT ma_nhom_kh v, ten_nhom l FROM NHOM_KHACH_HANG ORDER BY ten_nhom", "v", "l")],
            "pttt" => Q("SELECT ma_phuong_thuc_thanh_toan v, ten_phuong_thuc_thanh_toan l FROM PHUONG_THUC_THANH_TOAN WHERE trang_thai = 'hoat_dong' ORDER BY 1", "v", "l"),
            "khach_cs" => Q("SELECT ma_khach_hang v, CONCAT(ho_lot, ' ', ten, ' - ', IFNULL(so_dien_thoai, '')) l FROM KHACH_HANG WHERE da_xoa = 0 ORDER BY ten, ho_lot", "v", "l", blank: true),
            "khach" => [new Opt(WalkInCode, "Khách mua trực tiếp (chưa có tài khoản)", "||Mua tại cửa hàng"), .. Q("""
                SELECT kh.ma_khach_hang v, CONCAT(kh.ho_lot, ' ', kh.ten, ' - ', IFNULL(kh.so_dien_thoai, '')) l,
                       CONCAT(kh.ho_lot, ' ', kh.ten, '|', IFNULL(kh.so_dien_thoai, ''), '|',
                              IFNULL((SELECT d.dia_chi_chi_tiet FROM SO_DIA_CHI d WHERE d.ma_khach_hang = kh.ma_khach_hang
                                      ORDER BY d.la_mac_dinh DESC, d.ma_dia_chi LIMIT 1), '')) d
                FROM KHACH_HANG kh
                WHERE kh.da_xoa = 0 AND (kh.ma_tai_khoan IS NOT NULL OR EXISTS (SELECT 1 FROM DON_HANG dh WHERE dh.ma_khach_hang = kh.ma_khach_hang))
                ORDER BY kh.ten, kh.ho_lot
                """, "v", "l", "d")],
            "bienthe" => Q($"""
                SELECT bt.ma_bien_the v,
                       CONCAT('SP', LPAD(sp.ma_san_pham, 3, '0'), ' · ', sp.ten_san_pham, IF(CONCAT_WS('', bt.kich_co, bt.mau_sac) = '', '', CONCAT(' (', CONCAT_WS(' / ', bt.kich_co, bt.mau_sac), ')'))) l,
                       CONCAT(
                           GREATEST(0, bt.gia_ban - ROUND(bt.gia_ban * COALESCE((
                               SELECT MAX(k.phan_tram_giam) FROM KM_THEO_SP k JOIN CTKM ct ON ct.ma_ctkm = k.ma_ctkm
                               WHERE k.ma_san_pham = sp.ma_san_pham AND ct.trang_thai = 'hoat_dong'
                                 AND NOW() BETWEEN ct.ngay_bat_dau AND ct.ngay_ket_thuc
                           ), 0) / 100, 0)),
                           '|', bt.so_luong_ton, '|', bt.gia_von) d
                FROM BIEN_THE_SP bt JOIN SAN_PHAM sp ON sp.ma_san_pham = bt.ma_san_pham
                JOIN LOAI_SP lo ON lo.ma_loai = sp.ma_loai AND lo.ten_loai <> '{Catalog.ArchivedCategory}'
                ORDER BY sp.ten_san_pham, bt.kich_co
                """, "v", "l", "d"),
            "bienthe_nhap" => Q($"""
                SELECT CAST(bt.ma_bien_the AS CHAR) v,
                       CONCAT(sp.ten_san_pham, IF(CONCAT_WS('', bt.kich_co, bt.mau_sac) = '', '', CONCAT(' (', CONCAT_WS(' / ', bt.kich_co, bt.mau_sac), ')'))) l,
                       CONCAT(bt.gia_ban, '|', bt.so_luong_ton, '|', bt.gia_von) d
                FROM BIEN_THE_SP bt JOIN SAN_PHAM sp ON sp.ma_san_pham = bt.ma_san_pham
                JOIN LOAI_SP lo ON lo.ma_loai = sp.ma_loai AND lo.ten_loai <> '{Catalog.ArchivedCategory}'
                UNION ALL
                SELECT CONCAT('p', sp.ma_san_pham) v, CONCAT(sp.ten_san_pham, ' (chưa có biến thể)') l, '0|0|0|new' d
                FROM SAN_PHAM sp JOIN LOAI_SP lo ON lo.ma_loai = sp.ma_loai AND lo.ten_loai <> '{Catalog.ArchivedCategory}'
                WHERE NOT EXISTS (SELECT 1 FROM BIEN_THE_SP b WHERE b.ma_san_pham = sp.ma_san_pham)
                ORDER BY l
                """, "v", "l", "d"),
            "images" => ImageOptions(),
            _ => [],
        };
    }

    // Danh sách ảnh cho ô chọn: gộp thư mục Images và Uploads qua ImagesIn().
    List<Opt> ImageOptions()
    {
        var list = new List<Opt> { new("", "(Chưa có ảnh)") };
        list.AddRange(ImagesIn(_imagesDir, "/images/"));
        list.AddRange(ImagesIn(_uploadsDir, "/uploads/"));
        return list;
    }

    // Liệt kê ảnh trong thư mục dir kèm đường dẫn web.
    static IEnumerable<Opt> ImagesIn(string dir, string urlPrefix) =>
        !Directory.Exists(dir) ? [] : Directory.EnumerateFiles(dir)
            .Where(p => Regex.IsMatch(p, @"\.(jpe?g|png|webp|gif)$", RegexOptions.IgnoreCase))
            .OrderBy(p => p).Select(p => new Opt(urlPrefix + Path.GetFileName(p), Path.GetFileName(p)));

    const long MaxUploadBytes = 5 * 1024 * 1024;

    // Lưu ảnh tải lên: kiểm tra đuôi file, dung lượng tối đa 5 MB và chữ ký ảnh, ghi vào thư mục Uploads, trả về đường dẫn /uploads/...
    string SaveUploadedImage(IFormFile file)
    {
        string ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".gif")) throw new UserError("Chỉ nhận ảnh định dạng JPG, PNG, WEBP hoặc GIF.");
        if (file.Length > MaxUploadBytes) throw new UserError("Ảnh quá lớn, tối đa 5 MB.");

        byte[] head = new byte[12];
        using (var s = file.OpenReadStream()) s.ReadExactly(head, 0, (int)Math.Min(head.Length, file.Length));
        bool isImage = head is [0xFF, 0xD8, 0xFF, ..]
                    || head is [0x89, 0x50, 0x4E, 0x47, ..]
                    || head is [0x47, 0x49, 0x46, 0x38, ..]
                    || head is [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50];
        if (!isImage) throw new UserError("File tải lên không phải là ảnh hợp lệ.");

        Directory.CreateDirectory(_uploadsDir);
        string name = $"sp-{Guid.NewGuid():N}{ext}";
        using (var fs = File.Create(Path.Combine(_uploadsDir, name))) file.CopyTo(fs);
        return "/uploads/" + name;
    }

    // Đọc một bản ghi theo entity để điền sẵn biểu mẫu sửa / xem (gọi từ CrudController.Form).
    public Dictionary<string, string> Load(string entity, int id)
    {
        using var c = new MySqlConnection(_cs);
        IDictionary<string, object?>? row = entity switch
        {
            "account" => One(c, "SELECT ten_dang_nhap, email, so_dien_thoai, ma_vai_tro, trang_thai FROM TAI_KHOAN WHERE ma_tai_khoan=@id", new { id }),
            "customer" => One(c, """
                SELECT kh.ho_lot, kh.ten, kh.gioi_tinh, kh.ngay_sinh, kh.so_dien_thoai, tk.email,
                       (SELECT d.dia_chi_chi_tiet FROM SO_DIA_CHI d WHERE d.ma_khach_hang = kh.ma_khach_hang ORDER BY d.la_mac_dinh DESC, d.ma_dia_chi LIMIT 1) AS dia_chi
                FROM KHACH_HANG kh LEFT JOIN TAI_KHOAN tk ON tk.ma_tai_khoan = kh.ma_tai_khoan WHERE kh.ma_khach_hang=@id
                """, new { id }),
            "group" => One(c, "SELECT ten_nhom, mo_ta, loai_tieu_chi, gia_tri_tu, gia_tri_den, gioi_tinh, ma_so_thich FROM NHOM_KHACH_HANG WHERE ma_nhom_kh=@id", new { id }),
            "employee" => One(c, "SELECT ho_lot, ten, gioi_tinh, ngay_sinh, chuc_vu, luong_co_ban, trang_thai FROM NHAN_VIEN WHERE ma_nhan_vien=@id", new { id }),
            "category" => One(c, "SELECT ten_loai FROM LOAI_SP WHERE ma_loai=@id", new { id }),
            "product" => One(c, "SELECT ma_loai, ten_san_pham, don_vi_tinh, trang_thai, mo_ta FROM SAN_PHAM WHERE ma_san_pham=@id", new { id }),
            "variant" => One(c, "SELECT ma_san_pham, kich_co, mau_sac, gia_ban, gia_von, so_luong_ton, trang_thai, hinh_anh FROM BIEN_THE_SP WHERE ma_bien_the=@id", new { id }),
            "supplier" => One(c, "SELECT ten_ncc, so_dien_thoai, email, dia_chi, trang_thai FROM NHA_CUNG_CAP WHERE ma_ncc=@id", new { id }),
            "import" => One(c, "SELECT ma_ncc, ngay_nhap FROM PHIEU_NHAP_HANG WHERE ma_phieu_nhap=@id", new { id }),
            "order" => One(c, """
                SELECT dh.trang_thai_don_hang, dh.ly_do_huy, dh.trang_thai_thanh_toan, vc.ten_don_vi_van_chuyen, vc.ma_van_don
                FROM DON_HANG dh LEFT JOIN VAN_CHUYEN vc ON vc.ma_don_hang = dh.ma_don_hang WHERE dh.ma_don_hang=@id
                """, new { id }),
            "promotion" => One(c, """
                SELECT ten_ctkm, trang_thai, ngay_bat_dau, ngay_ket_thuc, gia_tri_giam_toi_da, hang_ap_dung,
                       so_luong_gioi_han, gioi_han_khach_hang FROM CTKM WHERE ma_ctkm=@id
                """, new { id }),
            "campaign" => One(c, "SELECT tieu_de, noi_dung, kenh_gui, ma_ctkm, ma_nhom_kh, trang_thai FROM CHIEN_DICH_THONG_BAO WHERE ma_chien_dich=@id", new { id }),
            "survey" => One(c, "SELECT tieu_de, mo_ta, ngay_bat_dau, ngay_ket_thuc, trang_thai FROM KHAO_SAT WHERE ma_khao_sat=@id", new { id }),
            _ => null,
        };
        var values = new Dictionary<string, string>();
        if (row != null)
            foreach (var (k, v) in row)
                values[k] = v is null or DBNull ? "" : v is DateTime d ? (d.TimeOfDay == TimeSpan.Zero && k != "ngay_bat_dau" && k != "ngay_ket_thuc" && k != "ngay_nhap"
                    ? d.ToString("yyyy-MM-dd") : d.ToString("yyyy-MM-ddTHH:mm"))
                    : v is decimal m ? m.ToString("0.##", CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture)!;
        return values;
    }

    // Chi tiết 3 nhóm ưu đãi (SP, mức đơn, voucher) của một CTKM để điền sẵn biểu mẫu sửa khuyến mãi (_Form.cshtml).
    public PromoEditData PromoDetails(int id)
    {
        using var c = new MySqlConnection(_cs);
        var sp = c.Query("SELECT ma_san_pham, phan_tram_giam FROM KM_THEO_SP WHERE ma_ctkm=@id ORDER BY ma_san_pham", new { id })
            .Cast<IDictionary<string, object?>>()
            .Select(r => (int.Parse(S(r, "ma_san_pham")), decimal.Parse(Dec(r, "phan_tram_giam"), CultureInfo.InvariantCulture))).ToList();
        var dh = c.Query("SELECT muc_tien_don_hang, phan_tram_giam FROM KM_THEO_DH WHERE ma_ctkm=@id ORDER BY muc_tien_don_hang", new { id })
            .Cast<IDictionary<string, object?>>()
            .Select(r => (decimal.Parse(Dec(r, "muc_tien_don_hang"), CultureInfo.InvariantCulture), decimal.Parse(Dec(r, "phan_tram_giam"), CultureInfo.InvariantCulture))).ToList();
        var vc = c.Query("SELECT ma_voucher, phan_tram_giam FROM KM_THEO_VOUCHER WHERE ma_ctkm=@id ORDER BY ma_voucher", new { id })
            .Cast<IDictionary<string, object?>>()
            .Select(r => (S(r, "ma_voucher"), decimal.Parse(Dec(r, "phan_tram_giam"), CultureInfo.InvariantCulture))).ToList();
        return new PromoEditData(sp, dh, vc);
    }

    // Sở thích đã chọn của khách từ KHACH_HANG_SO_THICH, điền sẵn biểu mẫu sửa khách.
    public HashSet<string> CustomerInterests(int customerId)
    {
        using var c = new MySqlConnection(_cs);
        return c.Query<int>("SELECT ma_so_thich FROM KHACH_HANG_SO_THICH WHERE ma_khach_hang=@customerId", new { customerId }).Select(i => i.ToString()).ToHashSet();
    }

    // Dòng hàng của một phiếu nhập (CHI_TIET_PHIEU_NHAP_HANG + BIEN_THE_SP + SAN_PHAM) cho trang Views/Imports/Detail.cshtml và biểu mẫu xem phiếu nhập (_Form.cshtml).
    public List<(string Name, int Qty, decimal Price, decimal Amount)> ImportLines(int id)
    {
        using var c = new MySqlConnection(_cs);
        return c.Query("""
            SELECT CONCAT(sp.ten_san_pham, IF(CONCAT_WS('', bt.kich_co, bt.mau_sac) = '', '', CONCAT(' (', CONCAT_WS(' / ', bt.kich_co, bt.mau_sac), ')'))) AS ten,
                   ct.so_luong, ct.don_gia, ct.thanh_tien
            FROM CHI_TIET_PHIEU_NHAP_HANG ct JOIN BIEN_THE_SP bt ON bt.ma_bien_the = ct.ma_bien_the
            JOIN SAN_PHAM sp ON sp.ma_san_pham = bt.ma_san_pham WHERE ct.ma_phieu_nhap = @id
            """, new { id }).Cast<IDictionary<string, object?>>()
            .Select(r => (S(r, "ten"), int.Parse(S(r, "so_luong")), decimal.Parse(Dec(r, "don_gia"), CultureInfo.InvariantCulture), decimal.Parse(Dec(r, "thanh_tien"), CultureInfo.InvariantCulture))).ToList();
    }

    // Câu hỏi (CAU_HOI_KHAO_SAT) và lựa chọn (LUA_CHON_CAU_HOI) của một khảo sát để điền sẵn biểu mẫu sửa khảo sát (_Form.cshtml).
    public List<(string Text, string Type, bool Required, string Options)> SurveyQuestions(int id)
    {
        using var c = new MySqlConnection(_cs);
        var opts = c.Query("""
            SELECT lc.ma_cau_hoi, lc.noi_dung FROM LUA_CHON_CAU_HOI lc JOIN CAU_HOI_KHAO_SAT q ON q.ma_cau_hoi = lc.ma_cau_hoi
            WHERE q.ma_khao_sat = @id ORDER BY lc.ma_lua_chon
            """, new { id }).Cast<IDictionary<string, object?>>().ToLookup(r => S(r, "ma_cau_hoi"), r => S(r, "noi_dung"));
        return c.Query("SELECT ma_cau_hoi, noi_dung, loai_cau_hoi, bat_buoc FROM CAU_HOI_KHAO_SAT WHERE ma_khao_sat=@id ORDER BY thu_tu, ma_cau_hoi", new { id })
            .Cast<IDictionary<string, object?>>()
            .Select(r => (S(r, "noi_dung"), S(r, "loai_cau_hoi"), S(r, "bat_buoc") is "1" or "True", string.Join("\n", opts[S(r, "ma_cau_hoi")]))).ToList();
    }

    // Khảo sát đã có khách làm chưa (KHAO_SAT_KHACH_HANG), dùng để khóa sửa câu hỏi.
    public bool SurveyHasAnswers(int id)
    {
        using var c = new MySqlConnection(_cs);
        return c.ExecuteScalar<int>("SELECT COUNT(*) FROM KHAO_SAT_KHACH_HANG WHERE ma_khao_sat=@id AND trang_thai <> 'chua_lam'", new { id }) > 0;
    }


    // Thêm/sửa theo entity: gọi hàm Save...() tương ứng trong một transaction qua Run(). Gọi từ CrudController.Save.
    public Result Save(string entity, int id, Form f, Ctx me) => Run((c, tx) => entity switch
    {
        "account" => SaveAccount(c, tx, id, f, me),
        "customer" => SaveCustomer(c, tx, id, f),
        "group" => SaveGroup(c, tx, id, f),
        "care" => SaveCare(c, tx, f, me),
        "employee" => SaveEmployee(c, tx, id, f, me),
        "category" => SaveCategory(c, tx, id, f),
        "product" => SaveProduct(c, tx, id, f),
        "variant" => SaveVariant(c, tx, id, f),
        "supplier" => SaveSupplier(c, tx, id, f),
        "import" => SaveImport(c, tx, id, f, me),
        "order" => id == 0 ? CreateOrder(c, tx, f, me) : UpdateOrder(c, tx, id, f),
        "promotion" => SavePromotion(c, tx, id, f),
        "campaign" => SaveCampaign(c, tx, id, f, me),
        "survey" => SaveSurvey(c, tx, id, f, me),
        "survey_send" => SendSurvey(c, tx, id, f),
        _ => throw new UserError("Không hỗ trợ thao tác này."),
    });

    // Thêm/sửa tài khoản trong TAI_KHOAN (kiểm tra tên đăng nhập, email, SĐT, mật khẩu; không cho khóa tài khoản đang đăng nhập); thêm mới tạo kèm hồ sơ NHAN_VIEN hoặc KHACH_HANG để tài khoản đăng nhập được ngay.
    string SaveAccount(MySqlConnection c, MySqlTransaction tx, int id, Form f, Ctx me)
    {
        string email = f.S("email"), phone = f.S("so_dien_thoai"), pw = f.S("mat_khau");
        int role = f.I("ma_vai_tro");
        CheckEmail(email); CheckPhone(phone, false);
        if (role == 0) throw new UserError("Vui lòng chọn vai trò.");
        if (id == 0)
        {
            string u = f.S("ten_dang_nhap");
            if (!Regex.IsMatch(u, @"^[A-Za-z0-9._-]{3,50}$")) throw new UserError("Tên đăng nhập gồm 3–50 ký tự chữ, số, dấu chấm, gạch ngang hoặc gạch dưới (không dấu, không khoảng trắng).");
            if (pw.Length < 6) throw new UserError("Mật khẩu cần có ít nhất 6 ký tự.");
            string roleName = c.ExecuteScalar<string>("SELECT ten_vai_tro FROM VAI_TRO WHERE ma_vai_tro=@role", new { role }, tx) ?? throw new UserError("Vai trò không hợp lệ.");
            bool customer = roleName == "Khách hàng";
            if (customer) CheckCustomerPhoneFree(c, tx, phone, 0);
            CheckAccountEmailFree(c, tx, email, 0);
            int acc = c.ExecuteScalar<int>("INSERT INTO TAI_KHOAN (ten_dang_nhap, email, so_dien_thoai, mat_khau, ma_vai_tro, trang_thai) VALUES (@u, @email, @phone, @pw, @role, 'hoat_dong'); SELECT LAST_INSERT_ID();",
                new { u, email, phone = phone.NullIfEmpty(), pw = SportShop.CustomerWeb.Services.PasswordStorage.Hash(pw), role }, tx);
            string name = u.Length > 30 ? u[..30] : u;
            if (customer)
                c.Execute("INSERT INTO KHACH_HANG (ma_tai_khoan, ho_lot, ten, so_dien_thoai) VALUES (@acc, '', @name, @phone)", new { acc, name, phone = phone.NullIfEmpty() }, tx);
            else
                c.Execute("INSERT INTO NHAN_VIEN (ma_tai_khoan, ho_lot, ten, luong_co_ban, trang_thai) VALUES (@acc, '', @name, 0, 'dang_lam')", new { acc, name }, tx);
            return $"Đã thêm tài khoản {u} kèm hồ sơ {(customer ? "khách hàng" : "nhân viên")}; hãy cập nhật họ tên ở trang {(customer ? "Quản lý khách hàng" : "Quản lý nhân viên")}.";
        }
        string status = f.S("trang_thai");
        if (status is not ("hoat_dong" or "bi_khoa" or "da_xoa")) status = "hoat_dong";
        var username = c.ExecuteScalar<string>("SELECT ten_dang_nhap FROM TAI_KHOAN WHERE ma_tai_khoan=@id", new { id }, tx) ?? throw new UserError("Không tìm thấy tài khoản.");
        if (username == me.Username && status != "hoat_dong") throw new UserError("Không thể khóa hoặc xóa tài khoản đang đăng nhập.");
        // Tài khoản khách hàng chỉ giữ vai trò Khách hàng; tài khoản nhân viên / quản lý không chuyển sang Khách hàng.
        bool wasCustomer = c.ExecuteScalar<string>("SELECT vt.ten_vai_tro FROM TAI_KHOAN tk JOIN VAI_TRO vt ON vt.ma_vai_tro = tk.ma_vai_tro WHERE tk.ma_tai_khoan=@id", new { id }, tx) == "Khách hàng";
        bool toCustomer = c.ExecuteScalar<string>("SELECT ten_vai_tro FROM VAI_TRO WHERE ma_vai_tro=@role", new { role }, tx) == "Khách hàng";
        if (wasCustomer != toCustomer) throw new UserError(wasCustomer ? "Tài khoản khách hàng không chuyển được sang vai trò nhân viên hoặc quản lý." : "Tài khoản nhân viên hoặc quản lý chỉ chuyển giữa Nhân viên và Quản lý.");
        if (pw.Length > 0 && pw.Length < 6) throw new UserError("Mật khẩu mới cần có ít nhất 6 ký tự.");
        CheckAccountEmailFree(c, tx, email, id);
        c.Execute("UPDATE TAI_KHOAN SET email=@email, so_dien_thoai=@phone, ma_vai_tro=@role, trang_thai=@status WHERE ma_tai_khoan=@id",
            new { email, phone = phone.NullIfEmpty(), role, status, id }, tx);
        if (pw.Length >= 6) c.Execute("UPDATE TAI_KHOAN SET mat_khau=@pw WHERE ma_tai_khoan=@id", new { pw = SportShop.CustomerWeb.Services.PasswordStorage.Hash(pw), id }, tx);
        return "Đã cập nhật tài khoản " + username + ".";
    }

    // Thêm/sửa KHACH_HANG và KHACH_HANG_SO_THICH: thêm mới phải tạo kèm TAI_KHOAN (khách chưa có tài khoản chỉ tạo cùng đơn qua FindOrCreateWalkIn()); sửa email, địa chỉ qua UpdateCustomerAccountAndAddress().
    string SaveCustomer(MySqlConnection c, MySqlTransaction tx, int id, Form f)
    {
        string last = f.S("ho_lot"), first = f.S("ten"), phone = f.S("so_dien_thoai");
        string? gender = f.N("gioi_tinh"); var birth = f.Date("ngay_sinh");
        if (last.Length == 0 || first.Length == 0) throw new UserError("Vui lòng nhập họ lót và tên.");
        CheckPhone(phone, false);
        CheckBirth(birth);
        CheckCustomerPhoneFree(c, tx, phone, id);

        if (id == 0)
        {
            int? accountId = null;
            string u = f.S("ten_dang_nhap");
            if (u.Length == 0) throw new UserError("Khách chưa có tài khoản phải có đơn hàng: hãy tạo đơn ở trang Đơn hàng và chọn \"Khách mua trực tiếp\", hoặc nhập tên đăng nhập để tạo tài khoản.");
            string email = f.S("email"), pw = f.S("mat_khau");
            if (!Regex.IsMatch(u, @"^[A-Za-z0-9._-]{3,50}$")) throw new UserError("Tên đăng nhập gồm 3–50 ký tự chữ, số, dấu chấm, gạch ngang hoặc gạch dưới.");
            CheckEmail(email);
            if (pw.Length < 6) throw new UserError("Mật khẩu cần có ít nhất 6 ký tự.");
            CheckAccountEmailFree(c, tx, email, 0);
            accountId = c.ExecuteScalar<int>("""
                INSERT INTO TAI_KHOAN (ten_dang_nhap, email, so_dien_thoai, mat_khau, ma_vai_tro, trang_thai)
                VALUES (@u, @email, @phone, @pw, (SELECT ma_vai_tro FROM VAI_TRO WHERE ten_vai_tro = 'Khách hàng'), 'hoat_dong');
                SELECT LAST_INSERT_ID();
                """, new { u, email, phone = phone.NullIfEmpty(), pw = SportShop.CustomerWeb.Services.PasswordStorage.Hash(pw) }, tx);
            id = c.ExecuteScalar<int>("""
                INSERT INTO KHACH_HANG (ma_tai_khoan, ho_lot, ten, gioi_tinh, ngay_sinh, so_dien_thoai)
                VALUES (@accountId, @last, @first, @gender, @birth, @phone);
                SELECT LAST_INSERT_ID();
                """, new { accountId, last, first, gender, birth, phone = phone.NullIfEmpty() }, tx);
        }
        else
        {
            if (c.Execute("UPDATE KHACH_HANG SET ho_lot=@last, ten=@first, gioi_tinh=@gender, ngay_sinh=@birth, so_dien_thoai=@phone WHERE ma_khach_hang=@id",
                    new { last, first, gender, birth, phone = phone.NullIfEmpty(), id }, tx) == 0
                && c.ExecuteScalar<int>("SELECT COUNT(*) FROM KHACH_HANG WHERE ma_khach_hang=@id", new { id }, tx) == 0)
                throw new UserError("Không tìm thấy khách hàng.");
            UpdateCustomerAccountAndAddress(c, tx, id, f, last, first, phone);
        }

        c.Execute("DELETE FROM KHACH_HANG_SO_THICH WHERE ma_khach_hang=@id", new { id }, tx);
        foreach (var s in f.Many("so_thich").Select(v => int.TryParse(v, out var n) ? n : 0).Where(n => n > 0).Distinct())
            c.Execute("INSERT INTO KHACH_HANG_SO_THICH (ma_khach_hang, ma_so_thich) VALUES (@id, @s)", new { id, s }, tx);
        return $"Đã lưu khách hàng {last} {first}.";
    }

    // Chặn SĐT mới đã thuộc khách khác còn hoạt động (KHACH_HANG.da_xoa = 0) để tránh hai hồ sơ trùng SĐT làm lệch tra cứu đơn và gộp đơn khi đăng ký; giữ nguyên SĐT cũ thì bỏ qua.
    static void CheckCustomerPhoneFree(MySqlConnection c, MySqlTransaction tx, string phone, int id)
    {
        if (phone.Length == 0) return;
        if (id > 0 && c.ExecuteScalar<string>("SELECT so_dien_thoai FROM KHACH_HANG WHERE ma_khach_hang=@id", new { id }, tx) == phone) return;
        var other = c.QueryFirstOrDefault<string>("SELECT CONCAT(ho_lot, ' ', ten) FROM KHACH_HANG WHERE so_dien_thoai=@phone AND da_xoa=0 AND ma_khach_hang<>@id LIMIT 1", new { phone, id }, tx);
        if (other != null) throw new UserError($"Số điện thoại {phone} đã thuộc khách hàng {other.Trim()}.");
    }

    // Chặn ngày sinh ở tương lai hoặc trước năm 1900.
    static void CheckBirth(DateTime? birth)
    {
        if (birth > DateTime.Today || birth < new DateTime(1900, 1, 1)) throw new UserError("Ngày sinh không hợp lệ (từ năm 1900 đến hôm nay).");
    }

    // Báo đúng trường email bị trùng trước khi thêm hoặc sửa tài khoản.
    static void CheckAccountEmailFree(MySqlConnection c, MySqlTransaction tx, string email, int accountId)
    {
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM TAI_KHOAN WHERE email=@email AND ma_tai_khoan<>@accountId", new { email, accountId }, tx) > 0)
            throw new UserError("Email đã được tài khoản khác sử dụng.");
    }

    // Cập nhật email, SĐT trong TAI_KHOAN (kiểm tra trùng email) và địa chỉ mặc định trong SO_DIA_CHI. Gọi từ SaveCustomer().
    void UpdateCustomerAccountAndAddress(MySqlConnection c, MySqlTransaction tx, int id, Form f, string last, string first, string phone)
    {
        int? accountId = c.ExecuteScalar<int?>("SELECT ma_tai_khoan FROM KHACH_HANG WHERE ma_khach_hang=@id", new { id }, tx);
        string email = f.S("email");
        if (accountId != null)
        {
            if (email.Length == 0) throw new UserError("Vui lòng nhập email của khách.");
            CheckEmail(email);
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM TAI_KHOAN WHERE email=@email AND ma_tai_khoan<>@accountId", new { email, accountId }, tx) > 0)
                throw new UserError("Email đã được tài khoản khác sử dụng.");
            c.Execute("UPDATE TAI_KHOAN SET email=@email, so_dien_thoai=@phone WHERE ma_tai_khoan=@accountId", new { email, phone = phone.NullIfEmpty(), accountId }, tx);
        }

        string address = f.S("dia_chi");
        if (address.Length == 0) return;
        if (address.Length > 255) throw new UserError("Địa chỉ tối đa 255 ký tự.");
        int? addressId = c.ExecuteScalar<int?>("SELECT ma_dia_chi FROM SO_DIA_CHI WHERE ma_khach_hang=@id ORDER BY la_mac_dinh DESC, ma_dia_chi LIMIT 1", new { id }, tx);
        if (addressId != null)
            c.Execute("UPDATE SO_DIA_CHI SET dia_chi_chi_tiet=@address WHERE ma_dia_chi=@addressId", new { address, addressId }, tx);
        else
        {
            if (phone.Length == 0) throw new UserError("Cần có số điện thoại của khách để lưu địa chỉ giao hàng.");
            c.Execute("INSERT INTO SO_DIA_CHI (ma_khach_hang, ten_nguoi_nhan, sdt_nguoi_nhan, dia_chi_chi_tiet, la_mac_dinh) VALUES (@id, @name, @phone, @address, 1)",
                new { id, name = $"{last} {first}".Trim(), phone, address }, tx);
        }
    }

    // Thêm/sửa nhóm khách (NHOM_KHACH_HANG) theo tiêu chí tuổi / chi tiêu / giới tính / sở thích, rồi tính lại thành viên nhóm trong KHACH_HANG_NHOM_KH.
    string SaveGroup(MySqlConnection c, MySqlTransaction tx, int id, Form f)
    {
        string name = f.S("ten_nhom"), criterion = f.S("loai_tieu_chi");
        if (name.Length == 0) throw new UserError("Vui lòng nhập tên nhóm.");
        decimal? from = null, to = null; string? gender = null; int? interest = null;
        switch (criterion)
        {
            case "tuoi" or "chi_tieu":
                from = f.ND("gia_tri_tu"); to = f.ND("gia_tri_den");
                if (from == null && to == null) throw new UserError("Vui lòng nhập ít nhất một giá trị Từ hoặc Đến.");
                if (from != null && to != null && from > to) throw new UserError("Giá trị \"Từ\" không được lớn hơn \"Đến\".");
                break;
            case "gioi_tinh":
                gender = f.N("gioi_tinh") ?? throw new UserError("Vui lòng chọn giới tính."); break;
            case "so_thich":
                interest = f.NI("ma_so_thich") ?? throw new UserError("Vui lòng chọn sở thích."); break;
            default: throw new UserError("Vui lòng chọn tiêu chí phân nhóm.");
        }
        var p = new { name, desc = f.N("mo_ta"), criterion, from, to, gender, interest, id };
        if (id == 0)
            id = c.ExecuteScalar<int>("""
                INSERT INTO NHOM_KHACH_HANG (ten_nhom, mo_ta, loai_tieu_chi, gia_tri_tu, gia_tri_den, gioi_tinh, ma_so_thich)
                VALUES (@name, @desc, @criterion, @from, @to, @gender, @interest); SELECT LAST_INSERT_ID();
                """, p, tx);
        else
            c.Execute("""
                UPDATE NHOM_KHACH_HANG SET ten_nhom=@name, mo_ta=@desc, loai_tieu_chi=@criterion, gia_tri_tu=@from, gia_tri_den=@to,
                       gioi_tinh=@gender, ma_so_thich=@interest WHERE ma_nhom_kh=@id
                """, p, tx);

        int n = RefreshGroup(c, tx, id);
        return $"Đã lưu nhóm \"{name}\" ({n} khách thuộc nhóm).";
    }

    // Tính lại thành viên một nhóm trong KHACH_HANG_NHOM_KH theo tiêu chí hiện tại (GroupMatch), vì giới tính, tuổi, sở thích, chi tiêu của khách đổi sau lần lưu nhóm; trả số khách thuộc nhóm.
    static int RefreshGroup(MySqlConnection c, MySqlTransaction tx, int id)
    {
        c.Execute("DELETE FROM KHACH_HANG_NHOM_KH WHERE ma_nhom_kh=@id", new { id }, tx);
        return c.Execute($"""
            INSERT INTO KHACH_HANG_NHOM_KH (ma_khach_hang, ma_nhom_kh)
            SELECT kh.ma_khach_hang, n.ma_nhom_kh FROM NHOM_KHACH_HANG n JOIN KHACH_HANG kh ON kh.da_xoa = 0
            WHERE n.ma_nhom_kh = @id AND {GroupMatch}
            """, new { id }, tx);
    }

    // Điều kiện SQL khách kh thuộc nhóm n theo tiêu chí tuổi / chi tiêu / giới tính / sở thích; web khách dùng bản giống hệt trong CustomerStore.SyncSurveys().
    const string GroupMatch = """
        ((n.loai_tieu_chi = 'tuoi' AND kh.ngay_sinh IS NOT NULL AND TIMESTAMPDIFF(YEAR, kh.ngay_sinh, CURDATE()) BETWEEN IFNULL(n.gia_tri_tu, 0) AND IFNULL(n.gia_tri_den, 200))
         OR (n.loai_tieu_chi = 'chi_tieu' AND kh.tong_chi_tieu BETWEEN IFNULL(n.gia_tri_tu, 0) AND IFNULL(n.gia_tri_den, 999999999999))
         OR (n.loai_tieu_chi = 'gioi_tinh' AND kh.gioi_tinh = n.gioi_tinh)
         OR (n.loai_tieu_chi = 'so_thich' AND EXISTS (SELECT 1 FROM KHACH_HANG_SO_THICH s WHERE s.ma_khach_hang = kh.ma_khach_hang AND s.ma_so_thich = n.ma_so_thich)))
        """;

    // Thêm ghi chú chăm sóc vào LICH_SU_CHAM_SOC (nhân viên đang đăng nhập, ngày hẹn liên hệ lại); khách lấy từ parent (trang chi tiết khách) hoặc ô ma_khach_hang (trang Chăm sóc khách hàng).
    string SaveCare(MySqlConnection c, MySqlTransaction tx, Form f, Ctx me)
    {
        int customer = f.I("parent") > 0 ? f.I("parent") : f.I("ma_khach_hang");
        if (customer <= 0) throw new UserError("Vui lòng chọn khách hàng.");
        string content = f.S("noi_dung");
        if (content.Length == 0) throw new UserError("Vui lòng nhập nội dung chăm sóc.");
        if (content.Length > 500) throw new UserError("Nội dung tối đa 500 ký tự.");
        c.Execute("""
            INSERT INTO LICH_SU_CHAM_SOC (ma_khach_hang, ma_nhan_vien, hinh_thuc, noi_dung, ngay_cham_soc, ngay_hen_lien_he_lai)
            VALUES (@customer, @emp, @kind, @content, NOW(), @follow)
            """, new { customer, emp = me.EmployeeId, kind = f.S("hinh_thuc"), content, follow = f.Date("ngay_hen_lien_he_lai") }, tx);
        return "Đã thêm ghi chú chăm sóc.";
    }

    // Thêm nhân viên (tạo TAI_KHOAN + NHAN_VIEN) hoặc sửa thông tin, trạng thái trong NHAN_VIEN; không cho Quản lý tự chuyển mình sang nghi_viec để tránh tự khóa khỏi trang quản trị.
    string SaveEmployee(MySqlConnection c, MySqlTransaction tx, int id, Form f, Ctx me)
    {
        string last = f.S("ho_lot"), first = f.S("ten");
        if (last.Length == 0 || first.Length == 0) throw new UserError("Vui lòng nhập họ lót và tên.");
        var birth = f.Date("ngay_sinh"); decimal salary = f.D("luong_co_ban");
        CheckBirth(birth);
        if (salary < 0) throw new UserError("Lương cơ bản không được âm.");
        var p = new { last, first, gender = f.N("gioi_tinh"), birth, position = f.N("chuc_vu"), salary, id };
        if (id == 0)
        {
            string u = f.S("ten_dang_nhap"), email = f.S("email"), pw = f.S("mat_khau"); int role = f.I("ma_vai_tro");
            if (!Regex.IsMatch(u, @"^[A-Za-z0-9._-]{3,50}$")) throw new UserError("Tên đăng nhập gồm 3–50 ký tự chữ, số, dấu chấm, gạch ngang hoặc gạch dưới.");
            CheckEmail(email); CheckPhone(f.S("so_dien_thoai"), false);
            if (pw.Length < 6) throw new UserError("Mật khẩu cần có ít nhất 6 ký tự.");
            if (role == 0) throw new UserError("Vui lòng chọn vai trò.");
            int acc = c.ExecuteScalar<int>("""
                INSERT INTO TAI_KHOAN (ten_dang_nhap, email, so_dien_thoai, mat_khau, ma_vai_tro, trang_thai)
                VALUES (@u, @email, @phone, @pw, @role, 'hoat_dong'); SELECT LAST_INSERT_ID();
                """, new { u, email, phone = f.S("so_dien_thoai").NullIfEmpty(), pw = SportShop.CustomerWeb.Services.PasswordStorage.Hash(pw), role }, tx);
            c.Execute("""
                INSERT INTO NHAN_VIEN (ma_tai_khoan, ho_lot, ten, gioi_tinh, ngay_sinh, luong_co_ban, chuc_vu, trang_thai)
                VALUES (@acc, @last, @first, @gender, @birth, @salary, @position, 'dang_lam')
                """, new { acc, p.last, p.first, p.gender, p.birth, p.salary, p.position }, tx);
            return $"Đã thêm nhân viên {last} {first} kèm tài khoản {u}.";
        }
        string status = f.S("trang_thai") == "nghi_viec" ? "nghi_viec" : "dang_lam";
        if (status == "nghi_viec" && id == me.EmployeeId) throw new UserError("Không thể chuyển chính mình sang trạng thái Nghỉ việc.");
        c.Execute("UPDATE NHAN_VIEN SET ho_lot=@last, ten=@first, gioi_tinh=@gender, ngay_sinh=@birth, luong_co_ban=@salary, chuc_vu=@position, trang_thai=@status WHERE ma_nhan_vien=@id",
            new { p.last, p.first, p.gender, p.birth, p.salary, p.position, status, id }, tx);
        return $"Đã cập nhật nhân viên {last} {first}.";
    }

    // Thêm/sửa loại sản phẩm trong LOAI_SP.
    string SaveCategory(MySqlConnection c, MySqlTransaction tx, int id, Form f)
    {
        string name = f.S("ten_loai");
        if (name.Length == 0) throw new UserError("Vui lòng nhập tên loại sản phẩm.");
        if (id == 0) c.Execute("INSERT INTO LOAI_SP (ten_loai) VALUES (@name)", new { name }, tx);
        else c.Execute("UPDATE LOAI_SP SET ten_loai=@name WHERE ma_loai=@id", new { name, id }, tx);
        return $"Đã lưu loại sản phẩm \"{name}\".";
    }

    // Thêm/sửa sản phẩm trong SAN_PHAM; khi thêm mới đọc các dòng biến thể bt_* từ _Form.cshtml và thêm vào BIEN_THE_SP (ảnh tải lên lưu qua SaveUploadedImage()).
    string SaveProduct(MySqlConnection c, MySqlTransaction tx, int id, Form f)
    {
        string name = f.S("ten_san_pham"), unit = f.S("don_vi_tinh");
        int cat = f.I("ma_loai");
        if (cat == 0) throw new UserError("Vui lòng chọn loại sản phẩm.");
        if (name.Length == 0 || unit.Length == 0) throw new UserError("Vui lòng nhập tên sản phẩm và đơn vị tính.");
        string status = f.S("trang_thai") == "an" ? "an" : "hien";
        var p = new { cat, name, unit, desc = f.N("mo_ta"), status, id };
        if (id > 0)
        {
            c.Execute("UPDATE SAN_PHAM SET ma_loai=@cat, ten_san_pham=@name, don_vi_tinh=@unit, mo_ta=@desc, trang_thai=@status WHERE ma_san_pham=@id", p, tx);
            return $"Đã lưu sản phẩm \"{name}\".";
        }

        string[] sizes = f.All("bt_kich_co"), colors = f.All("bt_mau_sac"), prices = f.All("bt_gia_ban"), costs = f.All("bt_gia_von"), imgs = f.All("bt_hinh_anh"), nos = f.All("bt_dong");
        var variants = new List<(string? Size, string? Color, decimal Price, decimal Cost, string? Img, IFormFile? Upload)>();
        for (int i = 0; i < sizes.Length; i++)
        {
            string size = sizes[i], color = At(colors, i), price = At(prices, i), cost = At(costs, i), img = At(imgs, i);
            var upload = At(nos, i) is { Length: > 0 } no && f.File("bt_hinh_anh_file_" + no) is { Length: > 0 } up ? up : null;
            if (size == "" && color == "" && price == "" && cost == "" && img == "" && upload == null) continue;
            int row = variants.Count + 1;
            if (!decimal.TryParse(price, NumberStyles.Number, CultureInfo.InvariantCulture, out var pr) || pr <= 0)
                throw new UserError($"Biến thể dòng {row}: giá bán phải lớn hơn 0.");
            decimal co = 0;
            if (cost != "" && (!decimal.TryParse(cost, NumberStyles.Number, CultureInfo.InvariantCulture, out co) || co < 0))
                throw new UserError($"Biến thể dòng {row}: giá vốn không hợp lệ.");
            if (variants.Any(v => string.Equals(v.Size ?? "", size, StringComparison.OrdinalIgnoreCase) && string.Equals(v.Color ?? "", color, StringComparison.OrdinalIgnoreCase)))
                throw new UserError($"Biến thể dòng {row}: trùng kích cỡ và màu sắc với một dòng phía trên.");
            variants.Add((size.NullIfEmpty(), color.NullIfEmpty(), pr, co, img.NullIfEmpty(), upload));
        }

        int newId = c.ExecuteScalar<int>("INSERT INTO SAN_PHAM (ma_loai, ten_san_pham, don_vi_tinh, mo_ta, trang_thai) VALUES (@cat, @name, @unit, @desc, @status); SELECT LAST_INSERT_ID();", p, tx);
        foreach (var v in variants)
        {
            string? img = v.Upload != null ? SaveUploadedImage(v.Upload) : v.Img;
            c.Execute("INSERT INTO BIEN_THE_SP (ma_san_pham, kich_co, mau_sac, gia_ban, gia_von, so_luong_ton, trang_thai, hinh_anh) VALUES (@newId, @Size, @Color, @Price, @Cost, 0, 'hien', @img)",
                new { newId, v.Size, v.Color, v.Price, v.Cost, img }, tx);
        }
        return variants.Count == 0 ? $"Đã lưu sản phẩm \"{name}\"." : $"Đã lưu sản phẩm \"{name}\" kèm {variants.Count} biến thể.";
    }

    // Lấy phần tử thứ i của mảng, thiếu thì trả chuỗi rỗng.
    static string At(string[] a, int i) => i < a.Length ? a[i] : "";

    // Thêm/sửa biến thể sản phẩm (size, màu, giá, tồn kho, ảnh) trong BIEN_THE_SP.
    string SaveVariant(MySqlConnection c, MySqlTransaction tx, int id, Form f)
    {
        int product = f.I("ma_san_pham"); decimal price = f.D("gia_ban"), cost = f.D("gia_von"); int stock = f.I("so_luong_ton");
        if (product == 0) throw new UserError("Vui lòng chọn sản phẩm.");
        if (price <= 0) throw new UserError("Giá bán phải lớn hơn 0.");
        if (cost < 0 || stock < 0) throw new UserError("Giá vốn và số lượng tồn không được âm.");
        string? img = f.File("hinh_anh_file") is { Length: > 0 } upload ? SaveUploadedImage(upload) : f.N("hinh_anh");
        var p = new { product, size = f.N("kich_co"), color = f.N("mau_sac"), price, cost, stock, status = f.S("trang_thai") == "an" ? "an" : "hien", img, id };
        if (id == 0) c.Execute("INSERT INTO BIEN_THE_SP (ma_san_pham, kich_co, mau_sac, gia_ban, gia_von, so_luong_ton, trang_thai, hinh_anh) VALUES (@product, @size, @color, @price, @cost, @stock, @status, @img)", p, tx);
        else c.Execute("UPDATE BIEN_THE_SP SET ma_san_pham=@product, kich_co=@size, mau_sac=@color, gia_ban=@price, gia_von=@cost, so_luong_ton=@stock, trang_thai=@status, hinh_anh=@img WHERE ma_bien_the=@id", p, tx);
        return "Đã lưu biến thể sản phẩm.";
    }

    // Thêm/sửa nhà cung cấp trong NHA_CUNG_CAP.
    string SaveSupplier(MySqlConnection c, MySqlTransaction tx, int id, Form f)
    {
        string name = f.S("ten_ncc"), email = f.S("email");
        if (name.Length == 0) throw new UserError("Vui lòng nhập tên nhà cung cấp.");
        if (email.Length > 0) CheckEmail(email);
        CheckPhone(f.S("so_dien_thoai"), false);
        var p = new { name, phone = f.N("so_dien_thoai"), email = email.NullIfEmpty(), addr = f.N("dia_chi"), status = f.S("trang_thai") == "ngung_hop_tac" ? "ngung_hop_tac" : "hop_tac", id };
        if (id == 0) c.Execute("INSERT INTO NHA_CUNG_CAP (ten_ncc, so_dien_thoai, email, dia_chi, trang_thai) VALUES (@name, @phone, @email, @addr, @status)", p, tx);
        else c.Execute("UPDATE NHA_CUNG_CAP SET ten_ncc=@name, so_dien_thoai=@phone, email=@email, dia_chi=@addr, trang_thai=@status WHERE ma_ncc=@id", p, tx);
        return $"Đã lưu nhà cung cấp \"{name}\".";
    }

    // Lập phiếu nhập từ nhà cung cấp đang hop_tac: ghi PHIEU_NHAP_HANG, CHI_TIET_PHIEU_NHAP_HANG, cộng tồn kho và cập nhật giá vốn BIEN_THE_SP (tự tạo biến thể cho sản phẩm chưa có); phiếu đã lập không sửa được.
    string SaveImport(MySqlConnection c, MySqlTransaction tx, int id, Form f, Ctx me)
    {
        if (id != 0) throw new UserError("Phiếu nhập đã cập nhật tồn kho nên không sửa được.");
        int supplier = f.I("ma_ncc"); var date = f.Date("ngay_nhap") ?? DateTime.Now;
        if (supplier == 0) throw new UserError("Vui lòng chọn nhà cung cấp.");
        if (c.ExecuteScalar<string?>("SELECT trang_thai FROM NHA_CUNG_CAP WHERE ma_ncc=@supplier", new { supplier }, tx) != "hop_tac")
            throw new UserError("Nhà cung cấp đã ngừng hợp tác hoặc không tồn tại, vui lòng chọn nhà cung cấp khác.");

        var v = f.All("dong_bien_the"); var q = f.All("dong_so_luong"); var pr = f.All("dong_don_gia"); var sell = f.All("dong_gia_ban");
        var lines = new Dictionary<int, (int Qty, decimal Price)>();
        var createdVariants = new Dictionary<int, int>();
        for (int i = 0; i < v.Length; i++)
        {
            int variant;
            decimal Num(string[] a) => i < a.Length && decimal.TryParse(a[i].Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : -1;
            int qty = i < q.Length && int.TryParse(q[i], out var qq) ? qq : 0;
            decimal price = Num(pr);
            if (v[i].StartsWith('p') && int.TryParse(v[i][1..], out int productId))
            {
                if (!createdVariants.TryGetValue(productId, out variant))
                {
                    decimal sellPrice = Num(sell);
                    if (sellPrice <= 0) throw new UserError("Sản phẩm chưa có biến thể nên cần nhập giá bán cho dòng đó.");
                    variant = c.ExecuteScalar<int>("INSERT INTO BIEN_THE_SP (ma_san_pham, gia_ban, gia_von, so_luong_ton, trang_thai) VALUES (@productId, @sellPrice, @cost, 0, 'hien'); SELECT LAST_INSERT_ID();",
                        new { productId, sellPrice, cost = Math.Max(0, price) }, tx);
                    createdVariants[productId] = variant;
                }
            }
            else if (!int.TryParse(v[i], out variant) || variant == 0) continue;
            if (qty <= 0) throw new UserError("Số lượng nhập phải lớn hơn 0.");
            if (price < 0) throw new UserError("Vui lòng nhập đơn giá nhập cho mọi dòng.");
            lines[variant] = lines.TryGetValue(variant, out var old) ? (old.Qty + qty, price) : (qty, price);
        }
        if (lines.Count == 0) throw new UserError("Phiếu nhập cần có ít nhất một dòng hàng.");

        int slip = c.ExecuteScalar<int>("INSERT INTO PHIEU_NHAP_HANG (ngay_nhap, ma_nhan_vien, ma_ncc, tong_tien) VALUES (@date, @emp, @supplier, 0); SELECT LAST_INSERT_ID();",
            new { date, emp = me.EmployeeId, supplier }, tx);
        decimal total = 0;
        foreach (var (variant, (qty, price)) in lines)
        {
            decimal amount = qty * price; total += amount;
            c.Execute("INSERT INTO CHI_TIET_PHIEU_NHAP_HANG (ma_phieu_nhap, ma_bien_the, so_luong, don_gia, thanh_tien) VALUES (@slip, @variant, @qty, @price, @amount)",
                new { slip, variant, qty, price, amount }, tx);
            c.Execute("UPDATE BIEN_THE_SP SET so_luong_ton = so_luong_ton + @qty, gia_von = @price WHERE ma_bien_the = @variant", new { qty, price, variant }, tx);
        }
        c.Execute("UPDATE PHIEU_NHAP_HANG SET tong_tien=@total WHERE ma_phieu_nhap=@slip", new { total, slip }, tx);
        return $"Đã lập phiếu nhập PN{slip:D3}: {lines.Count} mặt hàng, tổng {total:N0}đ. Tồn kho và giá vốn đã được cập nhật.";
    }

    // Giá trị ô Khách hàng của form đơn khi khách mua trực tiếp, chưa có tài khoản.
    const string WalkInCode = "le";

    // Lấy khách mua trực tiếp theo SĐT, chưa có thì thêm vào KHACH_HANG (ma_tai_khoan = NULL) trong cùng transaction với đơn nên khách luôn có đơn; SĐT của khách đã có tài khoản thì báo chọn khách đó. Gọi từ CreateOrder().
    int FindOrCreateWalkIn(MySqlConnection c, MySqlTransaction tx, string name, string phone)
    {
        var same = One(c, "SELECT ma_khach_hang, ma_tai_khoan, ho_lot, ten FROM KHACH_HANG WHERE so_dien_thoai=@phone AND da_xoa=0 ORDER BY ma_tai_khoan IS NULL DESC, ma_khach_hang LIMIT 1 FOR UPDATE", new { phone }, tx);
        if (same != null)
        {
            if (S(same, "ma_tai_khoan").Length > 0) throw new UserError($"Số điện thoại này của khách {S(same, "ho_lot")} {S(same, "ten")} đã có tài khoản, vui lòng chọn khách đó trong danh sách.");
            return int.Parse(S(same, "ma_khach_hang"));
        }
        int space = name.LastIndexOf(' ');
        string last = space > 0 ? name[..space].Trim() : "", first = space > 0 ? name[(space + 1)..].Trim() : name;
        return c.ExecuteScalar<int>("""
            INSERT INTO KHACH_HANG (ma_tai_khoan, ho_lot, ten, so_dien_thoai) VALUES (NULL, @last, @first, @phone);
            SELECT LAST_INSERT_ID();
            """, new { last = last.Length > 70 ? last[..70] : last, first = first.Length > 30 ? first[..30] : first, phone }, tx);
    }

    // Tạo đơn tại quầy trong transaction: lấy khách qua FindOrCreateWalkIn(), khóa và kiểm tra voucher, ghi DON_HANG, CHI_TIET_DON_HANG, VAN_CHUYEN, LUOT_SU_DUNG_KHUYEN_MAI, trừ tồn kho; đã thanh toán thì gọi CreateInvoice().
    string CreateOrder(MySqlConnection c, MySqlTransaction tx, Form f, Ctx me)
    {
        bool walkIn = f.S("ma_khach_hang") == WalkInCode;
        int customer = walkIn ? 0 : f.I("ma_khach_hang");
        string name = f.S("ten_nguoi_nhan"), phone = f.S("sdt_nguoi_nhan"), addr = f.S("dia_chi_giao_hang");
        int pay = f.I("ma_phuong_thuc_thanh_toan"); decimal ship = f.D("phi_van_chuyen");
        string status = f.S("trang_thai_don_hang"); if (status is not ("cho_xac_nhan" or "dang_chuan_bi" or "dang_giao" or "da_giao")) status = "cho_xac_nhan";
        string paid = f.S("trang_thai_thanh_toan") == "da_thanh_toan" ? "da_thanh_toan" : "chua_thanh_toan";
        if (paid == "chua_thanh_toan" && status == "da_giao") throw new UserError("Đơn chưa thanh toán chưa chuyển được sang \"Đã giao\". Chọn \"Đã thanh toán\" nếu khách đã trả tiền.");
        if (!walkIn && customer == 0) throw new UserError("Vui lòng chọn khách hàng.");
        if (name.Length == 0 || phone.Length == 0 || addr.Length == 0) throw new UserError("Vui lòng nhập đủ thông tin người nhận.");
        CheckPhone(phone, true);
        if (pay == 0) throw new UserError("Vui lòng chọn phương thức thanh toán.");
        if (ship < 0) throw new UserError("Phí vận chuyển không được âm.");

        // Khóa cùng thứ tự với checkout mobile: khách, biến thể theo mã, khuyến mãi.
        if (walkIn) customer = FindOrCreateWalkIn(c, tx, name, phone);
        else if (c.ExecuteScalar<int?>("SELECT ma_khach_hang FROM KHACH_HANG WHERE ma_khach_hang=@customer AND da_xoa=0 FOR UPDATE", new { customer }, tx) is null)
            throw new UserError("Khách hàng không tồn tại hoặc đã bị xóa.");

        var v = f.All("dong_bien_the"); var q = f.All("dong_so_luong");
        var lines = new Dictionary<int, int>();
        for (int i = 0; i < v.Length; i++)
        {
            if (!int.TryParse(v[i], out int variant) || variant == 0) continue;
            int qty = i < q.Length && int.TryParse(q[i], out var qq) ? qq : 0;
            if (qty <= 0) throw new UserError("Số lượng mỗi sản phẩm phải lớn hơn 0.");
            lines[variant] = lines.GetValueOrDefault(variant) + qty;
        }
        if (lines.Count == 0) throw new UserError("Đơn hàng cần có ít nhất một sản phẩm.");

        var lockedVariants = new List<(int Variant, int ProductId, int Qty, decimal OrigPrice)>();
        foreach (var (variant, qty) in lines.OrderBy(line => line.Key))
        {
            var vRow = One(c, "SELECT bt.ma_san_pham, bt.gia_ban FROM BIEN_THE_SP bt JOIN SAN_PHAM sp ON sp.ma_san_pham=bt.ma_san_pham WHERE bt.ma_bien_the=@variant AND bt.trang_thai='hien' AND sp.trang_thai='hien' FOR UPDATE", new { variant }, tx)
                ?? throw new UserError("Có sản phẩm không tồn tại hoặc đang bị ẩn.");
            lockedVariants.Add((variant, int.Parse(S(vRow, "ma_san_pham")), qty, decimal.Parse(Dec(vRow, "gia_ban"), CultureInfo.InvariantCulture)));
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
                .GroupBy(r => int.Parse(S(r, "ma_san_pham")))
                .ToDictionary(g => g.Key, g => (CtkmId: int.Parse(S(g.First(), "ma_ctkm")), Percent: decimal.Parse(Dec(g.First(), "phan_tram_giam"), CultureInfo.InvariantCulture)));

        decimal grossSubtotal = 0, afterProductSubtotal = 0, totalProductDiscount = 0;
        var priced = new List<(int Variant, int Qty, decimal OrigPrice, decimal LineDiscount, decimal LineAmount)>();
        var discountByCtkm = new Dictionary<int, decimal>();
        foreach (var (variant, productId, qty, origPrice) in lockedVariants)
        {
            bool hasPromo = prodPromos.TryGetValue(productId, out var pp);
            decimal saleUnit = hasPromo && pp.Percent > 0
                ? Math.Max(0m, origPrice - Math.Round(origPrice * pp.Percent / 100m, 0, MidpointRounding.AwayFromZero))
                : origPrice;
            decimal lineDiscount = Math.Max(0m, origPrice - saleUnit) * qty;
            decimal lineAmount = saleUnit * qty;
            grossSubtotal += origPrice * qty;
            afterProductSubtotal += lineAmount;
            totalProductDiscount += lineDiscount;
            priced.Add((variant, qty, origPrice, lineDiscount, lineAmount));
            if (hasPromo && lineDiscount > 0)
                discountByCtkm[pp.CtkmId] = discountByCtkm.GetValueOrDefault(pp.CtkmId) + lineDiscount;
        }

        // Tầng 2: Trên afterProductSubtotal, áp Voucher (nếu nhập) hoặc tự động chọn mức đơn (KM_THEO_DH) lợi nhất.
        int? orderCtkm = null; decimal orderDiscount = 0;
        string code = f.S("ma_voucher");
        if (code.Length > 0)
        {
            var km = One(c, """
                SELECT k.ma_ctkm, ct.ten_ctkm, k.phan_tram_giam, ct.gia_tri_giam_toi_da, ct.hang_ap_dung, ct.so_luong_gioi_han, ct.so_luot_da_dung, ct.gioi_han_khach_hang
                FROM KM_THEO_VOUCHER k JOIN CTKM ct ON ct.ma_ctkm = k.ma_ctkm
                WHERE k.ma_voucher = @code AND ct.trang_thai = 'hoat_dong' AND NOW() BETWEEN ct.ngay_bat_dau AND ct.ngay_ket_thuc FOR UPDATE OF ct
                """, new { code }, tx) ?? throw new UserError("Mã voucher không hợp lệ hoặc đã hết hạn.");
            var member = One(c, "SELECT hang_thanh_vien, tong_chi_tieu FROM KHACH_HANG WHERE ma_khach_hang=@customer", new { customer }, tx);
            string tier = member == null ? "thuong" : MemberTier.Effective(S(member, "hang_thanh_vien"), decimal.Parse(Dec(member, "tong_chi_tieu"), CultureInfo.InvariantCulture));
            string needTier = S(km, "hang_ap_dung");
            if (!MemberTier.Satisfies(tier, needTier)) throw new UserError($"Voucher chỉ áp dụng cho: {MemberTier.RequirementLabel(needTier)}.");
            if (Catalog.IsBirthdayPromo(S(km, "ten_ctkm")) && !Catalog.IsBirthdayMonth(c.ExecuteScalar<DateTime?>("SELECT ngay_sinh FROM KHACH_HANG WHERE ma_khach_hang=@customer", new { customer }, tx), DateTime.Today))
                throw new UserError("Voucher sinh nhật chỉ dùng được trong tháng sinh của khách.");
            bool newCustomerOnly = Catalog.IsNewCustomerPromo(S(km, "ten_ctkm"));
            if (newCustomerOnly && c.ExecuteScalar<int>("SELECT COUNT(*) FROM DON_HANG WHERE ma_khach_hang=@customer AND trang_thai_don_hang <> 'da_huy'", new { customer }, tx) > 0)
                throw new UserError("Voucher dành cho khách mới chỉ dùng được ở lần mua hàng đầu tiên.");
            if (S(km, "so_luong_gioi_han") is { Length: > 0 } lim && int.Parse(S(km, "so_luot_da_dung")) >= int.Parse(lim)) throw new UserError("Voucher đã hết lượt sử dụng.");
            int ctId = int.Parse(S(km, "ma_ctkm"));
            int? perLimit = Catalog.VoucherUseLimit(newCustomerOnly, needTier) ?? (int.TryParse(S(km, "gioi_han_khach_hang"), out int cfg) ? cfg : null);
            if (perLimit is int per && c.ExecuteScalar<int>("""
                SELECT COUNT(*) FROM LUOT_SU_DUNG_KHUYEN_MAI l
                JOIN DON_HANG d ON d.ma_don_hang = l.ma_don_hang
                WHERE l.ma_ctkm=@ctId AND l.ma_khach_hang=@customer AND d.ma_ctkm = l.ma_ctkm
                """, new { ctId, customer }, tx) >= per)
                throw new UserError($"Khách đã dùng hết số lần cho phép của nhóm voucher này (tối đa {per} lần).");
            // Voucher thuộc chương trình có mức tiền hóa đơn chỉ dùng khi đơn đạt mức thấp nhất của chương trình (như web khách).
            if (c.ExecuteScalar<decimal?>("SELECT MIN(muc_tien_don_hang) FROM KM_THEO_DH WHERE ma_ctkm=@ctId", new { ctId }, tx) is decimal minOrder && afterProductSubtotal < minOrder)
                throw new UserError($"Voucher này áp dụng cho đơn từ {minOrder:N0}đ.");
            orderDiscount = Math.Round(afterProductSubtotal * decimal.Parse(Dec(km, "phan_tram_giam"), CultureInfo.InvariantCulture) / 100m, 0, MidpointRounding.AwayFromZero);
            if (S(km, "gia_tri_giam_toi_da") is { Length: > 0 }) orderDiscount = Math.Min(orderDiscount, decimal.Parse(Dec(km, "gia_tri_giam_toi_da"), CultureInfo.InvariantCulture));
            orderDiscount = Math.Clamp(orderDiscount, 0m, afterProductSubtotal);
            orderCtkm = ctId;
        }
        else if (afterProductSubtotal > 0)
        {
            var member = One(c, "SELECT hang_thanh_vien, tong_chi_tieu, ngay_sinh FROM KHACH_HANG WHERE ma_khach_hang=@customer", new { customer }, tx);
            string tier = member == null ? "thuong" : MemberTier.Effective(S(member, "hang_thanh_vien"), decimal.Parse(Dec(member, "tong_chi_tieu"), CultureInfo.InvariantCulture));
            DateTime? dob = member != null && member["ngay_sinh"] is DateTime bd ? bd : null;
            int priorOrders = c.ExecuteScalar<int>("SELECT COUNT(*) FROM DON_HANG WHERE ma_khach_hang=@customer AND trang_thai_don_hang <> 'da_huy'", new { customer }, tx);
            var dhCandidates = c.Query("""
                SELECT k.ma_ctkm, ct.ten_ctkm, k.muc_tien_don_hang, k.phan_tram_giam, ct.gia_tri_giam_toi_da,
                       ct.hang_ap_dung, ct.so_luong_gioi_han, ct.so_luot_da_dung, ct.gioi_han_khach_hang
                FROM KM_THEO_DH k JOIN CTKM ct ON ct.ma_ctkm = k.ma_ctkm
                WHERE k.muc_tien_don_hang <= @afterProductSubtotal
                  AND ct.trang_thai = 'hoat_dong' AND NOW() BETWEEN ct.ngay_bat_dau AND ct.ngay_ket_thuc
                  AND (ct.so_luong_gioi_han IS NULL OR ct.so_luot_da_dung < ct.so_luong_gioi_han)
                ORDER BY k.muc_tien_don_hang DESC, k.phan_tram_giam DESC
                """, new { afterProductSubtotal }, tx).Cast<IDictionary<string, object?>>();
            (int CtkmId, decimal Discount)? bestDh = null;
            foreach (var km in dhCandidates)
            {
                string needTier = S(km, "hang_ap_dung");
                if (!MemberTier.Satisfies(tier, needTier)) continue;
                if (Catalog.IsBirthdayPromo(S(km, "ten_ctkm")) && !Catalog.IsBirthdayMonth(dob, DateTime.Today)) continue;
                bool newOnly = Catalog.IsNewCustomerPromo(S(km, "ten_ctkm"));
                if (newOnly && priorOrders > 0) continue;
                int ctId = int.Parse(S(km, "ma_ctkm"));
                int? perLimit = Catalog.VoucherUseLimit(newOnly, needTier) ?? (int.TryParse(S(km, "gioi_han_khach_hang"), out int cfg) ? cfg : null);
                if (perLimit is int per && c.ExecuteScalar<int>("""
                    SELECT COUNT(*) FROM LUOT_SU_DUNG_KHUYEN_MAI l
                    JOIN DON_HANG d ON d.ma_don_hang = l.ma_don_hang
                    WHERE l.ma_ctkm=@ctId AND l.ma_khach_hang=@customer AND d.ma_ctkm = l.ma_ctkm
                    """, new { ctId, customer }, tx) >= per) continue;
                decimal disc = Math.Round(afterProductSubtotal * decimal.Parse(Dec(km, "phan_tram_giam"), CultureInfo.InvariantCulture) / 100m, 0, MidpointRounding.AwayFromZero);
                if (S(km, "gia_tri_giam_toi_da") is { Length: > 0 })
                    disc = Math.Min(disc, decimal.Parse(Dec(km, "gia_tri_giam_toi_da"), CultureInfo.InvariantCulture));
                disc = Math.Clamp(disc, 0m, afterProductSubtotal);
                if (disc > 0 && (bestDh == null || disc > bestDh.Value.Discount)) bestDh = (ctId, disc);
            }
            if (bestDh is { } chosen)
            {
                var locked = One(c, "SELECT so_luong_gioi_han, so_luot_da_dung FROM CTKM WHERE ma_ctkm=@id FOR UPDATE", new { id = chosen.CtkmId }, tx);
                if (locked != null && (S(locked, "so_luong_gioi_han") is not { Length: > 0 } lim || int.Parse(S(locked, "so_luot_da_dung")) < int.Parse(lim)))
                {
                    orderCtkm = chosen.CtkmId;
                    orderDiscount = chosen.Discount;
                }
            }
        }
        if (orderCtkm is int usedOrderCtkm && orderDiscount > 0)
            discountByCtkm[usedOrderCtkm] = discountByCtkm.GetValueOrDefault(usedOrderCtkm) + orderDiscount;

        decimal totalDiscount = totalProductDiscount + orderDiscount;
        decimal total = Math.Max(0m, afterProductSubtotal - orderDiscount) + ship;

        int order = c.ExecuteScalar<int>("""
            INSERT INTO DON_HANG (ma_khach_hang, ma_nhan_vien, ngay_dat, ten_nguoi_nhan, sdt_nguoi_nhan, dia_chi_giao_hang, ma_ctkm,
                                  tam_tinh, tong_tien_giam_gia, tong_thanh_toan, ma_phuong_thuc_thanh_toan, trang_thai_thanh_toan, trang_thai_don_hang)
            VALUES (@customer, @emp, NOW(), @name, @phone, @addr, @orderCtkm, @grossSubtotal, @totalDiscount, @total, @pay, 'chua_thanh_toan', @status);
            SELECT LAST_INSERT_ID();
            """, new { customer, emp = me.EmployeeId, name, phone, addr, orderCtkm, grossSubtotal, totalDiscount, total, pay, status }, tx);

        foreach (var (variant, qty, origPrice, lineDiscount, lineAmount) in priced)
        {
            if (c.Execute("UPDATE BIEN_THE_SP SET so_luong_ton = so_luong_ton - @qty WHERE ma_bien_the=@variant AND so_luong_ton >= @qty", new { qty, variant }, tx) == 0)
                throw new UserError("Không đủ tồn kho cho: " + c.ExecuteScalar<string>("SELECT CONCAT(sp.ten_san_pham, IF(CONCAT_WS('', bt.kich_co, bt.mau_sac) = '', '', CONCAT(' (', CONCAT_WS(' / ', bt.kich_co, bt.mau_sac), ')'))) FROM BIEN_THE_SP bt JOIN SAN_PHAM sp ON sp.ma_san_pham = bt.ma_san_pham WHERE bt.ma_bien_the=@variant", new { variant }, tx) + ".");
            c.Execute("INSERT INTO CHI_TIET_DON_HANG (ma_don_hang, ma_bien_the, so_luong, don_gia, giam_gia, thanh_tien) VALUES (@order, @variant, @qty, @origPrice, @lineDiscount, @lineAmount)",
                new { order, variant, qty, origPrice, lineDiscount, lineAmount }, tx);
        }
        string carrier = f.S("ten_don_vi_van_chuyen");
        if (carrier.Length > 0 || ship > 0)
            c.Execute("INSERT INTO VAN_CHUYEN (ma_don_hang, ma_nhan_vien, ten_don_vi_van_chuyen, ma_van_don, phi_van_chuyen, trang_thai) VALUES (@order, @emp, @carrier, @track, @ship, 'cho_lay_hang')",
                new { order, emp = me.EmployeeId, carrier = carrier.Length > 0 ? carrier : "Tại quầy", track = f.N("ma_van_don"), ship }, tx);
        foreach (var (usedCtkm, usedAmount) in discountByCtkm)
            if (usedAmount > 0)
                c.Execute("INSERT INTO LUOT_SU_DUNG_KHUYEN_MAI (ma_ctkm, ma_khach_hang, ma_don_hang, so_tien_giam, ngay_su_dung) VALUES (@usedCtkm, @customer, @order, @usedAmount, NOW())",
                    new { usedCtkm, customer, order, usedAmount }, tx);
        if (orderCtkm != null)
            c.Execute("UPDATE CTKM SET so_luot_da_dung = so_luot_da_dung + 1 WHERE ma_ctkm=@orderCtkm", new { orderCtkm }, tx);
        string extra = "";
        if (paid == "da_thanh_toan") { extra = " Đã lập hóa đơn " + CreateInvoice(c, tx, order) + "."; c.Execute("UPDATE DON_HANG SET trang_thai_thanh_toan='da_thanh_toan' WHERE ma_don_hang=@order", new { order }, tx); }
        return $"Đã tạo đơn hàng DH{order:D5}, tổng thanh toán {total:N0}đ." + extra;
    }

    // Cập nhật trạng thái đơn / thanh toán / vận chuyển: hủy đơn (cần lý do) thì hoàn tồn kho, lượt voucher, đơn đã trả tiền thì hoàn tiền qua RefundInvoice(); đơn đã giao và đã thanh toán thì lập hóa đơn qua CreateInvoice().
    string UpdateOrder(MySqlConnection c, MySqlTransaction tx, int id, Form f)
    {
        // Đọc mã khách ngoài transaction để lúc chờ khóa khách không tạo snapshot cũ cho truy vấn hóa đơn / điểm.
        int? customer;
        using (var lookup = new MySqlConnection(_cs))
            customer = lookup.ExecuteScalar<int?>("SELECT ma_khach_hang FROM DON_HANG WHERE ma_don_hang=@id", new { id });
        if (customer is null || c.ExecuteScalar<int?>("SELECT ma_khach_hang FROM KHACH_HANG WHERE ma_khach_hang=@customer FOR UPDATE", new { customer }, tx) is null)
            throw new UserError("Không tìm thấy đơn hàng hoặc khách hàng.");
        var o = One(c, "SELECT trang_thai_don_hang, trang_thai_thanh_toan FROM DON_HANG WHERE ma_don_hang=@id FOR UPDATE", new { id }, tx)
            ?? throw new UserError("Không tìm thấy đơn hàng.");
        string oldStatus = S(o, "trang_thai_don_hang"), oldPay = S(o, "trang_thai_thanh_toan");
        string status = f.S("trang_thai_don_hang"), pay = f.S("trang_thai_thanh_toan"), reason = f.S("ly_do_huy");
        if (status is not ("cho_xac_nhan" or "dang_chuan_bi" or "dang_giao" or "da_giao" or "da_huy")) status = oldStatus;
        if (pay is not ("chua_thanh_toan" or "da_thanh_toan")) pay = oldPay;
        if (oldStatus == "da_huy") throw new UserError("Đơn hàng đã hủy, không thể thay đổi trạng thái.");
        if (oldStatus == "da_giao") throw new UserError("Đơn hàng đã giao, không thể thay đổi trạng thái.");
        if (oldPay == "da_thanh_toan" && pay == "chua_thanh_toan") throw new UserError("Đơn đã thanh toán và lập hóa đơn, không chuyển lại \"Chưa thanh toán\".");
        if (pay == "chua_thanh_toan" && status == "da_giao") throw new UserError("Đơn chưa thanh toán chưa chuyển được sang \"Đã giao\". Vui lòng chuyển sang \"Đã thanh toán\" trước.");

        string msg = "Đã cập nhật đơn hàng.";
        if (status == "da_huy")
        {
            if (reason.Length == 0) throw new UserError("Vui lòng nhập lý do hủy.");
            foreach (var variant in c.Query<int>("SELECT ma_bien_the FROM CHI_TIET_DON_HANG WHERE ma_don_hang=@id ORDER BY ma_bien_the", new { id }, tx))
                c.ExecuteScalar<int>("SELECT ma_bien_the FROM BIEN_THE_SP WHERE ma_bien_the=@variant FOR UPDATE", new { variant }, tx);
            c.Execute("UPDATE BIEN_THE_SP bt JOIN CHI_TIET_DON_HANG ct ON ct.ma_bien_the = bt.ma_bien_the SET bt.so_luong_ton = bt.so_luong_ton + ct.so_luong WHERE ct.ma_don_hang = @id", new { id }, tx);
            RefundVoucher(c, tx, id);
            msg = "Đã hủy đơn hàng và hoàn lại tồn kho.";
            decimal refunded = RefundInvoice(c, tx, id);
            if (refunded == 0 && oldPay == "da_thanh_toan") refunded = c.ExecuteScalar<decimal>("SELECT tong_thanh_toan FROM DON_HANG WHERE ma_don_hang=@id", new { id }, tx);
            pay = "chua_thanh_toan";
            if (refunded > 0) { msg = $"Đã hủy đơn hàng, hoàn lại tồn kho và hoàn {refunded:N0}đ cho khách (không tính vào doanh thu và tổng chi tiêu)."; }
        }
        c.Execute("UPDATE DON_HANG SET trang_thai_don_hang=@status, ly_do_huy=@reason, trang_thai_thanh_toan=@pay WHERE ma_don_hang=@id",
            new { status, reason = status == "da_huy" ? reason : null, pay, id }, tx);

        string carrier = f.S("ten_don_vi_van_chuyen");
        string shipStatus = status switch { "dang_giao" => "dang_giao", "da_giao" => "da_giao", _ => "cho_lay_hang" };
        if (carrier.Length > 0)
            c.Execute("""
                INSERT INTO VAN_CHUYEN (ma_don_hang, ten_don_vi_van_chuyen, ma_van_don, phi_van_chuyen, trang_thai, ngay_giao_thuc_te)
                VALUES (@id, @carrier, @track, 0, @shipStatus, IF(@shipStatus = 'da_giao', CURDATE(), NULL))
                ON DUPLICATE KEY UPDATE ten_don_vi_van_chuyen = VALUES(ten_don_vi_van_chuyen), ma_van_don = VALUES(ma_van_don),
                                        trang_thai = VALUES(trang_thai), ngay_giao_thuc_te = VALUES(ngay_giao_thuc_te)
                """, new { id, carrier, track = f.N("ma_van_don"), shipStatus }, tx);
        else
            c.Execute("UPDATE VAN_CHUYEN SET trang_thai=@shipStatus, ngay_giao_thuc_te = IF(@shipStatus = 'da_giao', CURDATE(), NULL) WHERE ma_don_hang=@id", new { shipStatus, id }, tx);

        if (status == "da_giao" && pay == "da_thanh_toan" && c.ExecuteScalar<int>("SELECT COUNT(*) FROM HOA_DON WHERE ma_don_hang=@id", new { id }, tx) == 0)
            msg = "Đơn đã giao: lập hóa đơn " + CreateInvoice(c, tx, id) + ", cộng doanh thu và điểm tích lũy cho khách.";
        return msg;
    }

    // Đơn bị hủy: hoàn lại lượt dùng cấp đơn (voucher / mức đơn theo DON_HANG.ma_ctkm) và xóa lịch sử giảm giá của đơn.
    static void RefundVoucher(MySqlConnection c, MySqlTransaction tx, int order)
    {
        c.Execute("""
            UPDATE CTKM ct
            JOIN DON_HANG d ON d.ma_ctkm = ct.ma_ctkm AND d.ma_don_hang = @order
            JOIN (SELECT ma_ctkm, COUNT(*) AS n FROM LUOT_SU_DUNG_KHUYEN_MAI WHERE ma_don_hang = @order GROUP BY ma_ctkm) l ON l.ma_ctkm = ct.ma_ctkm
            SET ct.so_luot_da_dung = GREATEST(ct.so_luot_da_dung - l.n, 0)
            """, new { order }, tx);
        c.Execute("DELETE FROM LUOT_SU_DUNG_KHUYEN_MAI WHERE ma_don_hang = @order", new { order }, tx);
    }

    // Hủy hóa đơn của đơn bị hủy: xóa HOA_DON, CHI_TIET_HOA_DON và trừ lại tổng chi tiêu, điểm tích lũy, hạng thành viên trong KHACH_HANG.
    decimal RefundInvoice(MySqlConnection c, MySqlTransaction tx, int order)
    {
        var inv = One(c, "SELECT h.ma_hoa_don, h.tong_thanh_toan, d.ma_khach_hang FROM HOA_DON h JOIN DON_HANG d ON d.ma_don_hang = h.ma_don_hang WHERE h.ma_don_hang=@order", new { order }, tx);
        if (inv == null) return 0;
        int invoice = int.Parse(S(inv, "ma_hoa_don")), customer = int.Parse(S(inv, "ma_khach_hang"));
        decimal total = decimal.Parse(Dec(inv, "tong_thanh_toan"), CultureInfo.InvariantCulture);
        c.Execute("DELETE FROM CHI_TIET_HOA_DON WHERE ma_hoa_don=@invoice", new { invoice }, tx);
        c.Execute("DELETE FROM HOA_DON WHERE ma_hoa_don=@invoice", new { invoice }, tx);

        var kh = One(c, "SELECT tong_chi_tieu, diem_tich_luy, hang_thanh_vien FROM KHACH_HANG WHERE ma_khach_hang=@customer", new { customer }, tx)!;
        decimal spent = Math.Max(0, decimal.Parse(Dec(kh, "tong_chi_tieu"), CultureInfo.InvariantCulture) - total);
        int points = Math.Max(0, int.Parse(S(kh, "diem_tich_luy")) - (int)Math.Floor(total / 10000));
        string[] tiers = ["thuong", "bac", "vang"];
        string currentTier = MemberTier.Effective(S(kh, "hang_thanh_vien"), spent + total);
        int oldRank = Math.Max(0, Array.IndexOf(tiers, currentTier));
        int rankBySpent = spent >= 5_000_000 ? 2 : spent >= 2_000_000 ? 1 : 0;
        c.Execute("UPDATE KHACH_HANG SET tong_chi_tieu=@spent, diem_tich_luy=@points, hang_thanh_vien=@tier WHERE ma_khach_hang=@customer",
            new { spent, points, tier = tiers[Math.Min(oldRank, rankBySpent)], customer }, tx);
        return total;
    }

    // Chạy khi khởi động (Program.cs): hoàn hóa đơn cho các đơn đã hủy nhưng vẫn còn hóa đơn.
    public int ReconcileCancelled()
    {
        try
        {
            using var conn = new MySqlConnection(_cs);
            conn.Open();
            using var tx = conn.BeginTransaction();
            var orders = conn.Query<int>("SELECT d.ma_don_hang FROM DON_HANG d JOIN HOA_DON h ON h.ma_don_hang = d.ma_don_hang WHERE d.trang_thai_don_hang = 'da_huy'", transaction: tx).ToList();
            foreach (var o in orders)
            {
                RefundInvoice(conn, tx, o);
                conn.Execute("UPDATE DON_HANG SET trang_thai_thanh_toan='chua_thanh_toan' WHERE ma_don_hang=@o", new { o }, tx);
            }
            tx.Commit();
            _cache.Clear();
            return orders.Count;
        }
        catch { return 0; }
    }

    // Lập hóa đơn: ghi HOA_DON, CHI_TIET_HOA_DON (lưu giá vốn lúc bán), cộng tổng chi tiêu, điểm tích lũy (1 điểm / 10.000đ) và nâng hạng thành viên trong KHACH_HANG.
    string CreateInvoice(MySqlConnection c, MySqlTransaction tx, int order)
    {
        var d = One(c, "SELECT ma_khach_hang, ma_phuong_thuc_thanh_toan, tam_tinh, tong_tien_giam_gia, tong_thanh_toan FROM DON_HANG WHERE ma_don_hang=@order", new { order }, tx)!;
        decimal ship = c.ExecuteScalar<decimal?>("SELECT phi_van_chuyen FROM VAN_CHUYEN WHERE ma_don_hang=@order", new { order }, tx) ?? 0;
        decimal total = decimal.Parse(Dec(d, "tong_thanh_toan"), CultureInfo.InvariantCulture);
        string number = "HD" + (c.ExecuteScalar<int>("SELECT IFNULL(MAX(ma_hoa_don), 0) + 1 FROM HOA_DON", transaction: tx)).ToString("D5");
        int invoice = c.ExecuteScalar<int>("""
            INSERT INTO HOA_DON (so_hoa_don, ma_don_hang, ma_phuong_thuc_thanh_toan, ngay_thanh_toan, ngay_xuat, tong_tien, tong_tien_giam_gia, phi_van_chuyen, tong_thanh_toan)
            VALUES (@number, @order, @pay, NOW(), NOW(), @sub, @disc, @ship, @total); SELECT LAST_INSERT_ID();
            """, new { number, order, pay = int.Parse(S(d, "ma_phuong_thuc_thanh_toan")), sub = decimal.Parse(Dec(d, "tam_tinh"), CultureInfo.InvariantCulture),
                       disc = decimal.Parse(Dec(d, "tong_tien_giam_gia"), CultureInfo.InvariantCulture), ship, total }, tx);
        c.Execute("""
            INSERT INTO CHI_TIET_HOA_DON (ma_hoa_don, ma_bien_the, so_luong, don_gia, gia_von, giam_gia, thanh_tien)
            SELECT @invoice, ct.ma_bien_the, ct.so_luong, ct.don_gia, bt.gia_von, ct.giam_gia, ct.thanh_tien
            FROM CHI_TIET_DON_HANG ct JOIN BIEN_THE_SP bt ON bt.ma_bien_the = ct.ma_bien_the WHERE ct.ma_don_hang = @order
            """, new { invoice, order }, tx);

        int customer = int.Parse(S(d, "ma_khach_hang"));
        var kh = One(c, "SELECT tong_chi_tieu, hang_thanh_vien FROM KHACH_HANG WHERE ma_khach_hang=@customer", new { customer }, tx)!;
        decimal spent = decimal.Parse(Dec(kh, "tong_chi_tieu"), CultureInfo.InvariantCulture) + total;
        string[] tiers = ["thuong", "bac", "vang"];
        int oldRank = Math.Max(0, Array.IndexOf(tiers, MemberTier.Effective(S(kh, "hang_thanh_vien"), spent - total)));
        int newRank = Math.Max(oldRank, spent >= 5_000_000 ? 2 : spent >= 2_000_000 ? 1 : 0);
        c.Execute("UPDATE KHACH_HANG SET tong_chi_tieu=@spent, diem_tich_luy = diem_tich_luy + @pts, hang_thanh_vien=@tier WHERE ma_khach_hang=@customer",
            new { spent, pts = (int)Math.Floor(total / 10000), tier = tiers[newRank], customer }, tx);
        return number;
    }

    // Thêm/sửa CTKM kèm KM_THEO_SP, KM_THEO_DH, KM_THEO_VOUCHER; mức đơn cao hơn phải giảm nhiều hơn, trạng thái 'hoat_dong' phải qua EnsurePromotionSlot().
    string SavePromotion(MySqlConnection c, MySqlTransaction tx, int id, Form f)
    {
        string name = f.S("ten_ctkm"), status = f.S("trang_thai");
        var start = f.Date("ngay_bat_dau"); var end = f.Date("ngay_ket_thuc");
        if (name.Length == 0) throw new UserError("Vui lòng nhập tên chương trình.");
        if (start == null || end == null) throw new UserError("Vui lòng nhập thời gian áp dụng.");
        if (end <= start) throw new UserError("Ngày kết thúc phải sau ngày bắt đầu.");
        if (status is not ("hoat_dong" or "ngung" or "het_han")) status = "hoat_dong";

        static bool TryDec(string s, out decimal val) =>
            decimal.TryParse(s.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out val);

        var spRows = new List<(int ProductId, decimal Pct)>();
        var spSeen = new HashSet<int>();
        string[] spIds = f.All("km_sp_id"), spPcts = f.All("km_sp_pct");
        for (int i = 0; i < Math.Max(spIds.Length, spPcts.Length); i++)
        {
            string rawId = i < spIds.Length ? spIds[i] : "", rawPct = i < spPcts.Length ? spPcts[i] : "";
            if (rawId.Length == 0 && rawPct.Length == 0) continue;
            if (!int.TryParse(rawId, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid) || pid <= 0)
                throw new UserError("Vui lòng chọn sản phẩm cho từng dòng giảm trực tiếp.");
            if (!TryDec(rawPct, out decimal pct) || pct <= 0 || pct > 100)
                throw new UserError("Phần trăm giảm theo sản phẩm phải lớn hơn 0 và không quá 100.");
            if (!spSeen.Add(pid)) throw new UserError("Mỗi sản phẩm chỉ nên cấu hình một dòng trong cùng chương trình.");
            spRows.Add((pid, pct));
        }

        var dhRows = new List<(decimal Threshold, decimal Pct)>();
        var dhSeen = new HashSet<decimal>();
        string[] dhMucs = f.All("km_dh_muc"), dhPcts = f.All("km_dh_pct");
        for (int i = 0; i < Math.Max(dhMucs.Length, dhPcts.Length); i++)
        {
            string rawMuc = i < dhMucs.Length ? dhMucs[i] : "", rawPct = i < dhPcts.Length ? dhPcts[i] : "";
            if (rawMuc.Length == 0 && rawPct.Length == 0) continue;
            if (!TryDec(rawMuc, out decimal threshold) || threshold <= 0)
                throw new UserError("Mốc tiền hóa đơn phải lớn hơn 0.");
            if (!TryDec(rawPct, out decimal pct) || pct <= 0 || pct > 100)
                throw new UserError("Phần trăm giảm theo mức hóa đơn phải lớn hơn 0 và không quá 100.");
            if (!dhSeen.Add(threshold)) throw new UserError("Các mức tiền hóa đơn trong cùng chương trình không được trùng nhau.");
            dhRows.Add((threshold, pct));
        }

        var vcRows = new List<(string Code, decimal Pct)>();
        var vcSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] vcCodes = f.All("km_vc_ma"), vcPcts = f.All("km_vc_pct");
        for (int i = 0; i < Math.Max(vcCodes.Length, vcPcts.Length); i++)
        {
            string rawCode = i < vcCodes.Length ? vcCodes[i] : "", rawPct = i < vcPcts.Length ? vcPcts[i] : "";
            if (rawCode.Length == 0 && rawPct.Length == 0) continue;
            string code = rawCode.Trim().ToUpperInvariant();
            if (!Regex.IsMatch(code, @"^[A-Za-z0-9_-]{3,50}$"))
                throw new UserError("Mã voucher cần từ 3–50 ký tự chữ, số, gạch dưới hoặc gạch ngang (không khoảng trắng).");
            if (!TryDec(rawPct, out decimal pct) || pct <= 0 || pct > 100)
                throw new UserError("Phần trăm giảm của voucher phải lớn hơn 0 và không quá 100.");
            if (!vcSeen.Add(code)) throw new UserError($"Mã voucher \"{code}\" bị trùng trong biểu mẫu.");
            vcRows.Add((code, pct));
        }

        // Hỗ trợ biểu mẫu cũ gửi một dòng duy nhất qua loai_khuyen_mai / d_*.
        if (spRows.Count + dhRows.Count + vcRows.Count == 0 && f.S("loai_khuyen_mai") is { Length: > 0 } legacyType)
        {
            decimal legacyPct = f.D("d_phan_tram");
            if (legacyPct <= 0 || legacyPct > 100) throw new UserError("Phần trăm giảm phải lớn hơn 0 và không quá 100.");
            if (legacyType == "theo_san_pham" && f.I("d_san_pham") is > 0 and var lp) spRows.Add((lp, legacyPct));
            else if (legacyType == "theo_don_hang" && f.D("d_muc_tien") is > 0 and var lt) dhRows.Add((lt, legacyPct));
            else if (legacyType == "theo_voucher" && f.S("d_voucher") is { Length: > 0 } lv) vcRows.Add((lv.Trim().ToUpperInvariant(), legacyPct));
        }

        // Mỗi chương trình phải có đủ 3 loại khuyến mãi: giảm theo sản phẩm, theo mức tiền hóa đơn và mã voucher.
        var missing = new List<string>(3);
        if (spRows.Count == 0) missing.Add("giảm theo sản phẩm");
        if (dhRows.Count == 0) missing.Add("giảm theo mức tiền hóa đơn");
        if (vcRows.Count == 0) missing.Add("mã voucher");
        if (missing.Count > 0)
            throw new UserError("Chương trình khuyến mãi phải có đủ 3 loại ưu đãi. Còn thiếu: " + string.Join(", ", missing) + ".");

        foreach (var vc in vcRows)
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM KM_THEO_VOUCHER WHERE ma_voucher=@code AND ma_ctkm<>@id", new { code = vc.Code, id }, tx) > 0)
                throw new UserError($"Mã voucher \"{vc.Code}\" đã tồn tại ở chương trình khác.");

        // Mức hóa đơn cao hơn phải giảm nhiều hơn, tránh khách mua nhiều lại được giảm ít hơn.
        var tiersSorted = dhRows.OrderBy(r => r.Threshold).ToList();
        for (int i = 1; i < tiersSorted.Count; i++)
            if (tiersSorted[i].Pct <= tiersSorted[i - 1].Pct)
                throw new UserError($"Mức hóa đơn {tiersSorted[i].Threshold:N0}đ phải có phần trăm giảm lớn hơn mức {tiersSorted[i - 1].Threshold:N0}đ ({tiersSorted[i - 1].Pct:0.##}%).");

        if (status == "hoat_dong") EnsurePromotionSlot(c, tx, id, start.Value, end.Value, spRows.Select(r => r.ProductId).ToList());

        // Giữ nguyên giá trị enum hợp lệ với ràng buộc CK_CTKM_LOAI hiện có trong CSDL.
        string type = vcRows.Count > 0 ? "theo_voucher" : dhRows.Count > 0 ? "theo_don_hang" : "theo_san_pham";

        var p = new { name, type, status, start, end, max = f.ND("gia_tri_giam_toi_da"), tier = f.N("hang_ap_dung"), limit = f.NI("so_luong_gioi_han"), per = f.NI("gioi_han_khach_hang"), id };
        if (id == 0)
            id = c.ExecuteScalar<int>("""
                INSERT INTO CTKM (ten_ctkm, loai_khuyen_mai, ngay_bat_dau, ngay_ket_thuc, gia_tri_giam_toi_da, hang_ap_dung, so_luong_gioi_han, gioi_han_khach_hang, trang_thai)
                VALUES (@name, @type, @start, @end, @max, @tier, @limit, @per, @status); SELECT LAST_INSERT_ID();
                """, p, tx);
        else
        {
            c.Execute("""
                UPDATE CTKM SET ten_ctkm=@name, loai_khuyen_mai=@type, ngay_bat_dau=@start, ngay_ket_thuc=@end, gia_tri_giam_toi_da=@max,
                       hang_ap_dung=@tier, so_luong_gioi_han=@limit, gioi_han_khach_hang=@per, trang_thai=@status WHERE ma_ctkm=@id
                """, p, tx);
            c.Execute("DELETE FROM KM_THEO_SP WHERE ma_ctkm=@id", new { id }, tx);
            c.Execute("DELETE FROM KM_THEO_DH WHERE ma_ctkm=@id", new { id }, tx);
            c.Execute("DELETE FROM KM_THEO_VOUCHER WHERE ma_ctkm=@id", new { id }, tx);
        }

        foreach (var sp in spRows)
            c.Execute("INSERT INTO KM_THEO_SP (ma_ctkm, ma_san_pham, phan_tram_giam) VALUES (@id, @product, @pct)", new { id, product = sp.ProductId, pct = sp.Pct }, tx);
        foreach (var dh in dhRows)
            c.Execute("INSERT INTO KM_THEO_DH (ma_ctkm, muc_tien_don_hang, phan_tram_giam) VALUES (@id, @threshold, @pct)", new { id, threshold = dh.Threshold, pct = dh.Pct }, tx);
        foreach (var vc in vcRows)
            c.Execute("INSERT INTO KM_THEO_VOUCHER (ma_ctkm, ma_voucher, phan_tram_giam) VALUES (@id, @voucher, @pct)", new { id, voucher = vc.Code, pct = vc.Pct }, tx);
        return $"Đã lưu chương trình khuyến mãi \"{name}\".";
    }

    // Chặn CTKM 'hoat_dong' khi start – end trùng 2 chương trình đang chạy hoặc trùng sản phẩm của chương trình chạy cùng lúc; FOR UPDATE để hai lần lưu song song không cùng lọt.
    static void EnsurePromotionSlot(MySqlConnection c, MySqlTransaction tx, int id, DateTime start, DateTime end, List<int> productIds)
    {
        var others = c.Query<(int Id, string Name, DateTime Start, DateTime End)>("""
            SELECT ma_ctkm, ten_ctkm, ngay_bat_dau, ngay_ket_thuc FROM CTKM
            WHERE trang_thai = 'hoat_dong' AND ma_ctkm <> @id AND ngay_bat_dau <= @end AND ngay_ket_thuc >= @start
            ORDER BY ngay_bat_dau FOR UPDATE
            """, new { id, start, end }, tx).ToList();
        // Số chương trình chạy cùng lúc chỉ tăng tại ngày bắt đầu của một chương trình, nên chỉ cần đếm tại các mốc đó.
        foreach (var at in others.Select(o => o.Start < start ? start : o.Start).Append(start).Distinct())
        {
            var running = others.Where(o => o.Start <= at && o.End >= at).ToList();
            if (running.Count >= MaxConcurrentPromotions)
                throw new UserError($"Chỉ được tối đa {MaxConcurrentPromotions} chương trình khuyến mãi diễn ra cùng lúc. Ngày {at:dd/MM/yyyy HH:mm} đã có: "
                    + string.Join(", ", running.Select(o => $"\"{o.Name}\" ({o.Start:dd/MM/yyyy} – {o.End:dd/MM/yyyy})"))
                    + ". Hãy đổi thời gian áp dụng, ngừng bớt chương trình hoặc lưu ở trạng thái Ngừng.");
        }
        if (productIds.Count == 0 || others.Count == 0) return;
        var clash = c.Query<(string Product, string Program)>("""
            SELECT sp.ten_san_pham, ct.ten_ctkm FROM KM_THEO_SP k
            JOIN CTKM ct ON ct.ma_ctkm = k.ma_ctkm JOIN SAN_PHAM sp ON sp.ma_san_pham = k.ma_san_pham
            WHERE k.ma_ctkm IN @ids AND k.ma_san_pham IN @productIds ORDER BY sp.ten_san_pham LIMIT 1
            """, new { ids = others.Select(o => o.Id).ToList(), productIds }, tx).ToList();
        if (clash.Count > 0)
            throw new UserError($"Sản phẩm \"{clash[0].Product}\" đã được giảm giá trong chương trình \"{clash[0].Program}\" diễn ra cùng thời gian; mỗi sản phẩm chỉ thuộc một chương trình đang chạy.");
    }

    // Thêm/sửa chiến dịch thông báo trong CHIEN_DICH_THONG_BAO (kênh email / sms / app, nhóm khách, khuyến mãi gắn kèm).
    string SaveCampaign(MySqlConnection c, MySqlTransaction tx, int id, Form f, Ctx me)
    {
        string title = f.S("tieu_de"), content = f.S("noi_dung"), channel = f.S("kenh_gui"), status = f.S("trang_thai") == "da_gui" ? "da_gui" : "nhap";
        if (title.Length == 0 || content.Length == 0) throw new UserError("Vui lòng nhập tiêu đề và nội dung.");
        if (channel is not ("email" or "sms" or "app")) throw new UserError("Vui lòng chọn kênh gửi.");
        var p = new { title, content, channel, ctkm = f.NI("ma_ctkm"), group = f.NI("ma_nhom_kh"), status, emp = me.EmployeeId, id };
        if (id == 0)
            c.Execute("""
                INSERT INTO CHIEN_DICH_THONG_BAO (tieu_de, noi_dung, kenh_gui, ma_ctkm, ma_nhom_kh, thoi_gian_gui, trang_thai, ma_nhan_vien)
                VALUES (@title, @content, @channel, @ctkm, @group, IF(@status = 'da_gui', NOW(), NULL), @status, @emp)
                """, p, tx);
        else
            c.Execute("""
                UPDATE CHIEN_DICH_THONG_BAO SET tieu_de=@title, noi_dung=@content, kenh_gui=@channel, ma_ctkm=@ctkm, ma_nhom_kh=@group,
                       thoi_gian_gui = IF(@status = 'da_gui', IFNULL(thoi_gian_gui, NOW()), NULL), trang_thai=@status WHERE ma_chien_dich=@id
                """, p, tx);
        return $"Đã lưu chiến dịch \"{title}\".";
    }

    // Thêm/sửa khảo sát KHAO_SAT cùng câu hỏi CAU_HOI_KHAO_SAT và lựa chọn LUA_CHON_CAU_HOI (giữ nguyên câu hỏi nếu đã có người trả lời); tạo mới có thể gửi ngay cho khách qua SendSurvey().
    string SaveSurvey(MySqlConnection c, MySqlTransaction tx, int id, Form f, Ctx me)
    {
        string title = f.S("tieu_de"); var start = f.Date("ngay_bat_dau"); var end = f.Date("ngay_ket_thuc");
        string status = f.S("trang_thai"); if (status is not ("nhap" or "da_gui" or "da_dong")) status = "nhap";
        if (title.Length == 0) throw new UserError("Vui lòng nhập tiêu đề khảo sát.");
        if (start == null || end == null) throw new UserError("Vui lòng nhập thời gian khảo sát.");
        if (end <= start) throw new UserError("Ngày kết thúc phải sau ngày bắt đầu.");

        var texts = f.All("q_noi_dung"); var types = f.All("q_loai"); var opts = f.All("q_lua_chon"); var req = f.Many("q_bat_buoc");
        var questions = new List<(string Text, string Type, bool Required, string[] Options)>();
        for (int i = 0; i < texts.Length; i++)
        {
            if (texts[i].Length == 0) continue;
            string type = i < types.Length ? types[i] : "van_ban";
            if (type is not ("mot_lua_chon" or "nhieu_lua_chon" or "thang_diem" or "van_ban")) type = "van_ban";
            var o = (i < opts.Length ? opts[i] : "").Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
            if (type == "thang_diem" && o.Length == 0) o = ["1", "2", "3", "4", "5"];
            if (type is "mot_lua_chon" or "nhieu_lua_chon" && o.Length < 2) throw new UserError($"Câu hỏi \"{texts[i]}\" cần ít nhất 2 lựa chọn (mỗi dòng một lựa chọn).");
            questions.Add((texts[i], type, req.Contains(i.ToString()), type == "van_ban" ? [] : o));
        }
        if (id == 0 && questions.Count == 0) throw new UserError("Khảo sát cần có ít nhất một câu hỏi.");

        var p = new { title, desc = f.N("mo_ta"), start, end, status, emp = me.EmployeeId, id };
        bool replaceQuestions = true, isNew = id == 0;
        if (id == 0)
            id = c.ExecuteScalar<int>("""
                INSERT INTO KHAO_SAT (tieu_de, mo_ta, ngay_bat_dau, ngay_ket_thuc, trang_thai, ma_nhan_vien, ngay_tao) VALUES (@title, @desc, @start, @end, @status, @emp, NOW());
                SELECT LAST_INSERT_ID();
                """, p, tx);
        else
        {
            c.Execute("UPDATE KHAO_SAT SET tieu_de=@title, mo_ta=@desc, ngay_bat_dau=@start, ngay_ket_thuc=@end, trang_thai=@status WHERE ma_khao_sat=@id", p, tx);
            replaceQuestions = c.ExecuteScalar<int>("SELECT COUNT(*) FROM TRA_LOI_KHAO_SAT WHERE ma_khao_sat=@id", new { id }, tx) == 0 && questions.Count > 0;
            if (replaceQuestions)
            {
                c.Execute("DELETE FROM LUA_CHON_CAU_HOI WHERE ma_cau_hoi IN (SELECT ma_cau_hoi FROM CAU_HOI_KHAO_SAT WHERE ma_khao_sat=@id)", new { id }, tx);
                c.Execute("DELETE FROM CAU_HOI_KHAO_SAT WHERE ma_khao_sat=@id", new { id }, tx);
            }
        }
        if (replaceQuestions)
            for (int i = 0; i < questions.Count; i++)
            {
                var q = questions[i];
                int qid = c.ExecuteScalar<int>("""
                    INSERT INTO CAU_HOI_KHAO_SAT (ma_khao_sat, noi_dung, loai_cau_hoi, bat_buoc, thu_tu) VALUES (@id, @text, @type, @required, @order);
                    SELECT LAST_INSERT_ID();
                    """, new { id, text = q.Text, type = q.Type, required = q.Required, order = i + 1 }, tx);
                foreach (var o in q.Options)
                    c.Execute("INSERT INTO LUA_CHON_CAU_HOI (ma_cau_hoi, noi_dung) VALUES (@qid, @o)", new { qid, o }, tx);
            }
        string saved = $"Đã lưu khảo sát \"{title}\"" + (replaceQuestions ? $" ({questions.Count} câu hỏi)." : ". Khảo sát đã có người trả lời nên giữ nguyên câu hỏi.");
        // Tạo mới có chọn "Gửi ngay khi lưu": gửi luôn qua SendSurvey() trong cùng giao dịch.
        return isNew && f.S("gui_ngay") == "co" ? saved + " " + SendSurvey(c, tx, id, f) : saved;
    }

    // Gửi khảo sát: tính lại nhóm qua RefreshGroup(), thêm KHAO_SAT_KHACH_HANG cho khách có tài khoản hoạt động (tất cả hoặc trong nhóm), ghi KHAO_SAT_GUI để khách vào nhóm sau vẫn nhận khi còn hạn, chuyển da_gui.
    string SendSurvey(MySqlConnection c, MySqlTransaction tx, int id, Form f)
    {
        var s = One(c, "SELECT trang_thai FROM KHAO_SAT WHERE ma_khao_sat=@id", new { id }, tx) ?? throw new UserError("Không tìm thấy khảo sát.");
        if (S(s, "trang_thai") == "da_dong") throw new UserError("Khảo sát đã đóng, không gửi thêm được.");
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM CAU_HOI_KHAO_SAT WHERE ma_khao_sat=@id", new { id }, tx) == 0) throw new UserError("Khảo sát chưa có câu hỏi.");
        int? group = f.NI("ma_nhom_kh");
        if (group is int g) RefreshGroup(c, tx, g);
        int n = c.Execute("""
            INSERT IGNORE INTO KHAO_SAT_KHACH_HANG (ma_khao_sat, ma_khach_hang, ngay_gui, trang_thai)
            SELECT @id, kh.ma_khach_hang, NOW(), 'chua_lam' FROM KHACH_HANG kh
            JOIN TAI_KHOAN tk ON tk.ma_tai_khoan = kh.ma_tai_khoan AND tk.trang_thai = 'hoat_dong'
            WHERE kh.da_xoa = 0 AND (@group IS NULL OR kh.ma_khach_hang IN (SELECT x.ma_khach_hang FROM KHACH_HANG_NHOM_KH x WHERE x.ma_nhom_kh = @group))
            """, new { id, group }, tx);
        c.Execute("UPDATE KHAO_SAT SET trang_thai='da_gui' WHERE ma_khao_sat=@id AND trang_thai='nhap'", new { id }, tx);
        // CSDL chưa chạy Migrations/013_khao_sat_gui_theo_nhom.sql (lỗi 1146) thì vẫn gửi như cũ, chỉ không tự gửi cho khách vào nhóm sau.
        try
        {
            c.Execute("""
                INSERT INTO KHAO_SAT_GUI (ma_khao_sat, ma_nhom_kh) SELECT @id, @group FROM DUAL
                WHERE NOT EXISTS (SELECT 1 FROM KHAO_SAT_GUI WHERE ma_khao_sat = @id AND ma_nhom_kh <=> @group)
                """, new { id, group }, tx);
        }
        catch (MySqlException e) when (e.Number == 1146) { }
        return n == 0 ? "Không có khách mới để gửi (các khách đủ điều kiện đều đã nhận khảo sát này)." : $"Đã gửi khảo sát đến {n} khách hàng.";
    }


    // Xóa theo entity (CrudController.Delete): tài khoản, khách (KHACH_HANG.da_xoa), nhân viên, nhà cung cấp, khuyến mãi là xóa mềm để khôi phục được qua Act(); mục khác xóa hẳn hoặc báo lỗi nếu đã có lịch sử.
    public Result Delete(string entity, int id, Ctx me) => Run((c, tx) =>
    {
        switch (entity)
        {
            case "account":
                {
                    var u = c.ExecuteScalar<string>("SELECT ten_dang_nhap FROM TAI_KHOAN WHERE ma_tai_khoan=@id", new { id }, tx) ?? throw new UserError("Không tìm thấy tài khoản.");
                    if (u == me.Username) throw new UserError("Không thể xóa tài khoản đang đăng nhập.");
                    c.Execute("UPDATE TAI_KHOAN SET trang_thai='da_xoa' WHERE ma_tai_khoan=@id", new { id }, tx);
                    return $"Đã xóa tài khoản \"{u}\".";
                }
            case "employee":
                {
                    if (id == me.EmployeeId) throw new UserError("Không thể cho chính mình nghỉ việc.");
                    var name = c.ExecuteScalar<string>("SELECT TRIM(CONCAT(ho_lot, ' ', ten)) FROM NHAN_VIEN WHERE ma_nhan_vien=@id", new { id }, tx) ?? throw new UserError("Không tìm thấy nhân viên.");
                    c.Execute("UPDATE NHAN_VIEN SET trang_thai='nghi_viec' WHERE ma_nhan_vien=@id", new { id }, tx);
                    return $"Nhân viên \"{name}\" đã nghỉ việc.";
                }
            case "customer":
                {
                    var acc = c.ExecuteScalar<int?>("SELECT ma_tai_khoan FROM KHACH_HANG WHERE ma_khach_hang=@id", new { id }, tx);
                    var name = c.ExecuteScalar<string>("SELECT TRIM(CONCAT(ho_lot, ' ', ten)) FROM KHACH_HANG WHERE ma_khach_hang=@id", new { id }, tx) ?? throw new UserError("Không tìm thấy khách hàng.");
                    c.Execute("UPDATE KHACH_HANG SET da_xoa=1 WHERE ma_khach_hang=@id", new { id }, tx);
                    if (acc != null) c.Execute("UPDATE TAI_KHOAN SET trang_thai='da_xoa' WHERE ma_tai_khoan=@acc", new { acc }, tx);
                    return $"Đã xóa khách hàng \"{name}\".";
                }
            case "group":
                {
                    var name = c.ExecuteScalar<string>("SELECT ten_nhom FROM NHOM_KHACH_HANG WHERE ma_nhom_kh=@id", new { id }, tx) ?? throw new UserError("Không tìm thấy nhóm khách hàng.");
                    c.Execute("DELETE FROM KHACH_HANG_NHOM_KH WHERE ma_nhom_kh=@id", new { id }, tx);
                    try { c.Execute("DELETE FROM NHOM_KHACH_HANG WHERE ma_nhom_kh=@id", new { id }, tx); }
                    catch (MySqlException e) when (e.Number == 1451) { throw new UserError("Nhóm đang được dùng trong chiến dịch thông báo nên không xóa được."); }
                    return $"Đã xóa nhóm khách hàng \"{name}\".";
                }
            case "category":
                {
                    var name = c.ExecuteScalar<string>("SELECT ten_loai FROM LOAI_SP WHERE ma_loai=@id", new { id }, tx) ?? throw new UserError("Không tìm thấy loại sản phẩm.");
                    int? archiveId = null;
                    foreach (var product in c.Query<int>("SELECT ma_san_pham FROM SAN_PHAM WHERE ma_loai=@id", new { id }, tx).ToList())
                    {
                        if (ProductHasHistory(c, tx, product))
                        {
                            archiveId ??= ArchivedCategoryId(c, tx);
                            c.Execute("UPDATE SAN_PHAM SET trang_thai='an', ma_loai=@archiveId WHERE ma_san_pham=@product", new { archiveId, product }, tx);
                        }
                        else
                        {
                            c.Execute("DELETE FROM BIEN_THE_SP WHERE ma_san_pham=@product", new { product }, tx);
                            c.Execute("DELETE FROM SAN_PHAM WHERE ma_san_pham=@product", new { product }, tx);
                        }
                    }
                    c.Execute("DELETE FROM LOAI_SP WHERE ma_loai=@id", new { id }, tx);
                    return $"Đã xóa loại \"{name}\".";
                }
            case "product":
                {
                    var name = c.ExecuteScalar<string>("SELECT ten_san_pham FROM SAN_PHAM WHERE ma_san_pham=@id", new { id }, tx) ?? throw new UserError("Không tìm thấy sản phẩm.");
                    try
                    {
                        c.Execute("DELETE FROM BIEN_THE_SP WHERE ma_san_pham=@id", new { id }, tx);
                        c.Execute("DELETE FROM SAN_PHAM WHERE ma_san_pham=@id", new { id }, tx);
                    }
                    catch (MySqlException e) when (e.Number == 1451)
                    {
                        throw new UserError("Sản phẩm đã phát sinh đơn hàng, phiếu nhập, khuyến mãi hoặc phản hồi nên không thể xóa. Hãy chuyển sang trạng thái \"Đang ẩn\".");
                    }
                    return $"Đã xóa sản phẩm \"{name}\".";
                }
            case "variant":
                try { c.Execute("DELETE FROM BIEN_THE_SP WHERE ma_bien_the=@id", new { id }, tx); }
                catch (MySqlException e) when (e.Number == 1451) { throw new UserError("Biến thể đã phát sinh đơn hàng hoặc phiếu nhập nên không thể xóa. Hãy chuyển sang \"Đang ẩn\"."); }
                return "Đã xóa biến thể.";
            case "supplier":
                {
                    var name = c.ExecuteScalar<string>("SELECT ten_ncc FROM NHA_CUNG_CAP WHERE ma_ncc=@id", new { id }, tx) ?? throw new UserError("Không tìm thấy nhà cung cấp.");
                    c.Execute("UPDATE NHA_CUNG_CAP SET trang_thai='ngung_hop_tac' WHERE ma_ncc=@id", new { id }, tx);
                    return $"Nhà cung cấp \"{name}\" đã ngừng hợp tác.";
                }
            case "promotion":
                {
                    var name = c.ExecuteScalar<string>("SELECT ten_ctkm FROM CTKM WHERE ma_ctkm=@id", new { id }, tx) ?? throw new UserError("Không tìm thấy chương trình khuyến mãi.");
                    c.Execute("UPDATE CTKM SET trang_thai='ngung' WHERE ma_ctkm=@id", new { id }, tx);
                    return $"Đã ngừng chương trình \"{name}\".";
                }
            case "campaign":
                {
                    var name = c.ExecuteScalar<string>("SELECT tieu_de FROM CHIEN_DICH_THONG_BAO WHERE ma_chien_dich=@id", new { id }, tx) ?? throw new UserError("Không tìm thấy chiến dịch.");
                    c.Execute("DELETE FROM CHIEN_DICH_THONG_BAO WHERE ma_chien_dich=@id", new { id }, tx);
                    return $"Đã xóa chiến dịch \"{name}\".";
                }
            case "survey":
                {
                    if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM KHAO_SAT_KHACH_HANG WHERE ma_khao_sat=@id", new { id }, tx) > 0)
                        throw new UserError("Khảo sát đã gửi cho khách nên không xóa được. Hãy chuyển sang trạng thái \"Đã đóng\".");
                    var name = c.ExecuteScalar<string>("SELECT tieu_de FROM KHAO_SAT WHERE ma_khao_sat=@id", new { id }, tx) ?? throw new UserError("Không tìm thấy khảo sát.");
                    c.Execute("DELETE FROM LUA_CHON_CAU_HOI WHERE ma_cau_hoi IN (SELECT ma_cau_hoi FROM CAU_HOI_KHAO_SAT WHERE ma_khao_sat=@id)", new { id }, tx);
                    c.Execute("DELETE FROM CAU_HOI_KHAO_SAT WHERE ma_khao_sat=@id", new { id }, tx);
                    try { c.Execute("DELETE FROM KHAO_SAT_GUI WHERE ma_khao_sat=@id", new { id }, tx); } catch (MySqlException e) when (e.Number == 1146) { }
                    c.Execute("DELETE FROM KHAO_SAT WHERE ma_khao_sat=@id", new { id }, tx);
                    return $"Đã xóa khảo sát \"{name}\".";
                }
            case "order":
                throw new UserError("Đơn hàng không xóa được. Hãy dùng trạng thái \"Đã hủy\" (kèm lý do) để hủy đơn.");
            case "import":
                throw new UserError("Phiếu nhập đã cập nhật tồn kho và giá vốn nên không xóa được.");
            default:
                throw new UserError("Không hỗ trợ thao tác này.");
        }
    });


    // Thao tác riêng (gọi từ CrudController.Act): khóa / mở khóa tài khoản (TAI_KHOAN.trang_thai), khôi phục mục đã xóa (tài khoản, khách hàng, nhân viên, nhà cung cấp, khuyến mãi), trả lời phản hồi (TRA_LOI_PHAN_HOI), ẩn / hiện phản hồi, đóng khảo sát.
    public Result Act(string action, int id, Form f, Ctx me) => Run((c, tx) =>
    {
        switch (action)
        {
            case "lock_customer":
                {
                    var acc = One(c, "SELECT tk.ma_tai_khoan, tk.ten_dang_nhap, tk.trang_thai FROM KHACH_HANG kh JOIN TAI_KHOAN tk ON tk.ma_tai_khoan = kh.ma_tai_khoan WHERE kh.ma_khach_hang=@id", new { id }, tx)
                        ?? throw new UserError("Khách hàng này chưa có tài khoản đăng nhập nên không thể khóa.");
                    string now = S(acc, "trang_thai") == "hoat_dong" ? "bi_khoa" : "hoat_dong";
                    c.Execute("UPDATE TAI_KHOAN SET trang_thai=@now WHERE ma_tai_khoan=@a", new { now, a = int.Parse(S(acc, "ma_tai_khoan")) }, tx);
                    return $"Đã {(now == "bi_khoa" ? "khóa" : "mở khóa")} tài khoản \"{S(acc, "ten_dang_nhap")}\".";
                }
            case "restore_customer":
                {
                    var name = c.ExecuteScalar<string>("SELECT TRIM(CONCAT(ho_lot, ' ', ten)) FROM KHACH_HANG WHERE ma_khach_hang=@id AND da_xoa=1", new { id }, tx)
                        ?? throw new UserError("Không tìm thấy khách hàng đã xóa.");
                    c.Execute("UPDATE KHACH_HANG SET da_xoa=0 WHERE ma_khach_hang=@id", new { id }, tx);
                    c.Execute("UPDATE TAI_KHOAN tk JOIN KHACH_HANG kh ON kh.ma_tai_khoan = tk.ma_tai_khoan SET tk.trang_thai='hoat_dong' WHERE kh.ma_khach_hang=@id AND tk.trang_thai='da_xoa'", new { id }, tx);
                    return $"Đã khôi phục khách hàng \"{name}\".";
                }
            case "lock_account":
                {
                    ManagerOnly(me);
                    var acc = One(c, "SELECT ten_dang_nhap, trang_thai FROM TAI_KHOAN WHERE ma_tai_khoan=@id", new { id }, tx) ?? throw new UserError("Không tìm thấy tài khoản.");
                    if (S(acc, "ten_dang_nhap") == me.Username) throw new UserError("Không thể khóa tài khoản đang đăng nhập.");
                    if (S(acc, "trang_thai") == "da_xoa") throw new UserError("Tài khoản đã xóa, hãy khôi phục trước.");
                    string now = S(acc, "trang_thai") == "hoat_dong" ? "bi_khoa" : "hoat_dong";
                    c.Execute("UPDATE TAI_KHOAN SET trang_thai=@now WHERE ma_tai_khoan=@id", new { now, id }, tx);
                    return $"Đã {(now == "bi_khoa" ? "khóa" : "mở khóa")} tài khoản \"{S(acc, "ten_dang_nhap")}\".";
                }
            case "restore_account":
                {
                    ManagerOnly(me);
                    var u = c.ExecuteScalar<string>("SELECT ten_dang_nhap FROM TAI_KHOAN WHERE ma_tai_khoan=@id AND trang_thai='da_xoa'", new { id }, tx)
                        ?? throw new UserError("Không tìm thấy tài khoản đã xóa.");
                    c.Execute("UPDATE TAI_KHOAN SET trang_thai='hoat_dong' WHERE ma_tai_khoan=@id", new { id }, tx);
                    // Tài khoản nhân viên cũ có thể chưa có hồ sơ; bổ sung để đăng nhập được, giữ nguyên hồ sơ và trạng thái nghỉ việc nếu đã có.
                    c.Execute("""
                        INSERT INTO NHAN_VIEN (ma_tai_khoan, ho_lot, ten, luong_co_ban, trang_thai)
                        SELECT tk.ma_tai_khoan, '', LEFT(tk.ten_dang_nhap, 30), 0, 'dang_lam'
                        FROM TAI_KHOAN tk JOIN VAI_TRO vt ON vt.ma_vai_tro = tk.ma_vai_tro
                        WHERE tk.ma_tai_khoan=@id AND vt.ten_vai_tro <> 'Khách hàng'
                          AND NOT EXISTS (SELECT 1 FROM NHAN_VIEN nv WHERE nv.ma_tai_khoan=tk.ma_tai_khoan)
                        """, new { id }, tx);
                    c.Execute("UPDATE KHACH_HANG SET da_xoa=0 WHERE ma_tai_khoan=@id", new { id }, tx);
                    return $"Đã khôi phục tài khoản \"{u}\".";
                }
            case "restore_employee":
                {
                    ManagerOnly(me);
                    var name = c.ExecuteScalar<string>("SELECT CONCAT(ho_lot, ' ', ten) FROM NHAN_VIEN WHERE ma_nhan_vien=@id AND trang_thai='nghi_viec'", new { id }, tx)
                        ?? throw new UserError("Không tìm thấy nhân viên đã nghỉ việc.");
                    c.Execute("UPDATE NHAN_VIEN SET trang_thai='dang_lam' WHERE ma_nhan_vien=@id", new { id }, tx);
                    return $"Nhân viên \"{name}\" đã quay lại làm việc.";
                }
            case "restore_supplier":
                {
                    var name = c.ExecuteScalar<string>("SELECT ten_ncc FROM NHA_CUNG_CAP WHERE ma_ncc=@id AND trang_thai='ngung_hop_tac'", new { id }, tx)
                        ?? throw new UserError("Không tìm thấy nhà cung cấp đã ngừng hợp tác.");
                    c.Execute("UPDATE NHA_CUNG_CAP SET trang_thai='hop_tac' WHERE ma_ncc=@id", new { id }, tx);
                    return $"Nhà cung cấp \"{name}\" đã hợp tác trở lại.";
                }
            case "restore_promotion":
                {
                    var name = c.ExecuteScalar<string>("SELECT ten_ctkm FROM CTKM WHERE ma_ctkm=@id AND trang_thai='ngung'", new { id }, tx)
                        ?? throw new UserError("Không tìm thấy chương trình đã ngừng.");
                    var range = c.QuerySingle<(DateTime Start, DateTime End)>("SELECT ngay_bat_dau, ngay_ket_thuc FROM CTKM WHERE ma_ctkm=@id", new { id }, tx);
                    EnsurePromotionSlot(c, tx, id, range.Start, range.End,
                        c.Query<int>("SELECT ma_san_pham FROM KM_THEO_SP WHERE ma_ctkm=@id", new { id }, tx).ToList());
                    c.Execute("UPDATE CTKM SET trang_thai='hoat_dong' WHERE ma_ctkm=@id", new { id }, tx);
                    return $"Chương trình \"{name}\" đã hoạt động trở lại.";
                }
            case "feedback_reply":
                {
                    string text = f.S("noi_dung");
                    if (text.Length == 0) throw new UserError("Vui lòng nhập nội dung trả lời.");
                    if (text.Length > 1000) throw new UserError("Nội dung trả lời tối đa 1000 ký tự.");
                    if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM PHAN_HOI WHERE ma_phan_hoi=@id", new { id }, tx) == 0) throw new UserError("Không tìm thấy phản hồi.");
                    c.Execute("INSERT INTO TRA_LOI_PHAN_HOI (ma_phan_hoi, ma_nhan_vien, noi_dung, ngay_tra_loi) VALUES (@id, @emp, @text, NOW())", new { id, emp = me.EmployeeId, text }, tx);
                    c.Execute("UPDATE PHAN_HOI SET trang_thai='da_tra_loi' WHERE ma_phan_hoi=@id", new { id }, tx);
                    return "Đã gửi câu trả lời cho khách hàng.";
                }
            case "feedback_toggle":
                {
                    c.Execute("UPDATE PHAN_HOI SET an_hien = IF(an_hien = 1, 0, 1) WHERE ma_phan_hoi=@id", new { id }, tx);
                    return "Đã đổi trạng thái hiển thị của phản hồi.";
                }
            case "survey_close":
                {
                    c.Execute("UPDATE KHAO_SAT SET trang_thai='da_dong' WHERE ma_khao_sat=@id", new { id }, tx);
                    return "Đã đóng khảo sát.";
                }
            default:
                throw new UserError("Không hỗ trợ thao tác này.");
        }
    });


    // Tiêu đề 9 cột A–I của file Excel sản phẩm, trùng thứ tự với ProductsController.ExportExcel(); nhập file phải có đủ đúng thứ tự này để tránh đọc lệch cột.
    public static readonly string[] ImportHeads = ["Tên sản phẩm", "Loại sản phẩm", "Đơn vị tính", "Mô tả", "Kích cỡ", "Màu sắc", "Giá bán", "Giá vốn", "Tồn kho"];

    // Nhập sản phẩm từ file .xlsx (cùng mẫu nút "Xuất Excel", cột A–I): thêm SAN_PHAM theo tên, thêm hoặc cập nhật BIEN_THE_SP theo kích cỡ + màu, ô Giá vốn / Tồn kho trống thì giữ số cũ; có dòng lỗi thì không ghi gì và báo các dòng đó.
    public Result ImportProducts(Stream file) => Run((c, tx) =>
    {
        ClosedXML.Excel.IXLWorksheet sheet;
        try { sheet = new ClosedXML.Excel.XLWorkbook(file).Worksheets.First(); }
        catch (Exception) { throw new UserError("Không đọc được file. Vui lòng chọn đúng file Excel (.xlsx)."); }
        if (Enumerable.Range(0, ImportHeads.Length).Any(i => !string.Equals(sheet.Cell(1, i + 1).GetString().Trim(), ImportHeads[i], StringComparison.OrdinalIgnoreCase)))
            throw new UserError("File không đúng mẫu: dòng đầu phải là tiêu đề các cột (Tên sản phẩm, Loại sản phẩm, Đơn vị tính, Mô tả, Kích cỡ, Màu sắc, Giá bán, Giá vốn, Tồn kho). Hãy bấm \"Xuất Excel\" để lấy file mẫu.");

        var categories = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in c.Query("SELECT ma_loai, ten_loai FROM LOAI_SP", transaction: tx)) categories.TryAdd((string)r.ten_loai, (int)r.ma_loai);
        var products = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in c.Query("SELECT ma_san_pham, ten_san_pham FROM SAN_PHAM ORDER BY ma_san_pham", transaction: tx)) products.TryAdd((string)r.ten_san_pham, (int)r.ma_san_pham);
        var variants = new Dictionary<(int, string, string), int>();
        foreach (var r in c.Query("SELECT ma_bien_the, ma_san_pham, kich_co, mau_sac FROM BIEN_THE_SP ORDER BY ma_bien_the", transaction: tx))
            variants.TryAdd(((int)r.ma_san_pham, (((string?)r.kich_co) ?? "").ToLowerInvariant(), (((string?)r.mau_sac) ?? "").ToLowerInvariant()), (int)r.ma_bien_the);

        var errors = new List<string>();
        int addedProducts = 0, addedVariants = 0, updatedVariants = 0;
        var seen = new HashSet<(string, string, string)>();
        for (int row = 2; row <= sheet.LastRowUsed()?.RowNumber(); row++)
        {
            string Cell(int col) => sheet.Cell(row, col).GetString().Trim();
            string name = Cell(1), cat = Cell(2), unit = Cell(3), desc = Cell(4), size = Cell(5), color = Cell(6), priceText = Cell(7), costText = Cell(8), stockText = Cell(9);
            if (name + cat + unit + desc + size + color + priceText + costText + stockText == "") continue;
            if (name == "") { errors.Add($"Dòng {row}: thiếu tên sản phẩm."); continue; }
            if (!categories.TryGetValue(cat, out int catId)) { errors.Add($"Dòng {row}: loại sản phẩm \"{cat}\" không có trong hệ thống."); continue; }
            bool isNew = !products.TryGetValue(name, out int productId);
            if (isNew && unit == "") { errors.Add($"Dòng {row}: sản phẩm mới cần có đơn vị tính."); continue; }

            bool hasVariant = size + color + priceText + costText + stockText != "";
            decimal price = 0, cost = 0; int stock = 0;
            if (hasVariant)
            {
                if (!decimal.TryParse(priceText, NumberStyles.Number, CultureInfo.InvariantCulture, out price) && !decimal.TryParse(priceText, NumberStyles.Number, new CultureInfo("vi-VN"), out price) || price <= 0)
                { errors.Add($"Dòng {row}: giá bán phải là số lớn hơn 0."); continue; }
                if (costText != "" && (!decimal.TryParse(costText, NumberStyles.Number, CultureInfo.InvariantCulture, out cost) && !decimal.TryParse(costText, NumberStyles.Number, new CultureInfo("vi-VN"), out cost) || cost < 0))
                { errors.Add($"Dòng {row}: giá vốn không hợp lệ."); continue; }
                if (stockText != "" && (!int.TryParse(stockText, NumberStyles.Number, CultureInfo.InvariantCulture, out stock) || stock < 0))
                { errors.Add($"Dòng {row}: tồn kho phải là số nguyên không âm."); continue; }
                if (!seen.Add((name.ToLowerInvariant(), size.ToLowerInvariant(), color.ToLowerInvariant()))) { errors.Add($"Dòng {row}: trùng biến thể (cùng sản phẩm, kích cỡ, màu) với một dòng phía trên."); continue; }
            }
            if (errors.Count > 0) continue;

            if (isNew)
            {
                productId = c.ExecuteScalar<int>("INSERT INTO SAN_PHAM (ma_loai, ten_san_pham, don_vi_tinh, mo_ta, trang_thai) VALUES (@catId, @name, @unit, @desc, 'hien'); SELECT LAST_INSERT_ID();",
                    new { catId, name, unit, desc = desc.NullIfEmpty() }, tx);
                products[name] = productId;
                addedProducts++;
            }
            if (!hasVariant) continue;
            if (variants.TryGetValue((productId, size.ToLowerInvariant(), color.ToLowerInvariant()), out int variantId))
            {
                c.Execute("UPDATE BIEN_THE_SP SET gia_ban=@price, gia_von=COALESCE(@cost, gia_von), so_luong_ton=COALESCE(@stock, so_luong_ton) WHERE ma_bien_the=@variantId",
                    new { price, cost = costText == "" ? (decimal?)null : cost, stock = stockText == "" ? (int?)null : stock, variantId }, tx);
                updatedVariants++;
            }
            else
            {
                c.Execute("INSERT INTO BIEN_THE_SP (ma_san_pham, kich_co, mau_sac, gia_ban, gia_von, so_luong_ton, trang_thai) VALUES (@productId, @size, @color, @price, @cost, @stock, 'hien')",
                    new { productId, size = size.NullIfEmpty(), color = color.NullIfEmpty(), price, cost, stock }, tx);
                addedVariants++;
            }
        }
        if (errors.Count > 0)
            throw new UserError("Không nhập được, vui lòng sửa file rồi thử lại. " + string.Join(" ", errors.Take(5)) + (errors.Count > 5 ? $" (và {errors.Count - 5} lỗi khác)" : ""));
        if (addedProducts + addedVariants + updatedVariants == 0) throw new UserError("File không có dòng dữ liệu nào để nhập.");
        return $"Đã nhập từ Excel: thêm {addedProducts} sản phẩm, thêm {addedVariants} biến thể, cập nhật {updatedVariants} biến thể.";
    });

    // Báo cho web khách hàng nạp lại danh mục sản phẩm ngay (thay vì chờ tối đa 10 phút của CatalogCache): ghi lại file dấu trong thư mục Uploads mà hai web dùng chung. Gọi từ Run() sau khi ghi thành công.
    void TouchCatalogStamp()
    {
        try
        {
            Directory.CreateDirectory(_uploadsDir);
            File.WriteAllText(Path.Combine(_uploadsDir, SportShop.CustomerWeb.Services.CatalogCache.StampFile), DateTime.UtcNow.ToString("O"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // Chạy thao tác ghi trong một transaction MySQL; lỗi nghiệp vụ (UserError) hoặc lỗi MySQL được đổi thành Result(false, thông báo).
    Result Run(Func<MySqlConnection, MySqlTransaction, string> work)
    {
        try
        {
            using var conn = new MySqlConnection(_cs);
            conn.Open();
            using var tx = conn.BeginTransaction();
            try { var msg = work(conn, tx); tx.Commit(); _cache.Clear(); TouchCatalogStamp(); return new Result(true, msg); }
            catch { tx.Rollback(); throw; }
        }
        catch (UserError e) { return new Result(false, e.Message); }
        catch (MySqlException e) { return new Result(false, Friendly(e)); }
    }

    // Sản phẩm đã có trong đơn, hóa đơn hoặc phiếu nhập chưa.
    static bool ProductHasHistory(MySqlConnection c, MySqlTransaction tx, int product) => c.ExecuteScalar<int>("""
        SELECT (SELECT COUNT(*) FROM CHI_TIET_DON_HANG x JOIN BIEN_THE_SP b ON b.ma_bien_the = x.ma_bien_the WHERE b.ma_san_pham = @product)
             + (SELECT COUNT(*) FROM CHI_TIET_HOA_DON x JOIN BIEN_THE_SP b ON b.ma_bien_the = x.ma_bien_the WHERE b.ma_san_pham = @product)
             + (SELECT COUNT(*) FROM CHI_TIET_PHIEU_NHAP_HANG x JOIN BIEN_THE_SP b ON b.ma_bien_the = x.ma_bien_the WHERE b.ma_san_pham = @product)
             + (SELECT COUNT(*) FROM KM_THEO_SP WHERE ma_san_pham = @product)
             + (SELECT COUNT(*) FROM PHAN_HOI WHERE ma_san_pham = @product)
        """, new { product }, tx) > 0;

    // Lấy hoặc tạo loại lưu trữ Catalog.ArchivedCategory trong LOAI_SP.
    static int ArchivedCategoryId(MySqlConnection c, MySqlTransaction tx)
    {
        var id = c.ExecuteScalar<int?>("SELECT ma_loai FROM LOAI_SP WHERE ten_loai=@name", new { name = Catalog.ArchivedCategory }, tx);
        return id ?? c.ExecuteScalar<int>("INSERT INTO LOAI_SP (ten_loai) VALUES (@name); SELECT LAST_INSERT_ID();", new { name = Catalog.ArchivedCategory }, tx);
    }
    // Đổi mã lỗi MySQL thành thông báo tiếng Việt. Gọi từ Run().
    static string Friendly(MySqlException e) => e.Number switch
    {
        1062 => "Dữ liệu bị trùng (tên đăng nhập, email, mã voucher hoặc biến thể đã tồn tại).",
        1451 => "Dữ liệu này đang được dùng ở nơi khác nên không thể xóa.",
        1452 => "Dữ liệu liên quan không tồn tại, vui lòng kiểm tra lại các ô đã chọn.",
        1406 => "Có ô nhập quá dài.",
        3819 when e.Message.Contains("CK_BT_TON") => "Số lượng tồn kho không đủ.",
        3819 when e.Message.Contains("CK_KH_GIOITINH") => "Giới tính không hợp lệ.",
        3819 => "Có giá trị nhập không hợp lệ (vi phạm ràng buộc dữ liệu).",
        _ => "Lỗi cơ sở dữ liệu: " + e.Message,
    };

    // Chặn thao tác trên tài khoản / nhân viên của người không phải Quản lý (cùng quy tắc AdminOnly trong CrudController.Allowed()).
    static void ManagerOnly(Ctx me)
    {
        if (!me.IsManager) throw new UserError("Chỉ tài khoản Quản lý mới được thao tác với mục này.");
    }

    // Kiểm tra định dạng email; sai thì báo UserError.
    static void CheckEmail(string email)
    {
        if (!Regex.IsMatch(email, @"^[^\s@]+@[^\s@]+\.[^\s@]+$")) throw new UserError("Email chưa đúng định dạng.");
    }

    // Kiểm tra SĐT 10 số bắt đầu bằng 0; sai thì báo UserError.
    static void CheckPhone(string phone, bool required)
    {
        if (phone.Length == 0) { if (required) throw new UserError("Vui lòng nhập số điện thoại."); return; }
        if (!Regex.IsMatch(phone, @"^0\d{9}$")) throw new UserError("Số điện thoại cần gồm 10 chữ số, bắt đầu bằng 0.");
    }

    // Đọc một dòng từ truy vấn, không có thì trả null.
    static IDictionary<string, object?>? One(MySqlConnection c, string sql, object? args = null, MySqlTransaction? tx = null) =>
        c.Query(sql, args, tx).Cast<IDictionary<string, object?>>().FirstOrDefault();

    // Đọc giá trị dạng chuỗi của một cột, null thì trả chuỗi rỗng.
    static string S(IDictionary<string, object?> r, string k) => r[k] is null or DBNull ? "" : Convert.ToString(r[k], CultureInfo.InvariantCulture)!;
    // Đọc giá trị số của một cột dạng chuỗi, null thì trả 0.
    static string Dec(IDictionary<string, object?> r, string k) => r[k] is null or DBNull ? "0" : Convert.ToDecimal(r[k]).ToString("0.##", CultureInfo.InvariantCulture);
}

// Hàm mở rộng cho chuỗi.
static class StringExt
{
    // Đổi chuỗi rỗng thành null trước khi ghi CSDL.
    public static string? NullIfEmpty(this string s) => s.Length == 0 ? null : s;
}

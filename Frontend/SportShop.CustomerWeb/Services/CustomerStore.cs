using System.Security.Cryptography;
using System.Text;
using Dapper;
using MySqlConnector;
using SportShop.CustomerWeb.Models;

namespace SportShop.CustomerWeb.Services;

// Đọc và ghi dữ liệu tài khoản, hồ sơ, phản hồi, khảo sát của khách vào MySQL; dùng chung cho web khách và API.
public class CustomerStore(IConfiguration config)
{
    readonly string _cs = config.GetConnectionString("Default") ?? "";

    // Mở kết nối MySQL qua StoreDatabase.Connection().
    MySqlConnection Open() => StoreDatabase.Connection(_cs);

    // So khớp mật khẩu qua PasswordStorage.Verify().
    static bool SamePassword(string stored, string entered) => PasswordStorage.Verify(stored, entered);


    // Đăng nhập: tìm TAI_KHOAN theo tên đăng nhập hoặc email (JOIN VAI_TRO, KHACH_HANG), so mật khẩu bằng SamePassword(); chỉ nhận tài khoản khách đang hoạt động, rồi gộp đơn mua không đăng nhập bằng số của tài khoản.
    public (int? CustomerId, string? Error) Login(string username, string password)
    {
        using var c = Open();
        var r = c.QueryFirstOrDefault<LoginRow>("""
            SELECT tk.mat_khau AS Password, tk.trang_thai AS AccountStatus, vt.ten_vai_tro AS Role,
                   kh.ma_khach_hang AS CustomerId, kh.da_xoa AS Deleted, tk.so_dien_thoai AS Phone
            FROM TAI_KHOAN tk
            JOIN VAI_TRO vt ON vt.ma_vai_tro = tk.ma_vai_tro
            LEFT JOIN KHACH_HANG kh ON kh.ma_tai_khoan = tk.ma_tai_khoan
            WHERE tk.ten_dang_nhap = @u OR tk.email = @u
            LIMIT 1
            """, new { u = username.Trim() });

        if (r == null || !SamePassword(r.Password, password))
            return (null, "Sai tên đăng nhập hoặc mật khẩu.");
        if (r.AccountStatus != "hoat_dong")
            return (null, "Tài khoản đã bị khóa. Vui lòng liên hệ cửa hàng để được hỗ trợ.");
        if (r.CustomerId == null)
            return (null, "Đây là tài khoản nhân viên, vui lòng đăng nhập ở trang quản trị.");
        if (r.Deleted || r.Role != "Khách hàng")
            return (null, "Tài khoản khách hàng không còn hoạt động.");
        if (!PasswordStorage.IsEncoded(r.Password))
            c.Execute("UPDATE TAI_KHOAN tk JOIN KHACH_HANG kh ON kh.ma_tai_khoan=tk.ma_tai_khoan SET tk.mat_khau=@encoded WHERE kh.ma_khach_hang=@id AND tk.mat_khau=@previous",
                new { encoded = PasswordStorage.Hash(password), id = r.CustomerId.Value, previous = r.Password });
        SyncGuestOrders(c, r.CustomerId.Value, r.Phone);
        return (r.CustomerId, null);
    }

    // Gộp đơn mua không đăng nhập bằng số của tài khoản qua GuestHistory.Sync(); CSDL đang khóa thì bỏ qua, lần đăng nhập sau gộp tiếp.
    static void SyncGuestOrders(MySqlConnection c, int customerId, string? phone)
    {
        try
        {
            if (c.State != System.Data.ConnectionState.Open) c.Open();
            using var tx = c.BeginTransaction();
            GuestHistory.Sync(c, tx, customerId, phone, newAccount: false);
            tx.Commit();
        }
        catch (MySqlException e) when (e.ErrorCode is MySqlErrorCode.LockDeadlock or MySqlErrorCode.LockWaitTimeout) { }
    }

    // Đăng ký: kiểm tra trùng tên đăng nhập / email trong TAI_KHOAN, rồi trong một transaction thêm TAI_KHOAN (vai trò "Khách hàng"), KHACH_HANG và đồng bộ lịch sử mua hàng, địa chỉ của số điện thoại qua GuestHistory.Sync().
    public Dictionary<string, string> Register(string username, string email, string phone, string password)
    {
        username = username.Trim(); email = email.Trim(); phone = phone.Trim();
        var errors = new Dictionary<string, string>();
        using var c = Open();
        c.Open();
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM TAI_KHOAN WHERE ten_dang_nhap = @username", new { username }) > 0)
            errors["username"] = "Tên đăng nhập đã được sử dụng.";
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM TAI_KHOAN WHERE email = @email", new { email }) > 0)
            errors["email"] = "Email đã được sử dụng.";
        if (errors.Count > 0) return errors;

        using var tx = c.BeginTransaction();
        var accountId = c.ExecuteScalar<long>("""
            INSERT INTO TAI_KHOAN (ten_dang_nhap, email, so_dien_thoai, mat_khau, ma_vai_tro, trang_thai)
            VALUES (@username, @email, @phone, @password,
                    (SELECT ma_vai_tro FROM VAI_TRO WHERE ten_vai_tro = 'Khách hàng'), 'hoat_dong');
            SELECT LAST_INSERT_ID();
            """, new { username, email, phone, password = PasswordStorage.Hash(password) }, tx);
        // Số điện thoại đã từng mua hàng (web, tại quầy): gắn tài khoản mới vào hồ sơ khách đó; các hồ sơ còn lại cùng số, kể cả thiết bị app, được gộp bằng GuestHistory.Sync().
        string device = GuestHistory.DeviceSql(c, tx);
        var guest = c.QueryFirstOrDefault<GuestRow>($"""
            SELECT kh.ma_khach_hang AS Id, kh.ho_lot AS LastName, kh.ten AS FirstName FROM KHACH_HANG kh
            WHERE kh.ma_tai_khoan IS NULL AND kh.da_xoa = 0 AND kh.so_dien_thoai = @phone AND {device} = 0 ORDER BY kh.ma_khach_hang LIMIT 1 FOR UPDATE
            """, new { phone }, tx);
        if (guest != null)
        {
            bool unnamed = guest.LastName == "Khách" && guest.FirstName == "Vãng lai";
            c.Execute("UPDATE KHACH_HANG SET ma_tai_khoan = @accountId, ho_lot = @last, ten = @first WHERE ma_khach_hang = @id AND ma_tai_khoan IS NULL",
                new { accountId, id = guest.Id, last = unnamed ? "" : guest.LastName, first = unnamed ? username : guest.FirstName }, tx);
        }
        else
            c.Execute("""
                INSERT INTO KHACH_HANG (ma_tai_khoan, ho_lot, ten, so_dien_thoai) VALUES (@accountId, '', @username, @phone)
                """, new { accountId, username, phone }, tx);
        int customerId = c.ExecuteScalar<int>("SELECT ma_khach_hang FROM KHACH_HANG WHERE ma_tai_khoan = @accountId", new { accountId }, tx);
        GuestHistory.Sync(c, tx, customerId, phone, newAccount: true);
        // Hồ sơ mới lấy tên người nhận của lịch sử vừa đồng bộ thay cho tên đăng nhập.
        if (guest == null && c.ExecuteScalar<string?>("SELECT ten_nguoi_nhan FROM SO_DIA_CHI WHERE ma_khach_hang = @customerId AND la_mac_dinh = 1 LIMIT 1", new { customerId }, tx) is string receiver)
        {
            var (last, first) = GuestStore.SplitName(receiver);
            c.Execute("UPDATE KHACH_HANG SET ho_lot = @last, ten = @first WHERE ma_khach_hang = @customerId", new { last, first, customerId }, tx);
        }
        tx.Commit();
        return errors;
    }

    // Hồ sơ khách chưa có tài khoản tìm theo số điện thoại lúc đăng ký.
    sealed class GuestRow
    {
        public int Id { get; set; }
        public string LastName { get; set; } = "";
        public string FirstName { get; set; } = "";
    }


    CustomerProfile? _current;
    // Kiểm tra trạng thái tài khoản/vai trò và xóa mềm tại DB trước khi dùng lại Session web.
    public bool IsActiveCustomer(int customerId)
    {
        using var c = Open();
        return c.ExecuteScalar<int>("""
            SELECT COUNT(*) FROM KHACH_HANG kh JOIN TAI_KHOAN tk ON tk.ma_tai_khoan=kh.ma_tai_khoan
            JOIN VAI_TRO vt ON vt.ma_vai_tro=tk.ma_vai_tro
            WHERE kh.ma_khach_hang=@customerId AND kh.da_xoa=0 AND tk.trang_thai='hoat_dong' AND vt.ten_vai_tro='Khách hàng'
            """, new { customerId }) == 1;
    }
    // Hồ sơ khách đang đăng nhập theo customer_id trong Session (gọi GetProfile(), giữ lại trong request).
    public CustomerProfile? Current(ISession session)
    {
        var id = session.GetInt32("customer_id");
        return id == null ? null : _current ??= GetProfile(id.Value);
    }

    // Đọc hồ sơ khách từ KHACH_HANG + TAI_KHOAN: họ tên, email, SĐT, hạng thành viên (MemberTier), điểm và số đơn trong DON_HANG.
    public CustomerProfile? GetProfile(int customerId)
    {
        using var c = Open();
        var r = c.QueryFirstOrDefault<ProfileRow>("""
            SELECT kh.ho_lot AS LastName, kh.ten AS FirstName, tk.ten_dang_nhap AS Username, tk.email AS Email,
                   COALESCE(kh.so_dien_thoai, tk.so_dien_thoai) AS Phone, kh.ngay_sinh AS Birth, kh.gioi_tinh AS Gender,
                   kh.hang_thanh_vien AS Tier, kh.tong_chi_tieu AS Spent, kh.diem_tich_luy AS Points,
                   (SELECT COUNT(*) FROM DON_HANG d WHERE d.ma_khach_hang = kh.ma_khach_hang) AS Orders
            FROM KHACH_HANG kh LEFT JOIN TAI_KHOAN tk ON tk.ma_tai_khoan = kh.ma_tai_khoan
            WHERE kh.ma_khach_hang = @customerId
            """, new { customerId });
        if (r == null) return null;

        string full = $"{r.LastName} {r.FirstName}".Trim();
        var words = full.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string initials = words.Length == 0 ? "?" : (words.Length == 1 ? words[0][..1] : words[0][..1] + words[^1][..1]).ToUpper();
        string tier = MemberTier.Label(MemberTier.Effective(r.Tier, r.Spent));
        return new CustomerProfile(full, initials, r.Username ?? "", r.Email ?? "", r.Phone ?? "",
            r.Birth?.ToString("yyyy-MM-dd") ?? "", r.Gender ?? "", tier, (int)r.Orders, r.Points);
    }

    // Lấy toàn bộ sở thích (SO_THICH) và các sở thích khách đã chọn (KHACH_HANG_SO_THICH).
    public (List<string> All, HashSet<string> Selected) Interests(int customerId)
    {
        using var c = Open();
        var all = c.Query<string>("SELECT ten_so_thich FROM SO_THICH ORDER BY ma_so_thich").ToList();
        var mine = c.Query<string>("""
            SELECT st.ten_so_thich FROM KHACH_HANG_SO_THICH x JOIN SO_THICH st ON st.ma_so_thich = x.ma_so_thich
            WHERE x.ma_khach_hang = @customerId
            """, new { customerId }).ToHashSet();
        return (all, mine);
    }

    // Cập nhật hồ sơ: kiểm tra email trùng, rồi trong transaction cập nhật KHACH_HANG, TAI_KHOAN và ghi lại KHACH_HANG_SO_THICH.
    public string? UpdateProfile(int customerId, string fullName, string email, string phone, DateTime? birth, string gender, IEnumerable<string> interests)
    {
        var words = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return "Vui lòng nhập họ và tên.";
        if (words[^1].Length > 30 || string.Join(' ', words[..^1]).Length > 70) return "Họ hoặc tên quá dài.";
        var requestedInterests = interests.Distinct().ToArray();
        var validInterests = Interests(customerId).All;
        if (requestedInterests.Any(i => !validInterests.Contains(i))) return "Sở thích không hợp lệ.";
        string first = words[^1], last = string.Join(' ', words[..^1]);

        using var c = Open();
        c.Open();
        int accountId = c.ExecuteScalar<int>("SELECT ma_tai_khoan FROM KHACH_HANG WHERE ma_khach_hang = @customerId", new { customerId });
        bool firstPhone = string.IsNullOrEmpty(c.ExecuteScalar<string?>("SELECT so_dien_thoai FROM TAI_KHOAN WHERE ma_tai_khoan = @accountId", new { accountId }));
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM TAI_KHOAN WHERE email = @email AND ma_tai_khoan <> @accountId", new { email, accountId }) > 0)
            return "Email đã được tài khoản khác sử dụng.";

        using var tx = c.BeginTransaction();
        c.Execute("""
            UPDATE KHACH_HANG SET ho_lot = @last, ten = @first, so_dien_thoai = @phone, ngay_sinh = @birth, gioi_tinh = @gender
            WHERE ma_khach_hang = @customerId
            """, new { last, first, phone, birth, gender, customerId }, tx);
        c.Execute("UPDATE TAI_KHOAN SET email = @email, so_dien_thoai = @phone WHERE ma_tai_khoan = @accountId",
            new { email, phone, accountId }, tx);
        c.Execute("DELETE FROM KHACH_HANG_SO_THICH WHERE ma_khach_hang = @customerId", new { customerId }, tx);
        foreach (var name in requestedInterests)
            c.Execute("""
                INSERT INTO KHACH_HANG_SO_THICH (ma_khach_hang, ma_so_thich)
                SELECT @customerId, ma_so_thich FROM SO_THICH WHERE ten_so_thich = @name
                """, new { customerId, name }, tx);
        // Tài khoản Google chưa có số: lần đầu nhập số thì đồng bộ lịch sử mua hàng như lúc đăng ký.
        if (firstPhone) GuestHistory.Sync(c, tx, customerId, phone, newAccount: false);
        tx.Commit();
        return null;
    }


    // Sản phẩm nổi bật cho trang chủ (Views/Home/Index.cshtml): các sản phẩm mới nhất còn hàng từ SAN_PHAM, LOAI_SP, BIEN_THE_SP, kèm giá giảm KM_THEO_SP; truyền categoryId để lọc theo loại.
    public List<StoreProduct> FeaturedProducts(int count, int? categoryId = null)
    {
        using var c = Open();
        var vi = new System.Globalization.CultureInfo("vi-VN");
        return c.Query<(int Id, string Name, string Type, decimal? Price, string? Image, decimal? SalePct)>("""
            SELECT sp.ma_san_pham, sp.ten_san_pham, l.ten_loai, MIN(bt.gia_ban),
                   (SELECT b2.hinh_anh FROM BIEN_THE_SP b2 WHERE b2.ma_san_pham = sp.ma_san_pham AND b2.hinh_anh IS NOT NULL
                    ORDER BY b2.trang_thai = 'an', b2.ma_bien_the LIMIT 1) AS hinh_anh,
                   (SELECT k.phan_tram_giam FROM KM_THEO_SP k JOIN CTKM ct ON ct.ma_ctkm = k.ma_ctkm
                    WHERE k.ma_san_pham = sp.ma_san_pham AND ct.trang_thai = 'hoat_dong' AND NOW() BETWEEN ct.ngay_bat_dau AND ct.ngay_ket_thuc
                    ORDER BY k.phan_tram_giam DESC, k.ma_ctkm LIMIT 1) AS sale_pct
            FROM SAN_PHAM sp
            JOIN LOAI_SP l ON l.ma_loai = sp.ma_loai
            LEFT JOIN BIEN_THE_SP bt ON bt.ma_san_pham = sp.ma_san_pham AND bt.trang_thai = 'hien'
            WHERE sp.trang_thai = 'hien'
              AND (@categoryId IS NULL OR sp.ma_loai = @categoryId)
            GROUP BY sp.ma_san_pham, sp.ten_san_pham, l.ten_loai
            HAVING IFNULL(SUM(bt.so_luong_ton), 0) > 0
            ORDER BY sp.ma_san_pham DESC
            LIMIT @count
            """, new { count, categoryId })
            .Select(p =>
            {
                decimal pct = p.SalePct ?? 0m;
                if (p.Price is decimal orig)
                {
                    decimal sale = CatalogCache.SalePrice(orig, pct);
                    bool hasSale = pct > 0 && sale < orig;
                    return new StoreProduct(p.Id, p.Name, p.Type,
                        string.Format(vi, "{0:N0}₫", sale),
                        hasSale ? string.Format(vi, "{0:N0}₫", orig) : "",
                        hasSale ? $"-{pct:0.#}%" : "",
                        p.Image ?? "");
                }
                return new StoreProduct(p.Id, p.Name, p.Type, "Liên hệ", "", "", p.Image ?? "");
            })
            .ToList();
    }


    // Đổi mật khẩu: kiểm tra mật khẩu hiện tại trong TAI_KHOAN rồi cập nhật mật khẩu mới.
    public string? ChangePassword(int customerId, string currentPassword, string newPassword)
    {
        using var c = Open();
        var r = c.QueryFirstOrDefault<PasswordRow>("""
            SELECT tk.ma_tai_khoan AS AccountId, tk.mat_khau AS Password
            FROM KHACH_HANG kh JOIN TAI_KHOAN tk ON tk.ma_tai_khoan = kh.ma_tai_khoan
            WHERE kh.ma_khach_hang = @customerId
            """, new { customerId });
        if (r == null) return "Không tìm thấy tài khoản.";
        if (!SamePassword(r.Password, currentPassword)) return "Mật khẩu hiện tại không đúng.";
        if (c.Execute("UPDATE TAI_KHOAN SET mat_khau = @newPassword WHERE ma_tai_khoan = @accountId AND mat_khau=@previous", new { newPassword = PasswordStorage.Hash(newPassword), accountId = r.AccountId, previous = r.Password }) != 1)
            return "Mật khẩu đã thay đổi. Vui lòng thử lại.";
        return null;
    }


    // Danh sách sản phẩm đang hiện trong SAN_PHAM (dùng kiểm tra mã sản phẩm khi gửi phản hồi).
    public List<(int Id, string Name)> Products()
    {
        using var c = Open();
        return c.Query<(int, string)>("SELECT ma_san_pham, ten_san_pham FROM SAN_PHAM WHERE trang_thai = 'hien' ORDER BY ten_san_pham").ToList();
    }

    // Sản phẩm khách đã mua trong các đơn "da_giao" (DON_HANG, CHI_TIET_DON_HANG, BIEN_THE_SP, SAN_PHAM).
    public List<(int Id, string Name)> PurchasedProducts(int customerId)
    {
        using var c = Open();
        return c.Query<(int, string)>("""
            SELECT DISTINCT sp.ma_san_pham, sp.ten_san_pham
            FROM DON_HANG dh
            JOIN CHI_TIET_DON_HANG ct ON ct.ma_don_hang = dh.ma_don_hang
            JOIN BIEN_THE_SP bt ON bt.ma_bien_the = ct.ma_bien_the
            JOIN SAN_PHAM sp ON sp.ma_san_pham = bt.ma_san_pham
            WHERE dh.ma_khach_hang = @customerId AND dh.trang_thai_don_hang = 'da_giao'
            ORDER BY sp.ten_san_pham
            """, new { customerId }).ToList();
    }

    // Thêm phản hồi đánh giá (loai = danh_gia, trạng thái moi) vào bảng PHAN_HOI.
    public void SendFeedback(int customerId, int productId, int stars, string content)
    {
        using var c = Open();
        c.Execute("""
            INSERT INTO PHAN_HOI (ma_khach_hang, ma_san_pham, loai, so_sao, noi_dung, trang_thai, an_hien)
            VALUES (@customerId, @productId, 'danh_gia', @stars, @content, 'moi', 1)
            """, new { customerId, productId, stars, content });
    }

    // Lịch sử phản hồi của khách từ PHAN_HOI, kèm câu trả lời mới nhất trong TRA_LOI_PHAN_HOI.
    public List<FeedbackRow> Feedbacks(int customerId)
    {
        using var c = Open();
        return c.Query<FeedbackDbRow>("""
            SELECT ph.ma_phan_hoi AS Id, COALESCE(sp.ten_san_pham, ph.tieu_de, 'Phản hồi chung') AS Product,
                   IF(ph.noi_dung = '', '(Chỉ chấm sao, không ghi nội dung)', ph.noi_dung) AS Text, ph.ngay_gui AS SentAt, ph.trang_thai AS Status,
                   (SELECT t.noi_dung FROM TRA_LOI_PHAN_HOI t WHERE t.ma_phan_hoi = ph.ma_phan_hoi
                     ORDER BY t.ma_tra_loi DESC LIMIT 1) AS Reply
            FROM PHAN_HOI ph LEFT JOIN SAN_PHAM sp ON sp.ma_san_pham = ph.ma_san_pham
            WHERE ph.ma_khach_hang = @customerId
            ORDER BY ph.ma_phan_hoi DESC
            """, new { customerId })
            .Select(r =>
            {
                var (status, tone) = r.Status == "da_tra_loi" || r.Reply != null ? ("Đã trả lời", "success") : ("Chưa trả lời", "warning");
                return new FeedbackRow($"PH{r.Id:D4}", r.Product, r.Text, r.SentAt.ToString("dd/MM/yyyy"), status, tone, r.Reply);
            }).ToList();
    }


    // Khảo sát đã gửi đến khách (KHAO_SAT_KHACH_HANG + KHAO_SAT), kèm số câu hỏi và cờ còn hạn; gọi SyncSurveys() trước để nhận khảo sát của nhóm khách vừa vào.
    public List<SurveyItem> Surveys(int customerId)
    {
        using var c = Open();
        SyncSurveys(c, customerId);
        return c.Query<SurveyItem>("""
            SELECT ks.ma_khao_sat AS Id, ks.tieu_de AS Title, COALESCE(ks.mo_ta, '') AS Description,
                   ks.ngay_ket_thuc AS Deadline, k.trang_thai AS Status, k.ngay_hoan_thanh AS CompletedAt,
                   ks.trang_thai = 'da_gui' AND NOW() BETWEEN ks.ngay_bat_dau AND ks.ngay_ket_thuc AS IsOpenFlag,
                   (SELECT COUNT(*) FROM CAU_HOI_KHAO_SAT q WHERE q.ma_khao_sat = ks.ma_khao_sat) AS QuestionCount
            FROM KHAO_SAT_KHACH_HANG k JOIN KHAO_SAT ks ON ks.ma_khao_sat = k.ma_khao_sat
            WHERE k.ma_khach_hang = @customerId AND ks.trang_thai <> 'nhap'
            ORDER BY (k.trang_thai = 'hoan_thanh'), ks.ngay_ket_thuc
            """, new { customerId }).ToList();
    }

    // Tính lại KHACH_HANG_NHOM_KH của khách theo tiêu chí nhóm, rồi thêm KHAO_SAT_KHACH_HANG cho khảo sát còn hạn đã gửi (KHAO_SAT_GUI) cho tất cả hoặc nhóm khách đang thuộc, để khách đổi hồ sơ hay mới đăng ký vẫn nhận.
    static void SyncSurveys(MySqlConnection c, int customerId)
    {
        c.Execute("""
            DELETE FROM KHACH_HANG_NHOM_KH WHERE ma_khach_hang = @customerId;
            INSERT INTO KHACH_HANG_NHOM_KH (ma_khach_hang, ma_nhom_kh)
            SELECT kh.ma_khach_hang, n.ma_nhom_kh FROM NHOM_KHACH_HANG n JOIN KHACH_HANG kh ON kh.ma_khach_hang = @customerId AND kh.da_xoa = 0
            WHERE (n.loai_tieu_chi = 'tuoi' AND kh.ngay_sinh IS NOT NULL AND TIMESTAMPDIFF(YEAR, kh.ngay_sinh, CURDATE()) BETWEEN IFNULL(n.gia_tri_tu, 0) AND IFNULL(n.gia_tri_den, 200))
               OR (n.loai_tieu_chi = 'chi_tieu' AND kh.tong_chi_tieu BETWEEN IFNULL(n.gia_tri_tu, 0) AND IFNULL(n.gia_tri_den, 999999999999))
               OR (n.loai_tieu_chi = 'gioi_tinh' AND kh.gioi_tinh = n.gioi_tinh)
               OR (n.loai_tieu_chi = 'so_thich' AND EXISTS (SELECT 1 FROM KHACH_HANG_SO_THICH s WHERE s.ma_khach_hang = kh.ma_khach_hang AND s.ma_so_thich = n.ma_so_thich));
            """, new { customerId });
        // CSDL chưa chạy Migrations/013_khao_sat_gui_theo_nhom.sql (lỗi 1146) thì bỏ qua, khách vẫn thấy khảo sát đã gửi trước đó.
        try
        {
            c.Execute("""
                INSERT IGNORE INTO KHAO_SAT_KHACH_HANG (ma_khao_sat, ma_khach_hang, ngay_gui, trang_thai)
                SELECT DISTINCT g.ma_khao_sat, kh.ma_khach_hang, NOW(), 'chua_lam'
                FROM KHAO_SAT_GUI g
                JOIN KHAO_SAT ks ON ks.ma_khao_sat = g.ma_khao_sat AND ks.trang_thai = 'da_gui' AND NOW() BETWEEN ks.ngay_bat_dau AND ks.ngay_ket_thuc
                JOIN KHACH_HANG kh ON kh.ma_khach_hang = @customerId AND kh.da_xoa = 0
                JOIN TAI_KHOAN tk ON tk.ma_tai_khoan = kh.ma_tai_khoan AND tk.trang_thai = 'hoat_dong'
                WHERE g.ma_nhom_kh IS NULL OR EXISTS (SELECT 1 FROM KHACH_HANG_NHOM_KH x WHERE x.ma_khach_hang = kh.ma_khach_hang AND x.ma_nhom_kh = g.ma_nhom_kh)
                """, new { customerId });
        }
        catch (MySqlException e) when (e.Number == 1146) { }
    }

    // Câu hỏi (CAU_HOI_KHAO_SAT) và lựa chọn (LUA_CHON_CAU_HOI) của một khảo sát.
    public List<SurveyQ> Questions(int surveyId)
    {
        using var c = Open();
        var options = c.Query<(int QuestionId, int Id, string Text)>("""
            SELECT lc.ma_cau_hoi, lc.ma_lua_chon, lc.noi_dung FROM LUA_CHON_CAU_HOI lc
            JOIN CAU_HOI_KHAO_SAT q ON q.ma_cau_hoi = lc.ma_cau_hoi
            WHERE q.ma_khao_sat = @surveyId ORDER BY lc.ma_lua_chon
            """, new { surveyId }).ToLookup(o => o.QuestionId, o => new SurveyOption(o.Id, o.Text));
        return c.Query<(int Id, string Text, string Type, bool Required)>("""
            SELECT ma_cau_hoi, noi_dung, loai_cau_hoi, bat_buoc FROM CAU_HOI_KHAO_SAT
            WHERE ma_khao_sat = @surveyId ORDER BY thu_tu, ma_cau_hoi
            """, new { surveyId })
            .Select(q => new SurveyQ(q.Id, q.Text,
                q.Type switch { "mot_lua_chon" => "one", "nhieu_lua_chon" => "many", "thang_diem" => "scale", _ => "text" },
                q.Required, options[q.Id].ToList())).ToList();
    }

    // Nộp khảo sát: kiểm tra còn hạn và câu bắt buộc; trong transaction ghi TRA_LOI_KHAO_SAT và đánh dấu KHAO_SAT_KHACH_HANG là hoan_thanh.
    public string? SubmitSurvey(int surveyId, int customerId, Dictionary<int, (List<int> Options, string? Text)> answers)
    {
        using var c = Open();
        c.Open();
        using var tx = c.BeginTransaction();
        var survey = c.QuerySingleOrDefault<SubmissionRow>("""
            SELECT k.trang_thai AS Status, ks.trang_thai='da_gui' AND NOW() BETWEEN ks.ngay_bat_dau AND ks.ngay_ket_thuc AS IsOpen
            FROM KHAO_SAT_KHACH_HANG k JOIN KHAO_SAT ks ON ks.ma_khao_sat=k.ma_khao_sat
            WHERE k.ma_khao_sat=@surveyId AND k.ma_khach_hang=@customerId FOR UPDATE
            """, new { surveyId, customerId }, tx);
        if (survey == null) return "Khảo sát này không được gửi đến tài khoản của bạn.";
        if (survey.Status == "hoan_thanh") return "Bạn đã hoàn thành khảo sát này rồi.";
        if (!survey.IsOpen) return "Khảo sát đã hết hạn hoặc chưa bắt đầu.";
        var questions = Questions(surveyId);
        var validation = ValidateSurveyAnswers(questions, answers);
        if (validation != null) return validation;
        foreach (var q in questions)
        {
            if (!answers.TryGetValue(q.Id, out var a)) continue;
            var valid = a.Options.Distinct().ToList();
            foreach (var o in valid)
                c.Execute("""
                    INSERT INTO TRA_LOI_KHAO_SAT (ma_khao_sat, ma_khach_hang, ma_cau_hoi, ma_lua_chon) VALUES (@surveyId, @customerId, @qid, @o)
                    """, new { surveyId, customerId, qid = q.Id, o }, tx);
            if (valid.Count == 0 && !string.IsNullOrWhiteSpace(a.Text))
                c.Execute("""
                    INSERT INTO TRA_LOI_KHAO_SAT (ma_khao_sat, ma_khach_hang, ma_cau_hoi, noi_dung_tra_loi) VALUES (@surveyId, @customerId, @qid, @text)
                    """, new { surveyId, customerId, qid = q.Id, text = a.Text!.Trim() }, tx);
        }
        c.Execute("""
            UPDATE KHAO_SAT_KHACH_HANG SET trang_thai = 'hoan_thanh', ngay_hoan_thanh = NOW()
            WHERE ma_khao_sat = @surveyId AND ma_khach_hang = @customerId
            """, new { surveyId, customerId }, tx);
        tx.Commit();
        return null;
    }

    // Bộ kiểm tra dùng chung cho JSON của app và form khảo sát của web khách.
    public static string? ValidateSurveyAnswers(List<SurveyQ> questions, Dictionary<int, (List<int> Options, string? Text)> answers)
    {
        if (answers.Keys.Any(id => questions.All(q => q.Id != id))) return "Câu hỏi không thuộc khảo sát này.";
        foreach (var q in questions)
        {
            if (!answers.TryGetValue(q.Id, out var a))
            {
                if (q.Required) return "Vui lòng trả lời đầy đủ các câu hỏi bắt buộc.";
                continue;
            }
            if (a.Options == null || a.Options.Count > 100 || a.Text?.Length > 500) return "Câu trả lời không hợp lệ.";
            if (a.Options.Count != a.Options.Distinct().Count()) return "Lựa chọn bị trùng.";
            if (q.Type == "text")
            {
                if (a.Options.Count > 0) return "Câu hỏi văn bản không nhận lựa chọn.";
                if (q.Required && string.IsNullOrWhiteSpace(a.Text)) return "Vui lòng trả lời đầy đủ các câu hỏi bắt buộc.";
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(a.Text) || a.Options.Any(id => q.Options.All(o => o.Id != id))) return "Lựa chọn không thuộc câu hỏi này.";
                if (q.Type != "many" && a.Options.Count > 1) return "Câu hỏi này chỉ được chọn một đáp án.";
                if (q.Required && a.Options.Count == 0) return "Vui lòng trả lời đầy đủ các câu hỏi bắt buộc.";
            }
        }
        return null;
    }

    // Gửi phản hồi từ mobile: kiểm tra sản phẩm đã nhận trong đơn da_giao rồi gọi SendFeedback(). Gọi từ FeedbackController của API.
    public string? AddPurchasedFeedback(int customerId, int productId, int stars, string? content, int? orderId = null)
    {
        // Nội dung không bắt buộc: khách có thể chỉ chấm sao, khi đó lưu chuỗi rỗng (cột noi_dung NOT NULL).
        content = (content ?? "").Trim();
        if (stars is < 1 or > 5 || content.Length > 1000) return "Phản hồi không hợp lệ.";
        using var c = Open();
        var allowed = c.ExecuteScalar<int>("""
            SELECT COUNT(*) FROM DON_HANG d JOIN CHI_TIET_DON_HANG ct ON ct.ma_don_hang=d.ma_don_hang
            JOIN BIEN_THE_SP bt ON bt.ma_bien_the=ct.ma_bien_the JOIN SAN_PHAM sp ON sp.ma_san_pham=bt.ma_san_pham
            WHERE d.ma_khach_hang=@customerId AND d.trang_thai_don_hang='da_giao' AND sp.ma_san_pham=@productId
              AND sp.trang_thai='hien' AND (@orderId IS NULL OR d.ma_don_hang=@orderId)
            """, new { customerId, productId, orderId });
        if (allowed == 0) return "Bạn chỉ gửi được phản hồi cho sản phẩm đã mua và đã nhận hàng.";
        SendFeedback(customerId, productId, stars, content);
        return null;
    }

    // Lịch sử phản hồi cho mobile từ PHAN_HOI, kèm trả lời mới nhất trong TRA_LOI_PHAN_HOI.
    public List<MobileFeedback> MobileFeedbacks(int customerId)
    {
        using var c = Open();
        return c.Query<MobileFeedback>("""
            SELECT ph.ma_phan_hoi AS Id,ph.ma_san_pham AS ProductId,sp.ten_san_pham AS ProductName,ph.so_sao AS Stars,
                   ph.noi_dung AS Content,ph.ngay_gui AS SentAt,ph.trang_thai AS Status,
                   (SELECT t.noi_dung FROM TRA_LOI_PHAN_HOI t WHERE t.ma_phan_hoi=ph.ma_phan_hoi ORDER BY t.ma_tra_loi DESC LIMIT 1) AS Reply
            FROM PHAN_HOI ph LEFT JOIN SAN_PHAM sp ON sp.ma_san_pham=ph.ma_san_pham
            WHERE ph.ma_khach_hang=@customerId ORDER BY ph.ma_phan_hoi DESC
            """, new { customerId }).ToList();
    }

    // Một phản hồi của khách trả cho API.
    public sealed class MobileFeedback
    {
        public int Id { get; set; }
        public int? ProductId { get; set; }
        public string? ProductName { get; set; }
        public int? Stars { get; set; }
        public string Content { get; set; } = "";
        public DateTime SentAt { get; set; }
        public string Status { get; set; } = "";
        public string? Reply { get; set; }
    }

    // Dòng trạng thái nộp khảo sát đọc bằng Dapper.
    class SubmissionRow { public string Status { get; set; } = ""; public bool IsOpen { get; set; } }

    // Dòng mật khẩu tài khoản đọc bằng Dapper.
    class PasswordRow { public int AccountId { get; set; } public string Password { get; set; } = ""; }
    // Dòng thông tin đăng nhập đọc bằng Dapper.
    class LoginRow { public string Password { get; set; } = ""; public string AccountStatus { get; set; } = ""; public string Role { get; set; } = ""; public int? CustomerId { get; set; } public bool Deleted { get; set; } public string? Phone { get; set; } }
    // Dòng hồ sơ khách đọc bằng Dapper.
    class ProfileRow { public string LastName { get; set; } = ""; public string FirstName { get; set; } = ""; public string? Username { get; set; } public string? Email { get; set; } public string? Phone { get; set; } public DateTime? Birth { get; set; } public string? Gender { get; set; } public string? Tier { get; set; } public decimal Spent { get; set; } public int Points { get; set; } public long Orders { get; set; } }
    // Dòng phản hồi đọc bằng Dapper.
    class FeedbackDbRow { public int Id { get; set; } public string Product { get; set; } = ""; public string Text { get; set; } = ""; public DateTime SentAt { get; set; } public string Status { get; set; } = ""; public string? Reply { get; set; } }
}

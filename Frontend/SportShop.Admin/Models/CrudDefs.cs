namespace SportShop.Admin.Models;


// Khai báo một trường của form thêm, sửa.
public record Field(
    string Name, string Label, string Type = "text", bool Required = false,
    string? Options = null, string? Hint = null, string Show = "both",
    string? ShowWhen = null, string? Placeholder = null, bool Wide = false);

// Khai báo form của một đối tượng.
public record EntityDef(string Key, string Title, Field[] Fields, bool AdminOnly = false);

// Danh sách form của mọi đối tượng, CrudController và _Form.cshtml đọc từ đây.
public static class CrudDefs
{
    // Số ký tự tối đa của ô chữ theo độ dài cột VARCHAR trong CSDL (SĐT theo quy tắc 10 số; cột LONGTEXT giới hạn 2000); _Form.cshtml gắn maxlength và admin.js hiện "n/tối đa ký tự".
    public static int? MaxLength(string entity, string field) => (entity, field) switch
    {
        ("group", "mo_ta") => 200,
        ("survey", "mo_ta") => 500,
        ("product", "mo_ta") or ("campaign", "noi_dung") => 2000,
        ("care", "noi_dung") => 500,
        (_, "so_dien_thoai" or "sdt_nguoi_nhan") => 10,
        (_, "ten_dang_nhap" or "chuc_vu" or "ma_van_don") => 50,
        (_, "email" or "ten_nhom" or "ten_loai" or "ten_nguoi_nhan" or "ten_don_vi_van_chuyen") => 100,
        (_, "ho_lot") => 70,
        (_, "ten" or "mau_sac" or "ma_voucher") => 30,
        (_, "dia_chi" or "dia_chi_giao_hang") => 255,
        (_, "ten_san_pham" or "ten_ncc" or "ten_ctkm" or "tieu_de") => 150,
        (_, "don_vi_tinh" or "kich_co") => 20,
        (_, "ly_do_huy") => 200,
        _ => null,
    };

    const string Status3 = "hoat_dong|Đang hoạt động;bi_khoa|Đã khóa;da_xoa|Đã xóa";
    const string Gender = "Nam|Nam;Nữ|Nữ;Khác|Khác";

    public static readonly Dictionary<string, EntityDef> All = new[]
    {
        new EntityDef("account", "tài khoản",
        [
            new("ten_dang_nhap", "Tên đăng nhập", Required: true, Show: "create", Placeholder: "ví dụ: nguyenvana"),
            new("email", "Email", "email", true),
            new("so_dien_thoai", "Số điện thoại", Placeholder: "10 chữ số"),
            new("mat_khau", "Mật khẩu", "password"),
            new("ma_vai_tro", "Vai trò (phân quyền)", "select", true, "lookup:vaitro"),
            new("trang_thai", "Trạng thái", "select", false, Status3, "Khóa tài khoản: không đăng nhập được nhưng dữ liệu vẫn được giữ lại.", Show: "edit"),
        ], AdminOnly: true),

        new EntityDef("customer", "khách hàng",
        [
            new("ho_lot", "Họ lót", Required: true),
            new("ten", "Tên", Required: true),
            new("gioi_tinh", "Giới tính", "select", false, "|(Chưa chọn);" + Gender),
            new("ngay_sinh", "Ngày sinh", "date"),
            new("so_dien_thoai", "Số điện thoại", Placeholder: "10 chữ số"),
            new("email", "Email", "email", Show: "edit"),
            new("dia_chi", "Địa chỉ giao hàng mặc định", Show: "edit", Wide: true),
            new("so_thich", "Sở thích thể thao", "interests", Wide: true),
            new("ten_dang_nhap", "Tên đăng nhập", Required: true, Show: "create", Hint: "Khách chưa có tài khoản không thêm ở đây: tạo đơn ở trang Đơn hàng và chọn \"Khách mua trực tiếp\"."),
            new("email", "Email", "email", true, Show: "create"),
            new("mat_khau", "Mật khẩu", "password", true, Show: "create", Hint: "Tối thiểu 6 ký tự."),
        ]),

        new EntityDef("group", "nhóm khách hàng",
        [
            new("ten_nhom", "Tên nhóm", Required: true),
            new("mo_ta", "Mô tả", Wide: true),
            new("loai_tieu_chi", "Tiêu chí phân nhóm", "select", true, "tuoi|Độ tuổi;gioi_tinh|Giới tính;so_thich|Sở thích;chi_tieu|Mức chi tiêu"),
            new("gia_tri_tu", "Từ", "number", ShowWhen: "loai_tieu_chi=tuoi|chi_tieu"),
            new("gia_tri_den", "Đến", "number", ShowWhen: "loai_tieu_chi=tuoi|chi_tieu"),
            new("gioi_tinh", "Giới tính", "select", false, Gender, ShowWhen: "loai_tieu_chi=gioi_tinh"),
            new("ma_so_thich", "Sở thích", "select", false, "lookup:sothich", ShowWhen: "loai_tieu_chi=so_thich"),
        ]),

        new EntityDef("care", "ghi chú chăm sóc",
        [
            new("ma_khach_hang", "Khách hàng", "select", true, "lookup:khach_cs", Wide: true),
            new("hinh_thuc", "Hình thức", "select", true, "goi_dien|Gọi điện;email|Email;tin_nhan|Tin nhắn;gap_truc_tiep|Gặp trực tiếp"),
            new("noi_dung", "Nội dung", "textarea", true, Wide: true),
            new("ngay_hen_lien_he_lai", "Hẹn liên hệ lại", "date"),
        ]),

        new EntityDef("employee", "nhân viên",
        [
            new("ho_lot", "Họ lót", Required: true),
            new("ten", "Tên", Required: true),
            new("gioi_tinh", "Giới tính", "select", false, "|(Chưa chọn);" + Gender),
            new("ngay_sinh", "Ngày sinh", "date"),
            new("chuc_vu", "Chức vụ", Placeholder: "ví dụ: Nhân viên bán hàng"),
            new("luong_co_ban", "Lương cơ bản (đ)", "number"),
            new("trang_thai", "Trạng thái", "select", false, "dang_lam|Đang làm việc;nghi_viec|Nghỉ việc", Show: "edit"),
            new("ten_dang_nhap", "Tên đăng nhập", Required: true, Show: "create"),
            new("email", "Email", "email", true, Show: "create"),
            new("so_dien_thoai", "Số điện thoại", Show: "create"),
            new("mat_khau", "Mật khẩu", "password", true, Show: "create"),
            new("ma_vai_tro", "Vai trò", "select", true, "lookup:vaitro_nv", Show: "create"),
        ], AdminOnly: true),

        new EntityDef("category", "loại sản phẩm", [new("ten_loai", "Tên loại sản phẩm", Required: true, Wide: true)]),

        new EntityDef("product", "sản phẩm",
        [
            new("ma_loai", "Loại sản phẩm", "select", true, "lookup:loai"),
            new("ten_san_pham", "Tên sản phẩm", Required: true),
            new("don_vi_tinh", "Đơn vị tính", Required: true, Placeholder: "cái, đôi, bộ..."),
            new("trang_thai", "Hiển thị", "select", false, "hien|Đang bán;an|Đang ẩn"),
            new("mo_ta", "Mô tả", "textarea", Wide: true),
            new("bien_the", "Biến thể sản phẩm (size / màu)", "variantlines", Show: "create", Wide: true,
                Hint: "Không bắt buộc. Mỗi dòng là một biến thể; dòng để trống sẽ bỏ qua. Tồn kho bắt đầu từ 0 và được cộng khi lập phiếu nhập. Thêm / sửa biến thể sau ở trang Quản lý sản phẩm."),
        ]),

        new EntityDef("variant", "biến thể sản phẩm",
        [
            new("ma_san_pham", "Sản phẩm", "select", true, "lookup:sanpham", Wide: true),
            new("kich_co", "Kích cỡ", Placeholder: "S, M, 41..."),
            new("mau_sac", "Màu sắc"),
            new("gia_ban", "Giá bán (đ)", "number", true),
            new("gia_von", "Giá vốn (đ)", "number"),
            new("so_luong_ton", "Số lượng tồn", "number"),
            new("trang_thai", "Hiển thị", "select", false, "hien|Đang bán;an|Đang ẩn"),
            new("hinh_anh", "Hình ảnh", "select", false, "lookup:images", "Ảnh của biến thể (theo màu): chọn ảnh có sẵn hoặc tải ảnh mới từ thiết bị lên bên dưới (nếu chọn file thì dùng file). Ảnh biến thể đầu tiên làm ảnh đại diện của sản phẩm.", Wide: true),
        ]),

        new EntityDef("supplier", "nhà cung cấp",
        [
            new("ten_ncc", "Tên nhà cung cấp", Required: true, Wide: true),
            new("so_dien_thoai", "Số điện thoại"),
            new("email", "Email", "email"),
            new("dia_chi", "Địa chỉ", Wide: true),
            new("trang_thai", "Trạng thái", "select", false, "hop_tac|Đang hợp tác;ngung_hop_tac|Ngừng hợp tác"),
        ]),

        new EntityDef("import", "phiếu nhập hàng",
        [
            new("ma_ncc", "Nhà cung cấp", "select", true, "lookup:ncc"),
            new("ngay_nhap", "Ngày nhập", "datetime", true),
            new("dong", "Các dòng hàng nhập", "importlines", Wide: true),
        ]),

        new EntityDef("order", "đơn hàng",
        [
            new("ma_khach_hang", "Khách hàng", "select", true, "lookup:khach", Show: "create", Wide: true),
            new("ten_nguoi_nhan", "Người nhận", Required: true, Show: "create"),
            new("sdt_nguoi_nhan", "SĐT người nhận", Required: true, Show: "create"),
            new("dia_chi_giao_hang", "Địa chỉ giao hàng", Required: true, Show: "create", Wide: true),
            new("dong", "Sản phẩm trong đơn", "orderlines", Wide: true, Show: "create"),
            new("ma_voucher", "Mã voucher", Show: "create"),
            new("phi_van_chuyen", "Phí vận chuyển (đ)", "number", Show: "create"),
            new("ma_phuong_thuc_thanh_toan", "Phương thức thanh toán", "select", true, "lookup:pttt", Show: "create"),
            new("trang_thai_don_hang", "Trạng thái đơn hàng", "select", false, "cho_xac_nhan|Chờ xác nhận;dang_chuan_bi|Đang chuẩn bị;dang_giao|Đang giao;da_giao|Đã giao;da_huy|Đã hủy"),
            new("ly_do_huy", "Lý do hủy", ShowWhen: "trang_thai_don_hang=da_huy", Wide: true),
            new("trang_thai_thanh_toan", "Thanh toán", "select", false, "chua_thanh_toan|Chưa thanh toán;da_thanh_toan|Đã thanh toán", "Chuyển sang \"Đã thanh toán\" sẽ lập hóa đơn và cộng điểm tích lũy cho khách."),
            new("ten_don_vi_van_chuyen", "Đơn vị vận chuyển"),
            new("ma_van_don", "Mã vận đơn"),
        ]),

        new EntityDef("promotion", "chương trình khuyến mãi",
        [
            new("ten_ctkm", "Tên chương trình", Required: true, Wide: true),
            new("trang_thai", "Trạng thái", "select", false, "hoat_dong|Hoạt động;ngung|Ngừng;het_han|Hết hạn", "Tối đa 2 chương trình Hoạt động được diễn ra cùng lúc; mỗi sản phẩm chỉ thuộc một chương trình đang chạy."),
            new("ngay_bat_dau", "Bắt đầu", "datetime", true),
            new("ngay_ket_thuc", "Kết thúc", "datetime", true),
            new("hang_ap_dung", "Hạng áp dụng", "select", false, "|Mọi hạng;thuong|Chỉ hạng Thường;bac|Từ hạng Bạc trở lên (Bạc, Vàng);vang|Chỉ hạng Vàng"),
            new("gia_tri_giam_toi_da", "Giảm tối đa mỗi đơn (đ)", "number", Placeholder: "Để trống = không giới hạn"),
            new("so_luong_gioi_han", "Tổng lượt dùng", "number", Placeholder: "Để trống = không giới hạn"),
            new("gioi_han_khach_hang", "Tối đa mỗi khách (lần)", "number", Placeholder: "Để trống = không giới hạn"),
            new("chi_tiet", "3 nhóm ưu đãi (bắt buộc đủ cả 3)", "promodetail", Wide: true),
        ]),

        new EntityDef("campaign", "chiến dịch thông báo",
        [
            new("tieu_de", "Tiêu đề", Required: true, Wide: true),
            new("noi_dung", "Nội dung", "textarea", true, Wide: true),
            new("kenh_gui", "Kênh gửi", "select", true, "email|Email;sms|SMS;app|App"),
            new("ma_ctkm", "Khuyến mãi gắn kèm", "select", false, "lookup:ctkm"),
            new("ma_nhom_kh", "Gửi cho nhóm", "select", false, "lookup:nhom"),
            new("trang_thai", "Trạng thái", "select", false, "nhap|Nháp;da_gui|Đã gửi", "Chọn \"Đã gửi\" để ghi nhận chiến dịch đã gửi cho nhóm khách."),
        ]),

        new EntityDef("survey", "khảo sát",
        [
            new("tieu_de", "Tiêu đề khảo sát", Required: true, Wide: true),
            new("mo_ta", "Mô tả", "textarea", Wide: true),
            new("ngay_bat_dau", "Bắt đầu", "datetime", true),
            new("ngay_ket_thuc", "Kết thúc", "datetime", true),
            new("trang_thai", "Trạng thái", "select", false, "nhap|Nháp;da_gui|Đang thu thập;da_dong|Đã đóng"),
            new("cau_hoi", "Các câu hỏi", "questions", Wide: true),
            new("gui_ngay", "Gửi cho khách hàng", "select", false, "khong|Chưa gửi, gửi sau;co|Gửi ngay khi lưu", "Gửi ngay thì khảo sát chuyển sang Đang thu thập. Chỉ gửi cho khách có tài khoản đang hoạt động.", Show: "create"),
            new("ma_nhom_kh", "Gửi cho", "select", false, "lookup:nhom", "Chọn một nhóm khách hàng, hoặc để \"Tất cả khách\".", Show: "create", ShowWhen: "gui_ngay=co"),
        ]),

        new EntityDef("survey_send", "gửi khảo sát",
        [
            new("ma_nhom_kh", "Gửi cho", "select", false, "lookup:nhom", "Chọn một nhóm khách hàng, hoặc để \"Tất cả khách\". Chỉ gửi cho khách có tài khoản đang hoạt động; khách đã nhận rồi sẽ không bị gửi lại.", Wide: true),
        ]),
    }.ToDictionary(e => e.Key);
}

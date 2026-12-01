namespace SportShop.CustomerWeb.Models;

// Quy tắc hạng thành viên, bản của web khách.
public static class MemberTier
{
    // Hạng hiệu lực: chưa chi tiêu hoặc chưa lưu hạng thì là thuong, còn lại lấy hạng đã lưu.
    public static string Effective(string? stored, decimal totalSpent)
        => totalSpent <= 0 || string.IsNullOrEmpty(stored) ? "thuong" : stored;

    // Đổi mã hạng sang tên hiển thị.
    public static string Label(string code) => code switch { "thuong" => "Thường", "bac" => "Bạc", "vang" => "Vàng", _ => code };

    // Kiểm tra hạng khách có thỏa điều kiện CTKM: null/rỗng = mọi hạng, bac = từ hạng Bạc trở lên (Bạc & Vàng), vang = chỉ Vàng, thuong = chỉ Thường.
    public static bool Satisfies(string customerTier, string? requiredTier) => requiredTier switch
    {
        null or "" => true,
        "bac" => customerTier is "bac" or "vang",
        "vang" => customerTier == "vang",
        "thuong" => customerTier == "thuong",
        _ => customerTier == requiredTier,
    };

    // Nhãn hiển thị điều kiện hạng áp dụng của CTKM.
    public static string RequirementLabel(string? requiredTier) => requiredTier switch
    {
        null or "" => "Mọi hạng",
        "bac" => "Từ hạng Bạc trở lên",
        "vang" => "Chỉ hạng Vàng",
        "thuong" => "Chỉ hạng Thường",
        _ => "Hạng " + Label(requiredTier),
    };
}

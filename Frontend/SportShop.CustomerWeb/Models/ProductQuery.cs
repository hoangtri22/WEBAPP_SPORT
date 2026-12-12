using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace SportShop.CustomerWeb.Models;

/// <summary>Điều kiện tìm sản phẩm dùng chung cho mọi chỗ tìm kiếm: ô tìm ở đầu trang, bộ lọc ở trang cửa hàng và tìm kiếm nâng cao. Đọc thẳng từ chuỗi truy vấn (?q=...&amp;anyq=...&amp;nq=...&amp;cat=...&amp;ncat=...&amp;min=...&amp;max=...&amp;size=...&amp;nsize=...&amp;color=...&amp;ncolor=...&amp;sort=...) và được ShopStore.Search() dùng để dựng câu SQL.</summary>
public class ProductQuery
{
    /// <summary>Từ khóa: mỗi từ phải có trong tên sản phẩm hoặc tên loại (không phân biệt hoa thường và dấu).</summary>
    [FromQuery(Name = "q")] public string? Keyword { get; set; }
    /// <summary>?anyq=true: kết hợp các từ khóa bằng HOẶC (OR), chỉ cần có một từ; mặc định VÀ (AND), phải có đủ các từ.</summary>
    [FromQuery(Name = "anyq")] public bool AnyWord { get; set; }
    /// <summary>Không chứa từ khóa (NOT): sản phẩm có một trong các từ này trong tên hoặc tên loại thì bị loại.</summary>
    [FromQuery(Name = "nq")] public string? NotKeyword { get; set; }
    [FromQuery(Name = "cat")] public int? Category { get; set; }
    /// <summary>NOT cho loại, size, màu: loại sản phẩm thuộc loại đó hoặc đang có biến thể còn hàng size / màu đó.</summary>
    [FromQuery(Name = "ncat")] public bool NotCategory { get; set; }
    [FromQuery(Name = "nsize")] public bool NotSize { get; set; }
    [FromQuery(Name = "ncolor")] public bool NotColor { get; set; }
    [FromQuery(Name = "min")] public decimal? MinPrice { get; set; }
    [FromQuery(Name = "max")] public decimal? MaxPrice { get; set; }
    [FromQuery(Name = "size")] public string? Size { get; set; }
    [FromQuery(Name = "color")] public string? Color { get; set; }
    /// <summary>Kiểu sắp xếp: new (mới nhất), price_asc (giá tăng), price_desc (giá giảm), name (theo tên).</summary>
    [FromQuery(Name = "sort")] public string Sort { get; set; } = "new";
    [BindNever] public int? Take { get; set; }
    /// <summary>?adv=1: mở sẵn khung tìm kiếm nâng cao (nút "Tìm kiếm nâng cao" ở đầu trang).</summary>
    [FromQuery(Name = "adv")] public string? Adv { get; set; }
    public bool ShowAdvanced => Adv is "1" or "true";

    /// <summary>Các từ trong ô tìm kiếm (tối đa 6 từ).</summary>
    public string[] Words => (Keyword ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(6).ToArray();


    /// <summary>Các từ cần loại trừ (tối đa 6 từ).</summary>
    public string[] NotWords => (NotKeyword ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(6).ToArray();

    /// <summary>Có lọc theo biến thể (khoảng giá, size, màu) không; ShopStore.Search() dùng để xét từng biến thể.</summary>
    public bool HasVariantFilter => MinPrice is > 0 || MaxPrice is > 0 || !string.IsNullOrWhiteSpace(Size) || !string.IsNullOrWhiteSpace(Color);

    /// <summary>Có dùng bộ lọc nâng cao (khoảng giá, size, màu, điều kiện Không, từ khóa HOẶC) không.</summary>
    public bool IsAdvanced => HasVariantFilter || NotWords.Length > 0 || (NotCategory && Category != null) || (AnyWord && Words.Length > 1);

}

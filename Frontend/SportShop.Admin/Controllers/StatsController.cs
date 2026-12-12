using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using SportShop.Admin.Models;

namespace SportShop.Admin.Controllers;

// Một cột của bảng thống kê; Money cho biết cột là số tiền, Pct cho biết cột là phần trăm.
public record StatCol(string Name, bool Money = true, bool Pct = false);

// Một dòng của bảng thống kê; At là thời điểm của dòng (bảng theo khoảng ngày) để biểu đồ gộp theo thời gian.
public record StatRow(string Label, decimal[] Values, DateTime? At = null);

// Total rỗng nghĩa là bảng không có dòng Tổng cộng ở cuối (bảng thu - chi - lợi nhuận đã có cột Tổng cộng bên phải).
public record StatTable(string Key, string Title, string First, List<StatCol> Cols, List<StatRow> Rows, decimal[] Total);

// Một dòng bảng xếp hạng nhân viên của tab Theo nhân viên: mã, tên, chức vụ, số hóa đơn, doanh thu kỳ này và kỳ liền trước; Online là đơn đặt online chưa gán nhân viên.
public record EmpStat(string Code, string Name, string Position, int Orders, decimal Revenue, decimal Prev, bool Online);

// Một khách hàng có hóa đơn trong kỳ của tab Theo khách hàng: hạng thành viên hiện tại, số hóa đơn, tổng chi tiêu và ngày mua gần nhất.
public record CusStat(string Code, string Name, string Tier, int Orders, decimal Spent, DateTime Last);

// Tổng của một hạng thành viên: doanh thu, số khách có hóa đơn trong kỳ trên tổng số khách của hạng, số hóa đơn.
public record TierStat(string Tier, decimal Revenue, int Buyers, int Members, int Orders);

// Một sản phẩm trong khối Top 5 sản phẩm (StatsController.TopProducts): loại sản phẩm, tổng số lượng bán và doanh thu trong khoảng ngày đã chọn.
public record TopProduct(string Name, string Category, int Qty, decimal Revenue);

// Một thẻ số liệu đầu trang; Cls là up / down khi ghi tăng giảm, rỗng khi chỉ là ghi chú.
public record StatKpi(string Label, string Value, string Note, string Cls = "");

// Dữ liệu trang Thống kê doanh thu, dùng chung cho xuất Excel và PDF.
public class StatsVm
{
    public DateTime From { get; init; }
    public DateTime To { get; init; }
    public string Group { get; init; } = "month";
    public string Kind { get; init; } = "all";
    public bool DatesChosen { get; init; }
    public int Invoices { get; init; }
    public decimal Total { get; init; }
    public int Customers { get; init; }
    public DateTime PrevFrom { get; init; }
    public DateTime PrevTo { get; init; }
    public int PrevInvoices { get; init; }
    public decimal PrevTotal { get; init; }
    public int PrevCustomers { get; init; }
    public string TopSort { get; init; } = "rev";
    public List<TopProduct> Top { get; init; } = [];
    public List<StatTable> Tables { get; init; } = [];
    public List<StatKpi> Kpis { get; init; } = [];
    public List<EmpStat> Staff { get; init; } = [];
    public List<CusStat> Buyers { get; init; } = [];
    public List<TierStat> Tiers { get; init; } = [];
    public int FirstYear { get; init; }
    // Năm đang xem khi Xem theo Quý mà không tự chọn ngày: bảng và biểu đồ có đủ Quý 1 – Quý 4 của năm này.
    public int Year { get; init; }
    // Đang xem đủ 4 quý của một năm (Xem theo Quý, không tự chọn ngày).
    public bool YearMode { get; init; }
}

// Trang Thống kê doanh thu và xuất Excel, PDF từ ShopData.
public class StatsController(ShopData db) : Controller
{
    // Số sản phẩm của bảng, biểu đồ và khối Top sản phẩm; giữ 5 để biểu đồ thanh ngang dễ đọc.
    public const int TopProducts = 5;

    // Các loại báo cáo hiện ở thanh tab.
    static readonly (string Key, string Text)[] Kinds =
    [
        ("all", "Báo cáo tổng hợp"), ("range", "Theo khoảng ngày"), ("period", "Theo tháng / quý / năm"),
        ("employee", "Theo nhân viên và năm"), ("customer", "Theo khách hàng"), ("product", "Theo sản phẩm"),
    ];

    public static IReadOnlyList<(string Key, string Text)> KindList => Kinds;

    // 4 tab trên trang Thống kê giống mẫu; "range" và "period" không có tab riêng nhưng vẫn giữ trong Kinds cho báo cáo tạo ở trang Tổng quan và đường dẫn cũ.
    public static readonly string[] TabKinds = ["all", "product", "employee", "customer"];

    // Trang Thống kê doanh thu: dữ liệu từ Build() theo khoảng ngày, loại báo cáo, nhóm kỳ, cách xếp Top 5 sản phẩm (top = rev / qty) và năm khi Xem theo Quý.
    public IActionResult Index(DateTime? from, DateTime? to, string? kind, string? group, string? top, int? year)
    {
        ViewBag.Menu = "stats";
        return View(Build(from, to, kind, group, top, year));
    }

    // Xuất các bảng đang xem (hoặc cả 5 bảng của báo cáo tổng hợp) ra file Excel, mỗi bảng một sheet.
    public IActionResult Export(DateTime? from, DateTime? to, string? kind, string? group, int? year)
    {
        var vm = Build(from, to, kind, group, year: year);
        return File(ExcelBytes(vm), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"thong-ke-{vm.Kind}-{DateTime.Today:yyyyMMdd}.xlsx");
    }

    // Dựng file Excel (mỗi bảng một sheet) từ dữ liệu thống kê; dùng chung cho nút Xuất Excel và việc tạo báo cáo ở trang Tổng quan (HomeController.CreateReport).
    internal static byte[] ExcelBytes(StatsVm vm)
    {
        using var book = new XLWorkbook();
        foreach (var t in vm.Tables)
        {
            var ws = book.Worksheets.Add(t.Title.Length > 31 ? t.Title[..31] : t.Title);
            ws.Cell(1, 1).Value = t.Title.ToUpperInvariant();
            ws.Cell(2, 1).Value = $"Từ {vm.From:dd/MM/yyyy} đến {vm.To:dd/MM/yyyy}";
            ws.Range(1, 1, 1, 1).Style.Font.SetBold().Font.SetFontSize(14);
            int hr = 4, nc = t.Cols.Count;
            ws.Cell(hr, 1).Value = t.First;
            for (int i = 0; i < nc; i++) ws.Cell(hr, i + 2).Value = t.Cols[i].Name;
            ws.Range(hr, 1, hr, nc + 1).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#d6ebe7"));
            int r = hr;
            foreach (var row in t.Rows)
            {
                r++;
                ws.Cell(r, 1).Value = row.Label;
                for (int i = 0; i < nc; i++) ws.Cell(r, i + 2).Value = row.Values[i];
            }
            if (t.Total.Length > 0)
            {
                r++;
                ws.Cell(r, 1).Value = "Tổng cộng";
                for (int i = 0; i < nc; i++) ws.Cell(r, i + 2).Value = t.Total[i];
                ws.Range(r, 1, r, nc + 1).Style.Font.SetBold();
            }
            if (r > hr)
                for (int i = 0; i < nc; i++)
                    ws.Range(hr + 1, i + 2, r, i + 2).Style.NumberFormat.Format = t.Cols[i].Pct ? "0.0\"%\"" : t.Cols[i].Money ? "#,##0" : "#,##0";
            ws.Columns().AdjustToContents();
        }
        if (vm.Tables.Count == 0) book.Worksheets.Add("Thống kê");
        using var ms = new MemoryStream();
        book.SaveAs(ms);
        return ms.ToArray();
    }

    // Tải file PDF các bảng đang xem: lấy dữ liệu qua Build() rồi dựng file bằng StatsPdf.Build() (Models/StatsPdf.cs).
    public IActionResult Pdf(DateTime? from, DateTime? to, string? kind, string? group, int? year)
    {
        var vm = Build(from, to, kind, group, year: year);
        return File(StatsPdf.Build(vm, Kinds.First(k => k.Key == vm.Kind).Text), "application/pdf", $"thong-ke-{vm.Kind}-{DateTime.Now:yyyyMMdd}.pdf");
    }

    // Ngày bắt đầu mặc định khi không chọn ngày: lùi về đủ 3 kỳ (3 tháng, 3 quý hoặc 3 năm) tính đến ngày kết thúc. Gọi từ Build().
    static DateTime DefaultStart(DateTime end, string group)
    {
        var month = new DateTime(end.Year, end.Month, 1);
        return group switch
        {
            "year" => new DateTime(end.Year - 2, 1, 1),
            "quarter" => month.AddMonths(-(end.Month - 1) % 3 - 6),
            _ => month.AddMonths(-2),
        };
    }

    // Một mốc của bảng tổng hợp: số hóa đơn, doanh thu (tổng tiền hóa đơn), giá vốn, lợi nhuận gộp = doanh thu − giá vốn, tỷ suất lợi nhuận (%) và giá trị TB mỗi hóa đơn.
    static StatRow OverviewRow(string label, int n, decimal rev, decimal cost) =>
        new(label, [n, rev, cost, rev - cost, rev == 0 ? 0 : Math.Round((rev - cost) / rev * 100, 1), n == 0 ? 0 : Math.Round(rev / n)]);

    // Dựng bảng, thẻ số liệu và Top 5 sản phẩm từ ShopData.InvoiceRows(), InvoiceLines(), ImportRows(); không chọn ngày thì lấy DefaultStart(), Xem theo Quý lấy trọn năm. Dùng cho Index, Excel, PDF.
    internal StatsVm Build(DateTime? from, DateTime? to, string? kind, string? group, string? top = null, int? year = null)
    {
        var all = db.InvoiceRows();
        kind = Kinds.Any(k => k.Key == kind) ? kind! : "all";
        group = group is "quarter" or "year" ? group : "month";
        var end = (to ?? (all.Count == 0 ? DateTime.Today : all[^1].Date)).Date;
        var start = (from ?? DefaultStart(end, group)).Date;
        if (start > end) (start, end) = (end, start);
        int statYear = year is >= 2000 and <= 2100 ? year.Value : end.Year;
        // Xem theo Quý mà không tự chọn ngày thì lấy trọn năm để luôn đủ Quý 1 – Quý 4 (quý chưa có hóa đơn ghi 0đ).
        bool yearMode = group == "quarter" && from == null && to == null;
        if (yearMode) (start, end) = (new DateTime(statYear, 1, 1), new DateTime(statYear, 12, 31));

        var stop = end.AddDays(1);
        var inv = all.Where(i => i.Date >= start && i.Date < stop).ToList();
        // Tên nhân viên của hóa đơn, đơn đặt online thì ghi nhãn riêng.
        string Employee(InvoiceRow i) => i.Employee.Trim().Length == 0 ? "Đơn đặt online (chưa có nhân viên)" : i.Employee;

        // Cột của các bảng là đúng những tháng / quý / năm nằm trong khoảng ngày (kỳ không có dữ liệu ghi 0đ); khoảng qua nhiều năm thì nhãn kèm năm.
        bool oneYear = start.Year == end.Year;
        // Mã năm của một ngày, khớp với Sort của danh sách years.
        string YearOf(DateTime d) => d.Year.ToString();
        // Mã quý của một ngày, khớp với Sort của danh sách quarters.
        string QuarterOf(DateTime d) => $"{d.Year}-{(d.Month - 1) / 3 + 1}";
        // Mã tháng của một ngày, khớp với Sort của danh sách months.
        string MonthOf(DateTime d) => $"{d.Year}-{d.Month}";
        var years = Enumerable.Range(start.Year, end.Year - start.Year + 1).Select(y => (Sort: y.ToString(), Label: y.ToString())).ToList();
        int monthCount = (end.Year - start.Year) * 12 + end.Month - start.Month + 1;
        var monthDays = Enumerable.Range(0, monthCount).Select(n => new DateTime(start.Year, start.Month, 1).AddMonths(n)).ToList();
        var months = monthDays.Select(m => (Sort: MonthOf(m), Label: oneYear ? $"Tháng {m.Month}" : $"Tháng {m.Month}/{m.Year}")).ToList();
        var quarters = monthDays.GroupBy(QuarterOf).Select(q => (Sort: q.Key, Label: oneYear ? $"Quý {(q.First().Month - 1) / 3 + 1}" : $"Quý {(q.First().Month - 1) / 3 + 1}/{q.First().Year}")).ToList();
        var slots = group switch { "year" => years, "quarter" => quarters, _ => months };
        // Mã kỳ của một ngày theo kiểu nhóm đang chọn.
        string SlotOf(DateTime d) => group switch { "year" => YearOf(d), "quarter" => QuarterOf(d), _ => MonthOf(d) };
        string unit = group switch { "year" => "năm", "quarter" => "quý", _ => "tháng" };

        var tables = new List<StatTable>();
        // Kiểm tra bảng k có cần dựng theo loại báo cáo đang chọn không.
        bool Want(string k) => kind == k;
        var lines = db.InvoiceLines().Where(l => l.Date >= start && l.Date < stop).ToList();
        // Kỳ liền trước có cùng số ngày, kết thúc ngay trước ngày bắt đầu, để các thẻ số liệu và bảng danh mục ghi tăng / giảm.
        int span = (stop - start).Days;
        var prevStart = start.AddDays(-span);
        var prev = all.Where(i => i.Date >= prevStart && i.Date < start).ToList();
        var prevLines = db.InvoiceLines().Where(l => l.Date >= prevStart && l.Date < start).ToList();

        // Báo cáo tổng hợp giống mẫu: bảng chi tiết theo mốc thời gian (số hóa đơn, doanh thu, giá vốn, lợi nhuận gộp, tỷ suất, giá trị TB) và cơ cấu theo loại sản phẩm.
        if (kind == "all")
        {
            var ovRows = slots.Select(s =>
            {
                var iv = inv.Where(i => SlotOf(i.Date) == s.Sort).ToList();
                return OverviewRow(s.Label, iv.Count, iv.Sum(i => i.Total), lines.Where(l => SlotOf(l.Date) == s.Sort).Sum(l => l.Cost));
            }).ToList();
            tables.Add(new StatTable("overview", "Bảng tổng hợp chi tiết theo mốc thời gian", "Mốc thời gian",
                [new("Số hóa đơn", false), new("Doanh thu"), new("Giá vốn"), new("Lợi nhuận gộp"), new("Tỷ suất LN", false, true), new("Giá trị HĐ TB")],
                ovRows, OverviewRow("", inv.Count, inv.Sum(i => i.Total), lines.Sum(l => l.Cost)).Values));

            decimal sum = lines.Sum(l => l.Amount);
            var rows = lines.GroupBy(l => l.Category)
                .Select(g => new StatRow(g.Key, [g.Sum(l => l.Qty), g.Sum(l => l.Amount), sum == 0 ? 0 : Math.Round(g.Sum(l => l.Amount) / sum * 100, 1),
                    prevLines.Where(p => p.Category == g.Key).Sum(p => p.Amount)]))
                .OrderByDescending(r => r.Values[1]).ThenBy(r => r.Label).ToList();
            tables.Add(new StatTable("category", "Doanh thu theo loại sản phẩm", "Loại sản phẩm",
                [new("SL bán", false), new("Doanh thu"), new("Tỷ trọng", false, true), new("Kỳ trước")], rows,
                [rows.Sum(r => r.Values[0]), sum, rows.Count == 0 ? 0 : 100, prevLines.Sum(p => p.Amount)]));
        }

        if (Want("range"))
            tables.Add(new StatTable("range", "Hóa đơn theo khoảng ngày", "Hóa đơn", [new("Tổng tiền")],
                inv.Select(i => new StatRow($"{i.Number} · {i.Date:dd/MM/yyyy HH:mm} · {i.Customer}", [i.Total], i.Date)).ToList(), [inv.Sum(i => i.Total)]));

        if (Want("period"))
        {
            // Mẫu của thầy: cột là các kỳ trong khoảng ngày và cột Tổng cộng, dòng là Tổng thu (hóa đơn), Tổng chi (phiếu nhập hàng), Lợi nhuận (thu − chi).
            decimal[] BySlot(IEnumerable<(DateTime Date, decimal Amount)> src)
            {
                var list = src.Where(x => x.Date >= start && x.Date < stop).ToList();
                return slots.Select(s => list.Where(x => SlotOf(x.Date) == s.Sort).Sum(x => x.Amount)).ToArray();
            }
            var thu = BySlot(all.Select(i => (i.Date, i.Total)));
            var chi = BySlot(db.ImportRows().Select(p => (p.Date, p.Total)));
            var loiNhuan = thu.Zip(chi, (a, b) => a - b).ToArray();
            StatRow Line(string label, decimal[] v) => new(label, [.. v, v.Sum()]);
            tables.Add(new StatTable("period", $"Thu, chi và lợi nhuận theo {unit}", "Chỉ tiêu",
                [.. slots.Select(s => new StatCol(s.Label)), new StatCol("Tổng cộng")],
                [Line("Tổng thu (hóa đơn)", thu), Line("Tổng chi (phiếu nhập hàng)", chi), Line("Lợi nhuận (thu − chi)", loiNhuan)], []));
        }

        if (Want("employee"))
            tables.Add(Pivot("employee", "Hóa đơn theo nhân viên và năm", "Nhân viên", inv, Employee, i => YearOf(i.Date), years, i => i.Total));

        if (Want("customer"))
        {
            // Chỉ giữ Top 5 khách chi nhiều nhất (khớp biểu đồ); dòng Tổng cộng chỉ cộng 5 khách này.
            var cusAll = Pivot("customer", "", "Khách hàng", inv, i => i.Customer, i => SlotOf(i.Date), slots, i => i.Total);
            var top5 = cusAll.Rows.Take(5).ToList();
            tables.Add(new StatTable("customer", $"Top 5 khách hàng theo {unit}", "Khách hàng", cusAll.Cols, top5,
                Enumerable.Range(0, cusAll.Cols.Count).Select(i => top5.Sum(r => r.Values[i])).ToArray()));
        }

        if (kind == "product")
        {
            // Top 5 sản phẩm doanh thu cao nhất trong khoảng, cột là các tháng / quý / năm (SlotOf) và cột tổng; dòng Tổng cộng chỉ cộng 5 sản phẩm này.
            var full = Pivot("productq", "", "Sản phẩm", lines, l => l.Product, l => SlotOf(l.Date), slots, l => l.Amount);
            var topRows = full.Rows.Take(TopProducts).ToList();
            var cols = full.Cols;
            tables.Add(new StatTable("productq", $"Top {TopProducts} sản phẩm theo {unit}", "Sản phẩm", cols, topRows,
                Enumerable.Range(0, cols.Count).Select(i => topRows.Sum(r => r.Values[i])).ToArray()));
            // Toàn bộ sản phẩm của cửa hàng (ShopData.ReusedProducts, bỏ loại lưu trữ): sản phẩm chưa bán trong khoảng ngày vẫn có dòng 0đ ở cuối để thấy hàng không bán được.
            var sold = full.Rows.Select(r => r.Label).ToHashSet();
            var unsold = db.ReusedProducts.Where(p => p.Category != Catalog.ArchivedCategory && !sold.Contains(p.Name))
                .Select(p => p.Name).Distinct().OrderBy(n => n).Select(n => new StatRow(n, new decimal[cols.Count]));
            tables.Add(new StatTable("productall", $"Tất cả sản phẩm theo {unit}", "Sản phẩm", cols, [.. full.Rows, .. unsold], full.Total));
        }

        // Top 5 sản phẩm theo doanh thu (mặc định) hoặc theo số lượng bán.
        string topSort = top == "qty" ? "qty" : "rev";
        var topList = lines
            .GroupBy(l => l.Product)
            .Select(g => new TopProduct(g.Key, g.First().Category, g.Sum(l => l.Qty), g.Sum(l => l.Amount)))
            .OrderByDescending(p => topSort == "rev" ? p.Revenue : p.Qty).ThenByDescending(p => topSort == "rev" ? p.Qty : p.Revenue).ThenBy(p => p.Name)
            .Take(TopProducts).ToList();

        // Tab Theo nhân viên: mỗi nhân viên một dòng (doanh thu cao xuống thấp), đơn online chưa gán nhân viên để cuối; nhân viên lấy từ ShopData.ReusedEmployees.
        var staff = new List<EmpStat>();
        if (kind == "employee")
        {
            var emps = db.ReusedEmployees.ToDictionary(e => e.Id);
            staff = [.. inv.GroupBy(i => i.EmpId).Select(g =>
            {
                var e = g.Key is int id && emps.TryGetValue(id, out var x) ? x : null;
                return new EmpStat(e == null ? "—" : $"NV{e.Id:D3}", e == null ? "Đơn đặt online (chưa có nhân viên)" : $"{e.LastName} {e.FirstName}",
                    e?.Position ?? "Bán hàng online", g.Count(), g.Sum(i => i.Total), prev.Where(p => p.EmpId == g.Key).Sum(p => p.Total), e == null);
            }).OrderBy(s => s.Online).ThenByDescending(s => s.Revenue)];
        }
        // Tab Theo khách hàng: khách có hóa đơn trong kỳ (chi nhiều lên đầu) và tổng theo hạng Vàng, Bạc, Thường; hạng là hạng hiện tại (Customer.Tier) vì hóa đơn không lưu hạng lúc mua.
        var buyers = new List<CusStat>();
        var tiers = new List<TierStat>();
        if (kind == "customer")
        {
            var cus = db.ReusedCustomers.ToDictionary(c => c.Id);
            buyers = [.. inv.GroupBy(i => i.CusId).Select(g =>
            {
                cus.TryGetValue(g.Key, out var c);
                return new CusStat($"KH{g.Key:D3}", c?.FullName ?? g.First().Customer, c?.Tier ?? "Thường", g.Count(), g.Sum(i => i.Total), g.Max(i => i.Date));
            }).OrderByDescending(b => b.Spent)];
            tiers = [.. new[] { "Vàng", "Bạc", "Thường" }.Select(t => new TierStat(t, buyers.Where(b => b.Tier == t).Sum(b => b.Spent), buyers.Count(b => b.Tier == t),
                cus.Values.Count(c => !c.Deleted && c.Tier == t), buyers.Where(b => b.Tier == t).Sum(b => b.Orders)))];
        }

        return new StatsVm
        {
            Staff = staff, Buyers = buyers, Tiers = tiers,
            From = start, To = end, Group = group, Kind = kind, DatesChosen = from != null || to != null,
            Invoices = inv.Count, Total = inv.Sum(i => i.Total), Customers = inv.Select(i => i.Customer).Distinct().Count(),
            PrevFrom = prevStart, PrevTo = start.AddDays(-1),
            PrevInvoices = prev.Count, PrevTotal = prev.Sum(i => i.Total), PrevCustomers = prev.Select(i => i.Customer).Distinct().Count(),
            TopSort = topSort, Top = topList, Tables = tables, Kpis = Kpis(kind, unit, start, stop, inv, prev, lines, prevLines, tables),
            FirstYear = all.Count == 0 ? DateTime.Today.Year : all[0].Date.Year, Year = statYear, YearMode = yearMode
        };
    }

    // Bốn thẻ số liệu đầu trang theo loại báo cáo, tính từ hóa đơn trong kỳ (inv), kỳ liền trước (prev), dòng hóa đơn (lines) và bảng đã dựng.
    static List<StatKpi> Kpis(string kind, string unit, DateTime start, DateTime stop, List<InvoiceRow> inv, List<InvoiceRow> prev,
        List<InvoiceLine> lines, List<InvoiceLine> prevLines, List<StatTable> tables)
    {
        var vi = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");
        decimal total = inv.Sum(i => i.Total);
        int days = (stop - start).Days;
        decimal Avg(decimal a, int n) => n == 0 ? 0 : a / n;
        // Ghi chú tăng / giảm so với kỳ trước; kỳ trước không có dữ liệu thì chỉ ghi chú.
        (string Text, string Cls) Delta(decimal cur, decimal old)
        {
            if (old == 0) return (cur == 0 ? "Chưa có dữ liệu" : "Kỳ trước chưa có dữ liệu", "");
            var d = (cur - old) / old * 100;
            return ($"{(d >= 0 ? "+" : "")}{d.ToString("0.#", vi)}% so với kỳ trước", d >= 0 ? "up" : "down");
        }
        StatKpi K(string label, string value, (string Text, string Cls) note) => new(label, value, note.Text, note.Cls);
        switch (kind)
        {
            case "range":
            {
                var best = inv.GroupBy(i => i.Date.Date).Select(g => (Day: g.Key, Sum: g.Sum(i => i.Total))).OrderByDescending(x => x.Sum).FirstOrDefault();
                string[] wd = ["Chủ nhật", "Thứ hai", "Thứ ba", "Thứ tư", "Thứ năm", "Thứ sáu", "Thứ bảy"];
                return [
                    K("Doanh thu khoảng chọn", Fmt.Compact(total), Delta(total, prev.Sum(i => i.Total))),
                    new("Số hóa đơn", inv.Count.ToString("N0"), $"TB {Avg(inv.Count, days).ToString("0.#", vi)} hóa đơn / ngày · {days} ngày"),
                    new("Doanh thu TB / ngày", Fmt.Compact(Avg(total, days)), $"TB / hóa đơn {Fmt.Money(Avg(total, inv.Count))}"),
                    inv.Count == 0 ? new("Ngày cao nhất", "—", "Chưa có hóa đơn") : new("Ngày cao nhất", best.Day.ToString("dd/MM/yyyy"), $"{wd[(int)best.Day.DayOfWeek]} · {Fmt.Money(best.Sum)}", "up"),
                ];
            }
            case "period":
            {
                var t = tables.First(x => x.Key == "period");
                int n = t.Cols.Count - 1, top = n == 0 ? 0 : Enumerable.Range(0, n).MaxBy(i => t.Rows[0].Values[i]);
                decimal thu = t.Rows[0].Values[^1], chi = t.Rows[1].Values[^1], ln = t.Rows[2].Values[^1];
                return [
                    new("Tổng thu", Fmt.Compact(thu), $"{n} {unit} trong khoảng ngày"),
                    new($"{char.ToUpper(unit[0])}{unit[1..]} thu cao nhất", n == 0 ? "—" : t.Cols[top].Name, n == 0 ? "" : Fmt.Money(t.Rows[0].Values[top]), "up"),
                    new("Tổng chi (nhập hàng)", Fmt.Compact(chi), $"Bằng {(thu == 0 ? 0 : chi / thu * 100).ToString("0.#", vi)}% tổng thu"),
                    new("Lợi nhuận", (ln < 0 ? "-" : "") + Fmt.Compact(Math.Abs(ln)), "Thu − chi", ln >= 0 ? "up" : "down"),
                ];
            }
            case "employee":
            {
                var staff = inv.Where(i => i.Employee.Trim().Length > 0).GroupBy(i => i.Employee).Select(g => (Name: g.Key, Sum: g.Sum(i => i.Total))).OrderByDescending(x => x.Sum).ToList();
                var online = inv.Where(i => i.Employee.Trim().Length == 0).ToList();
                return [
                    K("Tổng doanh thu", Fmt.Compact(total), Delta(total, prev.Sum(i => i.Total))),
                    staff.Count == 0 ? new("Nhân viên dẫn đầu", "—", "Chưa có hóa đơn tại quầy") : new("Nhân viên dẫn đầu", staff[0].Name, Fmt.Money(staff[0].Sum), "up"),
                    new("TB mỗi nhân viên", Fmt.Compact(Avg(staff.Sum(x => x.Sum), staff.Count)), $"{staff.Count} nhân viên có hóa đơn"),
                    new("Đơn đặt online", Fmt.Compact(online.Sum(i => i.Total)), $"{online.Count:N0} hóa đơn chưa gán nhân viên"),
                ];
            }
            case "customer":
            {
                var cus = inv.GroupBy(i => i.Customer).Select(g => (Name: g.Key, Sum: g.Sum(i => i.Total), N: g.Count())).OrderByDescending(x => x.Sum).ToList();
                return [
                    new("Tổng chi tiêu", Fmt.Compact(total), $"{cus.Count:N0} khách hàng"),
                    cus.Count == 0 ? new("Khách chi nhiều nhất", "—", "Chưa có hóa đơn") : new("Khách chi nhiều nhất", Fmt.Compact(cus[0].Sum), cus[0].Name, "up"),
                    new("Chi TB / khách", Fmt.Compact(Avg(total, cus.Count)), $"TB {Avg(inv.Count, cus.Count).ToString("0.#", vi)} hóa đơn / khách"),
                    new("Giá trị TB / hóa đơn", Fmt.Money(Avg(total, inv.Count)), $"{inv.Count:N0} hóa đơn"),
                ];
            }
            case "product":
            {
                decimal rev = lines.Sum(l => l.Amount), old = prevLines.Sum(l => l.Amount);
                var lead = lines.GroupBy(l => l.Product).Select(g => (Name: g.Key, Sum: g.Sum(l => l.Amount))).OrderByDescending(x => x.Sum).FirstOrDefault();
                return [
                    new("Doanh thu sản phẩm", Fmt.Compact(rev), $"{lines.Select(l => l.Product).Distinct().Count()} sản phẩm đã bán"),
                    new("Số lượng bán", lines.Sum(l => l.Qty).ToString("N0"), "sản phẩm"),
                    lines.Count == 0 ? new("Sản phẩm dẫn đầu", "—", "Chưa bán sản phẩm nào") : new("Sản phẩm dẫn đầu", Fmt.Compact(lead.Sum), lead.Name, "up"),
                    K("So với kỳ trước", old == 0 ? "—" : $"{(rev >= old ? "+" : "")}{((rev - old) / old * 100).ToString("0.#", vi)}%", ("Kỳ trước: " + Fmt.Compact(old), old == 0 ? "" : rev >= old ? "up" : "down")),
                ];
            }
            default:
            {
                int customers = inv.Select(i => i.Customer).Distinct().Count(), prevCustomers = prev.Select(i => i.Customer).Distinct().Count();
                decimal prevTotal = prev.Sum(i => i.Total);
                return [
                    K("Tổng doanh thu", Fmt.Compact(total), Delta(total, prevTotal)),
                    K("Số hóa đơn", inv.Count.ToString("N0"), Delta(inv.Count, prev.Count)),
                    K("Giá trị TB / hóa đơn", Fmt.Money(Avg(total, inv.Count)), Delta(Avg(total, inv.Count), Avg(prevTotal, prev.Count))),
                    K("Khách hàng mua", customers.ToString("N0"), Delta(customers, prevCustomers)),
                ];
            }
        }
    }

    // Bảng chéo theo mẫu: mỗi dòng một đối tượng (nhân viên, khách hàng, sản phẩm), cột là các kỳ trong khoảng ngày đã chọn (kỳ không có dữ liệu ghi 0đ), thêm cột Tổng cộng bên phải và dòng Tổng cộng ở cuối; dòng nhiều tiền nhất lên đầu.
    static StatTable Pivot<T>(string key, string title, string first, IEnumerable<T> source, Func<T, string> row, Func<T, string> col,
        List<(string Sort, string Label)> cols, Func<T, decimal> value)
    {
        var rows = source.GroupBy(row)
            .Select(g =>
            {
                var v = cols.Select(c => g.Where(x => col(x) == c.Sort).Sum(value)).ToArray();
                return new StatRow(g.Key, [.. v, v.Sum()]);
            })
            .OrderByDescending(r => r.Values[^1]).ThenBy(r => r.Label).ToList();
        var head = cols.Select(c => new StatCol(c.Label)).Append(new StatCol("Tổng cộng")).ToList();
        var total = Enumerable.Range(0, head.Count).Select(i => rows.Sum(r => r.Values[i])).ToArray();
        return new StatTable(key, title, first, head, rows, total);
    }
}

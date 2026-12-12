using System.Globalization;
using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SportShop.Admin.Controllers;

namespace SportShop.Admin.Models;

// Dựng file PDF báo cáo doanh thu bằng QuestPDF, bố cục giống bản in trang Thống kê: mỗi bảng đi kèm biểu đồ của nó trên cùng một trang A4 ngang.
public static class StatsPdf
{
    const string HeadColor = "#eef2f5";
    const string LineColor = "#e2e7ec";
    const string Muted = "#5b6b78";
    const float PageW = 786, PageH = 512, LabelW = 150, NumW = 62, ChartH = 180;
    static readonly string[] Series = ["#0e9384", "#e8730c", "#2f6fd6", "#8b5cf6", "#e0457b", "#a16207", "#0891b2", "#65a30d", "#64748b", "#c026d3"];
    const string Prev = "#a3b1bf";
    static readonly CultureInfo Vi = new("vi-VN");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // Một cột của bảng in: tên và cách lấy chữ từ mảng giá trị của dòng (cột So kỳ trước của bảng loại sản phẩm tính từ cột 1 và 3).
    record Col(string Name, Func<decimal[], string> Text, Func<decimal[], string?>? Color = null);

    // Một chuỗi số của biểu đồ.
    record Chain(string Name, string Color, decimal[] Values);

    // Dữ liệu vẽ biểu đồ: Line là biểu đồ đường theo thời gian, còn lại là cột (Compare: kỳ trước - kỳ này của loại sản phẩm).
    record Chart(bool Line, bool Compare, string Sub, string[] Labels, List<Chain> Chains);

    // Dựng file PDF báo cáo (khổ A4 ngang) từ các bảng trong StatsVm của StatsController.Build(); gọi từ StatsController.Pdf.
    public static byte[] Build(StatsVm vm, string kindText) => Document.Create(doc => doc.Page(page =>
    {
        page.Size(PageSizes.A4.Landscape());
        page.Margin(28);
        page.DefaultTextStyle(s => s.FontFamily("Arial").FontSize(8.5f).FontColor("#17222c"));
        page.Content().Column(body =>
        {
            body.Spacing(14);
            body.Item().AlignCenter().Column(head =>
            {
                head.Item().AlignCenter().Text("SPORTSHOP – BÁO CÁO THỐNG KÊ DOANH THU").FontSize(14).Bold();
                head.Item().AlignCenter().Text($"{kindText} · Từ ngày {vm.From:dd/MM/yyyy} đến ngày {vm.To:dd/MM/yyyy}").FontColor(Muted);
                head.Item().AlignCenter().Text($"Ngày lập: {DateTime.Now:dd/MM/yyyy HH:mm} · Số hóa đơn: {vm.Invoices:N0} · Tổng tiền hóa đơn: {Fmt.Money(vm.Total)}").FontColor(Muted);
            });
            for (int i = 0; i < vm.Tables.Count; i++)
            {
                var t = vm.Tables[i];
                bool first = i == 0;
                body.Item().Element(c => Pair(c, t, vm, first));
            }
        });
        page.Footer().AlignCenter().Text(x => { x.CurrentPageNumber(); x.Span(" / "); x.TotalPages(); });
    })).GeneratePdf();

    // Vẽ một cặp bảng - biểu đồ: chọn cách chia cột (9, 14, 19 cột mỗi phần hoặc nguyên bảng) và tỉ lệ thu nhỏ để cả hai vừa một trang, giữ chỗ bằng MinHeight để không bị ép vào cuối trang; bảng quá dài thì in biểu đồ trước.
    static void Pair(IContainer container, StatTable t, StatsVm vm, bool first)
    {
        var cols = Cols(t);
        var chart = Model(t, vm);
        int bestMax = 9;
        float bestZ = 0, bestH = 0;
        foreach (var max in new[] { 9, 14, 19, 999 })
        {
            var parts = Parts(cols.Count, max);
            int widest = parts.Max(p => p.B - p.A + 1);
            float needW = (cols.Count <= 4 ? 0 : LabelW) + widest * NumW + 10, h = Height(t, parts, chart);
            float room = first ? PageH - 60 : PageH;
            float z = Math.Min(1, Math.Min(PageW / Math.Max(needW, 1), room / h));
            if (z > bestZ + .001f) { bestZ = z; bestMax = max; bestH = h; }
            if (parts.Count == 1) break;
        }
        var chosen = Parts(cols.Count, bestMax);
        if (bestZ < .5f || t.Key is "range" or "productall")
        {
            container.Column(col =>
            {
                col.Spacing(8);
                col.Item().ShowEntire().Column(top =>
                {
                    top.Spacing(8);
                    top.Item().Element(c => Head(c, t, vm));
                    top.Item().Element(c => ChartBox(c, t, vm, chart));
                });
                col.Item().Element(c => Tables(c, t, cols, Parts(cols.Count, 9)));
            });
            return;
        }
        var box = first ? container : container.MinHeight(Math.Min(bestH * bestZ, PageH - 4));
        box.ScaleToFit().Scale(bestZ).Column(col =>
        {
            col.Spacing(8);
            col.Item().Element(c => Head(c, t, vm));
            col.Item().Element(c => Tables(c, t, cols, chosen));
            col.Item().Element(c => ChartBox(c, t, vm, chart));
        });
    }

    // Tên bảng và dòng mô tả khoảng ngày, giống Views/Stats/Index.cshtml.
    static void Head(IContainer c, StatTable t, StatsVm vm) => c.Column(h =>
    {
        h.Item().Text(t.Title).FontSize(11).Bold();
        h.Item().Text(t.Key switch
        {
            "productq" => $"Từ {vm.From:dd/MM/yyyy} đến {vm.To:dd/MM/yyyy} · {StatsController.TopProducts} sản phẩm doanh thu cao nhất, chia theo {(vm.Group == "year" ? "năm" : vm.Group == "quarter" ? "quý" : "tháng")}",
            "productall" => $"Từ {vm.From:dd/MM/yyyy} đến {vm.To:dd/MM/yyyy} · {t.Rows.Count:N0} sản phẩm của cửa hàng",
            "customer" => $"Từ {vm.From:dd/MM/yyyy} đến {vm.To:dd/MM/yyyy} · 5 khách hàng chi nhiều nhất",
            "product" => $"Từ {vm.From:dd/MM/yyyy} đến {vm.To:dd/MM/yyyy} · {t.Rows.Count} sản phẩm doanh thu cao nhất, chia theo quý",
            _ => $"Từ {vm.From:dd/MM/yyyy} đến {vm.To:dd/MM/yyyy} · {t.Rows.Count:N0} dòng",
        }).FontSize(8).FontColor(Muted);
    });

    // Các cột số của bảng in; bảng loại sản phẩm thêm cột So kỳ trước như trên web.
    static List<Col> Cols(StatTable t)
    {
        var list = t.Cols.Select((c, i) => new Col(c.Name, v => c.Pct ? Fmt.Pct(v[i]) : c.Money ? Fmt.Money(v[i]) : v[i].ToString("N0", Vi))).ToList();
        if (t.Key == "category")
            list.Add(new Col("So kỳ trước",
                v => v[3] == 0 ? "—" : $"{(v[1] >= v[3] ? "+" : "")}{((v[1] - v[3]) / v[3] * 100).ToString("0.#", Vi)}%",
                v => v[3] == 0 ? null : v[1] >= v[3] ? "#0f8a5f" : "#dc3838"));
        return list;
    }

    // Chia n cột số thành các phần đều nhau, mỗi phần tối đa max cột (n không quá max + 1 thì giữ nguyên bảng); A, B là chỉ số cột đầu và cuối.
    static List<(int A, int B)> Parts(int n, int max)
    {
        if (n <= max + 1) return [(0, n - 1)];
        int parts = (int)Math.Ceiling(n / (double)max), per = (int)Math.Ceiling(n / (double)parts);
        return Enumerable.Range(0, parts).Select(p => (p * per, Math.Min(n - 1, p * per + per - 1))).ToList();
    }

    // Ước lượng chiều cao (điểm) của cặp bảng - biểu đồ ở tỉ lệ 1 để chọn cách chia và tỉ lệ thu nhỏ; nhãn dài được tính xuống dòng.
    static float Height(StatTable t, List<(int A, int B)> parts, Chart? chart)
    {
        float labelChars = (t.Cols.Count <= 4 ? 300 : LabelW) / 4.4f;
        float rows = t.Rows.Sum(r => 5 + 10.5f * (float)Math.Ceiling(Math.Max(1, r.Label.Length) / labelChars)) + (t.Total.Length > 0 ? 16 : 0);
        float tables = parts.Count * (18 + rows) + (parts.Count > 1 ? parts.Count * 14 + (parts.Count - 1) * 6 : 0);
        float legend = chart == null || chart.Chains.Count < 2 ? 0 : 12 * (float)Math.Ceiling(chart.Chains.Sum(s => s.Name.Length * 4.4f + 22) / (PageW - 40));
        return 34 + tables + 8 + 24 + 20 + ChartH + legend + 34;
    }

    // Vẽ các phần của bảng; nhiều phần thì mỗi phần có dòng ghi khoảng cột và lặp cột tên.
    static void Tables(IContainer c, StatTable t, List<Col> cols, List<(int A, int B)> parts) => c.Column(col =>
    {
        col.Spacing(6);
        for (int p = 0; p < parts.Count; p++)
        {
            var (a, b) = parts[p];
            if (parts.Count > 1)
            {
                int last = b == cols.Count - 1 && cols[b].Name.StartsWith("Tổng") ? b - 1 : b;
                string range = cols[a].Name + (last > a ? " – " + cols[last].Name : "") + (last < b ? " và cột " + cols[b].Name : "");
                col.Item().Text($"Phần {p + 1}/{parts.Count}: {range}").FontSize(8).SemiBold().FontColor(Muted);
            }
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(d =>
                {
                    if (cols.Count <= 4) d.RelativeColumn(3); else d.ConstantColumn(LabelW);
                    for (int i = a; i <= b; i++) d.RelativeColumn();
                });
                table.Header(h =>
                {
                    Cell(h.Cell().Background(HeadColor), t.First, true, false, null);
                    for (int i = a; i <= b; i++) Cell(h.Cell().Background(HeadColor), cols[i].Name, true, true, null);
                });
                foreach (var r in t.Rows) Row(table, cols, a, b, r.Label, r.Values, false);
                if (t.Total.Length > 0) Row(table, cols, a, b, "Tổng cộng", t.Total, true);
            });
        }
    });

    // Vẽ một dòng của bảng in: nhãn và các cột từ a đến b.
    static void Row(TableDescriptor table, List<Col> cols, int a, int b, string label, decimal[] values, bool total)
    {
        Cell(table.Cell().Background(total ? HeadColor : "#ffffff"), label, total, false, null);
        for (int i = a; i <= b; i++) Cell(table.Cell().Background(total ? HeadColor : "#ffffff"), cols[i].Text(values), total, true, cols[i].Color?.Invoke(values));
    }

    // Vẽ một ô có viền dưới; cột số canh phải và không xuống dòng.
    static void Cell(IContainer cell, string text, bool bold, bool right, string? color)
    {
        var box = cell.BorderBottom(0.6f).BorderColor(LineColor).PaddingVertical(2.5f).PaddingHorizontal(4);
        var span = (right ? box.AlignRight() : box).Text(text);
        if (bold) span.Bold();
        if (color != null) span.FontColor(color);
    }

    // Khung biểu đồ: tên, dòng mô tả, hình vẽ SVG theo đúng bề rộng khung, chú giải màu và dòng đơn vị.
    static void ChartBox(IContainer c, StatTable t, StatsVm vm, Chart? m) => c.Border(0.6f).BorderColor(LineColor).Padding(10).Column(col =>
    {
        col.Spacing(4);
        col.Item().Text(t.Key switch
        {
            "category" => "Doanh thu theo loại sản phẩm",
            "overview" => "Xu hướng doanh thu và lợi nhuận gộp",
            "productall" => "Tổng doanh thu tất cả sản phẩm",
            "range" => "Doanh thu theo thời gian",
            "period" => "Thu, chi và lợi nhuận theo kỳ",
            "employee" => "Doanh thu nhân viên theo năm",
            "customer" => "Doanh thu khách hàng theo kỳ",
            "productq" => vm.Group switch { "year" => "Doanh thu sản phẩm theo năm", "quarter" => "Doanh thu sản phẩm theo quý", _ => "Doanh thu sản phẩm theo tháng" },
            _ => "Doanh thu sản phẩm theo quý"
        }).FontSize(10).Bold();
        if (m == null)
        {
            col.Item().PaddingVertical(20).AlignCenter().Text("Chưa có dữ liệu để vẽ biểu đồ trong khoảng thời gian này.").FontColor(Muted);
            return;
        }
        col.Item().Text(m.Sub).FontSize(8).SemiBold().FontColor("#0f766e");
        col.Item().Height(ChartH).Svg(size => Svg(m, size.Width, size.Height));
        if (m.Chains.Count > 1)
            col.Item().AlignCenter().Text(x =>
            {
                foreach (var s in m.Chains) { x.Span("● ").FontColor(s.Color); x.Span(s.Name + "     ").FontSize(8).FontColor("#4a5a68"); }
            });
        col.Item().AlignCenter().Text($"Đơn vị: đồng · {vm.From:dd/MM/yyyy} – {vm.To:dd/MM/yyyy}").FontSize(7.5f).FontColor(Muted);
    });

    // Chuyển bảng thành dữ liệu biểu đồ giống model() trong wwwroot/js/stats-chart.js: tổng hợp vẽ doanh thu, lợi nhuận gộp; loại sản phẩm so kỳ trước (6 loại), khoảng ngày vẽ đường theo giờ/ngày/tuần/tháng, thu - chi theo kỳ, còn lại Top 5 theo kỳ.
    static Chart? Model(StatTable t, StatsVm vm)
    {
        if (!t.Rows.Any(r => r.Values.Any(v => v != 0))) return null;
        if (t.Key == "range") return TimeChart(t, vm);
        if (t.Key == "overview")
            return new Chart(false, false, "Doanh thu và lợi nhuận gộp từng mốc", t.Rows.Select(r => r.Label.Replace("Tháng ", "T").Replace("Quý ", "Q")).ToArray(),
                [new("Doanh thu", Series[0], t.Rows.Select(r => r.Values[1]).ToArray()), new("Lợi nhuận gộp", Series[1], t.Rows.Select(r => r.Values[3]).ToArray())]);
        if (t.Key == "category")
        {
            var items = t.Rows.Take(6).Select(r => (r.Label, Cur: r.Values[1], Old: r.Values[3])).ToList();
            var rest = t.Rows.Skip(6).ToList();
            if (rest.Count > 0) items.Add(($"Khác ({rest.Count})", rest.Sum(r => r.Values[1]), rest.Sum(r => r.Values[3])));
            return new Chart(false, true, "Kỳ này so với kỳ trước, từng loại sản phẩm",
                items.Select(i => i.Label.Length > 12 ? i.Label[..11] + "…" : i.Label).ToArray(),
                [new("Kỳ trước", Prev, items.Select(i => i.Old).ToArray()), new("Kỳ này", Series[0], items.Select(i => i.Cur).ToArray())]);
        }
        int last = t.Cols.Count - 1;
        var labels = t.Cols.Take(last).Select(c => c.Name.Replace("Tháng ", "T").Replace("Quý ", "Q")).ToArray();
        if (t.Key == "period")
        {
            string unit = char.IsDigit(t.Cols[0].Name[0]) ? "năm" : t.Cols[0].Name.Split(' ')[0].ToLower(Vi);
            return new Chart(false, false, "Thu, chi và lợi nhuận từng " + unit, labels, t.Rows.Select((r, i) => new Chain(r.Label, Series[i], r.Values.Take(last).ToArray())).ToList());
        }
        // Bản in không bấm chọn dòng được nên bảng tất cả sản phẩm vẽ cột tổng doanh thu theo kỳ.
        if (t.Key == "productall") return new Chart(false, false, "Tổng của mọi sản phẩm trong bảng", labels, [new("Tổng cộng", Series[0], t.Total.Take(last).ToArray())]);
        int top = t.Key is "productq" or "product" ? StatsController.TopProducts : 5;
        var ranked = t.Rows.OrderByDescending(r => r.Values[last]).Take(top).ToList();
        string first = t.First.ToLower(Vi);
        return new Chart(false, false, $"Tất cả {first} trong Top {ranked.Count}", labels, ranked.Select((r, i) => new Chain(r.Label, Series[i], r.Values.Take(last).ToArray())).ToList());
    }

    // Gộp hóa đơn của bảng khoảng ngày theo thời gian giống timeBuckets() trong stats-chart.js: một ngày theo giờ, đến 92 ngày theo ngày, đến 400 ngày theo tuần, dài hơn theo tháng.
    static Chart TimeChart(StatTable t, StatsVm vm)
    {
        DateTime from = vm.From.Date, to = vm.To.Date;
        int days = (int)(to - from).TotalDays + 1;
        string unit = days == 1 ? "giờ" : days <= 92 ? "ngày" : days <= 400 ? "tuần" : "tháng";
        DateTime Start(DateTime d) => unit switch
        {
            "giờ" => new DateTime(d.Year, d.Month, d.Day, d.Hour, 0, 0),
            "tháng" => new DateTime(d.Year, d.Month, 1),
            "tuần" => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7)),
            _ => d.Date
        };
        var keys = new List<DateTime>();
        var last = unit == "giờ" ? to.AddHours(23) : to;
        for (var s = Start(from); s <= last; s = unit switch { "giờ" => s.AddHours(1), "tháng" => s.AddMonths(1), "tuần" => s.AddDays(7), _ => s.AddDays(1) })
            keys.Add(s);
        var index = keys.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i);
        var vals = new decimal[keys.Count];
        foreach (var r in t.Rows)
            if (r.At is DateTime at && index.TryGetValue(Start(at), out int i)) vals[i] += r.Values[0];
        var labels = keys.Select(s => unit switch { "giờ" => s.Hour + "h", "tháng" => $"{s.Month}/{s.Year}", "tuần" => (s < from ? from : s).ToString("dd/MM"), _ => s.ToString("dd/MM") }).ToArray();
        return new Chart(true, false, "Tổng tiền hóa đơn theo " + unit, labels, [new("Tổng tiền hóa đơn", Series[0], vals)]);
    }

    // Các mốc trục tiền tròn số, luôn có 0 (giống ticks() trong stats-chart.js).
    static List<double> Ticks(double min, double max)
    {
        double lo = Math.Min(min, 0), hi = Math.Max(max, 0), span = hi - lo;
        if (span == 0) span = 1;
        double raw = span / 4, p = Math.Pow(10, Math.Floor(Math.Log10(raw))), n = raw / p;
        double step = (n <= 1 ? 1 : n <= 2 ? 2 : n <= 2.5 ? 2.5 : n <= 5 ? 5 : 10) * p;
        var list = new List<double>();
        for (double v = Math.Floor(lo / step) * step; v < hi + step - 1e-9; v += step) list.Add(Math.Round(v));
        return list;
    }

    // Rút gọn tiền cho trục: 1.200.000 -> "1,2 tr", giống compact() trong stats-chart.js.
    static string Short(double v)
    {
        double a = Math.Abs(v);
        return a >= 1e9 ? (v / 1e9).ToString("0.##", Vi) + " tỷ" : a >= 1e6 ? (v / 1e6).ToString("0.#", Vi) + " tr" : a >= 1e3 ? (v / 1e3).ToString("0", Vi) + "k" : v.ToString("0", Vi);
    }

    static string N(double v) => v.ToString("0.##", Inv);

    // Dựng chuỗi SVG của biểu đồ ở đúng kích thước khung: lưới và trục tiền bên trái, nhãn kỳ ở dưới; đường có vùng tô nhạt và nhãn đỉnh; cột nhóm theo kỳ, chuyển sang cột chồng khi cột quá mảnh (dưới 9 đơn vị) như drawColumns().
    static string Svg(Chart m, float width, float height)
    {
        double W = width, H = height, L = 46, R = 10, T = 12, B = 20;
        var all = m.Chains.SelectMany(s => s.Values).Select(v => (double)v).ToList();
        int n = m.Labels.Length, k = m.Chains.Count;
        double slot = (W - L - R) / Math.Max(n, 1), group = Math.Min(slot * (k > 5 ? .9 : .74), k * 22);
        bool stack = !m.Line && k > 1 && !m.Compare && group / k < 9 && all.All(v => v >= 0);
        double max = stack ? Enumerable.Range(0, n).Max(i => m.Chains.Sum(s => (double)s.Values[i])) : all.Max();
        var ys = Ticks(all.Min(), max);
        double y0 = ys[0], y1 = ys[^1];
        double Y(double v) => T + (y1 - v) * (H - T - B) / (y1 - y0 == 0 ? 1 : y1 - y0);
        var sb = new StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(W)}\" height=\"{N(H)}\" viewBox=\"0 0 {N(W)} {N(H)}\" font-family=\"Arial\" font-size=\"8\">");
        foreach (var v in ys)
        {
            sb.Append($"<line x1=\"{N(L)}\" x2=\"{N(W - R)}\" y1=\"{N(Y(v))}\" y2=\"{N(Y(v))}\" stroke=\"{(v == 0 ? "#b8c2cc" : "#e8ecf0")}\" stroke-width=\"{(v == 0 ? 1 : .6)}\"/>");
            sb.Append($"<text x=\"{N(L - 6)}\" y=\"{N(Y(v) + 3)}\" text-anchor=\"end\" fill=\"#6b7a88\">{Short(v)}</text>");
        }
        int every = Math.Max(1, (int)Math.Ceiling(n / Math.Max(2, Math.Floor((W - L - R) / 52))));
        double X(int i) => m.Line ? (n == 1 ? (L + W - R) / 2 : L + i * (W - L - R) / (n - 1)) : L + i * slot + slot / 2;
        for (int i = 0; i < n; i++)
            if (i % every == 0) sb.Append($"<text x=\"{N(X(i))}\" y=\"{N(H - 5)}\" text-anchor=\"middle\" fill=\"#6b7a88\">{Esc(m.Labels[i])}</text>");
        if (m.Line)
        {
            var s = m.Chains[0];
            string pts = string.Join(" ", Enumerable.Range(0, n).Select(i => $"{N(X(i))},{N(Y((double)s.Values[i]))}"));
            sb.Append($"<polygon points=\"{N(X(0))},{N(Y(0))} {pts} {N(X(n - 1))},{N(Y(0))}\" fill=\"{s.Color}\" fill-opacity=\".12\"/>");
            sb.Append($"<polyline points=\"{pts}\" fill=\"none\" stroke=\"{s.Color}\" stroke-width=\"1.6\" stroke-linejoin=\"round\"/>");
            int peak = Array.IndexOf(s.Values, s.Values.Max());
            if (n <= 60) for (int i = 0; i < n; i++) sb.Append($"<circle cx=\"{N(X(i))}\" cy=\"{N(Y((double)s.Values[i]))}\" r=\"1.8\" fill=\"#fff\" stroke=\"{s.Color}\" stroke-width=\"1\"/>");
            sb.Append($"<text x=\"{N(Math.Min(Math.Max(X(peak), L + 20), W - R - 20))}\" y=\"{N(Y((double)s.Values[peak]) - 6)}\" text-anchor=\"middle\" font-weight=\"bold\" fill=\"#17222c\">{Short((double)s.Values[peak])}</text>");
        }
        else if (stack)
        {
            double bw = Math.Min(slot * .7, 40);
            for (int i = 0; i < n; i++)
            {
                double acc = 0;
                foreach (var s in m.Chains)
                {
                    double v = (double)s.Values[i];
                    if (v <= 0) continue;
                    double top = Y(acc + v), bottom = Y(acc);
                    sb.Append($"<rect x=\"{N(X(i) - bw / 2)}\" y=\"{N(top)}\" width=\"{N(bw)}\" height=\"{N(Math.Max(0, bottom - top - .8))}\" fill=\"{s.Color}\"/>");
                    acc += v;
                }
            }
        }
        else
        {
            double bw = group / k;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < k; j++)
                {
                    double v = (double)m.Chains[j].Values[i], x = X(i) - group / 2 + j * bw, top = Y(Math.Max(v, 0)), bottom = Y(Math.Min(v, 0));
                    sb.Append($"<rect x=\"{N(x + .6)}\" y=\"{N(top)}\" width=\"{N(Math.Max(.8, bw - 1.2))}\" height=\"{N(Math.Max(v == 0 ? 0 : .8, bottom - top))}\" rx=\"{N(Math.Min(2, bw / 4))}\" fill=\"{m.Chains[j].Color}\"/>");
                }
        }
        return sb.Append("</svg>").ToString();
    }

    static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using MySqlConnector;
using SportShop.Admin.Controllers;
using SportShop.Admin.Models;
using Xunit;
using AdminForm = SportShop.Admin.Models.Form;

namespace SportShop.Api.Tests;

public sealed class AdminVinhRegressionTests
{
    [MySqlFact]
    [Trait("Category", "MySql")]
    public async Task HomeReport_ShowsProfitComparisonAndCreatesDownloadableProductPdf()
    {
        using var files = new TestFiles();
        using var host = new ReportHost(files.ContentRootPath);
        using var browser = host.Client();
        string login = await browser.GetStringAsync("/Account/Login");
        string Token(string html) => WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
        var loggedIn = await browser.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(login), ["username"] = "admin", ["password"] = "123456"
        }));
        Assert.Equal(HttpStatusCode.Redirect, loggedIn.StatusCode);
        string home = await browser.GetStringAsync("/Home?from=2026-10-01&to=2026-10-31");
        var profitCard = Regex.Match(WebUtility.HtmlDecode(home), @"<small>Lợi nhuận</small>\s*<div[^>]*>[^<]*</div>\s*<div class=""kpi-sub (up|down)"">([^<]+)</div>");
        Assert.True(profitCard.Success, "The profit card must show its period comparison.");
        using var scope = host.Services.CreateScope();
        var data = scope.ServiceProvider.GetRequiredService<ShopData>();
        var orders = data.ReportOrders(new(2026, 8, 31), new(2026, 10, 31));
        decimal current = orders.Where(o => o.Date >= new DateTime(2026, 10, 1)).Sum(o => o.Revenue - o.Cost);
        decimal previous = orders.Where(o => o.Date < new DateTime(2026, 10, 1)).Sum(o => o.Revenue - o.Cost);
        string expected = previous == 0 ? "Chưa có dữ liệu kỳ trước" : $"{(current >= previous ? "+" : "")}{Fmt.Pct(Math.Round((current - previous) / Math.Abs(previous) * 100, 1))} so với kỳ trước";
        Assert.Equal(expected, profitCard.Groups[2].Value);
        var response = await browser.PostAsync("/Home/CreateReport", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(home), ["kind"] = "product", ["group"] = "month", ["format"] = "PDF",
            ["from"] = "2026-10-01", ["to"] = "2026-10-31"
        }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string result = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"ok\":true", result);
        var store = host.Services.GetRequiredService<ReportStore>();
        var entry = Assert.Single(store.All());
        Assert.Equal(0, entry.Downloads);
        var download = await browser.GetAsync("/Home/DownloadReport?id=" + entry.Id);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("application/pdf", download.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(await download.Content.ReadAsByteArrayAsync()));
        Assert.Equal(1, Assert.Single(store.All()).Downloads);
        home = WebUtility.HtmlDecode(await browser.GetStringAsync("/Home"));
        Assert.Contains("Đã tải xuống", home);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(12)]
    [InlineData(36)]
    public void ProductPdf_CanBeSavedAndOpenedWithDownloadStatus(int months)
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        QuestPDF.Settings.UseSystemFonts = true;
        var vm = new StatsVm
        {
            From = new(2026, 10, 1), To = new(2026, 10, 31), Kind = "product",
            Tables = [new("productq", "Top 10 sản phẩm theo tháng", "Sản phẩm",
                [.. Enumerable.Range(1, months).Select(i => new StatCol($"Tháng {i}/2026")), new("Tổng cộng")],
                [new("Giày thể thao nam", Enumerable.Repeat(123456789m, months + 1).ToArray())], Enumerable.Repeat(123456789m, months + 1).ToArray())]
        };
        byte[] pdf = StatsPdf.Build(vm, "Theo sản phẩm");
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5));
        using var files = new TestFiles();
        var store = new ReportStore(files.Config, files);
        var entry = store.Add("Báo cáo theo sản phẩm", "product", "Theo sản phẩm", "PDF", pdf, vm.From, vm.To, "test");
        Assert.Equal(0, Assert.Single(store.All()).Downloads);
        var controller = new HomeController(null!, store);
        var download = Assert.IsType<Microsoft.AspNetCore.Mvc.PhysicalFileResult>(controller.DownloadReport(entry.Id));
        Assert.Equal("application/pdf", download.ContentType);
        Assert.Equal(pdf, File.ReadAllBytes(download.FileName));
        Assert.Equal(1, Assert.Single(store.All()).Downloads);
        Assert.IsType<Microsoft.AspNetCore.Mvc.NotFoundResult>(controller.DownloadReport("missing"));
    }

    [MySqlFact]
    [Trait("Category", "MySql")]
    public void DuplicateEmails_AreSpecificForAccountCreateEditAndCustomerCreate()
    {
        using var f = new AccountsFixture();
        int existing = f.CreateAccount();
        string email = f.Email(existing);
        foreach (string entity in new[] { "account", "customer" })
        {
            var result = f.Commands.Save(entity, 0, f.Values(email: email), f.Manager);
            Assert.False(result.Ok);
            Assert.Equal("Email đã được tài khoản khác sử dụng.", result.Message);
        }
        int other = f.CreateAccount();
        var edited = f.Commands.Save("account", other, f.Values(email: email), f.Manager);
        Assert.False(edited.Ok);
        Assert.Equal("Email đã được tài khoản khác sử dụng.", edited.Message);
        Assert.True(f.Commands.Save("account", existing, f.Values(email: email), f.Manager).Ok);
    }

    [MySqlFact]
    [Trait("Category", "MySql")]
    public void RestoreStaffAccount_RepairsLegacyMissingProfileAndPreservesExistingEmployee()
    {
        using var f = new AccountsFixture();
        int legacy = f.CreateAccount();
        f.Connection.Execute("DELETE FROM NHAN_VIEN WHERE ma_tai_khoan=@legacy", new { legacy });
        Assert.True(f.Commands.Delete("account", legacy, f.Manager).Ok);
        Assert.True(f.Commands.Act("restore_account", legacy, f.Values(), f.Manager).Ok);
        string username = f.Connection.ExecuteScalar<string>("SELECT ten_dang_nhap FROM TAI_KHOAN WHERE ma_tai_khoan=@legacy", new { legacy })!;
        Assert.True(f.Data.CheckLogin(username, "123456").Ok);
        Assert.Equal("Nhân viên", f.Data.CheckLogin(username, "123456").Role);
        int current = f.CreateAccount();
        var before = f.Connection.QuerySingle<(int, string)>("SELECT ma_nhan_vien, ten FROM NHAN_VIEN WHERE ma_tai_khoan=@current", new { current });
        Assert.True(f.Commands.Delete("account", current, f.Manager).Ok);
        Assert.True(f.Commands.Act("restore_account", current, f.Values(), f.Manager).Ok);
        Assert.Equal(before, f.Connection.QuerySingle<(int, string)>("SELECT ma_nhan_vien, ten FROM NHAN_VIEN WHERE ma_tai_khoan=@current", new { current }));
        f.Connection.Execute("UPDATE NHAN_VIEN SET trang_thai='nghi_viec' WHERE ma_tai_khoan=@current", new { current });
        Assert.True(f.Commands.Delete("account", current, f.Manager).Ok);
        Assert.True(f.Commands.Act("restore_account", current, f.Values(), f.Manager).Ok);
        Assert.Equal("nghi_viec", f.Connection.ExecuteScalar<string>("SELECT trang_thai FROM NHAN_VIEN WHERE ma_tai_khoan=@current", new { current }));
        var denied = f.Commands.Act("restore_account", current, f.Values(), new Ctx(0, "staff", "Nhân viên"));
        Assert.False(denied.Ok);
    }

    [MySqlFact]
    [Trait("Category", "MySql")]
    public void EmployeeBirth_RejectsFutureOnCreateAndEditWithoutSaving()
    {
        using var f = new AccountsFixture();
        int before = f.Connection.ExecuteScalar<int>("SELECT COUNT(*) FROM TAI_KHOAN");
        var created = f.Commands.Save("employee", 0, f.Values(birth: "2099-01-01"), f.Manager);
        Assert.False(created.Ok);
        Assert.Contains("Ngày sinh không hợp lệ", created.Message);
        Assert.Equal(before, f.Connection.ExecuteScalar<int>("SELECT COUNT(*) FROM TAI_KHOAN"));
        int account = f.CreateAccount();
        int employee = f.Connection.ExecuteScalar<int>("SELECT ma_nhan_vien FROM NHAN_VIEN WHERE ma_tai_khoan=@account", new { account });
        var edited = f.Commands.Save("employee", employee, f.Values(birth: "2099-01-01"), f.Manager);
        Assert.False(edited.Ok);
        Assert.Null(f.Connection.ExecuteScalar<DateTime?>("SELECT ngay_sinh FROM NHAN_VIEN WHERE ma_nhan_vien=@employee", new { employee }));
        Assert.True(f.Commands.Save("employee", employee, f.Values(birth: DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), f.Manager).Ok);
    }

    private sealed class AccountsFixture : IDisposable
    {
        readonly TestFiles _files = new();
        readonly string _prefix = "vinh_" + Guid.NewGuid().ToString("N")[..12];
        int _next;
        public MySqlConnection Connection { get; }
        public ShopCommands Commands { get; }
        public ShopData Data { get; }
        public Ctx Manager { get; } = new(0, "vinh-regression-manager", "Quản lý");
        public int StaffRole { get; }

        public AccountsFixture()
        {
            string cs = Environment.GetEnvironmentVariable("SPORTSHOP_TEST_MYSQL")!;
            if (!new MySqlConnectionStringBuilder(cs).Database.Contains("test", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A dedicated test database is required.");
            Connection = new(cs);
            Connection.Open();
            StaffRole = Connection.ExecuteScalar<int>("SELECT ma_vai_tro FROM VAI_TRO WHERE ten_vai_tro='Nhân viên'");
            var config = new ConfigurationBuilder().AddConfiguration(_files.Config)
                .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = cs }).Build();
            Commands = new(config, _files, new DataCache());
            Data = new(config, new DataCache());
        }

        public AdminForm Values(string? email = null, string? birth = null)
        {
            string username = _prefix + ++_next;
            return new(new FormCollection(new Dictionary<string, StringValues>
            {
                ["ten_dang_nhap"] = username, ["email"] = email ?? username + "@example.test",
                ["mat_khau"] = "123456", ["ma_vai_tro"] = StaffRole.ToString(),
                ["ho_lot"] = "Kiểm thử", ["ten"] = "Vĩnh", ["ngay_sinh"] = birth ?? "",
                ["trang_thai"] = "hoat_dong", ["luong_co_ban"] = "8000000"
            }));
        }

        public int CreateAccount()
        {
            var form = Values();
            var result = Commands.Save("account", 0, form, Manager);
            Assert.True(result.Ok, result.Message);
            return Connection.ExecuteScalar<int>("SELECT ma_tai_khoan FROM TAI_KHOAN WHERE ten_dang_nhap=@username", new { username = form.S("ten_dang_nhap") });
        }

        public string Email(int id) => Connection.ExecuteScalar<string>("SELECT email FROM TAI_KHOAN WHERE ma_tai_khoan=@id", new { id })!;

        public void Dispose()
        {
            var ids = Connection.Query<int>("SELECT ma_tai_khoan FROM TAI_KHOAN WHERE LEFT(ten_dang_nhap, @length)=@prefix", new { length = _prefix.Length, prefix = _prefix }).ToArray();
            if (ids.Length > 0)
                Connection.Execute("DELETE FROM NHAN_VIEN WHERE ma_tai_khoan IN @ids; DELETE FROM KHACH_HANG WHERE ma_tai_khoan IN @ids; DELETE FROM TAI_KHOAN WHERE ma_tai_khoan IN @ids", new { ids });
            Connection.Dispose();
            _files.Dispose();
        }
    }

    private sealed class TestFiles : IWebHostEnvironment, IDisposable
    {
        public string ApplicationName { get; set; } = "AdminVinhRegressionTests";
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = Path.Combine(Path.GetTempPath(), "sportshop-vinh-" + Guid.NewGuid().ToString("N"));
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public IConfiguration Config => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Paths:Uploads"] = ContentRootPath, ["Paths:Images"] = ContentRootPath
        }).Build();
        public void Dispose() { if (Directory.Exists(ContentRootPath)) Directory.Delete(ContentRootPath, true); }
    }

    private sealed class ReportHost(string uploads) : WebApplicationFactory<AccountController>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            string cs = Environment.GetEnvironmentVariable("SPORTSHOP_TEST_MYSQL")!;
            if (!new MySqlConnectionStringBuilder(cs).Database.Contains("test", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A dedicated test database is required.");
            var repo = new DirectoryInfo(AppContext.BaseDirectory);
            while (repo is not null && !File.Exists(Path.Combine(repo.FullName, "SportShop.slnx"))) repo = repo.Parent;
            builder.UseContentRoot(Path.Combine(repo!.FullName, "Frontend", "SportShop.Admin"));
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = cs, ["Paths:Uploads"] = uploads
            }));
        }

        public HttpClient Client() => CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false, HandleCookies = true, BaseAddress = new Uri("https://localhost")
        });
    }
}

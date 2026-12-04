using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.Extensions.FileProviders;
using MySqlConnector;
using SportShop.Admin.Models;

// Giấy phép QuestPDF cho StatsPdf.cs; dùng font hệ thống (Arial) để hiện đúng tiếng Việt trong PDF.
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
QuestPDF.Settings.UseSystemFonts = true;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
builder.Configuration.AddEnvironmentVariables();

builder.Services.AddSingleton<DataCache>();
builder.Services.AddScoped<ShopData>();
builder.Services.AddSingleton<ShopCommands>();
builder.Services.AddSingleton<ReportStore>();
builder.Services.AddSingleton<SportShop.CustomerWeb.Services.LoginThrottle>();

// Cookie đăng nhập 8 giờ; mỗi yêu cầu gọi ShopData.StaffStillActive() để tài khoản bị khóa hoặc nhân viên nghỉ việc bị đăng xuất ngay.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/";
        o.AccessDeniedPath = "/";
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        o.Events.OnValidatePrincipal = async ctx =>
        {
            string? username = ctx.Principal?.FindFirst("username")?.Value;
            var db = ctx.HttpContext.RequestServices.GetRequiredService<ShopData>();
            if (username == null || !db.StaffStillActive(username))
            {
                ctx.RejectPrincipal();
                await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });
builder.Services.AddControllersWithViews(o => { o.Filters.Add(new AuthorizeFilter()); o.Filters.Add<SportShop.Admin.Controllers.LayoutDataFilter>(); });

var app = builder.Build();

// Mỗi tab trình duyệt một phiên đăng nhập (Models/TabCookies.cs, wwwroot/js/tab-session.js); phải đứng đầu để các bước sau thấy đúng cookie của tab.
app.UseMiddleware<TabCookieMiddleware>("sportshop-admin-tab");

app.Services.GetRequiredService<ShopCommands>().ReconcileCancelled();

app.Use(async (ctx, next) =>
{
    try { await next(); }
    catch (Exception ex) when (!ctx.Response.HasStarted && (ex is MySqlException || ex.Message.Contains("ConnectionStrings:Default")))
    {
        var cs = new MySqlConnectionStringBuilder();
        try { cs.ConnectionString = app.Configuration.GetConnectionString("Default") ?? ""; } catch { }
        ctx.Response.StatusCode = 503;
        ctx.Response.ContentType = "text/html; charset=utf-8";
        await ctx.Response.WriteAsync($"""
            <!DOCTYPE html><html lang="vi"><head><meta charset="utf-8"><title>Lỗi kết nối CSDL</title>
            <style>body{"{"}font-family:system-ui,sans-serif;max-width:720px;margin:48px auto;padding:0 16px;line-height:1.6{"}"}
            code{"{"}background:#f1f5f4;padding:2px 6px;border-radius:4px{"}"}</style></head><body>
            <h1>Không kết nối được MySQL</h1>
            <p>Web đang kết nối tới <code>{WebUtility.HtmlEncode(cs.Server)}:{cs.Port}</code>, CSDL <code>{WebUtility.HtmlEncode(cs.Database)}</code>, user <code>{WebUtility.HtmlEncode(cs.UserID)}</code>.</p>
            <p>Lỗi: <code>{WebUtility.HtmlEncode(ex.Message)}</code></p>
            <ol>
              <li>Kiểm tra MySQL đã chạy (dịch vụ <b>MySQL80</b> trong Services).</li>
              <li>Đã chạy script <code>Backend/Database/sports_shop.sql</code> để tạo CSDL.</li>
              <li>Kiểm tra user / mật khẩu trong <code>ConnectionStrings:Default</code> của <code>appsettings.json</code>.</li>
            </ol></body></html>
            """);
    }
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

// Lỗi 4xx/5xx không có nội dung (URL sai, NotFound()) thì chạy lại Home/StatusPage để hiện trang báo lỗi có đường quay lại, thay vì trang trắng của trình duyệt.
app.UseStatusCodePagesWithReExecute("/Home/StatusPage", "?code={0}");

var imagesDir = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, app.Configuration["Paths:Images"] ?? "../../Backend/Images"));
if (Directory.Exists(imagesDir))
    app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(imagesDir), RequestPath = "/images" });
else
    app.Logger.LogWarning("Không tìm thấy thư mục ảnh sản phẩm: {Dir}", imagesDir);

var uploadsDir = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, app.Configuration["Paths:Uploads"] ?? "../Uploads"));
Directory.CreateDirectory(uploadsDir);
app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(uploadsDir), RequestPath = "/uploads" });

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "root",
    pattern: "",
    defaults: new { controller = "Account", action = "Login" })
    .WithStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();

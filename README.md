# SPORTSHOP – Hệ thống bán hàng và quản lý khách hàng
Hệ thống cho một cửa hàng đồ thể thao, gồm web quản trị và web bán hàng, cùng sử dụng CSDL MySQL.
| Phần | Người dùng | Cổng | Tài liệu |
|---|---|---|---|
| Web Admin | Quản lý, Nhân viên | 5188 | [Frontend/SportShop.Admin](Frontend/SportShop.Admin/README.md) |
| Web bán hàng | Khách hàng | 5003 | [Frontend/SportShop.CustomerWeb](Frontend/SportShop.CustomerWeb/README.md) |
## Kiến trúc
```text
Web Admin    ──> ShopData, ShopCommands (trong SportShop.Admin) ──────> MySQL
Web bán hàng ──> SportShop.Shared ────────────────────────────────────> MySQL
```
Ảnh sản phẩm nằm ở `Backend/Images` (đường dẫn `/images`), ảnh tải lên từ Web Admin nằm ở `Frontend/Uploads` (`/uploads`).
## Công nghệ
| Phần | Công nghệ |
|---|---|
| Hai web | ASP.NET Core MVC (.NET 10), Razor |
| Dữ liệu | MySQL 8, Dapper, MySqlConnector |
| Xuất file | ClosedXML (Excel), QuestPDF (PDF) |
| Kiểm thử | xUnit |
## Cấu trúc thư mục
```text
WEBAPP_SPORT/
├── Backend/
│   ├── Database/               # Script tạo CSDL và các migration
│   ├── Images/                 # Ảnh sản phẩm gốc
│   └── SportShop.Shared/       # Nghiệp vụ dùng chung Web bán hàng
├── Frontend/
│   ├── SportShop.Admin/        # Web Admin
│   ├── SportShop.CustomerWeb/  # Web bán hàng
│   └── Uploads/                # Ảnh và báo cáo sinh ra khi chạy (git bỏ qua)
├── .vscode/                    # Task và extension gợi ý cho VS Code
└── SportShop.slnx              # Solution
```
## Chuẩn bị (làm một lần)
Yêu cầu: .NET 10 SDK và MySQL 8.
1. **Tạo CSDL:** mở MySQL Workbench, kết nối tới server, chọn File → Open SQL Script → `Backend/Database/sports_shop.sql`, bấm ⚡
   (Ctrl + Shift + Enter, chạy cả script). Kết quả đúng là schema `sports_shop` có **35 bảng**.
2. **Chạy migration:** nhấp đúp schema `sports_shop` để đặt làm mặc định, rồi chạy lần lượt các file `001` đến `012` trong `Backend/Database/Migrations` (`010`, `011` thêm đơn hàng mẫu từ 01/01/2024 để đủ 3 năm, có thể bỏ qua; `012` bổ sung để mỗi chương trình khuyến mãi có đủ 3 loại ưu đãi).
   Kết quả đúng là **43 bảng**. Nếu file `007` báo `Error Code: 1175`, chạy `SET SQL_SAFE_UPDATES = 0;` rồi chạy lại file đó.
3. **Cấu hình kết nối:** tạo file `appsettings.Local.json` đặt cạnh `appsettings.json` của `Frontend/SportShop.Admin` và `Frontend/SportShop.CustomerWeb`. Git bỏ qua file này nên mật khẩu không bị đẩy lên GitHub:
```json
{
  "ConnectionStrings": {
    "Default": "Server=localhost;Port=3306;Database=sports_shop;User=root;Password=MAT_KHAU_CUA_BAN;"
  }
}
```
**Mỗi lần bật máy:** nếu MySQL chưa chạy, mở PowerShell bằng quyền quản trị (Run as administrator) rồi chạy:
```powershell
net start MySQL80
```
| Thành phần | Địa chỉ |
|---|---|
| Web quản trị | [http://localhost:5188](http://localhost:5188) |
| Web khách hàng | [http://localhost:5003](http://localhost:5003) |
---
## 🟣 Hướng dẫn chạy bằng Visual Studio
Cần Visual Studio 2026 có workload **ASP.NET and web development**. Mở file `SportShop.slnx`.
1. Chuột phải vào **Solution 'SportShop'** → **Configure Startup Projects...**
2. Chọn **Multiple startup projects**, đặt **Start** cho `SportShop.Admin` và `SportShop.CustomerWeb`, cột Debug Target chọn **http** (tránh lỗi chứng chỉ SSL).
3. Bấm **F5** (có Debug) hoặc **Ctrl + F5** (chạy thẳng). Trình duyệt mở cả hai web.
**Dừng:** bấm **Shift + F5**. Project mở bằng Ctrl + F5 thì đóng cửa sổ console của nó.
---
## 🔵 Hướng dẫn chạy bằng Visual Studio Code
Mở thư mục `WEBAPP_SPORT` trong VS Code và cài extension **C# Dev Kit** theo gợi ý của dự án. Các lệnh dưới đây chạy trong Terminal PowerShell (Ctrl + `) tại thư mục này.
**Terminal 1 (Web quản trị):**
```powershell
dotnet run --project Frontend/SportShop.Admin --launch-profile http
```
**Terminal 2 (Web khách hàng):**
```powershell
dotnet run --project Frontend/SportShop.CustomerWeb --launch-profile http
```
Mở hai địa chỉ web ở bảng trên. Dừng web bằng **Ctrl + C** trong từng terminal.
**Chạy ngầm** (đóng terminal web vẫn chạy):
```powershell
Start-Process dotnet -ArgumentList "run --project Frontend/SportShop.Admin --launch-profile http" -WindowStyle Hidden
Start-Process dotnet -ArgumentList "run --project Frontend/SportShop.CustomerWeb --launch-profile http" -WindowStyle Hidden
```
Tắt hai web đang chạy ngầm:
```powershell
Get-NetTCPConnection -LocalPort 5188,5003 -State Listen -ErrorAction SilentlyContinue | Select-Object -ExpandProperty OwningProcess -Unique | ForEach-Object { Stop-Process -Id $_ -Force }
```
## Lỗi thường gặp
| Hiện tượng | Cách xử lý |
|---|---|
| Web Admin báo "Không kết nối được MySQL" | Chạy `net start MySQL80`, kiểm tra cổng và mật khẩu trong `appsettings.Local.json` |
| `Table '...' doesn't exist` hoặc `Unknown column '...'` | Chạy lại các migration còn thiếu trong `Backend/Database/Migrations` |
| Mã nhân viên ở góc phải sai sau khi tạo lại CSDL | Mã nằm trong cookie cũ; đăng xuất rồi đăng nhập lại |
| Build báo không chép được file `.exe` hoặc `.dll` | Dừng web đang chạy rồi build lại |
| Cổng 5188 hoặc 5003 đang dùng | Dừng lần chạy cũ rồi chạy lại |
---
## 🔑 Tài khoản demo
Dùng sau khi nạp `sports_shop.sql`. Mật khẩu đều là `123456`.
| Nơi dùng | Tài khoản | Vai trò |
|---|---|---|
| Web Admin | `admin` | Quản lý |
| Web Admin | `nv_lan`, `nv_tuan`, `nv_hoa` | Nhân viên |
| Web bán hàng | `kh_an`, `kh_chi`, `kh_khanh` | Khách hạng Vàng |
| Web bán hàng | `kh_mai` | Khách hạng Bạc |
| Web bán hàng | `kh_dung` | Khách bị khóa, dùng để thử đăng nhập bị chặn |

using SportShop.Mobile.ViewModels;

namespace SportShop.Mobile;

// Trang khuyến mãi, hiển thị đầy đủ 3 nhóm ưu đãi (Voucher, Mức hóa đơn, Sản phẩm giảm trực tiếp).
public partial class PromotionsPage : ContentPage
{
    private readonly IServiceProvider _services;
    private readonly PromotionsViewModel _vm;
    private bool _navigating;

    // Gắn IServiceProvider và PromotionsViewModel vào trang.
    public PromotionsPage(IServiceProvider services, PromotionsViewModel vm)
    {
        InitializeComponent();
        _services = services;
        BindingContext = _vm = vm;
    }

    // Tải khuyến mãi ở lần mở đầu tiên.
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!_vm.HasLoaded) await _vm.LoadAsync();
    }

    private async void OnReloadClicked(object? sender, EventArgs e) => await _vm.LoadAsync();

    // Sao chép mã; máy không cho dùng clipboard thì hiện mã để khách tự chép.
    private async void OnCopyClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: PromotionCard card }) return;
        try
        {
            await Clipboard.Default.SetTextAsync(card.Code);
            await DisplayAlertAsync("Đã sao chép", $"Mã {card.Code} đã được sao chép.", "Đóng");
        }
        catch (Exception) { await DisplayAlertAsync("Mã khuyến mãi", card.Code, "Đóng"); }
    }

    // Mở chi tiết sản phẩm giảm trực tiếp.
    private async void OnProductTapped(object? sender, TappedEventArgs e)
    {
        if (_navigating || e.Parameter is not int productId) return;
        _navigating = true;
        try
        {
            var page = _services.GetRequiredService<ProductDetailPage>();
            await Navigation.PushAsync(page);
            await page.LoadAsync(productId);
        }
        finally { _navigating = false; }
    }
}

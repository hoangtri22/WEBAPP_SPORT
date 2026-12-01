
var DB_MESSAGE = 'Chức năng này sẽ hoạt động khi hệ thống được kết nối cơ sở dữ liệu.';
var toastTimer;
// Hiện thông báo nhỏ (toast); không truyền msg thì báo chưa kết nối CSDL.
function showToast(msg) {
    var t = document.getElementById('toast');
    if (!t) return;
    t.textContent = msg || DB_MESSAGE;
    t.classList.add('show');
    clearTimeout(toastTimer);
    toastTimer = setTimeout(function () { t.classList.remove('show'); }, 2800);
}

var SOON_MESSAGE = 'Chức năng này đang được phát triển.';
// Nút có data-needs-db: chưa kết nối CSDL (body data-db) thì báo lỗi; đã kết nối thì chỉ nút submit được chạy, nút khác báo đang phát triển.
document.addEventListener('click', function (e) {
    var el = e.target.closest('[data-needs-db]');
    if (!el) return;
    var connected = document.body.dataset.db === 'true';
    if (connected && el.type === 'submit') return;
    e.preventDefault();
    e.stopPropagation();
    showToast(connected ? SOON_MESSAGE : DB_MESSAGE);
}, true);

// Thanh tìm kiếm: mở/đóng bằng nút hoặc Ctrl+K; Enter chuyển đến /Shop?q=... (ShopController.Index).
(function () {
    var bar = document.getElementById('shopSearch');
    if (!bar) return;
    var input = document.getElementById('shopSearchInput');
    // Bật tắt thanh tìm kiếm.
    function toggle(open) {
        bar.hidden = !(open === undefined ? bar.hidden : open);
        if (!bar.hidden) input.focus();
    }
    ['searchToggle', 'searchToggleMobile'].forEach(function (id) {
        var b = document.getElementById(id);
        if (b) b.addEventListener('click', function () { toggle(); });
    });
    // Gửi biểu mẫu (Enter) chuyển đến /Shop?q=...; chưa kết nối CSDL hoặc chưa nhập gì thì không gửi.
    bar.addEventListener('submit', function (e) {
        if (document.body.dataset.db !== 'true') { e.preventDefault(); showToast(); }
        else if (!input.value.trim()) e.preventDefault();
    });
    document.addEventListener('keydown', function (e) {
        if (e.key === 'Escape') toggle(false);
        if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); toggle(true); }
    });
})();

// Nút yêu thích: chỉ đổi giao diện, chưa lưu dữ liệu.
document.querySelectorAll('.heart').forEach(function (b) {
    b.addEventListener('click', function () { b.classList.toggle('liked'); });
});
// Tab sản phẩm nổi bật: chỉ đổi nút đang chọn.
document.querySelectorAll('#productTabs button').forEach(function (b) {
    b.addEventListener('click', function () {
        document.querySelectorAll('#productTabs button').forEach(function (x) { x.classList.toggle('active', x === b); });
    });
});

// Nút giỏ hàng trên thẻ sản phẩm (CartController.QuickAdd) gửi bằng fetch, nhận JSON { ok, message, count }, không tải lại trang: hiện khung thông báo (showCartNotice) và cập nhật số lượng trên biểu tượng giỏ. Lỗi mạng thì gửi biểu mẫu như bình thường. Nút "Thêm vào giỏ" ở trang chi tiết gửi biểu mẫu bình thường (tải lại trang, _Layout hiện cùng khung thông báo).
document.addEventListener('submit', function (e) {
    var form = e.target;
    if (!form.classList || !form.classList.contains('quick-cart-form')) return;
    e.preventDefault();
    var btn = form.querySelector('.quick-cart');
    if (btn) { if (btn.disabled) return; btn.disabled = true; }
    var info = cardInfo(form);
    fetch(form.action, { method: 'POST', body: new FormData(form), headers: { 'X-Requested-With': 'XMLHttpRequest' }, credentials: 'same-origin' })
        .then(function (r) { if (!r.ok) throw new Error('http'); return r.json(); })
        .then(function (d) {
            showCartNotice(d.ok, d.ok ? 'Đã thêm vào giỏ hàng' : 'Chưa thêm được vào giỏ', d.ok ? info.text : d.message, info.image);
            if (typeof d.count === 'number') setCartCount(d.count);
        })
        .catch(function () { form.submit(); })
        .then(function () { if (btn) btn.disabled = false; });
});

// Tên, hình và dòng mô tả của sản phẩm vừa bấm ở thẻ sản phẩm.
function cardInfo(form) {
    var card = form.closest('.shop-product-card');
    var name = card && card.querySelector('h3') ? card.querySelector('h3').textContent.trim() : '';
    var img = card && card.querySelector('.shop-product-image img');
    return { text: name, image: img ? img.getAttribute('src') : '' };
}

var noticeTimer;
// Khung thông báo thêm vào giỏ: hình nhỏ, tiêu đề, tên sản phẩm và nút "Xem giỏ hàng"; ok = false thì báo lỗi màu cam. Tự ẩn sau vài giây, đóng được bằng dấu x.
function showCartNotice(ok, title, text, image) {
    var box = document.getElementById('cartNotice');
    if (!box) {
        box = document.createElement('div');
        box.id = 'cartNotice';
        box.setAttribute('role', 'status');
        box.setAttribute('aria-live', 'polite');
        document.body.appendChild(box);
    }
    box.innerHTML = '';
    box.className = 'cart-notice ' + (ok ? 'ok' : 'err');
    var icon = document.createElement('span');
    icon.className = 'cart-notice-icon';
    icon.innerHTML = ok
        ? '<svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"><path d="M20 6 9 17l-5-5"/></svg>'
        : '<svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"><path d="M12 8v5M12 17h.01"/><circle cx="12" cy="12" r="9"/></svg>';
    box.appendChild(icon);
    if (ok && image) {
        var thumb = document.createElement('img');
        thumb.className = 'cart-notice-img';
        thumb.alt = '';
        thumb.src = image;
        thumb.onerror = function () { thumb.remove(); };
        box.appendChild(thumb);
    }
    var body = document.createElement('div');
    body.className = 'cart-notice-body';
    var h = document.createElement('strong');
    h.textContent = title;
    var p = document.createElement('span');
    p.textContent = text || '';
    body.appendChild(h);
    body.appendChild(p);
    if (ok) {
        var link = document.createElement('a');
        link.href = '/Cart';
        link.textContent = 'Xem giỏ hàng';
        body.appendChild(link);
    }
    box.appendChild(body);
    var close = document.createElement('button');
    close.type = 'button';
    close.className = 'cart-notice-close';
    close.setAttribute('aria-label', 'Đóng');
    close.textContent = '×';
    close.addEventListener('click', function () { box.classList.remove('show'); });
    box.appendChild(close);
    void box.offsetWidth;
    box.classList.add('show');
    clearTimeout(noticeTimer);
    noticeTimer = setTimeout(function () { box.classList.remove('show'); }, 4500);
}

// Cập nhật số lượng trên biểu tượng giỏ ở đầu trang và ở thanh menu điện thoại.
function setCartCount(n) {
    document.querySelectorAll('.cart-button').forEach(function (a) {
        var badge = a.querySelector('.cart-count');
        if (n > 0) {
            if (!badge) { badge = document.createElement('i'); badge.className = 'cart-count'; a.appendChild(badge); }
            badge.textContent = n;
        } else if (badge) badge.remove();
    });
    document.querySelectorAll('.shop-mobile-nav a[href$="/Cart"] span').forEach(function (s) { s.textContent = 'Giỏ hàng' + (n > 0 ? ' (' + n + ')' : ''); });
}


var DB_MESSAGE = 'Chức năng này sẽ hoạt động khi hệ thống được kết nối cơ sở dữ liệu.';
var toastTimer;
// Hiện thông báo nhỏ (toast) ở góc phải, ngay dưới thanh đầu trang (.shop-header) để không che menu; không truyền msg thì báo chưa kết nối CSDL.
function showToast(msg) {
    var t = document.getElementById('toast');
    if (!t) return;
    var bar = document.querySelector('.shop-header'), edge = bar ? bar.getBoundingClientRect().bottom : 0;
    t.style.top = Math.max(0, edge) + 12 + 'px';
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

// Nút yêu thích: chỉ đổi giao diện, chưa lưu dữ liệu (dùng delegation để hoạt động cả với thẻ tải động).
document.addEventListener('click', function (e) {
    var heart = e.target.closest('.heart');
    if (heart) heart.classList.toggle('liked');
});
// Tab sản phẩm nổi bật: đổi nút đang chọn và lọc sản phẩm theo danh mục.
(function () {
    var tabs = document.getElementById('productTabs');
    var grid = document.getElementById('featuredProducts');
    if (!tabs || !grid) return;
    var url = tabs.dataset.url;
    var cache = { '': grid.innerHTML };
    var reqId = 0;
    tabs.querySelectorAll('button').forEach(function (b) {
        b.addEventListener('click', function () {
            tabs.querySelectorAll('button').forEach(function (x) { x.classList.toggle('active', x === b); });
            var cat = b.dataset.cat || '';
            if (document.body.dataset.db !== 'true') {
                grid.querySelectorAll('.shop-product-card').forEach(function (card) {
                    var typeEl = card.querySelector('.shop-product-info span');
                    var typeText = typeEl ? typeEl.textContent.toLowerCase() : '';
                    card.style.display = (!cat || typeText.indexOf(cat.toLowerCase()) !== -1) ? '' : 'none';
                });
                return;
            }
            if (!url) return;
            if (Object.prototype.hasOwnProperty.call(cache, cat)) {
                grid.innerHTML = cache[cat];
                return;
            }
            var id = ++reqId;
            grid.style.opacity = '0.55';
            fetch(url + (cat ? '?cat=' + encodeURIComponent(cat) : ''), { headers: { 'X-Requested-With': 'XMLHttpRequest' }, credentials: 'same-origin' })
                .then(function (r) { if (!r.ok) throw new Error('http'); return r.text(); })
                .then(function (html) {
                    cache[cat] = html;
                    if (id === reqId) grid.innerHTML = html;
                })
                .catch(function () { showToast('Không tải được danh sách sản phẩm.'); })
                .then(function () { if (id === reqId) grid.style.opacity = ''; });
        });
    });
})();

// Nút giỏ trên thẻ sản phẩm gửi CartController.QuickAdd bằng fetch, nhận JSON { ok, message, count }: hiện showCartNotice và cập nhật số trên biểu tượng giỏ, không tải lại trang; lỗi mạng thì gửi biểu mẫu thường.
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

// Hàng nút lọc ở trang cửa hàng (Views/Shared/_AdvancedSearch.cshtml): bấm nút mở bảng chọn, bấm ra ngoài hoặc ESC thì đóng; Áp dụng gửi biểu mẫu GET đến /Shop.
(function () {
    var form = document.getElementById('shopFilter');
    if (!form) return;
    var backdrop = document.createElement('div');
    backdrop.className = 'sf-backdrop';
    document.body.appendChild(backdrop);
    var current = null;

    // Đóng bảng chọn đang mở.
    function close() {
        if (!current) return;
        current.pop.hidden = true;
        current.btn.classList.remove('open');
        current.btn.setAttribute('aria-expanded', 'false');
        backdrop.classList.remove('show');
        current = null;
    }
    // Mở bảng chọn của một nút lọc (đóng bảng khác trước).
    function open(btn) {
        var pop = form.querySelector('[data-pop-for="' + btn.dataset.pop + '"]');
        if (!pop) return;
        if (current && current.btn === btn) { close(); return; }
        close();
        pop.hidden = false;
        btn.classList.add('open');
        btn.setAttribute('aria-expanded', 'true');
        backdrop.classList.add('show');
        current = { btn: btn, pop: pop };
    }

    form.querySelectorAll('[data-pop]').forEach(function (btn) {
        btn.setAttribute('aria-expanded', 'false');
        btn.addEventListener('click', function (e) { e.stopPropagation(); open(btn); });
    });
    form.querySelectorAll('.sf-pop').forEach(function (pop) {
        pop.addEventListener('click', function (e) { e.stopPropagation(); });
    });
    document.addEventListener('click', close);
    document.addEventListener('keydown', function (e) { if (e.key === 'Escape') close(); });

    // Nút Bỏ chọn: đưa các lựa chọn trong bảng về mặc định (ô "Tất cả", tắt công tắc Ẩn, xóa ô nhập) rồi gửi lại.
    form.querySelectorAll('.sf-clear').forEach(function (b) {
        b.addEventListener('click', function () {
            var pop = b.closest('.sf-pop');
            pop.querySelectorAll('input').forEach(function (i) {
                if (i.type === 'radio') i.checked = i.value === '' || i.value === 'false';
                else if (i.type === 'checkbox') i.checked = false;
                else i.value = '';
            });
            form.requestSubmit();
        });
    });

    // Khoảng giá có sẵn: chọn thì điền ô Từ / Đến; gõ vào ô thì chuyển sang "Tự nhập".
    var min = form.querySelector('input[name="min"]'), max = form.querySelector('input[name="max"]');
    form.querySelectorAll('input[name="_price"]').forEach(function (r) {
        r.addEventListener('change', function () {
            if (r.dataset.custom) { min.focus(); return; }
            min.value = r.dataset.min || '';
            max.value = r.dataset.max || '';
        });
    });
    [min, max].forEach(function (i) {
        if (i) i.addEventListener('input', function () { var c = form.querySelector('input[name="_price"][data-custom]'); if (c) c.checked = true; });
    });

    // Trước khi gửi, bỏ các ô trống và anyq=false (mặc định) để đường dẫn kết quả gọn, nút × trên nhãn bộ lọc vẫn đúng.
    form.addEventListener('submit', function () {
        form.querySelectorAll('input[name], select[name]').forEach(function (i) {
            var off = (i.type === 'radio' || i.type === 'checkbox') ? !i.checked : false;
            if (!off && (i.value === '' || (i.name === 'anyq' && i.value === 'false') || (i.name === 'sort' && i.value === 'new'))) i.disabled = true;
        });
    });

    // Quay lại trang bằng nút Back (bộ nhớ đệm trình duyệt) thì bật lại các ô đã tắt lúc gửi.
    window.addEventListener('pageshow', function () { form.querySelectorAll('[disabled]').forEach(function (i) { i.disabled = false; }); });

    // Link "Tìm kiếm nâng cao" ở thanh tìm kiếm đầu trang (?adv=1) mở sẵn bảng Tùy chọn khác.
    if (form.dataset.open) {
        var b = form.querySelector('[data-pop="' + form.dataset.open + '"]');
        if (b) open(b);
    }
})();

// Ô chữ có maxlength (trừ mật khẩu, tìm kiếm, chỉ đọc, ô trong vùng data-no-count) hiện dòng nhỏ "n/tối đa ký tự" ngay dưới, kể cả form tải sau; ô trong khung viền thì đặt dưới khung, ô trong hàng ngang thì bọc chung để không lệch cột.
(function () {
    var sel = 'input[maxlength]:not([type=password]):not([type=search]):not([type=hidden]):not([readonly]):not(.sf-text), textarea[maxlength]';
    function attach(el) {
        var max = parseInt(el.getAttribute('maxlength'), 10);
        if (el.dataset.counted || !(max > 0) || el.closest('[data-no-count="1"]')) return;
        el.dataset.counted = '1';
        var c = document.createElement('small');
        c.className = 'char-count';
        function update() {
            var n = el.value.length;
            c.textContent = n.toLocaleString('vi-VN') + '/' + max.toLocaleString('vi-VN') + ' ký tự';
            c.classList.toggle('full', n >= max);
        }
        el.addEventListener('input', update);
        el.addEventListener('change', update);
        var p = el.parentElement, ps = p && getComputedStyle(p);
        var row = ps && ((ps.display.indexOf('flex') >= 0 && ps.flexDirection.indexOf('row') === 0) || (ps.display.indexOf('grid') >= 0 && ps.gridTemplateColumns.split(' ').length > 1));
        if (row && parseFloat(ps.borderBottomWidth) > 0) p.insertAdjacentElement('afterend', c);
        else if (row && p.querySelectorAll(':scope > :not([type=hidden])').length > 1) {
            var w = document.createElement('span'), es = getComputedStyle(el);
            w.className = 'char-wrap';
            w.style.flex = es.flex;
            w.style.gridColumn = es.gridColumnStart + ' / ' + es.gridColumnEnd;
            el.insertAdjacentElement('beforebegin', w);
            w.appendChild(el);
            w.appendChild(c);
        } else el.insertAdjacentElement('afterend', c);
        update();
    }
    function scan(root) {
        if (root.matches && root.matches(sel)) attach(root);
        if (root.querySelectorAll) root.querySelectorAll(sel).forEach(attach);
    }
    scan(document);
    new MutationObserver(function (list) {
        list.forEach(function (m) { m.addedNodes.forEach(function (n) { if (n.nodeType === 1) scan(n); }); });
    }).observe(document.body, { childList: true, subtree: true });
    document.addEventListener('reset', function (e) { setTimeout(function () { e.target.querySelectorAll('[data-counted]').forEach(function (el) { el.dispatchEvent(new Event('change')); }); }); }, true);
})();

// Biểu mẫu POST của web khách (giỏ, hồ sơ, đổi mật khẩu, hủy đơn, đánh giá, phản hồi, khảo sát) gửi bằng fetch rồi thay nội dung bằng softSwap() thay vì tải lại trang; bỏ qua đăng nhập, đăng ký, đặt hàng.
document.addEventListener('submit', function (e) {
    var form = e.target;
    if (e.defaultPrevented || !form.matches || (form.getAttribute('method') || '').toLowerCase() !== 'post') return;
    var action = new URL(form.getAttribute('action') || location.href, location.href).href;
    if (form.matches('.customer-auth-form, .quick-cart-form, [data-full-submit], [target]') || /\/Cart\/Checkout$/i.test(new URL(action).pathname)) return;
    e.preventDefault();
    var data = new FormData(form);
    if (e.submitter && e.submitter.name) data.append(e.submitter.name, e.submitter.value);
    var buttons = form.querySelectorAll('button, [type=submit]');
    buttons.forEach(function (b) { b.disabled = true; });
    fetch(action, { method: 'POST', body: data, credentials: 'same-origin' })
        .then(function (r) { return r.text().then(function (html) { return { url: r.url, html: html }; }); })
        .then(function (res) { if (!softSwap(res.html, res.url)) location.assign(res.url); })
        .catch(function () {
            buttons.forEach(function (b) { b.disabled = false; });
            showToast('Không kết nối được máy chủ, vui lòng thử lại.');
        });
});
var softPushed = false;
// Thay main.shop-main / main.customer-content bằng bản máy chủ trả về, cập nhật số giỏ, tên tài khoản, địa chỉ và chạy lại script riêng của trang (cả thông báo TempData); khác bố cục thì trả false.
function softSwap(html, url) {
    var doc = new DOMParser().parseFromString(html, 'text/html');
    var sel = document.querySelector('main.customer-content') ? 'main.customer-content' : 'main.shop-main';
    var cur = document.querySelector(sel), fresh = doc.querySelector(sel);
    if (!cur || !fresh) return false;
    var samePage = new URL(url, location.href).pathname === location.pathname, y = window.scrollY;
    cur.innerHTML = fresh.innerHTML;
    document.title = doc.title;
    var count = doc.querySelector('.cart-button .cart-count');
    setCartCount(count ? parseInt(count.textContent, 10) || 0 : 0);
    var nameNew = doc.querySelector('.account-name'), nameOld = document.querySelector('.account-name');
    if (nameNew && nameOld) nameOld.innerHTML = nameNew.innerHTML;
    if (url && url !== location.href) {
        history.pushState(null, '', url);
        if (!softPushed) { softPushed = true; window.addEventListener('popstate', function () { location.reload(); }); }
    }
    var after = false;
    doc.querySelectorAll('body script').forEach(function (old) {
        if (/\/js\/shop\.js/.test(old.getAttribute('src') || '')) { after = true; return; }
        if (!after) return;
        var src = old.getAttribute('src');
        if (src && document.querySelector('script[src="' + src + '"]')) return;
        var s = document.createElement('script');
        if (src) s.src = src; else s.textContent = old.textContent;
        document.body.appendChild(s);
        if (!src) s.remove();
    });
    window.scrollTo(0, samePage ? y : 0);
    return true;
}

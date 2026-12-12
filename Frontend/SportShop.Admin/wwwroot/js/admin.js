
// Giữ lựa chọn thu gọn menu khi tải lại; mặc định thu gọn ở màn 901–1280px để bảng và khung chi tiết đủ chỗ; trang có data-fold-nav (Thống kê) luôn mở ở dạng thu gọn, bấm nút chỉ đổi tạm, không lưu.
(function () {
    var key = 'sportshop-admin-nav-collapsed';
    var preferred = null;
    try { preferred = localStorage.getItem(key); } catch (e) { }
    var mid = window.matchMedia('(min-width: 901px) and (max-width: 1280px)'), fold = document.querySelector('[data-fold-nav]') ? true : null;
    function fit() {
        document.body.classList.toggle('collapsed', window.innerWidth > 900 && (fold !== null ? fold : preferred === null ? mid.matches : preferred === 'true'));
    }
    function remember(collapsed) {
        if (fold !== null) { fold = collapsed; document.body.classList.toggle('collapsed', collapsed); return; }
        preferred = String(collapsed);
        document.body.classList.toggle('collapsed', collapsed);
        try { localStorage.setItem(key, preferred); } catch (e) { }
    }
    document.querySelectorAll('.js-nav-toggle').forEach(function (btn) {
        btn.addEventListener('click', function () {
            if (window.innerWidth <= 900) document.body.classList.toggle('nav-open');
            else remember(!document.body.classList.contains('collapsed'));
        });
    });
    // Bấm logo khi sidebar đang thu gọn thì mở lại và lưu lựa chọn.
    document.querySelectorAll('.brand-mark').forEach(function (logo) {
        logo.addEventListener('click', function () {
            if (window.innerWidth > 900 && document.body.classList.contains('collapsed')) remember(false);
        });
    });
    fit();
    mid.addEventListener('change', fit);
    window.matchMedia('(max-width: 900px)').addEventListener('change', fit);
})();
// Bấm ngoài menu thì đóng ngăn menu.
document.addEventListener('click', function (e) {
    if (document.body.classList.contains('nav-open') && !e.target.closest('.sidebar') && !e.target.closest('.js-nav-toggle'))
        document.body.classList.remove('nav-open');
});

var toastTimer;
// Hiện thông báo nhỏ (toast) ở góc phải, ngay dưới thanh trên cùng (.topbar) để không che thanh đó; isError = true thì hiện kiểu lỗi và lâu hơn.
function showToast(msg, isError) {
    var t = document.getElementById('toast');
    if (!t) return;
    var bar = document.querySelector('.topbar'), edge = bar ? bar.getBoundingClientRect().bottom : 0;
    t.style.top = Math.max(0, edge) + 12 + 'px';
    t.textContent = msg;
    t.classList.toggle('error', !!isError);
    t.classList.add('show');
    clearTimeout(toastTimer);
    toastTimer = setTimeout(function () { t.classList.remove('show'); }, isError ? 6000 : 3200);
}
// Hiện lại thông báo lưu trong sessionStorage ("flash") sau khi trang tải lại.
try {
    var flash = sessionStorage.getItem('flash');
    if (flash) { sessionStorage.removeItem('flash'); setTimeout(function () { showToast(flash); }, 150); }
} catch (e) { }

// Ô chọn sản phẩm của dòng đơn hàng: gõ mã SP / BT hoặc tên (không phân biệt dấu, SearchKit.matches()) để lọc danh sách, chọn thì gán vào select ẩn .js-variant và bắn change để tính tiền.
function productPicker(line) {
    var select = line.querySelector('.js-variant'), input = line.querySelector('.p-pick-input'), list = line.querySelector('.p-pick-list');
    if (!select || !input || !list) return;
    var MAX = 60, items = [], at = -1;
    var opts = Array.prototype.filter.call(select.options, function (o) { return o.value; });
    var match = window.SearchKit ? SearchKit.matches : function (t, q) { return t.toLowerCase().indexOf(q.toLowerCase()) >= 0; };
    list.id = 'pick-' + Math.random().toString(36).slice(2);
    input.setAttribute('aria-controls', list.id);
    // Tên đang chọn trong select ẩn, rỗng khi chưa chọn.
    function chosenLabel() { var o = select.selectedOptions[0]; return o && o.value ? o.textContent.trim() : ''; }
    // Dựng danh sách gợi ý theo từ khóa: giá bán, tồn kho từ data-info; tối đa MAX dòng để danh sách gọn.
    function render() {
        var q = input.value.trim(), hits = opts.filter(function (o) { return match(o.textContent + ' ' + (o.dataset.code || ''), q); });
        items = hits.slice(0, MAX);
        list.textContent = '';
        items.forEach(function (o, i) {
            var p = (o.dataset.info || '').split('|'), stock = parseInt(p[1], 10) || 0, li = document.createElement('li');
            li.className = 'p-pick-item' + (stock <= 0 ? ' out' : '') + (o.value === select.value ? ' sel' : '');
            li.setAttribute('role', 'option');
            li.id = list.id + '-' + i;
            li.innerHTML = '<span></span><small></small>';
            li.firstChild.textContent = o.textContent.trim() + ' · ' + (o.dataset.code || '');
            li.lastChild.textContent = money(parseFloat(p[0]) || 0) + ' · ' + (stock > 0 ? 'Tồn ' + stock : 'Hết hàng');
            li.addEventListener('mousedown', function (e) { e.preventDefault(); choose(o); });
            list.appendChild(li);
        });
        if (items.length === 0) list.innerHTML = '<li class="p-pick-none">Không tìm thấy sản phẩm phù hợp.</li>';
        else if (hits.length > MAX) { var more = document.createElement('li'); more.className = 'p-pick-none'; more.textContent = 'Còn ' + (hits.length - MAX) + ' sản phẩm khác, gõ thêm để thu hẹp.'; list.appendChild(more); }
        at = items.length ? 0 : -1;
        mark();
        list.hidden = false;
        input.setAttribute('aria-expanded', 'true');
    }
    // Tô dòng đang trỏ bằng phím lên / xuống.
    function mark() {
        Array.prototype.forEach.call(list.querySelectorAll('.p-pick-item'), function (li, i) { li.classList.toggle('on', i === at); if (i === at) li.scrollIntoView({ block: 'nearest' }); });
        if (at >= 0) input.setAttribute('aria-activedescendant', list.id + '-' + at); else input.removeAttribute('aria-activedescendant');
    }
    // Đóng danh sách; trả ô nhập về tên đang chọn để không lệch với giá trị sẽ gửi đi.
    function close() {
        list.hidden = true;
        input.setAttribute('aria-expanded', 'false');
        if (input.value.trim() === '') { if (select.value) { select.value = ''; select.dispatchEvent(new Event('change')); } }
        else input.value = chosenLabel();
    }
    // Chọn một biến thể: gán select ẩn rồi bắn change để admin.js tính tiền và giới hạn số lượng theo tồn.
    function choose(o) {
        select.value = o.value;
        input.value = chosenLabel();
        select.dispatchEvent(new Event('change'));
        list.hidden = true;
        input.setAttribute('aria-expanded', 'false');
    }
    input.addEventListener('focus', function () { input.select(); render(); });
    input.addEventListener('input', render);
    input.addEventListener('blur', close);
    input.addEventListener('keydown', function (e) {
        if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
            e.preventDefault();
            if (list.hidden) { render(); return; }
            if (items.length) { at = (at + (e.key === 'ArrowDown' ? 1 : -1) + items.length) % items.length; mark(); }
        } else if (e.key === 'Enter') {
            if (!list.hidden && at >= 0) { e.preventDefault(); choose(items[at]); }
        } else if (e.key === 'Escape' && !list.hidden) { e.preventDefault(); e.stopPropagation(); input.value = chosenLabel(); list.hidden = true; input.setAttribute('aria-expanded', 'false'); }
    });
    input.value = chosenLabel();
}

// Lấy token chống giả mạo từ input __RequestVerificationToken trong trang.
function antiToken() {
    var t = document.querySelector('input[name="__RequestVerificationToken"]');
    return t ? t.value : '';
}
// Gửi FormData (kèm token chống giả mạo) đến các action của CrudController bằng fetch, nhận JSON {ok, message}.
function postForm(url, data) {
    if (!data.has('__RequestVerificationToken')) data.append('__RequestVerificationToken', antiToken());
    return fetch(url, { method: 'POST', body: data, credentials: 'same-origin' })
        .then(function (r) {
            if (r.redirected || r.status === 401) { location.reload(); throw new Error('login'); }
            return r.json();
        })
        .catch(function (e) {
            if (e.message === 'login') throw e;
            return { ok: false, message: 'Không kết nối được máy chủ, vui lòng thử lại.' };
        });
}
// Xử lý JSON trả về: thành công thì đóng ngăn trượt, nạp lại nội dung bằng softRefresh() và hiện thông báo; nạp không được mới tải lại cả trang (thông báo giữ qua sessionStorage).
function handleResult(res, onFail) {
    if (res.ok) {
        closeDrawer();
        softRefresh().then(function () { showToast(res.message); }, function () {
            try { sessionStorage.setItem('flash', res.message); } catch (e) { }
            location.reload();
        });
    } else if (onFail) onFail(res.message);
    else showToast(res.message, true);
}
// Đọc lại trang hiện tại bằng fetch rồi thay main.content và số trên menu trái, giữ vị trí cuộn, ô tìm kiếm và trang đang xem của bảng, thay cho location.reload() để trang không nháy, không nhảy lên đầu.
function softRefresh() {
    var main = document.querySelector('main.content');
    if (!main) return Promise.reject(new Error('main'));
    var tables = Array.prototype.map.call(main.querySelectorAll('.dtable'), function (card) { return card._state ? { q: card._state.q, page: card._state.page } : null; });
    return fetch(location.href, { credentials: 'same-origin', cache: 'no-store' })
        .then(function (r) { if (!r.ok || r.redirected) throw new Error('refresh'); return r.text(); })
        .then(function (html) {
            var doc = new DOMParser().parseFromString(html, 'text/html'), fresh = doc.querySelector('main.content');
            if (!fresh) throw new Error('refresh');
            var y = window.scrollY;
            main.innerHTML = fresh.innerHTML;
            var navNew = doc.querySelectorAll('.sidebar .nav-item'), navOld = document.querySelectorAll('.sidebar .nav-item');
            if (navNew.length === navOld.length) navOld.forEach(function (a, i) { a.innerHTML = navNew[i].innerHTML; });
            initDtables(main);
            main.querySelectorAll('.dtable').forEach(function (card, i) {
                var st = tables[i];
                if (!st || !card._state) return;
                var input = card.querySelector('.search input');
                if (input) input.value = st.q;
                card._state.q = st.q; card._state.page = st.page; card._render();
            });
            pagePlainTables(main);
            runPageScripts(doc);
            document.dispatchEvent(new CustomEvent('content-refreshed'));
            window.scrollTo(0, y);
        });
}
// Chạy lại các script riêng của trang (phần @section Scripts, nằm sau admin.js) trong bản HTML mới để gắn sự kiện cho nội dung vừa thay; file script đã nạp thì bỏ qua.
function runPageScripts(doc) {
    var after = false;
    doc.querySelectorAll('body script').forEach(function (old) {
        if (/\/js\/admin\.js/.test(old.getAttribute('src') || '')) { after = true; return; }
        if (!after) return;
        var src = old.getAttribute('src');
        if (src && document.querySelector('script[src="' + src + '"]')) return;
        var s = document.createElement('script');
        if (src) s.src = src; else s.textContent = old.textContent;
        document.body.appendChild(s);
        if (!src) s.remove();
    });
}
// Đọc lại chi tiết QLHD sau khi lưu; giữ khung, vị trí cuộn và trang sản phẩm đang xem.
function refreshInvoiceDetail(detail, full) {
    var url = detail.dataset.detailUrl;
    document.dispatchEvent(new CustomEvent('invoice-status-updated', { detail: { url: url } }));
    return fetch(url, { credentials: 'same-origin', cache: 'no-store' })
        .then(function (response) {
            if (!response.ok || response.redirected) throw new Error('refresh');
            return response.text();
        })
        .then(function (html) {
            var fresh = new DOMParser().parseFromString(html, 'text/html').querySelector('.invoice-detail');
            if (!fresh) throw new Error('refresh');
            document.dispatchEvent(new CustomEvent('invoice-status-updated', { detail: { url: url, html: html } }));
            if (!detail.isConnected) return;
            var panel = detail.closest('.peek');
            var scrollTop = panel && panel.scrollTop;
            if (full) {
                var activePage = detail.querySelector('.pager button.on');
                var page = activePage && activePage.textContent;
                if (panel) fresh.querySelectorAll('.back, .head-actions, .eyebrow, script').forEach(function (n) { n.remove(); });
                detail.innerHTML = fresh.innerHTML;
                pagePlainTables(detail);
                if (page) Array.prototype.find.call(detail.querySelectorAll('.pager button'), function (b) {
                    return b.textContent === page;
                })?.click();
            } else ['.page-sub', '.inline-form', '.kv'].forEach(function (selector) {
                var oldParts = detail.querySelectorAll(selector);
                var newParts = fresh.querySelectorAll(selector);
                oldParts.forEach(function (part, i) {
                    if (newParts[i]) part.replaceWith(document.importNode(newParts[i], true));
                });
            });
            if (panel) panel.scrollTop = scrollTop;
        })
        .catch(function () {
            showToast('Đã lưu, nhưng chưa tải được thông tin mới. Vui lòng mở lại chi tiết hóa đơn.', true);
        });
}
// Đồng bộ dòng hóa đơn sau khi sửa, giữ nguyên bộ lọc, phân trang và dòng đang chọn.
function refreshInvoiceRow(url) {
    var workspace = document.querySelector('.invoice-workspace');
    if (!workspace) return Promise.resolve();
    return fetch(location.href, { credentials: 'same-origin', cache: 'no-store' })
        .then(function (r) { if (!r.ok || r.redirected) throw new Error('refresh'); return r.text(); })
        .then(function (html) {
            var fresh = new DOMParser().parseFromString(html, 'text/html');
            var source = Array.prototype.find.call(fresh.querySelectorAll('.invoice-workspace tr[data-peek]'), function (r) { return r.getAttribute('data-peek') === url; });
            var row = Array.prototype.find.call(workspace.querySelectorAll('tr[data-peek]'), function (r) { return r.getAttribute('data-peek') === url; });
            if (!source || !row) throw new Error('refresh');
            row.innerHTML = source.innerHTML;
            row.dataset.f = source.dataset.f;
            row._f = JSON.parse(source.dataset.f || '{}');
            if (source.hasAttribute('data-search')) row.dataset.search = source.dataset.search;
            else row.removeAttribute('data-search');
        })
        .catch(function () { showToast('Đã lưu, nhưng chưa cập nhật được danh sách hóa đơn. Vui lòng tải lại khi cần.', true); });
}
// Lưu trạng thái trong QLHD qua /Crud/Save và cập nhật tại chỗ.
function saveInvoiceStatus(quick, data) {
    var detail = quick.closest('.invoice-detail');
    quick.disabled = true;
    postForm('/Crud/Save?entity=' + quick.dataset.quick + '&id=' + quick.dataset.id, data)
        .then(function (res) {
            if (!res.ok) { showToast(res.message, true); return; }
            showToast(res.message);
            return refreshInvoiceDetail(detail, false);
        })
        .finally(function () { if (quick.isConnected) quick.disabled = false; });
}
var money = function (n) { return (Math.round(n) || 0).toLocaleString('vi-VN') + 'đ'; };

var drawer = document.getElementById('drawer'), backdrop = document.getElementById('drawerBackdrop');
// Đóng ngăn trượt biểu mẫu và xóa nội dung sau hiệu ứng.
function closeDrawer() {
    if (!drawer) return;
    drawer.classList.remove('open'); backdrop.classList.remove('open');
    setTimeout(function () {
        if (drawer.classList.contains('open')) return;
        drawer.classList.remove('wide');
        drawer.hidden = true; backdrop.hidden = true; drawer.innerHTML = '';
    }, 200);
}
// Mở ngăn trượt biểu mẫu: tải HTML từ /Crud/Form (CrudController.Form) rồi khởi tạo bằng initForm().
function openDrawer(entity, id, parent, mode, invoiceDetail) {
    if (!drawer) return;
    var q = 'entity=' + encodeURIComponent(entity) + '&id=' + (id || 0) + '&parent=' + (parent || 0) + '&mode=' + (mode || 'create');
    fetch('/Crud/Form?' + q, { credentials: 'same-origin' })
        .then(function (r) { return r.text().then(function (t) { return { html: t, type: r.headers.get('Content-Type') || '' }; }); })
        .then(function (r) {
            if (r.type.indexOf('text/plain') === 0) { showToast(r.html, true); return; }
            drawer.classList.toggle('wide', entity === 'promotion');
            drawer.innerHTML = r.html;
            drawer.hidden = false; backdrop.hidden = false;
            setTimeout(function () { drawer.classList.add('open'); backdrop.classList.add('open'); }, 20);
            var form = drawer.querySelector('form');
            if (form && entity === 'order' && mode === 'edit') form.invoiceDetail = invoiceDetail;
            initForm(form);
        })
        .catch(function () { showToast('Không mở được biểu mẫu, vui lòng thử lại.', true); });
}
if (backdrop) backdrop.addEventListener('click', closeDrawer);
document.addEventListener('keydown', function (e) { if (e.key === 'Escape') closeDrawer(); });

// Nút data-crud (thêm/sửa/xem → openDrawer(), xóa → /Crud/Delete), data-act (→ /Crud/Act) và data-quick (→ /Crud/Save, kèm lý do hủy khi ô lý do đang hiện).
document.addEventListener('click', function (e) {
    if (e.target.closest('.js-drawer-close')) { closeDrawer(); return; }

    var crud = e.target.closest('[data-crud]');
    if (crud) {
        var d = crud.dataset;
        if (d.crud === 'delete') {
            var warn = d.warn ? '\n\n' + d.warn : '';
            if (!confirm('Bạn chắc chắn muốn xóa "' + (d.name || 'mục này') + '"?' + warn)) return;
            var fd = new FormData(); fd.append('entity', d.entity); fd.append('id', d.id);
            postForm('/Crud/Delete', fd).then(handleResult);
        } else {
            var invoiceDetail = crud.closest('.invoice-detail');
            var peek = crud.closest('.peek');
            if (!invoiceDetail && peek) invoiceDetail = peek.querySelector('.invoice-detail');
            openDrawer(d.entity, parseInt(d.id || '0', 10), parseInt(d.parent || '0', 10), d.crud === 'view' ? 'view' : (d.id ? 'edit' : 'create'), invoiceDetail);
        }
        return;
    }

    var act = e.target.closest('[data-act]');
    if (act) {
        if (act.dataset.confirm && !confirm(act.dataset.confirm)) return;
        var f = new FormData(); f.append('action', act.dataset.act); f.append('id', act.dataset.id);
        if (act.dataset.act === 'feedback_reply') {
            var box = act.closest('.reply-box'), ta = box && box.querySelector('textarea');
            f.append('noi_dung', ta ? ta.value : '');
        }
        postForm('/Crud/Act', f).then(handleResult);
        return;
    }

    var quick = e.target.closest('[data-quick]');
    if (quick) {
        if (quick.disabled) return;
        var q = new FormData();
        q.append(quick.dataset.field, document.querySelector(quick.dataset.from).value);
        if (quick.dataset.field2) q.append(quick.dataset.field2, document.querySelector(quick.dataset.from2).value);
        var extra = quick.dataset.field3 && document.querySelector(quick.dataset.from3);
        if (extra && !extra.hidden) q.append(quick.dataset.field3, extra.value.trim());
        if (quick.dataset.quick === 'order' && quick.closest('.invoice-detail')) saveInvoiceStatus(quick, q);
        else postForm('/Crud/Save?entity=' + quick.dataset.quick + '&id=' + quick.dataset.id, q).then(handleResult);
    }
});

// Ô cập nhật trạng thái đơn (#quickStatus, trang chi tiết đơn và khung xem nhanh): chọn "Đã hủy" thì hiện ô nhập lý do hủy (bắt buộc), chọn trạng thái khác thì ẩn đi.
document.addEventListener('change', function (e) {
    if (!e.target.matches || !e.target.matches('#quickStatus')) return;
    var reason = document.getElementById('quickReason'); if (!reason) return;
    reason.hidden = e.target.value !== 'da_huy';
    if (!reason.hidden) reason.focus();
});

// Ô chọn thanh toán của đơn (#quickPay): chỉ khi chọn "Đã thanh toán" mới chọn được trạng thái "Đã giao" / "Đã hủy" trong #quickStatus.
document.addEventListener('change', function (e) {
    if (!e.target.matches || !e.target.matches('#quickPay')) return;
    var status = document.getElementById('quickStatus'); if (!status) return;
    var paid = e.target.value === 'da_thanh_toan';
    Array.prototype.forEach.call(status.options, function (o) { if (o.value === 'da_giao' || o.value === 'da_huy') o.disabled = !paid; });
    if (status.selectedOptions[0] && status.selectedOptions[0].disabled) {
        var orig = Array.prototype.find.call(status.options, function (o) { return o.defaultSelected; });
        if (orig) { status.value = orig.value; status.dispatchEvent(new Event('change', { bubbles: true })); }
    }
});

// Khởi tạo biểu mẫu trong ngăn trượt: ẩn/hiện ô theo data-showwhen, dòng hàng của đơn / phiếu nhập và tính tổng, dòng biến thể, câu hỏi khảo sát, xem trước ảnh; submit gửi đến /Crud/Save (CrudController.Save).
function initForm(form) {
    if (!form) return;
    var err = form.querySelector('.form-error');

    // Ẩn hiện các trường có điều kiện data-showwhen theo giá trị đang chọn.
    function applyShowWhen() {
        form.querySelectorAll('[data-showwhen]:not([data-showwhen=""])').forEach(function (w) {
            var p = w.dataset.showwhen.split('='), src = form.elements[p[0]];
            var show = !!src && p[1].split('|').indexOf(src.value) >= 0;
            w.hidden = !show;
            w.querySelectorAll('input,select,textarea').forEach(function (i) { i.disabled = !show; });
        });
    }
    form.addEventListener('change', applyShowWhen);
    applyShowWhen();

    form.querySelectorAll('.lines').forEach(function (box) {
        var kind = box.dataset.kind, body = box.querySelector('.lines-body'),
            tpl = box.querySelector('.line-tpl'), totalEl = box.querySelector('.js-lines-total');
        // Đọc giá bán, tồn kho, giá vốn của biến thể đang chọn trên một dòng.
        function info(line) {
            var o = line.querySelector('.js-variant').selectedOptions[0], p = ((o && o.dataset.info) || '').split('|');
            return { price: parseFloat(p[0]) || 0, stock: parseInt(p[1], 10) || 0, cost: parseFloat(p[2]) || 0, isNew: p[3] === 'new' };
        }
        // Tính lại tiền từng dòng và tổng tiền của form.
        function recalc() {
            var total = 0;
            body.querySelectorAll('.line').forEach(function (line) {
                var qty = parseInt(line.querySelector('.js-qty').value, 10) || 0, amount;
                if (kind === 'order') {
                    amount = info(line).price * qty;
                    line.querySelector('.line-amount').textContent = money(amount);
                } else amount = qty * (parseFloat(line.querySelector('.js-cost').value) || 0);
                total += amount;
            });
            totalEl.textContent = money(total);
        }
        // Thêm một dòng sản phẩm mới từ template.
        function add() {
            body.appendChild(tpl.content.cloneNode(true));
            var line = body.lastElementChild;
            line.querySelector('.js-variant').addEventListener('change', function () {
                if (kind === 'import') {
                    line.querySelector('.js-cost').value = info(line).cost || '';
                    var sell = line.querySelector('.js-sell');
                    sell.hidden = !info(line).isNew;
                    if (sell.hidden) sell.value = '';
                }
                if (kind === 'order') line.querySelector('.js-qty').max = info(line).stock || '';
                recalc();
            });
            if (kind === 'order') productPicker(line);
            line.addEventListener('input', recalc);
            line.querySelector('.js-remove-line').addEventListener('click', function () {
                if (body.children.length > 1) line.remove();
                else { line.querySelector('select').value = ''; line.querySelectorAll('input').forEach(function (i) { i.value = ''; }); }
                recalc();
            });
        }
        box.querySelector('.js-add-line').addEventListener('click', add);
        add();
    });

    form.querySelectorAll('.vlines').forEach(function (box) {
        var body = box.querySelector('.vlines-body'), tpl = box.querySelector('.vline-tpl'), seq = 0;
        // Thêm một dòng biến thể mới từ template.
        function add() {
            body.appendChild(tpl.content.cloneNode(true));
            var line = body.lastElementChild, no = ++seq;
            var noInput = line.querySelector('.js-vline-no'), file = line.querySelector('.js-vline-file'), preview = line.querySelector('.vline-preview');
            noInput.value = no; file.name = 'bt_hinh_anh_file_' + no;
            file.addEventListener('change', function () {
                var f = file.files[0];
                if (!f) { preview.hidden = true; return; }
                if (!/^image\//.test(f.type) || f.size > 5 * 1024 * 1024) {
                    showToast('Chỉ nhận ảnh JPG, PNG, WEBP, GIF tối đa 5 MB.', true);
                    file.value = ''; preview.hidden = true; return;
                }
                preview.src = URL.createObjectURL(f); preview.hidden = false;
            });
            line.querySelector('.js-remove-vline').addEventListener('click', function () {
                if (body.children.length > 1) line.remove();
                else {
                    line.querySelectorAll('input:not(.js-vline-no), select').forEach(function (i) { i.value = ''; });
                    preview.hidden = true;
                }
            });
        }
        box.querySelector('.js-add-vline').addEventListener('click', add);
        add();
    });

    var stSel = form.elements['trang_thai_don_hang'], paySel = form.elements['trang_thai_thanh_toan'];
    if (form.dataset.entity === 'order' && stSel && paySel) {
        // Đồng bộ trạng thái đơn theo trạng thái thanh toán.
        function syncStatus() {
            var unpaid = paySel.value !== 'da_thanh_toan';
            Array.prototype.forEach.call(stSel.options, function (o) { o.disabled = unpaid && (o.value === 'da_giao' || o.value === 'da_huy'); });
            if (stSel.selectedOptions[0] && stSel.selectedOptions[0].disabled) stSel.value = 'cho_xac_nhan';
            applyShowWhen();
        }
        paySel.addEventListener('change', syncStatus);
        syncStatus();
    }

    var cust = form.elements['ma_khach_hang'];
    if (cust && form.dataset.entity === 'order') cust.addEventListener('change', function () {
        var p = ((cust.selectedOptions[0] && cust.selectedOptions[0].dataset.info) || '').split('|');
        ['ten_nguoi_nhan', 'sdt_nguoi_nhan', 'dia_chi_giao_hang'].forEach(function (n, i) {
            if (form.elements[n]) form.elements[n].value = p[i] || '';
        });
    });

    form.querySelectorAll('.questions').forEach(function (qs) {
        var body = qs.querySelector('.q-body'), tpl = qs.querySelector('.q-tpl'), addBtn = qs.querySelector('.js-add-q');
        // Gắn sự kiện cho một dòng câu hỏi khảo sát.
        function bind(row) {
            row.querySelector('.js-remove-q').addEventListener('click', function () { row.remove(); });
        }
        body.querySelectorAll('.qrow').forEach(bind);
        if (qs.dataset.locked === '1') {
            qs.querySelectorAll('input,select,textarea,button').forEach(function (i) { i.disabled = true; });
            return;
        }
        if (addBtn) addBtn.addEventListener('click', function () {
            body.appendChild(tpl.content.cloneNode(true));
            bind(body.lastElementChild);
        });
        if (!body.children.length && addBtn) addBtn.click();
    });

    // Biểu mẫu chương trình khuyến mãi: đếm số dòng từng nhóm ở thanh bước và đầu nhóm; nhóm còn trống được tô báo thiếu vì chương trình phải có đủ 3 nhóm.
    function syncPromoCounts() {
        form.querySelectorAll('.p-lines').forEach(function (sec) {
            var n = sec.querySelectorAll('.p-rows .p-row').length, kind = sec.dataset.kind;
            sec.classList.toggle('missing', n === 0);
            sec.querySelectorAll('.js-pcount').forEach(function (b) { b.textContent = n; });
            form.querySelectorAll('.p-steps [data-kind="' + kind + '"]').forEach(function (a) {
                a.classList.toggle('missing', n === 0);
                a.querySelector('.js-pcount').textContent = n;
            });
        });
    }
    form.querySelectorAll('.p-steps a').forEach(function (a) {
        a.addEventListener('click', function (e) {
            e.preventDefault();
            var target = form.querySelector(a.getAttribute('href'));
            if (target) target.scrollIntoView({ behavior: 'smooth', block: 'start' });
            form.querySelectorAll('.p-steps a').forEach(function (x) { x.classList.toggle('on', x === a); });
        });
    });
    // Ô chọn sản phẩm gõ tên để lọc (không phân biệt dấu): giữ select gốc để gửi form, hiện ô nhập và danh sách gợi ý; sản phẩm đã có ở dòng khác bị làm mờ.
    function fold(s) { return (s || '').toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/đ/g, 'd'); }
    function makeProductPicker(sel) {
        if (sel.dataset.picker) return;
        sel.dataset.picker = '1';
        var wrap = document.createElement('div'); wrap.className = 'p-pick';
        var input = document.createElement('input');
        input.type = 'text'; input.className = 'p-pick-input'; input.autocomplete = 'off';
        input.placeholder = 'Gõ tên sản phẩm để tìm...'; input.setAttribute('aria-label', 'Tìm sản phẩm');
        var list = document.createElement('div'); list.className = 'p-pick-list'; list.hidden = true;
        sel.parentNode.insertBefore(wrap, sel);
        wrap.appendChild(sel); wrap.appendChild(input); wrap.appendChild(list);
        sel.hidden = true; sel.tabIndex = -1;
        var opts = Array.prototype.filter.call(sel.options, function (o) { return o.value; });
        var shown = [], active = -1;
        function labelOf() { var o = sel.selectedOptions[0]; return o && o.value ? o.textContent : ''; }
        function usedElsewhere() {
            var used = {};
            (sel.closest('.p-rows') || document).querySelectorAll('select.js-p-sp').forEach(function (s) { if (s !== sel && s.value) used[s.value] = true; });
            return used;
        }
        function render() {
            var q = fold(input.value.trim()), used = usedElsewhere();
            var words = q.split(/\s+/).filter(Boolean);
            shown = opts.filter(function (o) { var t = fold(o.textContent); return words.every(function (w) { return t.indexOf(w) >= 0; }); });
            list.innerHTML = '';
            if (!shown.length) { list.innerHTML = '<div class="p-pick-none">Không tìm thấy sản phẩm</div>'; active = -1; return; }
            shown.forEach(function (o, i) {
                var item = document.createElement('div');
                item.className = 'p-pick-item' + (used[o.value] ? ' used' : '') + (o.value === sel.value ? ' sel' : '');
                item.dataset.i = i;
                var name = document.createElement('span'); name.textContent = o.textContent; item.appendChild(name);
                var meta = document.createElement('small');
                meta.textContent = used[o.value] ? 'Đã có ở dòng khác' : (parseFloat(o.dataset.info) > 0 ? money(parseFloat(o.dataset.info)) : '');
                item.appendChild(meta);
                list.appendChild(item);
            });
            setActive(Math.max(0, shown.findIndex(function (o) { return !used[o.value]; })));
        }
        function setActive(i) {
            var items = list.querySelectorAll('.p-pick-item');
            if (!items.length) { active = -1; return; }
            active = (i + items.length) % items.length;
            items.forEach(function (el, k) { el.classList.toggle('on', k === active); });
            items[active].scrollIntoView({ block: 'nearest' });
        }
        function open() {
            var r = input.getBoundingClientRect();
            wrap.classList.toggle('up', window.innerHeight - r.bottom < 280 && r.top > 280);
            render(); list.hidden = false;
        }
        function close() { list.hidden = true; }
        function choose(i) {
            var o = shown[i]; if (!o || usedElsewhere()[o.value]) return;
            sel.value = o.value; input.value = o.textContent; close();
            sel.dispatchEvent(new Event('change', { bubbles: true }));
        }
        input.value = labelOf();
        input.addEventListener('focus', function () { input.select(); open(); });
        input.addEventListener('input', function () { open(); });
        input.addEventListener('keydown', function (e) {
            if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); if (list.hidden) open(); else setActive(active + (e.key === 'ArrowDown' ? 1 : -1)); }
            else if (e.key === 'Enter') { e.preventDefault(); if (!list.hidden && active >= 0) choose(active); }
            else if (e.key === 'Escape' && !list.hidden) { e.preventDefault(); e.stopPropagation(); input.value = labelOf(); close(); }
        });
        list.addEventListener('mousedown', function (e) {
            e.preventDefault();
            var item = e.target.closest('.p-pick-item'); if (item) choose(+item.dataset.i);
        });
        input.addEventListener('blur', function () {
            // Xóa hết chữ là bỏ chọn; gõ dở mà không chọn thì trả lại tên đang chọn.
            if (!input.value.trim() && sel.value) { sel.value = ''; sel.dispatchEvent(new Event('change', { bubbles: true })); }
            input.value = labelOf(); close();
        });
    }

    form.querySelectorAll('.p-lines').forEach(function (sec) {
        var rows = sec.querySelector('.p-rows'), tpl = sec.querySelector('.prow-tpl'),
            addBtn = sec.querySelector('.js-add-prow'), empty = sec.querySelector('.p-empty');
        function syncEmpty() { if (empty) empty.hidden = rows.children.length > 0; syncPromoCounts(); }
        function updateHint(row) {
            var hint = row.querySelector('.js-p-hint'), sel = row.querySelector('.js-p-sp'), pctEl = row.querySelector('.js-p-pct');
            if (!hint || !sel || !pctEl) return;
            var opt = sel.selectedOptions[0];
            var base = opt ? (parseFloat(opt.dataset.info) || 0) : 0;
            var pct = parseFloat(pctEl.value) || 0;
            if (!sel.value || base <= 0) { hint.textContent = ''; return; }
            if (pct > 0 && pct <= 100) {
                var sale = Math.max(0, base - Math.round(base * pct / 100));
                hint.textContent = money(base) + ' → ' + money(sale);
            } else {
                hint.textContent = 'Gốc: ' + money(base);
            }
        }
        function bind(row) {
            var rem = row.querySelector('.js-rem-prow');
            if (rem) rem.addEventListener('click', function () { row.remove(); syncEmpty(); });
            var pick = row.querySelector('select.js-p-sp');
            if (pick) makeProductPicker(pick);
            row.addEventListener('input', function () { updateHint(row); });
            row.addEventListener('change', function () { updateHint(row); });
            updateHint(row);
        }
        rows.querySelectorAll('.p-row').forEach(bind);
        syncEmpty();
        if (addBtn && tpl) addBtn.addEventListener('click', function () {
            rows.appendChild(tpl.content.cloneNode(true));
            bind(rows.lastElementChild);
            syncEmpty();
            var last = rows.lastElementChild;
            var focusEl = last.querySelector('.p-pick-input') || last.querySelector('select,input');
            if (focusEl) focusEl.focus();
        });
    });

    var imageFile = form.querySelector('.js-image-file');
    if (imageFile) imageFile.addEventListener('change', function () {
        var preview = form.querySelector('.img-preview'), file = imageFile.files[0];
        if (!file) { preview.hidden = true; return; }
        if (!/^image\//.test(file.type) || file.size > 5 * 1024 * 1024) {
            showToast('Chỉ nhận ảnh JPG, PNG, WEBP, GIF tối đa 5 MB.', true);
            imageFile.value = ''; preview.hidden = true; return;
        }
        preview.src = URL.createObjectURL(file); preview.hidden = false;
    });

    form.addEventListener('submit', function (e) {
        e.preventDefault();
        if (form.dataset.mode === 'view') return;
        form.querySelectorAll('.qrow').forEach(function (row, i) {
            var c = row.querySelector('input[type=checkbox]');
            if (c) c.value = i;
        });
        var btn = form.querySelector('button[type=submit]');
        if (btn.disabled) return;
        btn.disabled = true; err.hidden = true;
        postForm('/Crud/Save?entity=' + form.dataset.entity + '&id=' + form.dataset.id, new FormData(form)).then(function (res) {
            btn.disabled = false;
            if (res.ok && form.dataset.entity === 'order' && form.invoiceDetail) {
                var detail = form.invoiceDetail;
                closeDrawer();
                showToast(res.message);
                return Promise.all([refreshInvoiceDetail(detail, true), refreshInvoiceRow(detail.dataset.detailUrl)]);
            }
            handleResult(res, function (m) { err.textContent = m; err.hidden = false; err.scrollIntoView({ block: 'nearest' }); });
        });
    });
}

// Vẽ nút phân trang vào pagerEl; bấm nút thì gọi go(trang), dùng chung cho bảng .dtable và pagePlainTables(); words = true thì nút đầu / cuối ghi "Trước" / "Sau" thay cho mũi tên.
function drawPager(pagerEl, page, pages, go, words) {
    pagerEl.innerHTML = '';
    // Thêm một nút phân trang.
    function add(label, target, disabled, on) {
        var b = document.createElement('button'); b.type = 'button'; b.innerHTML = label; b.disabled = disabled;
        if (on) b.className = 'on';
        b.addEventListener('click', function () { go(target); });
        pagerEl.appendChild(b);
    }
    // Thêm dấu … giữa các nhóm số trang.
    function gap() { var s = document.createElement('span'); s.className = 'pager-gap'; s.textContent = '…'; pagerEl.appendChild(s); }
    add(words ? 'Trước' : '&lsaquo;', page - 1, page === 1);
    // Nhiều trang thì chỉ hiện trang đầu, cuối và hai trang quanh trang đang xem để thanh phân trang không xuống dòng.
    var last = 0;
    for (var p = 1; p <= pages; p++) {
        if (pages > 7 && p !== 1 && p !== pages && Math.abs(p - page) > 1) continue;
        if (last && p - last > 1) gap();
        add(String(p), p, false, p === page);
        last = p;
    }
    add(words ? 'Sau' : '&rsaquo;', page + 1, page === pages);
}

// Phân trang bảng .tbl chưa có thanh phân trang (Tổng quan, Báo cáo, chi tiết, bảng Sản phẩm): 15 hàng mỗi trang hoặc data-pagesize, bỏ bảng .mini; hàng bị lọc ẩn không tính, trang lọc gọi table._repage().
function pagePlainTables(root) {
    root.querySelectorAll('table.tbl:not(.mini)').forEach(function (table) {
        var pageSize = parseInt(table.dataset.pagesize, 10) || 15;
        var card = table.closest('.dtable');
        if (card && card.querySelector('.pager')) return;
        var body = table.tBodies[0];
        if (!body || body.rows.length <= pageSize) return;
        var all = Array.prototype.slice.call(body.rows);
        var bar = document.createElement('div');
        bar.className = 'pager-bar';
        bar.innerHTML = '<span class="count"></span><div class="pager"></div>';
        var wrap = table.closest('.table-wrap, .table-scroll') || table;
        wrap.parentNode.insertBefore(bar, wrap.nextSibling);
        // Hiện các hàng khớp bộ lọc thuộc trang được chọn và vẽ lại thanh phân trang theo số hàng khớp.
        function go(page) {
            var rows = all.filter(function (tr) { return tr.style.display !== 'none'; });
            var pages = Math.max(1, Math.ceil(rows.length / pageSize));
            page = Math.min(page, pages);
            var from = (page - 1) * pageSize;
            all.forEach(function (tr) { tr.hidden = true; });
            rows.forEach(function (tr, i) { tr.hidden = i < from || i >= from + pageSize; });
            bar.hidden = rows.length <= pageSize;
            bar.querySelector('.count').textContent = 'Hiển thị ' + (from + 1) + '–' + Math.min(rows.length, from + pageSize) + ' trong ' + rows.length + ' kết quả';
            drawPager(bar.querySelector('.pager'), page, pages, go);
        }
        table._repage = function () { go(1); };
        go(1);
    });
}

// Bảng dữ liệu (.dtable): tìm kiếm (SearchKit.matches), tìm kiếm nâng cao theo từng cột (SearchKit.advancedPanel) và phân trang ngay trên trình duyệt, không gọi máy chủ; giữ state và render trên thẻ để softRefresh() khôi phục.
function initDtables(root) {
root.querySelectorAll('.dtable').forEach(function (card) {
    var pageSize = parseInt(card.dataset.pagesize, 10) || 15;
    var rows = Array.prototype.slice.call(card.querySelectorAll('tbody tr'));
    var search = card.querySelector('.search input');
    var countEl = card.querySelector('.count');
    var pagerEl = card.querySelector('.pager');
    var state = { q: '', page: 1, tab: '' };
    var noun = card.dataset.noun, tabs = card.querySelector('.seg-tabs');

    if (!pagerEl) return;
    card._state = state;
    var adv = SearchKit.advancedPanel(card, rows, function () { state.page = 1; render(); });
    // Thanh tab trạng thái (.seg-tabs, trang Đơn hàng): đặt cùng hàng với dòng "Tìm thấy" của bộ lọc; bấm tab thì chỉ giữ hàng có ô cột data-col đúng nhãn tab.
    if (tabs) {
        var flBar = card.querySelector('.adv-panel .fl-bar');
        if (flBar) flBar.parentNode.insertBefore(tabs, flBar);
        tabs.addEventListener('click', function (e) {
            var b = e.target.closest('button[data-v]');
            if (!b) return;
            state.tab = b.dataset.v; state.page = 1;
            tabs.querySelectorAll('button').forEach(function (x) { x.classList.toggle('on', x === b); x.setAttribute('aria-selected', x === b ? 'true' : 'false'); });
            render();
        });
    }

    if (search) search.addEventListener('input', function () { state.q = search.value; state.page = 1; render(); });

    // Lọc hàng theo tìm kiếm rồi vẽ trang hiện tại và thanh phân trang.
    function render() {
        var matched = rows.filter(function (tr) {
            var okQ = SearchKit.matches(tr.textContent + ' ' + (tr.getAttribute('data-search') || ''), state.q);
            var okA = !adv || adv.matches(tr);
            var okT = !state.tab || (tr.children[+tabs.dataset.col] || tr).textContent.trim() === state.tab;
            return okQ && okA && okT;
        });
        if (adv && adv.setResult) adv.setResult(matched.length, rows.length);
        var pages = Math.max(1, Math.ceil(matched.length / pageSize));
        if (state.page > pages) state.page = pages;
        var from = (state.page - 1) * pageSize;
        rows.forEach(function (tr) { tr.style.display = 'none'; });
        matched.slice(from, from + pageSize).forEach(function (tr) { tr.style.display = ''; });

        var shownTo = Math.min(matched.length, from + pageSize);
        countEl.textContent = matched.length === 0 ? 'Không có kết quả' : 'Hiển thị ' + (from + 1) + '–' + shownTo + (noun ? ' trong tổng số ' + matched.length + ' ' + noun : ' trong ' + matched.length + ' kết quả');

        drawPager(pagerEl, state.page, pages, function (page) { state.page = page; render(); }, !!noun);
    }
    card._render = render;
    render();
});
}
initDtables(document);
pagePlainTables(document);

// Giữ vị trí cuộn: lưu vị trí menu trái và nội dung lúc rời trang; tải lại đúng trang đó (đổi tab, lọc, lưu) thì nội dung nằm yên, sang trang khác thì bắt đầu từ đầu trang.
(function () {
    var NAV = 'sportshop.admin.nav', PAGE = 'sportshop.admin.page', nav = document.querySelector('.sidebar .nav');
    window.addEventListener('pagehide', function () {
        try {
            if (nav) sessionStorage.setItem(NAV, nav.scrollTop);
            sessionStorage.setItem(PAGE, JSON.stringify({ path: location.pathname, y: window.scrollY }));
        } catch (e) { }
    });
    // Cuộn lại sau khi mọi script đã dựng xong bảng và biểu đồ để trang đủ chiều cao.
    document.addEventListener('DOMContentLoaded', function () {
        try {
            var last = JSON.parse(sessionStorage.getItem(PAGE) || 'null');
            if (last && last.path === location.pathname && !location.hash) window.scrollTo(0, last.y);
        } catch (e) { }
    });
})();

// Nút "In đơn hàng" / "In hóa đơn" (data-print-invoice): nạp mẫu in /Orders/Print (trang Đơn hàng thêm kind=order) vào iframe ẩn rồi gọi print(), để bản in chỉ có phiếu thay vì cả màn hình quản trị.
document.addEventListener('click', function (e) {
    var btn = e.target.closest('[data-print-invoice]');
    if (!btn || btn.disabled) return;
    btn.disabled = true;
    var frame = document.createElement('iframe');
    frame.style.cssText = 'position:fixed;right:0;bottom:0;width:0;height:0;border:0;visibility:hidden';
    frame.onload = function () {
        btn.disabled = false;
        try { frame.contentWindow.focus(); frame.contentWindow.print(); }
        catch (err) { window.open(btn.dataset.printInvoice, '_blank'); }
        setTimeout(function () { frame.remove(); }, 60000);
    };
    frame.onerror = function () { btn.disabled = false; showToast('Không tải được hóa đơn để in, vui lòng thử lại.', true); };
    frame.src = btn.dataset.printInvoice;
    document.body.appendChild(frame);
});

// Ctrl + K: đưa con trỏ vào ô tìm kiếm của trang.
document.addEventListener('keydown', function (e) {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        var s = document.querySelector('.search input');
        if (s) { e.preventDefault(); s.focus(); }
    }
});

// Bấm dòng có trang chi tiết (data-peek): Ctrl + bấm mở tab mới, màn hình dưới 1200px mở trang chi tiết, còn lại để khối xem nhanh bên dưới xử lý; bỏ qua khi bấm nút, link, ô nhập hoặc khi đang bôi đen chữ.
document.addEventListener('click', function (e) {
    var tr = e.target.closest('tr[data-peek]:not([data-peek=""])');
    if (!tr || e.target.closest('a, button, input, select, textarea, label')) return;
    if (String(window.getSelection())) return;
    if (!e.ctrlKey && !e.metaKey && window.matchMedia('(min-width: 1200px)').matches) return;
    if (e.ctrlKey || e.metaKey) window.open(tr.getAttribute('data-peek'), '_blank');
    else location.href = tr.getAttribute('data-peek');
});

// Xem nhanh dòng data-peek (màn hình từ 1200px): bấm dòng thì fetch trang chi tiết, lấy nội dung qua build() rồi hiện ở khung bên phải, bấm lại dòng đó thì đóng; dưới 1600px tự thu gọn menu trái.
(function () {
    var ROW = 'tr[data-peek]:not([data-peek=""])';
    var rows = document.querySelectorAll(ROW);
    if (rows.length === 0) return;
    var wide = window.matchMedia('(min-width: 1200px)');
    var panel = document.createElement('aside');
    panel.className = 'peek'; panel.hidden = true; panel.setAttribute('aria-label', 'Xem chi tiết');
    document.body.appendChild(panel);
    var cache = {}, current = '', autoCollapsed = false;

    // Bỏ cache cũ khi QLHD lưu trạng thái; lưu HTML mới để mở lại hóa đơn luôn thấy trạng thái từ máy chủ.
    document.addEventListener('invoice-status-updated', function (e) {
        if (e.detail.html) cache[e.detail.url] = build(e.detail.url, e.detail.html);
        else delete cache[e.detail.url];
        rows.forEach(function (row) {
            if (row.getAttribute('data-peek') !== e.detail.url) return;
            var data = JSON.parse(row.dataset.f || '{}');
            // Đồng bộ dữ liệu bộ lọc từ trạng thái vừa đọc lại ở máy chủ.
            if (e.detail.html) {
                var updated = new DOMParser().parseFromString(e.detail.html, 'text/html').querySelector('#quickStatus');
                if (updated) {
                    data.state = updated.value === 'da_huy' ? 'Đã hủy' : 'Đã thanh toán';
                    row.dataset.f = JSON.stringify(data);
                    row._f = data;
                }
            }
        });
    });

    // Lấy nội dung trang chi tiết cho khung xem nhanh: giữ nút "Chỉnh sửa" (trừ data-peek-drop), nút data-peek-keep như "Gửi khảo sát"; bỏ nút quay lại, in hóa đơn, dòng chữ xanh trên tiêu đề.
    function build(url, html) {
        var main = new DOMParser().parseFromString(html, 'text/html').querySelector('main.content');
        if (!main) return null;
        var edit = main.querySelector('.head-actions [data-crud="edit"]:not([data-peek-keep]):not([data-peek-drop])');
        var keep = Array.prototype.slice.call(main.querySelectorAll('.head-actions [data-peek-keep]'));
        main.querySelectorAll('.back, .head-actions, .eyebrow, script').forEach(function (n) { n.remove(); });
        var bar = document.createElement('div');
        bar.className = 'peek-bar';
        bar.innerHTML = '<div class="peek-links"><a class="btn-outline" href="' + url + '">Mở trang chi tiết</a></div><button type="button" class="peek-close" aria-label="Đóng">&times;</button>';
        if (edit) bar.firstChild.insertBefore(edit, bar.firstChild.firstChild);
        keep.forEach(function (b) { bar.firstChild.insertBefore(b, bar.firstChild.lastChild); });
        main.insertBefore(bar, main.firstChild);
        return main.innerHTML;
    }

    // Thu menu trái thành thanh biểu tượng khi trang chia 2 phần (danh sách + chi tiết) cho hai bên đủ rộng; close() hoặc màn hẹp lại thì mở lại.
    function foldNav() {
        if (!document.body.classList.contains('collapsed')) { document.body.classList.add('collapsed'); autoCollapsed = true; }
    }

    // Đóng khung xem nhanh, bỏ đánh dấu dòng và trả lại menu trái nếu đã tự thu gọn.
    function close() {
        panel.hidden = true; current = ''; panel.style.top = '';
        document.body.classList.remove('peek-open', 'peek-order-open', 'peek-wide-open');
        panel.classList.remove('peek-order', 'peek-wide');
        if (autoCollapsed) { document.body.classList.remove('collapsed'); autoCollapsed = false; }
        rows.forEach(function (r) { r.classList.remove('peek-on'); });
    }

    // Đặt mép trên khung xem nhanh ngang khung danh sách (ngay dưới tiêu đề trang), cuộn trang thì dính sát dưới thanh trên cùng.
    function place() {
        var head = document.querySelector('.content > .page-head');
        if (panel.hidden || !head) { panel.style.top = ''; return; }
        var top = head.getBoundingClientRect().bottom + parseFloat(getComputedStyle(head).marginBottom);
        panel.style.top = Math.max(76, top) + 'px';
    }
    window.addEventListener('scroll', place, { passive: true });
    window.addEventListener('resize', place);

    // Hiện nội dung đã tải trong khung xem nhanh.
    function show(url) {
        panel.innerHTML = cache[url];
        pagePlainTables(panel);
        // Khung chi tiết đơn hàng (Quản lý đơn đặt hàng và giao hàng) dùng giao diện rộng và gọn riêng (.peek-order).
        var isOrder = Array.prototype.some.call(panel.querySelectorAll('.card-title'), function (el) { return el.textContent.trim().indexOf('Chi tiết đơn hàng') === 0; });
        panel.classList.toggle('peek-order', isOrder);
        document.body.classList.toggle('peek-order-open', isOrder);
        // Danh sách ít cột (như Loại sản phẩm, tối đa 5 cột) thì thu hẹp bảng bên trái, cho khung chi tiết rộng ra (.peek-wide) để bảng con bên trong không phải kéo ngang.
        var list = rows.length && rows[0].closest('table'), wide = !isOrder && !!list && list.querySelectorAll('thead th').length <= 5;
        panel.classList.toggle('peek-wide', wide);
        document.body.classList.toggle('peek-wide-open', wide);
        panel.scrollTop = 0; panel.hidden = false;
        document.body.classList.add('peek-open');
        foldNav();
        place();
        // Menu trái vừa thu gọn có hiệu ứng nên tiêu đề trang đổi chiều cao sau đó; đặt lại mép trên khi hiệu ứng xong.
        setTimeout(place, 320);
    }
    // Mở chi tiết của dòng tr: dùng bản đã lưu hoặc tải qua fetch.
    function open(tr) {
        var url = tr.getAttribute('data-peek');
        rows.forEach(function (r) { r.classList.toggle('peek-on', r === tr); });
        if (url === current && !panel.hidden) return;
        current = url;
        if (cache[url]) { show(url); return; }
        fetch(url, { credentials: 'same-origin' })
            .then(function (res) { return res.ok ? res.text() : Promise.reject(); })
            .then(function (html) {
                cache[url] = arrange(build(url, html));
                if (current !== url) return;
                if (cache[url]) show(url); else close();
            })
            .catch(function () { if (current === url) close(); });
    }

    // Trang Master-Sub (.md-split, Quản lý hóa đơn): bấm dòng thì tải trang chi tiết (data-peek), lấy nội dung qua build() rồi hiện ở khung cố định #mdDetail thay cho khung xem nhanh.
    var master = document.getElementById('mdDetail');
    // Sắp lại khung chi tiết: "Chi tiết đơn hàng" lên đầu, "Thông tin đơn hàng" xuống cuối; phiếu nhập thì đưa "Chi tiết phiếu nhập" lên đầu, các khối còn lại giữ thứ tự.
    function arrange(html) {
        if (!html) return html;
        var box = document.createElement('div'); box.innerHTML = html;
        var grid = box.querySelector('.grid2'), detail = box.querySelector(':scope > section.card');
        var title = detail && detail.querySelector('.card-title');
        var name = title ? title.textContent.trim() : '', isOrder = name.indexOf('Chi tiết đơn hàng') === 0;
        if (!grid || !detail || grid.children.length < 2 || !(isOrder || name === 'Chi tiết phiếu nhập')) return html;
        if (isOrder) grid.appendChild(grid.children[0]);
        grid.parentNode.insertBefore(detail, grid);
        return box.innerHTML;
    }
    if (master) {
        var pick = function (tr) {
            var url = tr.getAttribute('data-peek');
            rows.forEach(function (r) { r.classList.toggle('peek-on', r === tr); });
            current = url;
            if (cache[url]) { master.innerHTML = cache[url]; pagePlainTables(master); master.scrollTop = 0; return; }
            fetch(url, { credentials: 'same-origin' })
                .then(function (res) { return res.ok ? res.text() : Promise.reject(); })
                .then(function (html) {
                    cache[url] = arrange(build(url, html));
                    if (current === url && cache[url]) { master.innerHTML = cache[url]; pagePlainTables(master); master.scrollTop = 0; }
                })
                .catch(function () { if (current === url) showToast('Không tải được chi tiết hóa đơn, vui lòng thử lại.', true); });
        };
        document.addEventListener('click', function (e) {
            var tr = e.target.closest(ROW);
            if (!tr || master.contains(tr) || !wide.matches || e.ctrlKey || e.metaKey || e.target.closest('a, button, input, select, textarea, label') || String(window.getSelection())) return;
            pick(tr);
        });
        // Sau softRefresh(): khung #mdDetail mới trống nên mở lại hóa đơn đang xem (hoặc dòng đầu nếu hóa đơn đó không còn).
        document.addEventListener('content-refreshed', function () {
            master = document.getElementById('mdDetail');
            rows = document.querySelectorAll(ROW); cache = {};
            if (!master || !rows.length || !wide.matches) return;
            var again = Array.prototype.find.call(rows, function (r) { return r.getAttribute('data-peek') === current; }) || rows[0];
            current = ''; pick(again);
        });
        if (wide.matches) { foldNav(); pick(rows[0]); }
        wide.addEventListener('change', function () {
            if (wide.matches) { foldNav(); if (!current) pick(rows[0]); }
            else if (autoCollapsed) { document.body.classList.remove('collapsed'); autoCollapsed = false; }
        });
        return;
    }

    document.addEventListener('click', function (e) {
        var tr = e.target.closest(ROW);
        if (!tr || panel.contains(tr) || !wide.matches || e.ctrlKey || e.metaKey || e.target.closest('a, button, input, select, textarea, label') || String(window.getSelection())) return;
        if (tr.getAttribute('data-peek') === current && !panel.hidden) close(); else open(tr);
    });
    // Sau softRefresh(): bỏ bản chi tiết đã lưu, khung đang mở thì tải lại dòng đó, dòng đã bị xóa thì đóng khung.
    document.addEventListener('content-refreshed', function () {
        rows = document.querySelectorAll(ROW); cache = {};
        if (panel.hidden || !current) return;
        var tr = Array.prototype.find.call(rows, function (r) { return r.getAttribute('data-peek') === current; });
        if (!tr) { close(); return; }
        current = ''; open(tr);
    });
    panel.addEventListener('click', function (e) { if (e.target.closest('.peek-close')) close(); });
    document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && !panel.hidden) close(); });
    wide.addEventListener('change', function () { if (!wide.matches) close(); });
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

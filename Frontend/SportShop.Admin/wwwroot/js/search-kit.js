// Tìm kiếm dùng chung của trang quản trị, không phân biệt hoa thường và dấu; filterPanel() dựng hàng nút lọc; admin.js, trang Sản phẩm, Phản hồi gọi SearchKit.
var SearchKit = (function () {
    // Chữ thường, bỏ dấu tiếng Việt, gộp khoảng trắng: "Giày  Chạy" -> "giay chay".
    function fold(s) {
        return String(s == null ? '' : s).toLowerCase().replace(/đ/g, 'd').normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/\s+/g, ' ').trim();
    }

    // Văn bản khớp khi chứa đủ mọi từ trong chuỗi tìm (không cần đúng thứ tự); chuỗi tìm trống thì khớp tất cả.
    function matches(text, query) {
        var words = fold(query).split(' ').filter(Boolean);
        if (words.length === 0) return true;
        var f = fold(text);
        return words.every(function (w) { return f.indexOf(w) >= 0; });
    }

    // "3.326.000₫" -> 3326000; không có số thì trả về null.
    function parseNumber(text) {
        var n = parseFloat(String(text).replace(/[^\d,]/g, '').replace(',', '.'));
        return isNaN(n) ? null : (/^\s*-/.test(text) ? -n : n);
    }

    // Giá trị của ô nhập ngày (yyyy-MM-dd) -> mốc thời gian đầu ngày theo giờ máy; trống thì null.
    function inputDate(v) {
        var p = String(v).split('-');
        return p.length === 3 ? new Date(+p[0], +p[1] - 1, +p[2]).getTime() : null;
    }

    // "14/10/2026 · 10:05" -> mốc thời gian của ngày 14/10/2026; không phải ngày thì null.
    function parseDate(text) {
        var m = /(\d{1,2})\/(\d{1,2})\/(\d{4})/.exec(String(text));
        return m ? new Date(+m[3], +m[2] - 1, +m[1]).getTime() : null;
    }

    // Kiểu cột suy ra từ nội dung các ô: date | money | number | choice (ít giá trị khác nhau) | text.
    function columnType(cells) {
        var filled = cells.filter(function (t) { return t && t !== '-'; });
        if (filled.length === 0) return { type: 'text' };
        // Kiểm tra đa số giá trị của cột thỏa điều kiện test.
        function most(test) { return filled.filter(test).length >= Math.max(1, Math.ceil(filled.length * 0.6)); }
        if (most(function (t) { return parseDate(t) !== null; })) return { type: 'date' };
        if (most(function (t) { return /\d\s*[₫đ]/.test(t); })) return { type: 'money' };
        if (most(function (t) { var m = /^-?(\d[\d.,]*)(\s*\S+(\s\S+)?)?$/.exec(t); return !!m && t.length <= 24 && m[1].replace(/[.,]/g, '').length <= 8; })) return { type: 'number' };
        var distinct = filled.filter(function (t, i) { return filled.indexOf(t) === i; });
        if (distinct.length >= 2 && distinct.length <= 8 && filled.length > distinct.length) return { type: 'choice', values: distinct.sort() };
        return { type: 'text' };
    }

    // Dữ liệu riêng của một dòng / thẻ (thuộc tính data-f, dạng JSON), đọc một lần rồi nhớ lại.
    function dataOf(el) {
        if (el._f === undefined) {
            try { el._f = JSON.parse(el.getAttribute('data-f') || 'null') || {}; } catch (e) { el._f = {}; }
        }
        return el._f;
    }

    // Giá trị chữ của một ô lọc trên dòng: lấy từ data-f (f.data) hoặc từ chữ trong cột bảng (f.col).
    function rawValue(el, f) {
        if (f.data) { var d = dataOf(el)[f.data]; return d == null ? '' : String(d); }
        var cell = el.children[f.col];
        return cell ? cell.textContent.trim() : '';
    }

    // "15.149.150đ" hoặc "1500" -> số; không có số thì null.
    function numberOf(raw) {
        if (/^-?\d+$/.test(raw)) return parseInt(raw, 10);
        return parseNumber(raw);
    }

    // "2026-10-14" hoặc "14/10/2026 · 10:05" -> mốc thời gian đầu ngày; không phải ngày thì null.
    function dateOf(raw) {
        return /^\d{4}-\d{2}-\d{2}/.test(raw) ? inputDate(raw.slice(0, 10)) : parseDate(raw);
    }

    // Một điều kiện lọc: kind (select | text | number | date), toán tử op (eq | contains | gte | lte), chuỗi giá trị `raw` của dòng và giá trị người dùng chọn.
    function ruleTest(kind, op, raw, value) {
        if (kind === 'number' || kind === 'date') {
            var left = kind === 'date' ? dateOf(raw) : numberOf(raw);
            var right = kind === 'date' ? inputDate(value) : parseFloat(value);
            if (left === null || right === null || isNaN(right)) return false;
            if (op === 'lte') return left <= right;
            if (op === 'eq') return left === right;
            return left >= right;
        }
        if (op === 'contains' || kind === 'text') return matches(raw, value);
        return fold(raw) === fold(value);
    }

    // Dựng hàng nút lọc theo spec, ẩn sẵn sau nút Bộ lọc nâng cao: mỗi ô mở bảng chọn có công tắc Ẩn (Không), "Tùy chọn khác" chọn Và / Hoặc, btn mở bộ lọc đã lưu.
    function filterPanel(btn, panel, items, spec, onChange) {
        var fields = spec.fields || [], quick = spec.quick || [];
        var listKey = 'advfilters:' + spec.id, lastKey = 'advfilter:' + spec.id;
        var noun = spec.noun || 'kết quả';
        var byKey = {};
        fields.forEach(function (f) { byKey[f.key] = f; });
        var state = { f: {}, q: [], any: false };
        var shown = 0, total = null, floatEl = null, floatOwner = null;

        panel.innerHTML = '';
        panel.hidden = false;
        panel.classList.add('fl');
        var row = document.createElement('div');
        row.className = 'fl-row';
        var bar = document.createElement('div');
        bar.className = 'fl-bar';
        panel.appendChild(row); panel.appendChild(bar);
        row.id = (panel.id || 'fl-' + spec.id.replace(/[^A-Za-z0-9_-]/g, '-')) + '-row';
        row.hidden = true;
        var toggleBtn = document.createElement('button');
        toggleBtn.type = 'button';
        toggleBtn.className = 'btn-outline fl-toggle';
        toggleBtn.setAttribute('aria-expanded', 'false');
        toggleBtn.setAttribute('aria-controls', row.id);
        btn.parentNode.insertBefore(toggleBtn, btn);
        // Nút "Bộ lọc nâng cao": mở / đóng hàng ô lọc (mặc định đóng để không chiếm chỗ); số trên nút là điều kiện đang bật khi hàng đang đóng.
        toggleBtn.addEventListener('click', function () {
            row.hidden = !row.hidden;
            if (row.hidden) closeFloat();
            drawToggle();
        });
        btn.classList.add('fl-saved-btn');
        btn.title = 'Bộ lọc đã lưu';
        btn.innerHTML = '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M19 21l-7-5-7 5V5a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2z"/></svg> Bộ lọc đã lưu';

        // Thoát ký tự HTML.
        function esc(s) { return String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/"/g, '&quot;'); }
        // Các giá trị khác nhau của một ô chọn (lấy từ dữ liệu thật của trang khi cấu hình không ghi sẵn).
        function optionsOf(f) {
            if (f.options && f.options.length) return f.options;
            var seen = {}, list = [];
            items.forEach(function (el) {
                var v = rawValue(el, f);
                if (v && !seen[v]) { seen[v] = 1; list.push(v); }
            });
            return list.sort(function (a, b) { return a.localeCompare(b, 'vi'); });
        }
        // Điều kiện của nút Lọc nhanh đúng với phần tử không.
        function quickTest(el, rule) {
            var f = byKey[rule.key];
            var raw = f ? rawValue(el, f) : (dataOf(el)[rule.key] == null ? '' : String(dataOf(el)[rule.key]));
            var kind = f ? f.kind : (rule.op === 'contains' ? 'text' : (rule.op === 'eq' && isNaN(parseFloat(rule.value)) ? 'select' : 'number'));
            return ruleTest(kind, rule.op, raw, rule.value);
        }
        // Ngày yyyy-MM-dd cách hôm nay `days` ngày.
        function isoDay(days) {
            var d = new Date(); d.setDate(d.getDate() - days);
            return d.getFullYear() + '-' + ('0' + (d.getMonth() + 1)).slice(-2) + '-' + ('0' + d.getDate()).slice(-2);
        }
        var DATE_PRESETS = [{ id: 'today', label: 'Hôm nay', days: 0 }, { id: '7', label: '7 ngày qua', days: 6 }, { id: '30', label: '30 ngày qua', days: 29 }];
        // Khoảng [từ, đến] của ô ngày: mốc có sẵn (Hôm nay, 7 ngày qua...) tính lại theo ngày hiện tại mỗi lần lọc.
        function rangeOf(f, s) {
            if (f.kind === 'date' && s.preset) {
                var p = DATE_PRESETS.filter(function (x) { return x.id === s.preset; })[0];
                if (p) return [isoDay(p.days), isoDay(0)];
            }
            return [s.from || '', s.to || ''];
        }
        // Ô lọc đang có điều kiện chưa.
        function isActive(f) {
            var s = state.f[f.key];
            if (!s) return false;
            if (f.kind === 'select') return !!(s.vals && s.vals.length);
            if (f.kind === 'text') return !!s.text;
            var r = rangeOf(f, s);
            return r[0] !== '' || r[1] !== '';
        }
        // Số điều kiện đang bật (ô lọc có giá trị + nút Lọc nhanh đang bật).
        function count() {
            return fields.filter(isActive).length + state.q.length;
        }
        // Một ô lọc đúng với phần tử không: chọn nhiều giá trị thì khớp một trong số đó; bật Ẩn (s.not) thì đảo kết quả.
        function fieldTest(el, f) {
            var s = state.f[f.key], raw = rawValue(el, f), ok;
            if (f.kind === 'select') ok = s.vals.some(function (v) { return ruleTest('select', 'eq', raw, v); });
            else if (f.kind === 'text') ok = ruleTest('text', 'contains', raw, s.text);
            else {
                var r = rangeOf(f, s);
                ok = (r[0] === '' || ruleTest(f.kind, 'gte', raw, r[0])) && (r[1] === '' || ruleTest(f.kind, 'lte', raw, r[1]));
            }
            return s.not ? !ok : ok;
        }
        // Phần tử thỏa bộ lọc: "Khớp tất cả" dùng Và (&&) giữa các điều kiện, "Khớp ít nhất một" dùng Hoặc (||).
        function rowMatches(el) {
            var tests = [];
            fields.forEach(function (f) { if (isActive(f)) tests.push(function () { return fieldTest(el, f); }); });
            quick.forEach(function (q) { if (state.q.indexOf(q.label) >= 0) tests.push(function () { return quickTest(el, q); }); });
            if (tests.length === 0) return true;
            return state.any ? tests.some(function (t) { return t(); }) : tests.every(function (t) { return t(); });
        }

        // Số gọn kiểu Việt Nam: 500000 -> "500.000".
        function num(v) { var n = parseFloat(v); return isNaN(n) ? v : n.toLocaleString('vi-VN'); }
        // Đổi ngày yyyy-MM-dd sang dạng hiển thị dd/MM/yyyy.
        function day(v) { var p = String(v).split('-'); return p.length === 3 ? p[2] + '/' + p[1] + '/' + p[0] : v; }
        // Chữ tóm tắt điều kiện của ô lọc hiện trên nút, ví dụ "trừ Đã thanh toán", "từ 500.000".
        function summary(f) {
            var s = state.f[f.key], t;
            if (f.kind === 'select') t = s.vals.length <= 2 ? s.vals.join(', ') : s.vals[0] + ' +' + (s.vals.length - 1);
            else if (f.kind === 'text') t = '“' + s.text + '”';
            else if (f.kind === 'date' && s.preset) t = DATE_PRESETS.filter(function (x) { return x.id === s.preset; })[0].label.toLowerCase();
            else {
                var fmt = f.kind === 'date' ? day : num;
                t = s.from && s.to ? fmt(s.from) + ' – ' + fmt(s.to) : s.from ? 'từ ' + fmt(s.from) : 'đến ' + fmt(s.to);
            }
            return (s.not ? (f.kind === 'select' ? 'trừ ' : f.kind === 'text' ? 'không có ' : 'ngoài ') : '') + t;
        }

        // Nhãn nút Bộ lọc nâng cao: trạng thái mở / đóng và số điều kiện đang bật.
        function drawToggle() {
            var n = count();
            toggleBtn.classList.toggle('open', !row.hidden);
            toggleBtn.classList.toggle('has', n > 0);
            toggleBtn.setAttribute('aria-expanded', row.hidden ? 'false' : 'true');
            toggleBtn.innerHTML = '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M4 6h16M7 12h10M10 18h4"/></svg> ' +
                (row.hidden ? 'Bộ lọc nâng cao' : 'Ẩn bộ lọc') + (n ? ' <b class="fl-badge">' + n + '</b>' : '');
        }
        // Vẽ lại hàng nút lọc, nút Bộ lọc nâng cao và dòng kết quả theo trạng thái hiện tại.
        function draw() {
            drawToggle();
            row.innerHTML = '';
            quick.forEach(function (q) {
                var b = document.createElement('button');
                b.type = 'button';
                b.className = 'fl-quick' + (state.q.indexOf(q.label) >= 0 ? ' on' : '');
                b.textContent = q.label;
                b.addEventListener('click', function () {
                    var i = state.q.indexOf(q.label);
                    if (i >= 0) state.q.splice(i, 1); else state.q.push(q.label);
                    changed();
                });
                row.appendChild(b);
            });
            if (quick.length && fields.length) { var sep = document.createElement('span'); sep.className = 'fl-sep'; row.appendChild(sep); }
            fields.forEach(function (f) {
                var b = document.createElement('button');
                b.type = 'button';
                if (isActive(f)) {
                    b.className = 'fl-pill on';
                    b.innerHTML = '<span>' + esc(f.label) + '</span><b>' + esc(summary(f)) + '</b><i class="fl-x" role="button" aria-label="Bỏ lọc ' + esc(f.label) + '">×</i>';
                } else {
                    b.className = 'fl-pill';
                    b.innerHTML = '<span class="fl-plus">+</span> ' + esc(f.label);
                }
                b.addEventListener('click', function (e) {
                    e.stopPropagation();
                    if (e.target.classList.contains('fl-x')) { delete state.f[f.key]; closeFloat(); changed(); return; }
                    openFloat(b, function (box) { editor(box, f); });
                });
                row.appendChild(b);
            });
            var more = document.createElement('button');
            more.type = 'button';
            more.className = 'fl-more' + (state.any ? ' on' : '');
            more.innerHTML = '<span aria-hidden="true">⋯</span> ' + (state.any ? 'Khớp ít nhất một bộ lọc' : 'Tùy chọn khác');
            more.addEventListener('click', function (e) { e.stopPropagation(); openFloat(more, moreBox); });
            row.appendChild(more);

            var n = count();
            bar.innerHTML = '<span class="fl-result">Tìm thấy <b>' + shown + '</b>' + (total != null ? ' / ' + total : '') + ' ' + esc(noun) + '</span>' +
                (n ? '<button type="button" class="fl-link js-fl-clear">Xóa bộ lọc</button>' : '') +
                '<span class="grow"></span>' +
                (n ? '<button type="button" class="fl-link js-fl-save">Lưu bộ lọc này</button>' : '');
            var clr = bar.querySelector('.js-fl-clear');
            if (clr) clr.addEventListener('click', function () {
                state = { f: {}, q: [], any: false };
                try { localStorage.removeItem(lastKey); } catch (e) { }
                changed();
            });
            var sv = bar.querySelector('.js-fl-save');
            if (sv) sv.addEventListener('click', function (e) { e.stopPropagation(); openFloat(sv, saveBox); });
        }
        // Báo trang lọc lại khi điều kiện đổi (trang gọi setResult để cập nhật dòng kết quả).
        function changed() {
            try { if (count()) localStorage.setItem(lastKey, JSON.stringify(state)); } catch (e) { }
            draw();
            onChange();
        }

        // Mở bảng chọn nổi ngay dưới nút `anchor` (trên điện thoại admin.css đổi thành bảng trượt từ dưới lên); bấm lại nút đó thì đóng.
        function openFloat(anchor, build) {
            if (floatEl && floatOwner === anchor) { closeFloat(); return; }
            closeFloat();
            floatEl = document.createElement('div');
            floatEl.className = 'fl-pop';
            floatEl.addEventListener('click', function (e) { e.stopPropagation(); });
            build(floatEl);
            document.body.appendChild(floatEl);
            var r = anchor.getBoundingClientRect(), w = floatEl.offsetWidth;
            var left = Math.min(r.left, document.documentElement.clientWidth - w - 12);
            floatEl.style.left = Math.max(12, left) + window.scrollX + 'px';
            floatEl.style.top = r.bottom + 8 + window.scrollY + 'px';
            floatOwner = anchor;
            document.body.classList.add('fl-open');
            var first = floatEl.querySelector('input:not([type=radio]):not([type=checkbox])');
            if (first && window.matchMedia('(min-width: 721px)').matches) first.focus();
        }
        // Đóng bảng chọn nổi đang mở.
        function closeFloat() {
            if (floatEl) floatEl.remove();
            floatEl = null; floatOwner = null;
            document.body.classList.remove('fl-open');
        }
        document.addEventListener('click', closeFloat);
        document.addEventListener('keydown', function (e) { if (e.key === 'Escape') closeFloat(); });

        // Công tắc "Ẩn ..." trong bảng chọn: bật thì loại các dòng khớp điều kiện (Không).
        function toggle(text, on) {
            return '<label class="fl-switch"><span>' + esc(text) + '</span><input type="checkbox" class="js-not"' + (on ? ' checked' : '') + ' /><i></i></label>';
        }
        // Chân bảng chọn: Bỏ lọc / Áp dụng.
        function foot(clearText) {
            return '<div class="fl-foot"><button type="button" class="fl-link js-off">' + clearText + '</button><button type="button" class="btn-primary js-ok">Áp dụng</button></div>';
        }
        // Nội dung bảng chọn của một ô lọc theo kind: select (tích nhiều giá trị), number / date (từ - đến, ngày có mốc sẵn), text (chứa từ).
        function editor(box, f) {
            var s = state.f[f.key] || {};
            var h = '<h4>' + esc(f.label) + '</h4>';
            if (f.kind === 'select') {
                h += '<div class="fl-checks">' + optionsOf(f).map(function (o) {
                    return '<label class="fl-check"><input type="checkbox" value="' + esc(o) + '"' + ((s.vals || []).indexOf(o) >= 0 ? ' checked' : '') + ' /> ' + esc(o) + '</label>';
                }).join('') + '</div>' + toggle('Ẩn ' + noun + ' khớp lựa chọn', s.not);
            } else if (f.kind === 'text') {
                h += '<input type="text" class="fl-input js-text" autocomplete="off" placeholder="Nhập từ cần tìm" value="' + esc(s.text || '') + '" />' + toggle('Ẩn ' + noun + ' chứa từ này', s.not);
            } else {
                if (f.kind === 'date') {
                    h += DATE_PRESETS.map(function (p) {
                        return '<label class="fl-check"><input type="radio" name="flp" value="' + p.id + '"' + (s.preset === p.id ? ' checked' : '') + ' /> ' + p.label + '</label>';
                    }).join('') + '<label class="fl-check"><input type="radio" name="flp" value=""' + (!s.preset ? ' checked' : '') + ' /> Tự chọn</label>';
                }
                var t = f.kind === 'date' ? 'date' : 'number';
                h += '<div class="fl-range"><input type="' + t + '" class="fl-input js-from"' + (t === 'number' ? ' min="0"' : '') + ' placeholder="Từ" aria-label="' + esc(f.label) + ' từ" value="' + esc(s.preset ? '' : s.from || '') + '" />' +
                    '<input type="' + t + '" class="fl-input js-to"' + (t === 'number' ? ' min="0"' : '') + ' placeholder="Đến" aria-label="' + esc(f.label) + ' đến" value="' + esc(s.preset ? '' : s.to || '') + '" /></div>' +
                    toggle('Ẩn ' + noun + ' trong khoảng này', s.not);
            }
            box.innerHTML = h + foot('Bỏ lọc');
            box.querySelectorAll('.js-from, .js-to').forEach(function (i) {
                i.addEventListener('input', function () { var c = box.querySelector('input[name=flp][value=""]'); if (c) c.checked = true; });
            });
            // Đọc lựa chọn trong bảng vào state rồi lọc lại.
            function apply() {
                var ns = { not: box.querySelector('.js-not').checked };
                if (f.kind === 'select') ns.vals = Array.prototype.map.call(box.querySelectorAll('.fl-checks input:checked'), function (i) { return i.value; });
                else if (f.kind === 'text') ns.text = box.querySelector('.js-text').value.trim();
                else {
                    var p = box.querySelector('input[name=flp]:checked');
                    if (p && p.value) ns.preset = p.value;
                    else { ns.from = box.querySelector('.js-from').value; ns.to = box.querySelector('.js-to').value; }
                }
                state.f[f.key] = ns;
                if (!isActive(f)) delete state.f[f.key];
                closeFloat(); changed();
            }
            box.querySelector('.js-ok').addEventListener('click', apply);
            box.querySelector('.js-off').addEventListener('click', function () { delete state.f[f.key]; closeFloat(); changed(); });
            box.addEventListener('keydown', function (e) { if (e.key === 'Enter' && e.target.tagName === 'INPUT') { e.preventDefault(); apply(); } });
        }
        // Bảng "Tùy chọn khác": khớp tất cả bộ lọc (Và) hay ít nhất một bộ lọc (Hoặc).
        function moreBox(box) {
            box.innerHTML = '<h4>Hiện ' + esc(noun) + '</h4>' +
                '<label class="fl-check"><input type="radio" name="flany" value="0"' + (state.any ? '' : ' checked') + ' /> Khớp tất cả bộ lọc</label>' +
                '<label class="fl-check"><input type="radio" name="flany" value="1"' + (state.any ? ' checked' : '') + ' /> Khớp ít nhất một bộ lọc</label>' +
                '<div class="fl-foot"><button type="button" class="btn-primary js-ok">Áp dụng</button></div>';
            box.querySelector('.js-ok').addEventListener('click', function () {
                state.any = box.querySelector('input[name=flany]:checked').value === '1';
                closeFloat(); changed();
            });
        }

        // Danh sách bộ lọc đã lưu trong trình duyệt (localStorage, tối đa 10); bản cũ một bộ lọc (advfilter:) được giữ làm bộ lọc đang dùng.
        function savedList() {
            try { return JSON.parse(localStorage.getItem(listKey) || '[]') || []; } catch (e) { return []; }
        }
        // Ghi danh sách bộ lọc đã lưu.
        function writeList(list) {
            try { localStorage.setItem(listKey, JSON.stringify(list.slice(0, 10))); } catch (e) { }
        }
        // Số điều kiện của một bộ lọc đã lưu.
        function sizeOf(st) { return Object.keys(st.f || {}).length + (st.q || []).length; }
        // Bảng đặt tên rồi lưu bộ lọc hiện tại.
        function saveBox(box) {
            var name = fields.filter(isActive).map(function (f) { return f.label + ': ' + summary(f); }).concat(state.q).join(' · ');
            box.innerHTML = '<h4>Lưu bộ lọc</h4><input type="text" class="fl-input js-name" maxlength="60" value="' + esc(name.slice(0, 60)) + '" />' +
                '<div class="fl-foot"><button type="button" class="btn-primary js-ok">Lưu</button></div>';
            // Thêm bộ lọc hiện tại vào đầu danh sách (trùng tên thì thay).
            function ok() {
                var n = box.querySelector('.js-name').value.trim() || 'Bộ lọc';
                var list = savedList().filter(function (x) { return x.name !== n; });
                list.unshift({ name: n, state: JSON.parse(JSON.stringify(state)) });
                writeList(list);
                closeFloat();
                if (typeof showToast === 'function') showToast('Đã lưu bộ lọc "' + n + '"');
            }
            box.querySelector('.js-ok').addEventListener('click', ok);
            box.querySelector('.js-name').addEventListener('keydown', function (e) { if (e.key === 'Enter') { e.preventDefault(); ok(); } });
        }
        // Menu "Bộ lọc đã lưu": bấm tên để dùng lại, × để xóa.
        function savedBox(box) {
            var list = savedList();
            box.classList.add('fl-menu');
            box.innerHTML = list.length ? list.map(function (x, i) {
                return '<div class="fl-saved"><button type="button" class="js-use" data-i="' + i + '">' + esc(x.name) + '<small>' + sizeOf(x.state) + ' lọc</small></button><button type="button" class="fl-del js-del" data-i="' + i + '" aria-label="Xóa bộ lọc ' + esc(x.name) + '">×</button></div>';
            }).join('') : '<p class="fl-empty">Chưa có bộ lọc nào. Chọn bộ lọc rồi bấm "Lưu bộ lọc này".</p>';
            box.querySelectorAll('.js-use').forEach(function (b) {
                b.addEventListener('click', function () { load(list[+b.dataset.i].state); closeFloat(); changed(); });
            });
            box.querySelectorAll('.js-del').forEach(function (b) {
                b.addEventListener('click', function () { list.splice(+b.dataset.i, 1); writeList(list); savedBox(box); });
            });
        }
        // Nạp một trạng thái đã lưu, chỉ giữ ô lọc và nút Lọc nhanh còn có trong cấu hình hiện tại.
        function load(st) {
            state = { f: {}, q: [], any: !!(st && st.any) };
            if (!st) return;
            Object.keys(st.f || {}).forEach(function (k) {
                var f = byKey[k], v = st.f[k];
                if (!f) return;
                if (Array.isArray(v)) v = f.kind === 'select' ? { vals: v[0] ? [v[0]] : [] } : f.kind === 'text' ? { text: v[0] } : { from: v[0], to: v[1] };
                state.f[k] = v;
                if (!isActive(f)) delete state.f[k];
            });
            (st.q || []).forEach(function (l) { if (quick.some(function (q) { return q.label === l; })) state.q.push(l); });
        }

        btn.addEventListener('click', function (e) { e.stopPropagation(); openFloat(btn, savedBox); });
        try { load(JSON.parse(localStorage.getItem(lastKey) || 'null')); } catch (e) { }
        draw();

        return {
            matches: rowMatches,
            count: count,
            setResult: function (n, all) { shown = n; total = all == null ? null : all; draw(); }
        };
    }

    // Bộ lọc cho .dtable: có data-filter thì dùng filterPanel() theo cấu hình, không có thì tự dựng ô lọc theo từng cột (columnType()) rồi gọi filterPanel().
    function advancedPanel(card, rows, onChange) {
        var btn = card.querySelector('.js-adv'), panel = card.querySelector('.adv-panel');
        if (!btn || !panel) return null;
        if (card.dataset.filter) return filterPanel(btn, panel, rows, JSON.parse(card.dataset.filter), onChange);

        var KIND = { choice: 'select', money: 'number', number: 'number', date: 'date', text: 'text' };
        var fields = [];
        Array.prototype.forEach.call(card.querySelectorAll('thead th'), function (th, i) {
            if (th.classList.contains('col-act')) return;
            var cells = rows.map(function (tr) { return tr.children[i] ? tr.children[i].textContent.trim() : ''; });
            var t = columnType(cells);
            fields.push({ key: 'c' + i, label: th.textContent.trim(), kind: KIND[t.type], col: i, options: t.values || null });
        });
        if (fields.length === 0) { btn.hidden = true; return null; }
        return filterPanel(btn, panel, rows, { id: location.pathname + '#' + card.id, noun: 'kết quả', fields: fields, quick: [] }, onChange);
    }

    return { fold: fold, matches: matches, parseNumber: parseNumber, parseDate: parseDate, advancedPanel: advancedPanel, filterPanel: filterPanel };
})();

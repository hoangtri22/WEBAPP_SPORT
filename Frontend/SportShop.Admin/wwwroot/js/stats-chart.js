// Biểu đồ trang Thống kê doanh thu: đọc số liệu (data-v, data-at) của bảng bên trái nên luôn khớp bảng; mỗi biểu đồ có thẻ số tổng, cột nhóm theo kỳ (hoặc đường theo thời gian) để thấy lên xuống, chú giải ở dưới.
(function () {
    var SERIES = ['#0e9384', '#e8730c', '#2f6fd6', '#8b5cf6', '#e0457b', '#a16207', '#0891b2', '#65a30d', '#64748b', '#c026d3'], PREV = '#a3b1bf', CATS = 6, NS = 'http://www.w3.org/2000/svg';

    // 1234567 -> "1.234.567đ", giống Fmt.Money().
    function money(v) { return Math.round(v).toLocaleString('vi-VN') + 'đ'; }

    // Rút gọn tiền cho trục và nhãn: 1.200.000 -> "1,2 tr", giống Fmt.Compact().
    function compact(v) {
        var a = Math.abs(v), f = function (n, d) { return n.toLocaleString('vi-VN', { maximumFractionDigits: d }); };
        return a >= 1e9 ? f(v / 1e9, 2) + ' tỷ' : a >= 1e6 ? f(v / 1e6, 1) + ' tr' : a >= 1e3 ? f(v / 1e3, 0) + 'k' : f(v, 0);
    }

    // Mức tăng giảm của cur so với old: { text: "▲ 12,5%", cls: "up" | "down" | "" }; old bằng 0 thì không so được.
    function delta(cur, old) {
        if (!old) return { text: '', cls: '' };
        var p = (cur - old) / Math.abs(old) * 100, s = Math.abs(p).toLocaleString('vi-VN', { maximumFractionDigits: 1 }) + '%';
        return p > 0 ? { text: '▲ ' + s, cls: 'up' } : p < 0 ? { text: '▼ ' + s, cls: 'down' } : { text: '= 0%', cls: '' };
    }

    function sum(a) { return a.reduce(function (s, v) { return s + v; }, 0); }

    // Tạo phần tử HTML với class và chữ.
    function el(tag, cls, text) {
        var e = document.createElement(tag);
        if (cls) e.className = cls;
        if (text != null) e.textContent = text;
        return e;
    }

    // Tạo phần tử SVG với các thuộc tính.
    function svg(tag, attrs, parent, text) {
        var e = document.createElementNS(NS, tag);
        for (var k in attrs) e.setAttribute(k, attrs[k]);
        if (text != null) e.textContent = text;
        if (parent) parent.appendChild(e);
        return e;
    }

    // Ngày yyyy-MM-dd theo giờ máy.
    function day(s) { var p = s.split('-'); return new Date(+p[0], +p[1] - 1, +p[2]); }
    function two(n) { return (n < 10 ? '0' : '') + n; }
    function dm(d) { return two(d.getDate()) + '/' + two(d.getMonth() + 1); }

    // Đọc bảng thành { cols, first, rows: [{ label, values, at, tr }] }, gồm cả hàng đang ẩn vì phân trang.
    function readTable(table) {
        var rows = [];
        Array.prototype.forEach.call(table.tBodies[0].rows, function (tr) {
            var cells = tr.querySelectorAll('td[data-v]');
            if (cells.length === 0) return;
            rows.push({ label: tr.cells[0].textContent.trim(), at: tr.dataset.at || '', tr: tr, values: Array.prototype.map.call(cells, function (c) { return +c.dataset.v; }) });
        });
        return {
            cols: Array.prototype.map.call(table.tHead.querySelectorAll('th.num'), function (th) { return th.textContent.trim(); }),
            first: table.tHead.rows[0].cells[0].textContent.trim().toLowerCase(),
            rows: rows, from: table.dataset.from, to: table.dataset.to
        };
    }

    // Gộp hóa đơn theo thời gian: một ngày thì theo giờ, đến 92 ngày theo ngày, đến 400 ngày theo tuần, dài hơn theo tháng; mốc không có hóa đơn ghi 0.
    function timeBuckets(data) {
        var from = day(data.from), to = day(data.to), days = Math.round((to - from) / 864e5) + 1;
        var unit = days === 1 ? 'giờ' : days <= 92 ? 'ngày' : days <= 400 ? 'tuần' : 'tháng', list = [], index = {};
        // Mốc bắt đầu của kỳ chứa thời điểm d.
        function startOf(d) {
            if (unit === 'giờ') return new Date(d.getFullYear(), d.getMonth(), d.getDate(), d.getHours());
            if (unit === 'tháng') return new Date(d.getFullYear(), d.getMonth(), 1);
            var s = new Date(d.getFullYear(), d.getMonth(), d.getDate());
            if (unit === 'tuần') s.setDate(s.getDate() - (s.getDay() + 6) % 7);
            return s;
        }
        // Thêm một mốc; nhãn kỳ đầu và cuối không vượt khoảng ngày đang chọn.
        function add(s) {
            var tip, label;
            if (unit === 'giờ') { label = s.getHours() + 'h'; tip = label + ' ngày ' + dm(s); }
            else if (unit === 'tháng') { label = (s.getMonth() + 1) + '/' + s.getFullYear(); tip = 'Tháng ' + label; }
            else if (unit === 'tuần') {
                var e = new Date(s.getFullYear(), s.getMonth(), s.getDate() + 6), a = s < from ? from : s, z = e > to ? to : e;
                label = dm(a); tip = 'Tuần ' + dm(a) + ' – ' + dm(z) + '/' + z.getFullYear();
            }
            else { label = dm(s); tip = 'Ngày ' + dm(s) + '/' + s.getFullYear(); }
            index[+s] = list.length;
            list.push({ label: label, tip: tip, value: 0, count: 0 });
        }
        var last = unit === 'giờ' ? new Date(to.getFullYear(), to.getMonth(), to.getDate(), 23) : to;
        for (var s = startOf(from); s <= last;) {
            add(s);
            s = unit === 'giờ' ? new Date(s.getFullYear(), s.getMonth(), s.getDate(), s.getHours() + 1)
                : unit === 'tháng' ? new Date(s.getFullYear(), s.getMonth() + 1, 1)
                : new Date(s.getFullYear(), s.getMonth(), s.getDate() + (unit === 'tuần' ? 7 : 1));
        }
        data.rows.forEach(function (r) {
            var b = list[index[+startOf(new Date(r.at))]];
            if (b) { b.value += r.values[0]; b.count++; }
        });
        return { unit: unit, list: list };
    }

    // Nhãn kỳ ngắn cho trục: "Tháng 3/2026" -> "T3/2026", "Quý 2" -> "Q2"; tip là tên đầy đủ.
    function periodPoints(cols) {
        return cols.map(function (c) { return { label: c.replace('Tháng ', 'T').replace('Quý ', 'Q'), tip: /^\d+$/.test(c) ? 'Năm ' + c : c }; });
    }

    // Thẻ "Kỳ cao nhất": kỳ có tổng các chuỗi đang vẽ lớn nhất.
    function bestPeriod(points, series) {
        var best = -Infinity, at = 0;
        points.forEach(function (p, i) { var v = sum(series.map(function (s) { return s.values[i]; })); if (v > best) { best = v; at = i; } });
        return { label: 'Kỳ cao nhất · ' + points[at].tip, value: money(best), tone: 'b' };
    }

    // Chuyển bảng thành dữ liệu vẽ { type: line | columns, points, series, tiles, sub }; bảng nhiều đối tượng (nhân viên, khách hàng, sản phẩm) vẽ theo pick: "top" hoặc chỉ số một dòng.
    function model(table, data, pick) {
        var kind = table.dataset.chart, TOP = +table.dataset.top || 5;
        if (kind === 'time') {
            var t = timeBuckets(data), vals = t.list.map(function (b) { return b.value; });
            return {
                type: 'line', sub: 'Tổng tiền hóa đơn theo ' + t.unit,
                points: t.list.map(function (b) { return { label: b.label, tip: b.tip, note: b.count + ' hóa đơn' }; }),
                series: [{ name: 'Tổng tiền hóa đơn', color: SERIES[0], values: vals }],
                tiles: [{ label: 'Tổng tiền hóa đơn', value: money(sum(vals)), tone: 'a' }, { label: 'Số hóa đơn', value: data.rows.length.toLocaleString('vi-VN'), tone: 'b' }]
            };
        }
        var last = data.cols.length - 1;
        // Loại sản phẩm: mỗi loại một cặp cột kỳ trước – kỳ này (cột 3 và cột 1 của bảng), các loại nhỏ gộp thành Khác.
        if (kind === 'compare') {
            var cats = data.rows.slice(0, CATS), rest = data.rows.slice(CATS);
            var items = cats.map(function (r) { return { label: r.label, cur: r.values[1], old: r.values[3] }; });
            if (rest.length) items.push({ label: 'Khác (' + rest.length + ')', cur: sum(rest.map(function (r) { return r.values[1]; })), old: sum(rest.map(function (r) { return r.values[3]; })) });
            var cur = sum(data.rows.map(function (r) { return r.values[1]; })), old = sum(data.rows.map(function (r) { return r.values[3]; })), d = delta(cur, old);
            return {
                type: 'columns', compare: true, sub: 'Kỳ này so với kỳ trước, từng loại sản phẩm',
                points: items.map(function (it) { return { label: it.label.length > 12 ? it.label.slice(0, 11) + '…' : it.label, tip: it.label }; }),
                series: [{ name: 'Kỳ trước', color: PREV, values: items.map(function (it) { return it.old; }) }, { name: 'Kỳ này', color: SERIES[0], values: items.map(function (it) { return it.cur; }) }],
                tiles: [{ label: 'Doanh thu kỳ này', value: money(cur), tone: 'a' }, { label: 'So với kỳ trước', value: d.text || 'Chưa có số kỳ trước', tone: 'b', cls: d.cls }]
            };
        }
        var points = periodPoints(data.cols.slice(0, last));
        // Tất cả sản phẩm: mỗi kỳ một cột doanh thu (mỗi cột một màu) của dòng đang bấm, tên và tổng tiền của sản phẩm ghi ở dòng phụ.
        if (kind === 'row') {
            var one = data.rows[pick];
            return {
                type: 'columns', single: true, amount: true, rainbow: true, sub: one.label + ' · ' + money(one.values[last]), points: points,
                series: [{ name: one.label, color: SERIES[0], values: one.values.slice(0, last) }], tiles: []
            };
        }
        // Thu, chi, lợi nhuận: mỗi kỳ một nhóm 3 cột.
        if (kind === 'columns') {
            var unit = data.cols[0].split(' ')[0].toLowerCase().replace(/^\d+$/, 'năm'), profit = data.rows[2] ? data.rows[2].values[last] : 0;
            return {
                type: 'columns', sub: 'Thu, chi và lợi nhuận từng ' + unit, points: points,
                series: data.rows.map(function (r, i) { return { name: r.label, color: SERIES[i], values: r.values.slice(0, last) }; }),
                tiles: [{ label: 'Tổng thu', value: money(data.rows[0].values[last]), tone: 'a' }, { label: 'Lợi nhuận', value: money(profit), tone: 'b', cls: profit < 0 ? 'down' : '' }]
            };
        }
        // Nhân viên, khách hàng: top 5, sản phẩm: Top 5 (data-top) theo tổng (mặc định) hoặc một đối tượng, mỗi kỳ một nhóm cột; màu theo hạng nên không đổi khi chọn riêng.
        var ranked = data.rows.slice().sort(function (a, b) { return b.values[last] - a.values[last]; }), n = Math.min(TOP, ranked.length);
        var chosen = pick === 'top' ? ranked.slice(0, TOP) : [data.rows[pick]];
        var series = chosen.map(function (r) { var k = ranked.indexOf(r); return { name: r.label, color: SERIES[k < TOP ? k : 0], values: r.values.slice(0, last) }; });
        var top = pick === 'top';
        return {
            type: 'columns', points: points, series: series, single: series.length === 1,
            sub: top ? 'Tất cả ' + data.first + ' trong Top ' + n : chosen[0].label,
            tiles: [{ label: top ? 'Doanh thu Top ' + n : 'Doanh thu cả kỳ', value: money(sum(chosen.map(function (r) { return r.values[last]; }))), tone: 'a' }, bestPeriod(points, series)]
        };
    }

    // Các mốc trục tiền tròn số, luôn có 0.
    function ticks(min, max) {
        var span = Math.max(max, 0) - Math.min(min, 0) || 1, raw = span / 4, p = Math.pow(10, Math.floor(Math.log(raw) / Math.LN10)), n = raw / p;
        var step = (n <= 1 ? 1 : n <= 2 ? 2 : n <= 2.5 ? 2.5 : n <= 5 ? 5 : 10) * p, out = [];
        for (var v = Math.floor(Math.min(min, 0) / step) * step; v < Math.max(max, 0) + step - 1e-9; v += step) out.push(Math.round(v));
        return out;
    }

    // Đặt hộp chú giải cạnh điểm (x, y) và giữ trong khung biểu đồ.
    function placeTip(tip, box, x, y) {
        tip.hidden = false;
        var w = tip.offsetWidth, h = tip.offsetHeight, left = x + 14;
        if (left + w > box.clientWidth) left = x - w - 14;
        tip.style.left = Math.max(0, Math.min(left, box.clientWidth - w)) + 'px';
        tip.style.top = Math.max(0, Math.min(y - h / 2, box.clientHeight - h)) + 'px';
    }

    // Nội dung hộp chú giải: tiêu đề và các dòng { v, name, color, d } (d là mức tăng giảm).
    function fillTip(tip, title, lines) {
        tip.textContent = '';
        tip.appendChild(el('small', '', title));
        lines.forEach(function (l) {
            var row = el('div', 'sc-tip-row');
            if (l.color) { var key = el('i'); key.style.background = l.color; row.appendChild(key); }
            row.appendChild(el('b', '', l.v));
            if (l.name) row.appendChild(el('span', '', l.name));
            if (l.d && l.d.text) row.appendChild(el('em', l.d.cls, l.d.text));
            tip.appendChild(row);
        });
    }

    // Lưới ngang và nhãn trục tiền bên trái.
    function grid(root, ys, Y, L, W, R) {
        ys.forEach(function (v) {
            svg('line', { x1: L, x2: W - R, y1: Y(v), y2: Y(v), 'class': v === 0 ? 'sc-zero' : 'grid-line' }, root);
            svg('text', { x: L - 10, y: Y(v) + 4, 'text-anchor': 'end', 'class': 'axis' }, root, compact(v));
        });
    }

    // Chọn kỳ bằng chuột hoặc phím mũi tên cho biểu đồ n kỳ; index(x) đổi tọa độ chuột thành kỳ.
    function interact(root, n, index, pick, clear) {
        var at = -1;
        function go(i) { at = Math.max(0, Math.min(n - 1, i)); pick(at); }
        function off() { at = -1; clear(); }
        root.addEventListener('pointermove', function (e) { go(index(e.clientX - root.getBoundingClientRect().left)); });
        root.addEventListener('pointerleave', off);
        root.addEventListener('focus', function () { if (at < 0) go(n - 1); });
        root.addEventListener('blur', off);
        root.addEventListener('keydown', function (e) {
            var to = { ArrowLeft: at - 1, ArrowRight: at + 1, Home: 0, End: n - 1 }[e.key];
            if (to == null) return;
            e.preventDefault();
            go(to);
        });
    }

    // Biểu đồ đường theo thời gian: vùng tô nhạt dưới đường, đỉnh cao nhất có nhãn, vạch dò hiện số tiền và mức tăng giảm so với mốc trước.
    function drawLine(box, m) {
        var W = Math.max(box.clientWidth, 260), H = Math.max(box.clientHeight, 160), L = 58, R = 18, T = 22, B = 34, n = m.points.length, s = m.series[0], vs = s.values;
        var ys = ticks(Math.min.apply(null, vs), Math.max.apply(null, vs)), y0 = ys[0], y1 = ys[ys.length - 1];
        function X(i) { return n === 1 ? (L + W - R) / 2 : L + i * (W - L - R) / (n - 1); }
        function Y(v) { return T + (y1 - v) * (H - T - B) / (y1 - y0 || 1); }
        var root = svg('svg', { 'class': 'sc-svg', width: W, height: H, viewBox: '0 0 ' + W + ' ' + H, tabindex: 0, role: 'img', 'aria-label': m.sub + '. Số liệu đầy đủ ở bảng bên cạnh.' }, box);
        grid(root, ys, Y, L, W, R);
        var every = Math.max(1, Math.ceil(n / Math.max(2, Math.floor((W - L - R) / 62))));
        m.points.forEach(function (p, i) {
            if (i % every && !(i === n - 1 && n > 1 && i % every > every * .7)) return;
            svg('text', { x: X(i), y: H - 10, 'text-anchor': n > 1 && i === n - 1 ? 'end' : 'middle', 'class': 'axis' }, root, p.label);
        });
        var d = vs.map(function (v, i) { return (i ? 'L' : 'M') + X(i).toFixed(2) + ' ' + Y(v).toFixed(2); }).join('');
        svg('path', { d: d + 'L' + X(n - 1) + ' ' + Y(0) + 'L' + X(0) + ' ' + Y(0) + 'Z', fill: s.color, opacity: .1 }, root);
        svg('path', { d: d, 'class': 'sc-line', stroke: s.color }, root);
        if (n <= 31) vs.forEach(function (v, i) { svg('circle', { cx: X(i), cy: Y(v), r: n <= 12 ? 4 : 3, fill: s.color, 'class': 'sc-dot' }, root); });
        var top = vs.indexOf(Math.max.apply(null, vs)), tx = X(top);
        if (vs[top] > 0) svg('text', { x: tx, y: Y(vs[top]) - 9, 'text-anchor': tx > W - R - 50 ? 'end' : tx < L + 50 ? 'start' : 'middle', 'class': 'sc-peak' }, root, compact(vs[top]));
        var cross = svg('line', { y1: T, y2: H - B, 'class': 'sc-cross', visibility: 'hidden' }, root), mark = svg('circle', { r: 5, fill: s.color, 'class': 'sc-dot', visibility: 'hidden' }, root);
        var tip = el('div', 'sc-tip');
        tip.hidden = true;
        box.appendChild(tip);
        interact(root, n, function (x) { return n === 1 ? 0 : Math.round((x - L) * (n - 1) / (W - L - R)); }, function (i) {
            cross.setAttribute('x1', X(i)); cross.setAttribute('x2', X(i)); cross.setAttribute('visibility', 'visible');
            mark.setAttribute('cx', X(i)); mark.setAttribute('cy', Y(vs[i])); mark.setAttribute('visibility', 'visible');
            fillTip(tip, m.points[i].tip, [{ v: money(vs[i]), name: m.points[i].note, color: s.color, d: i ? delta(vs[i], vs[i - 1]) : null }]);
            placeTip(tip, box, X(i), T + (H - T - B) / 2);
        }, function () { tip.hidden = true; cross.setAttribute('visibility', 'hidden'); mark.setAttribute('visibility', 'hidden'); });
    }

    // Đường viền một cột: bo 4px ở đầu cột (trên với số dương, dưới với số âm), chân cột vuông sát mốc 0.
    function barPath(x, w, yv, y0) {
        var h = Math.abs(yv - y0), r = Math.min(4, w / 2, h), up = yv < y0, t = up ? yv : y0, b = up ? y0 : yv;
        if (h < .5) return '';
        return up
            ? 'M' + x + ' ' + b + 'V' + (t + r) + 'Q' + x + ' ' + t + ' ' + (x + r) + ' ' + t + 'H' + (x + w - r) + 'Q' + (x + w) + ' ' + t + ' ' + (x + w) + ' ' + (t + r) + 'V' + b + 'Z'
            : 'M' + x + ' ' + t + 'V' + (b - r) + 'Q' + x + ' ' + b + ' ' + (x + r) + ' ' + b + 'H' + (x + w - r) + 'Q' + (x + w) + ' ' + b + ' ' + (x + w) + ' ' + (b - r) + 'V' + t + 'Z';
    }

    // Biểu đồ cột chồng, dùng thay cột nhóm khi chọn nhiều kỳ làm cột quá mảnh: mỗi kỳ một cột rộng, mỗi chuỗi một đoạn màu (khe 2px), đỉnh cột là tổng kỳ; chú giải ghi tổng kỳ, mức tăng giảm và từng chuỗi.
    function drawStack(box, m) {
        var W = Math.max(box.clientWidth, 260), H = Math.max(box.clientHeight, 160), L = 58, R = 12, T = 18, B = 34, n = m.points.length;
        var totals = m.points.map(function (p, i) { return sum(m.series.map(function (s) { return s.values[i]; })); });
        var ys = ticks(0, Math.max.apply(null, totals)), y0 = ys[0], y1 = ys[ys.length - 1], slot = (W - L - R) / n, cw = Math.max(6, Math.min(slot * .62, 48));
        function Y(v) { return T + (y1 - v) * (H - T - B) / (y1 - y0 || 1); }
        var root = svg('svg', { 'class': 'sc-svg', width: W, height: H, viewBox: '0 0 ' + W + ' ' + H, tabindex: 0, role: 'img', 'aria-label': m.sub + ', cột chồng theo kỳ. Số liệu đầy đủ ở bảng bên cạnh.' }, box);
        grid(root, ys, Y, L, W, R);
        var hover = svg('rect', { y: T - 6, height: H - T - B + 6, width: slot, rx: 6, 'class': 'sc-hover', visibility: 'hidden' }, root);
        var every = Math.max(1, Math.ceil(n / Math.max(2, Math.floor((W - L - R) / 56))));
        m.points.forEach(function (p, i) {
            var x = L + i * slot + (slot - cw) / 2, acc = 0, topJ = -1;
            m.series.forEach(function (s, j) { if (s.values[i] > 0) topJ = j; });
            m.series.forEach(function (s, j) {
                var v = s.values[i];
                if (!(v > 0)) return;
                var bottom = acc > 0 ? Y(acc) - 2 : Y(acc), top = Y(acc + v);
                acc += v;
                if (bottom - top < .5) return;
                var d = j === topJ ? barPath(x, cw, top, bottom) : 'M' + x + ' ' + top + 'H' + (x + cw) + 'V' + bottom + 'H' + x + 'Z';
                if (d) svg('path', { d: d, fill: s.color, 'class': 'sc-col' }, root);
            });
            if (i % every === 0) svg('text', { x: L + i * slot + slot / 2, y: H - 10, 'text-anchor': 'middle', 'class': 'axis' }, root, p.label);
        });
        var tip = el('div', 'sc-tip');
        tip.hidden = true;
        box.appendChild(tip);
        interact(root, n, function (x) { return Math.floor((x - L) / slot); }, function (i) {
            hover.setAttribute('x', L + i * slot); hover.setAttribute('visibility', 'visible');
            var lines = [{ v: money(totals[i]), name: 'Tổng kỳ', d: i ? delta(totals[i], totals[i - 1]) : null }];
            m.series.slice().reverse().forEach(function (s) { if (s.values[i] > 0) lines.push({ v: money(s.values[i]), name: s.name, color: s.color }); });
            fillTip(tip, m.points[i].tip, lines);
            placeTip(tip, box, L + i * slot + slot / 2, T + (H - T - B) / 2);
        }, function () { tip.hidden = true; hover.setAttribute('visibility', 'hidden'); });
    }

    // Biểu đồ cột nhóm: mỗi kỳ một nhóm, số âm vẽ dưới mốc 0; một chuỗi thì ghi ▲/▼ % so kỳ trước trên đầu cột, m.amount thì ghi số tiền, m.wide thì cột to hơn, m.rainbow thì mỗi kỳ một màu SERIES; cột mảnh dưới 9px thì chuyển sang drawStack().
    function drawColumns(box, m) {
        var W = Math.max(box.clientWidth, 260), H = Math.max(box.clientHeight, 160), L = 58, R = 12, T = m.single ? 30 : 18, B = 34, n = m.points.length, k = m.series.length;
        var all = [].concat.apply([], m.series.map(function (s) { return s.values; })), ys = ticks(Math.min.apply(null, all), Math.max.apply(null, all) || (m.amount ? 1e6 : 0));
        var slot0 = (W - L - R) / n;
        if (k > 1 && !m.compare && Math.min(slot0 * (k > 5 ? .9 : .74), k * 22) / k < 9 && all.every(function (v) { return v >= 0; })) { drawStack(box, m); return; }
        var y0 = ys[0], y1 = ys[ys.length - 1], slot = (W - L - R) / n, gw = Math.min(slot * (k > 5 ? .9 : .74), k * (m.amount ? 72 : m.single || m.wide ? 44 : 22)), bw = gw / k;
        function Y(v) { return T + (y1 - v) * (H - T - B) / (y1 - y0 || 1); }
        var root = svg('svg', { 'class': 'sc-svg', width: W, height: H, viewBox: '0 0 ' + W + ' ' + H, tabindex: 0, role: 'img', 'aria-label': m.sub + '. Số liệu đầy đủ ở bảng bên cạnh.' }, box);
        grid(root, ys, Y, L, W, R);
        var hover = svg('rect', { y: T - 6, height: H - T - B + 6, width: slot, rx: 6, 'class': 'sc-hover', visibility: 'hidden' }, root);
        var every = Math.max(1, Math.ceil(n / Math.max(2, Math.floor((W - L - R) / 56))));
        m.points.forEach(function (p, i) {
            var gx = L + i * slot + (slot - gw) / 2;
            m.series.forEach(function (s, j) {
                var d = barPath(gx + j * bw + 1, Math.max(bw - 2, 1), Y(s.values[i]), Y(0));
                if (d) svg('path', { d: d, fill: m.rainbow ? SERIES[i % SERIES.length] : s.color, 'class': 'sc-col' }, root);
            });
            if (m.amount) {
                var a = m.series[0].values[i];
                if (a > 0 && (slot >= 46 || a === Math.max.apply(null, all))) svg('text', { x: gx + gw / 2, y: Y(a) - 8, 'text-anchor': 'middle', 'class': 'sc-peak' }, root, compact(a));
            }
            else if (m.single && i > 0) {
                var v = m.series[0].values[i], dd = delta(v, m.series[0].values[i - 1]);
                if (dd.text) svg('text', { x: gx + gw / 2, y: Y(Math.max(v, 0)) - 8, 'text-anchor': 'middle', 'class': 'sc-delta ' + dd.cls }, root, dd.text);
            }
            if (i % every === 0) svg('text', { x: L + i * slot + slot / 2, y: H - 10, 'text-anchor': 'middle', 'class': 'axis' }, root, p.label);
        });
        var tip = el('div', 'sc-tip');
        tip.hidden = true;
        box.appendChild(tip);
        interact(root, n, function (x) { return Math.floor((x - L) / slot); }, function (i) {
            hover.setAttribute('x', L + i * slot); hover.setAttribute('visibility', 'visible');
            fillTip(tip, m.points[i].tip, m.series.map(function (s, j) {
                var d = m.compare ? (j === 1 ? delta(s.values[i], m.series[0].values[i]) : null) : i ? delta(s.values[i], s.values[i - 1]) : null;
                return { v: money(s.values[i]), name: s.name, color: m.rainbow ? SERIES[i % SERIES.length] : s.color, d: d };
            }));
            placeTip(tip, box, L + i * slot + slot / 2, T + (H - T - B) / 2);
        }, function () { tip.hidden = true; hover.setAttribute('visibility', 'hidden'); });
    }

    // Chia bảng nhiều cột số thành các bảng con tối đa max cột (mặc định 9; lặp cột đầu, ghi khoảng kỳ) chỉ hiện khi in, vì khổ A4 ngang không chứa hết bảng 12 quý hay 24 tháng; fitPages() gọi lại với max lớn hơn khi thu nhỏ.
    function splitForPrint(table, max) {
        var head = table.tHead.rows[0], n = head.cells.length - 1, card = table.closest('.stat-card'), old = card.querySelector('.print-split');
        max = max || 9;
        if (old) old.remove();
        card.classList.remove('has-split');
        if (n <= max + 1) return;
        var parts = Math.ceil(n / max), per = Math.ceil(n / parts), wrap = el('div', 'print-split');
        for (var p = 0; p < parts; p++) {
            var a = 1 + p * per, b = Math.min(n, a + per - 1), t = document.createElement('table');
            t.className = 'stat-tbl';
            var last = b === n && /^Tổng/.test(head.cells[n].textContent.trim()) ? b - 1 : b, name = function (i) { return head.cells[i].textContent.trim(); };
            t.createCaption().textContent = 'Phần ' + (p + 1) + '/' + parts + ': ' + name(a) + (last > a ? ' – ' + name(last) : '') + (last < b ? ' và cột ' + name(b) : '');
            [table.tHead].concat([].slice.call(table.tBodies), table.tFoot ? [table.tFoot] : []).forEach(function (sec) {
                var out = t.appendChild(sec.cloneNode(false));
                [].forEach.call(sec.rows, function (r) {
                    var tr = out.appendChild(r.cloneNode(false));
                    tr.removeAttribute('hidden');
                    if (r.cells.length === 1) { tr.appendChild(r.cells[0].cloneNode(true)).colSpan = b - a + 2; return; }
                    tr.appendChild(r.cells[0].cloneNode(true));
                    for (var i = a; i <= b; i++) tr.appendChild(r.cells[i].cloneNode(true));
                });
            });
            wrap.appendChild(t);
        }
        card.classList.add('has-split');
        table.parentNode.after(wrap);
    }

    var printHooks = [];
    // Vẽ biểu đồ của một cặp bảng - biểu đồ: thẻ số, biểu đồ, chú giải; bảng nhiều đối tượng có ô chọn Top 5 (sản phẩm Top 5) / từng dòng, bấm dòng trong bảng cũng xem riêng dòng đó.
    function setup(pair) {
        var table = pair.querySelector('table[data-chart]'), card = pair.querySelector('.stat-chart');
        if (!table || !card) return;
        splitForPrint(table);
        var data = readTable(table), box = card.querySelector('.sc-plot'), legend = card.querySelector('.sc-legend'), tiles = card.querySelector('.sc-tiles'), select = card.querySelector('.sc-pick');
        if (!data.rows.some(function (r) { return r.values.some(Boolean); })) {
            card.querySelector('.empty').hidden = false;
            [box, tiles, legend].forEach(function (e) { e.hidden = true; });
            return;
        }
        var pick = 'top', m, width = '', printing = false, TOP = +table.dataset.top || 5;
        if (table.dataset.chart === 'pivot' && data.rows.length > 1) {
            select.hidden = false;
            select.appendChild(new Option('Top ' + Math.min(TOP, data.rows.length), 'top'));
            data.rows.forEach(function (r, i) {
                select.appendChild(new Option(r.label, String(i)));
                r.tr.classList.add('sc-pickable');
                r.tr.title = 'Xem biểu đồ';
                r.tr.addEventListener('click', function (e) { if (!e.target.closest('a')) choose(pick === String(i) ? 'top' : String(i)); });
            });
            select.addEventListener('change', function () { choose(select.value); });
        }
        // Bảng tất cả sản phẩm: mở trang xem sẵn dòng đầu (doanh thu cao nhất), bấm hoặc Enter / phím cách ở dòng nào thì vẽ dòng đó.
        if (table.dataset.chart === 'row') {
            pick = '0';
            data.rows.forEach(function (r, i) {
                r.tr.classList.add('sc-pickable');
                r.tr.classList.toggle('sc-sel', i === 0);
                r.tr.title = 'Xem biểu đồ';
                r.tr.tabIndex = 0;
                r.tr.addEventListener('click', function () { choose(String(i)); });
                r.tr.addEventListener('keydown', function (e) { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); choose(String(i)); } });
            });
        }
        // Đổi đối tượng đang xem (top hoặc chỉ số dòng) rồi vẽ lại; dòng đang xem được tô trong bảng.
        function choose(v) {
            pick = v;
            select.value = v;
            data.rows.forEach(function (r, i) { r.tr.classList.toggle('sc-sel', String(i) === v); });
            render();
        }
        // Dựng lại thẻ số, chú giải và biểu đồ theo đối tượng đang chọn.
        function render() {
            m = model(table, data, pick === 'top' ? 'top' : +pick);
            card.querySelector('.sc-sub').textContent = m.sub;
            tiles.textContent = '';
            m.tiles.forEach(function (t) {
                var tile = el('div', 'sc-tile ' + t.tone);
                tile.appendChild(el('small', '', t.label));
                tile.appendChild(el('b', t.cls || '', t.value));
                tiles.appendChild(tile);
            });
            legend.textContent = '';
            legend.hidden = m.series.length < 2;
            m.series.forEach(function (s) {
                var key = el('span'), dot = el('i');
                dot.style.background = s.color;
                key.appendChild(dot);
                key.appendChild(document.createTextNode(s.name));
                legend.appendChild(key);
            });
            width = '';
            draw();
        }
        // Vẽ lại biểu đồ theo bề rộng và chiều cao hiện tại của vùng vẽ (cao bằng phần còn lại của thẻ, thẻ cao bằng bảng bên trái).
        function draw() {
            if (printing) return;
            var size = box.clientWidth + 'x' + box.clientHeight;
            if (size === width || box.clientWidth === 0) return;
            width = size;
            box.textContent = '';
            (m.type === 'line' ? drawLine : drawColumns)(box, m);
        }
        // Khi in: vẽ lại ở khung cố định w x 260 (mặc định 1000, fitPages() truyền 1000 / tỉ lệ thu nhỏ) để SVG co theo bề rộng trang in thay vì giữ kích thước cột hẹp trên màn hình; in xong vẽ lại theo màn hình.
        pair.printDraw = function (on, w) {
            printing = on;
            box.textContent = '';
            if (!on) { width = ''; draw(); return; }
            box.style.cssText = 'width:' + (w || 1000) + 'px;height:260px;flex:none';
            (m.type === 'line' ? drawLine : drawColumns)(box, m);
            box.style.cssText = '';
        };
        printHooks.push(pair.printDraw);
        render();
        if (window.ResizeObserver) new ResizeObserver(draw).observe(box);
        else window.addEventListener('resize', draw);
    }
    document.querySelectorAll('.stat-pair').forEach(setup);

    var OV = ['#2f6fd6', '#0e9384'];
    // Biểu đồ xu hướng của Báo cáo tổng hợp (giống mẫu): doanh thu là cột (mode "bar") hoặc đường tô nhạt (mode "line"), lợi nhuận gộp luôn là đường có chấm; rê chuột hiện số hóa đơn, doanh thu, lợi nhuận.
    function drawTrend(box, pts, mode) {
        box.textContent = '';
        var W = Math.max(box.clientWidth, 260), H = Math.max(box.clientHeight, 220), L = 58, R = 14, T = 14, B = 34, n = pts.length;
        if (!n) { box.appendChild(el('p', 'empty', 'Không có dữ liệu trong khoảng thời gian này.')); return; }
        var rev = pts.map(function (p) { return +p[1]; }), pro = pts.map(function (p) { return +p[2]; });
        var ys = ticks(Math.min.apply(null, pro.concat([0])), Math.max.apply(null, rev.concat(pro)) || 1e6), y0 = ys[0], y1 = ys[ys.length - 1];
        var slot = (W - L - R) / n, bw = Math.min(slot * .56, 46);
        function X(i) { return L + i * slot + slot / 2; }
        function Y(v) { return T + (y1 - v) * (H - T - B) / (y1 - y0 || 1); }
        var root = svg('svg', { 'class': 'sc-svg', width: W, height: H, viewBox: '0 0 ' + W + ' ' + H, tabindex: 0, role: 'img', 'aria-label': 'Doanh thu và lợi nhuận gộp theo kỳ. Số liệu đầy đủ ở bảng bên dưới.' }, box);
        grid(root, ys, Y, L, W, R);
        var hover = svg('rect', { y: T - 6, height: H - T - B + 6, width: slot, rx: 6, 'class': 'sc-hover', visibility: 'hidden' }, root);
        // Đường nối các điểm của một chuỗi giá trị.
        function path(vs) { return vs.map(function (v, i) { return (i ? 'L' : 'M') + X(i) + ' ' + Y(v); }).join(''); }
        if (mode === 'line') {
            svg('path', { d: path(rev) + 'L' + X(n - 1) + ' ' + Y(0) + 'L' + X(0) + ' ' + Y(0) + 'Z', fill: OV[0], opacity: .12 }, root);
            svg('path', { d: path(rev), fill: 'none', stroke: OV[0], 'stroke-width': 2, 'stroke-linejoin': 'round' }, root);
        } else rev.forEach(function (v, i) { var d = barPath(X(i) - bw / 2, bw, Y(v), Y(0)); if (d) svg('path', { d: d, fill: OV[0], opacity: .88, 'class': 'sc-col' }, root); });
        svg('path', { d: path(pro), fill: 'none', stroke: OV[1], 'stroke-width': 2.5, 'stroke-linejoin': 'round' }, root);
        pro.forEach(function (v, i) { svg('circle', { cx: X(i), cy: Y(v), r: n <= 24 ? 4 : 3, fill: OV[1], stroke: '#fff', 'stroke-width': 1.5 }, root); });
        var every = Math.max(1, Math.ceil(n / Math.max(2, Math.floor((W - L - R) / 56))));
        pts.forEach(function (p, i) { if (i % every === 0) svg('text', { x: X(i), y: H - 10, 'text-anchor': 'middle', 'class': 'axis' }, root, String(p[0]).replace('Tháng ', 'T').replace('Quý ', 'Q')); });
        var tip = el('div', 'sc-tip');
        tip.hidden = true;
        box.appendChild(tip);
        interact(root, n, function (x) { return Math.floor((x - L) / slot); }, function (i) {
            hover.setAttribute('x', L + i * slot); hover.setAttribute('visibility', 'visible');
            fillTip(tip, pts[i][0] + ' · ' + (+pts[i][3]).toLocaleString('vi-VN') + ' hóa đơn', [
                { v: money(rev[i]), name: 'Doanh thu', color: OV[0], d: i ? delta(rev[i], rev[i - 1]) : null },
                { v: money(pro[i]), name: 'Lợi nhuận gộp', color: OV[1], d: i ? delta(pro[i], pro[i - 1]) : null }]);
            placeTip(tip, box, X(i), T + (H - T - B) / 2);
        }, function () { tip.hidden = true; hover.setAttribute('visibility', 'hidden'); });
    }
    // Biểu đồ tròn rỗng cơ cấu doanh thu theo loại sản phẩm: khoét 66%, viền trắng 2px giữa các phần, giữa ghi tổng; rê chuột hiện tên, tiền và tỷ trọng.
    function drawDonut(box, items, colors) {
        box.textContent = '';
        var total = sum(items.map(function (x) { return +x[1]; }));
        if (!total) return;
        var S = Math.min(box.clientWidth || 220, 220), c = S / 2, r = S / 2 - 4, r0 = r * .66, a = -Math.PI / 2;
        var root = svg('svg', { 'class': 'ov-donut-svg', width: S, height: S, viewBox: '0 0 ' + S + ' ' + S, role: 'img', 'aria-label': 'Tỷ trọng doanh thu theo loại sản phẩm. Số liệu ở danh sách bên dưới.' }, box);
        var tip = el('div', 'sc-tip');
        tip.hidden = true;
        box.appendChild(tip);
        // Tọa độ điểm trên vòng tròn bán kính rr ở góc t.
        function pt(rr, t) { return (c + rr * Math.cos(t)) + ' ' + (c + rr * Math.sin(t)); }
        items.forEach(function (x, i) {
            var v = +x[1], b = a + v / total * Math.PI * 2, big = b - a > Math.PI ? 1 : 0;
            var d = v / total > .9999 ? 'M' + pt(r, a) + 'A' + r + ' ' + r + ' 0 1 1 ' + pt(r, a + Math.PI * 1.9999) + 'L' + pt(r0, a + Math.PI * 1.9999) + 'A' + r0 + ' ' + r0 + ' 0 1 0 ' + pt(r0, a) + 'Z'
                : 'M' + pt(r, a) + 'A' + r + ' ' + r + ' 0 ' + big + ' 1 ' + pt(r, b) + 'L' + pt(r0, b) + 'A' + r0 + ' ' + r0 + ' 0 ' + big + ' 0 ' + pt(r0, a) + 'Z';
            var seg = svg('path', { d: d, fill: colors[i % colors.length], stroke: '#fff', 'stroke-width': 2, 'class': 'ov-seg' }, root), mid = (a + b) / 2;
            seg.addEventListener('pointerenter', function () {
                fillTip(tip, x[0], [{ v: money(v), name: (v / total * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 }) + '%', color: colors[i % colors.length] }]);
                placeTip(tip, box, c + r * .8 * Math.cos(mid) + (box.clientWidth - S) / 2, c + r * .8 * Math.sin(mid));
            });
            seg.addEventListener('pointerleave', function () { tip.hidden = true; });
            a = b;
        });
        svg('text', { x: c, y: c - 4, 'text-anchor': 'middle', 'class': 'ov-donut-sub' }, root, 'Tổng doanh thu');
        svg('text', { x: c, y: c + 18, 'text-anchor': 'middle', 'class': 'ov-donut-val' }, root, compact(total));
    }
    // Gắn biểu đồ các tab làm theo mẫu: xu hướng (nút Cột & Đường / Đường xu hướng), biểu đồ tròn, cột doanh thu nhân viên kỳ này - kỳ trước; vẽ lại khi đổi kích thước.
    (function () {
        var trend = document.querySelector('.ov-trend'), donut = document.querySelector('.ov-donut'), bars = document.querySelector('.em-bars');
        if (!trend && !donut && !bars) return;
        var pts = trend ? JSON.parse(trend.dataset.points || '[]') : [], mode = 'bar', items = donut ? JSON.parse(donut.dataset.items || '[]') : [], colors = donut ? donut.dataset.colors.split(',') : [];
        var emp = bars ? JSON.parse(bars.dataset.points || '[]') : [];
        // Tên ngắn dưới cột: 2 chữ cuối của họ tên, tên đầy đủ hiện trong hộp chú giải.
        function short(n) { var w = n.split(' '); return w.slice(-2).join(' '); }
        // Vẽ lại các biểu đồ có trên trang theo kích thước hiện tại.
        function draw() {
            if (trend) drawTrend(trend, pts, mode);
            if (donut) drawDonut(donut, items, colors);
            if (bars) {
                bars.textContent = '';
                if (!emp.length) { bars.appendChild(el('p', 'empty', 'Không có dữ liệu trong khoảng thời gian này.')); return; }
                drawColumns(bars, {
                    compare: true, wide: true, sub: 'Doanh thu kỳ này và kỳ trước của từng nhân viên',
                    points: emp.map(function (x) { return { label: short(x[0]), tip: x[0] }; }),
                    series: [{ name: 'Doanh thu kỳ này', color: OV[0], values: emp.map(function (x) { return +x[1]; }) }, { name: 'Kỳ trước', color: '#cbd5e1', values: emp.map(function (x) { return +x[2]; }) }]
                });
            }
        }
        document.querySelectorAll('.ov-toggle button').forEach(function (b) {
            b.addEventListener('click', function () {
                mode = b.dataset.mode;
                document.querySelectorAll('.ov-toggle button').forEach(function (x) { x.classList.toggle('on', x === b); x.setAttribute('aria-pressed', x === b ? 'true' : 'false'); });
                draw();
            });
        });
        draw();
        var watch = trend || bars || donut, w = watch.clientWidth;
        if (window.ResizeObserver) new ResizeObserver(function () { if (watch.clientWidth !== w) { w = watch.clientWidth; draw(); } }).observe(watch);
        window.addEventListener('beforeprint', draw);
        window.addEventListener('afterprint', draw);
    })();

    // Lọc và phân trang bảng của tab Theo nhân viên / Theo khách hàng: ô tìm (data-q), ô chọn lọc theo thuộc tính data-*, bảng có data-page thì hiện từng trang và nút Xem thêm.
    document.querySelectorAll('.ov-tbl[id]').forEach(function (table) {
        var id = table.id, rows = [].slice.call(table.tBodies[0].rows).filter(function (r) { return r.dataset.q != null || r.dataset.pos != null || r.dataset.tier != null; });
        var q = document.querySelector('.js-tf-q[data-target="' + id + '"]'), pick = document.querySelector('.js-tf-pick[data-target="' + id + '"]');
        var more = document.querySelector('.js-tf-more[data-target="' + id + '"]'), info = document.querySelector('.js-tf-info[data-target="' + id + '"]');
        var step = +table.dataset.page || 0, limit = step;
        // Ẩn hiện dòng theo ô tìm, ô lọc và số dòng đang cho xem.
        function apply() {
            var text = q ? q.value.trim().toLowerCase() : '', val = pick ? pick.value : '', attr = pick ? pick.dataset.attr : '', shown = 0, match = 0;
            rows.forEach(function (r) {
                var ok = (!text || (r.dataset.q || '').indexOf(text) >= 0) && (!val || r.dataset[attr] === val);
                if (ok) match++;
                var show = ok && (!step || match <= limit);
                r.hidden = !show;
                if (show) shown++;
            });
            if (more) more.hidden = !step || shown >= match;
            if (info) info.textContent = 'Đang hiện ' + shown + ' / ' + match + ' khách hàng';
        }
        if (q) q.addEventListener('input', function () { limit = step; apply(); });
        if (pick) pick.addEventListener('change', function () { limit = step; apply(); });
        if (more) more.addEventListener('click', function () { limit += step; apply(); });
        apply();
    });
    // Thu nhỏ một cặp bảng - biểu đồ qua --pz, bắt đầu từ tỉ lệ z0 (vẽ lại biểu đồ rộng 1000 / tỉ lệ) tới khi cao không quá p.lim (705px là một trang A4 ngang, cặp đầu trừ phần tiêu đề báo cáo); trả 0 khi phải nhỏ hơn 50%.
    function fitOne(p, z0) {
        var z = z0 || 1;
        p.style.setProperty('--pz', z.toFixed(3));
        if (p.printDraw) p.printDraw(true, Math.round(1000 / z));
        for (var k = 0; k < 4; k++) {
            var h = p.getBoundingClientRect().height;
            if (h <= p.lim) break;
            z = Math.max(.5, z * (p.lim - 15) / h);
            p.style.setProperty('--pz', z.toFixed(3));
            if (p.printDraw) p.printDraw(true, Math.round(1000 / z));
        }
        return p.getBoundingClientRect().height <= p.lim ? z : 0;
    }
    // Khi in: đo mỗi cặp bảng - biểu đồ theo CSS @media print rộng 1047px để cả hai cùng một trang; bảng nhiều cột thử chia 9, 14, 19 cột mỗi phần hoặc in nguyên bảng, chọn cách chữ to nhất; không vừa thì in biểu đồ trước bảng.
    function fitPages(on) {
        var pairs = [].slice.call(document.querySelectorAll('.stat-pair'));
        pairs.forEach(function (p) {
            p.style.removeProperty('--pz');
            p.classList.remove('print-long');
            var t = p.querySelector('table[data-chart]');
            if (!on && t && t.tHead.rows[0].cells.length > 11) splitForPrint(t);
        });
        if (!on) return;
        var css = '';
        [].forEach.call(document.styleSheets, function (sh) {
            try { [].forEach.call(sh.cssRules, function (r) { if (r.media && r.media.mediaText === 'print') [].forEach.call(r.cssRules, function (x) { css += x.cssText + '\n'; }); }); } catch (e) { }
        });
        var probe = el('style');
        probe.textContent = css + 'body{width:1047px!important}';
        document.head.appendChild(probe);
        pairs.forEach(function (p, i) {
            p.lim = 705 - (i ? 0 : p.getBoundingClientRect().top - document.body.getBoundingClientRect().top);
            var t = p.querySelector('table[data-chart]'), best = { z: fitOne(p), max: 9 };
            if (t && t.tHead.rows[0].cells.length > 11) {
                [14, 19, 99].forEach(function (max) {
                    splitForPrint(t, max);
                    p.style.removeProperty('--pz');
                    var n = t.tHead.rows[0].cells.length - 1, cols = n <= max + 1 ? n : Math.ceil(n / Math.ceil(n / max));
                    var zw = Math.min(1, p.querySelector('.sc-head').getBoundingClientRect().width / (230 + cols * 88)), z = zw >= .5 ? fitOne(p, zw) : 0;
                    if (z > best.z) best = { z: z, max: max };
                });
                splitForPrint(t, best.max);
                if (best.z) fitOne(p, best.z);
            }
            if (!best.z) {
                p.style.removeProperty('--pz');
                p.classList.add('print-long');
                if (p.printDraw) p.printDraw(true);
            }
        });
        probe.remove();
    }
    window.addEventListener('beforeprint', function () { printHooks.forEach(function (f) { f(true); }); fitPages(true); });
    window.addEventListener('afterprint', function () { printHooks.forEach(function (f) { f(false); }); fitPages(false); });
})();

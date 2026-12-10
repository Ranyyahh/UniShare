(function () {
    'use strict';
    var root = document.getElementById('adminReports');
    if (!root) return;

    // Semantic UniShare dark-mode chart palette: Brand Blue, Cyan, Emerald, Amber, Rose
    var colors = ['#3B82F6', '#06B6D4', '#10B981', '#F59E0B', '#F43F5E'];
    var ns = 'http://www.w3.org/2000/svg';
    var requestNumber = 0;
    var pageSize = 8;
    var tablePages = {};
    var cardReports = {
        totalRentals: 'rentals', totalBookings: 'bookings', totalPayments: 'payments',
        totalLateReturns: 'late-returns', totalDisputes: 'disputes', totalItems: 'item-performance'
    };
    var chartIds = ['rentalChart', 'bookingStatusChart', 'paymentStatusChart', 'lateStatusChart', 'disputeStatusChart', 'statusChart', 'itemsChart', 'activityChart'];
    var statusReportDomains = {
        PENDING: ['rentals', 'bookings', 'payments', 'listings', 'item-performance'],
        REQUESTED: ['rentals', 'bookings', 'item-performance'],
        ACCEPTED: ['rentals', 'bookings', 'item-performance'],
        APPROVED: ['rentals', 'bookings', 'listings', 'item-performance'],
        ONGOING: ['rentals', 'bookings', 'item-performance'],
        ACTIVE: ['rentals', 'bookings', 'item-performance'],
        COMPLETED: ['rentals', 'bookings', 'item-performance'],
        COMPLETE: ['rentals', 'bookings', 'item-performance'],
        RETURNED: ['rentals', 'bookings', 'item-performance'],
        CANCELLED: ['rentals', 'bookings'],
        CANCELED: ['rentals', 'bookings'],
        DECLINED: ['rentals', 'bookings'],
        REJECTED: ['rentals', 'bookings', 'listings'],
        EXPIRED: ['rentals', 'bookings'],
        FAILED: ['rentals', 'bookings'],
        OVERDUE: ['rentals', 'bookings', 'late-returns', 'item-performance'],
        RETURN_REQUESTED: ['rentals', 'bookings', 'item-performance'],
        'RETURN PENDING': ['rentals', 'bookings', 'item-performance'],
        DISPUTED: ['rentals', 'bookings', 'payments', 'disputes', 'item-performance'],
        PAID: ['payments'],
        UNPAID: ['payments'],
        REFUNDED: ['payments'],
        LATE: ['late-returns'],
        OPEN: ['disputes'],
        UNDER_REVIEW: ['disputes'],
        INFO_REQUESTED: ['disputes'],
        RESOLVED: ['disputes'],
        CLOSED: ['disputes'],
        UNKNOWN: ['rentals', 'bookings', 'payments', 'disputes', 'listings', 'item-performance']
    };
    var input = {
        from: document.getElementById('reportFrom'), to: document.getElementById('reportTo'),
        status: document.getElementById('reportStatus'), type: document.getElementById('reportType'),
        period: document.getElementById('reportPeriod')
    };

    function statusColor(statusText, fallbackIndex) {
        var s = String(statusText || '').toUpperCase();
        if (s.indexOf('COMPLET') >= 0 || s.indexOf('APPROV') >= 0 || s.indexOf('PAID') >= 0 || s.indexOf('RESOLV') >= 0 || s.indexOf('RETURNED') >= 0) return '#10B981';
        if (s.indexOf('ONGOING') >= 0 || s.indexOf('ACTIVE') >= 0 || s.indexOf('ACCEPT') >= 0 || s.indexOf('REVIEW') >= 0) return '#06B6D4';
        if (s.indexOf('PEND') >= 0 || s.indexOf('REQUEST') >= 0 || s.indexOf('OPEN') >= 0 || s.indexOf('INFO') >= 0) return '#F59E0B';
        if (s.indexOf('REJECT') >= 0 || s.indexOf('DISPUT') >= 0 || s.indexOf('OVERDUE') >= 0 || s.indexOf('LATE') >= 0 || s.indexOf('CANCEL') >= 0 || s.indexOf('DECLIN') >= 0 || s.indexOf('FAIL') >= 0 || s.indexOf('UNPAID') >= 0) return '#F43F5E';
        return colors[fallbackIndex % colors.length];
    }

    function statusPillClass(statusText) {
        var s = String(statusText || '').toUpperCase();
        if (s.indexOf('COMPLET') >= 0 || s.indexOf('APPROV') >= 0 || s.indexOf('PAID') >= 0 || s.indexOf('RESOLV') >= 0 || s.indexOf('RETURNED') >= 0) return 'ara-pill ara-pill--success';
        if (s.indexOf('ONGOING') >= 0 || s.indexOf('ACTIVE') >= 0 || s.indexOf('ACCEPT') >= 0) return 'ara-pill ara-pill--cyan';
        if (s.indexOf('PEND') >= 0 || s.indexOf('REQUEST') >= 0 || s.indexOf('OPEN') >= 0) return 'ara-pill ara-pill--warn';
        if (s.indexOf('REJECT') >= 0 || s.indexOf('DISPUT') >= 0 || s.indexOf('OVERDUE') >= 0 || s.indexOf('LATE') >= 0 || s.indexOf('CANCEL') >= 0 || s.indexOf('DECLIN') >= 0) return 'ara-pill ara-pill--danger';
        return 'ara-pill';
    }

    function el(name, attrs, parent, value) {
        var n = document.createElementNS(ns, name);
        Object.keys(attrs || {}).forEach(function (k) { n.setAttribute(k, attrs[k]); });
        if (value != null) n.textContent = value;
        if (parent) parent.appendChild(n);
        return n;
    }

    function empty(id, text) {
        var box = document.getElementById(id);
        box.innerHTML = '';
        var n = document.createElement('div');
        n.className = 'admin-chart__empty';
        n.textContent = text;
        box.appendChild(n);
    }

    function setup(id, view) {
        var box = document.getElementById(id);
        box.innerHTML = '';
        var s = document.createElementNS(ns, 'svg');
        s.setAttribute('viewBox', view);
        s.setAttribute('role', 'img');
        box.appendChild(s);
        return s;
    }

    function legend(box, labels, fills) {
        var wrap = document.createElement('div');
        wrap.className = 'admin-chart__legend';
        labels.forEach(function (x, i) {
            var item = document.createElement('span'), dot = document.createElement('i');
            dot.style.background = fills[i];
            item.appendChild(dot);
            item.appendChild(document.createTextNode(x));
            wrap.appendChild(item);
        });
        box.appendChild(wrap);
    }

    function tooltip(box, node, content) {
        node.addEventListener('mousemove', function (e) {
            var t = box.querySelector('.tip');
            if (!t) {
                t = document.createElement('div');
                t.className = 'tip';
                box.appendChild(t);
            }
            t.textContent = content;
            var r = box.getBoundingClientRect();
            t.style.left = Math.min(Math.max(8, e.clientX - r.left + 12), Math.max(8, r.width - 180)) + 'px';
            t.style.top = Math.max(6, e.clientY - r.top - 28) + 'px';
        });
        node.addEventListener('mouseleave', function () {
            var t = box.querySelector('.tip');
            if (t) t.remove();
        });
    }

    function lineChart(id, rows) {
        if (!rows.length) return empty(id, 'No rental records with a date match these filters.');
        var box = document.getElementById(id), s = setup(id, '0 0 640 250');
        var rawMax = Math.max.apply(null, rows.map(function (x) { return Number(x.count || 0); })) || 1;
        var step = Math.max(1, Math.ceil(rawMax / 4));
        var niceMax = step * 4;
        var pad = { l: 44, r: 18, t: 18, b: 38 }, w = 640 - pad.l - pad.r, h = 250 - pad.t - pad.b;

        var defs = el('defs', {}, s);
        var grad = el('linearGradient', { id: id + '_grad', x1: '0', y1: '0', x2: '0', y2: '1' }, defs);
        el('stop', { offset: '0%', 'stop-color': '#3B82F6', 'stop-opacity': '0.28' }, grad);
        el('stop', { offset: '100%', 'stop-color': '#3B82F6', 'stop-opacity': '0.0' }, grad);

        for (var g = 0; g <= 4; g++) {
            var val = step * (4 - g);
            var y = pad.t + h * g / 4;
            el('line', { x1: pad.l, y1: y, x2: 640 - pad.r, y2: y, 'class': 'grid' }, s);
            el('text', { x: pad.l - 10, y: y + 4, 'text-anchor': 'end' }, s, val);
        }

        var pts = rows.map(function (r, i) {
            return [pad.l + (rows.length === 1 ? w / 2 : i * w / (rows.length - 1)), pad.t + h - (Number(r.count || 0) / niceMax) * h];
        });

        var pathD = 'M ' + pts[0][0] + ' ' + pts[0][1];
        for (var i = 1; i < pts.length; i++) {
            var cx = (pts[i - 1][0] + pts[i][0]) / 2;
            pathD += ' C ' + cx + ' ' + pts[i - 1][1] + ', ' + cx + ' ' + pts[i][1] + ', ' + pts[i][0] + ' ' + pts[i][1];
        }

        if (pts.length > 1) {
            var areaD = pathD + ' L ' + pts[pts.length - 1][0] + ' ' + (pad.t + h) + ' L ' + pts[0][0] + ' ' + (pad.t + h) + ' Z';
            el('path', { d: areaD, fill: 'url(#' + id + '_grad)' }, s);
        }
        el('path', { d: pathD, fill: 'none', stroke: '#3B82F6', 'stroke-width': 3, 'stroke-linecap': 'round' }, s);
        pts.forEach(function (p, idx) {
            var c = el('circle', { cx: p[0], cy: p[1], r: 5.5, fill: '#3B82F6', stroke: '#0B1120', 'stroke-width': 2.5, tabindex: 0 }, s);
            tooltip(box, c, rows[idx].label + ': ' + rows[idx].count + (rows[idx].count === 1 ? ' rental' : ' rentals'));
        });
        [0, Math.floor((rows.length - 1) / 2), rows.length - 1].filter(function (v, idx, a) { return a.indexOf(v) === idx; }).forEach(function (idx) {
            el('text', { x: pts[idx][0], y: 240, 'text-anchor': 'middle' }, s, rows[idx].label);
        });
    }

    function donutChart(id, data) {
        var rows = [
            { label: 'Approved', value: data.approved || 0, color: '#10B981' },
            { label: 'Pending', value: data.pending || 0, color: '#F59E0B' },
            { label: 'Rejected', value: data.rejected || 0, color: '#F43F5E' },
            { label: 'Unknown', value: data.unknown || 0, color: '#64748B' }
        ].filter(function (r) { return r.value > 0 || r.label !== 'Unknown'; });
        var total = rows.reduce(function (a, x) { return a + x.value; }, 0), box = document.getElementById(id);
        if (!total) return empty(id, 'No listing records match these filters.');
        var s = setup(id, '0 0 420 245'), cx = 210, cy = 120, r = 82, circ = 2 * Math.PI * r, offset = 0;
        rows.forEach(function (row) {
            if (!row.value) return;
            var len = circ * row.value / total;
            var c = el('circle', {
                cx: cx, cy: cy, r: r, fill: 'none', stroke: row.color, 'stroke-width': 26,
                'stroke-dasharray': Math.max(0, len - 2) + ' ' + (circ - Math.max(0, len - 2)),
                'stroke-dashoffset': -offset,
                transform: 'rotate(-90 ' + cx + ' ' + cy + ')', tabindex: 0
            }, s);
            tooltip(box, c, row.label + ': ' + row.value + ' (' + Math.round(100 * row.value / total) + '%)');
            offset += len;
        });
        el('text', { x: cx, y: cy - 2, 'text-anchor': 'middle', style: 'font-size:26px;font-weight:800;fill:#FFFFFF' }, s, total);
        el('text', { x: cx, y: cy + 18, 'text-anchor': 'middle', style: 'font-size:11px;fill:#94A3B8;text-transform:uppercase;letter-spacing:0.08em' }, s, 'listings');
        legend(box, rows.map(function (x) { return x.label + ' ' + x.value + ' (' + Math.round(x.value * 100 / total) + '%)'; }), rows.map(function (x) { return x.color; }));
    }

    function horizontal(id, rows) {
        if (!rows.length) return empty(id, 'No item activity matches these filters.');
        var box = document.getElementById(id), height = Math.max(240, rows.length * 32 + 20), s = setup(id, '0 0 640 ' + height), max = rows[0].count || 1;
        s.setAttribute('viewBox', '0 0 640 ' + height);
        s.style.height = height + 'px';
        rows.forEach(function (r, i) {
            var y = 10 + i * 32;
            el('text', { x: 0, y: y + 16 }, s, r.name.length > 26 ? r.name.substring(0, 24) + '…' : r.name);
            el('rect', { x: 225, y: y + 3, width: 350, height: 18, rx: 6, fill: '#1E293B' }, s);
            var bar = el('rect', { x: 225, y: y + 3, width: Math.max(6, 350 * r.count / max), height: 18, rx: 6, fill: '#3B82F6', tabindex: 0 }, s);
            tooltip(box, bar, r.name + ': ' + r.count + ' rentals');
            el('text', { x: 615, y: y + 16, 'text-anchor': 'end', style: 'fill:#F8FAFC;font-weight:700' }, s, r.count);
        });
    }

    function statusBars(id, rows) {
        if (!rows.length) return empty(id, 'No records match these filters.');
        var box = document.getElementById(id), height = Math.max(220, rows.length * 36 + 22), s = setup(id, '0 0 640 ' + height);
        var max = Math.max.apply(null, rows.map(function (x) { return x.count; })) || 1;
        var sum = rows.reduce(function (a, b) { return a + Number(b.count || 0); }, 0) || 1;
        s.style.height = height + 'px';
        rows.forEach(function (row, i) {
            var y = 12 + i * 36, label = row.status.replace(/_/g, ' '), fill = statusColor(row.status, i);
            var pct = ((Number(row.count || 0) / sum) * 100).toFixed(1);
            el('rect', { x: 165, y: y + 2, width: 350, height: 20, rx: 6, fill: '#1E293B' }, s);
            var bar = el('rect', { x: 165, y: y + 2, width: Math.max(6, 350 * row.count / max), height: 20, rx: 6, fill: fill, tabindex: 0 }, s);
            el('text', { x: 154, y: y + 16, 'text-anchor': 'end' }, s, label.length > 20 ? label.substring(0, 19) + '…' : label);
            el('text', { x: 630, y: y + 16, 'text-anchor': 'end', style: 'fill:#F8FAFC;font-weight:700' }, s, row.count + ' (' + pct + '%)');
            tooltip(box, bar, label + ': ' + row.count + ' (' + pct + '%)');
        });
    }

    function grouped(id, rows) {
        if (!rows.length) return empty(id, 'No rental activity matches these filters.');
        var box = document.getElementById(id), shown = rows.slice(0, 8), s = setup(id, '0 0 640 250'), max = Math.max.apply(null, shown.map(function (x) { return Math.max(x.renting, x.borrowing); })) || 1, base = 212;
        for (var g = 0; g <= 4; g++) {
            var y = 18 + (base - 18) * g / 4;
            el('line', { x1: 36, y1: y, x2: 632, y2: y, 'class': 'grid' }, s);
        }
        shown.forEach(function (r, i) {
            var x = 48 + i * 72, h1 = Math.max(r.renting ? 4 : 0, 165 * r.renting / max), h2 = Math.max(r.borrowing ? 4 : 0, 165 * r.borrowing / max);
            var a = el('rect', { x: x, y: base - h1, width: 22, height: h1, rx: 6, fill: '#3B82F6', tabindex: 0 }, s);
            var b = el('rect', { x: x + 26, y: base - h2, width: 22, height: h2, rx: 6, fill: '#06B6D4', tabindex: 0 }, s);
            tooltip(box, a, r.user + ' · Renting: ' + r.renting);
            tooltip(box, b, r.user + ' · Owner: ' + r.borrowing);
            el('text', { x: x + 24, y: 235, 'text-anchor': 'middle' }, s, r.user.length > 9 ? r.user.substring(0, 8) + '…' : r.user);
        });
        legend(box, ['Renting transactions', 'Item owner transactions'], ['#3B82F6', '#06B6D4']);
    }

    function money(value) { return new Intl.NumberFormat('en-PH', { style: 'currency', currency: 'PHP' }).format(Number(value || 0)); }
    function put(id, value) { document.getElementById(id).textContent = Number(value || 0).toLocaleString(); }

    function appendCell(row, column, value) {
        var td = document.createElement('td');
        if (column === 'status' && value) {
            var pill = document.createElement('span');
            pill.className = statusPillClass(value);
            pill.textContent = String(value).replace(/_/g, ' ');
            td.appendChild(pill);
        } else {
            td.textContent = value == null || value === '' ? '—' : String(value);
        }
        row.appendChild(td);
    }

    function renderTable(id, rows, columns, emptyText) {
        var body = document.getElementById(id), scroll = body.closest('.admin-report-table__scroll'), pagination = scroll.nextElementSibling;
        body.innerHTML = '';
        if (!pagination || !pagination.classList.contains('admin-report-table__pagination')) {
            pagination = document.createElement('nav');
            pagination.className = 'admin-report-table__pagination';
            pagination.setAttribute('aria-label', 'Table pagination');
            scroll.parentNode.insertBefore(pagination, scroll.nextSibling);
        }
        var count = rows ? rows.length : 0, pages = Math.ceil(count / pageSize);
        if (!count) {
            var tr = document.createElement('tr'), td = document.createElement('td');
            td.className = 'admin-report-table__empty';
            td.colSpan = columns.length;
            td.textContent = emptyText || 'No records match these filters.';
            tr.appendChild(td);
            body.appendChild(tr);
            pagination.hidden = true;
            tablePages[id] = 1;
            return;
        }
        var page = Math.min(Math.max(tablePages[id] || 1, 1), pages);
        tablePages[id] = page;
        rows.slice((page - 1) * pageSize, page * pageSize).forEach(function (entry) {
            var tr = document.createElement('tr');
            columns.forEach(function (column) {
                var value = entry[column];
                appendCell(tr, column, (column === 'amount' || column === 'revenue') ? money(value) : value);
            });
            body.appendChild(tr);
        });
        pagination.innerHTML = '';
        pagination.hidden = pages <= 1;
        if (pages > 1) {
            var previous = document.createElement('button'), label = document.createElement('span'), next = document.createElement('button');
            previous.type = next.type = 'button';
            previous.textContent = 'Previous';
            next.textContent = 'Next';
            previous.disabled = page === 1;
            next.disabled = page === pages;
            label.textContent = 'Page ' + page + ' of ' + pages;
            previous.addEventListener('click', function () { tablePages[id] = page - 1; renderTable(id, rows, columns, emptyText); });
            next.addEventListener('click', function () { tablePages[id] = page + 1; renderTable(id, rows, columns, emptyText); });
            pagination.appendChild(previous);
            pagination.appendChild(label);
            pagination.appendChild(next);
        }
    }

    function renderRows(rows) {
        renderTable('rentalsRows', rows.rentals, ['date', 'id', 'item', 'status', 'amount', 'source']);
        renderTable('bookingsRows', rows.bookings, ['date', 'id', 'item', 'status', 'amount']);
        renderTable('paymentsRows', rows.payments, ['date', 'id', 'item', 'status', 'amount', 'paymentId']);
        renderTable('itemPerformanceRows', rows.itemPerformance, ['item', 'bookings', 'completed', 'revenue']);
        renderTable('lateReturnsRows', rows.lateReturns, ['dueDate', 'returnedDate', 'id', 'item', 'status', 'amount']);
        renderTable('disputesRows', rows.disputes, ['date', 'id', 'item', 'status', 'category', 'details']);
    }

    function updateStatusOptions(options) {
        var current = input.status.value, select = input.status;
        select.innerHTML = '';
        var all = document.createElement('option');
        all.value = '';
        all.textContent = 'All statuses';
        select.appendChild(all);
        options.forEach(function (value) {
            var option = document.createElement('option');
            option.value = value;
            option.textContent = value.replace(/_/g, ' ');
            select.appendChild(option);
        });
        select.value = options.indexOf(current) >= 0 ? current : '';
    }

    function showRelevantCharts() {
        var selected = (input.status.value || '').trim().toUpperCase();
        var relevant = statusReportDomains[selected] || [];
        document.querySelectorAll('.admin-chart-card[data-status-domains]').forEach(function (card) {
            var domains = card.getAttribute('data-status-domains').split(/\s+/);
            card.hidden = selected !== '' && !domains.some(function (domain) { return relevant.indexOf(domain) >= 0; });
        });
    }

    function showSelectedReport() {
        var chosen = input.type.value;
        document.querySelectorAll('[data-report-section]').forEach(function (section) {
            section.hidden = chosen !== 'all' && section.getAttribute('data-report-section') !== chosen;
        });
        Object.keys(cardReports).forEach(function (id) {
            document.getElementById(id).closest('.admin-report-card').hidden = chosen !== 'all' && cardReports[id] !== chosen;
        });
    }

        var cachedListings = [];
        var lastData = null;

        function renderCategoryChart(data) {
            var box = document.getElementById('categoryChart');
            if (!box) return;
            var rentals = (data && data.rows && data.rows.rentals) || [];
            var catByName = {};
            cachedListings.forEach(function (l) {
                if (l && l.name) catByName[String(l.name).toLowerCase()] = l.category || 'Others';
            });
            var grouped = {};
            rentals.forEach(function (r) {
                var cat = r.category || catByName[String(r.item || '').toLowerCase()] || 'Others';
                if (!grouped[cat]) grouped[cat] = { name: cat, count: 0, revenue: 0 };
                grouped[cat].count += 1;
                grouped[cat].revenue += Number(r.amount || 0);
            });
            var list = Object.keys(grouped).map(function (k) { return grouped[k]; }).sort(function (a, b) { return b.count - a.count; }).slice(0, 6);
            if (!list.length) return empty('categoryChart', 'No category rental activity matches these filters.');

            var s = setup('categoryChart', '0 0 640 250');
            var rawMax = Math.max.apply(null, list.map(function (x) { return x.count; })) || 1;
            var step = Math.max(1, Math.ceil(rawMax / 4)), niceMax = step * 4, base = 206;
            for (var g = 0; g <= 4; g++) {
                var y = 18 + (base - 18) * g / 4;
                el('line', { x1: 38, y1: y, x2: 626, y2: y, 'class': 'grid' }, s);
                el('text', { x: 30, y: y + 4, 'text-anchor': 'end' }, s, step * (4 - g));
            }
            var slot = (620 - 48) / list.length;
            list.forEach(function (c, idx) {
                var barW = Math.min(44, slot * 0.56);
                var x = 48 + idx * slot + (slot - barW) / 2;
                var h = Math.max(6, (base - 18) * c.count / niceMax);
                var bar = el('rect', { x: x, y: base - h, width: barW, height: h, rx: 6, fill: '#3B82F6', tabindex: 0 }, s);
                tooltip(box, bar, c.name + ': ' + c.count + ' rentals · ' + money(c.revenue));
                el('text', { x: x + barW / 2, y: 228, 'text-anchor': 'middle' }, s, c.name.length > 13 ? c.name.substring(0, 12) + '…' : c.name);
            });
        }

        function renderTopItemsLeaderboard(data) {
            var wrap = document.getElementById('topItemsLeaderboard');
            if (!wrap) return;
            var perf = (data && data.rows && data.rows.itemPerformance) || [];
            if (!perf.length) {
                wrap.innerHTML = '<div class="admin-chart__empty">No top item records match these filters.</div>';
                return;
            }
            var infoByName = {};
            cachedListings.forEach(function (l) {
                if (l && l.name) infoByName[String(l.name).toLowerCase()] = l;
            });
            var top = perf.slice().sort(function (a, b) {
                return (Number(b.bookings || 0) - Number(a.bookings || 0)) || (Number(b.revenue || 0) - Number(a.revenue || 0));
            }).slice(0, 6);

            var html = '<table class="ara-lb-table"><thead><tr><th>#</th><th>Item</th><th>Category</th><th>Bookings</th><th>Revenue</th></tr></thead><tbody>';
            top.forEach(function (it, idx) {
                var listing = infoByName[String(it.item || '').toLowerCase()] || {};
                var cat = listing.category || 'Campus Gear';
                var campus = listing.location ? ' · ' + listing.location : '';
                html += '<tr>' +
                    '<td><span class="ara-lb-rank">#' + (idx + 1) + '</span></td>' +
                    '<td><strong style="color:#F8FAFC;">' + (it.item || 'Item') + '</strong>' + (campus ? '<div style="font-size:11px;color:#94A3B8;">' + campus + '</div>' : '') + '</td>' +
                    '<td><span class="ara-pill">' + cat + '</span></td>' +
                    '<td>' + Number(it.bookings || 0).toLocaleString() + '</td>' +
                    '<td style="color:#34D399;font-weight:700;">' + money(it.revenue || 0) + '</td>' +
                    '</tr>';
            });
            html += '</tbody></table>';
            wrap.innerHTML = html;
        }

        function exportReportCsv() {
            if (!lastData || !lastData.rows) return;
            var lines = ['Section,Date,Reference,Item,Status,Amount'];
            (lastData.rows.rentals || []).forEach(function (r) {
                lines.push(['Rentals', r.date || '', r.id || '', r.item || '', r.status || '', r.amount || 0].map(function (v) {
                    return '"' + String(v).replace(/"/g, '""') + '"';
                }).join(','));
            });
            var blob = new Blob([lines.join('\r\n')], { type: 'text/csv;charset=utf-8;' });
            var url = URL.createObjectURL(blob);
            var a = document.createElement('a');
            a.href = url;
            a.download = 'unishare-analytics-' + new Date().toISOString().slice(0, 10) + '.csv';
            document.body.appendChild(a);
            a.click();
            document.body.removeChild(a);
            URL.revokeObjectURL(url);
        }

        var listingsUrl = root.getAttribute('data-listings-url');
        if (listingsUrl) {
            fetch(listingsUrl, { credentials: 'same-origin', headers: { Accept: 'application/json' } })
                .then(function (r) { return r.ok ? r.json() : null; })
                .then(function (res) {
                    cachedListings = (res && res.data) || [];
                    if (lastData) {
                        renderCategoryChart(lastData);
                        renderTopItemsLeaderboard(lastData);
                    }
                }).catch(function () { });
        }

        function load() {
        var error = document.getElementById('reportError');
        error.hidden = true;
        if (input.from.value && input.to.value && input.from.value > input.to.value) {
            error.textContent = 'The start date must be on or before the end date.';
            error.hidden = false;
            return;
        }
        var query = new URLSearchParams({ from: input.from.value, to: input.to.value, status: input.status.value, reportType: input.type.value, period: input.period.value });
        var currentRequest = ++requestNumber;
        Object.keys(tablePages).forEach(function (id) { tablePages[id] = 1; });
        chartIds.forEach(function (id) { document.getElementById(id).textContent = 'Loading…'; });
        fetch(root.getAttribute('data-url') + '?' + query.toString(), { credentials: 'same-origin', headers: { Accept: 'application/json' } }).then(function (r) {
            if (!r.ok) throw new Error('Analytics could not be loaded. Check the database connection and retry.');
            return r.json();
        }).then(function (data) {
            if (currentRequest !== requestNumber) return;
            lastData = data;
            updateStatusOptions(data.statusOptions || []);
            showRelevantCharts();
            put('totalRentals', data.cards.rentals);
            put('totalBookings', data.cards.bookings);
            put('totalPayments', data.cards.payments);
            put('totalLateReturns', data.cards.lateReturns);
            put('totalDisputes', data.cards.disputes);
            put('totalItems', data.cards.itemPerformance);
            renderRows(data.rows || {});
            lineChart('rentalChart', data.rentalsByDate || []);
            statusBars('bookingStatusChart', data.bookingStatuses || []);
            statusBars('paymentStatusChart', data.paymentStatuses || []);
            statusBars('lateStatusChart', data.lateReturnStatuses || []);
            statusBars('disputeStatusChart', data.disputeStatuses || []);
            donutChart('statusChart', data.listingStatuses || { pending: 0, approved: 0, rejected: 0 });
            horizontal('itemsChart', data.topItems || []);
            grouped('activityChart', data.activity || []);
            renderCategoryChart(data);
            renderTopItemsLeaderboard(data);
        }).catch(function (e) {
            if (currentRequest !== requestNumber) return;
            error.textContent = e.message;
            error.hidden = false;
            chartIds.forEach(function (id) { empty(id, 'Analytics are unavailable.'); });
            renderRows({ rentals: [], bookings: [], payments: [], itemPerformance: [], lateReturns: [], disputes: [] });
        });
    }

    document.querySelectorAll('[data-ara-preset]').forEach(function (btn) {
        btn.addEventListener('click', function () {
            document.querySelectorAll('[data-ara-preset]').forEach(function (b) { b.classList.remove('is-active'); });
            btn.classList.add('is-active');
            var key = btn.getAttribute('data-ara-preset');
            var now = new Date();
            if (key === 'all') {
                input.from.value = '';
                input.to.value = '';
            } else {
                var days = key === '7d' ? 6 : (key === '90d' ? 89 : (key === '1y' ? 364 : 29));
                var start = new Date(now.getFullYear(), now.getMonth(), now.getDate() - days);
                input.from.value = localDateIso(start);
                input.to.value = localDateIso(now);
            }
            load();
        });
    });

    function localDateIso(date) {
        var year = date.getFullYear();
        var month = date.getMonth() + 1;
        var day = date.getDate();
        if (month < 10) month = '0' + month;
        if (day < 10) day = '0' + day;
        return year + '-' + month + '-' + day;
    }

    var exportBtn = document.getElementById('araExportCsvBtn');
    if (exportBtn) exportBtn.addEventListener('click', exportReportCsv);
    var printBtn = document.getElementById('araPrintBtn');
    if (printBtn) printBtn.addEventListener('click', function () { window.print(); });

    if (!input.from.value) input.from.value = root.getAttribute('data-default-from') || '';
    if (!input.to.value) input.to.value = root.getAttribute('data-default-to') || '';
    [input.from, input.to, input.period].forEach(function (control) { control.addEventListener('change', load); });
    input.status.addEventListener('change', function () { showRelevantCharts(); load(); });
    input.type.addEventListener('change', showSelectedReport);
    showSelectedReport();
    showRelevantCharts();
    load();
}());

(function () {
    'use strict';
    var root = document.getElementById('adminReports');
    if (!root) return;

    // Semantic UniShare dark-mode chart palette: Brand Blue, Cyan, Emerald, Amber, Rose
    var colors = ['#3B82F6', '#06B6D4', '#10B981', '#F59E0B', '#F43F5E'];
    var ns = 'http://www.w3.org/2000/svg';
    var requestNumber = 0;
    var pageSize = 5;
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
        var box = document.getElementById(id), s = setup(id, '0 0 640 250'), max = Math.max.apply(null, rows.map(function (x) { return x.count; })) || 1, pad = { l: 42, r: 16, t: 18, b: 36 }, w = 640 - pad.l - pad.r, h = 250 - pad.t - pad.b;
        for (var g = 0; g <= 4; g++) {
            var y = pad.t + h * g / 4;
            el('line', { x1: pad.l, y1: y, x2: 640 - pad.r, y2: y, 'class': 'grid' }, s);
            el('text', { x: pad.l - 10, y: y + 4, 'text-anchor': 'end' }, s, Math.round(max * (4 - g) / 4));
        }
        var pts = rows.map(function (r, i) { return [pad.l + (rows.length === 1 ? w / 2 : i * w / (rows.length - 1)), pad.t + h - r.count / max * h]; });
        if (pts.length > 1) {
            var area = 'M ' + pts[0][0] + ' ' + (pad.t + h) + ' ' + pts.map(function (p) { return 'L ' + p[0] + ' ' + p[1]; }).join(' ') + ' L ' + pts[pts.length - 1][0] + ' ' + (pad.t + h) + ' Z';
            el('path', { d: area, fill: 'rgba(59, 130, 246, 0.14)' }, s);
        }
        el('polyline', { points: pts.map(function (p) { return p.join(','); }).join(' '), fill: 'none', stroke: '#3B82F6', 'stroke-width': 3, 'stroke-linecap': 'round', 'stroke-linejoin': 'round' }, s);
        pts.forEach(function (p, i) {
            var c = el('circle', { cx: p[0], cy: p[1], r: 5, fill: '#3B82F6', stroke: '#151E32', 'stroke-width': 2, tabindex: 0 }, s);
            tooltip(box, c, rows[i].label + ': ' + rows[i].count + ' rentals');
        });
        [0, Math.floor((rows.length - 1) / 2), rows.length - 1].filter(function (v, i, a) { return a.indexOf(v) === i; }).forEach(function (i) {
            el('text', { x: pts[i][0], y: 242, 'text-anchor': 'middle' }, s, rows[i].label);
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
        var box = document.getElementById(id), height = Math.max(220, rows.length * 36 + 22), s = setup(id, '0 0 640 ' + height), max = Math.max.apply(null, rows.map(function (x) { return x.count; })) || 1;
        s.style.height = height + 'px';
        rows.forEach(function (row, i) {
            var y = 12 + i * 36, label = row.status.replace(/_/g, ' '), fill = statusColor(row.status, i);
            el('rect', { x: 170, y: y + 2, width: 390, height: 20, rx: 6, fill: '#1E293B' }, s);
            var bar = el('rect', { x: 170, y: y + 2, width: Math.max(6, 390 * row.count / max), height: 20, rx: 6, fill: fill, tabindex: 0 }, s);
            el('text', { x: 158, y: y + 16, 'text-anchor': 'end' }, s, label.length > 20 ? label.substring(0, 19) + '…' : label);
            el('text', { x: 605, y: y + 16, 'text-anchor': 'end', style: 'fill:#F8FAFC;font-weight:700' }, s, row.count);
            tooltip(box, bar, label + ': ' + row.count);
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
        }).catch(function (e) {
            if (currentRequest !== requestNumber) return;
            error.textContent = e.message;
            error.hidden = false;
            chartIds.forEach(function (id) { empty(id, 'Analytics are unavailable.'); });
            renderRows({ rentals: [], bookings: [], payments: [], itemPerformance: [], lateReturns: [], disputes: [] });
        });
    }

    if (!input.from.value) input.from.value = root.getAttribute('data-default-from') || '';
    if (!input.to.value) input.to.value = root.getAttribute('data-default-to') || '';
    [input.from, input.to, input.period].forEach(function (control) { control.addEventListener('change', load); });
    input.status.addEventListener('change', function () { showRelevantCharts(); load(); });
    input.type.addEventListener('change', showSelectedReport);
    showSelectedReport();
    showRelevantCharts();
    load();
}());

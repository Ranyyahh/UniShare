(function () {
    'use strict';
    var root = document.getElementById('adminReports');
    if (!root) return;
    var colors = ['#4f46e5', '#0ea5e9', '#10b981', '#ef4444'];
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

    function el(name, attrs, parent, value) { var n = document.createElementNS(ns, name); Object.keys(attrs || {}).forEach(function (k) { n.setAttribute(k, attrs[k]); }); if (value != null) n.textContent = value; if (parent) parent.appendChild(n); return n; }
    function empty(id, text) { var box = document.getElementById(id); box.innerHTML = ''; var n = document.createElement('div'); n.className = 'admin-chart__empty'; n.textContent = text; box.appendChild(n); }
    function setup(id, view) { var box = document.getElementById(id); box.innerHTML = ''; var s = document.createElementNS(ns, 'svg'); s.setAttribute('viewBox', view); s.setAttribute('role', 'img'); box.appendChild(s); return s; }
    function legend(box, labels, fills) { var wrap = document.createElement('div'); wrap.className = 'admin-chart__legend'; labels.forEach(function (x, i) { var item = document.createElement('span'), dot = document.createElement('i'); dot.style.background = fills[i]; item.appendChild(dot); item.appendChild(document.createTextNode(x)); wrap.appendChild(item); }); box.appendChild(wrap); }
    function tooltip(box, node, content) { node.addEventListener('mousemove', function (e) { var t = box.querySelector('.tip'); if (!t) { t = document.createElement('div'); t.className = 'tip'; box.appendChild(t); } t.textContent = content; var r = box.getBoundingClientRect(); t.style.left = Math.max(0, e.clientX - r.left + 10) + 'px'; t.style.top = Math.max(0, e.clientY - r.top - 20) + 'px'; }); node.addEventListener('mouseleave', function () { var t = box.querySelector('.tip'); if (t) t.remove(); }); }
    function lineChart(id, rows) {
        if (!rows.length) return empty(id, 'No rental records with a date match these filters.');
        var box = document.getElementById(id), s = setup(id, '0 0 640 260'), max = Math.max.apply(null, rows.map(function (x) { return x.count; })) || 1, pad = { l: 42, r: 12, t: 16, b: 42 }, w = 640 - pad.l - pad.r, h = 260 - pad.t - pad.b;
        for (var g = 0; g <= 4; g++) { var y = pad.t + h * g / 4; el('line', { x1: pad.l, y1: y, x2: 628, y2: y, 'class': 'grid' }, s); el('text', { x: pad.l - 8, y: y + 4, 'text-anchor': 'end' }, s, Math.round(max * (4 - g) / 4)); }
        var pts = rows.map(function (r, i) { return [pad.l + (rows.length === 1 ? w / 2 : i * w / (rows.length - 1)), pad.t + h - r.count / max * h]; });
        el('polyline', { points: pts.map(function (p) { return p.join(','); }).join(' '), fill: 'none', stroke: colors[0], 'stroke-width': 3, 'stroke-linecap': 'round', 'stroke-linejoin': 'round' }, s);
        pts.forEach(function (p, i) { var c = el('circle', { cx: p[0], cy: p[1], r: 5, fill: colors[0], tabindex: 0 }, s); tooltip(box, c, rows[i].label + ': ' + rows[i].count + ' rentals'); });
        [0, Math.floor((rows.length - 1) / 2), rows.length - 1].filter(function (v, i, a) { return a.indexOf(v) === i; }).forEach(function (i) { el('text', { x: pts[i][0], y: 248, 'text-anchor': 'middle' }, s, rows[i].label); });
    }
    function donutChart(id, data) {
        var rows = [{ label: 'Pending', value: data.pending || 0, color: '#f59e0b' }, { label: 'Approved', value: data.approved || 0, color: '#10b981' }, { label: 'Rejected', value: data.rejected || 0, color: '#ef4444' }, { label: 'Unknown', value: data.unknown || 0, color: '#94a3b8' }], total = rows.reduce(function (a, x) { return a + x.value; }, 0), box = document.getElementById(id);
        if (!total) return empty(id, 'No listing records match these filters.');
        var s = setup(id, '0 0 420 270'), cx = 210, cy = 130, r = 85, circ = 2 * Math.PI * r, offset = 0;
        rows.forEach(function (row) { if (!row.value) return; var len = circ * row.value / total; var c = el('circle', { cx: cx, cy: cy, r: r, fill: 'none', stroke: row.color, 'stroke-width': 30, 'stroke-dasharray': len + ' ' + (circ - len), 'stroke-dashoffset': -offset, transform: 'rotate(-90 ' + cx + ' ' + cy + ')', tabindex: 0 }, s); tooltip(box, c, row.label + ': ' + row.value + ' (' + Math.round(100 * row.value / total) + '%)'); offset += len; });
        el('text', { x: cx, y: cy - 3, 'text-anchor': 'middle', style: 'font-size:24px;font-weight:700;fill:#0f172a' }, s, total); el('text', { x: cx, y: cy + 17, 'text-anchor': 'middle' }, s, 'listings');
        legend(box, rows.map(function (x) { return x.label + ' ' + x.value + ' (' + Math.round(x.value * 100 / total) + '%)'; }), rows.map(function (x) { return x.color; }));
    }
    function horizontal(id, rows) {
        if (!rows.length) return empty(id, 'No item activity matches these filters.');
        var box = document.getElementById(id), height = Math.max(250, rows.length * 30 + 20), s = setup(id, '0 0 640 ' + height), max = rows[0].count || 1;
        s.setAttribute('viewBox', '0 0 640 ' + height); s.style.height = height + 'px';
        rows.forEach(function (r, i) { var y = 10 + i * 30; el('text', { x: 0, y: y + 15 }, s, r.name.length > 28 ? r.name.substring(0, 26) + '…' : r.name); var bar = el('rect', { x: 235, y: y + 2, width: Math.max(3, 340 * r.count / max), height: 18, rx: 5, fill: colors[0], tabindex: 0 }, s); tooltip(box, bar, r.name + ': ' + r.count + ' rentals'); el('text', { x: 590, y: y + 16, 'text-anchor': 'end' }, s, r.count); });
    }
    function statusBars(id, rows) {
        if (!rows.length) return empty(id, 'No records match these filters.');
        var box = document.getElementById(id), height = Math.max(230, rows.length * 38 + 24), s = setup(id, '0 0 640 ' + height), max = Math.max.apply(null, rows.map(function (x) { return x.count; })) || 1;
        s.style.height = height + 'px';
        rows.forEach(function (row, i) {
            var y = 12 + i * 38, label = row.status.replace(/_/g, ' '), bar = el('rect', { x: 170, y: y + 2, width: Math.max(2, 390 * row.count / max), height: 22, rx: 5, fill: colors[i % colors.length], tabindex: 0 }, s);
            el('text', { x: 158, y: y + 17, 'text-anchor': 'end' }, s, label.length > 20 ? label.substring(0, 19) + '…' : label);
            el('text', { x: 580, y: y + 17, 'text-anchor': 'end' }, s, row.count);
            tooltip(box, bar, label + ': ' + row.count);
        });
    }
    function grouped(id, rows) {
        if (!rows.length) return empty(id, 'No rental activity matches these filters.');
        var box = document.getElementById(id), shown = rows.slice(0, 8), s = setup(id, '0 0 640 290'), max = Math.max.apply(null, shown.map(function (x) { return Math.max(x.renting, x.borrowing); })) || 1, base = 238;
        for (var g = 0; g <= 4; g++) { var y = 20 + (base - 20) * g / 4; el('line', { x1: 38, y1: y, x2: 632, y2: y, 'class': 'grid' }, s); }
        shown.forEach(function (r, i) { var x = 48 + i * 72, h1 = 175 * r.renting / max, h2 = 175 * r.borrowing / max, a = el('rect', { x: x, y: base - h1, width: 22, height: h1, rx: 3, fill: colors[0], tabindex: 0 }, s), b = el('rect', { x: x + 25, y: base - h2, width: 22, height: h2, rx: 3, fill: colors[1], tabindex: 0 }, s); tooltip(box, a, r.user + ' · Renting: ' + r.renting); tooltip(box, b, r.user + ' · Item owner: ' + r.borrowing); el('text', { x: x + 23, y: 258, 'text-anchor': 'middle' }, s, r.user.length > 9 ? r.user.substring(0, 8) + '…' : r.user); });
        legend(box, ['Renting transactions', 'Item owner transactions'], colors.slice(0, 2));
    }
    function money(value) { return new Intl.NumberFormat('en-PH', { style: 'currency', currency: 'PHP' }).format(Number(value || 0)); }
    function put(id, value) { document.getElementById(id).textContent = Number(value || 0).toLocaleString(); }
    function appendCell(row, value) { var td = document.createElement('td'); td.textContent = value == null || value === '' ? '—' : String(value); row.appendChild(td); }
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
            var tr = document.createElement('tr'), td = document.createElement('td'); td.className = 'admin-report-table__empty'; td.colSpan = columns.length; td.textContent = emptyText || 'No records match these filters.'; tr.appendChild(td); body.appendChild(tr);
            pagination.hidden = true;
            tablePages[id] = 1;
            return;
        }
        var page = Math.min(Math.max(tablePages[id] || 1, 1), pages);
        tablePages[id] = page;
        rows.slice((page - 1) * pageSize, page * pageSize).forEach(function (entry) {
            var tr = document.createElement('tr');
            columns.forEach(function (column) { var value = entry[column]; appendCell(tr, column === 'amount' || column === 'revenue' ? money(value) : value); });
            body.appendChild(tr);
        });
        pagination.innerHTML = '';
        pagination.hidden = pages <= 1;
        if (pages > 1) {
            var previous = document.createElement('button'), label = document.createElement('span'), next = document.createElement('button');
            previous.type = next.type = 'button'; previous.textContent = 'Previous'; next.textContent = 'Next';
            previous.disabled = page === 1; next.disabled = page === pages;
            label.textContent = 'Page ' + page + ' of ' + pages;
            previous.addEventListener('click', function () { tablePages[id] = page - 1; renderTable(id, rows, columns, emptyText); });
            next.addEventListener('click', function () { tablePages[id] = page + 1; renderTable(id, rows, columns, emptyText); });
            pagination.appendChild(previous); pagination.appendChild(label); pagination.appendChild(next);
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
        var all = document.createElement('option'); all.value = ''; all.textContent = 'All statuses'; select.appendChild(all);
        options.forEach(function (value) { var option = document.createElement('option'); option.value = value; option.textContent = value.replace(/_/g, ' '); select.appendChild(option); });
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
        document.querySelectorAll('[data-report-section]').forEach(function (section) { section.hidden = chosen !== 'all' && section.getAttribute('data-report-section') !== chosen; });
        Object.keys(cardReports).forEach(function (id) {
            document.getElementById(id).closest('.admin-report-card').hidden = chosen !== 'all' && cardReports[id] !== chosen;
        });
    }
    function load() {
        var error = document.getElementById('reportError');
        error.hidden = true;
        if (input.from.value && input.to.value && input.from.value > input.to.value) { error.textContent = 'The start date must be on or before the end date.'; error.hidden = false; return; }
        var query = new URLSearchParams({ from: input.from.value, to: input.to.value, status: input.status.value, reportType: input.type.value, period: input.period.value });
        var currentRequest = ++requestNumber;
        Object.keys(tablePages).forEach(function (id) { tablePages[id] = 1; });
        chartIds.forEach(function (id) { document.getElementById(id).textContent = 'Loading…'; });
        fetch(root.getAttribute('data-url') + '?' + query.toString(), { credentials: 'same-origin', headers: { Accept: 'application/json' } }).then(function (r) { if (!r.ok) throw new Error('Analytics could not be loaded. Check the database connection and retry.'); return r.json(); }).then(function (data) {
            if (currentRequest !== requestNumber) return;
            updateStatusOptions(data.statusOptions || []);
            showRelevantCharts();
            put('totalRentals', data.cards.rentals); put('totalBookings', data.cards.bookings); put('totalPayments', data.cards.payments); put('totalLateReturns', data.cards.lateReturns); put('totalDisputes', data.cards.disputes); put('totalItems', data.cards.itemPerformance);
            var reconciliation = data.reconciliation;
            document.getElementById('reconciliationNote').textContent = 'Dashboard reconciliation: ' + reconciliation.bookingRecords.toLocaleString() + ' booking records + ' + reconciliation.legacyRentalRecords.toLocaleString() + ' legacy rental records; ' + reconciliation.matchedLegacyRecords.toLocaleString() + ' linked legacy duplicates excluded. Unique rental baseline: ' + reconciliation.uniqueRentalTransactions.toLocaleString() + '. The dashboard shows bookings and legacy rentals as separate raw collection counts; this report combines them and removes linked duplicates. Late-return totals are calculated from due date plus grace period, so they can differ from the dashboard count of records explicitly marked OVERDUE. Current cards reflect the selected date and status filters.';
            renderRows(data.rows || {});
            lineChart('rentalChart', data.rentalsByDate || []);
            statusBars('bookingStatusChart', data.bookingStatuses || []); statusBars('paymentStatusChart', data.paymentStatuses || []);
            statusBars('lateStatusChart', data.lateReturnStatuses || []); statusBars('disputeStatusChart', data.disputeStatuses || []);
            donutChart('statusChart', data.listingStatuses || { pending: 0, approved: 0, rejected: 0 }); horizontal('itemsChart', data.topItems || []); grouped('activityChart', data.activity || []);
        }).catch(function (e) {
            if (currentRequest !== requestNumber) return;
            error.textContent = e.message; error.hidden = false;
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

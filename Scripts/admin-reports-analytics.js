(function () {
    'use strict';
    var root = document.getElementById('adminReports');
    if (!root) return;

    // Semantic UniShare dark-mode chart palette: Brand Blue, Cyan, Emerald, Amber, Rose
    var colors = ['#3B82F6', '#06B6D4', '#10B981', '#F59E0B', '#F43F5E'];
    var ns = 'http://www.w3.org/2000/svg';
    var requestNumber = 0;
    var pageSize = 10;
    var lastData = null;

    var chartIds = [
        'rentalChart', 'bookingStatusChart', 'paymentStatusChart',
        'lateStatusChart', 'disputeStatusChart', 'statusChart',
        'itemsChart', 'activityChart', 'categoryChart'
    ];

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
        VOIDED: ['payments'],
        REFUNDED: ['payments'],
        LATE: ['late-returns'],
        ON_TIME: ['late-returns'],
        OPEN: ['disputes'],
        UNDER_REVIEW: ['disputes'],
        AWAITING_SETTLEMENT: ['disputes'],
        INFO_REQUESTED: ['disputes'],
        RESOLVED: ['disputes'],
        CLOSED: ['disputes'],
        UNKNOWN: ['rentals', 'bookings', 'payments', 'disputes', 'listings', 'item-performance']
    };

    var input = {
        from: document.getElementById('reportFrom'),
        to: document.getElementById('reportTo'),
        campus: document.getElementById('reportCampus'),
        status: document.getElementById('reportStatus'),
        period: document.getElementById('reportPeriod')
    };

    var uiState = {
        categoryMode: 'both',      // 'both' | 'count' | 'revenue'
        leaderboardSort: 'bookings', // 'bookings' | 'revenue'
        activeTab: 'rentals',      // 'rentals' | 'payments' | 'item-performance' | 'late-returns' | 'disputes'
        search: '',
        chipStatus: '',
        sortCol: '',
        sortDir: 'desc',
        page: 1
    };

    var tabMeta = {
        rentals: {
            desc: 'Deduplicated booking and rental lifecycle records across campus listings.',
            empty: 'No bookings or rental transactions match these filters.',
            columns: [
                { key: 'date', label: 'Date', sortable: true },
                { key: 'id', label: 'Reference', sortable: true },
                { key: 'item', label: 'Item', sortable: true },
                { key: 'itemCategory', label: 'Category', sortable: true },
                { key: 'status', label: 'Status', sortable: true },
                { key: 'amount', label: 'Rental Fee', align: 'right', money: true, sortable: true }
            ]
        },
        payments: {
            desc: 'Payment ledger entries, settlement status, and verified transaction amounts.',
            empty: 'No payment records match these filters.',
            columns: [
                { key: 'date', label: 'Date', sortable: true },
                { key: 'id', label: 'Booking Ref', sortable: true },
                { key: 'item', label: 'Item', sortable: true },
                { key: 'status', label: 'Status', sortable: true },
                { key: 'amount', label: 'Amount', align: 'right', money: true, sortable: true },
                { key: 'paymentId', label: 'Payment Ref', sortable: false }
            ]
        },
        'item-performance': {
            desc: 'Item-level booking volume, completion counts, and verified rental revenue.',
            empty: 'No item performance metrics match these filters.',
            columns: [
                { key: 'item', label: 'Item', sortable: true },
                { key: 'itemCategory', label: 'Category', sortable: true },
                { key: 'campus', label: 'Campus', sortable: true },
                { key: 'bookings', label: 'Bookings', align: 'right', numeric: true, sortable: true },
                { key: 'completed', label: 'Completed', align: 'right', numeric: true, sortable: true },
                { key: 'revenue', label: 'Revenue', align: 'right', money: true, sortable: true }
            ]
        },
        'late-returns': {
            desc: 'Bookings returned or currently active past due date plus the configured grace period.',
            empty: 'No late or overdue return records match these filters.',
            columns: [
                { key: 'dueDate', label: 'Due Date', sortable: true },
                { key: 'returnedDate', label: 'Returned', sortable: true },
                { key: 'id', label: 'Booking Ref', sortable: true },
                { key: 'item', label: 'Item', sortable: true },
                { key: 'status', label: 'Status', sortable: true },
                { key: 'amount', label: 'Late Fee', align: 'right', money: true, sortable: true }
            ]
        },
        disputes: {
            desc: 'Dispute filings, normalized categories, review workflow states, and outcomes.',
            empty: 'No dispute records match these filters.',
            columns: [
                { key: 'date', label: 'Filed', sortable: true },
                { key: 'id', label: 'Booking Ref', sortable: true },
                { key: 'item', label: 'Item', sortable: true },
                { key: 'status', label: 'Status', sortable: true },
                { key: 'category', label: 'Category', sortable: true },
                { key: 'details', label: 'Summary', sortable: false }
            ]
        }
    };

    function formatEnumLabel(value) {
        if (value == null || value === '') return '—';
        var raw = String(value).trim();
        var upper = raw.toUpperCase();
        var map = {
            NO_SHOW: 'No-Show',
            ITEM_DAMAGE: 'Item Damage',
            NOT_RETURNED: 'Not Returned',
            LATE_RETURN: 'Late Return',
            ON_TIME: 'On-Time',
            UNDER_REVIEW: 'Under Review',
            AWAITING_SETTLEMENT: 'Awaiting Settlement',
            INFO_REQUESTED: 'Info Requested',
            RETURN_REQUESTED: 'Return Requested',
            UNPAID: 'Unpaid',
            PAID: 'Paid',
            VOIDED: 'Voided',
            REFUNDED: 'Refunded',
            OPEN: 'Open',
            RESOLVED: 'Resolved',
            LATE: 'Late',
            OVERDUE: 'Overdue'
        };
        if (map[upper]) return map[upper];
        if (/^[A-Z0-9_ ]+$/.test(raw) && raw === upper) {
            return raw.replace(/_/g, ' ').toLowerCase().replace(/\b\w/g, function (m) { return m.toUpperCase(); });
        }
        return raw.replace(/_/g, ' ');
    }

    function normalizeToken(statusText) {
        return String(statusText || '').trim().toUpperCase().replace(/\s+/g, '_');
    }

    function statusColor(statusText, fallbackIndex) {
        var s = normalizeToken(statusText);
        if (s === 'PAID' || s === 'COMPLETED' || s === 'COMPLETE' || s === 'RETURNED' || s === 'APPROVED' || s === 'RESOLVED' || s === 'ON_TIME') {
            return '#10B981';
        }
        if (s === 'UNPAID' || s === 'PENDING' || s === 'REQUESTED' || s === 'OPEN' || s === 'INFO_REQUESTED' || s === 'LATE') {
            return '#F59E0B';
        }
        if (s === 'UNDER_REVIEW' || s === 'UNDER_ADMIN_REVIEW' || s === 'IN_REVIEW') {
            return '#3B82F6';
        }
        if (s === 'ONGOING' || s === 'ACTIVE' || s === 'ONGOING_/_ACTIVE' || s === 'ACCEPTED' || s === 'AWAITING_SETTLEMENT' || s === 'RETURN_REQUESTED' || s === 'RETURN_PENDING') {
            return '#06B6D4';
        }
        if (s === 'VOIDED' || s === 'REFUNDED' || s === 'CLOSED' || s === 'EXPIRED' || s === 'CANCELLED' || s === 'CANCELED') {
            return '#64748B';
        }
        if (s === 'DISPUTED' || s === 'OVERDUE' || s === 'REJECTED' || s === 'FAILED' || s === 'DECLINED' || s === 'OVERDUE_/_CANCELLED') {
            return '#F43F5E';
        }
        return colors[(fallbackIndex || 0) % colors.length];
    }

    function statusPillClass(statusText) {
        var s = normalizeToken(statusText);
        if (s === 'PAID' || s === 'COMPLETED' || s === 'COMPLETE' || s === 'RETURNED' || s === 'APPROVED' || s === 'RESOLVED' || s === 'ON_TIME') {
            return 'ara-pill ara-pill--success';
        }
        if (s === 'ONGOING' || s === 'ACTIVE' || s === 'ACCEPTED' || s === 'UNDER_REVIEW' || s === 'AWAITING_SETTLEMENT' || s === 'RETURN_REQUESTED') {
            return 'ara-pill ara-pill--cyan';
        }
        if (s === 'UNPAID' || s === 'PENDING' || s === 'REQUESTED' || s === 'OPEN' || s === 'LATE' || s === 'INFO_REQUESTED') {
            return 'ara-pill ara-pill--warn';
        }
        if (s === 'VOIDED' || s === 'REFUNDED' || s === 'CLOSED' || s === 'CANCELLED' || s === 'CANCELED' || s === 'EXPIRED') {
            return 'ara-pill ara-pill--muted';
        }
        if (s === 'DISPUTED' || s === 'OVERDUE' || s === 'REJECTED' || s === 'FAILED' || s === 'DECLINED') {
            return 'ara-pill ara-pill--danger';
        }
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
        if (!box) return;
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
            t.style.left = Math.min(Math.max(8, e.clientX - r.left + 12), Math.max(8, r.width - 210)) + 'px';
            t.style.top = Math.max(6, e.clientY - r.top - 30) + 'px';
        });
        node.addEventListener('mouseleave', function () {
            var t = box.querySelector('.tip');
            if (t) t.remove();
        });
    }

    function money(value) {
        return new Intl.NumberFormat('en-PH', { style: 'currency', currency: 'PHP' }).format(Number(value || 0));
    }

    function compactMoney(value) {
        var n = Number(value || 0);
        if (n >= 1000) return '\u20B1' + (n / 1000).toFixed(1).replace(/\.0$/, '') + 'k';
        return '\u20B1' + Math.round(n);
    }

    function formatDeltaBadge(elNode, val, suffix, invertGood) {
        if (!elNode) return;
        if (val === null || val === undefined) {
            elNode.className = 'ara-delta ara-delta--neutral';
            elNode.textContent = 'Current period';
            return;
        }
        var num = Number(val);
        var sign = num > 0 ? '+' : '';
        elNode.textContent = sign + num + suffix + ' vs prev';
        if (num === 0) {
            elNode.className = 'ara-delta ara-delta--neutral';
        } else {
            var good = invertGood ? num < 0 : num > 0;
            elNode.className = 'ara-delta ' + (good ? 'ara-delta--up' : 'ara-delta--down');
        }
    }

    function renderKpis(data) {
        var k = (data && data.kpiSummary) || {};
        var deltas = k.deltas || {};

        var revEl = document.getElementById('kpiRevenue');
        var revSub = document.getElementById('kpiRevenueSub');
        if (revEl) revEl.textContent = money(k.totalRevenue || 0);
        if (revSub) revSub.textContent = (k.paidCount || 0) + ' paid ledger transactions';
        formatDeltaBadge(document.getElementById('kpiRevenueDelta'), deltas.revenuePct, '%', false);

        var compEl = document.getElementById('kpiCompleted');
        var compSub = document.getElementById('kpiCompletedSub');
        if (compEl) compEl.textContent = Number(k.completedRentals || 0).toLocaleString() + ' (' + (k.completionRate || 0) + '%)';
        if (compSub) compSub.textContent = (k.completedRentals || 0) + ' of ' + (k.totalBookings || 0) + ' total bookings';
        formatDeltaBadge(document.getElementById('kpiCompletedDelta'), deltas.completedPct, '%', false);

        var listEl = document.getElementById('kpiActiveListings');
        var listSub = document.getElementById('kpiActiveListingsSub');
        if (listEl) listEl.textContent = Number(k.activeListings || 0).toLocaleString();
        if (listSub) listSub.textContent = 'Of ' + Number(k.totalListings || 0).toLocaleString() + ' total catalog listings';

        var lateEl = document.getElementById('kpiLateRate');
        var lateSub = document.getElementById('kpiLateRateSub');
        if (lateEl) lateEl.textContent = (k.lateReturnRate || 0) + '%';
        if (lateSub) lateSub.textContent = (k.lateReturnCount || 0) + ' late out of ' + (k.lateReturnTotal || 0) + ' completed/due';
        formatDeltaBadge(document.getElementById('kpiLateRateDelta'), deltas.lateRatePts, ' pts', true);

        var dispEl = document.getElementById('kpiDisputes');
        var dispSub = document.getElementById('kpiDisputesSub');
        var dispDelta = document.getElementById('kpiDisputesDelta');
        if (dispEl) dispEl.textContent = Number(k.openDisputes || 0) + ' Open \u00b7 ' + Number(k.resolvedDisputes || 0) + ' Resolved';
        if (dispSub) dispSub.textContent = (Number(k.openDisputes || 0) + Number(k.resolvedDisputes || 0)) + ' total dispute filings';
        if (dispDelta) {
            dispDelta.className = 'ara-delta ' + ((k.openDisputes || 0) > 0 ? 'ara-delta--down' : 'ara-delta--up');
            dispDelta.textContent = (k.openDisputes || 0) > 0 ? (k.openDisputes + ' active') : 'All settled';
        }
    }

    function lineChart(id, rows) {
        if (!rows.length) return empty(id, 'No rental records with a date match these filters.');
        var box = document.getElementById(id), s = setup(id, '0 0 640 245');
        var rawMax = Math.max.apply(null, rows.map(function (x) { return Number(x.count || 0); })) || 1;
        var step = Math.max(1, Math.ceil(rawMax / 4));
        var niceMax = step * 4;
        var pad = { l: 42, r: 22, t: 20, b: 38 }, w = 640 - pad.l - pad.r, h = 245 - pad.t - pad.b;

        var defs = el('defs', {}, s);
        var grad = el('linearGradient', { id: id + '_grad', x1: '0', y1: '0', x2: '0', y2: '1' }, defs);
        el('stop', { offset: '0%', 'stop-color': '#3B82F6', 'stop-opacity': '0.32' }, grad);
        el('stop', { offset: '100%', 'stop-color': '#3B82F6', 'stop-opacity': '0.0' }, grad);

        for (var g = 0; g <= 4; g++) {
            var val = step * (4 - g);
            var y = pad.t + h * g / 4;
            el('line', { x1: pad.l, y1: y, x2: 640 - pad.r, y2: y, 'class': 'grid' }, s);
            el('text', { x: pad.l - 10, y: y + 4, 'text-anchor': 'end' }, s, val);
        }

        var pts = rows.map(function (r, i) {
            return [
                pad.l + (rows.length === 1 ? w / 2 : i * w / (rows.length - 1)),
                pad.t + h - (Number(r.count || 0) / niceMax) * h
            ];
        });

        var pathD = 'M ' + pts[0][0] + ' ' + pts[0][1];
        for (var i = 1; i < pts.length; i++) {
            var cx = (pts[i - 1][0] + pts[i][0]) / 2;
            pathD += ' C ' + cx + ' ' + pts[i - 1][1] + ', ' + cx + ' ' + pts[i][1] + ', ' + pts[i][0] + ' ' + pts[i][1];
        }

        if (pts.length > 1) {
            var areaD = pathD + ' L ' + pts[pts.length - 1][0] + ' ' + (pad.t + h) + ' L ' + pts[0][0] + ' ' + (pad.t + h) + ' Z';
            el('path', { d: areaD, fill: 'url(#' + id + '_grad)' }, s);
        } else {
            el('rect', { x: pts[0][0] - 22, y: pts[0][1], width: 44, height: (pad.t + h) - pts[0][1], rx: 8, fill: 'url(#' + id + '_grad)' }, s);
        }
        el('path', { d: pathD, fill: 'none', stroke: '#3B82F6', 'stroke-width': 3, 'stroke-linecap': 'round' }, s);

        pts.forEach(function (p, idx) {
            var c = el('circle', { cx: p[0], cy: p[1], r: 5.5, fill: '#3B82F6', stroke: '#0B1120', 'stroke-width': 2.5, tabindex: 0 }, s);
            el('text', { x: p[0], y: Math.max(12, p[1] - 10), 'text-anchor': 'middle', style: 'fill:#E2E8F0;font-weight:700;font-size:10.5px' }, s, rows[idx].count);
            var revText = rows[idx].revenue ? ' \u00b7 ' + money(rows[idx].revenue) : '';
            tooltip(box, c, rows[idx].label + ': ' + rows[idx].count + (rows[idx].count === 1 ? ' rental' : ' rentals') + revText);
        });

        var labelIndices = rows.length <= 6
            ? rows.map(function (_, idx) { return idx; })
            : [0, Math.floor((rows.length - 1) / 2), rows.length - 1];
        labelIndices.forEach(function (idx) {
            el('text', { x: pts[idx][0], y: 234, 'text-anchor': 'middle' }, s, rows[idx].label);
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
        var s = setup(id, '0 0 420 225'), cx = 210, cy = 112, r = 76, circ = 2 * Math.PI * r, offset = 0;
        rows.forEach(function (row) {
            if (!row.value) return;
            var len = circ * row.value / total;
            var c = el('circle', {
                cx: cx, cy: cy, r: r, fill: 'none', stroke: row.color, 'stroke-width': 24,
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
        var box = document.getElementById(id);
        var height = Math.max(130, rows.length * 32 + 16);
        var s = setup(id, '0 0 640 ' + height), max = rows[0].count || 1;
        s.style.height = height + 'px';
        rows.forEach(function (r, i) {
            var y = 8 + i * 32;
            el('text', { x: 0, y: y + 16 }, s, r.name.length > 26 ? r.name.substring(0, 24) + '\u2026' : r.name);
            el('rect', { x: 225, y: y + 3, width: 350, height: 18, rx: 6, fill: '#1E293B' }, s);
            var bar = el('rect', { x: 225, y: y + 3, width: Math.max(6, 350 * r.count / max), height: 18, rx: 6, fill: '#3B82F6', tabindex: 0 }, s);
            tooltip(box, bar, r.name + ': ' + r.count + ' rentals');
            el('text', { x: 615, y: y + 16, 'text-anchor': 'end', style: 'fill:#F8FAFC;font-weight:700' }, s, r.count);
        });
    }

    function statusBars(id, rows) {
        if (!rows || !rows.length) return empty(id, 'No records match these filters.');
        var box = document.getElementById(id);
        var height = Math.max(100, rows.length * 36 + 16);
        var s = setup(id, '0 0 640 ' + height);
        var max = Math.max.apply(null, rows.map(function (x) { return x.count; })) || 1;
        var sum = rows.reduce(function (a, b) { return a + Number(b.count || 0); }, 0) || 1;
        s.style.height = height + 'px';
        rows.forEach(function (row, i) {
            var y = 10 + i * 36;
            var label = formatEnumLabel(row.status);
            var fill = statusColor(row.status, i);
            var pct = ((Number(row.count || 0) / sum) * 100).toFixed(1);
            el('rect', { x: 165, y: y + 2, width: 350, height: 20, rx: 6, fill: '#1E293B' }, s);
            var width = row.count > 0 ? Math.max(8, 350 * row.count / max) : 0;
            if (width > 0) {
                var bar = el('rect', { x: 165, y: y + 2, width: width, height: 20, rx: 6, fill: fill, tabindex: 0 }, s);
                tooltip(box, bar, label + ': ' + row.count + ' (' + pct + '%)');
            }
            el('text', { x: 154, y: y + 16, 'text-anchor': 'end' }, s, label.length > 20 ? label.substring(0, 19) + '\u2026' : label);
            el('text', { x: 630, y: y + 16, 'text-anchor': 'end', style: 'fill:#F8FAFC;font-weight:700' }, s, row.count + ' (' + pct + '%)');
        });
    }

    function grouped(id, rows) {
        if (!rows.length) return empty(id, 'No rental activity matches these filters.');
        var box = document.getElementById(id), shown = rows.slice(0, 8), s = setup(id, '0 0 640 250');
        var rawMax = Math.max.apply(null, shown.map(function (x) { return Math.max(x.renting, x.borrowing); })) || 1;
        var step = Math.max(1, Math.ceil(rawMax / 4));
        var niceMax = step * 4;
        var top = 22, base = 208, plotH = base - top;

        for (var g = 0; g <= 4; g++) {
            var y = top + plotH * g / 4;
            el('line', { x1: 42, y1: y, x2: 630, y2: y, 'class': 'grid' }, s);
            el('text', { x: 34, y: y + 4, 'text-anchor': 'end' }, s, step * (4 - g));
        }

        var slot = (624 - 50) / shown.length;
        shown.forEach(function (r, i) {
            var x = 50 + i * slot + Math.max(0, (slot - 50) / 2);
            var h1 = r.renting > 0 ? Math.max(6, plotH * r.renting / niceMax) : 0;
            var h2 = r.borrowing > 0 ? Math.max(6, plotH * r.borrowing / niceMax) : 0;
            if (h1 > 0) {
                var a = el('rect', { x: x, y: base - h1, width: 22, height: h1, rx: 5, fill: '#3B82F6', tabindex: 0 }, s);
                el('text', { x: x + 11, y: base - h1 - 5, 'text-anchor': 'middle', style: 'fill:#93C5FD;font-size:10px;font-weight:700' }, s, r.renting);
                tooltip(box, a, r.user + ' \u00b7 Borrowing: ' + r.renting + ' | Lending: ' + r.borrowing);
            }
            if (h2 > 0) {
                var b = el('rect', { x: x + 25, y: base - h2, width: 22, height: h2, rx: 5, fill: '#06B6D4', tabindex: 0 }, s);
                el('text', { x: x + 36, y: base - h2 - 5, 'text-anchor': 'middle', style: 'fill:#67E8F9;font-size:10px;font-weight:700' }, s, r.borrowing);
                tooltip(box, b, r.user + ' \u00b7 Borrowing: ' + r.renting + ' | Lending: ' + r.borrowing);
            }
            var lbl = el('text', { x: x + 23.5, y: 232, 'text-anchor': 'middle' }, s, r.user.length > 10 ? r.user.substring(0, 9) + '\u2026' : r.user);
            tooltip(box, lbl, r.user + ' \u00b7 Borrowing: ' + r.renting + ' | Lending: ' + r.borrowing);
        });
        legend(box, ['Borrowing transactions', 'Lending (owner) transactions'], ['#3B82F6', '#06B6D4']);
    }

    function renderCategoryChart(data) {
        var box = document.getElementById('categoryChart');
        if (!box) return;
        var list = ((data && data.categoryBreakdown) || []).slice(0, 6);
        if (!list.length) return empty('categoryChart', 'No category rental activity matches these filters.');

        var mode = uiState.categoryMode;
        var s = setup('categoryChart', '0 0 640 250');
        var top = 22, base = 206, plotH = base - top;
        var maxCount = Math.max.apply(null, list.map(function (x) { return Number(x.count || 0); })) || 1;
        var maxRev = Math.max.apply(null, list.map(function (x) { return Number(x.revenue || 0); })) || 1;
        var stepCount = Math.max(1, Math.ceil(maxCount / 4)), niceCount = stepCount * 4;
        var stepRev = Math.max(50, Math.ceil(maxRev / 4 / 50) * 50), niceRev = stepRev * 4;

        for (var g = 0; g <= 4; g++) {
            var y = top + plotH * g / 4;
            el('line', { x1: 48, y1: y, x2: 616, y2: y, 'class': 'grid' }, s);
            var axisText = mode === 'revenue' ? compactMoney(stepRev * (4 - g)) : (stepCount * (4 - g));
            el('text', { x: 40, y: y + 4, 'text-anchor': 'end' }, s, axisText);
        }

        var slot = (610 - 52) / list.length;
        list.forEach(function (c, idx) {
            var cx = 52 + idx * slot + slot / 2;
            if (mode === 'both') {
                var bw = Math.min(22, slot * 0.28);
                var hC = c.count > 0 ? Math.max(6, plotH * c.count / niceCount) : 0;
                var hR = c.revenue > 0 ? Math.max(6, plotH * c.revenue / niceRev) : 0;
                var barC = el('rect', { x: cx - bw - 2, y: base - hC, width: bw, height: hC, rx: 5, fill: '#3B82F6', tabindex: 0 }, s);
                var barR = el('rect', { x: cx + 2, y: base - hR, width: bw, height: hR, rx: 5, fill: '#10B981', tabindex: 0 }, s);
                tooltip(box, barC, c.name + ' \u00b7 ' + c.count + ' bookings \u00b7 ' + money(c.revenue));
                tooltip(box, barR, c.name + ' \u00b7 ' + money(c.revenue) + ' (' + c.count + ' bookings)');
            } else if (mode === 'revenue') {
                var rw = Math.min(44, slot * 0.56);
                var hOnlyR = c.revenue > 0 ? Math.max(6, plotH * c.revenue / niceRev) : 0;
                var barOnlyR = el('rect', { x: cx - rw / 2, y: base - hOnlyR, width: rw, height: hOnlyR, rx: 6, fill: '#10B981', tabindex: 0 }, s);
                tooltip(box, barOnlyR, c.name + ' \u00b7 ' + money(c.revenue) + ' (' + c.count + ' bookings)');
            } else {
                var cw = Math.min(44, slot * 0.56);
                var hOnlyC = c.count > 0 ? Math.max(6, plotH * c.count / niceCount) : 0;
                var barOnlyC = el('rect', { x: cx - cw / 2, y: base - hOnlyC, width: cw, height: hOnlyC, rx: 6, fill: '#3B82F6', tabindex: 0 }, s);
                tooltip(box, barOnlyC, c.name + ' \u00b7 ' + c.count + ' bookings (' + money(c.revenue) + ')');
            }
            el('text', { x: cx, y: 228, 'text-anchor': 'middle' }, s, c.name.length > 14 ? c.name.substring(0, 12) + '\u2026' : c.name);
        });

        if (mode === 'both') legend(box, ['Bookings', 'Revenue (\u20B1)'], ['#3B82F6', '#10B981']);
    }

    function renderTopItemsLeaderboard(data) {
        var wrap = document.getElementById('topItemsLeaderboard');
        if (!wrap) return;
        var perf = (data && data.rows && data.rows.itemPerformance) || [];
        if (!perf.length) {
            wrap.innerHTML = '<div class="admin-chart__empty">No top item records match these filters.</div>';
            return;
        }
        var sortBy = uiState.leaderboardSort;
        var top = perf.slice().sort(function (a, b) {
            if (sortBy === 'revenue') {
                return (Number(b.revenue || 0) - Number(a.revenue || 0)) || (Number(b.bookings || 0) - Number(a.bookings || 0));
            }
            return (Number(b.bookings || 0) - Number(a.bookings || 0)) || (Number(b.revenue || 0) - Number(a.revenue || 0));
        }).slice(0, 6);

        var html = '<table class="ara-lb-table"><thead><tr><th>#</th><th>Item &amp; Campus</th><th>Category</th><th class="ara-num">Bookings</th><th class="ara-num">Revenue</th></tr></thead><tbody>';
        top.forEach(function (it, idx) {
            var cat = it.itemCategory || it.category || 'Others';
            var campus = it.campus || 'San Bartolome';
            html += '<tr>' +
                '<td><span class="ara-lb-rank">#' + (idx + 1) + '</span></td>' +
                '<td><strong style="color:#F8FAFC;">' + escHtml(it.item || 'Item') + '</strong><div style="font-size:11px;color:#94A3B8;">' + escHtml(campus) + '</div></td>' +
                '<td><span class="ara-pill">' + escHtml(cat) + '</span></td>' +
                '<td class="ara-num">' + Number(it.bookings || 0).toLocaleString() + '</td>' +
                '<td class="ara-num" style="color:#34D399;font-weight:700;">' + money(it.revenue || 0) + '</td>' +
                '</tr>';
        });
        html += '</tbody></table>';
        wrap.innerHTML = html;
    }

    function escHtml(s) {
        return String(s || '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
    }

    function formatPaymentRef(rawId) {
        var s = String(rawId || '').trim();
        if (!s) return '—';
        if (/^[a-f0-9]{24}$/i.test(s)) {
            return 'PAY-' + s.slice(-6).toUpperCase();
        }
        return s;
    }

    function getActiveTabRows() {
        if (!lastData || !lastData.rows) return [];
        var map = {
            rentals: lastData.rows.rentals || [],
            payments: lastData.rows.payments || [],
            'item-performance': lastData.rows.itemPerformance || [],
            'late-returns': lastData.rows.lateReturns || [],
            disputes: lastData.rows.disputes || []
        };
        return map[uiState.activeTab] || [];
    }

    function renderStatusChips(rows) {
        var wrap = document.getElementById('araStatusChips');
        if (!wrap) return;
        var counts = {};
        rows.forEach(function (r) {
            var st = String(r.status || '').trim();
            if (!st) return;
            counts[st] = (counts[st] || 0) + 1;
        });
        var statuses = Object.keys(counts);
        wrap.innerHTML = '';
        if (statuses.length <= 1) return;

        var allBtn = document.createElement('button');
        allBtn.type = 'button';
        allBtn.className = 'ara-chip-btn' + (uiState.chipStatus === '' ? ' is-active' : '');
        allBtn.textContent = 'All (' + rows.length + ')';
        allBtn.addEventListener('click', function () {
            uiState.chipStatus = '';
            uiState.page = 1;
            renderActiveTable();
        });
        wrap.appendChild(allBtn);

        statuses.slice(0, 6).forEach(function (st) {
            var btn = document.createElement('button');
            btn.type = 'button';
            btn.className = 'ara-chip-btn' + (uiState.chipStatus === st ? ' is-active' : '');
            btn.textContent = formatEnumLabel(st) + ' (' + counts[st] + ')';
            btn.addEventListener('click', function () {
                uiState.chipStatus = (uiState.chipStatus === st) ? '' : st;
                uiState.page = 1;
                renderActiveTable();
            });
            wrap.appendChild(btn);
        });
    }

    function renderActiveTable() {
        var meta = tabMeta[uiState.activeTab] || tabMeta.rentals;
        var descEl = document.getElementById('araActiveTabDesc');
        if (descEl) descEl.textContent = meta.desc;

        var allRows = getActiveTabRows();
        renderStatusChips(allRows);

        var q = uiState.search.trim().toLowerCase();
        var filtered = allRows.filter(function (row) {
            if (uiState.chipStatus && String(row.status || '') !== uiState.chipStatus) return false;
            if (!q) return true;
            return meta.columns.some(function (col) {
                return String(row[col.key] || '').toLowerCase().indexOf(q) >= 0;
            });
        });

        if (uiState.sortCol) {
            var dir = uiState.sortDir === 'asc' ? 1 : -1;
            var colKey = uiState.sortCol;
            var colDef = meta.columns.filter(function (c) { return c.key === colKey; })[0];
            filtered = filtered.slice().sort(function (a, b) {
                var va = a[colKey], vb = b[colKey];
                if (colDef && (colDef.money || colDef.numeric)) {
                    return (Number(va || 0) - Number(vb || 0)) * dir;
                }
                return String(va || '').localeCompare(String(vb || '')) * dir;
            });
        }

        var head = document.getElementById('araTableHead');
        var body = document.getElementById('araTableBody');
        var pagination = document.getElementById('araTablePagination');
        if (!head || !body || !pagination) return;

        head.innerHTML = '';
        var trHead = document.createElement('tr');
        meta.columns.forEach(function (col) {
            var th = document.createElement('th');
            if (col.align === 'right') th.className = 'ara-num';
            if (col.sortable) {
                var sortBtn = document.createElement('button');
                sortBtn.type = 'button';
                sortBtn.className = 'ara-sort-btn';
                var arrow = uiState.sortCol === col.key ? (uiState.sortDir === 'asc' ? ' \u2191' : ' \u2193') : '';
                sortBtn.textContent = col.label + arrow;
                sortBtn.addEventListener('click', function () {
                    if (uiState.sortCol === col.key) {
                        uiState.sortDir = uiState.sortDir === 'asc' ? 'desc' : 'asc';
                    } else {
                        uiState.sortCol = col.key;
                        uiState.sortDir = (col.money || col.numeric || col.key === 'date') ? 'desc' : 'asc';
                    }
                    uiState.page = 1;
                    renderActiveTable();
                });
                th.appendChild(sortBtn);
            } else {
                th.textContent = col.label;
            }
            trHead.appendChild(th);
        });
        head.appendChild(trHead);

        body.innerHTML = '';
        var count = filtered.length;
        var pages = Math.ceil(count / pageSize);
        if (!count) {
            var emptyTr = document.createElement('tr');
            var emptyTd = document.createElement('td');
            emptyTd.className = 'admin-report-table__empty';
            emptyTd.colSpan = meta.columns.length;
            emptyTd.textContent = meta.empty;
            emptyTr.appendChild(emptyTd);
            body.appendChild(emptyTr);
            pagination.hidden = true;
            return;
        }

        var page = Math.min(Math.max(uiState.page, 1), pages);
        uiState.page = page;
        filtered.slice((page - 1) * pageSize, page * pageSize).forEach(function (entry) {
            var tr = document.createElement('tr');
            meta.columns.forEach(function (col) {
                var td = document.createElement('td');
                if (col.align === 'right') td.className = 'ara-num';
                var val = entry[col.key];
                if (col.key === 'status' && val) {
                    var pill = document.createElement('span');
                    pill.className = statusPillClass(val);
                    pill.textContent = formatEnumLabel(val);
                    td.appendChild(pill);
                } else if (col.key === 'category' && uiState.activeTab === 'disputes') {
                    td.textContent = formatEnumLabel(val);
                } else if (col.key === 'paymentId' && val) {
                    var refBtn = document.createElement('button');
                    refBtn.type = 'button';
                    refBtn.className = 'ara-copy-ref';
                    refBtn.title = 'Copy full ID: ' + val;
                    refBtn.textContent = formatPaymentRef(val);
                    refBtn.addEventListener('click', function () {
                        if (navigator.clipboard && navigator.clipboard.writeText) {
                            navigator.clipboard.writeText(String(val));
                        }
                        var orig = refBtn.textContent;
                        refBtn.textContent = 'Copied!';
                        setTimeout(function () { refBtn.textContent = orig; }, 1200);
                    });
                    td.appendChild(refBtn);
                } else if (col.money) {
                    td.textContent = money(val);
                } else if (col.numeric) {
                    td.textContent = Number(val || 0).toLocaleString();
                } else {
                    td.textContent = val == null || val === '' ? '\u2014' : String(val);
                }
                tr.appendChild(td);
            });
            body.appendChild(tr);
        });

        pagination.innerHTML = '';
        pagination.hidden = pages <= 1;
        if (pages > 1) {
            var prev = document.createElement('button'), lbl = document.createElement('span'), next = document.createElement('button');
            prev.type = next.type = 'button';
            prev.textContent = 'Previous';
            next.textContent = 'Next';
            prev.disabled = page === 1;
            next.disabled = page === pages;
            lbl.textContent = 'Page ' + page + ' of ' + pages + ' (' + count + ' records)';
            prev.addEventListener('click', function () { uiState.page = page - 1; renderActiveTable(); });
            next.addEventListener('click', function () { uiState.page = page + 1; renderActiveTable(); });
            pagination.appendChild(prev);
            pagination.appendChild(lbl);
            pagination.appendChild(next);
        }
    }

    function updateTabCounts(cards) {
        var c = cards || {};
        var set = function (id, val) {
            var elNode = document.getElementById(id);
            if (elNode) elNode.textContent = Number(val || 0).toLocaleString();
        };
        set('tabCountRentals', c.rentals);
        set('tabCountPayments', c.payments);
        set('tabCountPerf', c.itemPerformance);
        set('tabCountLate', c.lateReturns);
        set('tabCountDisputes', c.disputes);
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
            option.textContent = formatEnumLabel(value);
            select.appendChild(option);
        });
        select.value = options.indexOf(current) >= 0 ? current : '';
    }

    function updateCampusOptions(options) {
        if (!input.campus) return;
        var current = input.campus.value;
        input.campus.innerHTML = '';
        var all = document.createElement('option');
        all.value = '';
        all.textContent = 'All Campuses';
        input.campus.appendChild(all);
        (options || []).forEach(function (c) {
            var opt = document.createElement('option');
            opt.value = c;
            opt.textContent = c;
            input.campus.appendChild(opt);
        });
        input.campus.value = (options || []).indexOf(current) >= 0 ? current : '';
    }

    function showRelevantCharts() {
        var selected = (input.status.value || '').trim().toUpperCase();
        var relevant = statusReportDomains[selected] || [];
        document.querySelectorAll('.admin-chart-card[data-status-domains]').forEach(function (card) {
            var domains = card.getAttribute('data-status-domains').split(/\s+/);
            card.hidden = selected !== '' && !domains.some(function (domain) { return relevant.indexOf(domain) >= 0; });
        });
    }

    function exportReportCsv() {
        if (!lastData || !lastData.rows) return;
        var rows = getActiveTabRows();
        var meta = tabMeta[uiState.activeTab] || tabMeta.rentals;
        var header = meta.columns.map(function (c) { return '"' + c.label + '"'; }).join(',');
        var lines = [header];
        rows.forEach(function (r) {
            lines.push(meta.columns.map(function (c) {
                return '"' + String(r[c.key] == null ? '' : r[c.key]).replace(/"/g, '""') + '"';
            }).join(','));
        });
        var blob = new Blob([lines.join('\r\n')], { type: 'text/csv;charset=utf-8;' });
        var url = URL.createObjectURL(blob);
        var a = document.createElement('a');
        a.href = url;
        a.download = 'unishare-' + uiState.activeTab + '-' + new Date().toISOString().slice(0, 10) + '.csv';
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        URL.revokeObjectURL(url);
    }

    function load() {
        var error = document.getElementById('reportError');
        error.hidden = true;
        if (input.from.value && input.to.value && input.from.value > input.to.value) {
            error.textContent = 'The start date must be on or before the end date.';
            error.hidden = false;
            return;
        }
        var query = new URLSearchParams({
            from: input.from.value,
            to: input.to.value,
            campus: input.campus ? input.campus.value : '',
            status: input.status.value,
            period: input.period.value
        });
        var currentRequest = ++requestNumber;
        uiState.page = 1;
        chartIds.forEach(function (id) {
            var node = document.getElementById(id);
            if (node) node.textContent = 'Loading\u2026';
        });
        fetch(root.getAttribute('data-url') + '?' + query.toString(), { credentials: 'same-origin', headers: { Accept: 'application/json' } })
            .then(function (r) {
                if (!r.ok) throw new Error('Analytics could not be loaded. Check the database connection and retry.');
                return r.json();
            }).then(function (data) {
                if (currentRequest !== requestNumber) return;
                lastData = data;
                updateStatusOptions(data.statusOptions || []);
                updateCampusOptions(data.campusOptions || []);
                showRelevantCharts();
                renderKpis(data);
                updateTabCounts(data.cards);
                renderActiveTable();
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
            });
    }

    function localDateIso(date) {
        var year = date.getFullYear(), month = date.getMonth() + 1, day = date.getDate();
        return year + '-' + (month < 10 ? '0' + month : month) + '-' + (day < 10 ? '0' + day : day);
    }

    document.querySelectorAll('[data-ara-preset]').forEach(function (btn) {
        btn.addEventListener('click', function () {
            document.querySelectorAll('[data-ara-preset]').forEach(function (b) { b.classList.remove('is-active'); });
            btn.classList.add('is-active');
            var key = btn.getAttribute('data-ara-preset'), now = new Date();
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

    document.querySelectorAll('[data-cat-mode]').forEach(function (btn) {
        btn.addEventListener('click', function () {
            document.querySelectorAll('[data-cat-mode]').forEach(function (b) { b.classList.remove('is-active'); });
            btn.classList.add('is-active');
            uiState.categoryMode = btn.getAttribute('data-cat-mode');
            if (lastData) renderCategoryChart(lastData);
        });
    });

    document.querySelectorAll('[data-lb-sort]').forEach(function (btn) {
        btn.addEventListener('click', function () {
            document.querySelectorAll('[data-lb-sort]').forEach(function (b) { b.classList.remove('is-active'); });
            btn.classList.add('is-active');
            uiState.leaderboardSort = btn.getAttribute('data-lb-sort');
            if (lastData) renderTopItemsLeaderboard(lastData);
        });
    });

    document.querySelectorAll('[data-ara-tab]').forEach(function (tabBtn) {
        tabBtn.addEventListener('click', function () {
            document.querySelectorAll('[data-ara-tab]').forEach(function (b) {
                b.classList.remove('is-active');
                b.setAttribute('aria-selected', 'false');
            });
            tabBtn.classList.add('is-active');
            tabBtn.setAttribute('aria-selected', 'true');
            uiState.activeTab = tabBtn.getAttribute('data-ara-tab');
            uiState.chipStatus = '';
            uiState.sortCol = '';
            uiState.page = 1;
            renderActiveTable();
        });
    });

    var searchEl = document.getElementById('araTableSearch');
    if (searchEl) {
        searchEl.addEventListener('input', function () {
            uiState.search = searchEl.value || '';
            uiState.page = 1;
            renderActiveTable();
        });
    }

    var exportBtn = document.getElementById('araExportCsvBtn');
    if (exportBtn) exportBtn.addEventListener('click', exportReportCsv);
    var printBtn = document.getElementById('araPrintBtn');
    if (printBtn) printBtn.addEventListener('click', function () { window.print(); });

    if (!input.from.value) input.from.value = root.getAttribute('data-default-from') || '';
    if (!input.to.value) input.to.value = root.getAttribute('data-default-to') || '';
    [input.from, input.to, input.period, input.campus].forEach(function (control) {
        if (control) control.addEventListener('change', load);
    });
    if (input.status) input.status.addEventListener('change', function () { showRelevantCharts(); load(); });

    showRelevantCharts();
    load();
}());

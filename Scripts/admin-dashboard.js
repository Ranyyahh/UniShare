(function () {
    'use strict';

    var root = document.getElementById('adExecutiveDashboard');
    if (!root) return;

    var endpoints = {
        analytics: root.getAttribute('data-analytics-url'),
        listings: root.getAttribute('data-listings-url'),
        students: root.getAttribute('data-students-url'),
        listingsPage: root.getAttribute('data-listings-page'),
        studentsPage: root.getAttribute('data-students-page')
    };

    var serverBookings = {
        pending: Number(root.getAttribute('data-bk-pending') || 0),
        ongoing: Number(root.getAttribute('data-bk-ongoing') || 0),
        completed: Number(root.getAttribute('data-bk-completed') || 0),
        overdue: Number(root.getAttribute('data-bk-overdue') || 0),
        cancelled: Number(root.getAttribute('data-bk-cancelled') || 0),
        accepted: Number(root.getAttribute('data-bk-accepted') || 0)
    };

    var state = {
        range: '30d',
        barMode: 'category',
        donutMode: 'rentals',
        leaderboardTab: 'items',
        feedTab: 'moderation',
        analyticsData: null,
        listingsData: [],
        studentsData: []
    };

    var barChartInstance = null;
    var donutChartInstance = null;

    function phpMoney(value) {
        return new Intl.NumberFormat('en-PH', {
            style: 'currency',
            currency: 'PHP',
            minimumFractionDigits: 2,
            maximumFractionDigits: 2
        }).format(Number(value || 0));
    }

    function escapeHtml(text) {
        var div = document.createElement('div');
        div.textContent = text == null ? '' : String(text);
        return div.innerHTML;
    }

    function dateRangeIso(rangeKey) {
        var now = new Date();
        var to = localDateIso(now);
        if (rangeKey === 'all') return { from: '', to: '' };
        var days = rangeKey === '7d' ? 6 : (rangeKey === '90d' ? 89 : (rangeKey === '1y' ? 364 : 29));
        var start = new Date(now.getFullYear(), now.getMonth(), now.getDate() - days);
        return { from: localDateIso(start), to: to };
    }

    function localDateIso(date) {
        var year = date.getFullYear();
        var month = date.getMonth() + 1;
        var day = date.getDate();
        if (month < 10) month = '0' + month;
        if (day < 10) day = '0' + day;
        return year + '-' + month + '-' + day;
    }

    function destroyChart(instance) {
        if (instance && typeof instance.destroy === 'function') {
            instance.destroy();
        }
        return null;
    }

    function showEmpty(container, title, subtitle) {
        container.innerHTML =
            '<div class="ad-chart-empty">' +
            '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M3 3v18h18"/><path d="M7 15l4-4 4 3 5-6"/></svg>' +
            '<strong>' + escapeHtml(title) + '</strong>' +
            '<span>' + escapeHtml(subtitle) + '</span>' +
            '</div>';
    }

    function updateRevenueKpi(analytics) {
        var volEl = document.getElementById('adGrossVolumeValue');
        var metaEl = document.getElementById('adGrossVolumeMeta');
        if (!volEl || !metaEl) return;

        var rentals = (analytics && analytics.rows && analytics.rows.rentals) || [];
        var payments = (analytics && analytics.rows && analytics.rows.payments) || [];

        var totalRevenue = 0;
        var countedTx = 0;

        if (payments.length) {
            payments.forEach(function (p) {
                var st = String(p.status || '').toUpperCase();
                if (st === 'PAID' || st === 'COMPLETED' || st === 'SETTLED') {
                    totalRevenue += Number(p.amount || 0);
                    countedTx += 1;
                }
            });
        }

        if (totalRevenue === 0 && rentals.length) {
            rentals.forEach(function (r) {
                var st = String(r.status || '').toUpperCase();
                if (st === 'COMPLETED' || st === 'RETURNED' || st === 'ONGOING' || st === 'PAID') {
                    totalRevenue += Number(r.amount || 0);
                    countedTx += 1;
                }
            });
        }

        if (totalRevenue === 0 && analytics && analytics.rows && analytics.rows.itemPerformance) {
            analytics.rows.itemPerformance.forEach(function (item) {
                totalRevenue += Number(item.revenue || 0);
            });
            countedTx = rentals.length || Number((analytics.cards && analytics.cards.rentals) || 0);
        }

        volEl.textContent = phpMoney(totalRevenue);
        metaEl.innerHTML =
            '<span class="ad-badge-pill ad-badge-pill--emerald">' + countedTx.toLocaleString() + ' tx</span>' +
            '<span>Selected period volume</span>';
    }

    function computeCategorySeries() {
        var analytics = state.analyticsData;
        var rentals = (analytics && analytics.rows && analytics.rows.rentals) || [];
        var listingsByName = {};
        state.listingsData.forEach(function (l) {
            if (l && l.name) listingsByName[String(l.name).toLowerCase()] = l.category || 'Others';
        });

        var grouped = {};
        rentals.forEach(function (r) {
            var cat = r.category || listingsByName[String(r.item || '').toLowerCase()] || 'Campus Gear';
            if (!grouped[cat]) grouped[cat] = { label: cat, rentals: 0, revenue: 0 };
            grouped[cat].rentals += 1;
            grouped[cat].revenue += Number(r.amount || 0);
        });

        var list = Object.keys(grouped).map(function (k) { return grouped[k]; });
        if (!list.length && state.listingsData.length) {
            state.listingsData.forEach(function (l) {
                var cat = l.category || 'Others';
                if (!grouped[cat]) grouped[cat] = { label: cat, rentals: 0, revenue: 0 };
                grouped[cat].rentals += 1;
            });
            list = Object.keys(grouped).map(function (k) { return grouped[k]; });
        }

        list.sort(function (a, b) { return (b.revenue - a.revenue) || (b.rentals - a.rentals); });
        return list.slice(0, 6);
    }

    function computeTimelineSeries() {
        var analytics = state.analyticsData;
        var rows = (analytics && analytics.rentalsByDate) || [];
        return rows.slice(-10).map(function (r) {
            return { label: r.label, rentals: Number(r.count || 0), revenue: 0 };
        });
    }

    function renderBarChart() {
        var stage = document.getElementById('adBarChartStage');
        var sub = document.getElementById('adBarChartSub');
        if (!stage) return;

        barChartInstance = destroyChart(barChartInstance);
        var series = state.barMode === 'category' ? computeCategorySeries() : computeTimelineSeries();
        if (sub) {
            sub.textContent = state.barMode === 'category'
                ? 'Rental volume & gross PHP revenue grouped by marketplace category'
                : 'Transaction count trend across the selected timeframe';
        }

        if (!series.length) {
            showEmpty(stage, 'No activity recorded for this range', 'Try expanding the timeframe switcher above to 90D, 1Y, or All Time.');
            return;
        }

        stage.innerHTML = '<canvas id="adBarCanvas"></canvas>';
        var canvas = document.getElementById('adBarCanvas');

        if (typeof window.Chart !== 'function') {
            showEmpty(stage, 'Chart library unavailable offline', 'Records available: ' + series.length + ' groups.');
            return;
        }

        var hasRevenue = state.barMode === 'category' && series.some(function (s) { return s.revenue > 0; });
        var datasets = [{
            label: 'Rentals',
            data: series.map(function (s) { return s.rentals; }),
            backgroundColor: '#3B82F6',
            hoverBackgroundColor: '#60A5FA',
            borderRadius: 6,
            borderSkipped: false,
            maxBarThickness: 34,
            yAxisID: 'y'
        }];

        if (hasRevenue) {
            datasets.push({
                label: 'Revenue (PHP)',
                data: series.map(function (s) { return Math.round(s.revenue); }),
                backgroundColor: '#10B981',
                hoverBackgroundColor: '#34D399',
                borderRadius: 6,
                borderSkipped: false,
                maxBarThickness: 34,
                yAxisID: 'y1'
            });
        }

        barChartInstance = new window.Chart(canvas.getContext('2d'), {
            type: 'bar',
            data: {
                labels: series.map(function (s) { return s.label; }),
                datasets: datasets
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                interaction: { mode: 'index', intersect: false },
                plugins: {
                    legend: {
                        display: true,
                        position: 'top',
                        align: 'end',
                        labels: {
                            color: '#CBD5E1',
                            boxWidth: 10,
                            boxHeight: 10,
                            usePointStyle: true,
                            pointStyle: 'circle',
                            font: { family: 'Inter, Segoe UI, sans-serif', size: 12, weight: '600' }
                        }
                    },
                    tooltip: {
                        backgroundColor: '#0B1120',
                        borderColor: '#334155',
                        borderWidth: 1,
                        titleColor: '#F8FAFC',
                        bodyColor: '#CBD5E1',
                        padding: 10,
                        cornerRadius: 10,
                        callbacks: {
                            label: function (ctx) {
                                if (ctx.dataset.yAxisID === 'y1') {
                                    return ' ' + ctx.dataset.label + ': ' + phpMoney(ctx.parsed.y);
                                }
                                return ' ' + ctx.dataset.label + ': ' + ctx.parsed.y.toLocaleString();
                            }
                        }
                    }
                },
                scales: {
                    x: {
                        grid: { display: false },
                        border: { display: false },
                        ticks: { color: '#94A3B8', font: { size: 11 } }
                    },
                    y: {
                        beginAtZero: true,
                        position: 'left',
                        border: { display: false, dash: [4, 4] },
                        grid: { color: 'rgba(148, 163, 184, 0.12)', drawTicks: false },
                        ticks: { precision: 0, color: '#94A3B8', font: { size: 11 } }
                    },
                    y1: {
                        display: hasRevenue,
                        beginAtZero: true,
                        position: 'right',
                        border: { display: false },
                        grid: { display: false },
                        ticks: {
                            color: '#94A3B8',
                            font: { size: 11 },
                            callback: function (v) { return 'PHP ' + Number(v).toLocaleString(); }
                        }
                    }
                }
            }
        });
    }

    function renderDonutChart() {
        var stage = document.getElementById('adDonutStage');
        var legendEl = document.getElementById('adDonutLegend');
        if (!stage || !legendEl) return;

        donutChartInstance = destroyChart(donutChartInstance);

        var items;
        var centerLabel;
        if (state.donutMode === 'listings') {
            var ls = (state.analyticsData && state.analyticsData.listingStatuses) || { approved: 0, pending: 0, rejected: 0 };
            items = [
                { label: 'Approved', value: Number(ls.approved || 0), color: '#10B981' },
                { label: 'Pending Review', value: Number(ls.pending || 0), color: '#F59E0B' },
                { label: 'Rejected', value: Number(ls.rejected || 0), color: '#F43F5E' }
            ];
            centerLabel = 'Listings';
        } else {
            var bookingCounts = {};
            var bookingStatuses = state.analyticsData && state.analyticsData.bookingStatuses;
            var hasRangeBookingStatuses = Array.isArray(bookingStatuses);
            if (hasRangeBookingStatuses) {
                bookingStatuses.forEach(function (entry) {
                    bookingCounts[String(entry.status || '').toLowerCase()] = Number(entry.count || 0);
                });
            }
            items = [
                { label: 'Completed', value: hasRangeBookingStatuses ? Number(bookingCounts.completed || 0) : serverBookings.completed, color: '#10B981' },
                { label: 'Ongoing / Active', value: hasRangeBookingStatuses ? Number(bookingCounts['ongoing / active'] || 0) : serverBookings.ongoing + serverBookings.accepted, color: '#06B6D4' },
                { label: 'Pending', value: hasRangeBookingStatuses ? Number(bookingCounts.pending || 0) : serverBookings.pending, color: '#F59E0B' },
                { label: 'Overdue / Cancelled', value: hasRangeBookingStatuses ? Number(bookingCounts['overdue / cancelled'] || 0) : serverBookings.overdue + serverBookings.cancelled, color: '#F43F5E' }
            ];
            centerLabel = 'Bookings';
        }

        var total = items.reduce(function (sum, item) { return sum + item.value; }, 0);
        if (!total) {
            showEmpty(stage, 'No status records yet', 'Distribution appears automatically once bookings or listings are recorded.');
            legendEl.innerHTML = '';
            return;
        }

        stage.innerHTML =
            '<canvas id="adDonutCanvas"></canvas>' +
            '<div class="ad-donut-center"><strong>' + total.toLocaleString() + '</strong><span>' + escapeHtml(centerLabel) + '</span></div>';

        legendEl.innerHTML = items.map(function (item) {
            var pct = Math.round((item.value / total) * 100);
            return '<div class="ad-legend-item">' +
                '<span class="ad-legend-item__left"><span class="ad-legend-item__dot" style="background:' + item.color + '"></span>' + escapeHtml(item.label) + '</span>' +
                '<span class="ad-legend-item__val">' + item.value.toLocaleString() + ' (' + pct + '%)</span>' +
                '</div>';
        }).join('');

        var canvas = document.getElementById('adDonutCanvas');
        if (typeof window.Chart !== 'function') return;

        donutChartInstance = new window.Chart(canvas.getContext('2d'), {
            type: 'doughnut',
            data: {
                labels: items.map(function (i) { return i.label; }),
                datasets: [{
                    data: items.map(function (i) { return i.value; }),
                    backgroundColor: items.map(function (i) { return i.color; }),
                    borderColor: '#151E32',
                    borderWidth: 3,
                    hoverOffset: 5
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                cutout: '70%',
                plugins: {
                    legend: { display: false },
                    tooltip: {
                        backgroundColor: '#0B1120',
                        borderColor: '#334155',
                        borderWidth: 1,
                        titleColor: '#F8FAFC',
                        bodyColor: '#CBD5E1',
                        padding: 10,
                        cornerRadius: 10,
                        callbacks: {
                            label: function (ctx) {
                                var val = Number(ctx.parsed || 0);
                                var pct = Math.round((val / total) * 100);
                                return ' ' + ctx.label + ': ' + val.toLocaleString() + ' (' + pct + '%)';
                            }
                        }
                    }
                }
            }
        });
    }

    function renderLeaderboard() {
        var container = document.getElementById('adLeaderboardList');
        if (!container) return;

        var analytics = state.analyticsData;
        var listingsMap = {};
        state.listingsData.forEach(function (l) {
            if (l && l.name) listingsMap[String(l.name).toLowerCase()] = l;
        });

        if (state.leaderboardTab === 'items') {
            var perf = (analytics && analytics.rows && analytics.rows.itemPerformance) || [];
            var sorted = perf.slice().sort(function (a, b) {
                return (Number(b.bookings || 0) - Number(a.bookings || 0)) || (Number(b.revenue || 0) - Number(a.revenue || 0));
            }).slice(0, 5);

            if (!sorted.length) {
                showEmpty(container, 'No rental leaderboards yet', 'Top rented campus items appear here as bookings accumulate.');
                return;
            }

            container.innerHTML = sorted.map(function (item, idx) {
                var listing = listingsMap[String(item.item || '').toLowerCase()] || {};
                var thumb = listing.imageUrl
                    ? '<img src="' + escapeHtml(listing.imageUrl) + '" alt="' + escapeHtml(item.item) + '" />'
                    : escapeHtml((item.item || '?').charAt(0).toUpperCase());
                var cat = listing.category || 'Campus Item';
                return '<div class="ad-list-item">' +
                    '<div class="ad-list-item__left">' +
                    '<span class="ad-rank-badge ' + (idx === 0 ? 'ad-rank-badge--top' : '') + '">#' + (idx + 1) + '</span>' +
                    '<div class="ad-thumb">' + thumb + '</div>' +
                    '<div class="ad-list-item__meta">' +
                    '<p class="ad-list-item__title">' + escapeHtml(item.item || 'Unnamed Item') + '</p>' +
                    '<p class="ad-list-item__sub">' + escapeHtml(cat) + (listing.owner ? ' · ' + escapeHtml(listing.owner) : '') + '</p>' +
                    '</div></div>' +
                    '<div class="ad-list-item__right">' +
                    '<span class="ad-list-item__metric">' + phpMoney(item.revenue || 0) + '</span>' +
                    '<span class="ad-list-item__hint">' + Number(item.bookings || 0).toLocaleString() + ' rentals (' + Number(item.completed || 0).toLocaleString() + ' done)</span>' +
                    '</div></div>';
            }).join('');
        } else {
            var rentals = (analytics && analytics.rows && analytics.rows.rentals) || [];
            var byOwner = {};
            rentals.forEach(function (r) {
                var ownerName = r.owner || (listingsMap[String(r.item || '').toLowerCase()] || {}).owner || 'QCU Student';
                if (!byOwner[ownerName]) byOwner[ownerName] = { name: ownerName, rentals: 0, revenue: 0 };
                byOwner[ownerName].rentals += 1;
                byOwner[ownerName].revenue += Number(r.amount || 0);
            });
            var owners = Object.keys(byOwner).map(function (k) { return byOwner[k]; }).sort(function (a, b) {
                return (b.revenue - a.revenue) || (b.rentals - a.rentals);
            }).slice(0, 5);

            if (!owners.length) {
                showEmpty(container, 'No lender activity yet', 'Top campus lenders appear once rental transactions are recorded.');
                return;
            }

            container.innerHTML = owners.map(function (o, idx) {
                var initials = (o.name || 'QS').split(/\s+/).slice(0, 2).map(function (p) { return p.charAt(0).toUpperCase(); }).join('');
                return '<div class="ad-list-item">' +
                    '<div class="ad-list-item__left">' +
                    '<span class="ad-rank-badge ' + (idx === 0 ? 'ad-rank-badge--top' : '') + '">#' + (idx + 1) + '</span>' +
                    '<div class="ad-thumb">' + escapeHtml(initials) + '</div>' +
                    '<div class="ad-list-item__meta">' +
                    '<p class="ad-list-item__title">' + escapeHtml(o.name) + '</p>' +
                    '<p class="ad-list-item__sub">Verified Campus Lender</p>' +
                    '</div></div>' +
                    '<div class="ad-list-item__right">' +
                    '<span class="ad-list-item__metric">' + phpMoney(o.revenue) + '</span>' +
                    '<span class="ad-list-item__hint">' + o.rentals.toLocaleString() + ' rentals fulfilled</span>' +
                    '</div></div>';
            }).join('');
        }
    }

    function renderModerationFeed() {
        var modBox = document.getElementById('adModerationQueueList');
        var auditBox = document.getElementById('adAuditFeedList');
        if (!modBox || !auditBox) return;

        var showMod = state.feedTab === 'moderation';
        modBox.hidden = !showMod;
        auditBox.hidden = showMod;

        if (!showMod) return;

        var pendingListings = state.listingsData.filter(function (l) {
            return String(l.status || '').toUpperCase() === 'PENDING';
        }).slice(0, 3);

        var pendingStudents = (state.studentsData || []).slice(0, 3);

        var html = '';
        pendingListings.forEach(function (l) {
            var thumb = l.imageUrl
                ? '<img src="' + escapeHtml(l.imageUrl) + '" alt="' + escapeHtml(l.name) + '" />'
                : escapeHtml((l.name || 'I').charAt(0).toUpperCase());
            html += '<div class="ad-list-item">' +
                '<div class="ad-list-item__left">' +
                '<div class="ad-thumb">' + thumb + '</div>' +
                '<div class="ad-list-item__meta">' +
                '<p class="ad-list-item__title">' + escapeHtml(l.name || 'Pending Listing') + '</p>' +
                '<p class="ad-list-item__sub">' + escapeHtml(l.category || 'Item') + ' · ₱' + Number(l.price || 0).toFixed(2) + '/hr · ' + escapeHtml(l.owner || 'Owner') + '</p>' +
                '</div></div>' +
                '<a class="ad-queue-btn" href="' + escapeHtml(endpoints.listingsPage) + '">Review Item</a>' +
                '</div>';
        });

        pendingStudents.forEach(function (s) {
            var name = s.fullName || s.name || s.email || 'Student Account';
            html += '<div class="ad-list-item">' +
                '<div class="ad-list-item__left">' +
                '<div class="ad-thumb">' + escapeHtml(name.charAt(0).toUpperCase()) + '</div>' +
                '<div class="ad-list-item__meta">' +
                '<p class="ad-list-item__title">' + escapeHtml(name) + '</p>' +
                '<p class="ad-list-item__sub">Student Verification · ' + escapeHtml(s.studentNumber || s.email || 'Pending ID check') + '</p>' +
                '</div></div>' +
                '<a class="ad-queue-btn" href="' + escapeHtml(endpoints.studentsPage) + '">Verify Student</a>' +
                '</div>';
        });

        if (!html) {
            showEmpty(modBox, 'All moderation queues are clear', 'No pending item approvals or student verification applications require review.');
            return;
        }

        modBox.innerHTML = html;
    }

    function loadDashboardData() {
        var range = dateRangeIso(state.range);
        var analyticsUrl = endpoints.analytics + '?reportType=all&period=monthly' +
            (range.from ? '&from=' + encodeURIComponent(range.from) : '') +
            (range.to ? '&to=' + encodeURIComponent(range.to) : '');

        var analyticsReq = endpoints.analytics
            ? fetch(analyticsUrl, { credentials: 'same-origin', headers: { Accept: 'application/json' } }).then(function (r) { return r.ok ? r.json() : null; }).catch(function () { return null; })
            : Promise.resolve(null);

        var listingsReq = endpoints.listings
            ? fetch(endpoints.listings, { credentials: 'same-origin', headers: { Accept: 'application/json' } }).then(function (r) { return r.ok ? r.json() : null; }).catch(function () { return null; })
            : Promise.resolve(null);

        var studentsReq = endpoints.students
            ? fetch(endpoints.students + '?status=PENDING&page=1&pageSize=5', { credentials: 'same-origin', headers: { Accept: 'application/json' } }).then(function (r) { return r.ok ? r.json() : null; }).catch(function () { return null; })
            : Promise.resolve(null);

        Promise.all([analyticsReq, listingsReq, studentsReq]).then(function (results) {
            state.analyticsData = results[0];
            state.listingsData = (results[1] && results[1].data) || [];
            state.studentsData = (results[2] && results[2].data) || [];

            updateRevenueKpi(state.analyticsData);
            renderBarChart();
            renderDonutChart();
            renderLeaderboard();
            renderModerationFeed();
        });
    }

    root.addEventListener('click', function (e) {
        var rangeBtn = e.target.closest('[data-ad-range]');
        if (rangeBtn) {
            state.range = rangeBtn.getAttribute('data-ad-range');
            root.querySelectorAll('[data-ad-range]').forEach(function (b) {
                b.classList.toggle('is-active', b === rangeBtn);
            });
            loadDashboardData();
            return;
        }

        var barBtn = e.target.closest('[data-ad-bar-mode]');
        if (barBtn) {
            state.barMode = barBtn.getAttribute('data-ad-bar-mode');
            root.querySelectorAll('[data-ad-bar-mode]').forEach(function (b) {
                b.classList.toggle('is-active', b === barBtn);
            });
            renderBarChart();
            return;
        }

        var donutBtn = e.target.closest('[data-ad-donut-mode]');
        if (donutBtn) {
            state.donutMode = donutBtn.getAttribute('data-ad-donut-mode');
            root.querySelectorAll('[data-ad-donut-mode]').forEach(function (b) {
                b.classList.toggle('is-active', b === donutBtn);
            });
            renderDonutChart();
            return;
        }

        var lbBtn = e.target.closest('[data-ad-lb-tab]');
        if (lbBtn) {
            state.leaderboardTab = lbBtn.getAttribute('data-ad-lb-tab');
            root.querySelectorAll('[data-ad-lb-tab]').forEach(function (b) {
                b.classList.toggle('is-active', b === lbBtn);
            });
            renderLeaderboard();
            return;
        }

        var feedBtn = e.target.closest('[data-ad-feed-tab]');
        if (feedBtn) {
            state.feedTab = feedBtn.getAttribute('data-ad-feed-tab');
            root.querySelectorAll('[data-ad-feed-tab]').forEach(function (b) {
                b.classList.toggle('is-active', b === feedBtn);
            });
            renderModerationFeed();
            return;
        }

        var dismissBtn = e.target.closest('[data-ad-dismiss-alert]');
        if (dismissBtn) {
            var strip = document.getElementById('adUrgentBanner');
            if (strip) strip.hidden = true;
            return;
        }

        if (e.target.closest('#adRefreshBtn')) {
            loadDashboardData();
        }
    });

    loadDashboardData();
}());

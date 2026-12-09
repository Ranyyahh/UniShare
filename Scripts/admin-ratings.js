(function () {
    'use strict';

    var root = document.getElementById('rrPageRoot');
    if (!root) return;

    var searchInput = document.getElementById('rrSearchInput');
    var ratingSelect = document.getElementById('rrRatingFilter');
    var resetBtn = document.getElementById('rrResetBtn');
    var recordCount = document.getElementById('rrRecordCount');
    var noMatchRow = document.getElementById('rrNoMatchesRow');

    var modal = document.getElementById('rrModModal');
    var modalId = document.getElementById('rrModId');
    var modalDecision = document.getElementById('rrModDecision');
    var modalTitle = document.getElementById('rrModTitle');
    var modalSub = document.getElementById('rrModSub');
    var modalQuote = document.getElementById('rrModQuote');
    var modalNotes = document.getElementById('rrModNotes');
    var modalSubmitBtn = document.getElementById('rrModSubmitBtn');

    var activeTab = root.getAttribute('data-initial-tab') || 'all';
    var pager = window.UniShareAdminPagination
        ? window.UniShareAdminPagination.create({
            footer: document.getElementById('rrPaginationFooter'),
            noun: { singular: 'review', plural: 'reviews' },
            pageSize: 8
        })
        : null;

    function syncTabs(tabKey) {
        activeTab = (tabKey || 'all').toLowerCase();
        root.querySelectorAll('[data-rr-tab]').forEach(function (t) {
            t.classList.toggle('is-active', (t.getAttribute('data-rr-tab') || 'all').toLowerCase() === activeTab);
        });
    }

    function applyFilters(resetPage) {
        if (resetPage !== false && pager) pager.resetPage();
        var q = (searchInput ? searchInput.value : '').trim().toLowerCase();
        var starFilter = (ratingSelect ? ratingSelect.value : '').trim();
        var rows = Array.prototype.slice.call(root.querySelectorAll('tr.rr-row'));
        var matched = [];

        rows.forEach(function (row) {
            var st = (row.getAttribute('data-status') || '').toLowerCase();
            var score = Number(row.getAttribute('data-score') || 0);
            var keywords = (row.getAttribute('data-keywords') || '').toLowerCase();

            var tabMatch = activeTab === 'all' || st === activeTab;
            var starMatch = true;
            if (starFilter === '5') starMatch = score === 5;
            else if (starFilter === '4') starMatch = score === 4;
            else if (starFilter === '3') starMatch = score === 3;
            else if (starFilter === '1-2') starMatch = score >= 1 && score <= 2;

            var qMatch = !q || keywords.indexOf(q) !== -1;

            if (tabMatch && starMatch && qMatch) {
                matched.push(row);
            }
        });

        var visible = matched.length;
        if (pager) {
            pager.apply(rows, matched);
        } else {
            rows.forEach(function (row) {
                row.style.display = matched.indexOf(row) !== -1 ? '' : 'none';
            });
        }

        if (noMatchRow) noMatchRow.style.display = (rows.length > 0 && visible === 0) ? '' : 'none';
        if (recordCount) recordCount.textContent = visible + (visible === 1 ? ' Review' : ' Reviews');
    }

    function openModerationModal(row, decision) {
        if (!modal || !row) return;

        var id = row.getAttribute('data-id') || '';
        var item = row.getAttribute('data-item') || 'Rental Item';
        var reviewer = row.getAttribute('data-reviewer') || 'Student';
        var comment = row.getAttribute('data-comment') || 'No written comment provided.';
        var reportReason = row.getAttribute('data-report-reason') || '';

        if (modalId) modalId.value = id;
        if (modalDecision) modalDecision.value = decision;
        if (modalNotes) modalNotes.value = '';

        if (modalQuote) {
            modalQuote.textContent = '"' + comment + '"' + (reportReason ? '  (Report reason: ' + reportReason + ')' : '');
        }

        if (decision === 'HIDE') {
            if (modalTitle) modalTitle.textContent = 'Hide Policy-Violating Review';
            if (modalSub) modalSub.textContent = 'Review on ' + item + ' by ' + reviewer + ' will be hidden from public listings.';
            if (modalSubmitBtn) {
                modalSubmitBtn.textContent = 'Confirm Hide Review';
                modalSubmitBtn.className = 'rr-btn rr-btn--hide';
            }
        } else if (decision === 'DISMISS') {
            if (modalTitle) modalTitle.textContent = 'Dismiss Student Report';
            if (modalSub) modalSub.textContent = 'Clear the report flag and keep the review on ' + item + ' visible.';
            if (modalSubmitBtn) {
                modalSubmitBtn.textContent = 'Confirm Dismiss Report';
                modalSubmitBtn.className = 'rr-btn';
            }
        } else {
            if (modalTitle) modalTitle.textContent = 'Restore Hidden Review';
            if (modalSub) modalSub.textContent = 'Restore this review on ' + item + ' back to visible public status.';
            if (modalSubmitBtn) {
                modalSubmitBtn.textContent = 'Confirm Restore';
                modalSubmitBtn.className = 'rr-btn rr-btn--restore';
            }
        }

        modal.showModal();
    }

    root.addEventListener('click', function (e) {
        var tab = e.target.closest('[data-rr-tab]');
        if (tab) {
            if (tab.tagName === 'A' && root.getAttribute('data-server-filtered') === 'true') {
                return;
            }
            e.preventDefault();
            syncTabs(tab.getAttribute('data-rr-tab'));
            applyFilters();
            return;
        }

        var kpi = e.target.closest('[data-rr-kpi-filter]');
        if (kpi) {
            syncTabs(kpi.getAttribute('data-rr-kpi-filter'));
            applyFilters();
            return;
        }

        var modBtn = e.target.closest('[data-rr-moderate]');
        if (modBtn) {
            var row = modBtn.closest('tr.rr-row');
            var decision = modBtn.getAttribute('data-rr-moderate') || 'HIDE';
            openModerationModal(row, decision);
        }
    });

    if (modal) {
        modal.querySelectorAll('[data-rr-close]').forEach(function (btn) {
            btn.addEventListener('click', function () { modal.close(); });
        });
        modal.addEventListener('click', function (e) {
            if (e.target === modal) modal.close();
        });
    }

    if (searchInput) searchInput.addEventListener('input', applyFilters);
    if (ratingSelect) ratingSelect.addEventListener('change', applyFilters);
    if (resetBtn) {
        resetBtn.addEventListener('click', function () {
            if (searchInput) searchInput.value = '';
            if (ratingSelect) ratingSelect.value = '';
            syncTabs('all');
            applyFilters();
        });
    }

    syncTabs(activeTab);
    applyFilters();
}());

(function () {
    'use strict';

    var root = document.getElementById('rrPageRoot');
    if (!root) return;

    var searchInput = document.getElementById('rrSearchInput');
    var ratingSelect = document.getElementById('rrRatingFilter');
    var resetBtn = document.getElementById('rrResetBtn');
    var recordCount = document.getElementById('rrRecordCount');
    var noMatchRow = document.getElementById('rrNoMatchesRow');

    var viewModal = document.getElementById('rrViewModal');
    var viewStatusPill = document.getElementById('rrViewStatusPill');
    var viewItem = document.getElementById('rrViewItem');
    var viewBooking = document.getElementById('rrViewBooking');
    var viewReviewer = document.getElementById('rrViewReviewer');
    var viewReviewerAvatar = document.getElementById('rrViewReviewerAvatar');
    var viewReviewerRole = document.getElementById('rrViewReviewerRole');
    var viewReviewee = document.getElementById('rrViewReviewee');
    var viewRevieweeAvatar = document.getElementById('rrViewRevieweeAvatar');
    var viewRevieweeRole = document.getElementById('rrViewRevieweeRole');
    var viewItemRating = document.getElementById('rrViewItemRating');
    var viewOwnerRating = document.getElementById('rrViewOwnerRating');
    var viewDate = document.getElementById('rrViewDate');
    var viewComment = document.getElementById('rrViewComment');
    var viewReportWrap = document.getElementById('rrViewReportWrap');
    var viewReportReason = document.getElementById('rrViewReportReason');
    var viewDismissForm = document.getElementById('rrViewDismissForm');
    var viewDismissId = document.getElementById('rrViewDismissId');

    function initialsFor(name) {
        var clean = (name || '').trim();
        if (!clean) return 'ST';
        var parts = clean.split(/\s+/);
        if (parts.length === 1) return parts[0].substring(0, 2).toUpperCase();
        return (parts[0].charAt(0) + parts[parts.length - 1].charAt(0)).toUpperCase();
    }

    function renderStarRating(el, rawValue) {
        if (!el) return;
        var num = Number(rawValue);
        if (!rawValue || isNaN(num) || num <= 0) {
            el.innerHTML = '<span class="rr-na-pill">N/A</span>';
            return;
        }
        var starsHtml = '<span class="rr-stars" aria-label="' + num + ' out of 5 stars">';
        for (var s = 1; s <= 5; s++) {
            var cls = s > num ? 'rr-star-muted' : '';
            starsHtml += '<svg width="14" height="14" viewBox="0 0 24 24" fill="currentColor" class="' + cls + '"><polygon points="12 2 15.09 8.26 22 9.27 17 14.14 18.18 21.02 12 17.77 5.82 21.02 7 14.14 2 9.27 8.91 8.26 12 2" /></svg>';
        }
        starsHtml += '</span><span class="rr-rating-score">' + num.toFixed(1) + ' / 5</span>';
        el.innerHTML = starsHtml;
    }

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

        var viewBtn = e.target.closest('[data-rr-view]');
        if (viewBtn && viewModal) {
            var row = viewBtn.closest('tr.rr-row');
            if (!row) return;

            var id = row.getAttribute('data-id') || '';
            var status = (row.getAttribute('data-status') || 'visible').toLowerCase();
            var reviewerName = row.getAttribute('data-reviewer') || 'Student';
            var revieweeName = row.getAttribute('data-reviewee') || 'Student';
            var itemRating = row.getAttribute('data-item-rating') || '';
            var ownerRating = row.getAttribute('data-owner-rating') || '';
            var comment = row.getAttribute('data-comment') || '';
            var reportReason = row.getAttribute('data-report-reason') || '';

            if (viewStatusPill) {
                if (status === 'reported') {
                    viewStatusPill.textContent = 'Flagged for Review';
                    viewStatusPill.className = 'rr-pill rr-pill--reported';
                } else {
                    viewStatusPill.textContent = 'Public Record';
                    viewStatusPill.className = 'rr-pill rr-pill--public';
                }
            }

            if (viewItem) viewItem.textContent = row.getAttribute('data-item') || 'Rental Item';
            if (viewBooking) viewBooking.textContent = row.getAttribute('data-booking') || '—';
            if (viewReviewer) viewReviewer.textContent = reviewerName;
            if (viewReviewerAvatar) viewReviewerAvatar.textContent = initialsFor(reviewerName);
            if (viewReviewerRole) viewReviewerRole.textContent = row.getAttribute('data-reviewer-role') || 'Borrower';
            if (viewReviewee) viewReviewee.textContent = revieweeName;
            if (viewRevieweeAvatar) viewRevieweeAvatar.textContent = initialsFor(revieweeName);
            if (viewRevieweeRole) viewRevieweeRole.textContent = row.getAttribute('data-reviewee-role') || 'Lender';
            renderStarRating(viewItemRating, itemRating);
            renderStarRating(viewOwnerRating, ownerRating);
            if (viewDate) viewDate.textContent = row.getAttribute('data-date') || '—';

            if (viewComment) {
                var hasComment = !!comment.trim();
                viewComment.textContent = hasComment ? comment : 'No written comment provided.';
                viewComment.classList.toggle('rr-modal-quote--empty', !hasComment);
            }

            if (viewReportWrap && viewReportReason) {
                if (reportReason.trim()) {
                    viewReportReason.textContent = reportReason;
                    viewReportWrap.style.display = '';
                } else {
                    viewReportReason.textContent = '';
                    viewReportWrap.style.display = 'none';
                }
            }

            if (viewDismissForm && viewDismissId) {
                if (status === 'reported' && id) {
                    viewDismissId.value = id;
                    viewDismissForm.style.display = '';
                } else {
                    viewDismissId.value = '';
                    viewDismissForm.style.display = 'none';
                }
            }

            viewModal.showModal();
        }
    });

    if (viewModal) {
        viewModal.querySelectorAll('[data-rr-view-close]').forEach(function (btn) {
            btn.addEventListener('click', function () { viewModal.close(); });
        });
        viewModal.addEventListener('click', function (e) {
            if (e.target === viewModal) viewModal.close();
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

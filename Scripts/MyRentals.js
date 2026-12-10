﻿/**
 * UniShare - MyRentals JavaScript
 * Handles:
 *  - Filter Modal open/close, focus management, backdrop click, Escape key
 *  - Status checkboxes multi-select and live count updates
 *    (nothing selected = All Statuses; Reset restores All Statuses)
 *  - Apply Filters
 *  - Reopening reflection of applied filters
 *  - Real-time search with clear button
 *  - Booking Date dropdown filtering (All Time, Today, Last 7 Days, Last 30 Days, This Month)
 *  - Multi-condition combined filtering (Status + Date + Search)
 *  - Client-side pagination (Prev, Next, Page X of Y, Showing range)
 *  - Empty states (No status selected vs No search/filter match)
 *  - Refresh button (reloads the data and resets the page to its initial state)
 *  - Rental Details modal (view only; close button, backdrop click, Escape)
 *  - Pending flow: Rental Request Details -> Accept Request / Confirm Decline?
 *  - Ongoing modal with live countdown and progress bar (timer stops when it closes)
 *  - Overdue modal (live overdue time + late fee), Returned modal, Report a Dispute
 *    (category, description, max 2 evidence images)
 *  - Accepted modal (two-party handover verification), Declined / Disputed / Completed modals
 *  - Shared confirmation step for Mark as Returned / Mark as Completed / Mark as Resolved
 *  Frontend / mock behaviour only: records change in the page, nothing is saved.
 */

(function () {
    'use strict';

    // Application state
    // The eight rental statuses, in the order they appear in the Filter modal. They are independent:
    // Overdue is not Ongoing, Returned is not Completed, Disputed is neither Returned nor Completed.
    // All eight applied = "All Statuses": every record is shown.
    var ALL_STATUSES = ['Pending', 'Accepted', 'Declined', 'Ongoing', 'Overdue', 'Returned', 'Disputed', 'Completed'];
    var DEFAULT_STATUSES = ALL_STATUSES.slice();
    var MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
    var PAGE_SIZE = 6;
    var REFERENCE_TODAY = new Date();
    var MAX_DISPUTE_IMAGES = 2;
    var MAX_IMAGE_BYTES = 5 * 1024 * 1024; // 5 MB per image

    var state = {
        appliedStatuses: DEFAULT_STATUSES.slice(),
        appliedDate: 'All Time',
        appliedSearch: '',
        currentPage: 1,
        allRentals: []
    };

    // DOM Elements cache
    var elements = {
        tableBody: document.getElementById('myRentalsTableBody'),
        emptyState: document.getElementById('myRentalsEmptyState'),
        emptyStateTitle: document.getElementById('emptyStateTitle'),
        emptyStateText: document.getElementById('emptyStateText'),
        pagination: document.getElementById('myRentalsPagination'),
        paginationStart: document.getElementById('paginationStart'),
        paginationEnd: document.getElementById('paginationEnd'),
        paginationTotal: document.getElementById('paginationTotal'),
        paginationPageLabel: document.getElementById('paginationPageLabel'),
        btnPaginationPrev: document.getElementById('btnPaginationPrev'),
        btnPaginationNext: document.getElementById('btnPaginationNext'),
        searchInput: document.getElementById('myRentalsSearchInput'),
        searchClear: document.getElementById('myRentalsSearchClear'),
        dateFilter: document.getElementById('myRentalsDateFilter'),
        btnOpenFilterModal: document.getElementById('btnOpenFilterModal'),
        activeFilterBadge: document.getElementById('activeFilterBadge'),
        filterModal: document.getElementById('myRentalsFilterModal'),
        btnCloseFilterModal: document.getElementById('btnCloseFilterModal'),
        btnFilterReset: document.getElementById('btnFilterReset'),
        btnFilterApply: document.getElementById('btnFilterApply'),
        statusSelectedCount: document.getElementById('statusSelectedCount'),
        statusCheckboxes: document.querySelectorAll('.status-filter-checkbox'),
        selectAllStatuses: document.getElementById('chkSelectAllStatuses'),
        btnEmptyResetFilters: document.getElementById('btnEmptyResetFilters'),
        btnEmptyClearAll: document.getElementById('btnEmptyClearAll'),
        rawDataEl: document.getElementById('myRentalsRawData'),
        btnRefresh: document.getElementById('btnRefreshRentals'),
        detailsModal: document.getElementById('myRentalsDetailsModal'),
        btnCloseDetailsModal: document.getElementById('btnCloseDetailsModal'),
        btnDetailsClose: document.getElementById('btnDetailsClose'),

        // Pending / Accept / Decline / Ongoing modals
        pendingModal: document.getElementById('modalPendingDetails'),
        btnClosePendingDetails: document.getElementById('btnClosePendingDetails'),
        btnPendingDecline: document.getElementById('btnPendingDecline'),
        btnPendingAccept: document.getElementById('btnPendingAccept'),
        acceptModal: document.getElementById('modalAcceptConfirm'),
        btnAcceptCancel: document.getElementById('btnAcceptCancel'),
        btnAcceptConfirm: document.getElementById('btnAcceptConfirm'),
        declineModal: document.getElementById('modalDeclineConfirm'),
        btnCloseDeclineModal: document.getElementById('btnCloseDeclineModal'),
        btnDeclineCancel: document.getElementById('btnDeclineCancel'),
        btnDeclineConfirm: document.getElementById('btnDeclineConfirm'),
        declineReasonError: document.getElementById('declineReasonError'),
        declineExplanation: document.getElementById('declineExplanationText'),
        ongoingModal: document.getElementById('modalOngoing'),
        btnCloseOngoingModal: document.getElementById('btnCloseOngoingModal'),
        btnOngoingClose: document.getElementById('btnOngoingClose'),
        btnOngoingReportOverdue: document.getElementById('btnOngoingReportOverdue'),
        btnOngoingConfirmReturn: document.getElementById('btnOngoingConfirmReturn'),

        // Overdue / Return / Dispute modals
        overdueModal: document.getElementById('modalOverdue'),
        btnCloseOverdueModal: document.getElementById('btnCloseOverdueModal'),
        btnOverdueClose: document.getElementById('btnOverdueClose'),
        btnOverdueReportOverdue: document.getElementById('btnOverdueReportOverdue'),
        btnOverdueProceedReturn: document.getElementById('btnOverdueProceedReturn'),
        returnModal: document.getElementById('modalReturn'),
        btnCloseReturnModal: document.getElementById('btnCloseReturnModal'),
        btnReturnClose: document.getElementById('btnReturnClose'),
        btnReturnReportDispute: document.getElementById('btnReturnReportDispute'),
        btnReturnConfirm: document.getElementById('btnReturnConfirm'),
        ownerReturnConditionPanel: document.getElementById('ownerReturnConditionPanel'),
        ownerReturnCondition: document.getElementById('ownerReturnCondition'),
        ownerReturnConditionNotes: document.getElementById('ownerReturnConditionNotes'),
        ownerReturnConditionStatus: document.getElementById('ownerReturnConditionStatus'),
        btnOwnerConfirmReturnedCondition: document.getElementById('btnOwnerConfirmReturnedCondition'),
        borrowerReturnWaiting: document.getElementById('borrowerReturnWaiting'),
        disputeModal: document.getElementById('modalDispute'),
        btnCloseDisputeModal: document.getElementById('btnCloseDisputeModal'),
        btnDisputeCancel: document.getElementById('btnDisputeCancel'),
        btnDisputeSubmit: document.getElementById('btnDisputeSubmit'),
        disputeCategories: document.getElementById('disputeCategories'),
        disputeCategoryError: document.getElementById('disputeCategoryError'),
        disputeDescription: document.getElementById('disputeDescriptionText'),
        disputeDescError: document.getElementById('disputeDescError'),
        disputeImageInput: document.getElementById('disputeImageInput'),
        disputeImagePreviews: document.getElementById('disputeImagePreviews'),
        disputeImageCount: document.getElementById('disputeImageCount'),
        disputeImageError: document.getElementById('disputeImageError'),
        btnDisputeUpload: document.getElementById('btnDisputeUpload'),
        disputeUploadTitle: document.getElementById('disputeUploadTitle'),
        disputeUploadSub: document.getElementById('disputeUploadSub'),

        // Accepted / Declined / Disputed / Completed modals and the shared confirmation step
        acceptedModal: document.getElementById('modalAccepted'),
        rateBorrowerModal: document.getElementById('modalRateBorrower'),
        btnCloseAcceptedModal: document.getElementById('btnCloseAcceptedModal'),
        btnAcceptedCancelRental: document.getElementById('btnAcceptedCancelRental'),
        btnAcceptedReportNoShow: document.getElementById('btnAcceptedReportNoShow'),
        acceptedNoShowNotice: document.getElementById('acceptedNoShowNotice'),
        btnAcceptedConfirmHandover: document.getElementById('btnAcceptedConfirmHandover'),
        noShowModal: document.getElementById('modalNoShow'),
        btnCloseNoShowModal: document.getElementById('btnCloseNoShowModal'),
        btnNoShowCancel: document.getElementById('btnNoShowCancel'),
        btnNoShowSubmit: document.getElementById('btnNoShowSubmit'),
        noShowReasonText: document.getElementById('noShowReasonText'),
        noShowReasonError: document.getElementById('noShowReasonError'),
        declinedModal: document.getElementById('modalDeclined'),
        btnCloseDeclinedModal: document.getElementById('btnCloseDeclinedModal'),
        btnDeclinedClose: document.getElementById('btnDeclinedClose'),
        disputedModal: document.getElementById('modalDisputed'),
        btnCloseDisputedModal: document.getElementById('btnCloseDisputedModal'),
        btnDisputedClose: document.getElementById('btnDisputedClose'),
        btnDisputedResolve: document.getElementById('btnDisputedResolve'),
        completedModal: document.getElementById('modalCompleted'),
        btnCloseCompletedModal: document.getElementById('btnCloseCompletedModal'),
        btnCompletedClose: document.getElementById('btnCompletedClose'),
        statusConfirmModal: document.getElementById('modalStatusConfirm'),
        btnStatusConfirmCancel: document.getElementById('btnStatusConfirmCancel'),
        btnStatusConfirmOk: document.getElementById('btnStatusConfirmOk')
    };

    var detailsTrigger = null; // the View Details button that opened the details modal
    var isRefreshing = false;
    var detailsTimer = null;
    var activeDetailRental = null;
    var historyModal = document.getElementById('myRentalsHistoryModal');

    // The rental currently open in the status modals (Pending / Accept / Decline / Ongoing /
    // Overdue / Return / Dispute).
    //  returnTo:    modal to go back to when a confirmation (Accept / Decline) is cancelled
    //  returnFocus: control that opened the confirmation, so focus can go back to it
    var flow = { rental: null, trigger: null, returnTo: null, returnFocus: null };
    var countdownTimer = null;
    var overdueTimer = null;
    var thumbPlaceholders = {};
    var disputeImages = []; // { file, url } for the evidence images chosen in the Dispute modal

    // -------------------------------------------------------------------------
    // Initialization
    // -------------------------------------------------------------------------
    function init() {
        loadData();
        bindEvents();
        syncModalCheckboxes(state.appliedStatuses);
        updateModalCount();
        updateFilterBadge();
        updateSummaryCards();
        applyAllFiltersAndPaginate();
    }

    function loadData() {
        if (elements.rawDataEl && elements.rawDataEl.textContent) {
            try {
                state.allRentals = JSON.parse(elements.rawDataEl.textContent.trim());
            } catch (err) {
                console.error('UniShare MyRentals: could not parse raw data', err);
                state.allRentals = parseFromDom();
            }
        } else {
            state.allRentals = parseFromDom();
        }
    }

    function initialsOf(name) {
        var parts = String(name || '').replace(/^\s+|\s+$/g, '').split(/\s+/);
        if (!parts[0]) return '';
        return (parts[0].charAt(0) + (parts.length > 1 ? parts[parts.length - 1].charAt(0) : '')).toUpperCase();
    }

    function getCurrentUserId() {
        var pageEl = document.querySelector('.my-rentals-page');
        return pageEl ? String(pageEl.getAttribute('data-current-user-id') || '').replace(/^\s+|\s+$/g, '') : '';
    }

    function isLenderRole(rental) {
        if (!rental) return true;
        var currentUserId = getCurrentUserId();
        var ownerId = String(rental.OwnerId || '').replace(/^\s+|\s+$/g, '');
        var borrowerId = String(rental.BorrowerId || '').replace(/^\s+|\s+$/g, '');
        if (currentUserId) {
            if (borrowerId && currentUserId === borrowerId && (!ownerId || currentUserId !== ownerId)) {
                return false;
            }
            if (ownerId && currentUserId === ownerId && (!borrowerId || currentUserId !== borrowerId)) {
                return true;
            }
        }
        if (typeof rental.CanManageRequest === 'boolean') {
            return rental.CanManageRequest;
        }
        return true;
    }

    function resolveCounterparty(rental) {
        var lenderView = isLenderRole(rental);
        if (lenderView) {
            var borrowerName = (rental && rental.BorrowerName) || '';
            return {
                isLenderView: true,
                role: 'Borrower',
                id: (rental && rental.BorrowerId) || '',
                name: borrowerName,
                initials: (rental && rental.BorrowerInitials) || initialsOf(borrowerName),
                program: (rental && rental.BorrowerProgram) || '',
                chatLabel: 'Message Borrower'
            };
        }
        var ownerName = (rental && rental.OwnerName) || '';
        return {
            isLenderView: false,
            role: 'Owner',
            id: (rental && rental.OwnerId) || '',
            name: ownerName,
            initials: (rental && rental.OwnerInitials) || initialsOf(ownerName),
            program: (rental && rental.OwnerProgram) || '',
            chatLabel: 'Message Owner'
        };
    }

    function parseFromDom() {
        var rows = document.querySelectorAll('.my-rentals-row');
        var list = [];
        for (var i = 0; i < rows.length; i++) {
            var row = rows[i];
            list.push({
                RequestId: row.getAttribute('data-request-id') || '',
                ItemName: row.getAttribute('data-item') || '',
                BorrowerName: row.getAttribute('data-borrower') || '',
                BorrowerInitials: initialsOf(row.getAttribute('data-borrower') || ''),
                BorrowerProgram: (row.querySelector('.borrower-program') || {}).textContent || '',
                RequestDate: row.getAttribute('data-request-date') || '',
                RequestDateFormatted: (row.querySelector('.request-date-text') || {}).textContent || '',
                HandoverScheduleFormatted: (row.querySelector('.schedule-text') || {}).textContent || '',
                HandoverDate: row.getAttribute('data-date') || '',
                Duration: row.getAttribute('data-duration') || '',
                RentalFee: parseFloat(row.getAttribute('data-fee') || '0'),
                RentalFeeFormatted: (row.querySelector('.fee-text') || {}).textContent || '',
                Status: row.getAttribute('data-status') || '',
                Category: (row.querySelector('.item-category') || {}).textContent || ''
            });
        }
        return list;
    }

    // -------------------------------------------------------------------------
    // Filter Modal Logic
    // -------------------------------------------------------------------------
    function openFilterModal() {
        // Sync draft checkboxes with current applied statuses
        syncModalCheckboxes(state.appliedStatuses);
        updateModalCount();

        elements.filterModal.classList.add('is-open');
        elements.btnOpenFilterModal.setAttribute('aria-expanded', 'true');

        // Focus first checkbox
        if (elements.statusCheckboxes.length > 0) {
            elements.statusCheckboxes[0].focus();
        }
    }

    function isModalOpen(modalEl) {
        return !!modalEl && modalEl.classList.contains('is-open');
    }

    function hideFilterModal() {
        elements.filterModal.classList.remove('is-open');
        elements.btnOpenFilterModal.setAttribute('aria-expanded', 'false');
    }

    function closeFilterModal() {
        // Close without applying draft changes
        hideFilterModal();
        elements.btnOpenFilterModal.focus();
    }

    function syncModalCheckboxes(statusesToSelect) {
        for (var i = 0; i < elements.statusCheckboxes.length; i++) {
            var cb = elements.statusCheckboxes[i];
            cb.checked = statusesToSelect.indexOf(cb.value) !== -1;
        }
    }

    function getModalCheckedStatuses() {
        var checked = [];
        for (var i = 0; i < elements.statusCheckboxes.length; i++) {
            if (elements.statusCheckboxes[i].checked) {
                checked.push(elements.statusCheckboxes[i].value);
            }
        }
        return checked;
    }

    // Select All mirrors the individual boxes: ticked when all eight are, "mixed" when only some are
    function syncSelectAll() {
        var count = getModalCheckedStatuses().length;
        if (elements.selectAllStatuses) {
            elements.selectAllStatuses.checked = count === elements.statusCheckboxes.length;
            elements.selectAllStatuses.indeterminate = count > 0 && count < elements.statusCheckboxes.length;
        }
    }

    function updateModalCount() {
        syncSelectAll();
        var count = getModalCheckedStatuses().length;
        if (elements.statusSelectedCount) {
            var label = count + ' selected';
            if (count === ALL_STATUSES.length) {
                label = 'All statuses';
            } else if (count === 0) {
                label = 'None selected (shows all)';
            }
            elements.statusSelectedCount.textContent = label;
        }
    }

    function resetModalCheckboxes() {
        // Reset unticks every status. With nothing selected there is no status restriction,
        // so all rental records stay visible.
        syncModalCheckboxes([]);
        updateModalCount();
        state.appliedStatuses = [];
        updateFilterBadge();
        state.currentPage = 1;
        applyAllFiltersAndPaginate();
    }

    // Ticking boxes only changes the draft; nothing is filtered until Apply Filters is clicked.
    // Applying with nothing ticked means no status restriction (all records stay visible).
    function applyModalFilters() {
        state.appliedStatuses = getModalCheckedStatuses();
        updateFilterBadge();
        closeFilterModal();
        state.currentPage = 1;
        applyAllFiltersAndPaginate();
    }

    // The badge shows how many statuses are applied once the filter is narrowed.
    // It is hidden in the default All Statuses state.
    function updateFilterBadge() {
        if (elements.activeFilterBadge) {
            var n = state.appliedStatuses.length;
            elements.activeFilterBadge.textContent = n;
            elements.activeFilterBadge.style.display = (n > 0 && n < ALL_STATUSES.length) ? '' : 'none';
        }
    }

    // -------------------------------------------------------------------------
    // Multi-Filter Matching Logic
    // -------------------------------------------------------------------------
    function matchesStatus(item) {
        // Each status is matched on its own (no status stands in for another).
        if (state.appliedStatuses.length === 0) {
            return true;
        }
        return state.appliedStatuses.indexOf(item.Status) !== -1;
    }

    function matchesDate(item) {
        if (state.appliedDate === 'All Time') {
            return true;
        }

        var itemDate = parseItemDate(item.RequestDate);
        if (!itemDate) {
            return false;
        }

        // Compare calendar days (not timestamps) so a record dated later today still counts as "0 days ago"
        var ref = REFERENCE_TODAY;
        var diffDays = Math.round((startOfDay(ref).getTime() - startOfDay(itemDate).getTime()) / (1000 * 60 * 60 * 24));

        if (state.appliedDate === 'Today') {
            return isSameDay(itemDate, ref);
        }

        if (state.appliedDate === 'Last 7 Days') {
            return diffDays >= 0 && diffDays < 7;
        }

        if (state.appliedDate === 'Last 30 Days') {
            return diffDays >= 0 && diffDays < 30;
        }

        if (state.appliedDate === 'This Month') {
            return itemDate.getFullYear() === ref.getFullYear() &&
                itemDate.getMonth() === ref.getMonth();
        }

        return true;
    }

    // Parses "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss" (treated as local time) and values with a
    // "Z" / "+08:00" offset. Done by hand because ES5 engines disagree on date-only / offset-less strings.
    function parseIsoDate(val) {
        if (!val) return null;
        if (val instanceof Date) return val;

        var dotNetDate = /^\/Date\((-?\d+)(?:[+-]\d{4})?\)\/$/.exec(String(val));
        if (dotNetDate) return new Date(parseInt(dotNetDate[1], 10));

        var m = /^(\d{4})-(\d{2})-(\d{2})(?:[T ](\d{2}):(\d{2})(?::(\d{2}))?(?:\.\d+)?)?(Z|[+-]\d{2}:?\d{2})?$/.exec(String(val));
        if (!m) {
            var fallback = new Date(val);
            return isNaN(fallback.getTime()) ? null : fallback;
        }

        var y = parseInt(m[1], 10), mo = parseInt(m[2], 10) - 1, d = parseInt(m[3], 10);
        var h = parseInt(m[4] || '0', 10), mi = parseInt(m[5] || '0', 10), sec = parseInt(m[6] || '0', 10);

        if (m[7]) {
            var utc = Date.UTC(y, mo, d, h, mi, sec);
            if (m[7] !== 'Z') {
                var sign = m[7].charAt(0) === '-' ? -1 : 1;
                var digits = m[7].replace(/[^0-9]/g, '');
                var offsetMinutes = sign * (parseInt(digits.substr(0, 2), 10) * 60 + parseInt(digits.substr(2, 2), 10));
                utc -= offsetMinutes * 60000;
            }
            return new Date(utc);
        }

        return new Date(y, mo, d, h, mi, sec);
    }

    function getActualStartDate(rental) {
        return rental ? (parseIsoDate(rental.HandoverAt) || parseIsoDate(rental.HandoverDate)) : null;
    }

    function getExpectedReturnDate(rental) {
        if (!rental) return null;
        var explicitEnd = parseIsoDate(rental.ExpectedReturnAt) || parseIsoDate(rental.ExpectedReturnDate);
        if (explicitEnd) return explicitEnd;
        var actualStart = parseIsoDate(rental.HandoverAt);
        return actualStart ? new Date(actualStart.getTime() + durationMs(rental.DurationHours)) : null;
    }

    function formatDateTimeLocal(d) {
        return d ? formatDateOnly(d) + ' \u00b7 ' + formatTimeOfDay(d) : '';
    }

    function parseItemDate(dateVal) {
        return parseIsoDate(dateVal);
    }

    function startOfDay(d) {
        return new Date(d.getFullYear(), d.getMonth(), d.getDate());
    }

    function isSameDay(d1, d2) {
        return d1.getFullYear() === d2.getFullYear() &&
            d1.getMonth() === d2.getMonth() &&
            d1.getDate() === d2.getDate();
    }

    function matchesSearch(item) {
        if (!state.appliedSearch) {
            return true;
        }

        var q = state.appliedSearch.toLowerCase();
        var haystacks = [
            item.RequestId || '',
            item.ItemName || '',
            item.BorrowerName || '',
            item.BorrowerProgram || '',
            item.RequestDateFormatted || '',
            item.Duration || '',
            item.RentalFeeFormatted || '',
            String(item.RentalFee || ''),
            item.Status || '',
            item.Category || ''
        ];

        for (var i = 0; i < haystacks.length; i++) {
            if (haystacks[i].toLowerCase().indexOf(q) !== -1) {
                return true;
            }
        }

        return false;
    }

    function getFilteredRentals() {
        return state.allRentals.filter(function (item) {
            return matchesStatus(item) && matchesDate(item) && matchesSearch(item);
        });
    }

    // -------------------------------------------------------------------------
    // Render and Pagination
    // -------------------------------------------------------------------------
    function applyAllFiltersAndPaginate() {
        var filtered = getFilteredRentals();
        var totalFiltered = filtered.length;

        if (totalFiltered === 0) {
            renderEmptyState();
            return;
        }

        // Hide empty state and show table body
        elements.emptyState.style.display = 'none';
        elements.tableBody.style.display = '';
        elements.pagination.style.display = 'flex';

        // Calculate pages
        var totalPages = Math.ceil(totalFiltered / PAGE_SIZE) || 1;
        if (state.currentPage > totalPages) {
            state.currentPage = totalPages;
        }
        if (state.currentPage < 1) {
            state.currentPage = 1;
        }

        var startIdx = (state.currentPage - 1) * PAGE_SIZE;
        var endIdx = Math.min(startIdx + PAGE_SIZE, totalFiltered);
        var pageItems = filtered.slice(startIdx, endIdx);

        renderRows(pageItems);

        // Update pagination UI
        elements.paginationStart.textContent = startIdx + 1;
        elements.paginationEnd.textContent = endIdx;
        elements.paginationTotal.textContent = totalFiltered;
        elements.paginationPageLabel.textContent = 'Page ' + state.currentPage + ' of ' + totalPages;

        elements.btnPaginationPrev.disabled = state.currentPage <= 1;
        elements.btnPaginationNext.disabled = state.currentPage >= totalPages;
    }

    function renderEmptyState() {
        elements.tableBody.style.display = 'none';
        elements.pagination.style.display = 'none';
        elements.emptyState.style.display = 'block';

        elements.emptyStateTitle.textContent = 'No rentals found';
        elements.emptyStateText.textContent = 'No rental records matched your active filters. Try adjusting your search query, status selection, or booking date.';
    }

    function renderRows(items) {
        var html = '';
        for (var i = 0; i < items.length; i++) {
            var item = items[i];
            var statusClass = 'status-' + (item.Status || '').toLowerCase();

            html += '<tr class="my-rentals-row" data-request-id="' + esc(item.RequestId) + '">' +
                '<td class="td-request-id"><span class="request-id-badge">' + esc(item.RequestId) + '</span></td>' +
                '<td class="td-item">' +
                '<div class="item-cell">' +
                '<span class="item-name">' + esc(item.ItemName) + '</span>' +
                '<span class="item-category">' + esc(item.Category) + '</span>' +
                '</div>' +
                '</td>' +
                '<td class="td-borrower">' +
                '<div class="borrower-cell">' +
                '<div class="borrower-meta">' +
                '<span class="borrower-name">' + esc(item.BorrowerName) + '</span>' +
                '<span class="borrower-program">' + esc(item.BorrowerProgram) + '</span>' +
                '</div>' +
                '</div>' +
                '</td>' +
                '<td class="td-request-date"><span class="request-date-text">' + esc(item.RequestDateFormatted) + '</span></td>' +
                '<td class="td-schedule"><span class="schedule-text">' + esc(item.HandoverScheduleFormatted) + '</span></td>' +
                '<td class="td-duration"><span class="duration-text">' + esc(item.Duration) + '</span></td>' +
                '<td class="td-fee"><span class="fee-text">' + esc(item.RentalFeeFormatted) + '</span></td>' +
                '<td class="td-status">' +
                '<span class="status-badge ' + esc(statusClass) + '">' +
                '<span class="status-dot" aria-hidden="true"></span>' +
                '<span class="status-label">' + esc(item.Status) + '</span>' +
                '</span>' +
                ((item.PaymentStatusLabel === 'Refunded' || item.PaymentStatusLabel === 'Voided')
                    ? '<span class="us-pay-pill us-pay-pill--' + item.PaymentStatusLabel.toLowerCase() + '" style="margin-left:6px;">' + esc(item.PaymentStatusLabel) + '</span>'
                    : '') +
                '</td>' +
                '<td class="td-action text-right">' +
                (item.Status === 'Accepted'
                    ? '<a class="my-rentals-btn-chat" data-open-chat="true" data-conversation-id="' + esc(item.ConversationId || '') + '" data-booking-id="' + esc(item.BookingObjectId || '') + '" data-user-id="' + esc(resolveCounterparty(item).id) + '" data-item-id="' + esc(item.ItemId || '') + '" style="text-decoration:none;margin-right:6px;display:inline-flex;align-items:center;gap:4px;padding:6px 12px;border-radius:8px;border:1px solid #334155;background:#1e293b;color:#e2e8f0;font-size:0.85rem;font-weight:600;cursor:pointer;" href="' + esc(buildChatUrl(item)) + '">Open Chat</a>'
                    : '') +
                '<button type="button" class="my-rentals-btn-view" data-request-id="' + esc(item.RequestId) + '" aria-label="View details for ' + esc(item.RequestId) + '">' +
                'View Details' +
                '</button>' +
                '</td>' +
                '</tr>';
        }
        elements.tableBody.innerHTML = html;
    }

    function esc(str) {
        if (str === null || str === undefined) return '';
        return String(str)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    // -------------------------------------------------------------------------
    // Event Listeners
    // -------------------------------------------------------------------------
    function bindEvents() {
        var historyButton = document.getElementById('btnRentalHistory');
        var historyClose = document.getElementById('btnCloseRentalHistory');
        var historyDone = document.getElementById('btnRentalHistoryDone');
        if (historyButton) historyButton.addEventListener('click', openRentalHistory);
        if (historyClose) historyClose.addEventListener('click', closeRentalHistory);
        if (historyDone) historyDone.addEventListener('click', closeRentalHistory);
        if (historyModal) historyModal.addEventListener('click', function (e) { if (e.target === historyModal) closeRentalHistory(); });
        // Modal Trigger
        elements.btnOpenFilterModal.addEventListener('click', function (e) {
            e.preventDefault();
            openFilterModal();
        });

        // Modal Close Button
        elements.btnCloseFilterModal.addEventListener('click', function (e) {
            e.preventDefault();
            closeFilterModal();
        });

        // Click outside modal dialog to dismiss without applying
        elements.filterModal.addEventListener('click', function (e) {
            if (e.target === elements.filterModal) {
                closeFilterModal();
            }
        });

        // Escape key dismisses whichever modal is open
        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape' || e.key === 'Esc' || e.keyCode === 27) {
                var openFlowModal = getOpenFlowModal();
                if (openFlowModal) {
                    dismissFlowModal(openFlowModal);
                } else if (isModalOpen(elements.detailsModal)) {
                    closeDetailsModal();
                } else if (historyModal && isModalOpen(historyModal)) {
                    closeRentalHistory();
                } else if (isModalOpen(elements.filterModal)) {
                    closeFilterModal();
                }
            }
        });

        // Live checkbox count updates
        for (var i = 0; i < elements.statusCheckboxes.length; i++) {
            elements.statusCheckboxes[i].addEventListener('change', function () {
                updateModalCount();
            });
        }

        // Select All ticks / unticks all eight statuses (draft only, applied with Apply Filters)
        if (elements.selectAllStatuses) {
            elements.selectAllStatuses.addEventListener('change', function () {
                syncModalCheckboxes(this.checked ? ALL_STATUSES : []);
                updateModalCount();
            });
        }

        // Modal Reset
        elements.btnFilterReset.addEventListener('click', function (e) {
            e.preventDefault();
            resetModalCheckboxes();
        });

        // Modal Apply
        elements.btnFilterApply.addEventListener('click', function (e) {
            e.preventDefault();
            applyModalFilters();
        });

        // Search Input
        elements.searchInput.addEventListener('input', function () {
            state.appliedSearch = this.value.trim();
            elements.searchClear.style.display = state.appliedSearch ? 'grid' : 'none';
            state.currentPage = 1;
            applyAllFiltersAndPaginate();
        });

        // Search Clear Button
        elements.searchClear.addEventListener('click', function () {
            elements.searchInput.value = '';
            state.appliedSearch = '';
            this.style.display = 'none';
            elements.searchInput.focus();
            state.currentPage = 1;
            applyAllFiltersAndPaginate();
        });

        // Booking Date Dropdown
        elements.dateFilter.addEventListener('change', function () {
            state.appliedDate = this.value;
            state.currentPage = 1;
            applyAllFiltersAndPaginate();
        });

        // Pagination Controls
        elements.btnPaginationPrev.addEventListener('click', function () {
            if (state.currentPage > 1) {
                state.currentPage--;
                applyAllFiltersAndPaginate();
                scrollToTable();
            }
        });

        elements.btnPaginationNext.addEventListener('click', function () {
            var filtered = getFilteredRentals();
            var totalPages = Math.ceil(filtered.length / PAGE_SIZE);
            if (state.currentPage < totalPages) {
                state.currentPage++;
                applyAllFiltersAndPaginate();
                scrollToTable();
            }
        });

        // Empty state quick actions
        if (elements.btnEmptyResetFilters) {
            elements.btnEmptyResetFilters.addEventListener('click', function () {
                state.appliedStatuses = DEFAULT_STATUSES.slice();
                updateFilterBadge();
                state.currentPage = 1;
                applyAllFiltersAndPaginate();
            });
        }

        if (elements.btnEmptyClearAll) {
            elements.btnEmptyClearAll.addEventListener('click', function () {
                state.appliedStatuses = DEFAULT_STATUSES.slice();
                state.appliedDate = 'All Time';
                state.appliedSearch = '';
                elements.dateFilter.value = 'All Time';
                elements.searchInput.value = '';
                elements.searchClear.style.display = 'none';
                updateFilterBadge();
                state.currentPage = 1;
                applyAllFiltersAndPaginate();
            });
        }

        // Table Action buttons delegation (rows are re-rendered, so listen on the tbody)
        elements.tableBody.addEventListener('click', function (e) {
            var btn = findAncestorWithClass(e.target, 'my-rentals-btn-view', elements.tableBody);
            if (btn) {
                e.preventDefault();
                openRentalModal(btn.getAttribute('data-request-id'), btn);
            }
        });

        bindFlowModalEvents();

        // Details modal: close button, footer Close button, click on backdrop
        elements.btnCloseDetailsModal.addEventListener('click', function (e) {
            e.preventDefault();
            closeDetailsModal();
        });

        elements.btnDetailsClose.addEventListener('click', function (e) {
            e.preventDefault();
            closeDetailsModal();
        });

        elements.detailsModal.addEventListener('click', function (e) {
            if (e.target === elements.detailsModal) {
                closeDetailsModal();
            }
        });

        // Refresh
        elements.btnRefresh.addEventListener('click', function (e) {
            e.preventDefault();
            refreshRentals();
        });
    }

    // -------------------------------------------------------------------------
    // Rental Details Modal (view only)
    // -------------------------------------------------------------------------
    function findAncestorWithClass(node, className, stopAt) {
        while (node && node !== stopAt) {
            if (node.nodeType === 1 && (' ' + node.className + ' ').indexOf(' ' + className + ' ') !== -1) {
                return node;
            }
            node = node.parentNode;
        }
        return null;
    }

    function findRentalById(requestId) {
        for (var i = 0; i < state.allRentals.length; i++) {
            if (state.allRentals[i].RequestId === requestId) {
                return state.allRentals[i];
            }
        }
        return null;
    }

    function setText(id, value) {
        var el = document.getElementById(id);
        if (el) {
            el.textContent = (value === null || value === undefined || value === '') ? '\u2014' : value;
        }
    }

    function openDetailsModal(requestId, triggerEl) {
        var rental = findRentalById(requestId);
        if (!rental) {
            return;
        }

        setText('detailsHeaderRequestId', rental.RequestId);
        setText('detailsRequestId', rental.RequestId);
        setText('detailsItemName', rental.ItemName);
        setText('detailsCategory', rental.Category);
        setText('detailsBorrowerInitials', rental.BorrowerInitials);
        setText('detailsBorrowerName', rental.BorrowerName);
        setText('detailsBorrowerProgram', rental.BorrowerProgram);
        setText('detailsRequestDate', rental.RequestDateFormatted);
        setText('detailsHandover', rental.HandoverScheduleFormatted);
        setText('detailsDuration', rental.Duration);
        setText('detailsFee', rental.RentalFeeFormatted);
        setText('detailsReplacementValue', formatPeso(rental.ReplacementValue) + ' (not collected upfront; applies only if damaged or lost)');
        setText('detailsRequestNote', rental.RequestNote || 'No note was included with the request.');
        setText('detailsStatusLabel', rental.Status);
        var ownerConfirmed = !!rental.OwnerHandoverConfirmed;
        var borrowerConfirmed = !!rental.BorrowerHandoverConfirmed;
        var ownerState = document.getElementById('detailsOwnerConfirmation');
        var borrowerState = document.getElementById('detailsBorrowerConfirmation');
        setText('detailsOwnerConfirmation', 'Owner: ' + (ownerConfirmed ? 'Confirmed' : 'Awaiting Confirmation'));
        setText('detailsBorrowerConfirmation', 'Borrower: ' + (borrowerConfirmed ? 'Confirmed' : 'Awaiting Confirmation'));
        ownerState.className = ownerConfirmed ? 'is-confirmed' : 'is-awaiting';
        borrowerState.className = borrowerConfirmed ? 'is-confirmed' : 'is-awaiting';
        activeDetailRental = rental;
        var timerField = document.getElementById('detailsTimerField');
        var actualStart = getActualStartDate(rental);
        if (timerField) timerField.hidden = !(ownerConfirmed && borrowerConfirmed && actualStart);
        updateDetailsTimer();
        if (detailsTimer) clearInterval(detailsTimer);
        if (timerField && !timerField.hidden) detailsTimer = setInterval(updateDetailsTimer, 1000);

        var badge = document.getElementById('detailsStatusBadge');
        if (badge) {
            badge.className = 'status-badge status-' + String(rental.Status || '').toLowerCase();
        }

        detailsTrigger = triggerEl || null;
        elements.detailsModal.classList.add('is-open');
        elements.btnCloseDetailsModal.focus();
    }

    function hideDetailsModal() {
        elements.detailsModal.classList.remove('is-open');
        if (detailsTimer) clearInterval(detailsTimer);
        detailsTimer = null;
    }

    function durationMs(hours) {
        var h = Number(hours);
        return h === -3 ? 3 * 60000 : (h || 1) * 3600000;
    }

    function updateDetailsTimer() {
        var el = document.getElementById('detailsTimer');
        if (!el || !activeDetailRental) return;
        var start = getActualStartDate(activeDetailRental);
        if (!start) { el.textContent = 'Timer starts after both confirmations.'; return; }
        var end = getExpectedReturnDate(activeDetailRental);
        var endMs = end ? end.getTime() : (start.getTime() + durationMs(activeDetailRental.DurationHours));
        var seconds = Math.max(0, Math.floor((endMs - Date.now()) / 1000));
        el.textContent = seconds > 0 ? 'Time remaining: ' + formatClock(seconds * 1000) : 'Rental period ended';
    }

    function openRentalHistory() {
        var content = document.getElementById('myRentalsHistoryContent');
        historyModal.classList.add('is-open');
        content.textContent = 'Loading history…';
        var root = document.querySelector('.my-rentals-page');
        fetch(root.getAttribute('data-history-url'), { credentials: 'same-origin' }).then(function (r) { if (!r.ok) throw new Error(); return r.json(); }).then(function (rows) {
            if (!rows.length) { content.innerHTML = '<p class="my-rentals-history-empty">No rental history yet.</p>'; return; }
            var table = '<div class="my-rentals-history-table-wrap"><table class="my-rentals-history-table"><thead><tr><th>Request ID</th><th>Item</th><th>Participant</th><th>Your role</th><th>Request Date</th><th>Status</th><th>Fee</th></tr></thead><tbody>';
            rows.forEach(function (r) { table += '<tr><td>' + esc(r.RequestId) + '</td><td>' + esc(r.ItemName) + '</td><td>' + esc(r.Participant) + '</td><td>' + esc(r.Role) + '</td><td>' + esc(r.RequestDateFormatted) + '</td><td>' + esc(r.Status) + '</td><td>' + esc(r.RentalFeeFormatted) + '</td></tr>'; });
            content.innerHTML = table + '</tbody></table></div>';
        }).catch(function () { content.textContent = 'History could not be loaded. Please try again.'; });
        document.getElementById('btnCloseRentalHistory').focus();
    }

    function closeRentalHistory() { if (historyModal) historyModal.classList.remove('is-open'); }

    function closeDetailsModal() {
        hideDetailsModal();
        if (detailsTrigger && document.body.contains(detailsTrigger)) {
            detailsTrigger.focus();
        }
        detailsTrigger = null;
    }

    // -------------------------------------------------------------------------
    // Pending / Accept / Decline / Ongoing modals
    // -------------------------------------------------------------------------
    // Chooses the modal for the clicked row. Every status has its own modal; the generic
    // (view only) Rental Details modal is only a fallback for an unexpected status value.
    function openRentalModal(requestId, triggerEl) {
        var rental = findRentalById(requestId);
        var status = rental ? rental.Status : '';
        if (status === 'Pending') {
            openPendingModal(rental, triggerEl);
        } else if (status === 'Accepted') {
            openAcceptedModal(rental, triggerEl);
        } else if (status === 'Declined') {
            openDeclinedModal(rental, triggerEl);
        } else if (status === 'Ongoing') {
            openOngoingModal(rental, triggerEl);
        } else if (status === 'Overdue') {
            openOverdueModal(rental, triggerEl);
        } else if (status === 'Returned') {
            openReturnModal(rental, triggerEl);
        } else if (status === 'Disputed') {
            openDisputedModal(rental, triggerEl);
        } else if (status === 'Completed') {
            openCompletedModal(rental, triggerEl);
        } else {
            openDetailsModal(requestId, triggerEl);
        }
    }

    function getFlowModals() {
        return [elements.pendingModal, elements.acceptModal, elements.declineModal, elements.ongoingModal,
        elements.overdueModal, elements.returnModal, elements.disputeModal,
        elements.acceptedModal, elements.declinedModal, elements.disputedModal, elements.completedModal,
        elements.rateBorrowerModal, elements.statusConfirmModal];
    }

    function getOpenFlowModal() {
        var list = getFlowModals();
        for (var i = 0; i < list.length; i++) {
            if (isModalOpen(list[i])) {
                return list[i];
            }
        }
        return null;
    }

    function hideFlowModals() {
        var list = getFlowModals();
        for (var i = 0; i < list.length; i++) {
            if (list[i]) {
                list[i].classList.remove('is-open');
            }
        }
        stopCountdown();
    }

    function showFlowModal(modalEl, focusEl) {
        hideFlowModals();
        modalEl.classList.add('is-open');
        if (focusEl) {
            focusEl.focus();
        }
        // Live timers only run while their modal is on screen (also when coming back to it)
        if (flow.rental) {
            if (modalEl === elements.ongoingModal) {
                startCountdown(flow.rental);
            } else if (modalEl === elements.overdueModal) {
                startOverdueTimer(flow.rental);
            }
        }
    }

    function endFlow(restoreFocus) {
        var requestId = flow.rental ? flow.rental.RequestId : null;
        hideFlowModals();
        flow.rental = null;
        flow.trigger = null;
        flow.returnTo = null;
        flow.returnFocus = null;
        if (restoreFocus && requestId) {
            focusViewButton(requestId);
        }
    }

    // Rows are re-rendered, so look the button up again instead of keeping the old element
    function focusViewButton(requestId) {
        var buttons = elements.tableBody.querySelectorAll('.my-rentals-btn-view');
        for (var i = 0; i < buttons.length; i++) {
            if (buttons[i].getAttribute('data-request-id') === requestId) {
                buttons[i].focus();
                return;
            }
        }
    }

    // Closing a confirmation (Cancel / backdrop / Escape) goes back to the previous modal;
    // closing anything else ends the flow.
    function dismissFlowModal(modalEl) {
        if (modalEl === elements.acceptModal || modalEl === elements.declineModal || modalEl === elements.disputeModal ||
            modalEl === elements.statusConfirmModal) {
            cancelConfirmation();
        } else {
            endFlow(true);
        }
    }

    function cancelConfirmation() {
        if (flow.returnTo) {
            showFlowModal(flow.returnTo, flow.returnFocus);
        } else {
            endFlow(true);
        }
    }

    function setThumb(id, url, altText) {
        var el = document.getElementById(id);
        if (!el) {
            return;
        }
        if (!thumbPlaceholders.hasOwnProperty(id)) {
            thumbPlaceholders[id] = el.innerHTML;
        }
        el.innerHTML = thumbPlaceholders[id];
        el.setAttribute('aria-hidden', 'true');
        if (url) {
            var img = document.createElement('img');
            img.alt = altText || '';
            img.src = url;
            el.innerHTML = '';
            el.appendChild(img);
            el.setAttribute('aria-hidden', 'false');
        }
    }

    // The four overview cards are counted from the records, so they always match the table.
    // Needs Attention = Overdue + Disputed. The cards are display-only (no click actions).
    function updateSummaryCards() {
        var counts = { total: state.allRentals.length, pending: 0, active: 0, overdue: 0, disputed: 0 };
        for (var i = 0; i < state.allRentals.length; i++) {
            var st = state.allRentals[i].Status;
            if (st === 'Pending') {
                counts.pending++;
            } else if (st === 'Ongoing') {
                counts.active++;
            } else if (st === 'Overdue') {
                counts.overdue++;
            } else if (st === 'Disputed') {
                counts.disputed++;
            }
        }
        setSummaryCard('total', counts.total);
        setSummaryCard('pending', counts.pending);
        setSummaryCard('active', counts.active);
        setSummaryCard('attention', counts.overdue + counts.disputed);
        var breakdown = document.getElementById('summaryAttentionBreakdown');
        if (breakdown) {
            breakdown.textContent = 'Overdue: ' + counts.overdue + ' \u00B7 Disputed: ' + counts.disputed;
        }
    }

    function setSummaryCard(key, value) {
        var el = document.querySelector('[data-summary-value="' + key + '"]');
        if (el) {
            el.textContent = String(value);
        }
    }

    // "Nov 09, 2026" and "Nov 09, 2026 • 4:30 PM", the same formats the controller produces
    function formatDateOnly(d) {
        return MONTHS[d.getMonth()] + ' ' + pad2(d.getDate()) + ', ' + d.getFullYear();
    }

    function formatDateTime(d) {
        return formatDateOnly(d) + ' \u2022 ' + formatTimeOfDay(d);
    }

    // --- Pending ---
    function openPendingModal(rental, triggerEl) {
        flow.rental = rental;
        flow.trigger = triggerEl || null;
        flow.returnTo = null;
        flow.returnFocus = null;

        setText('pendingRequestId', rental.RequestId);
        setText('pendingItemCategory', rental.Category);
        setText('pendingItemName', rental.ItemName);
        setText('pendingItemLocation', rental.ItemLocation);
        setThumb('pendingItemThumb', rental.ItemImageUrl, rental.ItemName);
        setText('pendingFeeValue', rental.RentalFeeFormatted);
        setText('pendingBorrowerInitials', rental.BorrowerInitials);
        setText('pendingBorrowerName', rental.BorrowerName);
        setText('pendingBorrowerProgram', rental.BorrowerProgram);
        renderBorrowerRepBadge(document.getElementById('pendingBorrowerRating'), rental);
        setText('pendingHandoverDate', rental.HandoverDateFormatted);
        setText('pendingHandoverTime', rental.HandoverTimeFormatted);
        setText('pendingDuration', rental.Duration);
        setText('pendingHandoverLocation', rental.HandoverLocation);
        setText('pendingReturnSchedule', rental.ExpectedReturnFormatted);
        setText('pendingFeeBreakdown', rental.RentalFeeFormatted);
        setText('pendingNote', rental.RequestNote);

        showFlowModal(elements.pendingModal, elements.btnClosePendingDetails);
    }

    // --- Accept ---
    function openAcceptModal() {
        var rental = flow.rental;
        if (!rental || rental.Status !== 'Pending') {
            return;
        }

        setText('acceptItemName', rental.ItemName);
        setText('acceptBorrower', 'Borrower: ' + rental.BorrowerName);
        setText('acceptRequestId', rental.RequestId);
        setText('acceptHandoverDate', rental.HandoverDateFormatted);
        setText('acceptHandoverTime', rental.HandoverTimeFormatted);
        setText('acceptLocation', rental.HandoverLocation);
        setText('acceptExpectedReturn', rental.ExpectedReturnFormatted);
        setText('acceptFee', rental.RentalFeeFormatted);
        setThumb('acceptItemThumb', rental.ItemImageUrl, rental.ItemName);

        flow.returnTo = elements.pendingModal;
        flow.returnFocus = elements.btnPendingAccept;
        showFlowModal(elements.acceptModal, elements.btnAcceptCancel);
    }

    function confirmAccept() {
        var rental = flow.rental;
        if (!rental || rental.Status !== 'Pending') {
            return;
        }

        elements.btnAcceptConfirm.disabled = true;
        postRentalAction('data-decide-url', rental.BookingObjectId, function (result) {
            elements.btnAcceptConfirm.disabled = false;
            if (!result || (!result.ok && !result.success)) {
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.error(result && result.message ? result.message : 'The request could not be accepted.', 'Accept Failed');
                }
                return;
            }
            rental.Status = 'Accepted';
            rental.ConversationId = result.conversationId || rental.ConversationId || '';
            endFlow(false);
            updateSummaryCards();
            applyAllFiltersAndPaginate();
            openAcceptedModal(rental, flow.trigger);
            if (window.UniShareUI && window.UniShareUI.toast && typeof window.UniShareUI.toast.success === 'function') {
                window.UniShareUI.toast.success(result.message || 'Rental request accepted.');
            }
        }, { accept: 'true' });
    }

    // --- Decline ---
    function getDeclineRadios() {
        return elements.declineModal.querySelectorAll('input[name="declineReason"]');
    }

    function resetDeclineForm() {
        var radios = getDeclineRadios();
        for (var i = 0; i < radios.length; i++) {
            radios[i].checked = false;
        }
        elements.declineExplanation.value = '';
        elements.declineReasonError.style.display = 'none';
        syncDeclineLabels();
    }

    // Mirrors the checked radio onto its label so the selected option has a clear visual state
    function syncDeclineLabels() {
        var radios = getDeclineRadios();
        for (var i = 0; i < radios.length; i++) {
            var label = radios[i].parentNode;
            if (radios[i].checked) {
                label.classList.add('is-checked');
            } else {
                label.classList.remove('is-checked');
            }
        }
    }

    function openDeclineModal() {
        var rental = flow.rental;
        if (!rental || rental.Status !== 'Pending') {
            return;
        }

        setText('declineRequestId', rental.RequestId);
        setText('declineItemName', rental.ItemName);
        setText('declineBorrower', rental.BorrowerName);
        resetDeclineForm();

        flow.returnTo = elements.pendingModal;
        flow.returnFocus = elements.btnPendingDecline;
        showFlowModal(elements.declineModal, getDeclineRadios()[0]);
    }

    function confirmDecline() {
        var rental = flow.rental;
        if (!rental || rental.Status !== 'Pending') {
            return;
        }

        var radios = getDeclineRadios();
        var chosen = null;
        for (var i = 0; i < radios.length; i++) {
            if (radios[i].checked) {
                chosen = radios[i];
                break;
            }
        }

        if (!chosen) {
            elements.declineReasonError.style.display = 'block';
            radios[0].focus();
            return;
        }

        elements.btnDeclineConfirm.disabled = true;
        postRentalAction('data-decide-url', rental.BookingObjectId, function (result) {
            elements.btnDeclineConfirm.disabled = false;
            if (!result || !result.ok) {
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.error(result && result.message ? result.message : 'The request could not be declined.', 'Decline Failed');
                }
                return;
            }
            window.location.reload();
        }, { accept: 'false', reason: chosen.value, notes: elements.declineExplanation.value.replace(/^\s+|\s+$/g, '') });
    }

    // --- Accepted: two-party handover verification ---
    function isPaymentPaid(rental) {
        var st = String((rental && rental.PaymentStatus) || '').trim().toUpperCase();
        return st === 'PAID' || st === 'CONFIRMED' || st === 'COMPLETED';
    }

    function canOwnerConfirmCash(rental) {
        if (!rental || !rental.CanManageRequest) return false;
        var st = String(rental.PaymentStatus || 'UNPAID').trim().toUpperCase();
        if (st === 'PAID' || st === 'CONFIRMED' || st === 'COMPLETED' || st === 'VOIDED' || st === 'REFUNDED' || st === 'DISPUTED') {
            return false;
        }
        return ['Accepted', 'Ongoing', 'Overdue', 'Returned'].indexOf(rental.Status) >= 0;
    }

    function syncPaymentUI(rental) {
        var paid = isPaymentPaid(rental);
        var canConfirm = canOwnerConfirmCash(rental);
        ['acceptedPaymentStatusPill', 'ongoingPaymentStatusPill', 'overduePaymentStatusPill', 'returnPaymentStatusPill'].forEach(function (pillId) {
            var pill = document.getElementById(pillId);
            if (!pill) return;
            pill.textContent = paid ? 'PAID' : 'UNPAID';
            pill.className = 'rm-payment-pill ' + (paid ? 'rm-payment-pill--paid' : 'rm-payment-pill--unpaid');
            pill.title = paid ? 'Payment confirmed' : 'Confirm cash payment before completing this rental';
        });
        ['btnAcceptedConfirmPayment', 'btnOngoingConfirmPayment', 'btnOverdueConfirmPayment', 'btnReturnConfirmPayment'].forEach(function (btnId) {
            var btn = document.getElementById(btnId);
            if (!btn) return;
            btn.hidden = !canConfirm;
            btn.disabled = !canConfirm;
        });
        var acceptedFooter = document.querySelector('#modalAccepted .rm-accepted-actions');
        if (acceptedFooter) acceptedFooter.classList.toggle('has-payment-confirmation', canConfirm);
    }

    async function confirmCashPayment(rental, triggerBtn) {
        if (!rental || !canOwnerConfirmCash(rental)) return;
        var confirmed = window.UniShareUI
            ? await window.UniShareUI.confirm({
                title: 'Confirm Cash Payment',
                message: 'Confirm that you received ' + (rental.RentalFeeFormatted || 'the rental fee') + ' in cash from ' + (rental.BorrowerName || 'the borrower') + '?',
                confirmText: 'Confirm Cash Payment',
                cancelText: 'Cancel',
                variant: 'success'
            })
            : false;
        if (!confirmed) return;

        var root = document.querySelector('.my-rentals-page');
        var url = root ? root.getAttribute('data-confirm-payment-url') : '';
        var token = document.querySelector('input[name="__RequestVerificationToken"]');
        if (!url) return;

        if (triggerBtn) {
            triggerBtn.disabled = true;
        }
        var body = new URLSearchParams();
        body.append('bookingId', rental.BookingObjectId || '');
        if (token) body.append('__RequestVerificationToken', token.value);

        fetch(url, {
            method: 'POST',
            credentials: 'same-origin',
            headers: {
                'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8',
                'X-Requested-With': 'XMLHttpRequest',
                'Accept': 'application/json'
            },
            body: body.toString()
        })
            .then(function (r) { return r.json(); })
            .then(function (res) {
                if (!res || !res.ok) {
                    if (triggerBtn) triggerBtn.disabled = false;
                    if (window.UniShareUI && window.UniShareUI.toast) {
                        window.UniShareUI.toast.error(res && res.message ? res.message : 'Could not confirm cash payment.', 'Payment Error');
                    }
                    return;
                }
                rental.PaymentStatus = 'PAID';
                rental.CanConfirmPayment = false;
                syncPaymentUI(rental);
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.success(res.message || 'Cash payment confirmed.', 'Payment Confirmed');
                }
            })
            .catch(function () {
                if (triggerBtn) triggerBtn.disabled = false;
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.error('Could not confirm cash payment. Refresh and try again.', 'Network Error');
                }
            });
    }

    function openAcceptedModal(rental, triggerEl) {
        flow.rental = rental;
        flow.trigger = triggerEl || null;
        flow.returnTo = null;
        flow.returnFocus = null;

        fillStatusModal('accepted', rental);
        var condSelect = document.getElementById('ownerHandoverCondition');
        if (condSelect) condSelect.value = '';
        renderHandoverVerification(rental);
        syncPaymentUI(rental);

        showFlowModal(elements.acceptedModal, elements.btnCloseAcceptedModal);
    }

    // One side of the verification: card state, message and the "confirmed on" / "waiting" line
    function renderVerificationParty(who, name, confirmed, confirmedAt, awaitingFoot) {
        var card = document.getElementById('accepted' + who + 'Card');
        var chip = document.getElementById('accepted' + who + 'Chip');
        var foot = document.getElementById('accepted' + who + 'Foot');
        var role = who.toLowerCase();

        setText('accepted' + who + 'CardName', name);
        setText('accepted' + who + 'Chip', confirmed ? 'Confirmed' : 'Awaiting Confirmation');
        setText('accepted' + who + 'Msg', confirmed
            ? 'The ' + role + ' has confirmed the physical handover.'
            : 'The ' + role + ' hasn\u2019t confirmed the physical handover yet.');
        setText('accepted' + who + 'Foot', confirmed
            ? 'Confirmed on ' + (confirmedAt || 'an earlier date')
            : awaitingFoot);

        card.className = 'rm-verify-card ' + (confirmed ? 'is-confirmed' : 'is-awaiting');
        chip.className = 'rm-verify-chip ' + (confirmed ? 'is-confirmed' : 'is-awaiting');
        foot.className = 'rm-verify-foot ' + (confirmed ? 'is-confirmed' : 'is-awaiting');
    }

    function syncAcceptedHandoverButtonState(rental) {
        var btn = elements.btnAcceptedConfirmHandover;
        if (!btn) return;
        var isOwner = isLenderRole(rental);
        var currentPartyDone = !!(rental && (isOwner ? rental.OwnerHandoverConfirmed : rental.BorrowerHandoverConfirmed));
        var condSelect = document.getElementById('ownerHandoverCondition');
        var warningEl = document.getElementById('ownerHandoverConditionWarning');
        var hasCondition = !isOwner || !!(condSelect && condSelect.value);
        btn.disabled = currentPartyDone || !hasCondition;
        if (warningEl) {
            warningEl.hidden = currentPartyDone || hasCondition;
            if (!warningEl.hidden) {
                warningEl.textContent = 'Select item handover condition to enable confirmation';
            }
        }
    }

    function renderHandoverVerification(rental) {
        var ownerDone = !!rental.OwnerHandoverConfirmed;
        var borrowerDone = !!rental.BorrowerHandoverConfirmed;
        var count = (ownerDone ? 1 : 0) + (borrowerDone ? 1 : 0);

        var progress = document.getElementById('acceptedVerifyProgress');
        progress.textContent = count + ' of 2 Verified';
        progress.className = 'rm-verify-progress' + (count === 1 ? ' is-partial' : '');

        var isOwner = isLenderRole(rental);
        var isBorrower = !isOwner;

        var notice = document.getElementById('acceptedHandoverNoticeText');
        if (notice) {
            notice.textContent = ownerDone && borrowerDone
                ? 'Both parties confirmed. The rental is active and its timer has started.'
                : ownerDone
                    ? (isBorrower
                        ? 'Owner confirmed. Confirm your physical handover below to start the rental.'
                        : 'Owner confirmed. Waiting for the borrower to confirm.')
                    : borrowerDone
                        ? (isBorrower
                            ? 'You confirmed. Waiting for the owner to confirm the handover.'
                            : 'Borrower confirmed. Waiting for the owner to confirm the handover.')
                        : 'The rental timer will only start after both parties confirm the physical handover in person.';
        }

        var currentPartyDone = isOwner ? ownerDone : borrowerDone;

        renderVerificationParty('Owner', rental.OwnerName, ownerDone, rental.OwnerHandoverConfirmedAt, isOwner ? 'Your confirmation required' : 'Waiting for the owner');
        renderVerificationParty('Borrower', rental.BorrowerName, borrowerDone, rental.BorrowerHandoverConfirmedAt, isOwner ? 'Waiting for the borrower' : 'Your confirmation required');

        var conditionPanel = document.getElementById('acceptedHandoverConditionPanel');
        if (conditionPanel) {
            conditionPanel.hidden = !isOwner;
        }

        // Each party can confirm only once; after that the button stays disabled (no duplicate confirmations)
        var btn = elements.btnAcceptedConfirmHandover;
        btn.innerHTML = currentPartyDone
            ? '<span aria-hidden="true">&#10003;</span><span>Handover Confirmed</span>'
            : '<span aria-hidden="true">&#10003;</span><span>Confirm Handover</span>';
        btn.title = currentPartyDone
            ? (isOwner ? 'You have already confirmed. Waiting for the borrower to confirm.' : 'You have already confirmed. Waiting for the owner to confirm.')
            : '';
        syncAcceptedHandoverButtonState(rental);
        if (typeof renderHandoverPhotoPreviews === 'function') renderHandoverPhotoPreviews();
        var cancelButton = elements.btnAcceptedCancelRental;
        cancelButton.hidden = !rental.CanManageRequest;
        cancelButton.disabled = !rental.CanManageRequest || ownerDone || borrowerDone;
        cancelButton.title = cancelButton.disabled && rental.CanManageRequest
            ? 'Cancellation is available before either party confirms the handover.' : '';

        if (elements.btnAcceptedReportNoShow) {
            elements.btnAcceptedReportNoShow.hidden = !rental.CanReportNoShow || !!rental.NoShowReported;
            elements.btnAcceptedReportNoShow.disabled = !rental.CanReportNoShow || !!rental.NoShowReported;
        }
        var acceptedAuxActions = document.getElementById('acceptedAuxActions');
        if (acceptedAuxActions) acceptedAuxActions.hidden = !rental.CanReportNoShow || !!rental.NoShowReported;
        if (elements.acceptedNoShowNotice) {
            elements.acceptedNoShowNotice.hidden = !rental.NoShowReported;
        }
        var chatBtn = document.getElementById('btnAcceptedOpenChat');
        if (chatBtn) {
            var counterparty = resolveCounterparty(rental);
            chatBtn.href = buildChatUrl(rental);
            chatBtn.setAttribute('data-conversation-id', rental.ConversationId || '');
            chatBtn.setAttribute('data-booking-id', rental.BookingObjectId || '');
            chatBtn.setAttribute('data-user-id', counterparty.id);
            chatBtn.setAttribute('data-item-id', rental.ItemId || '');
            chatBtn.textContent = counterparty.chatLabel;
        }
        renderAcceptedNoShowCounterPanel(rental);
    }

    function renderAcceptedNoShowCounterPanel(rental) {
        var box = document.getElementById('acceptedNoShowCounterContainer');
        if (!box) return;
        if (!rental || !rental.NoShowReported) {
            box.innerHTML = '';
            box.hidden = true;
            return;
        }
        box.hidden = false;
        var isRep = !!rental.IsDisputeReporter;
        var repRole = rental.DisputeReporterRole || (isRep ? 'Lender' : 'Borrower');
        var repLabel = isRep ? 'Reported by You (' + repRole + ')' : 'Reported by ' + repRole + (rental.DisputeReporterName ? ' \u00b7 ' + rental.DisputeReporterName : '');
        var html = '<div class="rm-dispute-card" style="margin-bottom:10px;">' +
            '<div style="display:flex;justify-content:space-between;align-items:center;gap:8px;margin-bottom:6px;">' +
            '<span style="font-size:12px;font-weight:700;color:#fca5a5;">No-Show Claim (' + esc(repLabel) + ')</span>' +
            (rental.DisputeSubmittedAtFormatted ? '<span style="font-size:11px;color:#94a3b8;">' + esc(rental.DisputeSubmittedAtFormatted) + '</span>' : '') +
            '</div>' +
            '<p style="margin:0;font-size:13px;color:#e2e8f0;line-height:1.45;">' + esc(rental.DisputeDescription || 'No-show report submitted.') + '</p>' +
            '</div>';

        if (rental.RespondentStatement) {
            var evHtml = (rental.RespondentEvidenceUrls || []).map(function (u, idx) {
                return '<a class="rm-dispute-thumb" href="' + esc(u) + '" target="_blank" rel="noopener"><img src="' + esc(u) + '" alt="Counter evidence ' + (idx + 1) + '" /></a>';
            }).join('');
            html += '<div class="rm-dispute-card">' +
                '<div style="display:flex;justify-content:space-between;align-items:center;gap:8px;margin-bottom:6px;">' +
                '<span style="font-size:12px;font-weight:700;color:#93c5fd;">' + (isRep ? 'Accused Party Counter-Report' : 'Your Counter-Report') + '</span>' +
                (rental.RespondentSubmittedAtFormatted ? '<span style="font-size:11px;color:#94a3b8;">Submitted ' + esc(rental.RespondentSubmittedAtFormatted) + '</span>' : '') +
                '</div>' +
                '<p style="margin:0;font-size:13px;color:#e2e8f0;line-height:1.45;">' + esc(rental.RespondentStatement) + '</p>' +
                (evHtml ? '<div class="rm-dispute-evidence" style="margin-top:8px;">' + evHtml + '</div>' : '') +
                '</div>';
            box.innerHTML = html;
            return;
        }

        if (!isRep) {
            html += '<form id="acceptedNoShowCounterForm" class="rm-dispute-card" style="display:flex;flex-direction:column;gap:10px;">' +
                '<div style="font-size:13px;font-weight:700;color:#f8fafc;">Submit Counter-Report</div>' +
                '<textarea id="acceptedNoShowCounterText" class="rm-textarea" rows="3" maxlength="1000" required placeholder="Contest the no-show claim with meetup details or chat coordination..."></textarea>' +
                '<div>' +
                '<input id="acceptedNoShowCounterPhotos" type="file" accept="image/jpeg,image/png" multiple style="font-size:12px;color:#cbd5e1;" />' +
                '<div style="font-size:11px;color:#94a3b8;margin-top:4px;">Optional: upload up to 5 chat or meetup screenshots (JPG/PNG).</div>' +
                '</div>' +
                '<div style="display:flex;justify-content:flex-end;">' +
                '<button type="submit" id="btnSubmitAcceptedNoShowCounter" class="my-rentals-btn my-rentals-btn-primary" style="padding:8px 14px;font-size:12px;">Submit Counter-Report</button>' +
                '</div>' +
                '</form>';
        }
        box.innerHTML = html;

        var form = document.getElementById('acceptedNoShowCounterForm');
        if (form) {
            form.addEventListener('submit', function (e) {
                e.preventDefault();
                var textEl = document.getElementById('acceptedNoShowCounterText');
                var fileEl = document.getElementById('acceptedNoShowCounterPhotos');
                var submitBtn = document.getElementById('btnSubmitAcceptedNoShowCounter');
                var statement = textEl ? textEl.value.trim() : '';
                if (!statement) return;
                var files = fileEl && fileEl.files ? fileEl.files : [];
                if (files.length > 5) {
                    if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.error('Upload up to 5 photos only.', 'Too Many Photos');
                    return;
                }
                var root = document.querySelector('.my-rentals-page');
                var url = root ? root.getAttribute('data-counter-url') : '';
                var token = document.querySelector('input[name="__RequestVerificationToken"]');
                var fd = new FormData();
                if (token) fd.append('__RequestVerificationToken', token.value);
                fd.append('id', rental.BookingObjectId || '');
                fd.append('statement', statement);
                for (var i = 0; i < files.length; i++) fd.append('evidenceFiles', files[i], files[i].name);

                if (submitBtn) { submitBtn.disabled = true; submitBtn.textContent = 'Submitting...'; }
                fetch(url, { method: 'POST', credentials: 'same-origin', headers: { 'X-Requested-With': 'XMLHttpRequest' }, body: fd })
                    .then(function (r) { return r.json(); })
                    .then(function (res) {
                        if (!res || !res.ok) {
                            if (submitBtn) { submitBtn.disabled = false; submitBtn.textContent = 'Submit Counter-Report'; }
                            if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.error((res && res.message) || 'Could not submit counter-report.', 'Error');
                            return;
                        }
                        rental.RespondentStatement = res.respondentStatement || statement;
                        rental.RespondentSubmittedAtFormatted = res.respondentSubmittedAtFormatted || '';
                        rental.RespondentEvidenceUrls = res.respondentEvidenceUrls || [];
                        renderAcceptedNoShowCounterPanel(rental);
                        if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.success(res.message || 'Counter-report submitted.', 'Submitted');
                    })
                    .catch(function () {
                        if (submitBtn) { submitBtn.disabled = false; submitBtn.textContent = 'Submit Counter-Report'; }
                        if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.error('Could not submit counter-report.', 'Error');
                    });
            });
        }
    }

    document.addEventListener('click', function (e) {
        var chatTrigger = e.target && e.target.closest ? e.target.closest('[data-open-chat]') : null;
        if (!chatTrigger) return;
        e.preventDefault();
        e.stopPropagation();

        var convId = chatTrigger.getAttribute('data-conversation-id') || '';
        var bookingId = chatTrigger.getAttribute('data-booking-id') || '';
        var userId = chatTrigger.getAttribute('data-user-id') || '';
        var itemId = chatTrigger.getAttribute('data-item-id') || '';
        var targetUrl = chatTrigger.getAttribute('href') || '';
        if (!targetUrl || targetUrl === '#') {
            var pageEl = document.querySelector('.my-rentals-page');
            var baseUrl = (pageEl && pageEl.getAttribute('data-messages-url')) || '/Messages';
            if (convId) {
                targetUrl = baseUrl + '?conversationId=' + encodeURIComponent(convId);
            } else {
                var params = new URLSearchParams({
                    userId: userId,
                    itemId: itemId,
                    bookingId: bookingId
                });
                targetUrl = baseUrl + '?' + params.toString();
            }
        }
        if (typeof endFlow === 'function') {
            try { endFlow(false); } catch (err) { }
        }
        window.location.href = targetUrl;
    });

    function buildChatUrl(rental) {
        var pageEl = document.querySelector('.my-rentals-page');
        var baseUrl = (pageEl && pageEl.getAttribute('data-messages-url')) || '/Messages';
        if (!rental) return baseUrl;
        if (rental.ConversationId) {
            return baseUrl + '?conversationId=' + encodeURIComponent(rental.ConversationId);
        }
        var counterparty = resolveCounterparty(rental);
        var otherUserId = counterparty.id || '';
        var params = new URLSearchParams({
            userId: otherUserId,
            itemId: rental.ItemId || '',
            bookingId: rental.BookingObjectId || ''
        });
        return baseUrl + '?' + params.toString();
    }

    function openNoShowModal() {
        var rental = flow.rental;
        if (!rental || !rental.CanReportNoShow || rental.NoShowReported || !elements.noShowModal) return;
        setText('noShowRequestId', rental.RequestId);
        setText('noShowItemCategory', rental.Category);
        setText('noShowItemName', rental.ItemName);
        setText('noShowParticipants', ownerLine(rental) + '  |  Borrower: ' + rental.BorrowerName);
        setText('noShowSchedule', 'Scheduled: ' + rental.HandoverScheduleFormatted);
        setThumb('noShowItemThumb', rental.ItemImageUrl, rental.ItemName);
        if (elements.noShowReasonText) {
            elements.noShowReasonText.value = '';
            elements.noShowReasonText.classList.remove('is-invalid');
        }
        if (elements.noShowReasonError) elements.noShowReasonError.style.display = 'none';

        flow.returnTo = elements.acceptedModal;
        flow.returnFocus = elements.btnAcceptedReportNoShow;
        showFlowModal(elements.noShowModal, elements.noShowReasonText);
    }

    function submitNoShowReport() {
        var rental = flow.rental;
        if (!rental || !rental.CanReportNoShow || !elements.noShowReasonText) return;
        var reason = (elements.noShowReasonText.value || '').trim();
        if (!reason) {
            if (elements.noShowReasonError) elements.noShowReasonError.style.display = 'block';
            elements.noShowReasonText.classList.add('is-invalid');
            elements.noShowReasonText.focus();
            return;
        }
        if (elements.noShowReasonError) elements.noShowReasonError.style.display = 'none';
        elements.noShowReasonText.classList.remove('is-invalid');

        var root = document.querySelector('.my-rentals-page');
        var token = document.querySelector('input[name="__RequestVerificationToken"]');
        var body = new URLSearchParams();
        body.append('bookingId', rental.BookingObjectId || '');
        body.append('reason', reason);
        if (token) body.append('__RequestVerificationToken', token.value);

        elements.btnNoShowSubmit.disabled = true;
        fetch(root.getAttribute('data-noshow-url'), {
            method: 'POST',
            credentials: 'same-origin',
            headers: {
                'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8',
                'X-Requested-With': 'XMLHttpRequest',
                'Accept': 'application/json'
            },
            body: body.toString()
        })
            .then(function (r) { return r.json(); })
            .then(function (result) {
                elements.btnNoShowSubmit.disabled = false;
                if (!result || !result.ok) {
                    if (window.UniShareUI && window.UniShareUI.toast) {
                        window.UniShareUI.toast.error(result && result.message ? result.message : 'The no-show report could not be submitted.', 'No-Show Report Failed');
                    }
                    return;
                }
                rental.CanReportNoShow = false;
                rental.NoShowReported = true;
                window.location.reload();
            })
            .catch(function () {
                elements.btnNoShowSubmit.disabled = false;
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.error('The no-show report could not be saved. Refresh and try again.', 'No-Show Report Failed');
                }
            });
    }

    async function cancelAcceptedRental() {
        var rental = flow.rental;
        if (!rental || rental.Status !== 'Accepted') {
            if (window.UniShareUI && window.UniShareUI.toast) {
                window.UniShareUI.toast.warning('Only an accepted booking can be cancelled here.', 'Cannot Cancel Rental');
            }
            return;
        }
        if (rental.OwnerHandoverConfirmed || rental.BorrowerHandoverConfirmed) {
            if (window.UniShareUI && window.UniShareUI.toast) {
                window.UniShareUI.toast.warning('This rental can no longer be cancelled because a handover confirmation has been recorded.', 'Handover Already Started');
            }
            return;
        }
        var confirmed = window.UniShareUI
            ? await window.UniShareUI.confirm({
                title: 'Cancel Accepted Rental',
                message: 'Cancel this accepted rental? This will cancel the booking and void any unpaid payment entry.',
                confirmText: 'Cancel Rental',
                cancelText: 'Keep Rental',
                variant: 'danger'
            })
            : false;
        if (!confirmed) return;

        var button = elements.btnAcceptedCancelRental;
        button.disabled = true;
        postRentalAction('data-cancel-accepted-url', rental.BookingObjectId, function (result) {
            if (!result || !result.ok) {
                button.disabled = false;
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.error(result && result.message ? result.message : 'The rental could not be cancelled. Refresh and try again.', 'Cancellation Failed');
                }
                return;
            }
            window.location.reload();
        });
    }

    // The rental stays Accepted until BOTH parties have confirmed. Only then does it become Ongoing
    // and the rental timer starts from that moment.
    function confirmHandover() {
        var rental = flow.rental;
        var isOwner = isLenderRole(rental);
        var currentPartyDone = !!(rental && (isOwner ? rental.OwnerHandoverConfirmed : rental.BorrowerHandoverConfirmed));
        if (!rental || rental.Status !== 'Accepted' || currentPartyDone) {
            return;
        }
        function submitHandoverConfirmation() {
            var condSelect = document.getElementById('ownerHandoverCondition');
            var selectedCond = condSelect ? condSelect.value : '';
            postRentalAction('data-handover-url', rental.BookingObjectId, function (result) {
                if (!result || !result.ok) {
                    syncAcceptedHandoverButtonState(rental);
                    if (window.UniShareUI && window.UniShareUI.toast) {
                        window.UniShareUI.toast.error(result && result.message ? result.message : 'Handover confirmation could not be saved.', 'Handover Error');
                    }
                    return;
                }
                rental.OwnerHandoverConfirmed = !!result.ownerConfirmed;
                rental.BorrowerHandoverConfirmed = !!result.borrowerConfirmed;
                rental.Status = result.status === 'ONGOING' ? 'Ongoing' : 'Accepted';
                rental.HandoverAt = result.handoverAt || rental.HandoverAt;
                rental.ExpectedReturnAt = result.expectedReturnAt || rental.ExpectedReturnAt;
                rental.HandoverDate = result.handoverAt || rental.HandoverDate;
                if (result.expectedReturnAt) rental.ExpectedReturnDate = result.expectedReturnAt;
                if (isOwner) {
                    rental.OwnerHandoverConfirmedAt = formatDateTime(new Date());
                } else {
                    rental.BorrowerHandoverConfirmedAt = formatDateTime(new Date());
                }
                renderHandoverVerification(rental);
                if (result.ownerConfirmed && result.borrowerConfirmed) window.location.reload();
            }, { condition: selectedCond });
        }
        elements.btnAcceptedConfirmHandover.disabled = true;
        if (!isOwner) {
            submitHandoverConfirmation();
            return;
        }
        postHandoverCondition(rental.BookingObjectId, function (conditionResult) {
            if (!conditionResult || !conditionResult.ok) {
                elements.btnAcceptedConfirmHandover.disabled = false;
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.error(conditionResult && conditionResult.message ? conditionResult.message : 'Handover condition could not be saved.', 'Handover Error');
                }
                return;
            }
            submitHandoverConfirmation();
        });
    }

    function postRentalAction(urlAttribute, bookingId, callback, extraFields) {
        var root = document.querySelector('.my-rentals-page');
        var token = document.querySelector('input[name="__RequestVerificationToken"]');
        var body = new URLSearchParams();
        body.append('id', bookingId || '');
        Object.keys(extraFields || {}).forEach(function (key) { body.append(key, extraFields[key]); });
        if (token) body.append('__RequestVerificationToken', token.value);
        fetch(root.getAttribute(urlAttribute), { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8', 'X-Requested-With': 'XMLHttpRequest' }, body: body.toString() })
            .then(function (r) { return r.json(); }).then(callback)
            .catch(function () { callback({ ok: false, message: 'The update could not be saved. Refresh the page and try again.' }); });
    }

    function createPhotoUploader(inputId, dropzoneId, previewId, maxFiles) {
        var selected = [];
        var limit = maxFiles || 5;
        var maxBytes = 5 * 1024 * 1024;
        var input = document.getElementById(inputId);
        var dropzone = document.getElementById(dropzoneId);
        var container = document.getElementById(previewId);

        function syncInput() {
            if (!input || typeof DataTransfer === 'undefined') return;
            var dt = new DataTransfer();
            selected.forEach(function (f) { dt.items.add(f); });
            input.files = dt.files;
        }

        function render() {
            if (!container) return;
            container.innerHTML = '';
            if (!selected.length) {
                container.hidden = true;
                return;
            }
            container.hidden = false;
            selected.forEach(function (file, idx) {
                var card = document.createElement('div');
                card.className = 'rm-photo-preview-card';
                if (file.type === 'image/jpeg' || file.type === 'image/png') {
                    var img = document.createElement('img');
                    img.alt = file.name;
                    var url = URL.createObjectURL(file);
                    img.src = url;
                    img.onload = function () { URL.revokeObjectURL(url); };
                    card.appendChild(img);
                }
                var rm = document.createElement('button');
                rm.type = 'button';
                rm.className = 'rm-photo-preview-remove';
                rm.setAttribute('aria-label', 'Remove ' + file.name);
                rm.innerHTML = '&times;';
                rm.addEventListener('click', function (e) {
                    e.preventDefault();
                    e.stopPropagation();
                    selected.splice(idx, 1);
                    syncInput();
                    render();
                });
                var label = document.createElement('span');
                label.textContent = file.name;
                label.title = file.name;
                card.appendChild(rm);
                card.appendChild(label);
                container.appendChild(card);
            });
        }

        function addFiles(fileList) {
            var incoming = fileList ? Array.prototype.slice.call(fileList) : [];
            incoming.forEach(function (f) {
                if (selected.length >= limit) {
                    if (window.UniShareUI && window.UniShareUI.toast) {
                        window.UniShareUI.toast.warning('You can upload up to ' + limit + ' photos.', 'Photo Limit');
                    }
                    return;
                }
                if (f.type !== 'image/jpeg' && f.type !== 'image/png') {
                    if (window.UniShareUI && window.UniShareUI.toast) {
                        window.UniShareUI.toast.warning('Only JPG or PNG images are supported.', 'Invalid Format');
                    }
                    return;
                }
                if (f.size > maxBytes) {
                    if (window.UniShareUI && window.UniShareUI.toast) {
                        window.UniShareUI.toast.warning('Each photo must be 5 MB or smaller.', 'File Too Large');
                    }
                    return;
                }
                var duplicate = selected.some(function (x) {
                    return x.name === f.name && x.size === f.size && x.lastModified === f.lastModified;
                });
                if (!duplicate) selected.push(f);
            });
            if (input) input.value = '';
            syncInput();
            render();
        }

        if (input) {
            input.addEventListener('change', function () {
                if (input.files && input.files.length) addFiles(input.files);
            });
        }
        if (dropzone) {
            dropzone.addEventListener('dragover', function (e) {
                e.preventDefault();
                dropzone.classList.add('is-dragover');
            });
            dropzone.addEventListener('dragleave', function () {
                dropzone.classList.remove('is-dragover');
            });
            dropzone.addEventListener('drop', function (e) {
                e.preventDefault();
                dropzone.classList.remove('is-dragover');
                if (e.dataTransfer && e.dataTransfer.files && e.dataTransfer.files.length) {
                    addFiles(e.dataTransfer.files);
                }
            });
        }

        return {
            getFiles: function () { return selected.slice(); },
            clear: function () {
                selected = [];
                if (input) input.value = '';
                syncInput();
                render();
            }
        };
    }

    var handoverPhotoUploader = createPhotoUploader('ownerHandoverPhotos', 'ownerHandoverPhotoDropzone', 'ownerHandoverPhotoPreviews', 5);
    var counterPhotoUploader = createPhotoUploader('disputedCounterPhotos', 'disputedCounterDropzone', 'disputedCounterPreviews', 5);

    function renderHandoverPhotoPreviews() {
        handoverPhotoUploader.clear();
    }

    function postHandoverCondition(bookingId, callback) {
        var files = handoverPhotoUploader.getFiles();
        if (files.length > 5) { callback({ ok: false, message: 'Upload no more than five condition photos.' }); return; }
        var form = new FormData();
        var token = document.querySelector('input[name="__RequestVerificationToken"]');
        form.append('id', bookingId || ''); form.append('phase', 'HANDOVER');
        form.append('condition', document.getElementById('ownerHandoverCondition').value);
        form.append('notes', document.getElementById('ownerHandoverNotes').value);
        if (token) form.append('__RequestVerificationToken', token.value);
        files.forEach(function (file) { form.append('photos', file, file.name); });
        var root = document.querySelector('.my-rentals-page');
        fetch(root.getAttribute('data-condition-url'), { method: 'POST', credentials: 'same-origin', body: form })
            .then(function (r) { return r.json(); }).then(callback)
            .catch(function () { callback({ ok: false, message: 'Handover condition could not be saved.' }); });
    }

    function startRental(rental) {
        var now = new Date();
        now = new Date(now.getFullYear(), now.getMonth(), now.getDate(), now.getHours(), now.getMinutes(), 0);
        var end = new Date(now.getTime() + durationMs(rental.DurationHours));

        rental.Status = 'Ongoing';
        rental.HandoverDate = now;
        rental.HandoverDateFormatted = formatDateOnly(now);
        rental.HandoverTimeFormatted = formatTimeOfDay(now);
        rental.HandoverScheduleFormatted = formatDateTime(now);
        rental.ExpectedReturnDate = end;
        rental.ExpectedReturnFormatted = formatDateTime(end);
    }

    // --- Declined (view only) ---
    function openDeclinedModal(rental, triggerEl) {
        flow.rental = rental;
        flow.trigger = triggerEl || null;
        flow.returnTo = null;
        flow.returnFocus = null;

        fillStatusModal('declined', rental);
        setText('declinedReason', rental.DeclineReason || 'No reason was recorded');
        setText('declinedAt', rental.DeclinedAtFormatted);
        var hasNote = !!rental.DeclineNote;
        document.getElementById('declinedNoteRow').style.display = hasNote ? '' : 'none';
        setText('declinedNote', rental.DeclineNote);

        showFlowModal(elements.declinedModal, elements.btnCloseDeclinedModal);
    }

    // --- Disputed ---
    function openDisputedModal(rental, triggerEl) {
        flow.rental = rental;
        flow.trigger = triggerEl || null;
        flow.returnTo = null;
        flow.returnFocus = null;

        fillStatusModal('disputed', rental);
        setText('disputedCategory', rental.DisputeCategory || '—');
        setText('disputedDescription', rental.DisputeDescription || '—');
        setText('disputedSubmittedAt', rental.DisputeSubmittedAtFormatted || '—');
        renderDisputeEvidence(rental.DisputeEvidenceUrls || []);

        var isReporter = !!rental.IsDisputeReporter;
        var fallbackRole = rental.CanManageRequest ? 'Lender' : 'Borrower';
        var roleLabel = rental.DisputeReporterRole || (isReporter ? fallbackRole : (rental.CanManageRequest ? 'Borrower' : 'Lender'));
        var roleLower = roleLabel.toLowerCase();
        var reporterName = rental.DisputeReporterName || (roleLabel === 'Lender' ? rental.OwnerName : rental.BorrowerName);

        var badge = document.getElementById('disputedReporterBadge');
        if (badge) {
            badge.textContent = isReporter
                ? 'Reported by You (' + roleLabel + ')'
                : 'Reported by ' + roleLabel + (reporterName ? ' · ' + reporterName : '');
            badge.className = 'rm-reporter-badge ' + (isReporter ? 'rm-reporter-badge--self' : 'rm-reporter-badge--other');
            badge.hidden = false;
        }

        var disputeStatusUpper = String(rental.DisputeStatus || '').toUpperCase();
        var settlementStatusUpper = String(rental.SettlementStatus || '').toUpperCase();
        var isAwaitingSettlement = disputeStatusUpper === 'AWAITING_SETTLEMENT' ||
            settlementStatusUpper === 'PENDING_SETTLEMENT' ||
            settlementStatusUpper === 'OVERDUE';
        var hasRuling = isAwaitingSettlement || disputeStatusUpper === 'RESOLVED' ||
            (rental.DisputeRuling && rental.DisputeRuling !== 'BsonNull') ||
            (rental.SettlementType === 'DAMAGE_FINE' || rental.SettlementType === 'REFUND');
        var subtitle = document.getElementById('disputedModalDescription');
        if (subtitle) {
            if (hasRuling) {
                subtitle.textContent = rental.SettlementStatus === 'SETTLED'
                    ? 'Both parties confirmed cash settlement. Waiting for QCU Admin to resolve and close this dispute.'
                    : 'An administrator has issued a ruling. Complete and confirm cash settlement below before the case closes.';
            } else {
                subtitle.textContent = isReporter
                    ? 'Your reported issue has been submitted and is currently under review by QCU Admin.'
                    : 'An issue was reported by the ' + roleLower + ' and is currently under review by QCU Admin.';
            }
        }

        var noticeText = document.getElementById('disputedInfoNoticeText');
        if (noticeText) {
            if (hasRuling) {
                noticeText.textContent = rental.SettlementStatus === 'SETTLED'
                    ? 'Both parties have confirmed settlement receipt. QCU Admin will finalize and close this dispute shortly.'
                    : 'Ruling issued. Confirm your cash settlement status below so an administrator can finalize and close this dispute.';
            } else {
                noticeText.textContent = isReporter
                    ? 'Your reported issue has been submitted and is currently under review by QCU Admin. You may coordinate via Messages while awaiting resolution.'
                    : 'An issue was reported by the ' + roleLower + ' and is currently under review by QCU Admin. You may coordinate via Messages while awaiting resolution.';
            }
        }

        var footerNote = document.getElementById('disputedFooterNote');
        if (footerNote) {
            if (hasRuling) {
                footerNote.textContent = rental.SettlementStatus === 'SETTLED'
                    ? 'Settlement confirmed by both parties. Awaiting final case closure by QCU Admin.'
                    : 'Admin ruling issued. Confirm two-party cash settlement above to close this case.';
            } else {
                footerNote.textContent = 'This dispute is awaiting administrator review.';
            }
        }

        renderDisputeCounterSection(rental);
        var disputedBody = elements.disputedModal ? elements.disputedModal.querySelector('.my-rentals-modal__body') : null;
        if (disputedBody) {
            var oldSettle = disputedBody.querySelector('#mr-disputed-settlement');
            if (oldSettle) oldSettle.remove();
            var rulingCardHtml = '';
            if (isAwaitingSettlement || rental.DisputeStatus === 'RESOLVED' || (rental.DisputeRuling && rental.DisputeRuling !== 'BsonNull')) {
                var dRulingText = (rental.DisputeRuling && rental.DisputeRuling !== 'BsonNull') ? rental.DisputeRuling : 'Admin Resolution';
                var dSummaryText = (rental.DisputeResolutionSummary && rental.DisputeResolutionSummary !== 'BsonNull') ? rental.DisputeResolutionSummary : '';
                var dHeadingPrefix = isAwaitingSettlement ? 'Dispute Ruling Issued — ' : 'Dispute Resolved — ';
                rulingCardHtml = '<div class="us-dispute-res-card" style="margin-top:12px;"><div class="us-dispute-res-card__head">' +
                    '<span class="us-dispute-res-card__code">' + esc(rental.DisputeCode || 'DISPUTE') + '</span>' +
                    '<span class="us-dispute-res-card__ruling">' + dHeadingPrefix + esc(dRulingText) + '</span></div>' +
                    (dSummaryText ? '<p class="us-dispute-res-card__body">' + esc(dSummaryText) + '</p>' : '') +
                    '</div>';
            }
            var settleHtml = buildSettlementCardHtml(rental, 'disputed');
            if (rulingCardHtml || settleHtml) {
                disputedBody.insertAdjacentHTML('beforeend', '<div id="mr-disputed-settlement">' + rulingCardHtml + settleHtml + '</div>');
                bindSettlementControls(disputedBody.querySelector('#mr-disputed-settlement'), rental);
            }
        }
        showFlowModal(elements.disputedModal, elements.btnCloseDisputedModal);
    }

    function renderDisputeCounterSection(rental) {
        var section = document.getElementById('disputedCounterSection');
        var formEl = document.getElementById('disputedCounterForm');
        var readonlyEl = document.getElementById('disputedCounterReadonly');
        var tsEl = document.getElementById('disputedCounterTimestamp');
        var headingEl = document.getElementById('disputedCounterHeading');
        if (!section || !formEl || !readonlyEl) return;

        var isReporter = !!rental.IsDisputeReporter;
        var hasStatement = !!(rental.RespondentStatement && String(rental.RespondentStatement).trim());
        var st = String(rental.DisputeStatus || 'OPEN').toUpperCase();
        var isActiveDispute = st === 'OPEN' || st === 'UNDER_REVIEW' || st === 'INFO_REQUESTED';

        if (hasStatement) {
            section.hidden = false;
            formEl.hidden = true;
            readonlyEl.hidden = false;
            if (headingEl) headingEl.textContent = isReporter ? 'RESPONDENT COUNTER-STATEMENT' : 'YOUR COUNTER-STATEMENT';
            if (tsEl) {
                tsEl.textContent = rental.RespondentSubmittedAtFormatted ? 'Submitted ' + rental.RespondentSubmittedAtFormatted : '';
                tsEl.hidden = !rental.RespondentSubmittedAtFormatted;
            }
            setText('disputedCounterReadonlyText', rental.RespondentStatement);
            var evBox = document.getElementById('disputedCounterReadonlyEvidence');
            if (evBox) {
                evBox.innerHTML = '';
                var urls = rental.RespondentEvidenceUrls || [];
                for (var i = 0; i < urls.length; i++) {
                    var u = normalizeEvidenceUrl(urls[i]);
                    if (!u) continue;
                    var a = document.createElement('a');
                    a.className = 'rm-evidence-thumb';
                    a.href = u;
                    a.target = '_blank';
                    a.rel = 'noopener';
                    var img = document.createElement('img');
                    img.src = u;
                    img.alt = 'Counter-statement evidence ' + (i + 1);
                    a.appendChild(img);
                    evBox.appendChild(a);
                }
                evBox.hidden = evBox.children.length === 0;
            }
        } else if (!isReporter && isActiveDispute) {
            section.hidden = false;
            formEl.hidden = false;
            readonlyEl.hidden = true;
            if (headingEl) headingEl.textContent = 'YOUR COUNTER-STATEMENT';
            if (tsEl) tsEl.hidden = true;
            formEl.reset();
            renderCounterPhotoPreviews();
        } else {
            section.hidden = true;
        }
    }

    function renderCounterPhotoPreviews() {
        counterPhotoUploader.clear();
    }

    function normalizeEvidenceUrl(raw) {
        if (!raw) return '';
        var p = String(raw).trim().replace(/\\/g, '/');
        if (!p) return '';
        if (/^https?:\/\//i.test(p)) return p;
        p = p.replace(/^\/?wwwroot\//i, '/');
        if (p.indexOf('~/') === 0) return '/' + p.slice(2);
        return p.charAt(0) === '/' ? p : '/' + p;
    }

    // Built with DOM methods; shows the submitted images, or a short note when there are none
    function renderDisputeEvidence(urls) {
        var box = document.getElementById('disputedEvidence');
        var empty = document.getElementById('disputedEvidenceEmpty');
        box.innerHTML = '';

        var cleanUrls = [];
        for (var j = 0; j < urls.length; j++) {
            var normalized = normalizeEvidenceUrl(urls[j]);
            if (normalized) cleanUrls.push(normalized);
        }

        for (var i = 0; i < cleanUrls.length; i++) {
            var link = document.createElement('a');
            link.className = 'rm-evidence-thumb';
            link.href = cleanUrls[i];
            link.target = '_blank';
            link.rel = 'noopener';
            link.title = 'Open evidence image ' + (i + 1);

            var img = document.createElement('img');
            img.src = cleanUrls[i];
            img.alt = 'Submitted evidence image ' + (i + 1);
            link.appendChild(img);
            box.appendChild(link);
        }

        box.style.display = cleanUrls.length ? 'flex' : 'none';
        empty.style.display = cleanUrls.length ? 'none' : '';
    }

    // --- Completed (view only) ---
    function openCompletedModal(rental, triggerEl) {
        flow.rental = rental;
        flow.trigger = triggerEl || null;
        flow.returnTo = null;
        flow.returnFocus = null;

        fillStatusModal('completed', rental);
        renderBorrowerRepBadge(document.getElementById('completedBorrowerRating'), rental);
        setText('completedRequestedOn', rental.RequestDateFormatted);
        setText('completedStartedOn', rental.HandoverScheduleFormatted);
        setText('completedReturnedOn', rental.ReturnedAtFormatted);
        setText('completedCompletedOn', rental.CompletedAtFormatted);

        var lateFee = Number(rental.LateFee) || 0;
        document.getElementById('completedLateRow').style.display = lateFee > 0 ? '' : 'none';
        setText('completedLateFee', formatPeso(lateFee));
        document.getElementById('completedDisputeRow').style.display = rental.DisputeResolved ? '' : 'none';
        setText('completedDisputeNote', (rental.DisputeCategory || 'Reported issue') + ' \u2014 marked as resolved');
        var totalFeeVal = (Number(rental.RentalFee) || 0) + lateFee;
        var payLabel = rental.PaymentStatusLabel || 'Unconfirmed';
        var isAdjusted = payLabel === 'Refunded' || payLabel === 'Voided';
        var totalEl = document.getElementById('completedTotalFee');
        if (totalEl) {
            if (isAdjusted) {
                totalEl.innerHTML = '<span style="text-decoration:line-through;color:#94a3b8;font-size:12px;margin-right:6px;">' + formatPeso(totalFeeVal) + '</span>' +
                    '<strong>' + formatPeso(0) + '</strong>' +
                    '<small style="display:block;color:#94a3b8;font-size:11px;font-weight:400;">' + formatPeso(totalFeeVal) + (payLabel === 'Refunded' ? ' refunded per dispute resolution' : ' charge voided per dispute resolution') + '</small>';
            } else {
                totalEl.textContent = formatPeso(totalFeeVal);
            }
        }

        var completedBody = elements.completedModal ? elements.completedModal.querySelector('.my-rentals-modal__body') : null;
        if (completedBody) {
            var existingOutcome = completedBody.querySelector('#mr-completed-outcome');
            if (existingOutcome) existingOutcome.remove();
            var payCls = payLabel.toLowerCase() === 'refunded' || payLabel.toLowerCase() === 'partially refunded' ? 'refunded'
                : (payLabel.toLowerCase() === 'voided' ? 'voided'
                : (payLabel.toLowerCase() === 'confirmed' ? 'confirmed' : 'unconfirmed'));
            var outcomeHtml = '<div id="mr-completed-outcome" style="margin-top:12px;">' +
                '<div style="display:flex;align-items:center;justify-content:space-between;padding:8px 12px;border-radius:10px;background:rgba(255,255,255,0.03);border:1px solid rgba(255,255,255,0.07);margin-bottom:8px;">' +
                '<span style="font-size:12px;color:#94a3b8;">Payment Status</span>' +
                '<span class="us-pay-pill us-pay-pill--' + payCls + '">' + esc(payLabel) + '</span></div>';
            if (rental.DisputeStatus === 'RESOLVED' || (rental.DisputeRuling && rental.DisputeRuling !== 'BsonNull') || (rental.SettlementType && rental.SettlementType !== 'NONE')) {
                var rulingText = (rental.DisputeRuling && rental.DisputeRuling !== 'BsonNull') ? rental.DisputeRuling : 'Admin Resolution';
                var summaryText = (rental.DisputeResolutionSummary && rental.DisputeResolutionSummary !== 'BsonNull') ? rental.DisputeResolutionSummary : '';
                outcomeHtml += '<div class="us-dispute-res-card"><div class="us-dispute-res-card__head">' +
                    '<span class="us-dispute-res-card__code">' + esc(rental.DisputeCode || 'DISPUTE') + '</span>' +
                    '<span class="us-dispute-res-card__ruling">Dispute Resolved — ' + esc(rulingText) + '</span></div>' +
                    (summaryText ? '<p class="us-dispute-res-card__body">' + esc(summaryText) + '</p>' : '') +
                    '</div>';
                outcomeHtml += buildSettlementCardHtml(rental, 'completed');
            }
            outcomeHtml += buildBorrowerReviewSectionHtml(rental);
            outcomeHtml += '</div>';
            completedBody.insertAdjacentHTML('beforeend', outcomeHtml);
            bindSettlementControls(completedBody.querySelector('#mr-completed-outcome'), rental);
            bindBorrowerReviewControls(completedBody.querySelector('#mr-completed-outcome'), rental);
        }

        showFlowModal(elements.completedModal, elements.btnCloseCompletedModal);
    }

    function renderBorrowerRepBadge(el, rental) {
        if (!el || !rental) return;
        var count = Number(rental.BorrowerReviewCount) || 0;
        var rating = rental.BorrowerRating;
        if (rating !== null && rating !== undefined && !isNaN(Number(rating)) && count > 0) {
            el.style.color = '#f59e0b';
            el.textContent = '\u2605 ' + Number(rating).toFixed(1) + ' (' + count + ')';
        } else {
            el.style.color = '#94a3b8';
            el.textContent = 'New Borrower';
        }
    }

    function updateTableBorrowerRepBadges(borrowerId, rating, count) {
        if (!borrowerId) return;
        var els = document.querySelectorAll('.borrower-rep[data-borrower-rep-id="' + borrowerId + '"]');
        for (var i = 0; i < els.length; i++) {
            renderBorrowerRepBadge(els[i], { BorrowerRating: rating, BorrowerReviewCount: count });
        }
    }

    function buildBorrowerReviewSectionHtml(rental) {
        if (!rental || !rental.CanManageRequest) return '';
        if (rental.HasReviewedBorrower) {
            var starsCount = Math.max(1, Math.min(5, Number(rental.SubmittedBorrowerRating) || 5));
            var starsText = '';
            for (var i = 0; i < 5; i++) starsText += i < starsCount ? '\u2605' : '\u2606';
            return '<div id="mr-borrower-review-section" class="us-review-card">' +
                '<div class="us-review-card__head">' +
                '<span class="us-review-card__label">Your Review of Borrower</span>' +
                '<span class="us-review-card__stars">' + starsText + '<small>' + starsCount + '/5</small></span>' +
                '</div>' +
                (rental.SubmittedBorrowerReview
                    ? '<p class="us-review-card__body">' + esc(rental.SubmittedBorrowerReview) + '</p>'
                    : '<p class="us-review-card__body" style="color:#94a3b8;font-style:italic;">No written comment added.</p>') +
                (rental.SubmittedBorrowerRatedAtFormatted
                    ? '<div class="us-review-card__meta">Submitted on ' + esc(rental.SubmittedBorrowerRatedAtFormatted) + '</div>'
                    : '') +
                '</div>';
        }
        if (!rental.CanReviewBorrower) return '';
        return '<div id="mr-borrower-review-section" class="us-review-card" style="display:flex;align-items:center;justify-content:space-between;gap:12px;flex-wrap:wrap;">' +
            '<div><div style="font-size:13px;font-weight:700;color:#f8fafc;">Rate Borrower</div>' +
            '<div style="font-size:12px;color:#94a3b8;">Share how ' + esc(rental.BorrowerName || 'the borrower') + ' handled the item and return.</div></div>' +
            '<button type="button" id="btnOpenRateBorrowerModal" class="my-rentals-btn my-rentals-btn-primary" style="padding:8px 16px;font-size:13px;">Rate Borrower</button>' +
            '</div>';
    }

    var activeRateBorrowerRental = null;
    var MR_RATE_LABELS = { 1: '1 \u2014 Poor', 2: '2 \u2014 Fair', 3: '3 \u2014 Good', 4: '4 \u2014 Very Good', 5: '5 \u2014 Excellent' };

    (function initRateBorrowerModal() {
        var modal = document.getElementById('modalRateBorrower');
        var form = document.getElementById('mrRateBorrowerForm');
        if (!modal || !form) return;

        var closeBtn = document.getElementById('btnCloseRateBorrowerModal');
        var cancelBtn = document.getElementById('btnCancelRateBorrower');
        var submitBtn = document.getElementById('btnSubmitRateBorrower');
        var starsWrap = document.getElementById('mrRateBorrowerStars');
        var descEl = document.getElementById('mrRateBorrowerDescriptor');
        var valInput = document.getElementById('mrRateBorrowerVal');
        var tagsWrap = document.getElementById('mrRateBorrowerTags');
        var commentInput = document.getElementById('mrRateBorrowerComment');
        var counterEl = document.getElementById('mrRateBorrowerCounter');
        var currentVal = 5;

        function paintStars(val, hover) {
            if (!starsWrap) return;
            var btns = starsWrap.querySelectorAll('.us-review-star-btn');
            for (var i = 0; i < btns.length; i++) {
                var s = Number(btns[i].getAttribute('data-star')) || 0;
                btns[i].classList.toggle('is-active', !hover && s <= currentVal);
                btns[i].classList.toggle('is-hover', !!hover && s <= val);
            }
            if (descEl) descEl.textContent = MR_RATE_LABELS[hover ? val : currentVal] || '5 \u2014 Excellent';
        }

        function closeRateModal() {
            modal.classList.remove('is-open');
        }

        window.__openRateBorrowerModal = function (rental) {
            activeRateBorrowerRental = rental;
            form.reset();
            currentVal = 5;
            if (valInput) valInput.value = '5';
            paintStars(5, false);
            if (tagsWrap) {
                var tags = tagsWrap.querySelectorAll('.us-review-tag');
                for (var t = 0; t < tags.length; t++) tags[t].classList.remove('is-selected');
            }
            if (counterEl) counterEl.textContent = '0 / 300';
            if (submitBtn) { submitBtn.disabled = false; submitBtn.textContent = 'Submit Review'; }

            setText('rateBorrowerAvatar', rental.BorrowerInitials || 'ST');
            setText('rateBorrowerName', rental.BorrowerName || 'Student');
            setText('rateBorrowerItem', rental.ItemName || 'Rental Item');
            var thumbEl = document.getElementById('rateBorrowerThumb');
            if (thumbEl) {
                thumbEl.innerHTML = rental.ItemImageUrl
                    ? '<img src="' + esc(rental.ItemImageUrl) + '" alt="" />'
                    : '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="1.8"><rect x="3" y="3" width="18" height="18" rx="3"/><path d="M3 9h18M9 21V9"/></svg>';
            }

            modal.classList.add('is-open');
            if (commentInput) commentInput.focus();
        };

        if (closeBtn) closeBtn.addEventListener('click', closeRateModal);
        if (cancelBtn) cancelBtn.addEventListener('click', closeRateModal);
        modal.addEventListener('click', function (e) {
            if (e.target === modal) closeRateModal();
        });

        if (starsWrap) {
            starsWrap.addEventListener('click', function (e) {
                var btn = e.target.closest ? e.target.closest('.us-review-star-btn') : null;
                if (!btn) return;
                currentVal = Number(btn.getAttribute('data-star')) || 5;
                if (valInput) valInput.value = String(currentVal);
                paintStars(currentVal, false);
            });
            starsWrap.addEventListener('mouseover', function (e) {
                var btn = e.target.closest ? e.target.closest('.us-review-star-btn') : null;
                if (btn) paintStars(Number(btn.getAttribute('data-star')) || currentVal, true);
            });
            starsWrap.addEventListener('mouseleave', function () { paintStars(currentVal, false); });
        }

        if (tagsWrap) {
            tagsWrap.addEventListener('click', function (e) {
                var tag = e.target.closest ? e.target.closest('.us-review-tag') : null;
                if (tag) tag.classList.toggle('is-selected');
            });
        }

        if (commentInput && counterEl) {
            commentInput.addEventListener('input', function () {
                counterEl.textContent = commentInput.value.length + ' / 300';
            });
        }

        form.addEventListener('submit', function (e) {
            e.preventDefault();
            var rental = activeRateBorrowerRental;
            if (!rental) return;

            var selectedRating = parseInt((valInput && valInput.value) || String(currentVal), 10) || 5;
            var rawComment = (commentInput ? commentInput.value : '').trim();
            var selectedTags = [];
            if (tagsWrap) {
                var activeTags = tagsWrap.querySelectorAll('.us-review-tag.is-selected');
                for (var i = 0; i < activeTags.length; i++) selectedTags.push(activeTags[i].getAttribute('data-tag'));
            }
            var combined = rawComment;
            if (selectedTags.length) {
                var tagText = selectedTags.join(', ');
                combined = combined ? (combined + ' \u00b7 ' + tagText) : tagText;
            }
            if (combined.length > 300) combined = combined.substring(0, 300);

            if (submitBtn) {
                submitBtn.disabled = true;
                submitBtn.textContent = 'Submitting...';
            }

            postRentalAction('data-borrower-review-url', rental.BookingObjectId, function (res) {
                if (!res || !res.ok) {
                    if (submitBtn) {
                        submitBtn.disabled = false;
                        submitBtn.textContent = 'Submit Review';
                    }
                    if (window.UniShareUI && window.UniShareUI.toast) {
                        window.UniShareUI.toast.error((res && res.message) || 'Could not submit borrower review.', 'Review Error');
                    }
                    return;
                }

                rental.HasReviewedBorrower = true;
                rental.CanReviewBorrower = false;
                rental.SubmittedBorrowerRating = res.rating || selectedRating;
                rental.SubmittedBorrowerReview = res.review !== undefined ? res.review : combined;
                rental.SubmittedBorrowerRatedAtFormatted = res.ratedAtFormatted || '';
                if (res.borrowerRating !== undefined) rental.BorrowerRating = res.borrowerRating;
                if (res.borrowerReviewCount !== undefined) rental.BorrowerReviewCount = res.borrowerReviewCount;

                renderBorrowerRepBadge(document.getElementById('completedBorrowerRating'), rental);
                updateTableBorrowerRepBadges(rental.BorrowerId, rental.BorrowerRating, rental.BorrowerReviewCount);

                var completedBody = elements.completedModal ? elements.completedModal.querySelector('.my-rentals-modal__body') : null;
                var section = completedBody ? completedBody.querySelector('#mr-borrower-review-section') : null;
                if (section) {
                    section.outerHTML = buildBorrowerReviewSectionHtml(rental);
                }

                closeRateModal();
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.success(res.message || 'Borrower review submitted.', 'Review Submitted');
                }
            }, { rating: String(selectedRating), review: combined });
        });
    })();

    function bindBorrowerReviewControls(container, rental) {
        if (!container || !rental || !rental.CanReviewBorrower || rental.HasReviewedBorrower) return;
        var openBtn = container.querySelector('#btnOpenRateBorrowerModal');
        if (openBtn && typeof window.__openRateBorrowerModal === 'function') {
            openBtn.addEventListener('click', function () {
                window.__openRateBorrowerModal(rental);
            });
        }
    }

    function buildSettlementCardHtml(rental, prefix) {
        var sType = String(rental.SettlementType || 'NONE').toUpperCase();
        if (sType !== 'DAMAGE_FINE' && sType !== 'REFUND') return '';
        var sStatus = String(rental.SettlementStatus || 'NOT_REQUIRED').toUpperCase();
        var badgeCls = sStatus === 'PROOF_SUBMITTED' ? 'us-settle-badge--proof'
            : (sStatus === 'SETTLED' ? 'us-settle-badge--settled'
            : (sStatus === 'OVERDUE' ? 'us-settle-badge--overdue' : 'us-settle-badge--pending'));
        var badgeLabel = sStatus === 'PROOF_SUBMITTED' ? 'Proof Submitted'
            : (sStatus === 'SETTLED' ? 'Settled'
            : (sStatus === 'OVERDUE' ? 'Overdue' : 'Pending Settlement'));
        var typeLabel = sType === 'DAMAGE_FINE' ? 'Damage Replacement Fine' : 'Refund Settlement';
        var bConf = !!rental.BorrowerSettlementConfirmed;
        var lConf = !!rental.LenderSettlementConfirmed;
        var bRole = sType === 'DAMAGE_FINE' ? 'Payer' : 'Recipient';
        var lRole = sType === 'DAMAGE_FINE' ? 'Recipient' : 'Payer';
        var proofsHtml = '';
        var urls = rental.SettlementProofUrls || [];
        for (var i = 0; i < urls.length; i++) {
            var u = normalizeEvidenceUrl(urls[i]);
            if (u) proofsHtml += '<a class="us-settlement-proof-thumb" href="' + esc(u) + '" target="_blank" rel="noopener"><img src="' + esc(u) + '" alt="Settlement proof ' + (i + 1) + '" /></a>';
        }

        var html = '<div class="us-settlement-card">' +
            '<div class="us-settlement-card__head">' +
            '<span class="us-settlement-card__title">' + esc(typeLabel) + '</span>' +
            '<span class="us-settle-badge ' + badgeCls + '">' + esc(badgeLabel) + '</span></div>' +
            '<div class="us-settlement-meta">' +
            '<div class="us-settlement-meta__item"><span>Amount Due</span><strong>' + formatPeso(Number(rental.SettlementAmount) || 0) + '</strong></div>' +
            '<div class="us-settlement-meta__item"><span>' + (rental.SettledAtFormatted ? 'Settled On' : '72-Hour Deadline') + '</span><strong>' + esc(rental.SettledAtFormatted || rental.SettlementDueAtFormatted || '—') + '</strong></div>' +
            '</div>' +
            '<div class="us-settlement-parties">' +
            '<span class="us-settle-party ' + (bConf ? 'us-settle-party--ok' : 'us-settle-party--wait') + '">' +
            '<strong>Borrower (' + bRole + '):</strong> ' + (bConf ? 'Proof / Confirmed' : 'Pending') + '</span>' +
            '<span class="us-settle-party ' + (lConf ? 'us-settle-party--ok' : 'us-settle-party--wait') + '">' +
            '<strong>Lender (' + lRole + '):</strong> ' + (lConf ? 'Confirmed' : 'Pending') + '</span>' +
            '</div>';
        if (rental.SettlementEscalated) {
            html += '<div class="rm-warning-notice rm-warning-notice--danger" style="margin:8px 0;">Escalated to QCU Admin Dispute Management due to overdue non-payment.</div>';
        }
        if (proofsHtml) {
            html += '<div class="us-settlement-proofs">' + proofsHtml + '</div>';
        }
        if (rental.CanSubmitSettlementProof) {
            html += '<form class="us-settlement-form" data-mr-settle-form="' + prefix + '">' +
                '<div style="font-size:12px;font-weight:600;color:#e2e8f0;">Upload Proof of Payment</div>' +
                '<input type="file" name="proofFiles" accept="image/jpeg,image/png" multiple required style="font-size:12px;color:#cbd5e1;" />' +
                '<div class="us-settlement-actions"><button type="submit" class="us-settlement-btn us-settlement-btn--primary">Submit Proof of Payment</button></div>' +
                '</form>';
        }
        if (rental.CanConfirmSettlementReceived || rental.CanEscalateSettlement) {
            html += '<div class="us-settlement-actions">';
            if (rental.CanConfirmSettlementReceived) {
                html += '<button type="button" class="us-settlement-btn us-settlement-btn--success" data-mr-settle-confirm="true">Confirm Settlement Received</button>';
            }
            if (rental.CanEscalateSettlement) {
                html += '<button type="button" class="us-settlement-btn us-settlement-btn--danger" data-mr-settle-escalate="true">Escalate Non-Payment</button>';
            }
            html += '</div>';
        }
        html += '</div>';
        return html;
    }

    function bindSettlementControls(container, rental) {
        if (!container || !rental) return;
        var root = document.querySelector('.my-rentals-page');
        var tokenEl = document.querySelector('input[name="__RequestVerificationToken"]');
        var tokenVal = tokenEl ? tokenEl.value : '';
        var proofForm = container.querySelector('[data-mr-settle-form]');
        if (proofForm) {
            proofForm.addEventListener('submit', function (e) {
                e.preventDefault();
                var fileInput = proofForm.elements.proofFiles;
                var files = fileInput && fileInput.files ? Array.prototype.slice.call(fileInput.files) : [];
                if (!files.length) {
                    if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.warning('Please upload at least one proof of payment image.', 'Proof Required');
                    return;
                }
                var btn = proofForm.querySelector('button[type="submit"]');
                if (btn) { btn.disabled = true; btn.textContent = 'Submitting…'; }
                var body = new FormData();
                if (tokenVal) body.append('__RequestVerificationToken', tokenVal);
                body.append('id', rental.BookingObjectId || '');
                files.forEach(function (f) { body.append('proofFiles', f, f.name); });
                fetch(root.getAttribute('data-settlement-proof-url'), { method: 'POST', credentials: 'same-origin', body: body })
                    .then(function (r) { return r.json().then(function (res) { if (!r.ok || !res.ok) throw new Error(res.message || 'Unable to submit proof of payment.'); return res; }); })
                    .then(function (res) {
                        if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.success(res.message || 'Proof of payment submitted.', 'Settlement Updated');
                        window.location.reload();
                    })
                    .catch(function (err) {
                        if (btn) { btn.disabled = false; btn.textContent = 'Submit Proof of Payment'; }
                        if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.error(err.message || 'Unable to submit proof of payment.', 'Error');
                    });
            });
        }
        var confirmBtn = container.querySelector('[data-mr-settle-confirm]');
        if (confirmBtn) {
            confirmBtn.addEventListener('click', function () {
                confirmBtn.disabled = true;
                postRentalAction('data-settlement-confirm-url', rental.BookingObjectId, function (res) {
                    if (!res || !res.ok) {
                        confirmBtn.disabled = false;
                        if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.error(res && res.message ? res.message : 'Unable to confirm settlement.', 'Error');
                        return;
                    }
                    if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.success(res.message || 'Settlement receipt confirmed.', 'Settlement Updated');
                    window.location.reload();
                }, {});
            });
        }
        var escalateBtn = container.querySelector('[data-mr-settle-escalate]');
        if (escalateBtn) {
            escalateBtn.addEventListener('click', function () {
                escalateBtn.disabled = true;
                postRentalAction('data-settlement-escalate-url', rental.BookingObjectId, function (res) {
                    if (!res || !res.ok) {
                        escalateBtn.disabled = false;
                        if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.error(res && res.message ? res.message : 'Unable to escalate settlement.', 'Error');
                        return;
                    }
                    if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.warning(res.message || 'Non-payment escalated to QCU Admin.', 'Escalated');
                    window.location.reload();
                }, { notes: '72-hour settlement deadline passed without confirmed payment.' });
            });
        }
    }

    // --- Ongoing ---
    function openOngoingModal(rental, triggerEl) {
        flow.rental = rental;
        flow.trigger = triggerEl || null;
        flow.returnTo = null;
        flow.returnFocus = null;

        var ownerText = rental.OwnerName ? 'Owner: ' + rental.OwnerName + (rental.OwnerProgram ? ' \u2022 ' + rental.OwnerProgram : '') : '';

        setText('ongoingRequestId', rental.RequestId);
        setText('ongoingItemCategory', rental.Category);
        setText('ongoingItemName', rental.ItemName);
        setText('ongoingOwner', ownerText);
        setText('ongoingLocation', rental.ItemLocation);
        setThumb('ongoingItemThumb', rental.ItemImageUrl, rental.ItemName);
        setText('ongoingFeeValue', rental.HourlyRateFormatted);
        setRateUnitLabel('ongoingFeeValue', rental);
        setText('ongoingBorrowerInitials', rental.BorrowerInitials);
        setText('ongoingBorrowerName', rental.BorrowerName);
        setText('ongoingBorrowerProgram', rental.BorrowerProgram);
        var actualStart = getActualStartDate(rental);
        var expectedReturn = getExpectedReturnDate(rental);
        setText('ongoingHandoverDate', actualStart ? formatDateOnly(actualStart) : rental.HandoverDateFormatted);
        setText('ongoingHandoverTime', actualStart ? formatTimeOfDay(actualStart) : rental.HandoverTimeFormatted);
        setText('ongoingDuration', rental.Duration);
        setText('ongoingReplacementValue', formatPeso(rental.ReplacementValue) + ' (not collected upfront; applies only if damaged or lost)');
        setText('ongoingHandoverLocation', rental.HandoverLocation);
        setText('ongoingExpectedReturn', expectedReturn ? formatDateTimeLocal(expectedReturn) : rental.ExpectedReturnFormatted);
        setText('ongoingFeeBreakdown', rental.RentalFeeFormatted);
        setText('ongoingStartedLabel', actualStart ? formatDateTimeLocal(actualStart) : rental.HandoverScheduleFormatted);
        setText('ongoingEndLabel', expectedReturn ? formatDateTimeLocal(expectedReturn) : rental.ExpectedReturnFormatted);
        if (elements.btnOngoingReportOverdue) elements.btnOngoingReportOverdue.hidden = true;
        syncPaymentUI(rental);

        showFlowModal(elements.ongoingModal, elements.btnCloseOngoingModal);
    }

    function pad2(n) {
        return n < 10 ? '0' + n : String(n);
    }

    function formatClock(ms) {
        var total = Math.max(0, Math.ceil(ms / 1000));
        var h = Math.floor(total / 3600);
        var m = Math.floor((total % 3600) / 60);
        var sec = total % 60;
        return pad2(h) + ':' + pad2(m) + ':' + pad2(sec);
    }

    function formatElapsed(ms) {
        var mins = Math.floor(ms / 60000);
        if (mins < 1) {
            return 'Less than 1 min';
        }
        var h = Math.floor(mins / 60);
        var m = mins % 60;
        if (h < 1) {
            return m + ' min';
        }
        return h + (h === 1 ? ' hr' : ' hrs') + (m ? ' ' + m + ' min' : '');
    }

    function startCountdown(rental) {
        stopCountdown();
        updateCountdown(rental);
        countdownTimer = setInterval(function () {
            updateCountdown(rental);
        }, 1000);
    }

    function stopCountdown() {
        if (countdownTimer !== null) {
            clearInterval(countdownTimer);
            countdownTimer = null;
        }
        if (overdueTimer !== null) {
            clearInterval(overdueTimer);
            overdueTimer = null;
        }
    }

    // Remaining time, grace period countdown, progress bar and elapsed/total labels all come from
    // the same start (handover) and expected-return timestamps, so they always agree.
    function updateCountdown(rental) {
        var start = getActualStartDate(rental);
        var end = getExpectedReturnDate(rental);
        if (!start || !end) {
            return;
        }

        var graceSec = Number(rental.GracePeriodSeconds) || 30;
        var graceMs = graceSec * 1000;
        var startMs = start.getTime();
        var endMs = end.getTime();
        var graceEndMs = endMs + graceMs;
        var total = endMs - startMs;
        var now = new Date().getTime();

        var labelEl = document.getElementById('ongoingCountdownLabel');
        var display = document.getElementById('ongoingCountdownDisplay');
        var fill = document.getElementById('ongoingProgressFill');
        var bar = document.getElementById('ongoingProgressBar');

        if (now < endMs) {
            var elapsed = Math.min(Math.max(now - startMs, 0), total);
            var remaining = Math.max(endMs - Math.max(now, startMs), 0);
            var percent = total > 0 ? Math.floor((elapsed / total) * 100) : 100;

            if (labelEl) labelEl.textContent = 'REMAINING TIME';
            display.textContent = formatClock(remaining);
            display.classList.remove('is-complete');
            fill.style.width = (total > 0 ? (elapsed / total) * 100 : 100).toFixed(1) + '%';
            bar.setAttribute('aria-valuenow', String(percent));
            setText('ongoingElapsedLabel', formatElapsed(elapsed) + ' elapsed');
            setText('ongoingTotalLabel', percent + '% of ' + rental.Duration);
            if (elements.btnOngoingReportOverdue) elements.btnOngoingReportOverdue.hidden = true;
            return;
        }

        if (now < graceEndMs) {
            var graceRemaining = Math.max(graceEndMs - now, 0);
            var graceElapsed = graceMs - graceRemaining;
            var gracePercent = graceMs > 0 ? Math.floor((graceElapsed / graceMs) * 100) : 100;
            var secsLeft = Math.ceil(graceRemaining / 1000);

            if (labelEl) labelEl.textContent = 'GRACE PERIOD (' + graceSec + ' SECS)';
            display.textContent = formatClock(graceRemaining);
            display.classList.remove('is-complete');
            fill.style.width = (graceMs > 0 ? (graceElapsed / graceMs) * 100 : 100).toFixed(1) + '%';
            bar.setAttribute('aria-valuenow', String(gracePercent));
            setText('ongoingElapsedLabel', 'Rental time ended · Grace period active');
            setText('ongoingTotalLabel', secsLeft + 's of ' + graceSec + 's grace left');
            if (elements.btnOngoingReportOverdue) elements.btnOngoingReportOverdue.hidden = true;
            return;
        }

        if (labelEl) labelEl.textContent = 'OVERDUE (GRACE PERIOD ENDED)';
        display.textContent = formatClock(0);
        display.classList.add('is-complete');
        fill.style.width = '100.0%';
        bar.setAttribute('aria-valuenow', '100');
        setText('ongoingElapsedLabel', formatElapsed(Math.max(0, total)) + ' elapsed');
        setText('ongoingTotalLabel', 'Grace period ended');
        if (elements.btnOngoingReportOverdue) {
            var canReport = !!rental.CanManageRequest && rental.Status !== 'Returned' && rental.Status !== 'Disputed' && rental.Status !== 'Completed';
            elements.btnOngoingReportOverdue.hidden = !canReport;
        }
    }

    // -------------------------------------------------------------------------
    // Shared helpers for the Overdue / Return / Dispute modals
    // -------------------------------------------------------------------------
    function formatPeso(n) {
        var value = Number(n) || 0;
        return '\u20B1' + value.toFixed(2).replace(/\B(?=(\d{3})+(?!\d))/g, ',');
    }

    function formatTimeOfDay(d) {
        var h = d.getHours();
        var suffix = h >= 12 ? 'PM' : 'AM';
        h = h % 12;
        if (h === 0) {
            h = 12;
        }
        return h + ':' + pad2(d.getMinutes()) + ' ' + suffix;
    }

    // "1 hr 35 min", "2 hrs", "45 min"
    function formatSpan(ms) {
        var mins = Math.max(0, Math.floor(ms / 60000));
        var h = Math.floor(mins / 60);
        var m = mins % 60;
        if (h < 1) {
            return m + ' min';
        }
        return h + (h === 1 ? ' hr' : ' hrs') + (m ? ' ' + m + ' min' : '');
    }

    function ownerLine(rental) {
        if (!rental.OwnerName) {
            return '';
        }
        return 'Owner: ' + rental.OwnerName + (rental.OwnerProgram ? ' \u2022 ' + rental.OwnerProgram : '');
    }

    function setRateUnitLabel(valueElId, rental) {
        var valEl = document.getElementById(valueElId);
        if (!valEl || !valEl.parentElement) return;
        var labelEl = valEl.parentElement.querySelector('.rm-fee-label');
        if (!labelEl) return;
        var unit = Number(rental.DurationUnitHours) || 1;
        var unitSuffix = rental.RateUnitLabel || (unit === -3 ? '3 mins' : (unit === 1 ? 'hr' : unit + ' hrs'));
        labelEl.textContent = '/ ' + unitSuffix;
    }

    // Fills the item card + borrower row that the Overdue / Return modals share.
    function fillRentalSummary(prefix, rental) {
        setText(prefix + 'RequestId', rental.RequestId);
        setText(prefix + 'ItemCategory', rental.Category);
        setText(prefix + 'ItemName', rental.ItemName);
        setText(prefix + 'Owner', ownerLine(rental));
        setText(prefix + 'Location', rental.ItemLocation);
        setThumb(prefix + 'ItemThumb', rental.ItemImageUrl, rental.ItemName);
        setText(prefix + 'HourlyRate', rental.HourlyRateFormatted);
        setRateUnitLabel(prefix + 'HourlyRate', rental);
        var counterparty = resolveCounterparty(rental);
        setText(prefix + 'BorrowerInitials', counterparty.initials);
        setText(prefix + 'BorrowerName', counterparty.name);
        setText(prefix + 'BorrowerProgram', counterparty.program);
        setText(prefix + 'HandoverDate', rental.HandoverDateFormatted);
        setText(prefix + 'HandoverTime', rental.HandoverTimeFormatted);
        setText(prefix + 'Duration', rental.Duration);
        setText(prefix + 'ReplacementValue', formatPeso(rental.ReplacementValue) + ' (not collected upfront; applies only if damaged or lost)');
        setText(prefix + 'ExpectedReturn', rental.ExpectedReturnFormatted);
    }

    // Item card + borrower card + Requested Rental Details, shared by the Accepted / Declined /
    // Disputed / Completed modals (same markup and styles as the other status modals).
    function fillStatusModal(prefix, rental) {
        fillRentalSummary(prefix, rental);
        setText(prefix + 'HandoverLocation', rental.HandoverLocation);
        setText(prefix + 'FeeBreakdown', rental.RentalFeeFormatted);
        if (prefix === 'accepted') setText('acceptedRequestNote', rental.RequestNote || 'No note was included with the request.');
    }

    // Single source of truth for the late fee, used by the Overdue modal and the Return modal:
    //   overdue time    = now - expected return
    //   billable time   = overdue time - grace period (never below 0)
    //   late hours      = billable time rounded UP to the next started hour
    //   late fee        = late hours x hourly rate
    function computeLateFee(rental, nowMs) {
        var end = getExpectedReturnDate(rental);
        var graceSec = Number(rental.GracePeriodSeconds) || 30;
        var graceMs = graceSec * 1000;
        var rate = Number(rental.HourlyRate) || 0;
        var endMs = end ? end.getTime() : nowMs;
        var overdueMs = Math.max(0, nowMs - endMs);
        var billableMs = Math.max(0, overdueMs - graceMs);
        var lateHours = Math.ceil(billableMs / 3600000);
        return {
            expectedReturn: end,
            overdueMs: overdueMs,
            graceSeconds: graceSec,
            graceEnd: new Date(endMs + graceMs),
            billableMs: billableMs,
            lateHours: lateHours,
            rate: rate,
            fee: Math.round(lateHours * rate * 100) / 100
        };
    }

    // --- Overdue ---
    function renderOverduePaymentProofBox(rental, liveFee) {
        var box = document.getElementById('mr-overdue-payment-box');
        if (!box || !rental) return;
        var fee = Number(rental.OverdueFeeAmount) > 0 ? Number(rental.OverdueFeeAmount) : (Number(liveFee) || 0);
        var proofUrl = rental.OverduePaymentProofUrl ? normalizeEvidenceUrl(rental.OverduePaymentProofUrl) : '';
        var oStatus = String(rental.OverduePaymentStatus || (rental.OverduePaymentConfirmed ? 'CONFIRMED' : (proofUrl ? 'PROOF_SUBMITTED' : 'UNSUBMITTED'))).toUpperCase();
        var confirmed = oStatus === 'CONFIRMED' || !!rental.OverduePaymentConfirmed;
        var isLender = isLenderRole(rental);

        if (!proofUrl && !confirmed && fee <= 0 && oStatus === 'UNSUBMITTED') {
            box.innerHTML = '';
            return;
        }

        var badgeCls = confirmed ? 'us-settle-badge--settled' : (oStatus === 'PROOF_SUBMITTED' || proofUrl ? 'us-settle-badge--proof' : 'us-settle-badge--overdue');
        var badgeLabel = confirmed ? 'Confirmed' : (oStatus === 'PROOF_SUBMITTED' || proofUrl ? 'Proof Submitted' : 'Awaiting Proof');
        var html = '<div class="us-settlement-card" style="margin-top:14px;">' +
            '<div class="us-settlement-card__head">' +
            '<span class="us-settlement-card__title">Overdue Late Fee Payment</span>' +
            '<span class="us-settle-badge ' + badgeCls + '">' + esc(badgeLabel) + '</span></div>' +
            '<div class="us-settlement-meta">' +
            '<div class="us-settlement-meta__item"><span>Overdue Fee Due</span><strong id="mrOverdueFeeAmount">' + formatPeso(fee) + '</strong></div>' +
            '<div class="us-settlement-meta__item"><span>Return Status</span><strong>' + (confirmed ? 'Return Unlocked' : 'Return Locked Until Paid') + '</strong></div>' +
            '</div>';

        if (proofUrl) {
            html += '<div class="us-settlement-proofs"><a class="us-settlement-proof-thumb" href="' + esc(proofUrl) + '" target="_blank" rel="noopener"><img src="' + esc(proofUrl) + '" alt="Overdue payment proof" /></a></div>';
        }

        if (!isLender) {
            if (confirmed) {
                html += '<p style="font-size:12px;color:#6ee7b7;margin:6px 0 0;">Overdue payment confirmed by the lender. You can now return the item from Borrowed Items.</p>';
            } else {
                if (oStatus === 'PROOF_SUBMITTED' && proofUrl) {
                    html += '<p style="font-size:12px;color:#93c5fd;margin:6px 0 0;">Proof submitted. Waiting for the lender to confirm receipt.</p>';
                }
                html += '<form class="us-settlement-form" id="mrOverdueProofForm">' +
                    '<div style="font-size:12px;font-weight:600;color:#e2e8f0;">' + (proofUrl ? 'Replace Proof of Overdue Payment' : 'Upload Proof of Overdue Payment') + '</div>' +
                    '<input id="mrOverdueProofFile" type="file" name="proofFile" accept="image/*" style="font-size:12px;color:#cbd5e1;" />' +
                    '<div id="mrOverdueProofPreview" class="us-settlement-proofs" hidden></div>' +
                    '<div class="us-settlement-actions"><button type="submit" class="us-settlement-btn us-settlement-btn--primary" id="btnMrSubmitOverdueProof">Submit Proof of Payment</button></div>' +
                    '</form>';
            }
        } else {
            if (!proofUrl && !confirmed) {
                html += '<p style="font-size:12px;color:#94a3b8;margin:4px 0 0;">Waiting for the borrower to submit proof of overdue payment before returning the item.</p>';
            } else if ((oStatus === 'PROOF_SUBMITTED' || proofUrl) && !confirmed) {
                html += '<div class="us-settlement-actions">' +
                    '<button type="button" class="us-settlement-btn us-settlement-btn--success" id="btnMrConfirmOverduePayment">Confirm Overdue Payment Received</button>' +
                    '</div>';
            }
        }
        html += '</div>';
        box.innerHTML = html;

        var borrowerForm = document.getElementById('mrOverdueProofForm');
        if (borrowerForm) {
            var fileInput = document.getElementById('mrOverdueProofFile');
            var previewEl = document.getElementById('mrOverdueProofPreview');
            var selectedFile = null;
            if (fileInput) {
                fileInput.addEventListener('change', function () {
                    var f = fileInput.files && fileInput.files[0] ? fileInput.files[0] : null;
                    if (!f) { selectedFile = null; if (previewEl) { previewEl.innerHTML = ''; previewEl.hidden = true; } return; }
                    if (!/^image\//i.test(f.type)) {
                        if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.warning('Select a valid image file.', 'Invalid File');
                        fileInput.value = ''; selectedFile = null;
                        if (previewEl) { previewEl.innerHTML = ''; previewEl.hidden = true; }
                        return;
                    }
                    if (f.size > 5 * 1024 * 1024) {
                        if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.warning('Image must be 5 MB or smaller.', 'File Too Large');
                        fileInput.value = ''; selectedFile = null;
                        if (previewEl) { previewEl.innerHTML = ''; previewEl.hidden = true; }
                        return;
                    }
                    selectedFile = f;
                    if (previewEl) {
                        previewEl.innerHTML = '<div class="us-settlement-proof-thumb"><img src="' + esc(URL.createObjectURL(f)) + '" alt="Selected overdue proof" /></div>';
                        previewEl.hidden = false;
                    }
                });
            }
            borrowerForm.addEventListener('submit', function (e) {
                e.preventDefault();
                var f = selectedFile || (fileInput && fileInput.files && fileInput.files[0] ? fileInput.files[0] : null);
                if (!f) {
                    if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.warning('Attach a proof of payment image first.', 'Proof Required');
                    return;
                }
                var rootEl = document.querySelector('.my-rentals-page');
                var tokenEl = document.querySelector('input[name="__RequestVerificationToken"]');
                var submitBtn = document.getElementById('btnMrSubmitOverdueProof');
                if (submitBtn) { submitBtn.disabled = true; submitBtn.textContent = 'Submitting…'; }
                var body = new FormData();
                if (tokenEl) body.append('__RequestVerificationToken', tokenEl.value);
                body.append('id', rental.BookingObjectId || '');
                body.append('proofFile', f, f.name);
                fetch(rootEl.getAttribute('data-overdue-proof-url'), { method: 'POST', credentials: 'same-origin', body: body })
                    .then(function (r) { return r.json().then(function (res) { if (!r.ok || !res.ok) throw new Error(res.message || 'Unable to submit overdue proof.'); return res; }); })
                    .then(function (res) {
                        if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.success(res.message || 'Overdue proof submitted.', 'Proof Submitted');
                        window.location.reload();
                    })
                    .catch(function (err) {
                        if (submitBtn) { submitBtn.disabled = false; submitBtn.textContent = 'Submit Proof of Payment'; }
                        if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.error(err.message || 'Unable to submit overdue proof.', 'Error');
                    });
            });
        }

        var confirmBtn = document.getElementById('btnMrConfirmOverduePayment');
        if (confirmBtn) {
            confirmBtn.addEventListener('click', function () {
                confirmBtn.disabled = true;
                postRentalAction('data-overdue-confirm-url', rental.BookingObjectId, function (res) {
                    if (!res || !res.ok) {
                        confirmBtn.disabled = false;
                        if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.error(res && res.message ? res.message : 'Unable to confirm overdue payment.', 'Error');
                        return;
                    }
                    if (window.UniShareUI && window.UniShareUI.toast) window.UniShareUI.toast.success(res.message || 'Overdue payment confirmed.', 'Confirmed');
                    window.location.reload();
                }, {});
            });
        }
    }

    function openOverdueModal(rental, triggerEl) {
        flow.rental = rental;
        flow.trigger = triggerEl || null;
        flow.returnTo = null;
        flow.returnFocus = null;

        fillRentalSummary('overdue', rental);
        setText('overdueBaseFee', rental.RentalFeeFormatted);
        syncPaymentUI(rental);
        var calc = computeLateFee(rental, new Date().getTime());
        if (elements.btnOverdueReportOverdue) {
            elements.btnOverdueReportOverdue.hidden = !(rental.CanManageRequest && calc.billableMs > 0);
        }
        renderOverduePaymentProofBox(rental, calc.fee);

        showFlowModal(elements.overdueModal, elements.btnCloseOverdueModal);
    }

    function startOverdueTimer(rental) {
        stopCountdown();
        updateOverdue(rental);
        overdueTimer = setInterval(function () {
            updateOverdue(rental);
        }, 1000);
    }

    function updateOverdue(rental) {
        var start = getActualStartDate(rental);
        var end = getExpectedReturnDate(rental);
        if (!start || !end) {
            return;
        }

        var calc = computeLateFee(rental, new Date().getTime());
        var rentalMs = end.getTime() - start.getTime();
        var perHour = formatPeso(calc.rate) + ' / hr';

        if (elements.btnOverdueReportOverdue) {
            elements.btnOverdueReportOverdue.hidden = !(rental.CanManageRequest && calc.billableMs > 0);
        }
        if (calc.billableMs > 0 && !document.getElementById('mrOverdueFeeAmount')) {
            renderOverduePaymentProofBox(rental, calc.fee);
        } else if (!rental.OverduePaymentProofUrl && !rental.OverduePaymentConfirmed) {
            var feeEl = document.getElementById('mrOverdueFeeAmount');
            if (feeEl) feeEl.textContent = formatPeso(calc.fee);
        }

        setText('overdueTimeDisplay', formatClock(calc.overdueMs));
        setText('overdueStartedLabel', 'Since ' + rental.ExpectedReturnFormatted);
        setText('overdueLateFee', formatPeso(calc.fee));
        setText('overdueLateFeeBreakdown', calc.lateHours > 0
            ? calc.lateHours + (calc.lateHours === 1 ? ' late hr' : ' late hrs') + ' \u00D7 ' + perHour
            : 'Still within the grace period');

        // Calculation breakdown
        setText('overdueBdGrace', calc.graceSeconds + ' seconds (until ' + formatTimeOfDay(calc.graceEnd) + ')');
        setText('overdueBdRate', perHour);
        setText('overdueBdBillable', calc.billableMs > 0 ? formatSpan(calc.billableMs) + ' after the grace period' : 'None yet (within the grace period)');
        setText('overdueBdHours', calc.lateHours + (calc.lateHours === 1 ? ' hr' : ' hrs') + ' (rounded up to the next started hour)');
        setText('overdueBdTotal', calc.lateHours + ' \u00D7 ' + formatPeso(calc.rate) + ' = ' + formatPeso(calc.fee));

        // Progress: the whole rental period has elapsed, followed by the overdue time
        var overall = rentalMs + calc.overdueMs;
        var rentalShare = overall > 0 ? (rentalMs / overall) * 100 : 100;
        document.getElementById('overdueBarRental').style.width = rentalShare.toFixed(1) + '%';
        document.getElementById('overdueBarLate').style.width = (100 - rentalShare).toFixed(1) + '%';
        setText('overdueBarLeftLabel', '100% of rental period elapsed (' + rental.Duration + ')');
        setText('overdueBarRightLabel', '+' + formatSpan(calc.overdueMs) + ' overdue');
    }

    // --- Returned ---
    // Reached from the table (Returned rows) and right after Ongoing / Overdue -> Mark as Returned.
    function openReturnModal(rental, triggerEl) {
        if (!rental) {
            return;
        }
        if (flow.rental !== rental) {
            flow.rental = rental;
            flow.trigger = triggerEl || null;
        }
        flow.returnTo = null;
        flow.returnFocus = null;

        fillRentalSummary('return', rental);
        var isOwner = isLenderRole(rental);
        elements.ownerReturnConditionPanel.hidden = !isOwner;
        elements.borrowerReturnWaiting.hidden = isOwner;
        document.getElementById('returnOwnerFinalConfirmation').hidden = !isOwner;
        elements.btnReturnReportDispute.hidden = !isOwner;
        elements.btnReturnConfirm.hidden = !isOwner;
        setText('returnModalDescription', isOwner
            ? "The item has been returned and is waiting for your final confirmation."
            : "You submitted the return. The owner will inspect the item and confirm the rental.");
        var statusEl = elements.ownerReturnConditionStatus;
        var badgeEl = document.getElementById('ownerReturnConditionBadge');
        var confirmCondBtn = elements.btnOwnerConfirmReturnedCondition;
        statusEl.classList.remove('rm-condition-status--confirmed');
        if (rental.OwnerReturnConditionConfirmed) {
            var isDamaged = rental.OwnerReturnCondition === 'DAMAGED';
            statusEl.textContent = isDamaged
                ? 'This return was previously marked damaged. Report a dispute before closing the rental.'
                : 'Condition saved. You can now mark this rental as completed.';
            if (!isDamaged) statusEl.classList.add('rm-condition-status--confirmed');
            statusEl.hidden = false;
            if (badgeEl) badgeEl.hidden = false;
            confirmCondBtn.innerHTML = '<span aria-hidden="true">&#10003;</span><span>Condition Saved</span>';
        } else {
            statusEl.textContent = '';
            statusEl.hidden = true;
            if (badgeEl) badgeEl.hidden = true;
            confirmCondBtn.textContent = 'Confirm item condition';
        }
        elements.ownerReturnCondition.disabled = !!rental.OwnerReturnConditionConfirmed;
        elements.ownerReturnConditionNotes.disabled = !!rental.OwnerReturnConditionConfirmed;
        confirmCondBtn.disabled = !!rental.OwnerReturnConditionConfirmed;
        if (rental.OwnerReturnConditionConfirmed) {
            var savedCondition = String(rental.OwnerReturnCondition || 'GOOD').toUpperCase();
            if (savedCondition === 'EXCELLENT') savedCondition = 'LIKE_NEW';
            if (savedCondition === 'POOR' || savedCondition === 'DAMAGED') savedCondition = 'HEAVY_USE';
            elements.ownerReturnCondition.value = savedCondition;
            elements.ownerReturnConditionNotes.value = rental.OwnerReturnConditionNotes || '';
        } else {
            elements.ownerReturnCondition.value = '';
            elements.ownerReturnConditionNotes.value = '';
        }
        setText('returnFeeBreakdown', rental.RentalFeeFormatted);
        syncPaymentUI(rental);
        setText('returnReturnedOn', rental.ReturnedAtFormatted || '—');
        setText('returnTiming', rental.ReturnOverdueMs > 0
            ? formatSpan(rental.ReturnOverdueMs) + ' after the expected return'
            : 'On time');

        // A rental that came back overdue also shows what the delay cost
        var lateRow = document.getElementById('returnLateRow');
        if (rental.WasOverdue) {
            setText('returnLateText', formatSpan(rental.ReturnOverdueMs) + ' past the expected return');
            setText('returnLateFee', formatPeso(rental.LateFee));
            lateRow.style.display = '';
        } else {
            lateRow.style.display = 'none';
        }

        showFlowModal(elements.returnModal, elements.btnCloseReturnModal);
    }

    // --- Shared confirmation step (Mark as Completed / Mark as Resolved) ---
    var CONFIRM_STEPS = {
        completed: {
            title: 'Mark as Completed?',
            text: 'Confirm that the item came back in good condition and the rental is finished.',
            result: 'The rental moves to Completed and the booking is closed.',
            ok: '\u2713 Mark as Completed',
            from: ['Returned']
        },
        resolved: {
            title: 'Mark as Resolved?',
            text: 'Confirm that you and the borrower have settled the reported issue.',
            result: 'The dispute is closed and the rental moves to Completed.',
            ok: '\u2713 Mark as Resolved',
            from: ['Disputed']
        }
    };
    var confirmKind = null;

    function openStatusConfirm(kind, returnToModal, returnFocusEl) {
        var rental = flow.rental;
        var step = CONFIRM_STEPS[kind];
        if (!rental || !step || step.from.indexOf(rental.Status) === -1) {
            return;
        }

        confirmKind = kind;
        setText('statusConfirmTitle', step.title);
        setText('statusConfirmText', step.text);
        setText('statusConfirmResult', step.result);
        setText('statusConfirmRequestId', rental.RequestId);
        setText('statusConfirmItemName', rental.ItemName);
        setText('statusConfirmBorrower', 'Borrower: ' + rental.BorrowerName);
        setThumb('statusConfirmThumb', rental.ItemImageUrl, rental.ItemName);
        elements.btnStatusConfirmOk.textContent = step.ok;

        flow.returnTo = returnToModal || null;
        flow.returnFocus = returnFocusEl || null;
        showFlowModal(elements.statusConfirmModal, elements.btnStatusConfirmCancel);
    }

    function runStatusConfirm() {
        var rental = flow.rental;
        var step = CONFIRM_STEPS[confirmKind];
        // Ignore a second click (or a stale dialog): the record must still be in the expected status
        if (!rental || !step || step.from.indexOf(rental.Status) === -1) {
            return;
        }

        if (confirmKind === 'completed') {
            if (!rental.CanManageRequest) {
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.warning('Only the owner can confirm the returned item and complete this rental.', 'Owner Action Only');
                }
                return;
            }
            if (rental.CanManageRequest && !rental.OwnerReturnConditionConfirmed) {
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.warning('Inspect and confirm the returned item condition first.', 'Condition Inspection Required');
                }
                return;
            }
            if (rental.CanManageRequest && rental.OwnerReturnCondition === 'DAMAGED') {
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.warning('This item was marked damaged. Report a dispute instead of completing the rental.', 'Dispute Required');
                }
                return;
            }
            postRentalAction('data-return-url', rental.BookingObjectId, function (result) {
                if (!result || !result.ok) {
                    if (window.UniShareUI && window.UniShareUI.toast) {
                        window.UniShareUI.toast.error(result && result.message ? result.message : 'Return confirmation could not be saved.', 'Completion Failed');
                    }
                    return;
                }
                window.location.reload();
            });
        } else if (confirmKind === 'resolved') {
            if (window.UniShareUI && window.UniShareUI.toast) {
                window.UniShareUI.toast.info('Only an administrator can resolve a dispute. Use Dispute Management to review and close it.', 'Admin Resolution Required');
            }
        }
    }

    // Returned -> Completed (Mark as Completed) and Disputed -> Completed (Mark as Resolved)
    function markCompleted(rental, fromDispute) {
        var requestId = rental.RequestId;
        rental.CompletedAtFormatted = formatDateTime(new Date());
        if (fromDispute) {
            rental.DisputeResolved = true;
        }
        rental.Status = 'Completed';
        updateSummaryCards();
        confirmKind = null;
        endFlow(false);
        applyAllFiltersAndPaginate();
        focusViewButton(requestId);
    }

    // --- Dispute ---
    function getDisputeRadios() {
        return elements.disputeCategories.querySelectorAll('input[name="disputeCategory"]');
    }

    function syncDisputeTiles() {
        var radios = getDisputeRadios();
        for (var i = 0; i < radios.length; i++) {
            var tile = radios[i].parentNode;
            if (radios[i].checked) {
                tile.classList.add('is-selected');
            } else {
                tile.classList.remove('is-selected');
            }
        }
    }

    function releaseDisputeImages() {
        for (var i = 0; i < disputeImages.length; i++) {
            if (window.URL && URL.revokeObjectURL) {
                URL.revokeObjectURL(disputeImages[i].url);
            }
        }
        disputeImages = [];
    }

    function resetDisputeForm() {
        var radios = getDisputeRadios();
        for (var i = 0; i < radios.length; i++) {
            radios[i].checked = false;
        }
        syncDisputeTiles();
        elements.disputeDescription.value = '';
        elements.disputeDescription.classList.remove('is-invalid');
        elements.disputeCategoryError.style.display = 'none';
        elements.disputeDescError.style.display = 'none';
        showDisputeImageError('');
        releaseDisputeImages();
        elements.disputeImageInput.value = '';
        renderDisputeImages();
    }

    function openDisputeModal(returnToModal, returnFocusEl) {
        var rental = flow.rental;
        if (!rental || (rental.Status !== 'Ongoing' && rental.Status !== 'Overdue' && rental.Status !== 'Returned')) {
            return;
        }

        setText('disputeRequestId', rental.RequestId);
        setText('disputeItemCategory', rental.Category);
        setText('disputeItemName', rental.ItemName);
        setText('disputeBorrower', ownerLine(rental) + '  |  Borrower: ' + rental.BorrowerName);
        setText('disputeSchedule', rental.HandoverScheduleFormatted + '  \u2192  ' + rental.ExpectedReturnFormatted);
        setThumb('disputeItemThumb', rental.ItemImageUrl, rental.ItemName);
        resetDisputeForm();

        flow.returnTo = returnToModal || null;
        flow.returnFocus = returnFocusEl || null;
        showFlowModal(elements.disputeModal, getDisputeRadios()[0]);
    }

    function showDisputeImageError(message) {
        elements.disputeImageError.textContent = message || '';
        elements.disputeImageError.style.display = message ? 'block' : 'none';
    }

    function formatFileSize(bytes) {
        if (bytes >= 1024 * 1024) {
            return (bytes / (1024 * 1024)).toFixed(1) + ' MB';
        }
        return Math.max(1, Math.round(bytes / 1024)) + ' KB';
    }

    function handleDisputeFiles(fileList) {
        var files = Array.prototype.slice.call(fileList || []);
        var problems = [];
        var overLimit = false;

        for (var i = 0; i < files.length; i++) {
            var f = files[i];
            if (!/^image\//i.test(f.type)) {
                problems.push('"' + f.name + '" is not an image.');
            } else if (f.size > MAX_IMAGE_BYTES) {
                problems.push('"' + f.name + '" is larger than 5 MB.');
            } else if (disputeImages.length >= MAX_DISPUTE_IMAGES) {
                overLimit = true;
            } else {
                disputeImages.push({ file: f, url: URL.createObjectURL(f) });
            }
        }

        if (overLimit) {
            problems.unshift('You can upload a maximum of ' + MAX_DISPUTE_IMAGES + ' images.');
        }
        showDisputeImageError(problems.join(' '));
        renderDisputeImages();
    }

    function removeDisputeImage(index) {
        if (isNaN(index) || index < 0 || index >= disputeImages.length) {
            return;
        }
        if (window.URL && URL.revokeObjectURL) {
            URL.revokeObjectURL(disputeImages[index].url);
        }
        disputeImages.splice(index, 1);
        showDisputeImageError('');
        renderDisputeImages();
        if (disputeImages.length < MAX_DISPUTE_IMAGES) {
            elements.btnDisputeUpload.focus();
        }
    }

    // Built with DOM methods (not innerHTML) because file names are user supplied
    function renderDisputeImages() {
        var box = elements.disputeImagePreviews;
        box.innerHTML = '';

        for (var i = 0; i < disputeImages.length; i++) {
            var item = disputeImages[i];

            var card = document.createElement('div');
            card.className = 'rm-image-preview';

            var thumb = document.createElement('div');
            thumb.className = 'rm-image-preview-item';
            var img = document.createElement('img');
            img.src = item.url;
            img.alt = 'Evidence image ' + (i + 1) + ': ' + item.file.name;
            thumb.appendChild(img);

            var remove = document.createElement('button');
            remove.type = 'button';
            remove.className = 'rm-image-preview-remove';
            remove.setAttribute('data-index', String(i));
            remove.setAttribute('aria-label', 'Remove ' + item.file.name);
            remove.innerHTML = '&times;';
            thumb.appendChild(remove);

            var name = document.createElement('span');
            name.className = 'rm-image-preview-name';
            name.title = item.file.name;
            name.textContent = item.file.name;

            var size = document.createElement('span');
            size.className = 'rm-image-preview-size';
            size.textContent = formatFileSize(item.file.size);

            card.appendChild(thumb);
            card.appendChild(name);
            card.appendChild(size);
            box.appendChild(card);
        }

        var count = disputeImages.length;
        var full = count >= MAX_DISPUTE_IMAGES;
        elements.disputeImageCount.textContent = count + '/' + MAX_DISPUTE_IMAGES + ' images added';
        elements.btnDisputeUpload.disabled = full;
        if (full) {
            elements.btnDisputeUpload.classList.add('is-full');
        } else {
            elements.btnDisputeUpload.classList.remove('is-full');
        }
        elements.disputeUploadTitle.textContent = full ? 'Limit reached (' + count + '/' + MAX_DISPUTE_IMAGES + ')' : 'Click to upload images';
        elements.disputeUploadSub.textContent = full ? 'Remove an image to upload another' : count + ' of ' + MAX_DISPUTE_IMAGES + ' added';
    }

    function submitDispute() {
        var rental = flow.rental;
        if (!rental || (rental.Status !== 'Ongoing' && rental.Status !== 'Overdue' && rental.Status !== 'Returned')) {
            return;
        }

        var chosen = null;
        var radios = getDisputeRadios();
        for (var i = 0; i < radios.length; i++) {
            if (radios[i].checked) {
                chosen = radios[i];
                break;
            }
        }
        var description = elements.disputeDescription.value.replace(/^\s+|\s+$/g, '');

        var firstInvalid = null;
        if (!chosen) {
            elements.disputeCategoryError.style.display = 'block';
            firstInvalid = radios[0];
        }
        if (!description) {
            elements.disputeDescError.style.display = 'block';
            elements.disputeDescription.classList.add('is-invalid');
            firstInvalid = firstInvalid || elements.disputeDescription;
        }
        if (disputeImages.length > MAX_DISPUTE_IMAGES) {
            showDisputeImageError('You can upload a maximum of ' + MAX_DISPUTE_IMAGES + ' images.');
            firstInvalid = firstInvalid || elements.btnDisputeUpload;
        }
        if (firstInvalid) {
            firstInvalid.focus();
            return;
        }

        var root = document.querySelector('.my-rentals-page');
        var token = document.querySelector('input[name="__RequestVerificationToken"]');
        var form = new FormData();
        form.append('id', rental.BookingObjectId || '');
        form.append('reason', chosen.value);
        form.append('details', description);
        if (token) form.append('__RequestVerificationToken', token.value);
        disputeImages.forEach(function (entry) { form.append('evidenceFiles', entry.file, entry.file.name); });
        elements.btnDisputeSubmit.disabled = true;
        fetch(root.getAttribute('data-dispute-url'), { method: 'POST', credentials: 'same-origin', body: form })
            .then(function (response) { return response.json(); })
            .then(function (result) {
                elements.btnDisputeSubmit.disabled = false;
                if (!result || !result.ok) {
                    if (window.UniShareUI && window.UniShareUI.toast) {
                        window.UniShareUI.toast.error(result && result.message ? result.message : 'The dispute could not be submitted.', 'Dispute Failed');
                    }
                    return;
                }
                window.location.reload();
            })
            .catch(function () {
                elements.btnDisputeSubmit.disabled = false;
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.error('The dispute could not be saved. Refresh and try again.', 'Dispute Failed');
                }
            });
    }

    function bindFlowModalEvents() {
        // Pending details
        elements.btnClosePendingDetails.addEventListener('click', function (e) {
            e.preventDefault();
            endFlow(true);
        });
        elements.btnPendingAccept.addEventListener('click', function (e) {
            e.preventDefault();
            openAcceptModal();
        });
        elements.btnPendingDecline.addEventListener('click', function (e) {
            e.preventDefault();
            openDeclineModal();
        });

        // Accept
        elements.btnAcceptCancel.addEventListener('click', function (e) {
            e.preventDefault();
            cancelConfirmation();
        });
        elements.btnAcceptConfirm.addEventListener('click', function (e) {
            e.preventDefault();
            confirmAccept();
        });

        // Decline
        elements.btnCloseDeclineModal.addEventListener('click', function (e) {
            e.preventDefault();
            cancelConfirmation();
        });
        elements.btnDeclineCancel.addEventListener('click', function (e) {
            e.preventDefault();
            cancelConfirmation();
        });
        elements.btnDeclineConfirm.addEventListener('click', function (e) {
            e.preventDefault();
            confirmDecline();
        });
        var radios = getDeclineRadios();
        for (var r = 0; r < radios.length; r++) {
            radios[r].addEventListener('change', function () {
                elements.declineReasonError.style.display = 'none';
                syncDeclineLabels();
            });
        }

        // Ongoing
        elements.btnCloseOngoingModal.addEventListener('click', function (e) {
            e.preventDefault();
            endFlow(true);
        });
        elements.btnOngoingClose.addEventListener('click', function (e) {
            e.preventDefault();
            endFlow(true);
        });
        if (elements.btnOngoingReportOverdue) {
            elements.btnOngoingReportOverdue.addEventListener('click', function (e) {
                e.preventDefault();
                openDisputeModal(elements.ongoingModal, elements.btnOngoingReportOverdue);
            });
        }

        // Overdue
        elements.btnCloseOverdueModal.addEventListener('click', function (e) {
            e.preventDefault();
            endFlow(true);
        });
        elements.btnOverdueClose.addEventListener('click', function (e) {
            e.preventDefault();
            endFlow(true);
        });
        if (elements.btnOverdueReportOverdue) {
            elements.btnOverdueReportOverdue.addEventListener('click', function (e) {
                e.preventDefault();
                openDisputeModal(elements.overdueModal, elements.btnOverdueReportOverdue);
            });
        }

        // Return
        elements.btnCloseReturnModal.addEventListener('click', function (e) {
            e.preventDefault();
            endFlow(true);
        });
        elements.btnReturnClose.addEventListener('click', function (e) {
            e.preventDefault();
            endFlow(true);
        });
        elements.btnReturnReportDispute.addEventListener('click', function (e) {
            e.preventDefault();
            openDisputeModal(elements.returnModal, elements.btnReturnReportDispute);
        });
        elements.btnReturnConfirm.addEventListener('click', function (e) {
            e.preventDefault();
            openStatusConfirm('completed', elements.returnModal, elements.btnReturnConfirm);
        });
        elements.btnOwnerConfirmReturnedCondition.addEventListener('click', function (e) {
            e.preventDefault();
            var rental = flow.rental;
            var condition = elements.ownerReturnCondition.value;
            if (!rental || !rental.CanManageRequest || !condition) {
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.warning('Select the returned item condition before confirming.', 'Condition Required');
                }
                return;
            }
            elements.btnOwnerConfirmReturnedCondition.disabled = true;
            postRentalAction('data-condition-url', rental.BookingObjectId, function (result) {
                if (!result || !result.ok) {
                    elements.btnOwnerConfirmReturnedCondition.disabled = false;
                    if (window.UniShareUI && window.UniShareUI.toast) {
                        window.UniShareUI.toast.error(result && result.message ? result.message : 'The item condition could not be saved.', 'Save Failed');
                    }
                    return;
                }
                rental.OwnerReturnConditionConfirmed = true;
                rental.OwnerReturnCondition = condition;
                rental.OwnerReturnConditionNotes = elements.ownerReturnConditionNotes.value;
                elements.ownerReturnCondition.disabled = true;
                elements.ownerReturnConditionNotes.disabled = true;
                elements.ownerReturnConditionStatus.classList.add('rm-condition-status--confirmed');
                elements.ownerReturnConditionStatus.hidden = false;
                elements.ownerReturnConditionStatus.textContent = 'Condition saved. You can now mark this rental as completed.';
                var badgeEl = document.getElementById('ownerReturnConditionBadge');
                if (badgeEl) badgeEl.hidden = false;
                elements.btnOwnerConfirmReturnedCondition.innerHTML = '<span aria-hidden="true">&#10003;</span><span>Condition Saved</span>';
            }, { phase: 'RETURN', condition: condition, notes: elements.ownerReturnConditionNotes.value });
        });

        // Accepted
        elements.btnCloseAcceptedModal.addEventListener('click', function (e) {
            e.preventDefault();
            endFlow(true);
        });
        elements.btnAcceptedCancelRental.addEventListener('click', function (e) {
            e.preventDefault();
            cancelAcceptedRental();
        });
        elements.btnAcceptedConfirmHandover.addEventListener('click', function (e) {
            e.preventDefault();
            confirmHandover();
        });
        var ownerHandoverCondEl = document.getElementById('ownerHandoverCondition');
        if (ownerHandoverCondEl) {
            ownerHandoverCondEl.addEventListener('change', function () {
                syncAcceptedHandoverButtonState(flow.rental);
            });
        }
        ['btnAcceptedConfirmPayment', 'btnOngoingConfirmPayment', 'btnOverdueConfirmPayment', 'btnReturnConfirmPayment'].forEach(function (btnId) {
            var payBtn = document.getElementById(btnId);
            if (payBtn) {
                payBtn.addEventListener('click', function (e) {
                    e.preventDefault();
                    confirmCashPayment(flow.rental, payBtn);
                });
            }
        });
        var counterForm = document.getElementById('disputedCounterForm');
        if (counterForm) {
            counterForm.addEventListener('submit', function (e) {
                e.preventDefault();
                var rental = flow.rental;
                if (!rental) return;
                var stmtEl = document.getElementById('disputedCounterStatement');
                var statement = stmtEl ? stmtEl.value.trim() : '';
                if (!statement) {
                    if (window.UniShareUI && window.UniShareUI.toast) {
                        window.UniShareUI.toast.warning('Please enter your counter-statement before submitting.', 'Counter-Statement Required');
                    }
                    if (stmtEl) stmtEl.focus();
                    return;
                }
                var files = counterPhotoUploader.getFiles();
                if (files.length > 5) {
                    if (window.UniShareUI && window.UniShareUI.toast) {
                        window.UniShareUI.toast.warning('Upload no more than 5 supporting photos.', 'Too Many Files');
                    }
                    return;
                }
                var root = document.querySelector('.my-rentals-page');
                var token = document.querySelector('input[name="__RequestVerificationToken"]');
                var fd = new FormData();
                fd.append('id', rental.BookingObjectId || '');
                fd.append('statement', statement);
                if (token) fd.append('__RequestVerificationToken', token.value);
                for (var k = 0; k < files.length; k++) {
                    fd.append('evidenceFiles', files[k], files[k].name);
                }
                var submitBtn = document.getElementById('btnSubmitCounterStatement');
                if (submitBtn) {
                    submitBtn.disabled = true;
                    submitBtn.textContent = 'Submitting…';
                }
                fetch(root.getAttribute('data-counter-url'), { method: 'POST', credentials: 'same-origin', body: fd })
                    .then(function (r) { return r.json(); })
                    .then(function (result) {
                        if (submitBtn) {
                            submitBtn.disabled = false;
                            submitBtn.textContent = 'Submit Counter-Statement';
                        }
                        if (!result || !result.ok) {
                            if (window.UniShareUI && window.UniShareUI.toast) {
                                window.UniShareUI.toast.error(result && result.message ? result.message : 'Counter-statement could not be submitted.', 'Submission Failed');
                            }
                            return;
                        }
                        rental.RespondentStatement = result.respondentStatement || statement;
                        rental.RespondentSubmittedAtFormatted = result.respondentSubmittedAtFormatted || '';
                        rental.RespondentEvidenceUrls = result.respondentEvidenceUrls || [];
                        renderDisputeCounterSection(rental);
                        if (window.UniShareUI && window.UniShareUI.toast) {
                            window.UniShareUI.toast.success(result.message || 'Counter-statement submitted.', 'Counter-Statement Saved');
                        }
                    })
                    .catch(function () {
                        if (submitBtn) {
                            submitBtn.disabled = false;
                            submitBtn.textContent = 'Submit Counter-Statement';
                        }
                        if (window.UniShareUI && window.UniShareUI.toast) {
                            window.UniShareUI.toast.error('Could not submit counter-statement. Refresh and try again.', 'Network Error');
                        }
                    });
            });
        }
        if (elements.btnAcceptedReportNoShow) {
            elements.btnAcceptedReportNoShow.addEventListener('click', function (e) {
                e.preventDefault();
                openNoShowModal();
            });
        }
        if (elements.btnCloseNoShowModal) {
            elements.btnCloseNoShowModal.addEventListener('click', function (e) {
                e.preventDefault();
                cancelConfirmation();
            });
        }
        if (elements.btnNoShowCancel) {
            elements.btnNoShowCancel.addEventListener('click', function (e) {
                e.preventDefault();
                cancelConfirmation();
            });
        }
        if (elements.btnNoShowSubmit) {
            elements.btnNoShowSubmit.addEventListener('click', function (e) {
                e.preventDefault();
                submitNoShowReport();
            });
        }

        // Declined (view only)
        elements.btnCloseDeclinedModal.addEventListener('click', function (e) {
            e.preventDefault();
            endFlow(true);
        });
        elements.btnDeclinedClose.addEventListener('click', function (e) {
            e.preventDefault();
            endFlow(true);
        });

        // Disputed
        elements.btnCloseDisputedModal.addEventListener('click', function (e) {
            e.preventDefault();
            endFlow(true);
        });
        elements.btnDisputedClose.addEventListener('click', function (e) {
            e.preventDefault();
            endFlow(true);
        });
        if (elements.btnDisputedResolve) elements.btnDisputedResolve.addEventListener('click', function (e) {
            e.preventDefault();
            openStatusConfirm('resolved', elements.disputedModal, elements.btnDisputedResolve);
        });

        // Completed (view only)
        elements.btnCloseCompletedModal.addEventListener('click', function (e) {
            e.preventDefault();
            endFlow(true);
        });
        elements.btnCompletedClose.addEventListener('click', function (e) {
            e.preventDefault();
            endFlow(true);
        });

        // Shared confirmation step
        elements.btnStatusConfirmCancel.addEventListener('click', function (e) {
            e.preventDefault();
            cancelConfirmation();
        });
        elements.btnStatusConfirmOk.addEventListener('click', function (e) {
            e.preventDefault();
            runStatusConfirm();
        });

        // Dispute
        elements.btnCloseDisputeModal.addEventListener('click', function (e) {
            e.preventDefault();
            cancelConfirmation();
        });
        elements.btnDisputeCancel.addEventListener('click', function (e) {
            e.preventDefault();
            cancelConfirmation();
        });
        elements.btnDisputeSubmit.addEventListener('click', function (e) {
            e.preventDefault();
            submitDispute();
        });
        elements.disputeCategories.addEventListener('change', function () {
            syncDisputeTiles();
            elements.disputeCategoryError.style.display = 'none';
        });
        elements.disputeDescription.addEventListener('input', function () {
            if (elements.disputeDescription.value.replace(/^\s+|\s+$/g, '')) {
                elements.disputeDescError.style.display = 'none';
                elements.disputeDescription.classList.remove('is-invalid');
            }
        });
        elements.btnDisputeUpload.addEventListener('click', function (e) {
            e.preventDefault();
            if (disputeImages.length < MAX_DISPUTE_IMAGES) {
                elements.disputeImageInput.click();
            }
        });
        elements.disputeImageInput.addEventListener('change', function () {
            handleDisputeFiles(this.files);
            this.value = '';
        });
        elements.disputeImagePreviews.addEventListener('click', function (e) {
            var btn = findAncestorWithClass(e.target, 'rm-image-preview-remove', elements.disputeImagePreviews);
            if (btn) {
                e.preventDefault();
                removeDisputeImage(parseInt(btn.getAttribute('data-index'), 10));
            }
        });
        window.addEventListener('beforeunload', function () {
            releaseDisputeImages();
        });

        // Click on the dark backdrop dismisses a modal. The mouse must go down AND up on the
        // backdrop, so selecting text inside the dialog and releasing outside does not close it.
        var modals = getFlowModals();
        for (var i = 0; i < modals.length; i++) {
            (function (modalEl) {
                var downOnBackdrop = false;
                modalEl.addEventListener('mousedown', function (e) {
                    downOnBackdrop = (e.target === modalEl);
                });
                modalEl.addEventListener('click', function (e) {
                    // The Dispute form holds typed text and images, so a stray backdrop click must not discard it
                    if (e.target === modalEl && downOnBackdrop && modalEl !== elements.disputeModal) {
                        dismissFlowModal(modalEl);
                    }
                    downOnBackdrop = false;
                });
            })(modals[i]);
        }
    }

    // -------------------------------------------------------------------------
    // Refresh: reload the data and put the page back to its initial state
    // -------------------------------------------------------------------------
    function refreshRentals() {
        if (isRefreshing) {
            return;
        }
        isRefreshing = true;
        elements.btnRefresh.classList.add('is-loading');
        elements.btnRefresh.setAttribute('aria-busy', 'true');

        var startedAt = new Date().getTime();

        fetchLatestPage(function (doc) {
            // Keep the spinner visible long enough to be noticed
            var wait = Math.max(0, 450 - (new Date().getTime() - startedAt));
            setTimeout(function () {
                if (doc) {
                    applyFetchedPage(doc);
                }
                resetToInitialState();
                elements.btnRefresh.classList.remove('is-loading');
                elements.btnRefresh.removeAttribute('aria-busy');
                isRefreshing = false;
            }, wait);
        });
    }

    // Re-requests this same page from the server and hands back the parsed document.
    // Calls back with null when the request or parsing fails (the page still resets).
    function fetchLatestPage(callback) {
        var done = false;
        function finish(doc) {
            if (!done) {
                done = true;
                callback(doc);
            }
        }

        try {
            var url = window.location.pathname + window.location.search;
            url += (url.indexOf('?') === -1 ? '?' : '&') + '_=' + new Date().getTime();

            var xhr = new XMLHttpRequest();
            xhr.open('GET', url, true);
            xhr.onreadystatechange = function () {
                if (xhr.readyState !== 4) {
                    return;
                }
                if (xhr.status >= 200 && xhr.status < 300) {
                    try {
                        finish(new DOMParser().parseFromString(xhr.responseText, 'text/html'));
                    } catch (parseErr) {
                        finish(null);
                    }
                } else {
                    finish(null);
                }
            };
            xhr.send();
        } catch (err) {
            finish(null);
        }
    }

    function applyFetchedPage(doc) {
        var rawEl = doc.getElementById('myRentalsRawData');
        if (!rawEl || !rawEl.textContent) {
            return;
        }

        var list;
        try {
            list = JSON.parse(rawEl.textContent.trim());
        } catch (err) {
            return;
        }
        if (Object.prototype.toString.call(list) !== '[object Array]') {
            return;
        }
        state.allRentals = list;

        // Keep the four overview numbers in sync with the fresh response
        updateSummaryCards();
    }

    function resetToInitialState() {
        hideDetailsModal();
        detailsTrigger = null;
        endFlow(false);
        hideFilterModal();

        state.appliedStatuses = DEFAULT_STATUSES.slice();
        state.appliedDate = 'All Time';
        state.appliedSearch = '';
        state.currentPage = 1;
        confirmKind = null;

        elements.searchInput.value = '';
        elements.searchClear.style.display = 'none';
        elements.dateFilter.value = 'All Time';

        syncModalCheckboxes(state.appliedStatuses);
        updateModalCount();
        updateFilterBadge();
        updateSummaryCards();
        applyAllFiltersAndPaginate();
    }

    function scrollToTable() {
        var container = document.querySelector('.my-rentals-table-section');
        if (container && typeof container.scrollIntoView === 'function') {
            container.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
        }
    }

    // Run on DOM ready
    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();

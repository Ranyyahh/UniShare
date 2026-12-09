(function () {
    'use strict';

    var root = document.getElementById('arPageRoot');
    if (!root) return;

    var searchInput = document.getElementById('arSearchInput');
    var statusSelect = document.getElementById('arStatusFilter');
    var resetBtn = document.getElementById('arResetBtn');
    var recordCount = document.getElementById('arRecordCount');
    var noMatchRow = document.getElementById('arNoMatchesRow');

    var revokeModal = document.getElementById('arRevokeModal');
    var revokeIdInput = document.getElementById('arRevokeId');
    var revokeSummary = document.getElementById('arRevokeSummary');
    var revokeNotes = document.getElementById('arRevokeNotes');

    var issueModal = document.getElementById('arIssueModal');
    var issueType = document.getElementById('arIssueType');
    var issueDays = document.getElementById('arIssueDays');

    var activeTypeTab = 'all';
    var pager = window.UniShareAdminPagination
        ? window.UniShareAdminPagination.create({
            footer: document.getElementById('arPaginationFooter'),
            noun: { singular: 'record', plural: 'records' },
            pageSize: 8
        })
        : null;

    function syncTabs(key) {
        activeTypeTab = (key || 'all').toLowerCase();
        root.querySelectorAll('[data-ar-tab]').forEach(function (t) {
            t.classList.toggle('is-active', (t.getAttribute('data-ar-tab') || 'all').toLowerCase() === activeTypeTab);
        });
    }

    function applyFilters(resetPage) {
        if (resetPage !== false && pager) pager.resetPage();
        var q = (searchInput ? searchInput.value : '').trim().toLowerCase();
        var stFilter = (statusSelect ? statusSelect.value : '').trim().toUpperCase();
        var rows = Array.prototype.slice.call(root.querySelectorAll('tr.ar-row'));
        var matched = [];

        rows.forEach(function (row) {
            var type = (row.getAttribute('data-type') || '').toUpperCase();
            var status = (row.getAttribute('data-status') || '').toUpperCase();
            var keywords = (row.getAttribute('data-keywords') || '').toLowerCase();

            var tabMatch = true;
            if (activeTypeTab === 'warning') tabMatch = type.indexOf('WARN') >= 0;
            else if (activeTypeTab === 'suspension') tabMatch = type.indexOf('SUSPEN') >= 0;
            else if (activeTypeTab === 'ban') tabMatch = type.indexOf('BAN') >= 0;
            else if (activeTypeTab === 'revoked') tabMatch = status === 'REVOKED';
            else if (activeTypeTab === 'active') tabMatch = status === 'ACTIVE';
            else if (activeTypeTab === 'blocking') tabMatch = status === 'ACTIVE' && (type.indexOf('SUSPEN') >= 0 || type.indexOf('BAN') >= 0);
            else if (activeTypeTab === 'closed') tabMatch = status === 'REVOKED' || status === 'EXPIRED';

            var stMatch = !stFilter || status === stFilter;
            var qMatch = !q || keywords.indexOf(q) !== -1;

            if (tabMatch && stMatch && qMatch) {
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
        if (recordCount) recordCount.textContent = visible + (visible === 1 ? ' Record' : ' Records');
    }

    root.addEventListener('click', function (e) {
        var tab = e.target.closest('[data-ar-tab]');
        if (tab) {
            syncTabs(tab.getAttribute('data-ar-tab'));
            applyFilters();
            return;
        }

        var kpi = e.target.closest('[data-ar-kpi-filter]');
        if (kpi) {
            syncTabs(kpi.getAttribute('data-ar-kpi-filter'));
            applyFilters();
            return;
        }

        var revokeBtn = e.target.closest('[data-ar-open-revoke]');
        if (revokeBtn && revokeModal) {
            var id = revokeBtn.getAttribute('data-id') || '';
            var student = revokeBtn.getAttribute('data-student') || 'this student';
            var typeLabel = revokeBtn.getAttribute('data-type-label') || 'restriction';
            if (revokeIdInput) revokeIdInput.value = id;
            if (revokeSummary) revokeSummary.textContent = 'Lift the active ' + typeLabel + ' for ' + student + ' and log an audit note.';
            if (revokeNotes) revokeNotes.value = '';
            revokeModal.showModal();
            return;
        }

        if (e.target.closest('#arOpenIssueBtn') && issueModal) {
            issueModal.showModal();
        }
    });

    if (issueType && issueDays) {
        issueType.addEventListener('change', function () {
            issueDays.required = issueType.value === 'TEMPORARY_SUSPENSION';
        });
    }

    [revokeModal, issueModal].forEach(function (modal) {
        if (!modal) return;
        modal.querySelectorAll('[data-ar-close]').forEach(function (btn) {
            btn.addEventListener('click', function () { modal.close(); });
        });
        modal.addEventListener('click', function (e) {
            if (e.target === modal) modal.close();
        });
    });

    if (searchInput) searchInput.addEventListener('input', applyFilters);
    if (statusSelect) statusSelect.addEventListener('change', applyFilters);
    if (resetBtn) {
        resetBtn.addEventListener('click', function () {
            if (searchInput) searchInput.value = '';
            if (statusSelect) statusSelect.value = '';
            syncTabs('all');
            applyFilters();
        });
    }

    applyFilters(true);
}());

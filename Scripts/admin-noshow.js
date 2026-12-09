(function () {
    'use strict';

    var root = document.getElementById('nsPageRoot');
    if (!root) return;

    var searchInput = document.getElementById('nsSearchInput');
    var roleSelect = document.getElementById('nsRoleFilter');
    var resetBtn = document.getElementById('nsResetBtn');
    var recordCount = document.getElementById('nsRecordCount');
    var noMatchRow = document.getElementById('nsNoMatchesRow');

    var overlay = document.getElementById('nsDrawerOverlay');
    var drawer = document.getElementById('nsDrawerPanel');
    var activeStatusFilter = '';
    var pager = window.UniShareAdminPagination
        ? window.UniShareAdminPagination.create({
            footer: document.getElementById('nsPaginationFooter'),
            noun: { singular: 'report', plural: 'reports' },
            pageSize: 8
        })
        : null;

    function esc(str) {
        var d = document.createElement('div');
        d.textContent = str == null ? '' : String(str);
        return d.innerHTML;
    }

    function syncTabs(status) {
        activeStatusFilter = (status || '').toUpperCase();
        root.querySelectorAll('[data-ns-tab]').forEach(function (tab) {
            tab.classList.toggle('is-active', (tab.getAttribute('data-ns-tab') || '').toUpperCase() === activeStatusFilter);
        });
    }

    function applyFilters(resetPage) {
        if (resetPage !== false && pager) pager.resetPage();
        var q = (searchInput ? searchInput.value : '').trim().toLowerCase();
        var role = (roleSelect ? roleSelect.value : '').trim().toUpperCase();
        var rows = Array.prototype.slice.call(root.querySelectorAll('tr.ns-row'));
        var matched = [];

        rows.forEach(function (row) {
            var st = (row.getAttribute('data-status') || '').toUpperCase();
            var subjectRole = (row.getAttribute('data-subject-role') || '').toUpperCase();
            var keywords = (row.getAttribute('data-keywords') || '').toLowerCase();

            var matchStatus = !activeStatusFilter || st === activeStatusFilter;
            var matchRole = !role || subjectRole === role;
            var matchSearch = !q || keywords.indexOf(q) !== -1;

            if (matchStatus && matchRole && matchSearch) {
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

        if (noMatchRow) {
            noMatchRow.style.display = (rows.length > 0 && visible === 0) ? '' : 'none';
        }
        if (recordCount) {
            recordCount.textContent = visible + (visible === 1 ? ' Report' : ' Reports');
        }
    }

    function closeDrawer() {
        if (overlay) overlay.style.display = 'none';
        if (drawer) {
            drawer.style.display = 'none';
            drawer.innerHTML = '';
        }
        document.body.style.overflow = '';
    }

    function openDrawer(row) {
        if (!row || !drawer || !overlay) return;

        var id = row.getAttribute('data-id') || '';
        var item = row.getAttribute('data-item') || 'Rental Item';
        var bkgRef = row.getAttribute('data-bkg-ref') || '';
        var location = row.getAttribute('data-location') || 'Campus Handover Point';
        var fee = row.getAttribute('data-fee') || '—';
        var scheduled = row.getAttribute('data-scheduled') || 'Not specified';
        var reportedAt = row.getAttribute('data-reported-at') || '';
        var graceDelta = row.getAttribute('data-grace') || 'Reported after schedule';
        var reporterName = row.getAttribute('data-reporter') || 'Reporter';
        var reporterRole = row.getAttribute('data-reporter-role-label') || 'Participant';
        var subjectName = row.getAttribute('data-subject') || 'Student';
        var subjectRole = row.getAttribute('data-subject-role-label') || 'Student';
        var reason = row.getAttribute('data-reason') || 'No reason provided.';
        var status = row.getAttribute('data-status') || 'PENDING';
        var adminNotes = row.getAttribute('data-admin-notes') || '';
        var priorStrikes = Number(row.getAttribute('data-strikes') || 0);
        var historyJson = row.getAttribute('data-history') || '[]';
        var evidenceJson = row.getAttribute('data-evidence') || '[]';
        var canReview = row.getAttribute('data-can-review') === 'true';

        var history = [];
        var evidence = [];
        try { history = JSON.parse(historyJson); } catch (e) { history = []; }
        try { evidence = JSON.parse(evidenceJson); } catch (e) { evidence = []; }

        var tokenEl = document.querySelector('#nsAntiForgeryTemplate input[name="__RequestVerificationToken"]');
        var tokenVal = tokenEl ? tokenEl.value : '';
        var reviewUrl = root.getAttribute('data-review-url') || '/NoShowReports/Review';

        var statusPillClass = status === 'CONFIRMED' ? 'ns-pill--confirmed'
            : (status === 'REJECTED' ? 'ns-pill--rejected' : 'ns-pill--pending');
        var statusLabel = status === 'REJECTED' ? 'DECLINED' : status;

        var consequenceHtml = priorStrikes === 0
            ? '<div class="ns-consequence-banner"><strong>Consequence Preview:</strong> Confirming this report will immediately cancel Booking <strong>' + esc(bkgRef) + '</strong> and issue <strong>Warning #1</strong> to <strong>' + esc(subjectName) + '</strong>.</div>'
            : '<div class="ns-consequence-banner ns-consequence-banner--high"><strong>Repeat Offender Alert:</strong> <strong>' + esc(subjectName) + '</strong> already has <strong>' + priorStrikes + ' prior warning(s)/incident(s)</strong>. Confirming cancels Booking <strong>' + esc(bkgRef) + '</strong> and logs a repeat no-show strike.</div>';

        var historyHtml = history.length
            ? history.map(function (h) {
                return '<div class="ns-history-item"><span><strong>' + esc(h.type) + '</strong> &middot; ' + esc(h.reason) + '</span><span style="color:#94A3B8;white-space:nowrap;">' + esc(h.date) + '</span></div>';
            }).join('')
            : '<div class="ns-history-item"><span style="color:#94A3B8;">No prior warnings or account restrictions recorded for this student.</span></div>';

        var evidenceHtml = evidence.length
            ? '<div style="display:flex;flex-wrap:wrap;gap:8px;margin-top:6px;">' + evidence.map(function (url) {
                return '<a href="' + esc(url) + '" target="_blank" rel="noopener" style="display:block;width:90px;height:72px;border-radius:8px;overflow:hidden;border:1px solid rgba(255,255,255,0.12);"><img src="' + esc(url) + '" alt="Evidence" style="width:100%;height:100%;object-fit:cover;"/></a>';
            }).join('') + '</div>'
            : '<p style="margin:6px 0 0;color:#94A3B8;font-size:12px;">No supporting photo attachments uploaded; verify scheduled handover vs. report timestamp above.</p>';

        var actionsHtml = canReview
            ? '<form method="post" action="' + esc(reviewUrl) + '" id="nsDrawerDecisionForm">' +
              '<input type="hidden" name="__RequestVerificationToken" value="' + esc(tokenVal) + '" />' +
              '<input type="hidden" name="id" value="' + esc(id) + '" />' +
              '<div style="margin-bottom:12px;">' +
              '<label class="ns-mini-box__label" for="nsAdminReviewNote" style="margin-bottom:6px;">Admin Review Note</label>' +
              '<textarea id="nsAdminReviewNote" name="notes" class="ns-textarea" maxlength="1000" placeholder="Summarize verification findings, grace-period check, or reason for decision...">' + esc(adminNotes) + '</textarea>' +
              '</div>' +
              '<div class="ns-drawer-actions">' +
              '<button type="submit" name="confirm" value="true" class="ns-btn ns-btn--confirm" data-confirm="Confirm this no-show incident and cancel booking ' + esc(bkgRef) + '?" data-confirm-title="Confirm No-Show Incident" data-confirm-ok="Confirm & Cancel Booking" data-confirm-variant="danger">Confirm No-Show &amp; Cancel Booking</button>' +
              '<button type="submit" name="confirm" value="false" class="ns-btn ns-btn--decline" data-confirm="Decline this no-show report?" data-confirm-title="Decline No-Show Report" data-confirm-ok="Decline Report" data-confirm-variant="warning">Decline Report</button>' +
              '</div></form>'
            : '<div class="ns-mini-box"><span class="ns-mini-box__label">Recorded Admin Decision Note</span><span class="ns-mini-box__val" style="font-weight:500;">' + esc(adminNotes || 'Reviewed by administrator.') + '</span></div>';

        drawer.innerHTML =
            '<header class="ns-drawer__head">' +
            '<div>' +
            '<div style="display:flex;align-items:center;gap:8px;flex-wrap:wrap;">' +
            '<span class="ns-bkg-chip">' + esc(bkgRef) + '</span>' +
            '<span class="ns-pill ' + statusPillClass + '">' + esc(statusLabel) + '</span>' +
            '</div>' +
            '<h2 class="ns-drawer__title">' + esc(item) + '</h2>' +
            '<p class="ns-drawer__sub">' + esc(location) + ' &bull; Fee at stake: ' + esc(fee) + '</p>' +
            '</div>' +
            '<button type="button" class="ns-drawer__close" id="nsDrawerCloseBtn" aria-label="Close adjudication drawer">&times;</button>' +
            '</header>' +
            '<div class="ns-drawer__body">' +
            '<section class="ns-section">' +
            '<h3 class="ns-section__label">Handover &amp; Grace-Period Timeline</h3>' +
            '<div class="ns-timeline-grid">' +
            '<div class="ns-mini-box"><span class="ns-mini-box__label">Scheduled Handover</span><span class="ns-mini-box__val">' + esc(scheduled) + '</span></div>' +
            '<div class="ns-mini-box"><span class="ns-mini-box__label">Report Submitted</span><span class="ns-mini-box__val">' + esc(reportedAt) + '</span></div>' +
            '<div class="ns-mini-box"><span class="ns-mini-box__label">Timing Check</span><span class="ns-mini-box__val">' + esc(graceDelta) + '</span></div>' +
            '</div></section>' +
            '<section class="ns-section">' +
            '<h3 class="ns-section__label">Parties &amp; Warning History</h3>' +
            '<div class="ns-parties-grid">' +
            '<div class="ns-party-box"><span class="ns-mini-box__label">Reported By</span><strong style="color:#F8FAFC;font-size:14px;">' + esc(reporterName) + '</strong><span style="color:#94A3B8;font-size:12px;">' + esc(reporterRole) + '</span></div>' +
            '<div class="ns-party-box"><span class="ns-mini-box__label">Reported Student (Subject)</span><strong style="color:#F8FAFC;font-size:14px;">' + esc(subjectName) + '</strong><span style="color:#94A3B8;font-size:12px;">' + esc(subjectRole) + ' &bull; ' + priorStrikes + ' prior warning(s)</span></div>' +
            '</div>' +
            '<div class="ns-history-list">' + historyHtml + '</div>' +
            '</section>' +
            '<section class="ns-section">' +
            '<h3 class="ns-section__label">Incident Statement &amp; Evidence</h3>' +
            '<div class="ns-mini-box"><span class="ns-mini-box__val" style="font-weight:500;line-height:1.5;">' + esc(reason) + '</span></div>' +
            evidenceHtml +
            '</section>' +
            '<section class="ns-section">' +
            '<h3 class="ns-section__label">Adjudication &amp; Consequence</h3>' +
            (canReview ? consequenceHtml : '') +
            actionsHtml +
            '</section>' +
            '</div>';

        overlay.style.display = 'block';
        drawer.style.display = 'flex';
        document.body.style.overflow = 'hidden';
    }

    root.addEventListener('click', function (e) {
        var copyBtn = e.target.closest('.ns-bkg-chip[data-copy]');
        if (copyBtn) {
            e.stopPropagation();
            var val = copyBtn.getAttribute('data-copy') || '';
            if (navigator.clipboard && navigator.clipboard.writeText) {
                navigator.clipboard.writeText(val).catch(function () { });
            }
            var orig = copyBtn.textContent;
            copyBtn.classList.add('is-copied');
            copyBtn.textContent = 'Copied!';
            setTimeout(function () {
                copyBtn.classList.remove('is-copied');
                copyBtn.textContent = orig;
            }, 1200);
            return;
        }

        var tabBtn = e.target.closest('[data-ns-tab]');
        if (tabBtn) {
            syncTabs(tabBtn.getAttribute('data-ns-tab'));
            applyFilters();
            return;
        }

        var kpiBtn = e.target.closest('[data-ns-kpi-filter]');
        if (kpiBtn) {
            syncTabs(kpiBtn.getAttribute('data-ns-kpi-filter'));
            applyFilters();
            return;
        }

        var reviewBtn = e.target.closest('[data-ns-open-drawer]');
        if (reviewBtn) {
            openDrawer(reviewBtn.closest('tr.ns-row'));
            return;
        }
    });

    if (searchInput) searchInput.addEventListener('input', applyFilters);
    if (roleSelect) roleSelect.addEventListener('change', applyFilters);
    if (resetBtn) {
        resetBtn.addEventListener('click', function () {
            if (searchInput) searchInput.value = '';
            if (roleSelect) roleSelect.value = '';
            syncTabs('');
            applyFilters();
        });
    }

    if (overlay) overlay.addEventListener('click', closeDrawer);
    if (drawer) {
        drawer.addEventListener('click', function (e) {
            if (e.target.closest('#nsDrawerCloseBtn')) closeDrawer();
        });
    }
    document.addEventListener('keydown', function (e) {
        if ((e.key === 'Escape' || e.keyCode === 27) && drawer && drawer.style.display !== 'none') {
            closeDrawer();
        }
    });

    applyFilters(true);
}());

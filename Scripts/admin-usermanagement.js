(function () {
    'use strict';

    var root = document.getElementById('umPageRoot');
    if (!root) return;

    var searchInput = document.getElementById('umSearchInput');
    var verifySelect = document.getElementById('umVerifyFilter');
    var restrictSelect = document.getElementById('umRestrictFilter');
    var resetBtn = document.getElementById('umResetBtn');
    var footerInfo = document.getElementById('umFooterInfo');
    var prevBtn = document.getElementById('umPrevPage');
    var nextBtn = document.getElementById('umNextPage');
    var pageLabel = document.getElementById('umPageLabel');
    var noMatchRow = document.getElementById('umNoMatchesRow');

    var overlay = document.getElementById('umDrawerOverlay');
    var drawer = document.getElementById('umDrawerPanel');

    var state = {
        tab: 'all',
        page: 1,
        pageSize: 10
    };

    function esc(str) {
        var d = document.createElement('div');
        d.textContent = str == null ? '' : String(str);
        return d.innerHTML;
    }

    function syncTabs(tabKey) {
        state.tab = (tabKey || 'all').toLowerCase();
        root.querySelectorAll('[data-um-tab]').forEach(function (t) {
            t.classList.toggle('is-active', (t.getAttribute('data-um-tab') || 'all').toLowerCase() === state.tab);
        });
    }

    function getMatchingRows() {
        var q = (searchInput ? searchInput.value : '').trim().toLowerCase();
        var ver = (verifySelect ? verifySelect.value : '').trim().toUpperCase();
        var res = (restrictSelect ? restrictSelect.value : '').trim().toUpperCase();
        var allRows = Array.prototype.slice.call(root.querySelectorAll('tr.um-row'));

        return allRows.filter(function (row) {
            var accStatus = (row.getAttribute('data-account') || '').toUpperCase();
            var verStatus = (row.getAttribute('data-verification') || '').toUpperCase();
            var resType = (row.getAttribute('data-restriction') || 'NONE').toUpperCase();
            var keywords = (row.getAttribute('data-keywords') || '').toLowerCase();

            var tabMatch = true;
            if (state.tab === 'active') tabMatch = accStatus === 'ACTIVE';
            else if (state.tab === 'pending') tabMatch = accStatus === 'PENDING' || verStatus === 'PENDING';
            else if (state.tab === 'restricted') tabMatch = resType !== 'NONE' || accStatus === 'SUSPENDED' || accStatus === 'BANNED' || accStatus === 'RESTRICTED';

            var verMatch = !ver || verStatus === ver;
            var resMatch = true;
            if (res === 'CLEAN') resMatch = resType === 'NONE';
            else if (res === 'WARNED') resMatch = resType.indexOf('WARN') >= 0;
            else if (res === 'SUSPENDED') resMatch = resType.indexOf('SUSPEN') >= 0 || resType.indexOf('BAN') >= 0 || accStatus === 'SUSPENDED' || accStatus === 'BANNED';

            var qMatch = !q || keywords.indexOf(q) !== -1;
            return tabMatch && verMatch && resMatch && qMatch;
        });
    }

    function renderPage() {
        var allRows = Array.prototype.slice.call(root.querySelectorAll('tr.um-row'));
        var matches = getMatchingRows();
        var total = matches.length;
        var totalPages = Math.max(1, Math.ceil(total / state.pageSize));
        state.page = Math.min(Math.max(1, state.page), totalPages);

        var startIdx = (state.page - 1) * state.pageSize;
        var endIdx = Math.min(startIdx + state.pageSize, total);

        allRows.forEach(function (r) { r.style.display = 'none'; });
        matches.slice(startIdx, endIdx).forEach(function (r) { r.style.display = ''; });

        if (noMatchRow) {
            noMatchRow.style.display = (allRows.length > 0 && total === 0) ? '' : 'none';
        }
        if (footerInfo) {
            footerInfo.textContent = total === 0
                ? 'Showing 0 of 0 students'
                : 'Showing ' + (startIdx + 1) + '–' + endIdx + ' of ' + total + ' students';
        }
        if (pageLabel) pageLabel.textContent = 'Page ' + state.page + ' of ' + totalPages;
        if (prevBtn) prevBtn.disabled = state.page <= 1;
        if (nextBtn) nextBtn.disabled = state.page >= totalPages;
    }

    function closeDrawer() {
        if (overlay) overlay.style.display = 'none';
        if (drawer) {
            drawer.style.display = 'none';
            drawer.innerHTML = '';
        }
        document.body.style.overflow = '';
    }

    function postAjax(url, bodyObj) {
        var tokenEl = document.querySelector('#umAntiForgeryTemplate input[name="__RequestVerificationToken"]');
        var token = tokenEl ? tokenEl.value : '';
        var params = ['__RequestVerificationToken=' + encodeURIComponent(token)];
        Object.keys(bodyObj || {}).forEach(function (k) {
            params.push(encodeURIComponent(k) + '=' + encodeURIComponent(bodyObj[k]));
        });
        return fetch(url, {
            method: 'POST',
            headers: {
                'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8',
                'Accept': 'application/json'
            },
            body: params.join('&'),
            credentials: 'same-origin'
        });
    }

    function pillHtml(text, tone) {
        return '<span class="um-pill um-pill--' + tone + '">' + esc(text) + '</span>';
    }

    function openDrawer(row) {
        if (!row || !drawer || !overlay) return;

        var id = row.getAttribute('data-id') || '';
        var name = row.getAttribute('data-name') || 'Student';
        var initials = row.getAttribute('data-initials') || 'ST';
        var email = row.getAttribute('data-email') || '';
        var studentNum = row.getAttribute('data-student-number') || '—';
        var joined = row.getAttribute('data-joined') || '—';
        var acc = row.getAttribute('data-account') || 'PENDING';
        var ver = row.getAttribute('data-verification') || 'PENDING';
        var resSummary = row.getAttribute('data-restriction-label') || 'None';
        var activeResId = row.getAttribute('data-active-res-id') || '';
        var canRevoke = row.getAttribute('data-can-revoke') === 'true';
        var listings = row.getAttribute('data-listings') || '0';
        var rentals = row.getAttribute('data-rentals') || '0';
        var warnings = row.getAttribute('data-warnings') || '0';

        var createUrl = root.getAttribute('data-create-restriction-url') || '/AccountRestriction/Create';
        var revokeUrl = root.getAttribute('data-revoke-restriction-url') || '/AccountRestriction/Revoke';
        var approveUrl = root.getAttribute('data-approve-student-url') || '/AdminStudentVerification/Approve';
        var historyUrl = root.getAttribute('data-history-url') || '/AccountRestriction';

        var tokenEl = document.querySelector('#umAntiForgeryTemplate input[name="__RequestVerificationToken"]');
        var tokenVal = tokenEl ? tokenEl.value : '';

        var accTone = acc === 'ACTIVE' ? 'emerald' : (acc === 'PENDING' ? 'amber' : 'rose');
        var verTone = ver === 'APPROVED' ? 'emerald' : (ver === 'PENDING' ? 'amber' : 'rose');
        var resTone = resSummary === 'None' ? 'muted' : (resSummary.indexOf('WARNING') >= 0 ? 'amber' : 'rose');

        var approveBtnHtml = ver !== 'APPROVED'
            ? '<button type="button" class="um-btn um-btn--emerald" id="umApproveStudentBtn" data-user-id="' + esc(id) + '">Approve &amp; Verify Student</button>'
            : '';

        var liftBtnHtml = (activeResId && canRevoke)
            ? '<button type="button" class="um-btn um-btn--amber" id="umLiftRestrictionBtn" data-res-id="' + esc(activeResId) + '">Lift Active Restriction</button>'
            : '';

        drawer.innerHTML =
            '<header class="um-drawer__head">' +
            '<div class="um-drawer__profile">' +
            '<div class="um-drawer__avatar">' + esc(initials) + '</div>' +
            '<div>' +
            '<h2 class="um-drawer__name">' + esc(name) + '</h2>' +
            '<p class="um-drawer__sub">' + esc(email) + ' &bull; ID: ' + esc(studentNum) + ' &bull; Joined ' + esc(joined) + '</p>' +
            '<div style="display:flex;flex-wrap:wrap;gap:6px;">' +
            pillHtml('Account: ' + acc, accTone) +
            pillHtml('Verification: ' + ver, verTone) +
            pillHtml('Restriction: ' + resSummary, resTone) +
            '</div></div></div>' +
            '<button type="button" class="um-drawer__close" id="umDrawerCloseBtn" aria-label="Close member drawer">&times;</button>' +
            '</header>' +
            '<div class="um-drawer__body">' +
            '<div id="umDrawerFeedback" class="um-feedback" style="display:none;"></div>' +
            '<section class="um-section">' +
            '<h3 class="um-section__label">Member Activity &amp; Trust Summary</h3>' +
            '<div class="um-trust-grid">' +
            '<div class="um-trust-box"><span>Listings</span><strong>' + esc(listings) + '</strong></div>' +
            '<div class="um-trust-box"><span>Rentals</span><strong>' + esc(rentals) + '</strong></div>' +
            '<div class="um-trust-box"><span>Warnings / Strikes</span><strong>' + esc(warnings) + '</strong></div>' +
            '<div class="um-trust-box"><span>Status</span><strong style="font-size:13px;margin-top:6px;">' + esc(resSummary) + '</strong></div>' +
            '</div>' +
            '<div class="um-quick-actions">' +
            approveBtnHtml +
            liftBtnHtml +
            '<a class="um-btn um-btn--quiet" href="' + esc(historyUrl) + '">View Restriction History &rarr;</a>' +
            '</div></section>' +
            '<section class="um-section">' +
            '<h3 class="um-section__label">Issue Warning or Account Restriction</h3>' +
            '<form method="post" action="' + esc(createUrl) + '" id="umAccountActionForm">' +
            '<input type="hidden" name="__RequestVerificationToken" value="' + esc(tokenVal) + '" />' +
            '<input type="hidden" name="userId" value="' + esc(id) + '" />' +
            '<div class="um-form-grid">' +
            '<label class="um-field">Action Type' +
            '<select class="um-select" name="type" id="umActionTypeSelect" style="width:100%;" required>' +
            '<option value="WARNING">Issue Formal Warning</option>' +
            '<option value="TEMPORARY_SUSPENSION">Temporary Suspension</option>' +
            '<option value="PERMANENT_BAN">Permanent Ban</option>' +
            '</select></label>' +
            '<label class="um-field">Suspension Duration (Days)' +
            '<input class="um-search-input" style="padding-left:12px;" type="number" name="days" id="umActionDaysInput" min="1" max="365" placeholder="Required if suspended" />' +
            '</label>' +
            '<label class="um-field um-field--full">Evidence &amp; Reason' +
            '<textarea class="um-textarea" name="reason" maxlength="1000" required placeholder="Summarize the policy violation, incident reference, or verification finding..."></textarea>' +
            '</label>' +
            '</div>' +
            '<div style="display:flex;justify-content:flex-end;gap:10px;margin-top:12px;">' +
            '<button type="button" class="um-btn um-btn--quiet" id="umDrawerCancelBtn">Cancel</button>' +
            '<button type="submit" class="um-btn um-btn--rose">Record Account Action</button>' +
            '</div></form></section>' +
            '</div>';

        var typeSelect = document.getElementById('umActionTypeSelect');
        var daysInput = document.getElementById('umActionDaysInput');
        if (typeSelect && daysInput) {
            typeSelect.addEventListener('change', function () {
                daysInput.required = typeSelect.value === 'TEMPORARY_SUSPENSION';
            });
        }

        var approveBtn = document.getElementById('umApproveStudentBtn');
        if (approveBtn) {
            approveBtn.addEventListener('click', async function () {
                var confirmed = window.UniShareUI
                    ? await window.UniShareUI.confirm({
                        title: 'Approve & Verify Student',
                        message: 'Approve and verify ' + name + ' on UniShare?',
                        confirmText: 'Approve Student',
                        cancelText: 'Cancel',
                        variant: 'success'
                    })
                    : false;
                if (!confirmed) return;
                approveBtn.disabled = true;
                postAjax(approveUrl, { id: id }).then(function (r) {
                    if (!r.ok) throw new Error('Verification approval failed.');
                    window.location.reload();
                }).catch(function (err) {
                    var fb = document.getElementById('umDrawerFeedback');
                    if (fb) {
                        fb.textContent = err.message;
                        fb.classList.add('is-error');
                        fb.style.display = 'block';
                    }
                    approveBtn.disabled = false;
                });
            });
        }

        var liftBtn = document.getElementById('umLiftRestrictionBtn');
        if (liftBtn) {
            liftBtn.addEventListener('click', async function () {
                var confirmed = window.UniShareUI
                    ? await window.UniShareUI.confirm({
                        title: 'Lift Active Restriction',
                        message: 'Lift the active restriction for ' + name + '?',
                        confirmText: 'Lift Restriction',
                        cancelText: 'Cancel',
                        variant: 'warning'
                    })
                    : false;
                if (!confirmed) return;
                liftBtn.disabled = true;
                postAjax(revokeUrl, { id: activeResId, notes: 'Lifted from User Management directory.' }).then(function (r) {
                    if (!r.ok) throw new Error('Could not revoke restriction.');
                    window.location.reload();
                }).catch(function (err) {
                    var fb = document.getElementById('umDrawerFeedback');
                    if (fb) {
                        fb.textContent = err.message;
                        fb.classList.add('is-error');
                        fb.style.display = 'block';
                    }
                    liftBtn.disabled = false;
                });
            });
        }

        overlay.style.display = 'block';
        drawer.style.display = 'flex';
        document.body.style.overflow = 'hidden';
    }

    root.addEventListener('click', function (e) {
        var tab = e.target.closest('[data-um-tab]');
        if (tab) {
            syncTabs(tab.getAttribute('data-um-tab'));
            state.page = 1;
            renderPage();
            return;
        }

        var kpi = e.target.closest('[data-um-kpi-filter]');
        if (kpi) {
            syncTabs(kpi.getAttribute('data-um-kpi-filter'));
            state.page = 1;
            renderPage();
            return;
        }

        var actionBtn = e.target.closest('[data-um-open-drawer]');
        if (actionBtn) {
            e.stopPropagation();
            openDrawer(actionBtn.closest('tr.um-row'));
            return;
        }

        var row = e.target.closest('tr.um-row');
        if (row) {
            openDrawer(row);
        }
    });

    if (searchInput) {
        searchInput.addEventListener('input', function () {
            state.page = 1;
            renderPage();
        });
    }
    if (verifySelect) {
        verifySelect.addEventListener('change', function () {
            state.page = 1;
            renderPage();
        });
    }
    if (restrictSelect) {
        restrictSelect.addEventListener('change', function () {
            state.page = 1;
            renderPage();
        });
    }
    if (resetBtn) {
        resetBtn.addEventListener('click', function (e) {
            if (searchInput && searchInput.value) {
                // Allow server search reset cleanly if query param was set
                return;
            }
            e.preventDefault();
            if (searchInput) searchInput.value = '';
            if (verifySelect) verifySelect.value = '';
            if (restrictSelect) restrictSelect.value = '';
            syncTabs('all');
            state.page = 1;
            renderPage();
        });
    }

    if (prevBtn) prevBtn.addEventListener('click', function () { state.page--; renderPage(); });
    if (nextBtn) nextBtn.addEventListener('click', function () { state.page++; renderPage(); });

    if (overlay) overlay.addEventListener('click', closeDrawer);
    if (drawer) {
        drawer.addEventListener('click', function (e) {
            if (e.target.closest('#umDrawerCloseBtn') || e.target.closest('#umDrawerCancelBtn')) {
                closeDrawer();
            }
        });
    }
    document.addEventListener('keydown', function (e) {
        if ((e.key === 'Escape' || e.keyCode === 27) && drawer && drawer.style.display !== 'none') {
            closeDrawer();
        }
    });

    renderPage();
}());

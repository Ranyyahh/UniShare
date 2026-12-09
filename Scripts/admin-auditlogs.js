(function () {
    'use strict';

    var root = document.getElementById('alPageRoot');
    if (!root) return;

    var searchInput = document.getElementById('alSearchInput');
    var actorSelect = document.getElementById('alActorFilter');
    var moduleSelect = document.getElementById('alModuleFilter');
    var dateInput = document.getElementById('alDateFilter');
    var resetBtn = document.getElementById('alResetBtn');
    var exportBtn = document.getElementById('alExportCsvBtn');
    var recordCount = document.getElementById('alRecordCount');
    var noMatchRow = document.getElementById('alNoMatchesRow');

    var modal = document.getElementById('alInspectModal');
    var modalSub = document.getElementById('alInspectSub');
    var modalPre = document.getElementById('alInspectJson');
    var copyJsonBtn = document.getElementById('alCopyJsonBtn');
    var pager = window.UniShareAdminPagination
        ? window.UniShareAdminPagination.create({
            footer: document.getElementById('alPaginationFooter'),
            noun: { singular: 'event', plural: 'events' },
            pageSize: 8
        })
        : null;

    function applyFilters(resetPage) {
        if (resetPage !== false && pager) pager.resetPage();
        var q = (searchInput ? searchInput.value : '').trim().toLowerCase();
        var actorFilter = (actorSelect ? actorSelect.value : '').trim().toUpperCase();
        var moduleFilter = (moduleSelect ? moduleSelect.value : '').trim().toUpperCase();
        var dateFilter = (dateInput ? dateInput.value : '').trim();

        var rows = Array.prototype.slice.call(root.querySelectorAll('tr.al-row'));
        var matched = [];

        rows.forEach(function (row) {
            var actorRole = (row.getAttribute('data-actor-role') || '').toUpperCase();
            var mod = (row.getAttribute('data-module') || '').toUpperCase();
            var dateIso = row.getAttribute('data-date') || '';
            var keywords = (row.getAttribute('data-keywords') || '').toLowerCase();

            var actorMatch = !actorFilter || actorRole === actorFilter;
            var modMatch = !moduleFilter || mod === moduleFilter;
            var dateMatch = !dateFilter || dateIso === dateFilter;
            var qMatch = !q || keywords.indexOf(q) !== -1;

            if (actorMatch && modMatch && dateMatch && qMatch) {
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
        if (recordCount) recordCount.textContent = visible + (visible === 1 ? ' Event' : ' Events');
    }

    function exportVisibleCsv() {
        var rows = Array.prototype.slice.call(root.querySelectorAll('tr.al-row')).filter(function (r) {
            return r.getAttribute('data-filtered-match') !== 'false';
        });

        var lines = ['Timestamp,Actor,Role,Action,EntityType,EntityId,Details'];
        rows.forEach(function (r) {
            var payload = {};
            try { payload = JSON.parse(r.getAttribute('data-json') || '{}'); } catch (e) { payload = {}; }
            var fields = [
                payload.timestamp || '',
                payload.actorName || '',
                payload.actorRole || '',
                payload.action || '',
                payload.entityType || '',
                payload.entityId || '',
                payload.summary || ''
            ].map(function (v) {
                return '"' + String(v).replace(/"/g, '""') + '"';
            });
            lines.push(fields.join(','));
        });

        var blob = new Blob([lines.join('\r\n')], { type: 'text/csv;charset=utf-8;' });
        var url = URL.createObjectURL(blob);
        var a = document.createElement('a');
        a.href = url;
        a.download = 'unishare-audit-logs-' + new Date().toISOString().slice(0, 10) + '.csv';
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        URL.revokeObjectURL(url);
    }

    root.addEventListener('click', function (e) {
        var kpi = e.target.closest('[data-al-kpi]');
        if (kpi) {
            var kind = kpi.getAttribute('data-al-kpi');
            if (kind === 'admin' && actorSelect) actorSelect.value = 'ADMIN';
            else if (kind === 'student' && actorSelect) actorSelect.value = 'STUDENT';
            else if (kind === 'today' && dateInput) dateInput.value = root.getAttribute('data-today') || '';
            else {
                if (actorSelect) actorSelect.value = '';
                if (dateInput) dateInput.value = '';
            }
            applyFilters();
            return;
        }

        var copyChip = e.target.closest('.al-record-chip[data-copy]');
        if (copyChip) {
            var val = copyChip.getAttribute('data-copy') || '';
            if (navigator.clipboard && navigator.clipboard.writeText) {
                navigator.clipboard.writeText(val).catch(function () { });
            }
            var span = copyChip.querySelector('span');
            if (span) {
                var orig = span.textContent;
                copyChip.classList.add('is-copied');
                span.textContent = 'Copied!';
                setTimeout(function () {
                    copyChip.classList.remove('is-copied');
                    span.textContent = orig;
                }, 1200);
            }
            return;
        }

        var inspectBtn = e.target.closest('[data-al-inspect]');
        if (inspectBtn && modal) {
            var row = inspectBtn.closest('tr.al-row');
            var rawJson = row ? row.getAttribute('data-json') : '{}';
            var parsed = {};
            try { parsed = JSON.parse(rawJson || '{}'); } catch (ex) { parsed = {}; }
            if (modalSub) modalSub.textContent = (parsed.action || 'EVENT') + ' · ' + (parsed.timestamp || '');
            if (modalPre) modalPre.textContent = JSON.stringify(parsed, null, 2);
            modal.showModal();
        }
    });

    if (modal) {
        modal.querySelectorAll('[data-al-close]').forEach(function (btn) {
            btn.addEventListener('click', function () { modal.close(); });
        });
        modal.addEventListener('click', function (e) {
            if (e.target === modal) modal.close();
        });
    }

    if (copyJsonBtn && modalPre) {
        copyJsonBtn.addEventListener('click', function () {
            if (navigator.clipboard && navigator.clipboard.writeText) {
                navigator.clipboard.writeText(modalPre.textContent || '').catch(function () { });
            }
            var orig = copyJsonBtn.textContent;
            copyJsonBtn.textContent = 'Copied JSON!';
            setTimeout(function () { copyJsonBtn.textContent = orig; }, 1200);
        });
    }

    if (exportBtn) exportBtn.addEventListener('click', exportVisibleCsv);
    if (searchInput) searchInput.addEventListener('input', applyFilters);
    if (actorSelect) actorSelect.addEventListener('change', applyFilters);
    if (moduleSelect) moduleSelect.addEventListener('change', applyFilters);
    if (dateInput) dateInput.addEventListener('change', applyFilters);
    if (resetBtn) {
        resetBtn.addEventListener('click', function (e) {
            if (searchInput && searchInput.value) {
                return;
            }
            e.preventDefault();
            if (searchInput) searchInput.value = '';
            if (actorSelect) actorSelect.value = '';
            if (moduleSelect) moduleSelect.value = '';
            if (dateInput) dateInput.value = '';
            applyFilters();
        });
    }

    applyFilters(true);
}());

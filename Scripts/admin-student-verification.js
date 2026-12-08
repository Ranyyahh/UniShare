(function () {
    'use strict';
    document.addEventListener('DOMContentLoaded', function () {
        var page = document.querySelector('.asv-page');
        if (!page) return;
        var endpoint = page.dataset.endpoint, approveUrl = page.dataset.approveUrl, rejectUrl = page.dataset.rejectUrl;
        var search = document.getElementById('asvSearchInput'), status = document.getElementById('asvStatusSelect');
        var body = document.getElementById('asvTableBody'), pagination = page.querySelector('[data-asv-pagination]');
        var paginationInfo = page.querySelector('[data-asv-pagination-info]'), countLabel = page.querySelector('[data-asv-selected-count]');
        var feedback = page.querySelector('[data-asv-feedback]'), currentPage = 1, pageSize = 10, totalPages = 1, totalRows = 0, currentStudent = null, currentRows = [], timer = null, requestSequence = 0;
        var overlay = document.getElementById('asvModalOverlay'), modal = document.getElementById('asvModalContainer');
        var lightbox = document.getElementById('asvLightbox'), lightboxBody = document.getElementById('asvLightboxBody');
        var rejectPanel = document.getElementById('asvRejectPanel'), rejectReasonInput = document.getElementById('asvRejectReasonInput');
        var nextBtn = document.getElementById('btnNextPending');
        var statusConfig = { PENDING: ['Pending', 'asv-pill--pending'], APPROVED: ['Approved', 'asv-pill--approved'], REJECTED: ['Rejected', 'asv-pill--rejected'] };

        function text(node, value) { if (node) node.textContent = value == null || value === '' ? '—' : String(value); }
        function showFeedback(message, error) { if (!feedback) return; feedback.hidden = !message; feedback.textContent = message || ''; feedback.classList.toggle('is-error', !!error); }
        function setState(message) { body.innerHTML = ''; var row = document.createElement('tr'), cell = document.createElement('td'); cell.colSpan = 8; cell.className = 'asv-table__state'; cell.textContent = message; row.appendChild(cell); body.appendChild(row); }

        function syncTabs() {
            var val = (status ? status.value : 'PENDING').toUpperCase();
            page.querySelectorAll('[data-asv-tab]').forEach(function (tab) {
                tab.classList.toggle('is-active', (tab.getAttribute('data-asv-tab') || '').toUpperCase() === val);
            });
        }

        function updateStats(stats) {
            var tot = Number(stats.total || 0), pend = Number(stats.pending || 0), app = Number(stats.approved || 0), rej = Number(stats.rejected || 0);
            text(page.querySelector('[data-kpi-total]'), tot.toLocaleString());
            text(page.querySelector('[data-kpi-pending]'), pend.toLocaleString());
            text(page.querySelector('[data-kpi-approved]'), app.toLocaleString());
            text(page.querySelector('[data-kpi-rejected]'), rej.toLocaleString());
            text(page.querySelector('[data-tab-count="all"]'), tot.toLocaleString());
            text(page.querySelector('[data-tab-count="pending"]'), pend.toLocaleString());
            text(page.querySelector('[data-tab-count="approved"]'), app.toLocaleString());
            text(page.querySelector('[data-tab-count="rejected"]'), rej.toLocaleString());
        }

        function makeCell(row, value, className) { var cell = document.createElement('td'); if (className) cell.className = className; cell.textContent = value || '—'; row.appendChild(cell); return cell; }

        function renderRows(rows) {
            currentRows = rows || [];
            body.innerHTML = '';
            if (!rows.length) { setState(search.value.trim() ? 'No applications match your search and selected status.' : 'No applications found for this status.'); return; }
            rows.forEach(function (student) {
                var row = document.createElement('tr'); row.className = 'clickable-row'; row.tabIndex = 0; row.setAttribute('role', 'button'); row.setAttribute('aria-label', 'Inspect ' + student.name);
                makeCell(row, student.studentId || '—', 'asv-td--id');

                var person = document.createElement('td'), wrap = document.createElement('div'), avatar = document.createElement('span'), details = document.createElement('div'), name = document.createElement('div'), course = document.createElement('div');
                wrap.className = 'asv-student-cell'; avatar.className = 'asv-avatar asv-avatar--indigo'; avatar.setAttribute('aria-hidden', 'true'); avatar.textContent = student.initials || 'ST';
                details.className = 'asv-student-cell__details'; name.className = 'asv-student-cell__name'; name.textContent = student.name || 'Student';
                course.className = 'asv-student-cell__course'; course.textContent = [student.program, student.yearLevel, student.section].filter(Boolean).join(' · ') || 'QCU Student';
                details.appendChild(name); details.appendChild(course); wrap.appendChild(avatar); wrap.appendChild(details); person.appendChild(wrap); row.appendChild(person);

                var campusTd = document.createElement('td'), campusBadge = document.createElement('span');
                campusBadge.className = 'asv-campus-badge';
                campusBadge.textContent = student.campus || 'QCU Campus';
                campusTd.appendChild(campusBadge);
                row.appendChild(campusTd);

                var docsTd = document.createElement('td'), docsPill = document.createElement('span');
                var hasId = !!(student.documents && student.documents.id && student.documents.id.url);
                var hasForm = !!(student.documents && student.documents.form && student.documents.form.url);
                if (hasId && hasForm) {
                    docsPill.className = 'asv-doc-pill asv-doc-pill--ready';
                    docsPill.textContent = 'Student ID & COR';
                } else if (hasId || hasForm) {
                    docsPill.className = 'asv-doc-pill asv-doc-pill--ready';
                    docsPill.textContent = hasId ? 'Student ID Attached' : 'COR Attached';
                } else {
                    docsPill.className = 'asv-doc-pill asv-doc-pill--missing';
                    docsPill.textContent = 'Missing Document';
                }
                docsTd.appendChild(docsPill);
                row.appendChild(docsTd);

                makeCell(row, student.email, 'asv-td--muted');
                makeCell(row, student.date, 'asv-td--muted');

                var statusCell = document.createElement('td'), badge = document.createElement('span'), conf = statusConfig[student.status] || [student.status, 'asv-pill--pending'];
                badge.className = 'asv-pill ' + conf[1]; badge.textContent = conf[0]; statusCell.appendChild(badge); row.appendChild(statusCell);

                var actionCell = document.createElement('td'); actionCell.className = 'asv-td--right'; var inspect = document.createElement('button'); inspect.type = 'button'; inspect.className = 'asv-btn-open-dossier'; inspect.textContent = 'Inspect';
                inspect.addEventListener('click', function (e) { e.stopPropagation(); openDossier(student); }); actionCell.appendChild(inspect); row.appendChild(actionCell);
                row.addEventListener('click', function () { openDossier(student); });
                row.addEventListener('keydown', function (e) { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); openDossier(student); } });
                body.appendChild(row);
            });
        }

        function renderPagination(pageNumber) {
            pagination.innerHTML = '';
            var first = totalRows === 0 ? 0 : ((pageNumber - 1) * pageSize + 1), last = Math.min(pageNumber * pageSize, totalRows);
            paginationInfo.textContent = 'Showing ' + first + '–' + last + ' of ' + totalRows + ' submissions';
            countLabel.textContent = 'Showing ' + totalRows + ' Records';
            function button(label, target, disabled, active) {
                var b = document.createElement('button'); b.type = 'button'; b.className = 'asv-pagination__btn' + (active ? ' is-active' : '') + (disabled ? ' asv-pagination__btn--ghost' : ''); b.textContent = label; b.disabled = disabled;
                if (!disabled && target !== pageNumber) b.addEventListener('click', function () { load(target); });
                pagination.appendChild(b);
            }
            button('Previous', pageNumber - 1, pageNumber <= 1, false);
            var start = Math.max(1, Math.min(pageNumber - 2, totalPages - 4)), end = Math.min(totalPages, start + 4);
            for (var i = start; i <= end; i++) button(String(i), i, false, i === pageNumber);
            button('Next', pageNumber + 1, pageNumber >= totalPages, false);
        }

        function load(requestedPage, preserveFeedback) {
            currentPage = requestedPage || 1; var requestId = ++requestSequence; if (!preserveFeedback) showFeedback('', false); setState('Loading student applications…');
            var query = '?status=' + encodeURIComponent(status.value) + '&search=' + encodeURIComponent(search.value.trim()) + '&page=' + currentPage + '&pageSize=' + pageSize;
            fetch(endpoint + query, { credentials: 'same-origin', headers: { Accept: 'application/json' } }).then(function (response) {
                if (!response.ok) throw new Error('Student applications could not be loaded. Try again.'); return response.json();
            }).then(function (result) {
                if (requestId !== requestSequence) return;
                if (!result || !result.success) throw new Error(result && result.message || 'Student applications could not be loaded.');
                currentPage = result.page; totalPages = result.totalPages; totalRows = result.total; updateStats(result.stats); renderRows(result.data || []); renderPagination(currentPage);
            }).catch(function (error) { if (requestId !== requestSequence) return; setState('Applications are unavailable.'); showFeedback(error.message, true); pagination.innerHTML = ''; paginationInfo.textContent = 'Unable to load records'; countLabel.textContent = 'Records unavailable'; });
        }

        function openLightbox(doc, label) {
            if (!lightbox || !lightboxBody || !doc || !doc.url) return;
            lightboxBody.innerHTML = '';
            if (doc.type === 'pdf') {
                var iframe = document.createElement('iframe'); iframe.src = doc.url; iframe.style.width = '100%'; iframe.style.height = '75vh'; iframe.style.border = '0'; lightboxBody.appendChild(iframe);
            } else {
                var img = document.createElement('img'); img.src = doc.url; img.alt = label; img.style.maxWidth = '100%'; img.style.maxHeight = '78vh'; img.style.objectFit = 'contain'; lightboxBody.appendChild(img);
            }
            lightbox.style.display = 'flex';
            lightbox.setAttribute('aria-hidden', 'false');
        }

        function closeLightbox() {
            if (!lightbox) return;
            lightbox.style.display = 'none';
            lightbox.setAttribute('aria-hidden', 'true');
            if (lightboxBody) lightboxBody.innerHTML = '';
        }

        function docElement(doc, label) {
            var section = document.createElement('section'); section.className = 'asv-real-document';
            var bar = document.createElement('div'); bar.className = 'asv-doc-toolbar';
            var heading = document.createElement('h4'); heading.textContent = label; bar.appendChild(heading);
            if (!doc || !doc.url) {
                section.appendChild(bar);
                var missing = document.createElement('p'); missing.className = 'asv-document-message'; missing.textContent = 'No ' + label.toLowerCase() + ' was submitted.'; section.appendChild(missing); return section;
            }
            var zoomBtn = document.createElement('button'); zoomBtn.type = 'button'; zoomBtn.className = 'asv-doc-zoom-btn'; zoomBtn.textContent = 'Expand / Zoom';
            zoomBtn.addEventListener('click', function () { openLightbox(doc, label); });
            bar.appendChild(zoomBtn);
            section.appendChild(bar);

            var loading = document.createElement('p'); loading.className = 'asv-document-message'; loading.textContent = 'Loading document preview…'; section.appendChild(loading);
            var frame;
            if (doc.type === 'pdf') { frame = document.createElement('iframe'); frame.src = doc.url; frame.title = label + ' document preview'; frame.loading = 'lazy'; }
            else { frame = document.createElement('img'); frame.src = doc.url; frame.alt = label + ' submitted by ' + (currentStudent ? currentStudent.name : 'student'); frame.style.cursor = 'zoom-in'; frame.addEventListener('click', function () { openLightbox(doc, label); }); }
            frame.className = 'asv-real-document__preview';
            frame.addEventListener('load', function () { if (loading.parentNode) loading.remove(); });
            frame.addEventListener('error', function () { section.innerHTML = ''; var failed = document.createElement('p'); failed.className = 'asv-document-message'; failed.textContent = label + ' could not be previewed. It may be missing or inaccessible.'; section.appendChild(failed); });
            section.appendChild(frame); var link = document.createElement('a'); link.href = doc.url; link.target = '_blank'; link.rel = 'noopener'; link.textContent = 'Open in new tab'; section.appendChild(link); return section;
        }

        function findNextPending() {
            if (!currentRows.length) return null;
            var currentId = currentStudent ? currentStudent.id : '';
            var passedCurrent = false;
            for (var i = 0; i < currentRows.length; i++) {
                if (currentRows[i].id === currentId) { passedCurrent = true; continue; }
                if (passedCurrent && currentRows[i].status === 'PENDING') return currentRows[i];
            }
            for (var j = 0; j < currentRows.length; j++) {
                if (currentRows[j].id !== currentId && currentRows[j].status === 'PENDING') return currentRows[j];
            }
            return null;
        }

        function openDossier(student) {
            currentStudent = student;
            text(page.querySelector('[data-dossier-kyc]'), 'Application ' + student.id);
            text(page.querySelector('[data-dossier-name]'), student.name);
            text(page.querySelector('[data-dossier-course]'), [student.program, student.yearLevel, student.section].filter(Boolean).join(' · ') || 'QCU Student');
            text(page.querySelector('[data-dossier-id-chip]'), 'Student ID: ' + (student.studentId || '—'));
            text(page.querySelector('[data-dossier-campus]'), student.campus || 'QCU Campus');
            text(page.querySelector('[data-dossier-email]'), student.email); text(page.querySelector('[data-dossier-phone]'), student.phone);
            text(page.querySelector('[data-dossier-registered]'), student.date); text(page.querySelector('[data-dossier-submitted]'), student.submittedAt);
            text(page.querySelector('[data-dossier-account-status]'), student.accountStatus); text(page.querySelector('[data-dossier-review-notes]'), student.reviewNotes);
            text(page.querySelector('[data-dossier-avatar]'), student.initials || 'ST');
            var pill = page.querySelector('[data-dossier-status-pill]'), cfg = statusConfig[student.status] || [student.status, 'asv-pill--pending']; pill.className = 'asv-pill ' + cfg[1]; pill.textContent = cfg[0];
            var docs = page.querySelector('.asv-doc-panel'); docs.innerHTML = '';
            docs.appendChild(docElement(student.documents && student.documents.id, 'QCU Student ID'));
            docs.appendChild(docElement(student.documents && student.documents.form, 'Certificate of Registration (COR)'));
            docs.appendChild(docElement(student.documents && student.documents.photo, '1×1 ID Photo'));

            if (rejectPanel) rejectPanel.hidden = true;
            if (rejectReasonInput) rejectReasonInput.value = student.reviewNotes || '';
            page.querySelectorAll('.asv-reason-chip').forEach(function (c) { c.classList.remove('is-selected'); });

            var pending = student.status === 'PENDING';
            var approveButton = page.querySelector('[data-asv-action="approve"]');
            var rejectButton = page.querySelector('[data-asv-action="reject"]');
            approveButton.hidden = !pending; approveButton.disabled = false;
            rejectButton.hidden = !pending; rejectButton.disabled = false;
            if (nextBtn) nextBtn.hidden = !findNextPending();

            overlay.style.display = 'block'; overlay.setAttribute('aria-hidden', 'false'); modal.style.display = 'flex'; modal.setAttribute('aria-hidden', 'false'); document.body.style.overflow = 'hidden';
        }

        function closeDossier() {
            overlay.style.display = 'none'; overlay.setAttribute('aria-hidden', 'true'); modal.style.display = 'none'; modal.setAttribute('aria-hidden', 'true'); document.body.style.overflow = ''; currentStudent = null;
            page.querySelector('[data-asv-action="approve"]').disabled = false;
            page.querySelector('[data-asv-action="reject"]').disabled = false;
        }

        function postDecision(url, reason) {
            if (!currentStudent || currentStudent.status !== 'PENDING') return;
            var token = page.querySelector('input[name="__RequestVerificationToken"]');
            var form = new URLSearchParams(); form.set('__RequestVerificationToken', token ? token.value : ''); form.set('id', currentStudent.id); if (reason != null) form.set('reason', reason);
            var button = page.querySelector('[data-asv-action="' + (reason == null ? 'approve' : 'reject') + '"]'); if (button) button.disabled = true;
            fetch(url, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8', Accept: 'application/json' }, body: form.toString() }).then(function (response) {
                return response.json().catch(function () { return { success: false, message: response.status === 409 ? 'This application has already been reviewed.' : 'The review could not be saved.' }; }).then(function (data) { if (!response.ok || !data.success) throw new Error(data.message || 'The review could not be saved.'); return data; });
            }).then(function (data) { closeDossier(); showFeedback(data.message, false); load(currentPage, true); }).catch(function (error) { showFeedback(error.message, true); if (button) button.disabled = false; });
        }

        page.querySelectorAll('[data-asv-tab]').forEach(function (tab) {
            tab.addEventListener('click', function () {
                if (status) status.value = tab.getAttribute('data-asv-tab') || 'ALL';
                syncTabs();
                load(1);
            });
        });

        document.getElementById('btnResetFilters').addEventListener('click', function () { search.value = ''; status.value = 'PENDING'; syncTabs(); load(1); });
        status.addEventListener('change', function () { syncTabs(); load(1); });
        search.addEventListener('input', function () { clearTimeout(timer); timer = setTimeout(function () { load(1); }, 250); });
        document.getElementById('btnAsvCloseModal').addEventListener('click', closeDossier); overlay.addEventListener('click', closeDossier);
        var closeLbBtn = document.getElementById('btnAsvCloseLightbox');
        if (closeLbBtn) closeLbBtn.addEventListener('click', closeLightbox);
        if (lightbox) lightbox.addEventListener('click', function (e) { if (e.target === lightbox) closeLightbox(); });

        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape') {
                if (lightbox && lightbox.style.display !== 'none') closeLightbox();
                else if (modal.style.display !== 'none') closeDossier();
            }
        });

        page.querySelector('[data-asv-action="approve"]').addEventListener('click', async function () {
            if (!currentStudent) return;
            var confirmed = window.UniShareUI
                ? await window.UniShareUI.confirm({
                    title: 'Approve Student Verification',
                    message: 'Approve ' + currentStudent.name + ' for UniShare?',
                    confirmText: 'Approve Student',
                    cancelText: 'Cancel',
                    variant: 'success'
                })
                : false;
            if (confirmed) postDecision(approveUrl, null);
        });

        page.querySelector('[data-asv-action="reject"]').addEventListener('click', function () {
            if (!currentStudent) return;
            if (rejectPanel) {
                rejectPanel.hidden = !rejectPanel.hidden;
                if (!rejectPanel.hidden && rejectReasonInput) rejectReasonInput.focus();
            }
        });

        page.querySelectorAll('.asv-reason-chip').forEach(function (chip) {
            chip.addEventListener('click', function () {
                page.querySelectorAll('.asv-reason-chip').forEach(function (c) { c.classList.remove('is-selected'); });
                chip.classList.add('is-selected');
                if (rejectReasonInput) rejectReasonInput.value = chip.getAttribute('data-asv-reason') || '';
            });
        });

        var cancelRejectBtn = document.getElementById('btnCancelReject');
        if (cancelRejectBtn) cancelRejectBtn.addEventListener('click', function () { if (rejectPanel) rejectPanel.hidden = true; });

        var confirmRejectBtn = document.getElementById('btnConfirmReject');
        if (confirmRejectBtn) {
            confirmRejectBtn.addEventListener('click', async function () {
                if (!currentStudent) return;
                var reason = rejectReasonInput ? rejectReasonInput.value.trim() : '';
                if (!reason) {
                    if (window.UniShareUI && window.UniShareUI.toast) {
                        window.UniShareUI.toast.warning('Please enter a rejection reason before continuing.', 'Reason Required');
                    }
                    if (rejectReasonInput) rejectReasonInput.focus();
                    return;
                }
                var confirmed = window.UniShareUI
                    ? await window.UniShareUI.confirm({
                        title: 'Reject Verification Application',
                        message: 'Reject ' + currentStudent.name + '\'s verification application?',
                        confirmText: 'Reject Application',
                        cancelText: 'Cancel',
                        variant: 'danger'
                    })
                    : false;
                if (!confirmed) return;
                postDecision(rejectUrl, reason);
            });
        }

        if (nextBtn) {
            nextBtn.addEventListener('click', function () {
                var nxt = findNextPending();
                if (nxt) openDossier(nxt);
            });
        }

        syncTabs();
        load(1);
    });
}());

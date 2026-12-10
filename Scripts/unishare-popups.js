/* UniShare navbar notifications pop-up; the messages icon navigates to the chatroom. */
(function () {
    'use strict';

    var dataEl = document.getElementById('pm-data');
    var notesDlg = document.getElementById('pm-notes');
    var msgsDlg = document.getElementById('pm-msgs');
    if (!dataEl || !notesDlg || !msgsDlg) { return; }

    var data = { conversations: [], notifications: [] };
    try { data = JSON.parse(dataEl.textContent); }
    catch (err) { if (window.console) { console.error('UniShare popups: could not read data', err); } }
    var convos = data.conversations || [];
    var notes = data.notifications || [];
    var activeId = null;

    function $(id) { return document.getElementById(id); }
    function esc(v) {
        return String(v === null || v === undefined ? '' : v).replace(/[&<>"']/g, function (c) {
            return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c];
        });
    }
    function lower(s) { return String(s).toLowerCase(); }
    function open(dlg) { if (typeof dlg.showModal === 'function' && !dlg.open) { dlg.showModal(); } }
    function setTriggerState(selector, on) {
        [].slice.call(document.querySelectorAll(selector)).forEach(function (el) { el.classList.toggle('is-open', on); });
    }

    /* ------------------------------------------------------------ notifications */
    var noteFilter = 'all';
    function unreadNotes() { return notes.filter(function (n) { return n.unread; }).length; }

    function updateBell() {
        var n = unreadNotes();
        [].slice.call(document.querySelectorAll('.notification-dot')).forEach(function (dot) { dot.style.display = n ? '' : 'none'; });
        var count = $('pm-notes-count');
        count.hidden = n === 0;
        count.textContent = n + ' new';
        var allCount = $('pm-notes-count-all');
        var unreadCountEl = $('pm-notes-count-unread');
        if (allCount) allCount.textContent = notes.length;
        if (unreadCountEl) unreadCountEl.textContent = n;
        $('pm-notes-readall').disabled = n === 0;
        [].slice.call(document.querySelectorAll('.notification-button')).forEach(function (button) {
            button.setAttribute('aria-label', n ? 'Notifications, ' + n + ' unread' : 'Notifications');
        });
    }

    function getCategoryBadge(title, body) {
        var hay = lower((title || '') + ' ' + (body || ''));
        if (/\b(dispute|counter-statement|no-show|overdue|restrict|warning|rejected|declined)\b/.test(hay)) {
            return '<span class="pm-note-badge pm-note-badge--alert" aria-hidden="true">' +
                '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/><path d="M12 8v4"/><path d="M12 16h.01"/></svg>' +
                '</span>';
        }
        if (/\b(message|chat|replied|conversation)\b/.test(hay)) {
            return '<span class="pm-note-badge pm-note-badge--message" aria-hidden="true">' +
                '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z"/></svg>' +
                '</span>';
        }
        return '<span class="pm-note-badge pm-note-badge--rental" aria-hidden="true">' +
            '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="18" rx="2"/><path d="M16 2v4M8 2v4M3 10h18"/><path d="m9 16 2 2 4-4"/></svg>' +
            '</span>';
    }

    function formatNoteBody(rawBody) {
        var text = String(rawBody === null || rawBody === undefined ? '' : rawBody);
        var match = text.match(/^(.*?)(?:\s*Admin notes:\s*(?:\[([^\]]+)\]|(.+)))$/i);
        if (!match) {
            return '<p class="pm-note-body">' + esc(text) + '</p>';
        }
        var mainText = (match[1] || '').trim();
        var adminNote = (match[2] || match[3] || '').trim();
        return (mainText ? '<p class="pm-note-body">' + esc(mainText) + '</p>' : '') +
            (adminNote ? '<div class="pm-admin-note"><strong>Admin notes:</strong> <span>' + esc(adminNote) + '</span></div>' : '');
    }

    function renderNotes() {
        var list = $('pm-notes-list');
        var visibleNotes = noteFilter === 'unread'
            ? notes.filter(function (n) { return n.unread; })
            : notes;

        if (!visibleNotes.length) {
            var emptyTitle = noteFilter === 'unread' ? "You're all caught up" : 'No notifications yet';
            var emptySub = noteFilter === 'unread'
                ? 'No unread notifications remain.'
                : 'Rental updates, messages, and alerts will appear here.';
            list.innerHTML = '<li class="pm-empty-state">' +
                '<span class="pm-empty-icon" aria-hidden="true"><svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M22 11.08V12a10 10 0 1 1-5.93-9.14"/><path d="m9 11 3 3L22 4"/></svg></span>' +
                '<strong>' + esc(emptyTitle) + '</strong>' +
                '<small>' + esc(emptySub) + '</small>' +
                '</li>';
        } else {
            list.innerHTML = visibleNotes.map(function (n) {
                var targetUrl = n.url || '/MyRentals/Index';
                var checkBtn = n.unread
                    ? '<button type="button" class="pm-note-check" data-note-toggle="' + esc(n.id) + '" title="Mark as read" aria-label="Mark notification as read">' +
                      '<svg viewBox="0 0 24 24" width="13" height="13" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M20 6 9 17l-5-5"/></svg>' +
                      '</button>'
                    : '';
                return '<li class="pm-note-row ' + (n.unread ? 'is-unread' : 'is-read') + '" data-note="' + esc(n.id) + '" tabindex="0" data-url="' + esc(targetUrl) + '">' +
                    getCategoryBadge(n.title, n.body) +
                    '<div class="pm-note-content">' +
                    '<div class="pm-note-head">' +
                    '<div class="pm-note-title-wrap">' +
                    (n.unread ? '<span class="pm-note-dot" aria-hidden="true"></span>' : '') +
                    '<strong class="pm-note-title">' + esc(n.title) + '</strong>' +
                    '</div>' +
                    '<div class="pm-note-meta">' +
                    '<time class="pm-note-time">' + esc(n.time) + '</time>' +
                    checkBtn +
                    '</div>' +
                    '</div>' +
                    formatNoteBody(n.body) +
                    '</div>' +
                    '</li>';
            }).join('');
        }
        updateBell();
    }

    var notesFilterBar = $('pm-notes-filters');
    if (notesFilterBar) {
        notesFilterBar.addEventListener('click', function (e) {
            var tab = e.target && e.target.closest ? e.target.closest('[data-note-filter]') : null;
            if (!tab) return;
            noteFilter = tab.getAttribute('data-note-filter') || 'all';
            [].slice.call(notesFilterBar.querySelectorAll('[data-note-filter]')).forEach(function (btn) {
                var active = btn === tab;
                btn.classList.toggle('is-active', active);
                btn.setAttribute('aria-selected', active ? 'true' : 'false');
            });
            renderNotes();
        });
    }

    function setNoteRead(id, isRead, onSuccess, onFailure) {
        var note = notes.filter(function (n) { return String(n.id) === String(id); })[0];
        if (!note || note.unread === !isRead) return;
        var form = $('pm-note-state-form');
        var token = form && form.querySelector('input[name="__RequestVerificationToken"]');
        var body = new URLSearchParams();
        body.append('eventKey', note.id);
        body.append('isRead', isRead ? 'true' : 'false');
        if (token) body.append('__RequestVerificationToken', token.value);
        fetch(form.action, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8', 'X-Requested-With': 'XMLHttpRequest' }, body: body.toString() })
            .then(function (response) { return response.json().then(function (result) { if (!response.ok || !result.ok) throw new Error(result.message || 'Notification status could not be saved.'); return result; }); })
            .then(function () { note.unread = !isRead; renderNotes(); if (onSuccess) onSuccess(); })
            .catch(function () {
                if (onFailure) onFailure();
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.error('Notification status could not be saved. Please try again.', 'Notification Error');
                }
            });
    }

    $('pm-notes-readall').addEventListener('click', function (event) {
        event.preventDefault();
        var form = $('pm-notes-readall-form');
        if (form) fetch(form.action, { method: 'POST', body: new FormData(form), credentials: 'same-origin', headers: { 'X-Requested-With': 'XMLHttpRequest' } })
            .then(function (response) { return response.json().then(function (result) { if (!response.ok || !result.ok) throw new Error('Could not mark notifications as read.'); return result; }); })
            .then(function () { notes.forEach(function (n) { n.unread = false; }); renderNotes(); })
            .catch(function () {
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.error('Could not mark notifications as read. Please try again.', 'Notification Error');
                }
            });
    });
    $('pm-notes-list').addEventListener('click', function (e) {
        var toggle = e.target.closest('[data-note-toggle]');
        if (toggle) {
            e.preventDefault(); e.stopPropagation();
            var note = notes.filter(function (n) { return String(n.id) === String(toggle.getAttribute('data-note-toggle')); })[0];
            if (note) setNoteRead(note.id, note.unread);
            return;
        }
        var li = e.target.closest('[data-note]');
        if (li) {
            var note = notes.filter(function (n) { return String(n.id) === String(li.getAttribute('data-note')); })[0];
            if (note && note.unread) setNoteRead(note.id, true, function () { window.location.href = li.getAttribute('data-url'); });
            else window.location.href = li.getAttribute('data-url');
        }
    });
    $('pm-notes-list').addEventListener('keydown', function (e) {
        if (e.target.closest('[data-note-toggle]')) return;
        var li = e.target.closest('[data-note]');
        if (li && (e.key === 'Enter' || e.key === ' ')) {
            e.preventDefault();
            var note = notes.filter(function (n) { return String(n.id) === String(li.getAttribute('data-note')); })[0];
            if (note && note.unread) setNoteRead(note.id, true, function () { window.location.href = li.getAttribute('data-url'); });
            else window.location.href = li.getAttribute('data-url');
        }
    });

    function openNotes() { renderNotes(); setTriggerState('.notification-button', true); open(notesDlg); }

    /* ----------------------------------------------------------------- messages */
    function byId(id) { for (var i = 0; i < convos.length; i++) { if (convos[i].id === id) { return convos[i]; } } return null; }
    function initialsOf(name) {
        return String(name).split(/\s+/).filter(Boolean).slice(0, 2).map(function (p) { return p.charAt(0).toUpperCase(); }).join('');
    }
    function nowLabel() { return new Date().toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' }); }

    function renderList() {
        $('pm-chat-list').innerHTML = convos.length ? convos.map(function (c) {
            return '<button type="button" class="us-chat__row' + (c.id === activeId ? ' is-active' : '') + '" data-convo="' + c.id + '">' +
                   '<span class="us-avatar">' + esc(c.initials) + '</span>' +
                   '<span class="us-chat__meta"><strong>' + esc(c.person) + (c.unread ? ' <i class="us-dot"></i>' : '') + '</strong>' +
                   '<small>' + esc(c.item) + '</small><em>' + esc(c.last || 'No messages yet') + '</em></span>' +
                   '<small>' + esc(c.time) + '</small></button>';
        }).join('') : '<p class="pm-empty">No conversations yet.</p>';
    }

    function renderChat(keepInput) {
        var c = byId(activeId);
        var panel = $('pm-chat-panel');
        if (!c) { panel.innerHTML = '<div class="pm-empty">Select a conversation.</div>'; return; }
        var typed = keepInput && panel.querySelector('input[name="text"]') ? panel.querySelector('input[name="text"]').value : '';
        panel.innerHTML = '<header><strong>' + esc(c.person) + '</strong>' + (c.item ? '<span class="us-muted"> &bull; ' + esc(c.item) + '</span>' : '') + '</header>' +
            '<div class="us-chat__body" id="pm-chat-body">' +
            (c.messages.length ? c.messages.map(function (m) {
                var isSys = !!m.isSystem || String(m.type || '').toUpperCase() === 'SYSTEM';
                if (isSys) {
                    return '<div style="margin:8px auto;padding:7px 14px;border-radius:999px;background:rgba(16,185,129,0.12);border:1px solid rgba(16,185,129,0.28);color:#cbd5e1;font-size:12px;text-align:center;max-width:85%;">' +
                        '<div>' + esc(m.text) + '</div><small style="color:#64748b;font-size:10.5px;">' + esc(m.time) + '</small></div>';
                }
                return '<div class="us-bubble' + (m.mine ? ' is-mine' : '') + '"><p>' + esc(m.text) + '</p><small>' + esc(m.time) + '</small></div>';
            }).join('') : '<p class="pm-empty">Say hello to ' + esc(c.person) + '.</p>') + '</div>' +
            '<form class="us-chat__form" id="pm-chat-form"><input type="text" name="text" maxlength="500" placeholder="Type a message..." autocomplete="off" required />' +
            '<button type="submit" class="us-btn us-btn--primary">Send</button></form>';
        var input = panel.querySelector('input[name="text"]');
        input.value = typed;
        var body = $('pm-chat-body');
        body.scrollTop = body.scrollHeight;
    }

    function selectConvo(id) {
        activeId = id;
        var c = byId(id);
        if (c) { c.unread = false; }
        renderList();
        renderChat(false);
    }

    function openMsgs(person, item) {
        if (person) {
            var found = null;
            convos.forEach(function (c) { if (lower(c.person) === lower(person)) { found = c; } });
            if (!found) {
                found = { id: Date.now(), person: person, initials: initialsOf(person), item: item || '', last: '', time: '', unread: false, messages: [] };
                convos.unshift(found);
            }
            activeId = found.id;
        } else if (activeId === null && convos.length) {
            activeId = convos[0].id;
        }
        selectConvo(activeId);
        setTriggerState('.message-button', true);
        open(msgsDlg);
        var input = $('pm-chat-panel').querySelector('input[name="text"]');
        if (input) { input.focus(); }
    }

    $('pm-chat-list').addEventListener('click', function (e) {
        var row = e.target.closest('[data-convo]');
        if (row) { selectConvo(parseInt(row.getAttribute('data-convo'), 10)); }
    });
    $('pm-chat-panel').addEventListener('submit', function (e) {
        e.preventDefault();
        var c = byId(activeId);
        var input = e.target.querySelector('input[name="text"]');
        var text = input.value.trim();
        if (!c || !text) { return; }
        if (text.length > 500) { text = text.slice(0, 500); }
        c.messages.push({ mine: true, text: text, time: nowLabel() });
        c.last = text;
        c.time = 'Just now';
        renderList();
        renderChat(false);
        $('pm-chat-panel').querySelector('input[name="text"]').focus();
    });

    /* ------------------------------------------------------------ open / close */
    document.addEventListener('click', function (e) {
        // Keep the message icon's normal anchor navigation to the full MongoDB chatroom.
        if (e.target.closest('.message-button')) { return; }
        var bell = e.target.closest('.notification-button');
        if (bell) { e.preventDefault(); openNotes(); return; }
        var lender = e.target.closest('[data-msg-lender]');
        if (lender) { e.preventDefault(); openMsgs(lender.getAttribute('data-msg-lender'), lender.getAttribute('data-msg-item')); }
    });

    [notesDlg, msgsDlg].forEach(function (d) {
        d.addEventListener('click', function (e) { if (e.target === d || e.target.closest('[data-pm-close]')) { d.close(); } });
    });
    notesDlg.addEventListener('close', function () { setTriggerState('.notification-button', false); });
    msgsDlg.addEventListener('close', function () { setTriggerState('.message-button', false); });

    updateBell();
})();

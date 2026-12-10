(function () {
    'use strict';

    var root = document.querySelector('.bi-page');
    if (!root) { return; }
    window.UniShareBorrowed = true;

    var PESO = '\u20B1';
    var data = { items: [], categories: [] };

    // FIX: Safely check if the JSON data tag exists before reading it
    var dataEl = document.getElementById('bi-data');
    if (dataEl && dataEl.textContent) {
        try { data = JSON.parse(dataEl.textContent); }
        catch (err) { if (window.console) { console.error('Borrowed Items: could not parse page data', err); } }
    } else {
        if (window.console) { console.warn('Borrowed Items: #bi-data tag not found in HTML.'); }
    }

    /* ------------------------------------------------------------------ state */
    var LATE_RATE = Number(data.lateRate) || 1;
    var GRACE_SEC = (data.graceSeconds === undefined || data.graceSeconds === null) ? 30 : Number(data.graceSeconds);
    var items = data.items || [];
    var categoryOrder = data.categories || [];
    var now = Date.now();

    var categoryAliases = {
        'Electronics': 'Electronics & Gadgets',
        'Books & References': 'Books & Learning Materials',
        'Sports Equipment': 'Sports & Recreation',
        'Other': 'Others',
        'Other Items': 'Others',
        'Accessories': 'Others'
    };

    items.forEach(function (it) {
        it.category = categoryAliases[it.category] || it.category;
        var expMs = it.expectedReturnAt ? new Date(it.expectedReturnAt).getTime() : NaN;
        it.endsAt = !isNaN(expMs) ? expMs : ((it.remaining !== null && it.remaining !== undefined) ? now + it.remaining * 1000 : null);
        it.pausedMs = (it.pausedMs !== null && it.pausedMs !== undefined) ? Number(it.pausedMs) : null;
        it.lateMs = (it.lateMs !== null && it.lateMs !== undefined) ? Number(it.lateMs) : null;

    });

    items.forEach(function (it) { it.stage = isInUse(it) ? stageOf(it) : 'none'; });
    var state = { status: root.getAttribute('data-initial') || 'Pending', category: '', q: '', detailId: null, pendingId: null };

    /* --------------------------------------------------------------- elements */
    function $(id) { return document.getElementById(id); }
    var grid = $('bi-grid'), emptyBox = $('bi-empty'), resultEl = $('bi-result');
    var search = $('bi-search'), catBtn = $('bi-cat-btn'), catMenu = $('bi-cat-menu'), catLabel = $('bi-cat-label');
    var tabsBox = root.querySelector('.bi-tabs'), thumb = root.querySelector('.bi-tabs__thumb');
    var tabs = [].slice.call(root.querySelectorAll('.bi-tab'));
    var detail = $('bi-detail'), detailBody = $('bi-detail-body');
    var toastEl = $('bi-toast'), toastTimer = null, thumbReady = false;

    /* ---------------------------------------------------------------- helpers */
    function esc(v) {
        return String(v === null || v === undefined ? '' : v).replace(/[&<>"']/g, function (c) {
            return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c];
        });
    }
    function pad(n) { return (n < 10 ? '0' : '') + n; }
    function clock(ms) {
        var s = Math.max(0, Math.floor(ms / 1000));
        return pad(Math.floor(s / 3600)) + ':' + pad(Math.floor((s % 3600) / 60)) + ':' + pad(s % 60);
    }
    function today() { return new Date().toLocaleDateString('en-US', { month: 'short', day: 'numeric' }); }
    function formatHandoverStamp(iso) {
        if (!iso) { return ''; }
        var d = new Date(iso);
        if (isNaN(d.getTime())) { return ''; }
        var datePart = d.toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' });
        var timePart = d.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' }).toLowerCase();
        return datePart + ' \u00b7 ' + timePart;
    }
    function byId(id) { for (var i = 0; i < items.length; i++) { if (items[i].id === id) { return items[i]; } } return null; }
    function isAwaiting(it) { return !!it.canConfirmHandover; }
    function isInUse(it) { return (it.status === 'Ongoing' || it.status === 'Overdue' || it.status === 'Return Requested') && it.handover; }
    function lower(s) { return String(s).toLowerCase(); }
    function money(n) { return PESO + n.toFixed(2); }
    function priceText(n) { var value = Number(n); return (isFinite(value) ? value : 0).toFixed(2); }
    function human(ms) {
        var total = Math.floor(ms / 60000);
        if (total < 1) { return 'under 1 min'; }
        var h = Math.floor(total / 60), m = total % 60;
        return h ? h + ' hr' + (m ? ' ' + m + ' min' : '') : m + ' min';
    }
    function perMinute(it) { return it.price / 60 * LATE_RATE; }

    function lateInfo(it) {
        var ms = 0;
        if (isInUse(it) && it.endsAt !== null) { ms = Date.now() - it.endsAt; }
        else if (it.lateMs) { ms = it.lateMs; }
        ms = Math.max(0, ms);
        var graceMs = GRACE_SEC * 1000;
        var chargeMs = Math.max(0, ms - graceMs);
        var minutes = Math.floor(chargeMs / 60000);
        var fee = Math.round(minutes * perMinute(it) * 100) / 100;
        return {
            ms: ms, graceMs: graceMs, inGrace: ms > 0 && ms <= graceMs, over: ms > graceMs,
            minutes: minutes, fee: fee, live: isInUse(it)
        };
    }
    function overdueAmountFor(it) {
        if (it.overdueFeeAmount > 0) return Number(it.overdueFeeAmount);
        var l = lateInfo(it);
        if (!l.over) return 0;
        var chargeMs = Math.max(0, l.ms - l.graceMs);
        var billableHours = Math.ceil(chargeMs / 3600000);
        return Math.round(billableHours * Number(it.price || 0) * 100) / 100;
    }
    function stageOf(it) { var l = lateInfo(it); return l.over ? 'late' : (l.ms > 0 ? 'grace' : 'none'); }

    function ratingText(value) { return value === null || value === undefined || isNaN(Number(value)) ? 'New' : Number(value).toFixed(1); }

    var SVG_CHECK = '<svg viewBox="0 0 24 24" width="14" height="14" aria-hidden="true"><path d="M5 12l4 4 10-10" fill="none" stroke="currentColor" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round"/></svg>';
    var SVG_CLOCK = '<svg viewBox="0 0 24 24" width="13" height="13" aria-hidden="true"><circle cx="12" cy="12" r="9" fill="none" stroke="currentColor" stroke-width="2"/><path d="M12 7v5l3 2" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"/></svg>';
    var SVG_ALERT = '<svg viewBox="0 0 24 24" width="14" height="14" aria-hidden="true"><circle cx="12" cy="12" r="9" fill="none" stroke="currentColor" stroke-width="2"/><path d="M12 7v6M12 16.5v.5" stroke="currentColor" stroke-width="2" stroke-linecap="round"/></svg>';
    var SVG_RETURN = '<svg viewBox="0 0 24 24" width="14" height="14" aria-hidden="true"><path d="M9 7L4 12l5 5M4 12h11a5 5 0 010 10h-2" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" transform="translate(0 -4)"/></svg>';
    var SVG_MSG = '<svg viewBox="0 0 24 24" width="14" height="14" aria-hidden="true"><path d="M4 5h16v11H9l-5 4z" fill="none" stroke="currentColor" stroke-width="2" stroke-linejoin="round"/></svg>';

    function timerInfo(it) {
        var full = it.hours === -3 ? 3 * 60000 : it.hours * 3600000, late = lateInfo(it), rate = money(perMinute(it));
        if (it.status === 'Disputed') {
            var dnote = 'Paused while the dispute is under review.';
            if (late.over) { dnote = 'Overdue by ' + human(late.ms) + ' before the dispute. Late fee ' + money(late.fee) + ' is on hold.'; }
            else if (late.ms > 0) { dnote = 'Past due (within the grace period) before the dispute. No late fee so far.'; }
            return { label: 'Timer paused', value: clock(it.pausedMs !== null ? it.pausedMs : full), cls: 'paused', note: dnote };
        }
        if (it.status === 'Completed') {
            var cnote = 'Returned on ' + (it.returnedOn || it.steps.completed || 'the agreed date') + '.';
            if (late.over) { cnote += ' Returned ' + human(late.ms) + ' late - late fee ' + money(late.fee) + '.'; }
            else if (late.ms > 0) { cnote += ' Returned within the grace period - no late fee.'; }
            return { label: 'Rental completed', value: clock(full), cls: late.over ? 'late' : 'done', note: cnote };
        }
        if (!it.handover) {
            return { label: 'Rental duration', value: clock(full), cls: 'idle', note: 'The timer starts once both parties confirm the handover.' };
        }
        var left = it.endsAt - Date.now();
        if (left >= 0) {
            return {
                label: 'Time remaining', value: clock(left), cls: left < 600000 ? 'warn' : 'live',
                note: 'Return the item before the timer ends. After that you get a ' + GRACE_SEC + '-second grace period before late fees start.'
            };
        }
        if (late.inGrace) {
            return {
                label: 'Grace period', value: clock(late.graceMs - late.ms), cls: 'warn',
                note: 'Rental time is over. Return the item within the ' + GRACE_SEC + '-second grace period to avoid a late fee (' + rate + ' per minute after).'
            };
        }
        return {
            label: 'Overdue by', value: clock(late.ms), cls: 'late',
            note: 'Grace period ended. Late fee so far: ' + money(late.fee) + ' (' + rate + ' for every minute after the ' + GRACE_SEC + '-second grace period). Please return the item now.'
        };
    }

    function starsStatic(n, large) {
        var h = '<span class="bi-stars' + (large ? ' bi-stars--lg' : '') + '" aria-label="Rated ' + n + ' out of 5">';
        for (var i = 1; i <= 5; i++) { h += '<span class="' + (i <= n ? 'is-on' : '') + '">&#9733;</span>'; }
        return h + '</span>';
    }

    function media(it) {
        if (!it.image) { return '<span class="bi-nophoto">No photo</span>'; }
        return '<img class="bi-photo" src="' + esc(it.image) + '" alt="' + esc(it.name) + '" loading="lazy" style="object-fit: cover;" />';
    }
    function tile(it, large) {
        return '<div class="bi-tile bi-tile--' + esc(it.theme) + (large ? ' bi-tile--lg' : '') + '">' + media(it) + '</div>';
    }
    function payStatusPill(status) {
        var s = String(status || 'Unconfirmed').trim();
        var key = s.toLowerCase();
        var cls = key === 'refunded' || key === 'partially refunded' ? 'refunded'
            : (key === 'voided' ? 'voided'
            : (key === 'confirmed' ? 'confirmed' : 'unconfirmed'));
        return '<span class="us-pay-pill us-pay-pill--' + cls + '">' + esc(s) + '</span>';
    }

    function statusPill(it, solid) {
        var st = lower(it.status).replace(/\s+/g, '-');
        var payBadge = (it.paymentStatus === 'Refunded' || it.paymentStatus === 'Voided')
            ? ' ' + payStatusPill(it.paymentStatus)
            : '';
        return '<span class="bi-status bi-status--' + st + (solid ? ' bi-status--solid' : '') + '"><i></i>' + esc(it.status) + '</span>' + payBadge;
    }

    function facts(it) {
        function row(k, v, cls) { return '<div><dt>' + k + '</dt><dd' + (cls ? ' class="' + cls + '"' : '') + '>' + esc(v) + '</dd></div>'; }
        return '<dl class="bi-facts">' + row('Rental Period', it.period) + row('Pick-up Point', it.pickup) +
            row('Transaction ID', it.txn) + row('Total Paid', PESO + it.total, 'bi-facts__total') + '</dl>';
    }

    function rateUnitSuffix(it) {
        var unit = Number(it.durationUnitHours) || 1;
        return unit === -3 ? '3 mins' : (unit === 1 ? 'hr' : unit + ' hrs');
    }
    function rateAmountValue(it) {
        return (it.rateAmount != null && Number(it.rateAmount) > 0) ? Number(it.rateAmount) : Number(it.price || 0);
    }

    function factsFull(it) {
        var late = lateInfo(it), fee = Number(it.total), id = it.id;
        if (isNaN(fee)) { fee = it.price * it.hours; }
        function row(k, v, cls, attr) { return '<div><dt>' + k + '</dt><dd' + (cls ? ' class="' + cls + '"' : '') + (attr || '') + '>' + v + '</dd></div>'; }
        var overdue, overCls = '';
        if (late.over) {
            overdue = late.live ? '<span data-lover="' + id + '">' + human(late.ms) + ' late</span>' : human(late.ms) + ' late' + (it.status === 'Disputed' ? ' (on hold)' : '');
            overCls = 'bi-facts__late';
        } else if (late.ms > 0) { overdue = late.live ? 'In grace period' : 'Within grace period'; overCls = 'bi-facts__grace'; }
        else if (isAwaiting(it)) { overdue = 'Not started'; }
        else if (isInUse(it)) { overdue = 'Not overdue'; }
        else if (it.status === 'Disputed') { overdue = 'None'; }
        else { overdue = 'Returned on time'; }
        var calc = late.minutes > 0 ? ' <small data-lcalc="' + id + '">(' + late.minutes + ' min x ' + money(perMinute(it)) + ')</small>' : '';
        var totalVal = fee + late.fee;
        var isAdjusted = it.paymentStatus === 'Refunded' || it.paymentStatus === 'Voided';
        var totalHtml = isAdjusted
            ? '<div style="text-align:right;"><div><span style="text-decoration:line-through;color:#94a3b8;font-size:13px;margin-right:8px;">' + money(totalVal) + '</span><strong class="bi-total-row__value" data-ltotal="' + id + '">' + money(0) + '</strong></div>' +
              '<small style="display:block;color:#94a3b8;font-size:11px;margin-top:2px;">' + money(totalVal) + (it.paymentStatus === 'Refunded' ? ' refunded per dispute resolution' : ' charge voided per dispute resolution') + '</small></div>'
            : '<strong class="bi-total-row__value" data-ltotal="' + id + '">' + money(totalVal) + '</strong>';
        var startedText = formatHandoverStamp(it.handoverAt);
        var expectedReturnText = formatHandoverStamp(it.expectedReturnAt);
        return '<dl class="bi-facts">' +
            row('Rental Period', esc(it.period)) +
            (startedText ? row('Rental Started', esc(startedText)) : '') +
            (expectedReturnText ? row('Expected Return', esc(expectedReturnText)) : '') +
            row('Pick-up Point', esc(it.pickup)) +
            row('Payment Method', esc(it.payment)) + row('Payment Status', payStatusPill(it.paymentStatus)) +
            row('Transaction ID', esc(it.txn)) +
            row('Rental Fee <small>(' + PESO + priceText(rateAmountValue(it)) + ' / ' + rateUnitSuffix(it) + ' · ' + (it.hours === -3 ? '3 mins' : it.hours + ' hrs') + ')</small>', PESO + fee.toFixed(2)) +
            row('Replacement Value <small>(not collected upfront)</small>', money(Number(it.replacementValue) || 0)) +
            row('Overdue', overdue, overCls) +
            row('Late Fee' + calc, money(late.fee), late.over ? 'bi-facts__late' : '', late.over && late.live ? ' data-lfee="' + id + '"' : '') +
            '</dl>' +
            '<div class="bi-total-row"><span class="bi-total-row__label">Total Amount</span>' + totalHtml + '</div>' +
            '<p class="bi-facts__note"><span aria-hidden="true">&#9432;</span><span>Grace period: ' + GRACE_SEC + ' seconds with no late fee. After that: ' + money(perMinute(it)) +
            ' for every minute late.</span></p>';
    }

    function cardHTML(it) {
        var st = lower(it.status).replace(/\s+/g, '-');
        var tag = '<span class="bi-duration">' + SVG_CLOCK + (it.hours === -3 ? '3 mins' : it.hours + ' hrs') + '</span>';
        var foot = '';

        if ((it.status === 'Pending' || it.status === 'Accepted') && it.noShowReported) {
            foot = '<div class="bi-notice bi-notice--danger">' + SVG_ALERT + ' No-show report pending admin review</div>';
        } else if ((it.status === 'Pending' || it.status === 'Accepted') && it.borrowerHandoverConfirmed) {
            foot = '<div class="bi-notice">' + SVG_CLOCK + ' Waiting for the lender to confirm handover</div>' +
                (it.canReportNoShow ? '<button type="button" class="us-btn us-btn--danger us-btn--block" style="margin-top:8px;" data-act="noshow" data-id="' + it.id + '">' + SVG_ALERT + ' Report No-Show</button>' : '');
        } else if (it.status === 'Pending' && !it.canConfirmHandover) {
            foot = '<div class="bi-notice">' + SVG_CLOCK + ' Waiting for the lender to approve this request</div>';
        } else if (isAwaiting(it)) {
            foot = '<button type="button" class="us-btn us-btn--primary us-btn--block" data-act="handover" data-id="' + it.id + '">' + SVG_CHECK + ' Confirm Handover</button>' +
                '<button type="button" class="us-btn us-btn--outline us-btn--block" style="margin-top:8px;" data-msg-lender="' + esc(it.lender) + '" data-msg-item="' + esc(it.name) + '" data-owner-id="' + esc(it.ownerId) + '" data-item-id="' + esc(it.itemId) + '" data-booking-id="' + esc(it.bookingId || '') + '" data-conversation-id="' + esc(it.conversationId || '') + '">' + SVG_MSG + ' Message Owner</button>' +
                (it.canReportNoShow ? '<button type="button" class="us-btn us-btn--danger us-btn--block" style="margin-top:8px;" data-act="noshow" data-id="' + it.id + '">' + SVG_ALERT + ' Report No-Show</button>' : '');
        } else if (it.returnRequested) {
            foot = '<div class="bi-notice">' + SVG_RETURN + ' Return request sent to the lender</div>';
        } else if (isInUse(it)) {
            var t = timerInfo(it);
            foot = '<div class="bi-card__timer bi-card__timer--' + t.cls + '" data-tbox-mini="' + it.id + '">' + SVG_CLOCK +
                '<span data-tlabel="' + it.id + '">' + t.label + '</span><b data-tmini="' + it.id + '">' + t.value + '</b></div>';
        } else if (it.status === 'Completed') {
            if (it.hasReviewed || it.rating) {
                foot = '<div class="bi-review"><span class="bi-review__label">Rating &amp; Review</span><div class="bi-review__row">' + starsStatic(it.rating || 5) + '<span class="bi-review__done">Reviewed &#10003;</span></div></div>';
            } else if (it.canReview) {
                foot = '<button type="button" class="us-btn us-btn--primary us-btn--block" data-act="rate" data-id="' + it.id + '">Leave a Review</button>';
            } else {
                foot = '<div class="bi-notice">Only completed rentals can be reviewed</div>';
            }
        } else {
            foot = '<div class="bi-notice bi-notice--danger">' + SVG_ALERT + ' Dispute under review by admin</div>';
        }

        return '<article class="bi-card bi-card--' + st + '" tabindex="0" role="button" aria-haspopup="dialog" data-id="' + it.id +
            '" aria-label="View rental details for ' + esc(it.name) + '">' +
            '<div class="bi-tile bi-tile--' + esc(it.theme) + '">' + statusPill(it, false) + tag + media(it) + '</div>' +
            '<div class="bi-body"><span class="bi-cat">' + esc(it.category) + '</span>' +
            '<h3 class="bi-name" style="display:flex; justify-content:space-between; align-items:flex-start;">' +
            '<span>' + esc(it.name) + '</span>' +
            '<span class="card-rating">' + (it.itemRating ? '<span class="star-icon">&#9733;</span> ' + ratingText(it.itemRating) : '') + '</span>' +
            '</h3>' +
            '<div class="bi-meta" style="margin-bottom: 4px;"><span class="bi-price">' + PESO + priceText(rateAmountValue(it)) + '<small> / ' + rateUnitSuffix(it) + '</small></span>' +
            '<span class="bi-lender" style="display:flex; align-items:center; gap:4px;">Lender: <strong>' + esc(it.lender) + '</strong> <span class="owner-rating">' + (it.ownerRating ? '<span class="star-icon">&#9733;</span> ' + ratingText(it.ownerRating) : '') + '</span></span></div>' +
            '<div class="bi-foot">' + foot + '</div></div></article>';
    }

    function stepsHTML(it) {
        var late = lateInfo(it);
        var handoverDate = it.steps.handover;
        if (isInUse(it) && !handoverDate) { handoverDate = today(); }
        var seq = [{ l: 'Requested', d: it.steps.requested }, { l: 'Approved', d: it.steps.approved }, { l: 'Handover', d: handoverDate }];
        if (late.ms > 0) { seq.push({ l: 'Overdue', late: true }); }
        seq.push(it.returnRequested ? { l: 'Return Requested', d: it.returnRequestedOn || 'Awaiting lender confirmation' } : { l: 'Completed', d: it.steps.completed });
        var last = seq.length - 1, firstPending = -1;
        for (var k = 0; k < seq.length; k++) { if (!seq[k].late && !seq[k].d) { firstPending = k; break; } }
        var h = '<ol class="bi-steps">';
        for (var i = 0; i < seq.length; i++) {
            var s = seq[i], stt, label = s.l, when, fee = '', dot = '';
            if (s.late) {
                stt = late.over ? 'late' : 'grace';
                if (late.over) {
                    when = late.live ? '<span data-lstep="' + it.id + '">' + human(late.ms) + ' late</span>' : 'Late ' + human(late.ms);
                    fee = '<small class="bi-step__fee" data-lfee-step="' + it.id + '">' + money(late.fee) + ' late fee</small>';
                } else {
                    when = late.live ? 'In grace period' : 'Within grace period';
                    fee = '<small class="bi-step__fee bi-step__fee--grace">No late fee</small>';
                }
                dot = '<svg viewBox="0 0 24 24" width="12" height="12" aria-hidden="true"><path d="M12 6v8M12 17.5v.5" fill="none" stroke="currentColor" stroke-width="3" stroke-linecap="round"/></svg>';
            } else {
                stt = s.d ? 'done' : (i === firstPending ? 'current' : 'todo');
                when = esc(s.d || (stt === 'current' ? 'In progress' : 'Pending'));
                if (it.status === 'Disputed' && i === last) {
                    stt = 'bad';
                    label = 'Disputed';
                    when = it.disputeStatus === 'AWAITING_SETTLEMENT'
                        ? (it.settlementStatus === 'SETTLED' ? 'Settlement confirmed' : 'Awaiting settlement')
                        : 'Under review';
                }
                if (stt === 'done') { dot = '<svg viewBox="0 0 24 24" width="12" height="12" aria-hidden="true"><path d="M5 12l4 4 10-10" fill="none" stroke="currentColor" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/></svg>'; }
                else if (stt === 'bad') { dot = '<svg viewBox="0 0 24 24" width="12" height="12" aria-hidden="true"><path d="M12 6v8M12 17.5v.5" fill="none" stroke="currentColor" stroke-width="3" stroke-linecap="round"/></svg>'; }
            }
            h += '<li class="bi-step bi-step--' + stt + '"><span class="bi-step__dot">' + dot + '</span><strong>' + label + '</strong><small>' + when + '</small>' + fee + '</li>';
        }
        return h + '</ol>';
    }

    function timerPanel(it) {
        var t = timerInfo(it);
        return '<div class="bi-timer bi-timer--' + t.cls + '" data-tbox="' + it.id + '">' +
            '<span class="bi-timer__icon">' + SVG_CLOCK + '</span>' +
            '<div class="bi-timer__main"><span class="bi-timer__label" data-tbox-label="' + it.id + '">' + t.label + '</span>' +
            '<strong class="bi-timer__value" data-tbox-value="' + it.id + '">' + t.value + '</strong></div>' +
            '<span class="bi-timer__note" data-tbox-note="' + it.id + '">' + esc(t.note) + '</span></div>';
    }

    function settlementBadgeMeta(status) {
        var st = String(status || 'NOT_REQUIRED').toUpperCase();
        if (st === 'PROOF_SUBMITTED') return { cls: 'us-settle-badge--proof', label: 'Proof Submitted' };
        if (st === 'SETTLED') return { cls: 'us-settle-badge--settled', label: 'Settled' };
        if (st === 'OVERDUE') return { cls: 'us-settle-badge--overdue', label: 'Overdue' };
        return { cls: 'us-settle-badge--pending', label: 'Pending Settlement' };
    }

    function overdueSettlementCardHTML(it, overdueDue) {
        var oStatus = String(it.overduePaymentStatus || (it.overduePaymentConfirmed ? 'CONFIRMED' : (it.overduePaymentProofUrl ? 'PROOF_SUBMITTED' : 'UNSUBMITTED'))).toUpperCase();
        var isOverdueState = overdueDue > 0 || oStatus !== 'UNSUBMITTED' || !!it.overduePaymentProofUrl || !!it.overduePaymentConfirmed || String(it.status || '').toLowerCase() === 'overdue';
        if (!isInUse(it) || !isOverdueState) return '';

        var confirmed = oStatus === 'CONFIRMED' || !!it.overduePaymentConfirmed;
        var hasProof = !!it.overduePaymentProofUrl;
        var badgeCls = confirmed ? 'us-settle-badge--settled' : (oStatus === 'PROOF_SUBMITTED' || hasProof ? 'us-settle-badge--proof' : 'us-settle-badge--overdue');
        var badgeLabel = confirmed ? 'Confirmed' : (oStatus === 'PROOF_SUBMITTED' || hasProof ? 'Proof Submitted' : 'Awaiting Proof');

        var html = '<div class="us-settlement-card" id="bi-overdue-card">' +
            '<div class="us-settlement-card__head">' +
            '<span class="us-settlement-card__title">Overdue Late Fee Payment</span>' +
            '<span class="us-settle-badge ' + badgeCls + '">' + esc(badgeLabel) + '</span></div>' +
            '<div class="us-settlement-meta">' +
            '<div class="us-settlement-meta__item"><span>Computed Overdue Fee</span><strong data-overdue-due="' + it.id + '">' + money(overdueDue) + '</strong></div>' +
            '<div class="us-settlement-meta__item"><span>Return Gate</span><strong>' + (confirmed ? 'Unlocked (Confirmed)' : 'Locked until Lender Confirms') + '</strong></div>' +
            '</div>';

        if (hasProof) {
            html += '<div class="us-settlement-proofs"><a class="us-settlement-proof-thumb" href="' + esc(it.overduePaymentProofUrl) + '" target="_blank" rel="noopener">' +
                '<img src="' + esc(it.overduePaymentProofUrl) + '" alt="Overdue payment proof" /></a></div>';
        }
        if (confirmed) {
            html += '<div class="bi-notice bi-notice--block" style="margin-top:8px;">' + SVG_CHECK + ' Overdue payment confirmed by the lender. You can now return the item.</div>';
        } else {
            if (oStatus === 'PROOF_SUBMITTED' && hasProof) {
                html += '<p style="font-size:12px;color:#93c5fd;margin:8px 0 0;">Proof uploaded' + (it.overdueProofSubmittedAt ? ' on ' + esc(it.overdueProofSubmittedAt) : '') + '. Waiting for lender confirmation.</p>';
            }
            html += '<form class="us-settlement-form" id="bi-overdue-proof-form">' +
                '<div style="font-size:12px;font-weight:600;color:#e2e8f0;">' + (hasProof ? 'Replace Proof of Overdue Payment' : 'Upload Proof of Overdue Payment') + '</div>' +
                '<label class="bi-dropzone" id="bi-overdue-dropzone" for="bi-overdue-proof-file">' +
                '<input id="bi-overdue-proof-file" class="bi-file-hidden" type="file" name="proofFile" accept="image/*" />' +
                '<span class="bi-dropzone__title">Click to choose proof of payment image</span>' +
                '<span class="bi-dropzone__help">Image files up to 5 MB (JPG, PNG, WEBP, GIF)</span></label>' +
                '<div class="bi-photo-previews" id="bi-overdue-proof-preview" hidden></div>' +
                '<div class="us-settlement-actions"><button type="submit" class="us-settlement-btn us-settlement-btn--primary" id="bi-overdue-proof-btn">Submit Proof of Payment</button></div>' +
                '</form>';
        }
        html += '</div>';
        return html;
    }

    function settlementCardHTML(it) {
        var sType = String(it.settlementType || 'NONE').toUpperCase();
        if (sType !== 'DAMAGE_FINE' && sType !== 'REFUND') return '';

        var badge = settlementBadgeMeta(it.settlementStatus);
        var typeLabel = sType === 'DAMAGE_FINE' ? 'Damage Replacement Fine' : 'Refund Settlement';
        var amt = PESO + Number(it.settlementAmount || 0).toFixed(2);
        var bConf = !!it.borrowerSettlementConfirmed;
        var lConf = !!it.lenderSettlementConfirmed;
        var bRole = sType === 'DAMAGE_FINE' ? 'Payer' : 'Recipient';
        var lRole = sType === 'DAMAGE_FINE' ? 'Recipient' : 'Payer';
        var proofs = (it.settlementProofUrls || []).map(function (u, idx) {
            return '<a class="us-settlement-proof-thumb" href="' + esc(u) + '" target="_blank" rel="noopener"><img src="' + esc(u) + '" alt="Settlement proof ' + (idx + 1) + '" /></a>';
        }).join('');

        var html = '<div class="us-settlement-card" id="bi-settlement-card">' +
            '<div class="us-settlement-card__head">' +
            '<span class="us-settlement-card__title">' + esc(typeLabel) + '</span>' +
            '<span class="us-settle-badge ' + badge.cls + '">' + esc(badge.label) + '</span></div>' +
            '<div class="us-settlement-meta">' +
            '<div class="us-settlement-meta__item"><span>Amount Due</span><strong>' + esc(amt) + '</strong></div>' +
            '<div class="us-settlement-meta__item"><span>' + (it.settledAt ? 'Settled On' : '72-Hour Deadline') + '</span><strong>' + esc(it.settledAt || it.settlementDueAt || '—') + '</strong></div>' +
            '</div>' +
            '<div class="us-settlement-parties">' +
            '<span class="us-settle-party ' + (bConf ? 'us-settle-party--ok' : 'us-settle-party--wait') + '">' +
            '<strong>Borrower (' + bRole + '):</strong> ' + (bConf ? 'Proof / Confirmed' : 'Pending') + '</span>' +
            '<span class="us-settle-party ' + (lConf ? 'us-settle-party--ok' : 'us-settle-party--wait') + '">' +
            '<strong>Lender (' + lRole + '):</strong> ' + (lConf ? 'Confirmed' : 'Pending') + '</span>' +
            '</div>';

        if (it.settlementEscalated) {
            html += '<div class="bi-notice bi-notice--danger bi-notice--block" style="margin:8px 0;">' + SVG_ALERT + ' Escalated to QCU Admin Dispute Management due to overdue non-payment.</div>';
        }
        if (proofs) {
            html += '<div class="us-settlement-proofs">' + proofs + '</div>';
        }
        if (it.canSubmitSettlementProof) {
            html += '<form class="us-settlement-form" id="bi-settlement-proof-form">' +
                '<div><label class="bi-dropzone" id="bi-settle-dropzone" for="bi-settle-photos">' +
                '<input id="bi-settle-photos" class="bi-file-hidden" type="file" name="proofFiles" accept="image/jpeg,image/png" multiple />' +
                '<span class="bi-dropzone__title">Click to upload or drag &amp; drop proof of payment</span>' +
                '<span class="bi-dropzone__help">JPG or PNG, up to 5 photos (5 MB each)</span></label>' +
                '<div class="bi-photo-previews" id="bi-settle-previews" hidden></div></div>' +
                '<div class="us-settlement-actions"><button type="submit" class="us-settlement-btn us-settlement-btn--primary" id="bi-settle-submit-btn">Submit Proof of Payment</button></div>' +
                '</form>';
        }
        if (it.canConfirmSettlementReceived || it.canEscalateSettlement) {
            html += '<div class="us-settlement-actions">';
            if (it.canConfirmSettlementReceived) {
                html += '<button type="button" class="us-settlement-btn us-settlement-btn--success" id="bi-settle-confirm-btn">Confirm Settlement Received</button>';
            }
            if (it.canEscalateSettlement) {
                html += '<button type="button" class="us-settlement-btn us-settlement-btn--danger" id="bi-settle-escalate-btn">Escalate Non-Payment</button>';
            }
            html += '</div>';
        }
        html += '</div>';
        return html;
    }

    function detailHTML(it) {
        var actions = '';
        var overdueDue = overdueAmountFor(it);
        var overdueGateCard = overdueSettlementCardHTML(it, overdueDue);
        var overdueBlocked = overdueDue > 0 && !it.overduePaymentConfirmed;
        if ((it.status === 'Pending' || it.status === 'Accepted') && it.noShowReported) {
            var nsIsRep = !!it.isDisputeReporter;
            var nsRepRole = it.disputeReporterRole || (nsIsRep ? 'Borrower' : 'Lender');
            var nsRepBadge = nsIsRep ? 'Reported by You (' + nsRepRole + ')' : 'Reported by ' + nsRepRole + (it.disputeReporterName ? ' \u00b7 ' + esc(it.disputeReporterName) : '');
            var nsCounterHtml = '';
            if (it.respondentStatement) {
                var nsRespEv = (it.respondentEvidence || []).map(function (u, idx) {
                    return '<a class="bi-ev-thumb" href="' + esc(u) + '" target="_blank" rel="noopener"><img src="' + esc(u) + '" alt="Counter evidence ' + (idx + 1) + '" /></a>';
                }).join('');
                nsCounterHtml = '<div class="bi-counter-box">' +
                    '<div class="bi-counter-box__head"><strong>' + (nsIsRep ? 'Accused Party Counter-Report' : 'Your Counter-Report') + '</strong>' +
                    (it.respondentSubmittedAt ? '<small>Submitted ' + esc(it.respondentSubmittedAt) + '</small>' : '') + '</div>' +
                    '<p>' + esc(it.respondentStatement) + '</p>' +
                    (nsRespEv ? '<div class="bi-ev-grid">' + nsRespEv + '</div>' : '') +
                    '</div>';
            } else if (!nsIsRep) {
                nsCounterHtml = '<form class="bi-counter-form" id="bi-counter-form" data-id="' + it.id + '">' +
                    '<h4 class="bi-h4" style="margin-bottom:6px;">Contest No-Show Report (Counter-Report)</h4>' +
                    '<label class="bi-field" style="margin:0 0 10px;">Your Statement<textarea name="statement" rows="3" maxlength="1000" required placeholder="Explain your side of the meetup, chat coordination, or arrival timeline..."></textarea></label>' +
                    '<div class="bi-field" style="margin:0 0 12px;"><span>Supporting Evidence (optional, up to 5 photos)</span>' +
                    '<label class="bi-dropzone" id="bi-counter-dropzone" for="bi-counter-photos">' +
                    '<input id="bi-counter-photos" class="bi-file-hidden" type="file" name="evidenceFiles" accept="image/jpeg,image/png" multiple />' +
                    '<span class="bi-dropzone__title">Click to upload or drag &amp; drop chat/meetup screenshots</span>' +
                    '<span class="bi-dropzone__help">JPG or PNG, up to 5 photos (5 MB each)</span></label>' +
                    '<div class="bi-photo-previews" id="bi-counter-previews" hidden></div></div>' +
                    '<div class="bi-modal-actions" style="margin-top:8px; padding-top:10px;"><button type="submit" class="us-btn us-btn--primary" id="bi-counter-submit">Submit Counter-Report</button></div>' +
                    '</form>';
            }
            actions = '<div class="bi-dispute-box">' +
                '<div class="bi-dispute-box__head"><strong>No-Show Report Under Admin Review</strong><span class="bi-rep-badge">' + nsRepBadge + '</span></div>' +
                '<div class="bi-dispute-box__meta"><span>Category: <strong>NO_SHOW</strong></span>' + (it.disputeSubmittedAt ? '<span>Submitted: <strong>' + esc(it.disputeSubmittedAt) + '</strong></span>' : '') + '</div>' +
                '<p class="bi-dispute-box__desc">' + esc(it.dispute || 'A no-show report has been submitted and is awaiting administrator review.') + '</p>' +
                '</div>' + nsCounterHtml;
        } else if ((it.status === 'Pending' || it.status === 'Accepted') && it.borrowerHandoverConfirmed) {
            actions = '<div class="bi-notice bi-notice--block">' + SVG_CLOCK + ' Your handover confirmation is saved. The rental starts after the lender confirms.</div>' +
                (it.canReportNoShow ? '<div class="bi-modal-actions" style="margin-top:10px;"><button type="button" class="us-btn us-btn--danger" data-act="noshow" data-id="' + it.id + '">' + SVG_ALERT + ' Report No-Show</button></div>' : '');
        } else if (it.status === 'Pending' && !it.canConfirmHandover) {
            actions = '<div class="bi-notice bi-notice--block">' + SVG_CLOCK + ' Your request is waiting for the lender to approve it.</div>' +
                '<div class="bi-modal-actions" style="margin-top:10px;display:flex;justify-content:flex-end;"><button type="button" class="us-btn us-btn--danger" data-act="cancel" data-id="' + it.id + '">Cancel Request</button></div>';
        } else if (isAwaiting(it)) {
            actions = '<div class="bi-modal-actions">' +
                (it.canReportNoShow ? '<button type="button" class="us-btn us-btn--danger" data-act="noshow" data-id="' + it.id + '">' + SVG_ALERT + ' Report No-Show</button>' : '') +
                '<button type="button" class="us-btn us-btn--ghost" data-act="report" data-id="' + it.id + '">Report a problem</button>' +
                '<button type="button" class="us-btn us-btn--primary" data-act="handover" data-id="' + it.id + '">' + SVG_CHECK + ' Confirm Handover</button></div>';
        } else if (it.returnRequested) {
            actions = '<div class="bi-notice bi-notice--block">' + SVG_RETURN + ' Return request sent to the lender' + (it.returnRequestedOn ? ' on ' + esc(it.returnRequestedOn) : '') + '. Completion is recorded after lender confirmation.</div>';
        } else if (isInUse(it)) {
            actions = overdueGateCard +
                '<div class="bi-modal-actions"><button type="button" class="us-btn us-btn--danger" data-act="report" data-id="' + it.id + '">Report a problem</button>' +
                '<button type="button" class="us-btn us-btn--primary" data-act="return" data-id="' + it.id + '"' + (overdueBlocked ? ' disabled title="Submit overdue payment proof and wait for lender confirmation before returning."' : '') + '>' + SVG_RETURN + ' Return Item</button></div>';
        } else if (it.status === 'Completed') {
            actions = '<h4 class="bi-h4">Rating &amp; Review</h4>';
            if (it.hasReviewed || it.rating) {
                var oScore = Math.max(1, Math.min(5, Number(it.ownerRating || it.rating) || 5));
                var iScore = Math.max(1, Math.min(5, Number(it.itemRating || it.rating) || 5));
                var oStars = '';
                var iStars = '';
                for (var rs = 0; rs < 5; rs++) {
                    oStars += rs < oScore ? '\u2605' : '\u2606';
                    iStars += rs < iScore ? '\u2605' : '\u2606';
                }
                actions += '<div class="us-review-card">' +
                    '<div class="us-review-card__head">' +
                    '<span class="us-review-card__label">Your Review of Lender &amp; Item</span>' +
                    '</div>' +
                    '<div style="display:flex;flex-wrap:wrap;gap:12px;margin-bottom:8px;font-size:12px;color:#cbd5e1;">' +
                    '<span>Lender: <span class="us-review-card__stars" style="font-size:13px;">' + oStars + '<small>' + oScore + '/5</small></span></span>' +
                    '<span>Item Condition: <span class="us-review-card__stars" style="font-size:13px;">' + iStars + '<small>' + iScore + '/5</small></span></span>' +
                    '</div>' +
                    (it.review ? '<p class="us-review-card__body">' + esc(it.review) + '</p>' : '<p class="us-review-card__body" style="color:#94a3b8;font-style:italic;">No written comment added.</p>') +
                    '</div>';
            } else if (it.canReview) {
                actions += '<button type="button" class="us-btn us-btn--primary us-btn--block" data-act="rate" data-id="' + it.id + '">Rate Lender &amp; Item</button>';
            } else {
                actions += '<div class="bi-notice">Only completed rentals can be reviewed</div>';
            }
        } else {
            var isRep = !!it.isDisputeReporter;
            var repRole = it.disputeReporterRole || (isRep ? 'Borrower' : 'Lender');
            var repBadge = isRep ? 'Reported by You (' + repRole + ')' : 'Reported by ' + repRole + (it.disputeReporterName ? ' \u00b7 ' + esc(it.disputeReporterName) : '');
            var repEv = (it.disputeEvidence || []).map(function (u, idx) {
                return '<a class="bi-ev-thumb" href="' + esc(u) + '" target="_blank" rel="noopener"><img src="' + esc(u) + '" alt="Evidence ' + (idx + 1) + '" /></a>';
            }).join('');
            var st = String(it.disputeStatus || 'OPEN').toUpperCase();
            var isActive = st === 'OPEN' || st === 'UNDER_REVIEW' || st === 'INFO_REQUESTED';
            var hasResp = !!(it.respondentStatement && String(it.respondentStatement).trim());

            var counterHtml = '';
            if (hasResp) {
                var respEv = (it.respondentEvidence || []).map(function (u, idx) {
                    return '<a class="bi-ev-thumb" href="' + esc(u) + '" target="_blank" rel="noopener"><img src="' + esc(u) + '" alt="Supporting evidence ' + (idx + 1) + '" /></a>';
                }).join('');
                counterHtml = '<div class="bi-counter-box">' +
                    '<div class="bi-counter-box__head"><strong>' + (isRep ? 'Respondent Counter-Statement' : 'Your Counter-Statement') + '</strong>' +
                    (it.respondentSubmittedAt ? '<small>Submitted ' + esc(it.respondentSubmittedAt) + '</small>' : '') + '</div>' +
                    '<p>' + esc(it.respondentStatement) + '</p>' +
                    (respEv ? '<div class="bi-ev-grid">' + respEv + '</div>' : '') +
                    '</div>';
            } else if (!isRep && isActive) {
                counterHtml = '<form class="bi-counter-form" id="bi-counter-form" data-id="' + it.id + '">' +
                    '<h4 class="bi-h4" style="margin-bottom:6px;">Your Counter-Statement</h4>' +
                    '<label class="bi-field" style="margin:0 0 10px;">Counter-Statement<textarea name="statement" rows="3" maxlength="1000" required placeholder="Explain your side of the incident, condition at handover/return, or timeline details..."></textarea></label>' +
                    '<div class="bi-field" style="margin:0 0 12px;"><span>Supporting Evidence (optional)</span>' +
                    '<label class="bi-dropzone" id="bi-counter-dropzone" for="bi-counter-photos">' +
                    '<input id="bi-counter-photos" class="bi-file-hidden" type="file" name="evidenceFiles" accept="image/jpeg,image/png" multiple />' +
                    '<span class="bi-dropzone__title">Click to upload or drag &amp; drop supporting photos</span>' +
                    '<span class="bi-dropzone__help">JPG or PNG, up to 5 photos (5 MB each)</span></label>' +
                    '<div class="bi-photo-previews" id="bi-counter-previews" hidden></div></div>' +
                    '<div class="bi-modal-actions" style="margin-top:8px; padding-top:10px;"><button type="submit" class="us-btn us-btn--primary" id="bi-counter-submit">Submit Counter-Statement</button></div>' +
                    '</form>';
            }

            var disputeBoxTitle = it.disputeStatus === 'AWAITING_SETTLEMENT'
                ? 'Admin Ruling Issued — Awaiting Settlement'
                : 'Dispute Under Admin Review';
            actions = '<div class="bi-dispute-box">' +
                '<div class="bi-dispute-box__head"><strong>' + disputeBoxTitle + '</strong><span class="bi-rep-badge">' + repBadge + '</span></div>' +
                (it.disputeCategory ? '<div class="bi-dispute-box__meta"><span>Category: <strong>' + esc(it.disputeCategory) + '</strong></span>' + (it.disputeSubmittedAt ? '<span>Submitted: <strong>' + esc(it.disputeSubmittedAt) + '</strong></span>' : '') + '</div>' : '') +
                '<p class="bi-dispute-box__desc">' + esc(it.dispute || (it.disputeStatus === 'AWAITING_SETTLEMENT' ? 'Admin ruling issued.' : 'Issue reported and awaiting administrator review.')) + '</p>' +
                (repEv ? '<div class="bi-ev-grid">' + repEv + '</div>' : '') +
                '</div>' + counterHtml;
        }

            var rulingLabel = (it.disputeRuling && it.disputeRuling !== 'BsonNull') ? it.disputeRuling : 'Admin Resolution';
            var rulingPrefix = it.disputeStatus === 'AWAITING_SETTLEMENT' ? 'Dispute Ruling Issued — ' : 'Dispute Resolved — ';
            return '<div class="bi-dialog__body"><aside class="bi-dialog__side">' + tile(it, true) +
            '<div class="bi-lender-card"><div class="bi-lender-card__top"><span class="us-avatar">' + esc(it.initials) + '</span>' +
            '<div style="flex:1; display:flex; justify-content:space-between; align-items:flex-start;">' +
            '<div><strong>' + esc(it.lender) + '</strong><small>Lender &bull; ' + esc(it.program) + '</small></div>' +
            '<span style="font-size:12px; color:var(--text-secondary); font-weight:600; display:flex; align-items:center; gap:2px;">' + (it.ownerRating ? '<span style="color:#f59e0b; font-size:14px;">&#9733;</span> ' + ratingText(it.ownerRating) : 'New') + '</span>' +
            '</div></div>' +
            '<button type="button" class="us-btn us-btn--outline us-btn--block" data-msg-lender="' + esc(it.lender) + '" data-msg-item="' + esc(it.name) + '" data-owner-id="' + esc(it.ownerId) + '" data-item-id="' + esc(it.itemId) + '" data-booking-id="' + esc(it.bookingId || '') + '" data-conversation-id="' + esc(it.conversationId || '') + '">' + SVG_MSG + ' Message Owner</button></div>' + '<div class="bi-about"><h4>About this item</h4><p>' + esc(it.about) + '</p></div></aside>' +
            '<section class="bi-dialog__main">' + statusPill(it, true) + '<span class="bi-cat">' + esc(it.category) + '</span>' +
            '<h3 class="bi-dialog__name" style="display:flex; justify-content:space-between; align-items:flex-start;">' +
            '<span>' + esc(it.name) + '</span>' +
            '<span style="font-size:16px; color:var(--text-secondary); font-weight:600; display:flex; align-items:center; gap:2px;">' + (it.itemRating ? '<span style="color:#f59e0b;">&#9733;</span> ' + ratingText(it.itemRating) : '') + '</span>' +
            '</h3>' +
            '<div class="bi-dialog__price">' + PESO + priceText(rateAmountValue(it)) + '<small> / ' + rateUnitSuffix(it) + '</small></div>' +
            '<div class="bi-factbox">' + factsFull(it) + '</div>' + timerPanel(it) +
            (it.disputeStatus === 'RESOLVED' || it.disputeStatus === 'AWAITING_SETTLEMENT' || (it.disputeRuling && it.disputeRuling !== 'BsonNull')
                ? '<div class="us-dispute-res-card"><div class="us-dispute-res-card__head"><span class="us-dispute-res-card__code">' + esc(it.disputeCode || 'DISPUTE') + '</span><span class="us-dispute-res-card__ruling">' + rulingPrefix + esc(rulingLabel) + '</span></div>' +
                  (it.disputeResolutionSummary && it.disputeResolutionSummary !== 'BsonNull' ? '<p class="us-dispute-res-card__body">' + esc(it.disputeResolutionSummary) + '</p>' : '') + '</div>'
                : '') +
            settlementCardHTML(it) +
            '<h4 class="bi-h4">Rental Progress</h4>' + stepsHTML(it) + actions + '</section></div>';
    }

    function matches(it) {
        if (state.status && it.status !== state.status && !(state.status === 'Ongoing' && it.status === 'Return Requested')) { return false; }
        if (state.category && it.category !== state.category) { return false; }
        if (state.q) {
            var hay = lower(it.name + ' ' + it.lender + ' ' + it.txn + ' ' + it.category);
            if (hay.indexOf(state.q) === -1) { return false; }
        }
        return true;
    }

    function renderGrid() {
        var list = items.filter(matches);
        grid.innerHTML = list.map(cardHTML).join('');
        grid.hidden = list.length === 0;
        emptyBox.hidden = list.length !== 0;
        resultEl.textContent = 'Showing ' + list.length + ' of ' + items.length + ' item' + (items.length === 1 ? '' : 's');
    }

    function renderTabs() {
        tabs.forEach(function (t) {
            var s = t.getAttribute('data-status');
            var n = s ? items.filter(function (i) { return i.status === s || (s === 'Ongoing' && i.status === 'Return Requested'); }).length : items.length;
            t.querySelector('span').textContent = n;
            t.setAttribute('aria-selected', s === state.status ? 'true' : 'false');
        });
        moveThumb();
    }

    function renderDetail() {
        if (state.detailId === null) { return; }
        var it = byId(state.detailId);
        if (it) {
            detailBody.innerHTML = detailHTML(it);
            bindDetailCounterForm(it);
            bindDetailSettlementControls(it);
        }
    }

    function bindDetailSettlementControls(it) {
        var bookingId = it.bookingId || it.id;
        var tokenEl = root.querySelector('input[name="__RequestVerificationToken"]');
        var tokenVal = tokenEl ? tokenEl.value : '';

        var overdueForm = $('bi-overdue-proof-form');
        if (overdueForm) {
            var overdueFileInput = $('bi-overdue-proof-file');
            var overduePreview = $('bi-overdue-proof-preview');
            var selectedOverdueFile = null;

            if (overdueFileInput) {
                overdueFileInput.addEventListener('change', function () {
                    var file = overdueFileInput.files && overdueFileInput.files[0] ? overdueFileInput.files[0] : null;
                    if (!file) {
                        selectedOverdueFile = null;
                        if (overduePreview) { overduePreview.innerHTML = ''; overduePreview.hidden = true; }
                        return;
                    }
                    if (!/^image\//i.test(file.type)) {
                        toast('Select a valid image file (JPG, PNG, WEBP, or GIF).');
                        overdueFileInput.value = '';
                        selectedOverdueFile = null;
                        if (overduePreview) { overduePreview.innerHTML = ''; overduePreview.hidden = true; }
                        return;
                    }
                    if (file.size > 5 * 1024 * 1024) {
                        toast('Proof of payment image must be 5 MB or smaller.');
                        overdueFileInput.value = '';
                        selectedOverdueFile = null;
                        if (overduePreview) { overduePreview.innerHTML = ''; overduePreview.hidden = true; }
                        return;
                    }
                    selectedOverdueFile = file;
                    if (overduePreview) {
                        var url = URL.createObjectURL(file);
                        overduePreview.innerHTML = '<div class="bi-photo-preview"><img src="' + esc(url) + '" alt="Selected overdue proof" /></div>';
                        overduePreview.hidden = false;
                    }
                });
            }

            overdueForm.addEventListener('submit', function (e) {
                e.preventDefault();
                var file = selectedOverdueFile || (overdueFileInput && overdueFileInput.files && overdueFileInput.files[0] ? overdueFileInput.files[0] : null);
                if (!file) { toast('Attach a proof of payment image first.'); return; }
                var btn = $('bi-overdue-proof-btn');
                if (btn) { btn.disabled = true; btn.textContent = 'Submitting…'; }
                var body = new FormData();
                if (tokenVal) body.append('__RequestVerificationToken', tokenVal);
                body.append('id', bookingId);
                body.append('proofFile', file, file.name);
                fetch(root.getAttribute('data-overdue-proof-url'), { method: 'POST', credentials: 'same-origin', body: body })
                    .then(function (r) { return r.json().then(function (res) { if (!r.ok || !res.ok) throw new Error(res.message || 'Could not submit overdue proof.'); return res; }); })
                    .then(function (res) {
                        it.overdueFeeAmount = res.overdueFeeAmount || overdueAmountFor(it);
                        it.overduePaymentStatus = res.overduePaymentStatus || 'PROOF_SUBMITTED';
                        it.overduePaymentProofUrl = res.overduePaymentProofUrl || it.overduePaymentProofUrl;
                        it.overdueProofSubmittedAt = res.overdueProofSubmittedAtFormatted || it.overdueProofSubmittedAt;
                        it.overduePaymentConfirmed = !!res.overduePaymentConfirmed;
                        renderDetail();
                        toast(res.message || 'Overdue proof of payment submitted.');
                    })
                    .catch(function (err) {
                        if (btn) { btn.disabled = false; btn.textContent = 'Submit Proof of Payment'; }
                        toast(err.message || 'Could not submit overdue proof.');
                    });
            });
        }

        var proofForm = $('bi-settlement-proof-form');
        if (proofForm) {
            var uploader = createBiPhotoUploader($('bi-settle-photos'), $('bi-settle-dropzone'), $('bi-settle-previews'), 5);
            proofForm.addEventListener('submit', function (e) {
                e.preventDefault();
                var files = uploader.getFiles();
                if (!files.length) { toast('Please upload at least one proof of payment image.'); return; }
                var btn = $('bi-settle-submit-btn');
                if (btn) { btn.disabled = true; btn.textContent = 'Submitting…'; }
                var body = new FormData();
                if (tokenVal) body.append('__RequestVerificationToken', tokenVal);
                body.append('id', bookingId);
                files.forEach(function (file) { body.append('proofFiles', file, file.name); });
                fetch(root.getAttribute('data-settlement-proof-url'), { method: 'POST', credentials: 'same-origin', body: body })
                    .then(function (r) { return r.json().then(function (res) { if (!r.ok || !res.ok) throw new Error(res.message || 'Could not submit proof of payment.'); return res; }); })
                    .then(function (res) {
                        it.settlementStatus = res.settlementStatus || 'PROOF_SUBMITTED';
                        it.settlementProofUrls = res.settlementProofUrls || it.settlementProofUrls || [];
                        it.payerSettlementConfirmed = true;
                        it.borrowerSettlementConfirmed = !!res.borrowerSettlementConfirmed || it.borrowerSettlementConfirmed;
                        it.lenderSettlementConfirmed = !!res.lenderSettlementConfirmed || it.lenderSettlementConfirmed;
                        it.canSubmitSettlementProof = false;
                        renderDetail();
                        toast(res.message || 'Proof of payment submitted.');
                    })
                    .catch(function (err) {
                        if (btn) { btn.disabled = false; btn.textContent = 'Submit Proof of Payment'; }
                        toast(err.message || 'Could not submit proof of payment.');
                    });
            });
        }

        var confirmBtn = $('bi-settle-confirm-btn');
        if (confirmBtn) {
            confirmBtn.addEventListener('click', function () {
                confirmBtn.disabled = true;
                var body = new URLSearchParams();
                if (tokenVal) body.append('__RequestVerificationToken', tokenVal);
                body.append('id', bookingId);
                fetch(root.getAttribute('data-settlement-confirm-url'), {
                    method: 'POST',
                    credentials: 'same-origin',
                    headers: { 'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8', 'X-Requested-With': 'XMLHttpRequest' },
                    body: body.toString()
                })
                    .then(function (r) { return r.json().then(function (res) { if (!r.ok || !res.ok) throw new Error(res.message || 'Could not confirm settlement.'); return res; }); })
                    .then(function (res) {
                        it.settlementStatus = res.settlementStatus || 'SETTLED';
                        it.payerSettlementConfirmed = true;
                        it.recipientSettlementConfirmed = true;
                        it.borrowerSettlementConfirmed = true;
                        it.lenderSettlementConfirmed = true;
                        it.settledAt = res.settledAtFormatted || today();
                        it.canConfirmSettlementReceived = false;
                        it.canEscalateSettlement = false;
                        renderDetail();
                        toast(res.message || 'Settlement receipt confirmed.');
                    })
                    .catch(function (err) {
                        confirmBtn.disabled = false;
                        toast(err.message || 'Could not confirm settlement.');
                    });
            });
        }

        var escalateBtn = $('bi-settle-escalate-btn');
        if (escalateBtn) {
            escalateBtn.addEventListener('click', function () {
                escalateBtn.disabled = true;
                var body = new URLSearchParams();
                if (tokenVal) body.append('__RequestVerificationToken', tokenVal);
                body.append('id', bookingId);
                body.append('notes', '72-hour settlement deadline passed without confirmed payment.');
                fetch(root.getAttribute('data-settlement-escalate-url'), {
                    method: 'POST',
                    credentials: 'same-origin',
                    headers: { 'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8', 'X-Requested-With': 'XMLHttpRequest' },
                    body: body.toString()
                })
                    .then(function (r) { return r.json().then(function (res) { if (!r.ok || !res.ok) throw new Error(res.message || 'Could not escalate settlement.'); return res; }); })
                    .then(function (res) {
                        it.settlementStatus = 'OVERDUE';
                        it.settlementEscalated = true;
                        it.canEscalateSettlement = false;
                        renderDetail();
                        toast(res.message || 'Non-payment escalated to QCU Admin.');
                    })
                    .catch(function (err) {
                        escalateBtn.disabled = false;
                        toast(err.message || 'Could not escalate settlement.');
                    });
            });
        }
    }

    function createBiPhotoUploader(inputEl, dropzoneEl, previewEl, maxFiles) {
        var selected = [];
        var limit = maxFiles || 5;
        var maxBytes = 5 * 1024 * 1024;

        function syncInput() {
            if (!inputEl || typeof DataTransfer === 'undefined') return;
            var dt = new DataTransfer();
            selected.forEach(function (f) { dt.items.add(f); });
            inputEl.files = dt.files;
        }

        function render() {
            if (!previewEl) return;
            previewEl.innerHTML = '';
            if (!selected.length) { previewEl.hidden = true; return; }
            previewEl.hidden = false;
            selected.forEach(function (file, idx) {
                var card = document.createElement('div');
                card.className = 'bi-photo-preview';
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
                rm.className = 'bi-photo-preview__rm';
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
                previewEl.appendChild(card);
            });
        }

        function addFiles(fileList) {
            var incoming = fileList ? Array.prototype.slice.call(fileList) : [];
            incoming.forEach(function (f) {
                if (selected.length >= limit) { toast('Upload no more than ' + limit + ' photos.'); return; }
                if (f.type !== 'image/jpeg' && f.type !== 'image/png') { toast('Only JPG or PNG photos are supported.'); return; }
                if (f.size > maxBytes) { toast('Each photo must be 5 MB or smaller.'); return; }
                var dup = selected.some(function (x) { return x.name === f.name && x.size === f.size && x.lastModified === f.lastModified; });
                if (!dup) selected.push(f);
            });
            if (inputEl) inputEl.value = '';
            syncInput();
            render();
        }

        if (inputEl) {
            inputEl.addEventListener('change', function () {
                if (inputEl.files && inputEl.files.length) addFiles(inputEl.files);
            });
        }
        if (dropzoneEl) {
            dropzoneEl.addEventListener('dragover', function (e) { e.preventDefault(); dropzoneEl.classList.add('is-dragover'); });
            dropzoneEl.addEventListener('dragleave', function () { dropzoneEl.classList.remove('is-dragover'); });
            dropzoneEl.addEventListener('drop', function (e) {
                e.preventDefault(); dropzoneEl.classList.remove('is-dragover');
                if (e.dataTransfer && e.dataTransfer.files && e.dataTransfer.files.length) addFiles(e.dataTransfer.files);
            });
        }

        return {
            getFiles: function () { return selected.slice(); },
            clear: function () {
                selected = [];
                if (inputEl) inputEl.value = '';
                syncInput();
                render();
            }
        };
    }

    function bindDetailCounterForm(it) {
        var form = $('bi-counter-form');
        var input = $('bi-counter-photos');
        var previews = $('bi-counter-previews');
        var dropzone = $('bi-counter-dropzone');
        if (!form) return;

        var counterUploader = createBiPhotoUploader(input, dropzone, previews, 5);

        form.addEventListener('submit', function (e) {
            e.preventDefault();
            var statement = (form.elements.statement.value || '').trim();
            if (!statement) { toast('Enter your counter-statement before submitting.'); return; }
            var files = counterUploader.getFiles();
            if (files.length > 5) { toast('Upload no more than five supporting photos.'); return; }
            var submitBtn = $('bi-counter-submit');
            if (submitBtn) { submitBtn.disabled = true; submitBtn.textContent = 'Submitting…'; }
            var body = new FormData();
            var token = root.querySelector('input[name="__RequestVerificationToken"]');
            if (token) body.append('__RequestVerificationToken', token.value);
            body.append('id', it.id);
            body.append('statement', statement);
            files.forEach(function (file) { body.append('evidenceFiles', file, file.name); });
            fetch(root.getAttribute('data-counter-url'), { method: 'POST', credentials: 'same-origin', body: body })
                .then(function (r) { return r.json().then(function (res) { if (!r.ok || !res.ok) throw new Error(res.message || 'Counter-statement could not be saved.'); return res; }); })
                .then(function (res) {
                    it.respondentStatement = res.respondentStatement || statement;
                    it.respondentSubmittedAt = res.respondentSubmittedAtFormatted || '';
                    it.respondentEvidence = res.respondentEvidenceUrls || [];
                    renderDetail();
                    toast(res.message || 'Counter-statement submitted.');
                })
                .catch(function (err) {
                    if (submitBtn) { submitBtn.disabled = false; submitBtn.textContent = 'Submit Counter-Statement'; }
                    toast(err.message || 'Counter-statement could not be saved.');
                });
        });
    }

    function render() { renderTabs(); renderGrid(); renderDetail(); }

    function moveThumb() {
        if (!thumb) { return; }
        var active = root.querySelector('.bi-tab[aria-selected="true"]');
        if (!active || !active.offsetWidth) { return; }
        if (!thumbReady) { thumb.style.transition = 'none'; }
        thumb.style.width = active.offsetWidth + 'px';
        thumb.style.transform = 'translateX(' + active.offsetLeft + 'px)';
        if (!thumbReady) { void thumb.offsetWidth; thumb.style.transition = ''; thumbReady = true; }
    }

    function buildCategoryMenu() {
        var names = categoryOrder.slice();
        items.forEach(function (i) { if (names.indexOf(i.category) === -1) { names.push(i.category); } });
        var html = '<li><button type="button" role="option" class="is-selected" data-value="">All Categories <span>' + items.length + '</span></button></li>';
        names.forEach(function (n) {
            var c = items.filter(function (i) { return i.category === n; }).length;
            html += '<li><button type="button" role="option" data-value="' + esc(n) + '">' + esc(n) + ' <span>' + c + '</span></button></li>';
        });
        catMenu.innerHTML = html;
    }

    function buildTransactionHistory() {
        var tbody = $('bi-history-body');
        if (!tbody) return;

        var completedItems = items.filter(function (i) { return ['Completed', 'Cancelled', 'Declined', 'Rejected'].indexOf(i.status) >= 0; });

        if (completedItems.length === 0) {
            tbody.innerHTML = '<tr><td colspan="6" style="text-align:center; color:var(--text-secondary); padding: 40px;">No transactions found.</td></tr>';
            return;
        }

        tbody.innerHTML = completedItems.map(function (it) {
            return '<tr>' +
                '<td><strong>' + esc(it.txn) + '</strong></td>' +
                '<td>' + esc(it.steps.requested || it.period.split('\u2013')[0].trim()) + '</td>' +
                '<td><strong>' + esc(it.name) + '</strong></td>' +
                '<td>' + esc(it.lender) + '</td>' +
                '<td>' + esc(it.status) + '</td>' +
                '<td class="us-right"><span>' + PESO + it.total + '</span></td>' +
                '</tr>';
        }).join('');
    }

    function tick() {
        var changed = false;
        items.forEach(function (it) {
            if (!isInUse(it)) { return; }
            var st = stageOf(it);
            if (st !== it.stage) { it.stage = st; changed = true; }
        });
        if (changed) { render(); return; }
        items.forEach(function (it) {
            if (!isInUse(it)) { return; }
            var t = timerInfo(it), late = lateInfo(it), id = it.id;
            var mini = root.querySelector('[data-tmini="' + id + '"]');
            if (mini) {
                mini.textContent = t.value;
                root.querySelector('[data-tlabel="' + id + '"]').textContent = t.label;
                root.querySelector('[data-tbox-mini="' + id + '"]').className = 'bi-card__timer bi-card__timer--' + t.cls;
            }
            var box = root.querySelector('[data-tbox="' + id + '"]');
            if (box) {
                box.className = 'bi-timer bi-timer--' + t.cls;
                box.querySelector('[data-tbox-label]').textContent = t.label;
                box.querySelector('[data-tbox-value]').textContent = t.value;
                box.querySelector('[data-tbox-note]').textContent = t.note;
            }
            if (late.over) {
                [].slice.call(root.querySelectorAll('[data-lfee="' + id + '"]')).forEach(function (el) { el.textContent = money(late.fee); });
                [].slice.call(root.querySelectorAll('[data-lfee-step="' + id + '"]')).forEach(function (el) { el.textContent = money(late.fee) + ' late fee'; });
                [].slice.call(root.querySelectorAll('[data-lstep="' + id + '"]')).forEach(function (el) { el.textContent = human(late.ms) + ' late'; });
                [].slice.call(root.querySelectorAll('[data-lover="' + id + '"]')).forEach(function (el) { el.textContent = human(late.ms) + ' late'; });
                [].slice.call(root.querySelectorAll('[data-ltotal="' + id + '"]')).forEach(function (el) { el.textContent = money(Number(it.total) + late.fee); });
                [].slice.call(root.querySelectorAll('[data-lcalc="' + id + '"]')).forEach(function (el) { el.textContent = '(' + late.minutes + ' min x ' + money(perMinute(it)) + ')'; });
                var dueAmt = overdueAmountFor(it);
                [].slice.call(root.querySelectorAll('[data-overdue-due="' + id + '"]')).forEach(function (el) { el.textContent = money(dueAmt); });
                if (state.detailId === id && !$('bi-overdue-card') && dueAmt > 0) {
                    renderDetail();
                }
            }
        });
    }
    setInterval(tick, 1000);

    function toast(msg) {
        toastEl.textContent = msg;
        toastEl.classList.add('is-on');
        try { if (toastEl.showPopover) { if (toastEl.matches(':popover-open')) { toastEl.hidePopover(); } toastEl.showPopover(); } } catch (e) { }
        clearTimeout(toastTimer);
        toastTimer = setTimeout(function () {
            toastEl.classList.remove('is-on');
            try { if (toastEl.hidePopover && toastEl.matches(':popover-open')) { toastEl.hidePopover(); } } catch (e) { }
        }, 3800);
    }

    function openDialog(d) { if (d && typeof d.showModal === 'function' && !d.open) { d.showModal(); } }
    function closeDialog(d) { if (d && d.open) { d.close(); } }

    function postAction(url, values, callback, onError) {
        var token = root.querySelector('input[name="__RequestVerificationToken"]');
        var body = new URLSearchParams();
        body.append('__RequestVerificationToken', token ? token.value : '');
        Object.keys(values).forEach(function (key) { body.append(key, values[key] === null || values[key] === undefined ? '' : values[key]); });
        fetch(url, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8', 'X-Requested-With': 'XMLHttpRequest', 'Accept': 'application/json' }, body: body.toString() })
            .then(function (response) { return response.json().then(function (result) { if (!response.ok) { throw new Error(result.message || 'The request could not be completed.'); } return result; }); })
            .then(function (result) { if (!result.ok) { throw new Error(result.message || 'The request could not be completed.'); } callback(result); })
            .catch(function (error) {
                if (onError) { onError(); }
                var msg = error.message || 'The request could not be completed. Refresh and try again.';
                if (window.UniShareUI && window.UniShareUI.toast && typeof window.UniShareUI.toast.error === 'function') {
                    window.UniShareUI.toast.error(msg);
                } else {
                    toast(msg);
                }
            });
    }

    function postCondition(id, phase, formId, callback, onError) {
        var formEl = $(formId);
        var files = formEl.querySelector('[name="conditionPhotos"]').files;
        if (files.length > 5) { if (onError) { onError(); } toast('Upload no more than five condition photos.'); return; }
        var body = new FormData();
        var token = root.querySelector('input[name="__RequestVerificationToken"]');
        body.append('id', id);
        body.append('phase', phase);
        body.append('condition', formEl.querySelector('[name="condition"]').value);
        body.append('notes', formEl.querySelector('[name="conditionNotes"]').value);
        if (token) body.append('__RequestVerificationToken', token.value);
        Array.prototype.forEach.call(files, function (file) { body.append('photos', file, file.name); });
        fetch(root.getAttribute('data-condition-url'), { method: 'POST', credentials: 'same-origin', body: body })
            .then(function (response) { return response.json().then(function (result) { if (!response.ok || !result.ok) throw new Error(result.message || 'Condition details could not be saved.'); return result; }); })
            .then(callback)
            .catch(function (error) { if (onError) { onError(); } toast(error.message || 'Condition details could not be saved.'); });
    }

    var returnPhotoUploader = createBiPhotoUploader($('bi-return-photos'), $('bi-return-dropzone'), $('bi-return-previews'), 5);
    var confirmPhotoUploader = createBiPhotoUploader(
        $('bi-confirm-photos'),
        $('bi-confirm-dropzone'),
        $('bi-confirm-previews'),
        5
    );
    var reportPhotoUploader = createBiPhotoUploader(
        $('bi-report-evidence') || document.querySelector('#bi-report-form [name="evidenceFiles"]'),
        $('bi-report-dropzone'),
        $('bi-report-previews'),
        5
    );

    function renderReturnPreviews() {
        returnPhotoUploader.clear();
    }

    function populateConfirmModalVerification(it) {
        var ownerDone = !!it.ownerHandoverConfirmed;
        var borrowerDone = !!it.borrowerHandoverConfirmed;
        var count = (ownerDone ? 1 : 0) + (borrowerDone ? 1 : 0);

        if ($('bi-confirm-txn')) $('bi-confirm-txn').textContent = it.txn || '';
        if ($('bi-confirm-progress')) $('bi-confirm-progress').textContent = count + ' of 2 Verified';

        var ownerCard = $('bi-confirm-owner-card');
        var ownerChip = $('bi-confirm-owner-chip');
        var ownerFoot = $('bi-confirm-owner-foot');
        if ($('bi-confirm-owner-name')) $('bi-confirm-owner-name').textContent = it.lender || 'Owner';
        if ($('bi-confirm-owner-msg')) $('bi-confirm-owner-msg').textContent = ownerDone ? 'The owner has confirmed the physical handover.' : 'The owner hasn\u2019t confirmed the physical handover yet.';
        if (ownerChip) ownerChip.textContent = ownerDone ? 'Confirmed' : 'Awaiting Confirmation';
        if (ownerFoot) ownerFoot.textContent = ownerDone ? 'Confirmed' : 'Waiting for the owner';
        if (ownerCard) ownerCard.className = 'bi-verify-card ' + (ownerDone ? 'is-confirmed' : 'is-awaiting');

        var brwCard = $('bi-confirm-borrower-card');
        var brwChip = $('bi-confirm-borrower-chip');
        var brwFoot = $('bi-confirm-borrower-foot');
        if ($('bi-confirm-borrower-msg')) $('bi-confirm-borrower-msg').textContent = borrowerDone ? 'You have confirmed the physical handover.' : 'You haven\u2019t confirmed the physical handover yet.';
        if (brwChip) brwChip.textContent = borrowerDone ? 'Confirmed' : 'Awaiting Confirmation';
        if (brwFoot) brwFoot.textContent = borrowerDone ? 'Confirmed' : 'Your confirmation required';
        if (brwCard) brwCard.className = 'bi-verify-card ' + (borrowerDone ? 'is-confirmed' : 'is-awaiting');

        var noshowBtn = $('bi-confirm-noshow');
        if (noshowBtn) {
            noshowBtn.hidden = !it.canReportNoShow || !!it.noShowReported;
        }
        syncConfirmHandoverState();
    }

    function syncConfirmHandoverState() {
        var submitBtn = $('bi-confirm-submit');
        var condSelect = $('bi-confirm-condition');
        var hint = $('bi-confirm-condition-hint');
        var hasCondition = !!(condSelect && condSelect.value);
        if (submitBtn) {
            submitBtn.disabled = !hasCondition;
            submitBtn.innerHTML = '<span aria-hidden="true">&#10003;</span><span>Confirm Handover</span>';
        }
        if (hint) {
            hint.hidden = hasCondition;
        }
    }

    function openAsk(dialogId, formId, id, fields) {
        var it = byId(id);
        if (!it) { return; }
        state.pendingId = id;
        $(formId).reset();
        if (formId === 'bi-return-form') { returnPhotoUploader.clear(); }
        if (formId === 'bi-confirm-form') {
            confirmPhotoUploader.clear();
            populateConfirmModalVerification(it);
        }
        if (formId === 'bi-report-form') { reportPhotoUploader.clear(); }
        fields.forEach(function (f) { $(f[0]).textContent = f[1](it); });
        openDialog($(dialogId));
    }

    function doHandover(id) {
        var it = byId(id);
        if (!it || !isAwaiting(it)) { return; }
        var submitBtn = $('bi-confirm-submit');
        function restoreBtn() {
            if (submitBtn) {
                submitBtn.disabled = false;
                submitBtn.innerHTML = '<span aria-hidden="true">&#10003;</span><span>Confirm Handover</span>';
            }
        }
        var condSelect = $('bi-confirm-condition');
        var selectedCond = condSelect ? condSelect.value : '';
        if (!selectedCond) {
            syncConfirmHandoverState();
            return;
        }
        if (submitBtn) { submitBtn.disabled = true; submitBtn.textContent = 'Submitting…'; }
        postCondition(id, 'HANDOVER', 'bi-confirm-form', function () {
            postAction(root.getAttribute('data-handover-url'), { id: id, received: true, condition: selectedCond }, function (result) {
                restoreBtn();
                it.borrowerHandoverConfirmed = true; it.canConfirmHandover = false;
                it.handover = !!it.ownerHandoverConfirmed;
                if (it.handover) {
                    var startIso = result.handoverAt || new Date().toISOString();
                    var fallbackEndMs = Date.now() + (it.hours === -3 ? 3 * 60000 : it.hours * 3600000);
                    var endIso = result.expectedReturnAt || new Date(fallbackEndMs).toISOString();
                    var parsedEndMs = new Date(endIso).getTime();
                    it.status = 'Ongoing';
                    it.handoverAt = startIso;
                    it.expectedReturnAt = endIso;
                    it.endsAt = !isNaN(parsedEndMs) ? parsedEndMs : fallbackEndMs;
                    it.steps.handover = today();
                } else {
                    it.status = 'Accepted'; it.endsAt = null;
                }
                closeDialog($('bi-confirm'));
                render(); toast(result.message);
            }, restoreBtn);
        }, restoreBtn);
    }

    function doReturn(id) {
        var it = byId(id);
        if (!it || !isInUse(it)) { return; }
        var submitBtn = $('bi-return-submit');
        function restoreBtn() {
            if (submitBtn) { submitBtn.disabled = false; submitBtn.textContent = 'Return Item'; }
        }
        if (submitBtn) { submitBtn.disabled = true; submitBtn.textContent = 'Submitting…'; }
        postCondition(id, 'RETURN', 'bi-return-form', function () {
            postAction(root.getAttribute('data-return-url'), { id: id, returned: true }, function (result) {
                restoreBtn();
                it.status = 'Return Requested'; it.returnRequested = true;
                it.returnRequestedOn = new Date().toLocaleString('en-US', { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' });
                closeDialog($('bi-return'));
                render(); toast(result.message);
            }, restoreBtn);
        }, restoreBtn);
    }

    function doDispute(id, reason, details, evidenceInput) {
        var it = byId(id);
        if (!it || it.status === 'Disputed' || it.status === 'Completed' || it.returnRequested) { return; }
        var files = evidenceInput && evidenceInput.files ? evidenceInput.files : [];
        if (files.length > 5) { toast('Upload no more than five evidence photos.'); return; }
        var body = new FormData();
        var token = root.querySelector('input[name="__RequestVerificationToken"]');
        if (token) body.append('__RequestVerificationToken', token.value);
        body.append('id', id);
        body.append('reason', reason);
        body.append('details', details || '');
        Array.prototype.forEach.call(files, function (file) { body.append('evidenceFiles', file, file.name); });

        fetch(root.getAttribute('data-dispute-url'), {
            method: 'POST',
            credentials: 'same-origin',
            headers: { 'X-Requested-With': 'XMLHttpRequest', 'Accept': 'application/json' },
            body: body
        })
            .then(function (response) { return response.json().then(function (result) { if (!response.ok || !result.ok) throw new Error(result.message || 'The dispute could not be submitted.'); return result; }); })
            .then(function (result) {
                if (it.endsAt !== null) { var left = it.endsAt - Date.now(); it.pausedMs = left >= 0 ? left : 0; if (left < 0) it.lateMs = -left; it.endsAt = null; }
                it.status = 'Disputed'; it.dispute = details ? reason + ': ' + details : reason;
                closeDialog($('bi-report'));
                render(); toast(result.message);
            })
            .catch(function (error) { toast(error.message || 'The dispute could not be submitted.'); });
    }

    function doNoShow(id, reason) {
        var it = byId(id);
        if (!it || !it.canReportNoShow) { return; }
        var targetBookingId = it.bookingId || it.id;
        postAction(root.getAttribute('data-noshow-url'), { bookingId: targetBookingId, reason: reason }, function (result) {
            it.canReportNoShow = false;
            it.noShowReported = true;
            closeDialog($('bi-noshow'));
            render();
            toast(result.message || 'No-show report submitted.');
        });
    }

    function doRate(id, itemRating, ownerRating, review, onDone, onError) {
        var it = byId(id);
        if (!it || !it.canReview || it.hasReviewed) {
            var errMsg = 'Only completed, unreviewed rentals can be reviewed.';
            if (window.UniShareUI && window.UniShareUI.toast && typeof window.UniShareUI.toast.error === 'function') {
                window.UniShareUI.toast.error(errMsg);
            } else {
                toast(errMsg);
            }
            if (onError) onError();
            return;
        }
        postAction(root.getAttribute('data-rate-url'), { id: id, rating: ownerRating, ownerRating: ownerRating, itemConditionRating: itemRating, itemRating: itemRating, review: review || '' }, function (result) {
            it.rating = itemRating;
            it.itemRating = itemRating;
            it.ownerRating = ownerRating;
            it.review = review || '';
            it.canReview = false;
            it.hasReviewed = true;
            if (onDone) onDone();
            render();
            if (state.detailId === id && detail && detail.open) { renderDetail(); }
            if (window.UniShareUI && window.UniShareUI.toast && typeof window.UniShareUI.toast.success === 'function') {
                window.UniShareUI.toast.success(result.message);
            } else {
                toast(result.message);
            }
        }, onError);
    }

    function act(name, id) {
        if (name === 'handover') { openAsk('bi-confirm', 'bi-confirm-form', id, [['bi-confirm-item', function (i) { return i.name; }], ['bi-confirm-lender', function (i) { return i.lender; }]]); }
        else if (name === 'return') { openAsk('bi-return', 'bi-return-form', id, [['bi-return-item', function (i) { return i.name; }], ['bi-return-lender', function (i) { return i.lender; }]]); }
        else if (name === 'report') { openAsk('bi-report', 'bi-report-form', id, [['bi-report-item', function (i) { return i.name; }]]); }
        else if (name === 'noshow') { openAsk('bi-noshow', 'bi-noshow-form', id, [['bi-noshow-item', function (i) { return i.name; }], ['bi-noshow-lender', function (i) { return i.lender; }]]); }
        else if (name === 'rate') {
            var it = byId(id);
            if (!it || !it.canReview || it.hasReviewed) {
                var errMsg = 'Only completed, unreviewed rentals can be reviewed.';
                if (window.UniShareUI && window.UniShareUI.toast && typeof window.UniShareUI.toast.error === 'function') {
                    window.UniShareUI.toast.error(errMsg);
                } else {
                    toast(errMsg);
                }
                return;
            }
            state.pendingId = id;
            $('bi-rate-form').reset();
            if ($('bi-rate-avatar')) $('bi-rate-avatar').textContent = it.initials || 'ST';
            $('bi-rate-item').textContent = it.name;
            $('bi-rate-lender').textContent = it.lender;
            var rateThumb = $('bi-rate-thumb');
            if (rateThumb) {
                rateThumb.innerHTML = it.image ? '<img src="' + esc(it.image) + '" alt="" />' : '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="1.8"><rect x="3" y="3" width="18" height="18" rx="3"/><path d="M3 9h18M9 21V9"/></svg>';
            }
            if (typeof resetRateLenderUI === 'function') resetRateLenderUI();
            openDialog($('bi-rate'));
        }
        else if (name === 'cancel') {
            var cancelIt = byId(id);
            if (!cancelIt || cancelIt.status !== 'Pending' || cancelIt.canConfirmHandover) {
                toast('Only pending requests awaiting approval can be cancelled.');
                return;
            }
            state.pendingId = id;
            if ($('bi-cancel-form')) $('bi-cancel-form').reset();
            if ($('bi-cancel-item')) $('bi-cancel-item').textContent = cancelIt.name;
            if ($('bi-cancel-lender')) $('bi-cancel-lender').textContent = cancelIt.lender;
            var cancelSubmit = $('bi-cancel-submit');
            if (cancelSubmit) { cancelSubmit.disabled = false; cancelSubmit.textContent = 'Confirm Cancellation'; }
            openDialog($('bi-cancel'));
        }
        else if (name === 'history') {
            buildTransactionHistory();
            openDialog($('bi-history'));
        }
    }

    function openDetail(id) {
        state.detailId = id;
        renderDetail();
        openDialog(detail);
    }

    root.addEventListener('click', function (e) {
        var messageButton = e.target.closest('[data-msg-lender]');
        if (messageButton) {
            e.stopPropagation();
            var convId = messageButton.getAttribute('data-conversation-id') || '';
            var params = convId
                ? new URLSearchParams({ conversationId: convId })
                : new URLSearchParams({
                    userId: messageButton.getAttribute('data-owner-id') || '',
                    itemId: messageButton.getAttribute('data-item-id') || '',
                    bookingId: messageButton.getAttribute('data-booking-id') || ''
                });

            window.location.href = root.getAttribute('data-messages-url') + '?' + params.toString();
            return;
        }
        var btn = e.target.closest('[data-act]');
        if (btn) { e.stopPropagation(); act(btn.getAttribute('data-act'), btn.getAttribute('data-id')); return; }
        if (e.target.closest('[data-stop]') || e.target.closest('.bi-rate-form')) { return; }
        var card = e.target.closest('.bi-card');
        if (card && grid.contains(card)) { openDetail(card.getAttribute('data-id')); }
    });
    grid.addEventListener('keydown', function (e) {
        if ((e.key === 'Enter' || e.key === ' ') && e.target.classList && e.target.classList.contains('bi-card')) {
            e.preventDefault();
            openDetail(e.target.getAttribute('data-id'));
        }
    });

    $('bi-confirm-form').addEventListener('submit', function (e) { e.preventDefault(); doHandover(state.pendingId); });
    if ($('bi-confirm-condition')) {
        $('bi-confirm-condition').addEventListener('change', syncConfirmHandoverState);
    }
    if ($('bi-confirm-noshow')) {
        $('bi-confirm-noshow').addEventListener('click', function () {
            var id = state.pendingId;
            closeDialog($('bi-confirm'));
            if (id) act('noshow', id);
        });
    }
    $('bi-return-form').addEventListener('submit', function (e) { e.preventDefault(); doReturn(state.pendingId); });
    $('bi-report-form').addEventListener('submit', function (e) {
        e.preventDefault();
        var f = e.target;
        doDispute(state.pendingId, f.elements.reason.value, f.elements.details.value.trim(), f.elements.evidenceFiles);
    });
    if ($('bi-cancel-form')) {
        $('bi-cancel-form').addEventListener('submit', function (e) {
            e.preventDefault();
            var it = byId(state.pendingId);
            if (!it || it.status !== 'Pending' || it.canConfirmHandover) {
                closeDialog($('bi-cancel'));
                return;
            }
            var submitBtn = $('bi-cancel-submit');
            var reasonEl = $('bi-cancel-reason');
            var reason = reasonEl ? reasonEl.value.trim() : '';
            function restoreBtn() {
                if (submitBtn) { submitBtn.disabled = false; submitBtn.textContent = 'Confirm Cancellation'; }
            }
            if (submitBtn) { submitBtn.disabled = true; submitBtn.textContent = 'Cancelling...'; }
            postAction(root.getAttribute('data-cancel-url'), { id: it.bookingId || it.id, reason: reason }, function (result) {
                restoreBtn();
                it.status = 'Cancelled';
                closeDialog($('bi-cancel'));
                if (detail && detail.open) closeDialog(detail);
                render();
                if (window.UniShareUI && window.UniShareUI.toast && typeof window.UniShareUI.toast.success === 'function') {
                    window.UniShareUI.toast.success(result.message);
                } else {
                    toast(result.message);
                }
            }, restoreBtn);
        });
    }

    if ($('bi-noshow-form')) {
        $('bi-noshow-form').addEventListener('submit', function (e) {
            e.preventDefault();
            var f = e.target;
            var reason = (f.elements.reason.value || '').trim();
            if (!reason) { toast('Enter the no-show details before submitting.'); return; }
            doNoShow(state.pendingId, reason);
        });
    }

    var OWNER_RATE_LABELS = { 1: '1 \u2014 Poor', 2: '2 \u2014 Fair', 3: '3 \u2014 Good', 4: '4 \u2014 Very Good', 5: '5 \u2014 Excellent' };
    var ITEM_RATE_LABELS = { 1: '1 \u2014 Poor Condition', 2: '2 \u2014 Fair Condition', 3: '3 \u2014 Good Condition', 4: '4 \u2014 Very Good Condition', 5: '5 \u2014 Like New / Accurate' };
    var resetRateLenderUI = null;
    (function () {
        var tagsWrap = $('bi-rate-tags');
        var textarea = $('rate-review');
        var counter = $('bi-rate-counter');
        var submitBtn = $('bi-rate-submit');

        function wireStarGroup(wrapId, descId, inputId, labels) {
            var wrap = $(wrapId);
            var desc = $(descId);
            var input = $(inputId);
            var currentVal = 5;

            function paint(val, hover) {
                if (!wrap) return;
                var btns = wrap.querySelectorAll('.us-review-star-btn');
                for (var i = 0; i < btns.length; i++) {
                    var s = Number(btns[i].getAttribute('data-star')) || 0;
                    btns[i].classList.toggle('is-active', !hover && s <= currentVal);
                    btns[i].classList.toggle('is-hover', !!hover && s <= val);
                }
                if (desc) desc.textContent = labels[hover ? val : currentVal] || labels[5];
            }

            if (wrap) {
                wrap.addEventListener('click', function (e) {
                    var btn = e.target.closest('.us-review-star-btn');
                    if (!btn) return;
                    currentVal = Number(btn.getAttribute('data-star')) || 5;
                    if (input) input.value = String(currentVal);
                    paint(currentVal, false);
                });
                wrap.addEventListener('mouseover', function (e) {
                    var btn = e.target.closest('.us-review-star-btn');
                    if (btn) paint(Number(btn.getAttribute('data-star')) || currentVal, true);
                });
                wrap.addEventListener('mouseleave', function () { paint(currentVal, false); });
            }

            return function reset() {
                currentVal = 5;
                if (input) input.value = '5';
                paint(5, false);
            };
        }

        var resetOwnerStars = wireStarGroup('bi-rate-owner-stars', 'bi-rate-owner-descriptor', 'bi-rate-owner-val', OWNER_RATE_LABELS);
        var resetItemStars = wireStarGroup('bi-rate-item-stars', 'bi-rate-item-descriptor', 'bi-rate-item-val', ITEM_RATE_LABELS);

        resetRateLenderUI = function () {
            resetOwnerStars();
            resetItemStars();
            if (tagsWrap) {
                var tags = tagsWrap.querySelectorAll('.us-review-tag');
                for (var t = 0; t < tags.length; t++) tags[t].classList.remove('is-selected');
            }
            if (counter) counter.textContent = '0 / 300';
            if (submitBtn) { submitBtn.disabled = false; submitBtn.textContent = 'Submit Review'; }
        };

        if (tagsWrap) {
            tagsWrap.addEventListener('click', function (e) {
                var tag = e.target.closest('.us-review-tag');
                if (tag) tag.classList.toggle('is-selected');
            });
        }
        if (textarea && counter) {
            textarea.addEventListener('input', function () {
                counter.textContent = textarea.value.length + ' / 300';
            });
        }
    })();

    $('bi-rate-form').addEventListener('submit', function (e) {
        e.preventDefault();
        var itemRating = parseInt(($('bi-rate-item-val') && $('bi-rate-item-val').value) || '5', 10);
        var ownerRating = parseInt(($('bi-rate-owner-val') && $('bi-rate-owner-val').value) || '5', 10);
        var rawComment = ($('rate-review') ? $('rate-review').value : '').trim();
        var selectedTags = [];
        var tagsWrap = $('bi-rate-tags');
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

        var submitBtn = $('bi-rate-submit');
        if (submitBtn) { submitBtn.disabled = true; submitBtn.textContent = 'Submitting...'; }
        doRate(state.pendingId, itemRating, ownerRating, combined,
            function () { closeDialog($('bi-rate')); },
            function () { if (submitBtn) { submitBtn.disabled = false; submitBtn.textContent = 'Submit Review'; } });
    });

    [].slice.call(root.querySelectorAll('dialog.bi-dialog')).forEach(function (d) {
        d.addEventListener('click', function (e) { if (e.target === d || e.target.closest('[data-close]')) { d.close(); } });
    });
    detail.addEventListener('close', function () { state.detailId = null; });

    tabs.forEach(function (t, i) {
        t.addEventListener('click', function () {
            state.status = t.getAttribute('data-status');
            grid.classList.remove('is-switching'); void grid.offsetWidth; grid.classList.add('is-switching'); grid.scrollTop = 0;
            renderTabs(); renderGrid();
        });
        t.addEventListener('keydown', function (e) {
            var next = e.key === 'ArrowRight' ? i + 1 : (e.key === 'ArrowLeft' ? i - 1 : -1);
            if (next < 0 || next >= tabs.length) { return; }
            e.preventDefault(); tabs[next].focus(); tabs[next].click();
        });
    });
    if (tabsBox) { tabsBox.classList.add('bi-tabs--js'); }
    window.addEventListener('resize', moveThumb);
    window.addEventListener('load', moveThumb);
    if (window.ResizeObserver && tabsBox) { new ResizeObserver(moveThumb).observe(tabsBox); }
    if (document.fonts && document.fonts.ready) { document.fonts.ready.then(moveThumb); }

    search.addEventListener('input', function () { state.q = lower(search.value.trim()); grid.scrollTop = 0; renderGrid(); });

    function setMenu(open) {
        catMenu.hidden = !open;
        catBtn.setAttribute('aria-expanded', open ? 'true' : 'false');
        catBtn.classList.toggle('is-open', open);
    }
    catBtn.addEventListener('click', function (e) { e.stopPropagation(); setMenu(catMenu.hidden); });
    catMenu.addEventListener('click', function (e) {
        var opt = e.target.closest('button[data-value]');
        if (!opt) { return; }
        e.stopPropagation();
        [].slice.call(catMenu.querySelectorAll('button')).forEach(function (o) { o.classList.remove('is-selected'); });
        opt.classList.add('is-selected');
        state.category = opt.getAttribute('data-value') || '';
        catLabel.textContent = state.category || 'All Categories';
        setMenu(false);
        grid.classList.remove('is-switching'); void grid.offsetWidth; grid.classList.add('is-switching'); grid.scrollTop = 0;
        renderGrid();
    });
    document.addEventListener('click', function (e) { if (!catMenu.hidden && !catMenu.contains(e.target)) { setMenu(false); } });
    document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && !catMenu.hidden) { setMenu(false); catBtn.focus(); } });

    root.addEventListener('error', function (e) {
        var img = e.target;
        if (!img || !img.classList || !img.classList.contains('bi-photo')) { return; }
        var ph = document.createElement('span');
        ph.className = 'bi-nophoto';
        ph.textContent = 'No photo';
        img.parentNode.replaceChild(ph, img);
    }, true);

    /* -------------------------------------------------------- image hover preview */
    var hoverPreview = $('bi-hover-preview');
    var hoverImg = $('bi-hover-img');

    if (hoverPreview && hoverImg) {
        // Show preview on hover
        grid.addEventListener('mouseover', function (e) {
            if (e.target && e.target.classList.contains('bi-photo')) {
                var src = e.target.getAttribute('src');
                hoverImg.src = src;

                // Get mouse coordinates to position the pop-up
                var rect = e.target.getBoundingClientRect();

                // Position the preview right above the image
                hoverPreview.style.left = rect.left + 'px';
                hoverPreview.style.top = (rect.top - 10) + 'px'; // 10px gap above the image

                hoverPreview.classList.add('is-visible');
            }
        });

        // Hide preview on mouseout
        grid.addEventListener('mouseout', function (e) {
            if (e.target && e.target.classList.contains('bi-photo')) {
                hoverPreview.classList.remove('is-visible');
            }
        });
    }

    buildCategoryMenu();
    render();
})();

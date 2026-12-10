(function () {
    'use strict';

    var form = document.getElementById('rental-form');
    if (!form) return;

    var slots = ['09:00 AM', '10:00 AM', '11:00 AM', '12:00 PM', '01:00 PM', '02:00 PM', '03:00 PM', '04:00 PM', '05:00 PM', '06:00 PM', '07:00 PM', '08:00 PM', '09:00 PM', '10:00 PM', '11:00 PM', '12:00 AM'];
    var dayNumbers = { Sun: 0, Mon: 1, Tue: 2, Wed: 3, Thu: 4, Fri: 5, Sat: 6 };
    var configuredDays = (form.dataset.availableDays || '').split(',').map(function (day) { return dayNumbers[day.trim().slice(0, 3)]; }).filter(function (day) { return day !== undefined; });
    var ownerDays = configuredDays.length ? configuredDays : [0, 1, 2, 3, 4, 5, 6];
    var selected = new Date(); selected.setHours(0, 0, 0, 0);
    var month = new Date(selected.getFullYear(), selected.getMonth(), 1);
    var unavailable = [];
    var selectedTime = '';
    var requestNumber = 0;
    var isLoading = false;
    var rate = Number(form.dataset.hourlyRate) || 0;
    var rateAmount = Number(form.dataset.rateAmount) || 0;
    var durationUnitHours = Number(form.dataset.durationUnitHours) || 1;
    var dateInput = document.getElementById('handover-date');
    var timeInput = document.getElementById('handover-time');
    var durationInput = document.getElementById('duration');
    var slotContainer = document.getElementById('time-slots');
    var submitButtons = document.querySelectorAll('#rental-form .submit-btn, [form="rental-form"].submit-btn');

    var bookedWindows = [];
    try {
        bookedWindows = JSON.parse(form.dataset.bookedWindows || '[]').map(function (w) {
            return { start: new Date(w.startDateTime), end: new Date(w.endDateTime) };
        }).filter(function (w) { return !isNaN(w.start.getTime()) && !isNaN(w.end.getTime()); });
    } catch (e) { bookedWindows = []; }

    function parseSlotDateTime(date, slotText) {
        var parts = String(slotText || '').match(/(\d+):(\d+)\s*(AM|PM)/i);
        if (!parts || !date) return null;
        var hours = Number(parts[1]) % 12;
        if (parts[3].toUpperCase() === 'PM') hours += 12;
        return new Date(date.getFullYear(), date.getMonth(), date.getDate(), hours, Number(parts[2]), 0, 0);
    }

    function computeSlotEnd(slotStart, durationHours) {
        if (!slotStart) return null;
        var ms = durationHours === -3 ? 3 * 60000 : durationHours * 3600000;
        return new Date(slotStart.getTime() + ms);
    }

    function isSlotLocallyUnavailable(date, slotText, durationHours) {
        var slotStart = parseSlotDateTime(date, slotText);
        if (!slotStart) return true;
        if (slotStart <= new Date()) return true;
        var slotEnd = computeSlotEnd(slotStart, durationHours);
        return bookedWindows.some(function (w) {
            return slotStart < w.end && slotEnd > w.start;
        });
    }

    function $(id) { return document.getElementById(id); }
    function pad(value) { return value < 10 ? '0' + value : String(value); }
    function dateKey(date) { return date.getFullYear() + '-' + pad(date.getMonth() + 1) + '-' + pad(date.getDate()); }
    function isOwnerDay(date) { return ownerDays.indexOf(date.getDay()) >= 0; }
    function isSameDate(a, b) { return a && b && dateKey(a) === dateKey(b); }
    function hasFutureSlot(date) {
        var now = new Date();
        if (dateKey(date) !== dateKey(now)) return true;
        return slots.some(function (slot) {
            var parts = slot.match(/(\d+):(\d+) (AM|PM)/);
            var slotTime = new Date(date);
            slotTime.setHours((Number(parts[1]) % 12) + (parts[3] === 'PM' ? 12 : 0), Number(parts[2]), 0, 0);
            return slotTime > now;
        });
    }
    function setFirstScheduledDate() {
        for (var i = 0; i < 120; i++) {
            var date = new Date(); date.setHours(0, 0, 0, 0); date.setDate(date.getDate() + i);
            if (isOwnerDay(date) && hasFutureSlot(date)) { selected = date; return; }
        }
        selected = null;
    }
    function formatDate(date) {
        return date.toLocaleDateString('en-US', { weekday: 'short', month: 'short', day: 'numeric', year: 'numeric' });
    }
    function selectedDuration() { return Number(durationInput.value) || durationUnitHours; }
    function setStatusState(text, state) {
        var statusEl = $('availability-status');
        var pillEl = $('availability-pill');
        if (statusEl) statusEl.textContent = text;
        if (pillEl) {
            pillEl.classList.remove('availability-pill--loading', 'availability-pill--warn');
            if (state === 'loading') pillEl.classList.add('availability-pill--loading');
            else if (state === 'warn') pillEl.classList.add('availability-pill--warn');
        }
    }
    function updateCutoffHelper() {
        var helperEl = $('cutoff-helper');
        if (!helperEl) return;
        if (isLoading || !selected || !slots.length) {
            helperEl.hidden = true;
            return;
        }
        var hours = selectedDuration();
        var effectiveHours = hours === -3 ? (3 / 60) : hours;
        var cutoffSlot = slots[slots.length - 1];
        var lastAllowedIndex = slots.length - 1 - Math.ceil(effectiveHours);
        var hasAvailableBeforeCutoff = false;
        for (var i = 0; i <= lastAllowedIndex; i++) {
            if (unavailable.indexOf(slots[i]) < 0) {
                hasAvailableBeforeCutoff = true;
                break;
            }
        }
        var tailBlocked = lastAllowedIndex >= 0 && lastAllowedIndex < slots.length - 1;
        if (tailBlocked) {
            for (var j = lastAllowedIndex + 1; j < slots.length; j++) {
                if (unavailable.indexOf(slots[j]) < 0) {
                    tailBlocked = false;
                    break;
                }
            }
        }
        if (tailBlocked && hasAvailableBeforeCutoff) {
            helperEl.textContent = 'Slots after ' + slots[lastAllowedIndex] + ' are unavailable for a ' + hours + '-hour rental due to the ' + cutoffSlot + ' return cutoff.';
            helperEl.hidden = false;
        } else {
            helperEl.hidden = true;
        }
    }
    function computeRentalFee(hours) {
        if (rateAmount > 0) {
            if (hours === -3) {
                return durationUnitHours === -3 ? rateAmount : (rateAmount / Math.max(1, durationUnitHours)) * (3 / 60);
            }
            var unit = durationUnitHours === -3 ? (3 / 60) : Math.max(1, durationUnitHours);
            return (hours / unit) * rateAmount;
        }
        var effectiveHours = hours === -3 ? (3 / 60) : hours;
        return rate * effectiveHours;
    }
    function updateSummary() {
        var hours = selectedDuration();
        var isThreeMins = hours === -3;
        var labelText = isThreeMins ? '3 mins' : (hours + ' hour' + (hours === 1 ? '' : 's'));
        var formattedTotal = '₱' + computeRentalFee(hours).toFixed(2);
        $('duration-label').textContent = labelText;
        $('fee-total').textContent = formattedTotal;
        var mobileFeeEl = $('mobile-fee-total');
        if (mobileFeeEl) mobileFeeEl.textContent = formattedTotal;

        if (selected && selectedTime) {
            var parts = selectedTime.match(/(\d+):(\d+) (AM|PM)/);
            var handover = new Date(selected);
            handover.setHours((Number(parts[1]) % 12) + (parts[3] === 'PM' ? 12 : 0), Number(parts[2]), 0, 0);
            var returnAt = new Date(handover.getTime() + (isThreeMins ? 3 * 60000 : hours * 3600000));
            $('return-time').textContent = formatDate(returnAt) + ' · ' + returnAt.toLocaleTimeString('en-US', { hour: '2-digit', minute: '2-digit' }) + ' (' + (isThreeMins ? '3-min rental' : (hours + '-hour rental')) + ')';
        } else {
            $('return-time').textContent = 'Select an available handover time';
        }
        dateInput.value = selected ? dateKey(selected) : '';
        timeInput.value = selectedTime || '';
        $('time-select').value = selectedTime || '';
        var isDisabled = isLoading || !selected || !selectedTime || unavailable.indexOf(selectedTime) >= 0;
        submitButtons.forEach(function (btn) { btn.disabled = isDisabled; });
    }
    function renderCalendar() {
        var grid = $('calendar-grid');
        var first = new Date(month.getFullYear(), month.getMonth(), 1);
        var daysInMonth = new Date(month.getFullYear(), month.getMonth() + 1, 0).getDate();
        $('month-label').textContent = first.toLocaleDateString('en-US', { month: 'long', year: 'numeric' });
        grid.innerHTML = '';
        ['Su', 'Mo', 'Tu', 'We', 'Th', 'Fr', 'Sa'].forEach(function (label) {
            var heading = document.createElement('span'); heading.textContent = label; grid.appendChild(heading);
        });
        for (var blank = 0; blank < first.getDay(); blank++) grid.appendChild(document.createElement('span'));
        var todayMidnight = new Date(new Date().setHours(0, 0, 0, 0));
        for (var day = 1; day <= daysInMonth; day++) {
            var date = new Date(month.getFullYear(), month.getMonth(), day);
            var button = document.createElement('button');
            button.type = 'button'; button.textContent = day;
            var past = date < todayMidnight;
            var onSchedule = isOwnerDay(date);
            if (past) button.classList.add('past-day');
            if (!onSchedule) button.classList.add('owner-off');
            if (!past && onSchedule) button.classList.add('owner-day');
            if (past || !onSchedule) button.disabled = true;
            if (isSameDate(date, selected)) button.classList.add('selected');
            button.setAttribute('aria-label', formatDate(date) + (onSchedule && !past ? ', owner handover day' : ', unavailable'));
            button.addEventListener('click', function (chosenDate) {
                return function () { selected = chosenDate; selectedTime = ''; renderCalendar(); refreshAvailability(); };
            }(date));
            grid.appendChild(button);
        }
        var currentMonth = (month.getFullYear() - new Date().getFullYear()) * 12 + month.getMonth() - new Date().getMonth();
        $('prev-month').disabled = currentMonth <= 0;
        $('next-month').disabled = currentMonth >= 3;
    }
    function renderSlots() {
        slotContainer.innerHTML = '';
        slots.forEach(function (slot) {
            var blocked = isLoading || unavailable.indexOf(slot) >= 0;
            var button = document.createElement('button');
            button.type = 'button'; button.textContent = slot;
            button.className = blocked ? 'slot-unavailable' : 'slot-available';
            if (selectedTime === slot && !blocked) button.classList.add('selected');
            button.disabled = blocked;
            button.setAttribute('aria-label', slot + (blocked ? ', unavailable' : selectedTime === slot ? ', selected' : ', available'));
            button.addEventListener('click', function () {
                if (button.disabled) return;
                selectedTime = slot; renderSlots(); updateSummary();
            });
            slotContainer.appendChild(button);
        });
        updateCutoffHelper();
    }
    function refreshAvailability() {
        if (!selected) {
            unavailable = slots.slice(); isLoading = false;
            setStatusState('No handover days are available in the owner schedule.', 'warn');
            renderSlots(); updateSummary(); return;
        }
        var callId = ++requestNumber;
        isLoading = true; unavailable = slots.slice();
        setStatusState('Checking current bookings…', 'loading'); renderSlots(); updateSummary();
        var url = new URL(form.getAttribute('data-availability-url'), window.location.href);
        url.searchParams.set('id', form.querySelector('input[name="id"]').value);
        url.searchParams.set('date', dateKey(selected));
        url.searchParams.set('duration', String(selectedDuration()));
        fetch(url.toString(), { method: 'GET', cache: 'no-store', credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
            .then(function (response) { if (!response.ok) throw new Error('Availability could not be loaded.'); return response.json(); })
            .then(function (data) {
                if (callId !== requestNumber) return;
                slots = data.handoverSlots || [];
                var serverUnavailable = data.unavailableSlots || [];
                var dur = selectedDuration();
                unavailable = slots.filter(function (slot) {
                    return serverUnavailable.indexOf(slot) >= 0 || isSlotLocallyUnavailable(selected, slot, dur);
                });
                isLoading = false;
                if (slots.indexOf(selectedTime) < 0 || unavailable.indexOf(selectedTime) >= 0) selectedTime = slots.find(function (slot) { return unavailable.indexOf(slot) < 0; }) || '';
                if (selectedTime) {
                    setStatusState('Availability is up to date for ' + formatDate(selected) + '.', 'ready');
                } else {
                    setStatusState('No handover times are available for this date and duration.', 'warn');
                }
                renderSlots(); updateSummary();
            })
            .catch(function () {
                if (callId !== requestNumber) return;
                unavailable = slots.slice(); isLoading = false; selectedTime = '';
                setStatusState('Could not check availability. Refresh the page and try again.', 'warn');
                renderSlots(); updateSummary();
            });
    }

    $('prev-month').addEventListener('click', function () { month.setMonth(month.getMonth() - 1); renderCalendar(); });
    $('next-month').addEventListener('click', function () { month.setMonth(month.getMonth() + 1); renderCalendar(); });
    document.querySelectorAll('.duration-btn').forEach(function (button) {
        button.addEventListener('click', function () {
            document.querySelectorAll('.duration-btn').forEach(function (other) { other.classList.remove('active'); });
            button.classList.add('active'); durationInput.value = button.dataset.hours; updateSummary(); refreshAvailability();
        });
    });
    form.addEventListener('submit', function (event) {
        if (isLoading || !selectedTime || unavailable.indexOf(selectedTime) >= 0) {
            event.preventDefault();
            setStatusState('Choose an available handover time before submitting.', 'warn');
        }
    });

    setFirstScheduledDate();
    if (selected) month = new Date(selected.getFullYear(), selected.getMonth(), 1);
    renderCalendar(); updateSummary(); refreshAvailability();
})();

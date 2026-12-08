(function (window, document) {
    'use strict';

    if (window.UniShareUI) {
        return;
    }

    var VALID_VARIANTS = {
        'default': true,
        'danger': true,
        'warning': true,
        'success': true
    };

    var VALID_TOAST_TYPES = {
        'success': true,
        'error': true,
        'warning': true,
        'info': true
    };

    var modalOpen = false;
    var activeToastRegion = null;

    function normalizeVariant(variant) {
        var v = String(variant || 'default').toLowerCase();
        return VALID_VARIANTS[v] ? v : 'default';
    }

    function normalizeToastType(type) {
        var t = String(type || 'info').toLowerCase();
        return VALID_TOAST_TYPES[t] ? t : 'info';
    }

    function createSvgIcon(variant) {
        var ns = 'http://www.w3.org/2000/svg';
        var svg = document.createElementNS(ns, 'svg');
        svg.setAttribute('viewBox', '0 0 24 24');
        svg.setAttribute('fill', 'none');
        svg.setAttribute('stroke', 'currentColor');
        svg.setAttribute('stroke-width', '2');
        svg.setAttribute('stroke-linecap', 'round');
        svg.setAttribute('stroke-linejoin', 'round');
        svg.setAttribute('aria-hidden', 'true');

        var paths = [];
        if (variant === 'danger' || variant === 'error') {
            paths.push({ tag: 'circle', cx: '12', cy: '12', r: '9' });
            paths.push({ tag: 'line', x1: '12', y1: '8', x2: '12', y2: '12.5' });
            paths.push({ tag: 'line', x1: '12', y1: '16', x2: '12.01', y2: '16' });
        } else if (variant === 'warning') {
            paths.push({ tag: 'path', d: 'M10.29 3.86L1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0z' });
            paths.push({ tag: 'line', x1: '12', y1: '9', x2: '12', y2: '13' });
            paths.push({ tag: 'line', x1: '12', y1: '17', x2: '12.01', y2: '17' });
        } else if (variant === 'success') {
            paths.push({ tag: 'circle', cx: '12', cy: '12', r: '9' });
            paths.push({ tag: 'polyline', points: '9 12 11 14 15 10' });
        } else {
            paths.push({ tag: 'circle', cx: '12', cy: '12', r: '9' });
            paths.push({ tag: 'line', x1: '12', y1: '16', x2: '12', y2: '12' });
            paths.push({ tag: 'line', x1: '12', y1: '8', x2: '12.01', y2: '8' });
        }

        for (var i = 0; i < paths.length; i++) {
            var spec = paths[i];
            var el = document.createElementNS(ns, spec.tag);
            for (var key in spec) {
                if (key !== 'tag' && Object.prototype.hasOwnProperty.call(spec, key)) {
                    el.setAttribute(key, spec[key]);
                }
            }
            svg.appendChild(el);
        }
        return svg;
    }

    function openModal(config) {
        if (modalOpen) {
            return Promise.resolve(config.isPrompt ? null : false);
        }
        modalOpen = true;

        var variant = normalizeVariant(config.variant);
        var isPrompt = Boolean(config.isPrompt);
        var titleText = config.title || (isPrompt ? 'Input Required' : 'Confirm Action');
        var messageText = config.message || '';
        var confirmText = config.confirmText || (isPrompt ? 'Submit' : 'Confirm');
        var cancelText = config.cancelText || 'Cancel';
        var previousFocus = document.activeElement && typeof document.activeElement.focus === 'function'
            ? document.activeElement
            : null;

        return new Promise(function (resolve) {
            var settled = false;

            var dialog = document.createElement('dialog');
            dialog.className = 'usui-dialog';
            dialog.setAttribute('role', 'dialog');
            dialog.setAttribute('aria-modal', 'true');

            var titleId = 'usui-title-' + Math.random().toString(36).slice(2, 9);
            var msgId = 'usui-msg-' + Math.random().toString(36).slice(2, 9);
            dialog.setAttribute('aria-labelledby', titleId);
            if (messageText) {
                dialog.setAttribute('aria-describedby', msgId);
            }

            var card = document.createElement('div');
            card.className = 'usui-card';

            var header = document.createElement('div');
            header.className = 'usui-header';

            var badge = document.createElement('div');
            badge.className = 'usui-icon-badge usui-icon-badge--' + variant;
            badge.appendChild(createSvgIcon(variant));

            var headerText = document.createElement('div');
            headerText.className = 'usui-header-text';

            var titleEl = document.createElement('h3');
            titleEl.className = 'usui-title';
            titleEl.id = titleId;
            titleEl.textContent = titleText;
            headerText.appendChild(titleEl);

            if (messageText) {
                var msgEl = document.createElement('p');
                msgEl.className = 'usui-message';
                msgEl.id = msgId;
                msgEl.textContent = messageText;
                headerText.appendChild(msgEl);
            }

            header.appendChild(badge);
            header.appendChild(headerText);
            card.appendChild(header);

            var inputEl = null;
            var errorEl = null;
            if (isPrompt) {
                var promptWrap = document.createElement('div');
                promptWrap.className = 'usui-prompt-wrap';

                inputEl = document.createElement('input');
                inputEl.type = 'text';
                inputEl.className = 'usui-input';
                if (config.placeholder) {
                    inputEl.placeholder = String(config.placeholder);
                }
                if (config.defaultValue !== undefined && config.defaultValue !== null) {
                    inputEl.value = String(config.defaultValue);
                }
                promptWrap.appendChild(inputEl);

                errorEl = document.createElement('div');
                errorEl.className = 'usui-error';
                errorEl.hidden = true;
                promptWrap.appendChild(errorEl);

                card.appendChild(promptWrap);
            }

            var footer = document.createElement('div');
            footer.className = 'usui-footer';

            var cancelBtn = document.createElement('button');
            cancelBtn.type = 'button';
            cancelBtn.className = 'usui-btn usui-btn--cancel';
            cancelBtn.textContent = cancelText;

            var confirmBtn = document.createElement('button');
            confirmBtn.type = 'button';
            confirmBtn.className = 'usui-btn usui-btn--' + variant;
            confirmBtn.textContent = confirmText;

            footer.appendChild(cancelBtn);
            footer.appendChild(confirmBtn);
            card.appendChild(footer);
            dialog.appendChild(card);

            function cleanupAndResolve(value) {
                if (settled) {
                    return;
                }
                settled = true;
                modalOpen = false;
                try {
                    if (dialog.open && typeof dialog.close === 'function') {
                        dialog.close();
                    }
                } catch (e) {
                    // Ignore close error if detached
                }
                if (dialog.parentNode) {
                    dialog.parentNode.removeChild(dialog);
                }
                if (previousFocus && document.contains(previousFocus)) {
                    try {
                        previousFocus.focus();
                    } catch (e) {
                        // Ignore focus restoration failures
                    }
                }
                resolve(value);
            }

            function handleConfirm() {
                if (isPrompt) {
                    var val = inputEl ? inputEl.value : '';
                    if (config.required && !String(val || '').trim()) {
                        if (inputEl) {
                            inputEl.classList.add('usui-input--invalid');
                            inputEl.focus();
                        }
                        if (errorEl) {
                            errorEl.textContent = config.requiredMessage || 'This field is required.';
                            errorEl.hidden = false;
                        }
                        return;
                    }
                    cleanupAndResolve(val);
                    return;
                }
                cleanupAndResolve(true);
            }

            function handleCancel() {
                cleanupAndResolve(isPrompt ? null : false);
            }

            cancelBtn.addEventListener('click', handleCancel);
            confirmBtn.addEventListener('click', handleConfirm);

            if (inputEl) {
                inputEl.addEventListener('input', function () {
                    inputEl.classList.remove('usui-input--invalid');
                    if (errorEl) {
                        errorEl.hidden = true;
                    }
                });
                inputEl.addEventListener('keydown', function (event) {
                    if (event.key === 'Enter') {
                        event.preventDefault();
                        handleConfirm();
                    }
                });
            }

            dialog.addEventListener('cancel', function (event) {
                event.preventDefault();
                handleCancel();
            });

            dialog.addEventListener('click', function (event) {
                if (event.target === dialog) {
                    handleCancel();
                }
            });

            dialog.addEventListener('keydown', function (event) {
                if (event.key === 'Tab') {
                    var focusables = [];
                    if (inputEl) {
                        focusables.push(inputEl);
                    }
                    focusables.push(cancelBtn, confirmBtn);
                    var idx = focusables.indexOf(document.activeElement);
                    if (event.shiftKey) {
                        if (idx <= 0) {
                            event.preventDefault();
                            focusables[focusables.length - 1].focus();
                        }
                    } else if (idx === focusables.length - 1 || idx === -1) {
                        event.preventDefault();
                        focusables[0].focus();
                    }
                }
            });

            (document.body || document.documentElement).appendChild(dialog);

            if (typeof dialog.showModal === 'function') {
                dialog.showModal();
            } else {
                dialog.setAttribute('open', '');
            }

            // Ensure top-layer toast stack remains above modal if active
            if (activeToastRegion && typeof activeToastRegion.showPopover === 'function') {
                try {
                    if (activeToastRegion.matches(':popover-open')) {
                        activeToastRegion.hidePopover();
                    }
                    activeToastRegion.showPopover();
                } catch (e) {
                    // Ignore popover errors
                }
            }

            if (inputEl) {
                inputEl.focus();
                if (inputEl.value) {
                    inputEl.select();
                }
            } else if (variant === 'danger') {
                cancelBtn.focus();
            } else {
                confirmBtn.focus();
            }
        });
    }

    function ensureToastRegion() {
        if (activeToastRegion && document.contains(activeToastRegion)) {
            return activeToastRegion;
        }
        var region = document.createElement('div');
        region.className = 'usui-toast-region';
        region.setAttribute('aria-live', 'polite');
        region.setAttribute('aria-atomic', 'false');
        if ('popover' in HTMLElement.prototype) {
            try {
                region.setAttribute('popover', 'manual');
            } catch (e) {
                // Ignore if unsupported
            }
        }
        (document.body || document.documentElement).appendChild(region);
        if (typeof region.showPopover === 'function') {
            try {
                region.showPopover();
            } catch (e) {
                // Ignore if browser rejects manual popover
            }
        }
        activeToastRegion = region;
        return region;
    }

    function showToast(options) {
        var opts = typeof options === 'string' ? { message: options } : (options || {});
        var type = normalizeToastType(opts.type);
        var duration = typeof opts.duration === 'number' ? opts.duration : (type === 'error' ? 5200 : 4000);
        var titleText = opts.title || '';
        var messageText = opts.message || '';

        if (!titleText && !messageText) {
            return;
        }

        var region = ensureToastRegion();

        var toastEl = document.createElement('div');
        toastEl.className = 'usui-toast usui-toast--' + type;
        toastEl.setAttribute('role', type === 'error' ? 'alert' : 'status');

        var iconEl = document.createElement('div');
        iconEl.className = 'usui-toast__icon';
        iconEl.appendChild(createSvgIcon(type === 'info' ? 'default' : type));

        var contentEl = document.createElement('div');
        contentEl.className = 'usui-toast__content';

        if (titleText) {
            var titleEl = document.createElement('div');
            titleEl.className = 'usui-toast__title';
            titleEl.textContent = titleText;
            contentEl.appendChild(titleEl);
        }

        if (messageText) {
            var msgEl = document.createElement('div');
            msgEl.className = 'usui-toast__message';
            msgEl.textContent = messageText;
            contentEl.appendChild(msgEl);
        }

        var closeBtn = document.createElement('button');
        closeBtn.type = 'button';
        closeBtn.className = 'usui-toast__close';
        closeBtn.setAttribute('aria-label', 'Dismiss notification');
        closeBtn.innerHTML = '&times;';

        toastEl.appendChild(iconEl);
        toastEl.appendChild(contentEl);
        toastEl.appendChild(closeBtn);

        var barEl = null;
        if (duration > 0) {
            barEl = document.createElement('div');
            barEl.className = 'usui-toast__bar';
            barEl.style.animationDuration = duration + 'ms';
            toastEl.appendChild(barEl);
        }

        var dismissed = false;
        var timerId = null;
        var remaining = duration;
        var lastTick = Date.now();

        function dismiss() {
            if (dismissed) {
                return;
            }
            dismissed = true;
            if (timerId) {
                clearTimeout(timerId);
                timerId = null;
            }
            toastEl.classList.add('usui-toast--leaving');
            setTimeout(function () {
                if (toastEl.parentNode) {
                    toastEl.parentNode.removeChild(toastEl);
                }
            }, 150);
        }

        function startTimer() {
            if (duration <= 0 || dismissed) {
                return;
            }
            lastTick = Date.now();
            timerId = setTimeout(dismiss, Math.max(0, remaining));
        }

        function pauseTimer() {
            if (duration <= 0 || dismissed) {
                return;
            }
            if (timerId) {
                clearTimeout(timerId);
                timerId = null;
            }
            remaining -= (Date.now() - lastTick);
        }

        closeBtn.addEventListener('click', dismiss);
        toastEl.addEventListener('mouseenter', pauseTimer);
        toastEl.addEventListener('mouseleave', startTimer);

        region.appendChild(toastEl);
        startTimer();

        return {
            dismiss: dismiss
        };
    }

    function submitFormWithSubmitter(form, submitter) {
        if (!form) {
            return;
        }
        var stale = form.querySelectorAll('input[data-usui-submitter="1"]');
        for (var i = 0; i < stale.length; i++) {
            if (stale[i].parentNode) {
                stale[i].parentNode.removeChild(stale[i]);
            }
        }
        if (submitter && submitter.name) {
            var hidden = document.createElement('input');
            hidden.type = 'hidden';
            hidden.name = submitter.name;
            hidden.value = submitter.value !== undefined ? submitter.value : '';
            hidden.setAttribute('data-usui-submitter', '1');
            form.appendChild(hidden);
        }
        HTMLFormElement.prototype.submit.call(form);
    }

    function inferVariantFromElement(el, message) {
        var explicit = el.getAttribute('data-confirm-variant');
        if (explicit) {
            return normalizeVariant(explicit);
        }
        var text = String(message || '').toLowerCase();
        if (/(delete|ban|suspend|reject|deactivate|unsend|cancel|remove|restrict|decline)/.test(text)) {
            return 'danger';
        }
        if (/(pause|warn|hold)/.test(text)) {
            return 'warning';
        }
        if (/(approve|verify|confirm)/.test(text)) {
            return 'default';
        }
        return 'default';
    }

    document.addEventListener('click', function (event) {
        var target = event.target && event.target.closest ? event.target.closest('[data-confirm]') : null;
        if (!target || target.tagName === 'FORM') {
            return;
        }

        var message = target.getAttribute('data-confirm');
        if (!message) {
            return;
        }

        event.preventDefault();
        event.stopPropagation();

        var title = target.getAttribute('data-confirm-title') || 'Confirm Action';
        var confirmText = target.getAttribute('data-confirm-ok') || 'Confirm';
        var cancelText = target.getAttribute('data-confirm-cancel') || 'Cancel';
        var variant = inferVariantFromElement(target, message);

        openModal({
            title: title,
            message: message,
            confirmText: confirmText,
            cancelText: cancelText,
            variant: variant,
            isPrompt: false
        }).then(function (accepted) {
            if (!accepted) {
                return;
            }
            var form = target.form || (target.closest ? target.closest('form') : null);
            var tag = target.tagName;
            var type = (target.getAttribute('type') || '').toLowerCase();
            if (tag === 'A' && target.href) {
                window.location.href = target.href;
                return;
            }
            if (form && (tag === 'BUTTON' || (tag === 'INPUT' && type === 'submit')) && type !== 'button' && type !== 'reset') {
                submitFormWithSubmitter(form, target);
                return;
            }
            if (form) {
                submitFormWithSubmitter(form, null);
            }
        });
    }, true);

    document.addEventListener('submit', function (event) {
        var form = event.target;
        if (!form || form.tagName !== 'FORM' || !form.hasAttribute('data-confirm')) {
            return;
        }

        var message = form.getAttribute('data-confirm');
        if (!message) {
            return;
        }

        event.preventDefault();
        event.stopPropagation();

        var submitter = event.submitter || null;
        openModal({
            title: form.getAttribute('data-confirm-title') || 'Confirm Action',
            message: message,
            confirmText: form.getAttribute('data-confirm-ok') || 'Confirm',
            cancelText: form.getAttribute('data-confirm-cancel') || 'Cancel',
            variant: inferVariantFromElement(form, message),
            isPrompt: false
        }).then(function (accepted) {
            if (accepted) {
                submitFormWithSubmitter(form, submitter);
            }
        });
    }, true);

    function confirm(options) {
        var opts = typeof options === 'string' ? { message: options } : (options || {});
        return openModal({
            title: opts.title || 'Confirm Action',
            message: opts.message || '',
            confirmText: opts.confirmText || 'Confirm',
            cancelText: opts.cancelText || 'Cancel',
            variant: normalizeVariant(opts.variant),
            isPrompt: false
        });
    }

    function prompt(options) {
        var opts = typeof options === 'string' ? { message: options } : (options || {});
        return openModal({
            title: opts.title || 'Enter Details',
            message: opts.message || '',
            placeholder: opts.placeholder || '',
            defaultValue: opts.defaultValue !== undefined ? opts.defaultValue : '',
            required: Boolean(opts.required),
            requiredMessage: opts.requiredMessage || 'Please enter a value before continuing.',
            confirmText: opts.confirmText || 'Submit',
            cancelText: opts.cancelText || 'Cancel',
            variant: normalizeVariant(opts.variant),
            isPrompt: true
        });
    }

    function toast(options) {
        return showToast(options);
    }

    function makeToastShorthand(type, defaultTitle) {
        return function (messageOrOptions, maybeTitle) {
            if (typeof messageOrOptions === 'string') {
                return showToast({
                    type: type,
                    title: maybeTitle || defaultTitle,
                    message: messageOrOptions
                });
            }
            var opts = messageOrOptions || {};
            return showToast({
                type: type,
                title: opts.title || defaultTitle,
                message: opts.message || '',
                duration: opts.duration
            });
        };
    }

    toast.success = makeToastShorthand('success', 'Success');
    toast.error = makeToastShorthand('error', 'Action Failed');
    toast.warning = makeToastShorthand('warning', 'Warning');
    toast.info = makeToastShorthand('info', 'Notice');

    window.UniShareUI = {
        confirm: confirm,
        prompt: prompt,
        toast: toast,
        submitFormWithSubmitter: submitFormWithSubmitter
    };
})(window, document);

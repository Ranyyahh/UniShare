(function () {
    'use strict';

    document.addEventListener('DOMContentLoaded', function () {
        var page = document.querySelector('.cr-page[data-conversations-url]');
        if (!page) return;

        var list = document.getElementById('cr-list');
        var history = document.getElementById('cr-history');
        var form = document.getElementById('cr-form');
        var input = document.getElementById('cr-input');
        var send = document.getElementById('cr-send');
        // Expanded video viewer
        var videoModal = document.getElementById('cr-video-modal');
        var expandedVideo = document.getElementById('cr-expanded-video');
        var videoClose = document.getElementById('cr-video-close');
        var videoBackdrop = document.getElementById('cr-video-backdrop');
        var videoFilename = document.getElementById('cr-video-filename');
        var attachButton = document.getElementById('cr-attach');
        var attachmentInput = document.getElementById('cr-attachments');
        var attachmentPreview = document.getElementById('cr-attachment-preview');
        var selectedId = page.getAttribute('data-initial-id') || '';
        var selectedThread = null;
        var lastMessageId = '';
        var isSending = false;

        function prop(obj, upper, lower) { return obj ? (obj[upper] !== undefined ? obj[upper] : obj[lower]) : undefined; }
        function text(value) { return value == null ? '' : String(value); }
        function selectedFiles() {
            return attachmentInput ? Array.prototype.slice.call(attachmentInput.files) : [];
        }

        function updateSendButton() {
            var hasText = input && input.value.trim().length > 0;
            var hasFiles = selectedFiles().length > 0;

            if (send) {
                send.disabled = !selectedId || (!hasText && !hasFiles) || isSending;
            }
        }

        function clearAttachments() {
            if (attachmentInput) attachmentInput.value = '';

            if (attachmentPreview) {
                attachmentPreview.innerHTML = '';
                attachmentPreview.hidden = true;
            }

            updateSendButton();
        }

        function renderAttachmentPreview() {
            if (!attachmentPreview || !attachmentInput) return;

            var files = selectedFiles();

            attachmentPreview.innerHTML = '';
            attachmentPreview.hidden = files.length === 0;

            files.forEach(function (file) {
                var entry = make('div', 'cr-attachment-preview-item');

                entry.appendChild(make('span', '', file.name));

                var size = (file.size / (1024 * 1024)).toFixed(2);
                entry.appendChild(make('small', '', size + ' MB'));

                attachmentPreview.appendChild(entry);
            });

            updateSendButton();
        }

        function validateSelectedFiles(files) {
            var allowedExtensions = [
                'jpg', 'jpeg', 'png', 'gif', 'webp',
                'mp4', 'webm',
                'pdf', 'doc', 'docx', 'xls', 'xlsx',
                'ppt', 'pptx', 'txt'
            ];

            if (files.length > 5) {
                toast('You can attach up to 5 files per message.', true);
                return false;
            }

            var totalSize = 0;

            for (var i = 0; i < files.length; i++) {
                var file = files[i];
                totalSize += file.size;

                if (file.size > 10 * 1024 * 1024) {
                    toast('Each attachment must be 10 MB or smaller.', true);
                    return false;
                }

                var extension = file.name.split('.').pop().toLowerCase();

                if (allowedExtensions.indexOf(extension) === -1) {
                    toast('This file type is not supported.', true);
                    return false;
                }
            }

            if (totalSize > 25 * 1024 * 1024) {
                toast('The combined attachment size cannot exceed 25 MB.', true);
                return false;
            }

            return true;
        }

        function make(tag, className, value) {
            var node = document.createElement(tag);
            if (className) node.className = className;
            if (value != null) node.textContent = value;
            return node;
        }
        function isSystemMessage(m) {
            if (!m) return false;
            var msgType = String(prop(m, 'Type', 'type') || '').toUpperCase();
            var msgText = text(prop(m, 'Text', 'text'));
            return msgType === 'SYSTEM' || !!prop(m, 'IsSystem', 'isSystem') || /^Rental request\s+#?.+was accepted\./i.test(msgText);
        }
        function api(url, options) {
            options = options || { credentials: 'same-origin' };
            if (!options.cache) options.cache = 'no-store';
            return fetch(url, options).then(function (response) {
                return response.json().catch(function () { return {}; }).then(function (data) {
                    if (!response.ok || !data.ok) throw new Error(data.message || 'Messages are unavailable.');
                    return data;
                });
            });
        }
        function toast(message, error) {
            var target = document.getElementById('cr-toast');
            if (!target) return;
            target.textContent = message || '';
            target.classList.toggle('is-error', !!error);
            target.classList.add('is-visible');
            window.setTimeout(function () { target.classList.remove('is-visible'); }, 3000);
        }
        function showEmpty(title, detail) {
            if (!history) return;
            history.innerHTML = '';
            var empty = make('div', 'cr-no-results');
            empty.appendChild(make('b', '', title));
            empty.appendChild(make('small', '', detail));
            history.appendChild(empty);
            selectedThread = null;
            lastMessageId = '';
            if (send) send.disabled = true;
            if (attachButton) attachButton.disabled = true;
            if (input) {
                input.disabled = true;
                input.placeholder = 'Select a conversation first...';
            }
        }
        function setItem(thread) {
            var itemName = text(prop(thread, 'ItemName', 'itemName')) || 'Rental item';
            var image = text(prop(thread, 'ItemImage', 'itemImage'));
            var price = text(prop(thread, 'ItemPrice', 'itemPrice'));
            var imageBox = document.getElementById('cr-photo');
            var itemLink = document.getElementById('cr-item-link');
            var itemHeading = document.getElementById('cr-detail-item');
            var priceLabel = document.getElementById('cr-detail-price');
            var status = document.getElementById('cr-status');
            if (itemHeading) itemHeading.textContent = itemName;
            if (priceLabel) {
                priceLabel.textContent = price;
                if (priceLabel.parentElement) priceLabel.parentElement.style.display = price ? '' : 'none';
            }
            if (imageBox) imageBox.innerHTML = '';
            if (image && imageBox) {
                var img = make('img', 'cr-item-image');
                img.src = image;
                img.alt = itemName;
                imageBox.appendChild(img);
            } else if (imageBox) imageBox.appendChild(make('span', '', 'Item photo'));
            var itemUrl = text(prop(thread, 'ItemUrl', 'itemUrl'));
            if (itemLink) {
                itemLink.href = itemUrl || '#';
                itemLink.hidden = !itemUrl;
            }
            var rentalLink = document.getElementById('cr-rental-link');
            var rentalUrl = text(prop(thread, 'RentalUrl', 'rentalUrl'));
            if (rentalLink && rentalUrl) {
                rentalLink.href = rentalUrl;
            }
            var bookingBar = document.getElementById('cr-detail-booking-bar');
            var bookingCodeEl = document.getElementById('cr-detail-booking-code');
            var bookingStatusEl = document.getElementById('cr-detail-booking-status');
            var bCode = text(prop(thread, 'BookingCode', 'bookingCode'));
            var bStatus = text(prop(thread, 'BookingStatus', 'bookingStatus'));
            if (bookingBar && bookingCodeEl && bookingStatusEl) {
                if (bCode || bStatus) {
                    bookingCodeEl.textContent = bCode || 'BOOKING';
                    bookingStatusEl.textContent = bStatus || 'ACTIVE';
                    bookingBar.hidden = false;
                } else {
                    bookingBar.hidden = true;
                }
            }
            if (status) status.textContent = 'About: ' + itemName;
            var rentalStatusPill = document.getElementById('cr-thread-rental-status');
            var rentalStatusText = document.getElementById('cr-thread-rental-status-text');
            if (rentalStatusPill && rentalStatusText) {
                rentalStatusPill.className = 'cr-request-status';
                if (bStatus) {
                    var normStatus = bStatus.toLowerCase();
                    rentalStatusText.textContent = bStatus.charAt(0).toUpperCase() + bStatus.slice(1).toLowerCase().replace(/_/g, ' ');
                    rentalStatusPill.classList.add('is-' + normStatus);
                } else {
                    rentalStatusText.textContent = 'UniShare Messages';
                }
            }
        }
        function getMessageState(messages) {
            return messages.map(function (message) {
                return text(prop(message, 'Id', 'id')) + ':' +
                    (!!prop(message, 'IsUnsent', 'isUnsent')) + ':' +
                    (!!prop(message, 'IsSeen', 'isSeen'));
            }).join('|');
        }
        function renderMessages(thread, forceScroll) {
            var messages = prop(thread, 'Messages', 'messages') || [];
            var messageState = getMessageState(messages);
            var nearBottom = history.scrollHeight - history.scrollTop - history.clientHeight < 80;
            var shouldScroll = forceScroll || messageState !== lastMessageId || nearBottom;
            history.innerHTML = '';
            if (!messages.length) {
                history.appendChild(make('div', 'cr-no-results', 'Start the conversation with a message about this item.'));
            } else {
                var currentDay = '';
                var lastMineIdx = -1;
                for (var idx = messages.length - 1; idx >= 0; idx--) {
                    var mCheck = messages[idx];
                    var mSysCheck = isSystemMessage(mCheck);
                    if (!mSysCheck && !!prop(mCheck, 'Mine', 'mine') && !prop(mCheck, 'IsUnsent', 'isUnsent')) {
                        lastMineIdx = idx;
                        break;
                    }
                }

                messages.forEach(function (message, i) {
                    var dayKey = text(prop(message, 'Day', 'day')) || new Date().toLocaleDateString();
                    if (dayKey !== currentDay) {
                        currentDay = dayKey;
                        var dateRow = make('div', 'cr-date');
                        dateRow.appendChild(make('span', '', dayKey));
                        history.appendChild(dateRow);
                    }
                    var messageText = text(prop(message, 'Text', 'text'));
                    var isSystem = isSystemMessage(message);

                    if (isSystem) {
                        var isCompletedEvent = /^Rental completed/i.test(messageText);
                        var sysRow = make('div', 'cr-system-divider');
                        var sysCard = make('div', 'cr-system-event' + (isCompletedEvent ? ' cr-system-event--completed' : ''));
                        var sysIcon = make('span', 'cr-system-event-icon');
                        sysIcon.innerHTML = '<svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M20 6 9 17l-5-5"/></svg>';
                        var sysCopy = make('div', 'cr-system-event-copy');
                        if (isCompletedEvent) {
                            sysCopy.appendChild(make('strong', 'cr-system-event-title', 'Rental Completed'));
                        }
                        sysCopy.appendChild(make('span', '', messageText));
                        sysCopy.appendChild(make('time', '', text(prop(message, 'Time', 'time'))));
                        sysCard.appendChild(sysIcon);
                        sysCard.appendChild(sysCopy);
                        sysRow.appendChild(sysCard);
                        history.appendChild(sysRow);
                        return;
                    }

                    var mine = !!prop(message, 'Mine', 'mine');
                    var isUnsent = !!prop(message, 'IsUnsent', 'isUnsent');

                    var prev = i > 0 ? messages[i - 1] : null;
                    var next = i < messages.length - 1 ? messages[i + 1] : null;
                    var prevIsSys = isSystemMessage(prev);
                    var nextIsSys = isSystemMessage(next);
                    var prevSame = !!(prev && !prevIsSys && (text(prop(prev, 'Day', 'day')) || dayKey) === dayKey && !!prop(prev, 'Mine', 'mine') === mine);
                    var nextSame = !!(next && !nextIsSys && (text(prop(next, 'Day', 'day')) || dayKey) === dayKey && !!prop(next, 'Mine', 'mine') === mine);

                    var row = make('div', 'cr-message ' + (mine ? 'mine' : 'theirs'));
                    if (prevSame) row.classList.add('is-grouped-prev');
                    if (nextSame) row.classList.add('is-grouped-next');
                    if (isUnsent) {
                        row.classList.add('is-unsent');
                    }
                    if (!mine) row.appendChild(make('span', 'cr-avatar lavender', text(prop(thread, 'Initials', 'initials'))));
                    var bubble = make('div');
                    var msgTime = text(prop(message, 'Time', 'time'));
                    if (msgTime) bubble.title = dayKey + ' · ' + msgTime;

                    if (isUnsent) {
                        bubble.appendChild(make('p', 'cr-unsent-notice', 'This message was unsent.'));
                    }
                    else {
                        if (messageText) {
                            bubble.appendChild(make('p', '', messageText));
                        }

                        var attachments = prop(message, 'Attachments', 'attachments') || [];

                        attachments.forEach(function (attachment) {
                            var attachmentType = text(
                                prop(attachment, 'Type', 'type')
                            );

                            var attachmentUrl = text(
                                prop(attachment, 'Url', 'url')
                            );

                            var fileName = text(
                                prop(attachment, 'FileName', 'fileName')
                            );

                            if (!attachmentUrl) return;

                            if (attachmentType === 'image') {
                                var image = make('img', 'cr-chat-image');
                                image.src = attachmentUrl;
                                image.alt = fileName;
                                image.loading = 'lazy';

                                bubble.appendChild(image);
                            }
                            else if (attachmentType === 'video') {
                                var video = make('video', 'cr-chat-video');
                                video.src = attachmentUrl;
                                video.controls = true;
                                video.playsInline = true;
                                video.preload = 'metadata';

                                bubble.appendChild(video);
                            }
                            else {
                                var link = make('a', 'cr-chat-file', fileName || 'Download attachment');

                                link.href = attachmentUrl;
                                link.setAttribute('download', fileName || 'attachment');

                                bubble.appendChild(link);
                            }
                        });
                    }

                    var time = make('small');
                    time.appendChild(make('time', '', text(prop(message, 'Time', 'time'))));
                    bubble.appendChild(time);

                    var isSeen = !!prop(message, 'IsSeen', 'isSeen');

                    if (mine && !isUnsent && i === lastMineIdx) {
                        bubble.appendChild(make('small', 'cr-delivery-status', isSeen ? 'Seen' : 'Sent'));
                    }
                    if (mine && !isUnsent) {
                        var messageId = text(prop(message, 'Id', 'id'));

                        var actions = make('div', 'cr-message-actions');

                        var menuWrapper = make('div', 'cr-message-menu');

                        var menuToggle = make('button', 'cr-message-menu-toggle', '');
                        menuToggle.innerHTML = '<span></span><span></span><span></span>';
                        menuToggle.type = 'button';
                        menuToggle.setAttribute('aria-label', 'Message options');

                        var menuDropdown = make('div', 'cr-message-menu-dropdown');
                        menuDropdown.hidden = true;

                        var unsendButton = make('button', 'cr-unsend-btn', 'Unsend');
                        unsendButton.type = 'button';

                        menuToggle.addEventListener('click', function () {
                            menuDropdown.hidden = !menuDropdown.hidden;
                        });

                        unsendButton.addEventListener('click', function () {
                            menuDropdown.hidden = true;
                            unsendMessage(messageId, unsendButton);
                        });

                        menuDropdown.appendChild(unsendButton);
                        menuWrapper.appendChild(menuToggle);
                        menuWrapper.appendChild(menuDropdown);
                        actions.appendChild(menuWrapper);

                    }
                    row.appendChild(bubble);

                    if (mine && !isUnsent && actions) {
                        row.appendChild(actions);
                    }

                    history.appendChild(row);
                });
            }
            lastMessageId = messageState;
            if (shouldScroll) history.scrollTop = history.scrollHeight;
        }

        async function unsendMessage(messageId, button) {
            var confirmed = window.UniShareUI
                ? await window.UniShareUI.confirm({
                    title: 'Unsend Message',
                    message: 'Unsend this message? Its text and attachments will be removed for everyone in this conversation.',
                    confirmText: 'Unsend Message',
                    cancelText: 'Keep Message',
                    variant: 'danger'
                })
                : false;

            if (!confirmed) {
                return;
            }

            button.disabled = true;

            var formData = new FormData();
            formData.append('id', messageId);

            var token = form.querySelector('input[name="__RequestVerificationToken"]');

            if (token) {
                formData.append('__RequestVerificationToken', token.value);
            }

            api(page.getAttribute('data-unsend-url'), {
                method: 'POST',
                credentials: 'same-origin',
                body: formData
            })
                .then(function () {
                    toast('This message was unsent.', false);

                    return loadThread(selectedId, false);
                })
                .catch(function (error) {
                    toast(error.message || 'The message could not be unsent.', true);
                    button.disabled = false;
                });
        }
        function loadThread(id, forceScroll) {
            if (!id) return Promise.resolve();
            var url = page.getAttribute('data-thread-url') + '?id=' + encodeURIComponent(id);
            return api(url).then(function (data) {
                if (selectedId !== id) return;
                var thread = data.thread;
                if (!thread) throw new Error('This conversation could not be loaded. Please select it again.');
                selectedThread = thread;
                var person = document.getElementById('cr-person');
                var avatar = document.getElementById('cr-person-avatar');
                var personLink = document.getElementById('cr-person-link');
                var verifiedBadge = document.getElementById('cr-person-verified');
                if (person) person.textContent = text(prop(thread, 'With', 'with')) || 'Student';
                if (avatar) avatar.textContent = text(prop(thread, 'Initials', 'initials')) || 'ST';
                if (personLink) {
                    var profileUrl = text(prop(thread, 'WithProfileUrl', 'withProfileUrl'));
                    personLink.href = profileUrl || '#';
                    personLink.setAttribute('aria-disabled', profileUrl ? 'false' : 'true');
                }
                if (verifiedBadge) {
                    verifiedBadge.hidden = !prop(thread, 'WithVerified', 'withVerified');
                }
                setItem(thread);

                var messages = prop(thread, 'Messages', 'messages') || [];

                var messageState = getMessageState(messages);

                var shouldRenderMessages =
                    forceScroll ||
                    messageState !== lastMessageId ||
                    !history.dataset.hasRendered;

                if (shouldRenderMessages) {
                    renderMessages(thread, forceScroll);
                    history.dataset.hasRendered = 'true';
                }

                if (send) send.disabled = false;
                if (attachButton) attachButton.disabled = false;
                if (input) {
                    input.disabled = false;
                    input.placeholder = 'Type a message...';
                }
            });
        }
        var activeFilter = 'all';
        function applyConversationFilters() {
            var searchEl = document.getElementById('cr-search');
            var query = searchEl ? searchEl.value.toLowerCase().trim() : '';
            var buttons = list.querySelectorAll('.cr-conversation');
            var visible = 0;
            Array.prototype.forEach.call(buttons, function (button) {
                var isUnread = button.getAttribute('data-unread') === 'true';
                var isActiveRental = button.getAttribute('data-active-rental') === 'true';
                var matchesFilter = activeFilter === 'all' ||
                    (activeFilter === 'unread' && isUnread) ||
                    (activeFilter === 'active' && isActiveRental);
                var matchesSearch = !query || button.textContent.toLowerCase().indexOf(query) >= 0;
                button.classList.toggle('filter-hidden', !matchesFilter);
                button.classList.toggle('search-hidden', !matchesSearch);
                if (matchesFilter && matchesSearch) visible++;
            });
            document.getElementById('cr-count').textContent = visible;
            var emptyPanel = document.getElementById('cr-no-results');
            if (emptyPanel) emptyPanel.hidden = visible !== 0;
            if (visible === 0 && buttons.length) {
                var emptyTitle = document.getElementById('cr-empty-title');
                var emptyCopy = document.getElementById('cr-empty-copy');
                if (emptyTitle) emptyTitle.textContent = 'No conversations found';
                if (emptyCopy) emptyCopy.textContent = query ? 'Try searching another name or item.' : 'No conversations match this filter.';
            }
            var container = document.querySelector('.cr-inbox-search');
            if (container) container.classList.toggle('has-value', !!query);
        }

        function renderConversations(conversations) {
            var emptyPanel = document.getElementById('cr-no-results');
            Array.prototype.slice.call(list.querySelectorAll('.cr-conversation')).forEach(function (el) { el.remove(); });
            var unreadCount = 0;
            var activeCount = 0;
            conversations.forEach(function (conversation) {
                var id = text(prop(conversation, 'Id', 'id'));
                var isUnread = !!prop(conversation, 'Unread', 'unread');
                var isActiveRental = !!prop(conversation, 'IsActiveRental', 'isActiveRental');
                if (isUnread) unreadCount++;
                if (isActiveRental) activeCount++;

                var button = make('button', 'cr-conversation' + (id === selectedId ? ' selected' : ''));
                button.type = 'button';
                button.setAttribute('data-id', id);
                button.setAttribute('data-unread', isUnread ? 'true' : 'false');
                button.setAttribute('data-active-rental', isActiveRental ? 'true' : 'false');
                button.appendChild(make('span', 'cr-avatar lavender', text(prop(conversation, 'Initials', 'initials'))));

                var copy = make('span', 'cr-convo-copy');
                copy.appendChild(make('b', '', text(prop(conversation, 'With', 'with'))));

                var itemName = text(prop(conversation, 'ItemName', 'itemName'));
                var bookingCode = text(prop(conversation, 'BookingCode', 'bookingCode'));
                var badgeText = bookingCode ? (itemName + ' · ' + bookingCode) : itemName;
                if (badgeText) {
                    copy.appendChild(make('span', 'cr-item-badge', badgeText));
                }

                copy.appendChild(make('small', 'cr-last-msg', text(prop(conversation, 'LastMessage', 'lastMessage')) || 'No messages yet'));
                button.appendChild(copy);

                var meta = make('span', 'cr-meta');
                meta.appendChild(make('time', '', text(prop(conversation, 'Time', 'time'))));
                if (isUnread) {
                    var dot = make('span', 'cr-unread-dot');
                    dot.setAttribute('aria-label', 'Unread');
                    meta.appendChild(dot);
                }
                button.appendChild(meta);
                button.addEventListener('click', function () { selectConversation(id); });
                if (emptyPanel && emptyPanel.parentNode === list) {
                    list.insertBefore(button, emptyPanel);
                } else {
                    list.appendChild(button);
                }
            });

            var allBadge = document.getElementById('cr-filter-count-all');
            var unreadBadge = document.getElementById('cr-filter-count-unread');
            var activeBadge = document.getElementById('cr-filter-count-active');
            if (allBadge) allBadge.textContent = conversations.length;
            if (unreadBadge) unreadBadge.textContent = unreadCount;
            if (activeBadge) activeBadge.textContent = activeCount;

            var title = document.getElementById('cr-empty-title');
            var copyEl = document.getElementById('cr-empty-copy');
            if (!conversations.length) {
                if (title) title.textContent = 'No conversations yet';
                if (copyEl) copyEl.textContent = 'Open an item and choose Message Lender to start a conversation.';
                if (emptyPanel) emptyPanel.hidden = false;
                showEmpty('No conversation selected', 'Choose an item and contact its owner to start chatting.');
            } else {
                if (!conversations.some(function (c) { return text(prop(c, 'Id', 'id')) === selectedId; })) selectedId = text(prop(conversations[0], 'Id', 'id'));
                Array.prototype.forEach.call(list.querySelectorAll('.cr-conversation'), function (button) {
                    button.classList.toggle('selected', button.getAttribute('data-id') === selectedId);
                });
            }
            applyConversationFilters();
        }
        function loadConversations() {
            return api(page.getAttribute('data-conversations-url')).then(function (data) {
                var conversations = data.conversations || [];
                renderConversations(conversations);
                if (selectedId && conversations.some(function (c) { return text(prop(c, 'Id', 'id')) === selectedId; })) {
                    return loadThread(selectedId, false);
                }
                if (conversations.length && !selectedThread) return loadThread(selectedId, true);
            }).catch(function (error) {
                showEmpty('Messages unavailable', error.message);
            });
        }
        function selectConversation(id) {
            selectedId = id;
            lastMessageId = '';
            history.dataset.hasRendered = '';
            var shell = document.querySelector('.cr-shell');
            if (shell) shell.classList.add('is-mobile-thread');
            Array.prototype.forEach.call(list.querySelectorAll('.cr-conversation'), function (button) {
                button.classList.toggle('selected', button.getAttribute('data-id') === selectedId);
                if (button.getAttribute('data-id') === selectedId) {
                    button.setAttribute('data-unread', 'false');
                    var dot = button.querySelector('.cr-unread-dot');
                    if (dot) dot.remove();
                }
            });
            loadThread(id, true).catch(function (error) { toast(error.message, true); });
        }

        var filterPills = document.getElementById('cr-filter-pills');
        if (filterPills) {
            filterPills.addEventListener('click', function (e) {
                var pill = e.target && e.target.closest ? e.target.closest('.cr-filter-pill') : null;
                if (!pill) return;
                activeFilter = pill.getAttribute('data-filter') || 'all';
                Array.prototype.forEach.call(filterPills.querySelectorAll('.cr-filter-pill'), function (btn) {
                    var selected = btn === pill;
                    btn.classList.toggle('is-active', selected);
                    btn.setAttribute('aria-selected', selected ? 'true' : 'false');
                });
                applyConversationFilters();
            });
        }

        document.getElementById('cr-search').addEventListener('input', applyConversationFilters);
        document.getElementById('cr-clear-search').addEventListener('click', function () {
            var search = document.getElementById('cr-search');
            search.value = '';
            search.dispatchEvent(new Event('input'));
            search.focus();
        });

        input.addEventListener('input', function () {
            input.style.height = 'auto';
            input.style.height = Math.min(input.scrollHeight, 120) + 'px';
            updateSendButton();
        });


        input.addEventListener('keydown', function (event) {
            if (event.key === 'Enter' && !event.shiftKey) {
                if (event.isComposing) return;

                event.preventDefault();

                if (send && !send.disabled) {
                    form.requestSubmit(send);
                }
            }
        });


        if (attachButton && attachmentInput) {
            attachButton.addEventListener('click', function () {
                if (!selectedId || isSending) return;
                attachmentInput.click();
            });

            attachmentInput.addEventListener('change', function () {
                var files = selectedFiles();

                if (!validateSelectedFiles(files)) {
                    clearAttachments();
                    return;
                }

                renderAttachmentPreview();
            });
        }


        form.addEventListener('submit', function (event) {
            event.preventDefault();

            var files = selectedFiles();
            var messageText = input.value.trim();

            if (!selectedId || isSending) return;
            if (!messageText && !files.length) return;

            if (files.length && !validateSelectedFiles(files)) return;

            var body = new FormData();

            body.append('id', selectedId);
            body.append('text', messageText);

            var token = form.querySelector(
                'input[name="__RequestVerificationToken"]'
            );

            if (token) {
                body.append('__RequestVerificationToken', token.value);
            }

            files.forEach(function (file) {
                body.append('attachments', file);
            });

            isSending = true;
            updateSendButton();

            if (attachButton) attachButton.disabled = true;

            api(
                page.getAttribute(
                    files.length ? 'data-upload-url' : 'data-send-url'
                ),
                {
                    method: 'POST',
                    credentials: 'same-origin',
                    body: body
                }
            ).then(function () {
                input.value = '';
                input.style.height = 'auto';
                clearAttachments();

                return loadThread(selectedId, true).then(loadConversations);
            }).catch(function (error) {
                toast(error.message, true);
            }).then(function () {
                isSending = false;

                if (attachButton) {
                    attachButton.disabled = !selectedId;
                }

                updateSendButton();
            });
        });


        document.getElementById('cr-back').addEventListener('click', function () {
            var shell = document.querySelector('.cr-shell');
            if (shell) shell.classList.remove('is-mobile-thread');
            var inbox = document.querySelector('.cr-inbox');
            if (inbox) inbox.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
        });

        var toggleDetailsBtn = document.getElementById('cr-toggle-details');
        if (toggleDetailsBtn) {
            toggleDetailsBtn.addEventListener('click', function () {
                var shell = document.querySelector('.cr-shell');
                if (!shell) return;
                var hidden = shell.classList.toggle('is-details-hidden');
                toggleDetailsBtn.classList.toggle('is-open', !hidden);
                toggleDetailsBtn.setAttribute('aria-expanded', hidden ? 'false' : 'true');
            });
        }

        if (selectedId) {
            var initialShell = document.querySelector('.cr-shell');
            if (initialShell) initialShell.classList.add('is-mobile-thread');
        }

        var notice = page.getAttribute('data-chat-notice') || '';
        if (notice) toast(notice, true);
        loadConversations();
        window.setInterval(function () {
            loadConversations();
        }, 6000);
    });
})();

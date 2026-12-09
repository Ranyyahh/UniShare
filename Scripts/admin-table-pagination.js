(function () {
    'use strict';

    /**
     * Shared 8-row client-side pagination controller for admin data tables.
     */
    window.UniShareAdminPagination = {
        create: function (options) {
            var footer = options && options.footer;
            var pageSize = (options && options.pageSize) || 8;
            var singular = (options && options.noun && options.noun.singular) || 'record';
            var plural = (options && options.noun && options.noun.plural) || 'records';
            var onPageChange = options && options.onPageChange;
            var currentPage = 1;
            var cachedAllRows = [];
            var cachedMatchedRows = [];

            function render() {
                var total = cachedMatchedRows.length;
                var totalPages = Math.max(1, Math.ceil(total / pageSize));
                currentPage = Math.min(Math.max(1, currentPage), totalPages);

                var startIdx = (currentPage - 1) * pageSize;
                var endIdx = Math.min(startIdx + pageSize, total);
                var visibleSlice = cachedMatchedRows.slice(startIdx, endIdx);

                cachedAllRows.forEach(function (row) {
                    var isMatch = cachedMatchedRows.indexOf(row) !== -1;
                    row.setAttribute('data-filtered-match', isMatch ? 'true' : 'false');
                    row.style.display = visibleSlice.indexOf(row) !== -1 ? '' : 'none';
                });

                if (!footer) return;
                footer.innerHTML = '';

                var info = document.createElement('span');
                info.className = 'admin-pagination__info';
                var labelWord = total === 1 ? singular : plural;
                info.textContent = total === 0
                    ? 'Showing 0 of 0 ' + plural
                    : 'Showing ' + (startIdx + 1) + '–' + endIdx + ' of ' + total + ' ' + labelWord;
                footer.appendChild(info);

                var nav = document.createElement('nav');
                nav.className = 'admin-pagination__controls';
                nav.setAttribute('aria-label', 'Table pagination');

                function makeBtn(label, targetPage, disabled, active) {
                    var btn = document.createElement('button');
                    btn.type = 'button';
                    btn.className = 'admin-page-btn' + (active ? ' is-active' : '');
                    btn.textContent = label;
                    btn.disabled = !!disabled;
                    if (!disabled && targetPage !== currentPage) {
                        btn.addEventListener('click', function () {
                            currentPage = targetPage;
                            render();
                            if (typeof onPageChange === 'function') {
                                onPageChange(currentPage);
                            }
                        });
                    }
                    nav.appendChild(btn);
                }

                makeBtn('Previous', currentPage - 1, currentPage <= 1, false);
                var startPage = Math.max(1, Math.min(currentPage - 2, totalPages - 4));
                var endPage = Math.min(totalPages, startPage + 4);
                for (var p = startPage; p <= endPage; p++) {
                    makeBtn(String(p), p, false, p === currentPage);
                }
                makeBtn('Next', currentPage + 1, currentPage >= totalPages, false);

                footer.appendChild(nav);
            }

            return {
                resetPage: function () {
                    currentPage = 1;
                },
                apply: function (allRows, matchedRows) {
                    cachedAllRows = allRows || [];
                    cachedMatchedRows = matchedRows || [];
                    render();
                }
            };
        }
    };
}());

/* ==========================================================================
   UniShare - Transaction & Payment Records Script
   ========================================================================== */

$(document).ready(function () {
    var isAjaxLoading = false;

    // Helper: Close Modal & Reset State
    function closeModal() {
        $("#txn-modal-overlay").fadeOut(150);
        $("#txn-modal-content").fadeOut(150, function () {
            $(this).empty();
        });
        $(".clickable-row").removeClass("selected");
        isAjaxLoading = false;
    }

    // 1. Table Row Click: Open Slide-Over Drawer
    $(document).on("click", ".clickable-row", function (e) {
        if ($(e.target).closest("[data-txn-copy]").length) {
            return;
        }
        if (isAjaxLoading) {
            return;
        }

        var $row = $(this);
        var txnId = $row.data("id");

        $(".clickable-row").removeClass("selected");
        $row.addClass("selected");

        isAjaxLoading = true;

        // Show loading state in modal
        $("#txn-modal-content").html(
            '<div class="modal-loading">' +
            '    <div class="loading-spinner"></div>' +
            '    <p class="loading-text">Loading transaction details...</p>' +
            '</div>'
        );

        $("#txn-modal-overlay").fadeIn(150);
        $("#txn-modal-content").fadeIn(150);

        // Fetch details via AJAX
        $.ajax({
            url: '/TransactionPaymentRecords/GetTransactionDetails',
            type: 'GET',
            data: { id: txnId },
            success: function (result) {
                $("#txn-modal-content").html(result);
                isAjaxLoading = false;
            },
            error: function () {
                $("#txn-modal-content").html(
                    '<div class="modal-error">' +
                    '    <p class="error-text">Failed to load transaction details.</p>' +
                    '    <button type="button" class="btn btn-default btn-xs" id="btnTxnCloseModal">Close</button>' +
                    '</div>'
                );
                isAjaxLoading = false;
            }
        });
    });

    // 2. Close Modal Handlers (Close button, Overlay click, ESC key)
    $(document).on("click", "#btnTxnCloseModal, .btn-close-modal", function (e) {
        e.preventDefault();
        closeModal();
    });

    $(document).on("click", "#txn-modal-overlay", function (e) {
        e.preventDefault();
        closeModal();
    });

    $(document).on("keydown", function (e) {
        if (e.key === "Escape" || e.keyCode === 27) {
            if ($("#txn-modal-overlay").is(":visible")) {
                closeModal();
            }
        }
    });

    // 3. Client-Side Filtering & Pagination (Search Input & Dropdowns)
    var pager = window.UniShareAdminPagination
        ? window.UniShareAdminPagination.create({
            footer: document.getElementById("txnPaginationFooter"),
            noun: { singular: "transaction", plural: "transactions" },
            pageSize: 8,
            onPageChange: function () {
                $(".clickable-row").removeClass("selected");
            }
        })
        : null;

    function filterRecords(resetPage) {
        if (resetPage !== false && pager) pager.resetPage();
        var searchTerm = ($("#txnSearchInput").val() || "").toLowerCase().trim();
        var selectedMethod = ($("#txnMethodSelect").val() || "").toLowerCase().trim();
        var selectedStatus = ($("#txnStatusSelect").val() || "").toLowerCase().trim();
        var selectedDateRange = ($("#txnDateRangeSelect").val() || "").toLowerCase().trim();

        var allRows = $("#txnRecordsTable tbody tr.clickable-row").toArray();
        var matchedRows = [];

        allRows.forEach(function (el) {
            var $row = $(el);
            var searchData = ($row.data("search") || "").toLowerCase();
            var rowText = $row.text().toLowerCase();
            var rowMethod = ($row.data("method") || "").toLowerCase();
            var rowStatus = ($row.data("status") || "").toLowerCase();
            var rowDateRange = ($row.data("daterange") || "").toLowerCase();

            var matchesSearch = !searchTerm || searchData.indexOf(searchTerm) !== -1 || rowText.indexOf(searchTerm) !== -1;
            var matchesMethod = !selectedMethod || rowMethod === selectedMethod;
            var matchesStatus = !selectedStatus || rowStatus === selectedStatus;

            var matchesDate = true;
            if (selectedDateRange) {
                if (selectedDateRange === "last 7 days") {
                    matchesDate = (rowDateRange === "today" || rowDateRange === "last 7 days");
                } else if (selectedDateRange === "today") {
                    matchesDate = (rowDateRange === "today");
                }
            }

            if (matchesSearch && matchesMethod && matchesStatus && matchesDate) {
                matchedRows.push(el);
            } else {
                $row.removeClass("selected");
            }
        });

        if (pager) {
            pager.apply(allRows, matchedRows);
        } else {
            allRows.forEach(function (el) {
                el.style.display = matchedRows.indexOf(el) !== -1 ? "" : "none";
            });
        }

        $("#txnNoMatchesRow").toggle(allRows.length > 0 && matchedRows.length === 0);
    }

    $("#txnSearchInput").on("input keyup", function () {
        filterRecords();
    });

    $("#txnMethodSelect, #txnStatusSelect, #txnDateRangeSelect").on("change", function () {
        filterRecords();
    });

    $("#btnClearTxnFilters").on("click", function (e) {
        e.preventDefault();
        $("#txnSearchInput").val("");
        $("#txnMethodSelect").val("");
        $("#txnStatusSelect").val("");
        $("#txnDateRangeSelect").val("");
        filterRecords();
    });

    // Click-to-Copy Short Transaction ID
    $(document).on("click", "[data-txn-copy]", function (e) {
        e.preventDefault();
        e.stopPropagation();
        var $btn = $(this);
        var val = $btn.attr("data-txn-copy") || "";
        if (navigator.clipboard && navigator.clipboard.writeText) {
            navigator.clipboard.writeText(val).catch(function () { });
        }
        var $span = $btn.find("span").first();
        var orig = $span.text();
        $btn.addClass("is-copied");
        $span.text("Copied!");
        setTimeout(function () {
            $btn.removeClass("is-copied");
            $span.text(orig);
        }, 1200);
    });

    // Export Visible Ledger CSV
    $("#txnExportCsvBtn").on("click", function () {
        var lines = ["TransactionRef,Date,BookingRef,Item,Borrower,Owner,BaseFee,LateFee,TotalAmount,Method,Status"];
        $("#txnRecordsTable tbody tr.clickable-row").filter(function () {
            return $(this).attr("data-filtered-match") !== "false";
        }).each(function () {
            var $r = $(this);
            var fields = [
                $r.attr("data-short-pay") || "",
                $r.attr("data-date") || "",
                $r.attr("data-short-bkg") || "",
                $r.attr("data-item") || "",
                $r.attr("data-borrower") || "",
                $r.attr("data-owner") || "",
                $r.attr("data-base") || "",
                $r.attr("data-late") || "",
                $r.attr("data-total") || "",
                $r.attr("data-method") || "",
                $r.attr("data-status") || ""
            ].map(function (v) {
                return '"' + String(v).replace(/"/g, '""') + '"';
            });
            lines.push(fields.join(","));
        });
        var blob = new Blob([lines.join("\r\n")], { type: "text/csv;charset=utf-8;" });
        var url = URL.createObjectURL(blob);
        var a = document.createElement("a");
        a.href = url;
        a.download = "unishare-transactions-" + new Date().toISOString().slice(0, 10) + ".csv";
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        URL.revokeObjectURL(url);
    });

    filterRecords(true);
});

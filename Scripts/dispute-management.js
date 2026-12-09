/* ==========================================================================
   UniShare - Dispute Management Script (Tabs, Priority Filter, Copy Ref & Drawer)
   ========================================================================== */

$(document).ready(function () {
    var isAjaxLoading = false;

    function closeModal() {
        $("#modalOverlay").fadeOut(180);
        $("#modalContent").fadeOut(180, function () {
            $(this).empty();
        });
        $(".clickable-row").removeClass("selected");
        document.body.style.overflow = "";
        isAjaxLoading = false;
    }

    function openDrawerForRow($row) {
        if (isAjaxLoading || !$row || !$row.length) return;
        var disputeId = $row.data("id");
        if (!disputeId) return;

        $(".clickable-row").removeClass("selected");
        $row.addClass("selected");
        isAjaxLoading = true;
        document.body.style.overflow = "hidden";

        $("#modalContent").html(
            '<div class="modal-loading">' +
            '    <div class="loading-spinner"></div>' +
            '    <p class="loading-text">Loading case adjudication dossier...</p>' +
            '</div>'
        );

        $("#modalOverlay").fadeIn(180);
        $("#modalContent").fadeIn(180);

        $.ajax({
            url: '/DisputeManagement/GetDisputeDetails',
            type: 'GET',
            data: { id: disputeId },
            success: function (result) {
                $("#modalContent").html(result);
                isAjaxLoading = false;
            },
            error: function () {
                $("#modalContent").html(
                    '<div class="modal-error">' +
                    '    <p style="margin:0 0 12px;font-weight:600;">Failed to load dispute dossier. Please try again.</p>' +
                    '    <button type="button" class="dm-btn dm-btn--secondary" id="btnCloseModal">Close</button>' +
                    '</div>'
                );
                isAjaxLoading = false;
            }
        });
    }

    // 1. Row Click & Review Case Button
    $(document).on("click", ".clickable-row", function (e) {
        if ($(e.target).closest(".dm-copy-chip").length) return;
        openDrawerForRow($(this));
    });

    // 2. Click-to-Copy Short Dispute Ref
    $(document).on("click", ".dm-copy-chip", function (e) {
        e.preventDefault();
        e.stopPropagation();
        var $chip = $(this);
        var refText = $chip.attr("data-copy-id") || "";
        if (!refText) return;

        if (navigator.clipboard && navigator.clipboard.writeText) {
            navigator.clipboard.writeText(refText).catch(function () { });
        }
        var $label = $chip.find("span").first();
        var orig = $label.text();
        $chip.addClass("is-copied");
        $label.text("Copied!");
        setTimeout(function () {
            $chip.removeClass("is-copied");
            $label.text(orig);
        }, 1300);
    });

    // 3. Drawer Outcome Quick Chips, Adjudication Binding & Restriction Toggle
    $(document).on("click", ".dm-outcome-chip", function () {
        var $chip = $(this);
        var outcomeText = $chip.attr("data-dm-outcome") || "";
        var adjudication = $chip.attr("data-dm-adjudication") || "";
        $(".dm-outcome-chip").removeClass("is-selected");
        $chip.addClass("is-selected");
        $("#dmAdjudicationInput").val(adjudication);

        var $notes = $("#adminDisputeNotes");
        if ($notes.length && outcomeText) {
            var current = ($notes.val() || "").replace(/^\[Adjudication:[^\]]*\]\s*/i, "");
            $notes.val("[Adjudication: " + outcomeText + "]" + (current ? "\n" + current : ""));
            $notes.focus();
        }
    });

    $(document).on("click", "#dmResolutionForm button[type='submit'][data-dm-decision]", async function (e) {
        var btn = this;
        var decision = $(btn).attr("data-dm-decision") || "";
        if (decision === "RESOLVED") {
            var ruling = $("#dmAdjudicationInput").val() || "";
            ruling = ruling.trim();
            if (!ruling) {
                e.preventDefault();
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.warning(
                        "Please select an Adjudication Ruling (Favor Lender, Favor Borrower / Refund, or Split / Mutual Accord) before resolving the dispute.",
                        "Ruling Required"
                    );
                }
                return false;
            }
            e.preventDefault();
            var label = ruling === "FAVOR_BORROWER" ? "Favor Borrower (Refund / Void Payment)"
                : (ruling === "FAVOR_LENDER" ? "Favor Lender (Confirm Settlement)" : "Split / Mutual Accord");
            var confirmed = window.UniShareUI
                ? await window.UniShareUI.confirm({
                    title: "Finalize Dispute Resolution",
                    message: "Finalize resolution with ruling: " + label + "?",
                    confirmText: "Resolve Dispute",
                    cancelText: "Cancel",
                    variant: "success"
                })
                : false;
            if (!confirmed) {
                return false;
            }
            var form = document.getElementById("dmResolutionForm");
            if (window.UniShareUI && typeof window.UniShareUI.submitFormWithSubmitter === "function") {
                window.UniShareUI.submitFormWithSubmitter(form, btn);
            } else if (form) {
                HTMLFormElement.prototype.submit.call(form);
            }
            return false;
        }
    });

    $(document).on("click", "#btnToggleRestrictBox", function () {
        var $box = $("#dmRestrictBox");
        if ($box.length) {
            $box.slideToggle(160);
        }
    });

    $(document).on("change", "#dmRestrictType", function () {
        var isTemp = $(this).val() === "TEMPORARY_SUSPENSION";
        $("#dmRestrictDays").prop("required", isTemp);
    });

    // 4. Close Drawer Events
    $(document).on("click", "#btnCloseModal", function (e) {
        e.preventDefault();
        closeModal();
    });

    $(document).on("click", "#modalOverlay", function (e) {
        e.preventDefault();
        closeModal();
    });

    $(document).on("keydown", function (e) {
        if ((e.key === "Escape" || e.keyCode === 27) && $("#modalOverlay").is(":visible")) {
            closeModal();
        }
    });

    // 5. Filter Table + Sync Status Tabs
    function syncActiveTab(statusVal) {
        var normalized = (statusVal || "").toLowerCase();
        if (normalized === "info requested") normalized = "under review";
        $("[data-dm-tab]").each(function () {
            var tabVal = ($(this).attr("data-dm-tab") || "").toLowerCase();
            $(this).toggleClass("is-active", tabVal === normalized);
        });
    }

    var pager = window.UniShareAdminPagination
        ? window.UniShareAdminPagination.create({
            footer: document.getElementById("dmPaginationFooter"),
            noun: { singular: "dispute", plural: "disputes" },
            pageSize: 8
        })
        : null;

    function filterTable() {
        var keyword = ($("#searchBox").val() || "").toString().toLowerCase().trim();
        var selectedStatus = ($("#statusFilter").val() || "").toString().toLowerCase().trim();
        var selectedPriority = ($("#priorityFilter").val() || "").toString().toLowerCase().trim();
        var allRows = $("#disputeTable tbody tr.clickable-row").toArray();
        var matchedRows = [];

        allRows.forEach(function (el) {
            var $row = $(el);
            var rowKeywords = ($row.data("keywords") || "").toString().toLowerCase();
            var rowStatus = ($row.data("status") || "").toString().toLowerCase();
            var rowPriority = ($row.data("priority") || "").toString().toLowerCase();

            var matchesKeyword = !keyword || rowKeywords.indexOf(keyword) !== -1;
            var matchesStatus = !selectedStatus || rowStatus === selectedStatus ||
                (selectedStatus === "under review" && (rowStatus === "under review" || rowStatus === "info requested"));
            var matchesPriority = !selectedPriority || rowPriority === selectedPriority;

            if (matchesKeyword && matchesStatus && matchesPriority) {
                matchedRows.push(el);
            }
        });

        var matchCount = matchedRows.length;
        if (pager) {
            pager.apply(allRows, matchedRows);
        } else {
            allRows.forEach(function (el) {
                el.style.display = matchedRows.indexOf(el) !== -1 ? "" : "none";
            });
        }

        $("#dmNoMatchesRow").toggle(allRows.length > 0 && matchCount === 0);

        var $recordBadge = $("#recordCount");
        if ($recordBadge.length) {
            $recordBadge.text(matchCount + (matchCount === 1 ? " Record" : " Records"));
        }
    }

    function applyFiltersResetPage() {
        if (pager) pager.resetPage();
        filterTable();
    }

    $(document).on("click", "[data-dm-tab], [data-dm-tab-target]", function () {
        var target = $(this).attr("data-dm-tab");
        if (target === undefined) target = $(this).attr("data-dm-tab-target") || "";
        $("#statusFilter").val(target);
        syncActiveTab(target);
        applyFiltersResetPage();
    });

    $("#searchBox").on("keyup input", applyFiltersResetPage);
    $("#statusFilter").on("change", function () {
        syncActiveTab($(this).val());
        applyFiltersResetPage();
    });
    $("#priorityFilter").on("change", applyFiltersResetPage);

    $("#btnReset").on("click", function (e) {
        e.preventDefault();
        $("#searchBox").val("");
        $("#statusFilter").val("");
        $("#priorityFilter").val("");
        syncActiveTab("");
        applyFiltersResetPage();
    });

    filterTable();
});

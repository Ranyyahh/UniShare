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
                applyNotReturnedDefaults();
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

    function syncDamageFineControls(ruling) {
        var $box = $("#dmDamageFineBox");
        if (!$box.length) return;

        var eligible = $box.attr("data-item-damage") === "true" &&
            (ruling === "FAVOR_LENDER" || ruling === "MUTUAL_ACCORD");
        var $toggle = $("#dmApplyDamageFine");
        var $amountWrap = $("#dmDamageFineAmountWrap");
        var $amount = $("#dmDamageFineAmount");
        var replacement = Math.max(0, parseFloat($box.attr("data-replacement-value")) || 0);
        var defaultAmount = ruling === "FAVOR_LENDER" ? replacement : replacement / 2;

        $box.prop("hidden", !eligible);
        if (!eligible) {
            $toggle.prop("checked", false);
            $amountWrap.prop("hidden", true);
            return;
        }

        var notReturned = $box.attr("data-not-returned") === "true";
        if (notReturned && ruling === "FAVOR_LENDER") $toggle.prop("checked", true);

        $amount.attr("max", replacement.toFixed(2));
        if (!$amount.data("touched")) $amount.val(defaultAmount.toFixed(2));
        $amountWrap.prop("hidden", !$toggle.prop("checked"));
        syncOverrideReason(ruling);
    }

    /** Shows the override-reason box only when a not-returned Favor Lender ruling would carry a zero replacement fee. */
    function syncOverrideReason(ruling) {
        var $box = $("#dmDamageFineBox");
        var $wrap = $("#dmOverrideWrap");
        if (!$wrap.length) return;
        var amount = $("#dmApplyDamageFine").prop("checked") ? (parseFloat($("#dmDamageFineAmount").val()) || 0) : 0;
        $wrap.prop("hidden", !($box.attr("data-not-returned") === "true" && ruling === "FAVOR_LENDER" && amount <= 0));
    }

    /** For NOT_RETURNED disputes, preselects Favor Lender and prefills the replacement fee. */
    function applyNotReturnedDefaults() {
        var $box = $("#dmDamageFineBox");
        if (!$box.length || $box.attr("data-not-returned") !== "true") return;
        var $chip = $(".dm-outcome-chip[data-dm-adjudication='FAVOR_LENDER']");
        if ($chip.length) $chip.trigger("click");
    }

    $(document).on("change", "#dmApplyDamageFine", function () {
        $("#dmDamageFineAmountWrap").prop("hidden", !this.checked);
        syncOverrideReason(($("#dmAdjudicationInput").val() || "").trim());
    });

    $(document).on("input", "#dmDamageFineAmount", function () {
        $(this).data("touched", true);
        syncOverrideReason(($("#dmAdjudicationInput").val() || "").trim());
    });

    $(document).on("change blur", "#dmDamageFineAmount", function () {
        var max = parseFloat($(this).attr("max")) || 0;
        var value = Math.max(0, Math.min(max, parseFloat($(this).val()) || 0));
        $(this).data("touched", true).val(value.toFixed(2));
    });

    // 3. Drawer Outcome Quick Chips, Adjudication Binding & Restriction Toggle
    $(document).on("click", ".dm-outcome-chip", function () {
        var $chip = $(this);
        var outcomeText = $chip.attr("data-dm-outcome") || "";
        var adjudication = $chip.attr("data-dm-adjudication") || "";
        $(".dm-outcome-chip").removeClass("is-selected");
        $chip.addClass("is-selected");
        $("#dmAdjudicationInput").val(adjudication);
        syncDamageFineControls(adjudication);

        var $notes = $("#adminDisputeNotes");
        if ($notes.length && outcomeText) {
            var current = ($notes.val() || "").replace(/^\[Adjudication:[^\]]*\]\s*/i, "");
            $notes.val("[Adjudication: " + outcomeText + "]" + (current ? "\n" + current : ""));
            $notes.focus();
        }
    });

    $(document).on("click", "#dmResolutionForm button[type='submit'][data-dm-decision]", async function (e) {
        var btn = this;
        if (btn.disabled) {
            e.preventDefault();
            return false;
        }
        var decision = $(btn).attr("data-dm-decision") || "";
        var form = document.getElementById("dmResolutionForm");

        if (decision === "ISSUE_RULING") {
            var ruling = ($("#dmAdjudicationInput").val() || "").trim();
            if (!ruling) {
                e.preventDefault();
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.warning(
                        "Please select an Adjudication Ruling (Favor Lender, Favor Borrower / Refund, or Split / Mutual Accord) before issuing the ruling.",
                        "Ruling Required"
                    );
                }
                return false;
            }
            if (ruling === "FAVOR_LENDER" && $("#dmDamageFineBox").attr("data-not-returned") === "true") {
                var fee = $("#dmApplyDamageFine").prop("checked") ? (parseFloat($("#dmDamageFineAmount").val()) || 0) : 0;
                if (fee <= 0 && ($("#dmOverrideReason").val() || "").trim().length < 10) {
                    e.preventDefault();
                    if (window.UniShareUI && window.UniShareUI.toast) {
                        window.UniShareUI.toast.warning(
                            "A not-returned item ruled for the lender needs a replacement fee above \u20b10.00, or a documented override reason.",
                            "Replacement Fee Required"
                        );
                    }
                    return false;
                }
            }
            e.preventDefault();
            var label = ruling === "FAVOR_BORROWER" ? "Favor Borrower (Refund / Void Payment)"
                : (ruling === "FAVOR_LENDER" ? "Favor Lender (Uphold Claim / Payout)" : "Split / Mutual Accord");
            var confirmedRuling = window.UniShareUI
                ? await window.UniShareUI.confirm({
                    title: "Issue Admin Ruling",
                    message: "Issue ruling: " + label + "? If a damage fine or paid-booking refund is required, the dispute will enter Awaiting Settlement for 72 hours; otherwise it will close immediately.",
                    confirmText: "Issue Ruling",
                    cancelText: "Cancel",
                    variant: "primary"
                })
                : true;
            if (!confirmedRuling) return false;
            if (window.UniShareUI && typeof window.UniShareUI.submitFormWithSubmitter === "function") {
                window.UniShareUI.submitFormWithSubmitter(form, btn);
            } else if (form) {
                HTMLFormElement.prototype.submit.call(form);
            }
            return false;
        }

        if (decision === "RESOLVED") {
            e.preventDefault();
            var confirmedClose = window.UniShareUI
                ? await window.UniShareUI.confirm({
                    title: "Resolve & Close Case",
                    message: "Mark this dispute case as Resolved and restore/complete the underlying rental record?",
                    confirmText: "Resolve Case",
                    cancelText: "Cancel",
                    variant: "success"
                })
                : true;
            if (!confirmedClose) return false;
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

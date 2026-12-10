$(function () {
    var $root = $("#supAdminRoot");
    if (!$root.length) return;

    var detailsBaseUrl = $root.attr("data-details-url") || "/SupportTickets/Details";

    function closeModal() {
        $("#supModalContent").hide().empty();
        $("#supModalOverlay").hide();
        $("body").removeClass("dm-modal-open");
    }

    function openTicketDrawer(id) {
        if (!id) return;
        $("#supModalOverlay").show();
        $("#supModalContent")
            .html('<div class="dm-drawer"><div class="dm-drawer__body" style="padding:32px;color:#94a3b8;">Loading ticket details…</div></div>')
            .show();
        $("body").addClass("dm-modal-open");

        $.get(detailsBaseUrl, { id: id })
            .done(function (html) {
                $("#supModalContent").html(html);
            })
            .fail(function () {
                closeModal();
                if (window.UniShareUI && window.UniShareUI.toast) {
                    window.UniShareUI.toast.error("Unable to load support ticket details.", "Error");
                }
            });
    }

    $(document).on("click", "#supTable tbody tr.clickable-row", function (e) {
        if ($(e.target).closest("a, button").length && !$(e.target).closest(".dm-btn-review").length) return;
        openTicketDrawer($(this).attr("data-id"));
    });

    $(document).on("click", "#btnCloseSupModal, #supModalOverlay", function (e) {
        e.preventDefault();
        closeModal();
    });

    $(document).on("keydown", function (e) {
        if ((e.key === "Escape" || e.keyCode === 27) && $("#supModalOverlay").is(":visible")) {
            closeModal();
        }
    });

    function syncActiveTab(statusVal) {
        var norm = (statusVal || "").toUpperCase();
        $("[data-sup-tab]").each(function () {
            var tabVal = ($(this).attr("data-sup-tab") || "").toUpperCase();
            $(this).toggleClass("is-active", tabVal === norm);
        });
    }

    var pager = window.UniShareAdminPagination
        ? window.UniShareAdminPagination.create({
            footer: document.getElementById("supPaginationFooter"),
            noun: { singular: "ticket", plural: "tickets" },
            pageSize: 10
        })
        : null;

    function filterTable() {
        var keyword = ($("#supSearchBox").val() || "").toString().toLowerCase().trim();
        var selectedStatus = ($("#supStatusFilter").val() || "").toString().toUpperCase().trim();
        var selectedCat = ($("#supCategoryFilter").val() || "").toString().toUpperCase().trim();
        var allRows = $("#supTable tbody tr.clickable-row").toArray();
        var matchedRows = [];

        allRows.forEach(function (el) {
            var $row = $(el);
            var rowKeywords = ($row.data("keywords") || "").toString().toLowerCase();
            var rowStatus = ($row.data("status") || "").toString().toUpperCase();
            var rowCat = ($row.data("category") || "").toString().toUpperCase();

            var matchesKeyword = !keyword || rowKeywords.indexOf(keyword) !== -1;
            var matchesStatus = !selectedStatus || rowStatus === selectedStatus;
            var matchesCat = !selectedCat || rowCat === selectedCat;

            if (matchesKeyword && matchesStatus && matchesCat) {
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

        $("#supNoMatchesRow").toggle(allRows.length > 0 && matchCount === 0);
        var $badge = $("#supRecordCount");
        if ($badge.length) {
            $badge.text(matchCount + (matchCount === 1 ? " Ticket" : " Tickets"));
        }
    }

    function applyFiltersResetPage() {
        if (pager) pager.resetPage();
        filterTable();
    }

    $(document).on("click", "[data-sup-tab], [data-sup-tab-target]", function () {
        var target = $(this).attr("data-sup-tab");
        if (target === undefined) target = $(this).attr("data-sup-tab-target") || "";
        $("#supStatusFilter").val(target);
        syncActiveTab(target);
        applyFiltersResetPage();
    });

    $("#supSearchBox").on("keyup input", applyFiltersResetPage);
    $("#supStatusFilter").on("change", function () {
        syncActiveTab($(this).val());
        applyFiltersResetPage();
    });
    $("#supCategoryFilter").on("change", applyFiltersResetPage);

    $("#supBtnReset").on("click", function (e) {
        e.preventDefault();
        $("#supSearchBox").val("");
        $("#supStatusFilter").val("");
        $("#supCategoryFilter").val("");
        syncActiveTab("");
        applyFiltersResetPage();
    });

    filterTable();
});

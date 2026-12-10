using System;
using System.Globalization;
using System.Linq;
using System.Web.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Models;
using UniShare.Services;

namespace UniShare.Controllers
{
    [Authorize(Roles = "ADMIN")]
    public class AdminItemBookingController : Controller
    {
        [HttpGet]
        public ActionResult Index()
        {
            return View();
        }

        [HttpGet, OutputCache(NoStore = true, Duration = 0, VaryByParam = "*")]
        public JsonResult GetListings()
        {
            var records = MongoDatabase.Items.Find(Builders<ItemDocument>.Filter.Empty)
                .SortByDescending(x => x.CreatedAt).ToList()
                .Select(item =>
                {
                    var owner = MongoDatabase.Users.Find(x => x.UserId == item.OwnerId).FirstOrDefault();
                    var details = item.RentalDetails ?? new ItemRentalDetailsDocument();
                    var location = item.Location ?? new ItemLocationDocument();
                    var submitted = item.CreatedAt == default(DateTime) ? "" :
                        item.CreatedAt.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
                    var unitHours = (details.PricingUnitHours == -3 || details.PricingUnitHours > 0) ? details.PricingUnitHours : 24;
                    var unitLabel = unitHours == -3 ? "3 mins" : unitHours + " hrs";
                    var rawRate = unitHours == -3 && details.HourlyRate > 0d
                        ? details.HourlyRate * (3d / 60d)
                        : RentalPricing.GetHourlyRate(details);
                    var rate = (double.IsNaN(rawRate) || double.IsInfinity(rawRate) || rawRate < 0d) ? 0m : Math.Round((decimal)rawRate, 2, MidpointRounding.AwayFromZero);
                    return new
                    {
                        id = item.ItemId.ToString(),
                        itemId = item.ItemId.ToString(),
                        name = item.Name ?? "Untitled item",
                        category = ItemCategoryCatalog.Normalize(item.Category),
                        owner = owner == null ? "Student" : (owner.FirstName + " " + owner.LastName).Trim(),
                        status = (item.ApprovalStatus ?? "PENDING").ToLowerInvariant(),
                        active = string.Equals(item.ApprovalStatus, "APPROVED", StringComparison.OrdinalIgnoreCase) &&
                                 string.Equals(item.AvailabilityStatus, "AVAILABLE", StringComparison.OrdinalIgnoreCase) ? "active" : "inactive",
                        price = "\u20B1" + rate.ToString("0.##", CultureInfo.InvariantCulture) + " / " + unitLabel,
                        deposit = "\u20B1" + ((decimal)details.SecurityDeposit).ToString("N2", CultureInfo.InvariantCulture),
                        replacementValue = "\u20B1" + ((decimal)details.ReplacementValue).ToString("N2", CultureInfo.InvariantCulture),
                        accessories = item.Accessories ?? "None specified",
                        meta = "Submitted " + submitted,
                        desc = item.Description ?? "",
                        course = owner == null ? "Not specified" : string.Join(" ", new[] { owner.Program, owner.YearLevel }.Where(x => !string.IsNullOrWhiteSpace(x))),
                        condition = item.Condition ?? "Not specified",
                        handover = item.EarliestHandoverTime ?? "Not specified",
                        returnTime = item.LatestReturnTime ?? "Not specified",
                        days = string.Join(",", item.AvailableDays ?? new System.Collections.Generic.List<string>()),
                        imageUrl = MarketplaceService.GetListingImageUrls(item).FirstOrDefault(),
                        rejectionReason = item.ApprovalRejectionReason ?? "",
                        location = location.HandoverLocation ?? location.Building ?? ""
                    };
                }).ToList();

            return Json(new { success = true, data = records }, JsonRequestBehavior.AllowGet);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Approve(string id, string itemId = null)
        {
            ObjectId parsedItemId, adminId;
            if (!ObjectId.TryParse(!string.IsNullOrWhiteSpace(itemId) ? itemId : id, out parsedItemId) || !ObjectId.TryParse(User.Identity.Name, out adminId))
                return Json(new { success = false, message = "The listing or admin account is invalid." });

            var current = MongoDatabase.Items.Find(x => x.ItemId == parsedItemId).FirstOrDefault();
            if (current == null) return Json(new { success = false, message = "Listing not found." });
            if (current.OwnerId == adminId) return new HttpStatusCodeResult(403, "Administrators cannot approve their own listings.");

            var now = DateTime.UtcNow;
            var update = Builders<ItemDocument>.Update.Set(x => x.ApprovalStatus, "APPROVED")
                .Set(x => x.ApprovalReviewedAt, now)
                .Set(x => x.ApprovalReviewedBy, adminId)
                .Set(x => x.UpdatedAt, now)
                .Unset(x => x.ApprovalRejectionReason);
            var result = MongoDatabase.Items.UpdateOne(PendingFilter(parsedItemId), update);
            if (result.ModifiedCount != 1)
                return Json(new { success = false, message = "This listing is no longer pending review." });

            AdminAccountabilityService.LogActivity(adminId, "LISTING_APPROVED", "ITEM", parsedItemId,
                new BsonDocument { { "itemName", current.Name ?? "Untitled item" }, { "ownerId", current.OwnerId } });
            NotificationService.Create(
                current.OwnerId,
                "LISTING_APPROVED",
                "Listing Approved",
                "Your listing \"" + (current.Name ?? "Untitled item") + "\" has been approved and is now visible in Browse Items.",
                "/MyListings/Details/" + parsedItemId);

            return Json(new { success = true, message = "Listing approved." });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Reject(string id, string reason, string itemId = null)
        {
            ObjectId parsedItemId, adminId;
            if (!ObjectId.TryParse(!string.IsNullOrWhiteSpace(itemId) ? itemId : id, out parsedItemId) || !ObjectId.TryParse(User.Identity.Name, out adminId))
                return Json(new { success = false, message = "The listing or admin account is invalid." });
            reason = (reason ?? "").Trim();
            if (reason.Length == 0 || reason.Length > 500)
                return Json(new { success = false, message = "Enter a rejection reason (up to 500 characters)." });

            var current = MongoDatabase.Items.Find(x => x.ItemId == parsedItemId).FirstOrDefault();
            if (current == null) return Json(new { success = false, message = "Listing not found." });
            if (current.OwnerId == adminId) return new HttpStatusCodeResult(403, "Administrators cannot reject their own listings.");

            var now = DateTime.UtcNow;
            var update = Builders<ItemDocument>.Update.Set(x => x.ApprovalStatus, "REJECTED")
                .Set(x => x.ApprovalRejectionReason, reason)
                .Set(x => x.ApprovalReviewedAt, now)
                .Set(x => x.ApprovalReviewedBy, adminId)
                .Set(x => x.UpdatedAt, now);
            var result = MongoDatabase.Items.UpdateOne(PendingFilter(parsedItemId), update);
            if (result.ModifiedCount != 1)
                return Json(new { success = false, message = "This listing is no longer pending review." });

            AdminAccountabilityService.LogActivity(adminId, "LISTING_REJECTED", "ITEM", parsedItemId,
                new BsonDocument { { "itemName", current.Name ?? "Untitled item" }, { "ownerId", current.OwnerId }, { "reason", reason } });
            NotificationService.Create(
                current.OwnerId,
                "LISTING_REJECTED",
                "Listing Rejected",
                "Your listing \"" + (current.Name ?? "Untitled item") + "\" was not approved. Reason: " + reason,
                "/MyListings/Details/" + parsedItemId);

            return Json(new { success = true, message = "Listing rejected." });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Deactivate(string id, string reason, string itemId = null)
        {
            ObjectId parsedItemId, adminId;
            if (!ObjectId.TryParse(!string.IsNullOrWhiteSpace(itemId) ? itemId : id, out parsedItemId) || !ObjectId.TryParse(User.Identity.Name, out adminId))
                return Json(new { success = false, message = "The listing or admin account is invalid." });
            reason = (reason ?? "").Trim();
            if (reason.Length == 0 || reason.Length > 500)
                return Json(new { success = false, message = "Enter a deactivation reason (up to 500 characters)." });

            var current = MongoDatabase.Items.Find(x => x.ItemId == parsedItemId).FirstOrDefault();
            if (current == null) return Json(new { success = false, message = "Listing not found." });
            if (current.OwnerId == adminId) return new HttpStatusCodeResult(403, "Administrators cannot deactivate their own listings.");
            if (string.Equals(current.AvailabilityStatus, "RENTED", StringComparison.OrdinalIgnoreCase))
                return Json(new { success = false, message = "Cannot unpublish a listing while an active rental is in progress." });

            var approvedFilter = Builders<ItemDocument>.Filter.Eq(x => x.ItemId, parsedItemId) &
                                 Builders<ItemDocument>.Filter.In(x => x.ApprovalStatus, new[] { "APPROVED", "Approved", "approved" });
            var now = DateTime.UtcNow;
            var update = Builders<ItemDocument>.Update
                .Set(x => x.ApprovalStatus, "REJECTED")
                .Set(x => x.AvailabilityStatus, "PAUSED")
                .Set(x => x.ApprovalRejectionReason, reason)
                .Set(x => x.ApprovalReviewedAt, now)
                .Set(x => x.ApprovalReviewedBy, adminId)
                .Set(x => x.UpdatedAt, now);
            var result = MongoDatabase.Items.UpdateOne(approvedFilter, update);
            if (result.ModifiedCount != 1)
                return Json(new { success = false, message = "This listing is no longer published or has already changed status." });

            AdminAccountabilityService.LogActivity(adminId, "LISTING_DEACTIVATED", "ITEM", parsedItemId,
                new BsonDocument { { "itemName", current.Name ?? "Untitled item" }, { "ownerId", current.OwnerId }, { "reason", reason } });
            NotificationService.Create(
                current.OwnerId,
                "LISTING_DEACTIVATED",
                "Listing Unpublished by Administrator",
                "Your listing \"" + (current.Name ?? "Untitled item") + "\" was deactivated and unpublished. Reason: " + reason,
                "/MyListings/Details/" + parsedItemId);

            return Json(new { success = true, message = "Listing deactivated and unpublished." });
        }

        private static FilterDefinition<ItemDocument> PendingFilter(ObjectId itemId)
        {
            var filters = Builders<ItemDocument>.Filter;
            var pendingStatus = filters.In(x => x.ApprovalStatus, new[] { "PENDING", "Pending", "pending" }) |
                                filters.Exists("approvalStatus", false);
            return filters.Eq(x => x.ItemId, itemId) & pendingStatus;
        }
    }
}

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
    public class BrowseItemsController : Controller
    {
        public ActionResult Index()
        {
            var documents = MarketplaceService.GetApprovedItems();
            ObjectId currentUserId = ObjectId.Empty;
            if (User != null && User.Identity != null && User.Identity.IsAuthenticated)
            {
                ObjectId.TryParse(User.Identity.Name, out currentUserId);
            }
            var ownerIds = documents.Select(x => x.OwnerId).Distinct().ToList();
            var owners = ownerIds.Count == 0
                ? new System.Collections.Generic.List<UserDocument>()
                : MongoDatabase.Users.Find(Builders<UserDocument>.Filter.In(x => x.UserId, ownerIds)).ToList();
            var ownerMap = owners.ToDictionary(x => x.UserId);
            var ratingFilter = (Builders<BsonDocument>.Filter.Eq("reviewerRole", "BORROWER") |
                                Builders<BsonDocument>.Filter.Exists("reviewerRole", false)) &
                               Builders<BsonDocument>.Filter.Ne("isHidden", true);
            var ratingDocs = MongoDatabase.Ratings.Find(ratingFilter).ToList();
            var ratingMap = ratingDocs.Where(x => x.GetValue("reviewedUserId", BsonNull.Value).IsObjectId && x.GetValue("rating", BsonNull.Value).IsNumeric)
                .GroupBy(x => x["reviewedUserId"].AsObjectId).ToDictionary(g => g.Key, g => new { Average = g.Average(x => x["rating"].ToDouble()), Count = g.Count() });
            var bookingDocs = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Empty).ToList();
            var availabilityMap = BookingService.GetActiveBookingSnapshots(documents.Select(x => x.ItemId));

            var model = new BrowseItemsViewModel();
            model.Items = documents.Select(item =>
            {
                var details = item.RentalDetails ?? new ItemRentalDetailsDocument();
                var location = item.Location ?? new ItemLocationDocument();
                var snap = availabilityMap.ContainsKey(item.ItemId) ? availabilityMap[item.ItemId] : new BookingService.ItemAvailabilitySnapshot();
                var isRentedStatus = string.Equals(item.AvailabilityStatus, "RENTED", StringComparison.OrdinalIgnoreCase);
                var isCurrentlyRented = isRentedStatus || snap.IsCurrentlyRented;
                var available = !isCurrentlyRented && string.Equals(item.AvailabilityStatus, "AVAILABLE", StringComparison.OrdinalIgnoreCase);
                var hourly = (decimal)RentalPricing.GetHourlyRate(details);
                var rateAmount = RentalPricing.GetRateAmount(details);
                var durationUnitHours = RentalPricing.GetDurationUnitHours(details);
                UserDocument owner;
                var rating = ratingMap.ContainsKey(item.OwnerId) ? ratingMap[item.OwnerId] : null;
                var photos = MarketplaceService.GetListingImageUrls(item);
                var photo = photos.FirstOrDefault();
                return new ItemViewModel
                {
                    ItemId = item.ItemId.ToString(),
                    IsOwner = currentUserId != ObjectId.Empty && item.OwnerId == currentUserId,
                    ItemName = item.Name,
                    Description = item.Description,
                    Category = ItemCategoryCatalog.Normalize(item.Category),
                    Condition = ToConditionLabel(item.Condition),
                    Campus = location.Campus,
                    ImageUrl = photo,
                    ImageUrls = photos,
                    Availability = available ? "Available" : "Currently Rented",
                    IsAvailable = available,
                    IsCurrentlyRented = isCurrentlyRented,
                    AvailableAfterLabel = snap.AvailableAfterLabel,
                    HourlyRate = hourly,
                    DailyRate = (decimal)(details.DailyRate > 0 ? details.DailyRate : details.PricePerDay),
                    RateAmount = rateAmount,
                    DurationUnitHours = durationUnitHours,
                    OwnerName = ownerMap.TryGetValue(item.OwnerId, out owner) ? (owner.FirstName + " " + owner.LastName).Trim() : null,
                    Rating = rating == null ? (double?)null : rating.Average,
                    ReviewCount = rating == null ? 0 : rating.Count,
                    BookingCount = bookingDocs.Count(b => b.GetValue("itemId", BsonNull.Value).IsObjectId && b["itemId"].AsObjectId == item.ItemId && !new[] { "CANCELLED", "CANCELED", "DECLINED", "EXPIRED", "REJECTED" }.Contains(b.GetValue("status", "").ToString().ToUpperInvariant())),
                    CreatedAtTicks = item.CreatedAt.Ticks
                };
            }).ToList();
            model.Categories = new System.Collections.Generic.List<string>(ItemCategoryCatalog.Names);
            model.Conditions = new System.Collections.Generic.List<string> { "Like New", "Good", "Fair", "Heavy Use" };
            model.Campuses = new System.Collections.Generic.List<string> { "San Bartolome", "San Francisco", "Batasan" };
            return View(model);
        }

        public ActionResult ItemDetails(string id)
        {
            var authenticated = User != null && User.Identity != null && User.Identity.IsAuthenticated;
            var verified = false;
            ObjectId currentUserId = ObjectId.Empty;
            if (authenticated)
            {
                ObjectId userId;
                if (ObjectId.TryParse(User.Identity.Name, out userId))
                {
                    currentUserId = userId;
                    var user = MongoDatabase.Users.Find(x => x.UserId == userId).FirstOrDefault();
                    verified = user != null && user.VerificationStatus == "APPROVED";
                }
            }
            ViewBag.IsAuthenticated = authenticated;
            ViewBag.IsStudentVerified = verified;
            var item = MarketplaceService.GetApprovedItemForDetails(id);
            if (item == null) return HttpNotFound();
            var owner = MongoDatabase.Users.Find(x => x.UserId == item.OwnerId).FirstOrDefault();
            var vm = MarketplaceService.ToDetails(item, owner);
            var snapMap = BookingService.GetActiveBookingSnapshots(new[] { item.ItemId });
            var snap = snapMap.ContainsKey(item.ItemId) ? snapMap[item.ItemId] : new BookingService.ItemAvailabilitySnapshot();
            vm.IsCurrentlyRented = string.Equals(item.AvailabilityStatus, "RENTED", StringComparison.OrdinalIgnoreCase) || snap.IsCurrentlyRented;
            vm.IsAvailable = !vm.IsCurrentlyRented && string.Equals(item.AvailabilityStatus, "AVAILABLE", StringComparison.OrdinalIgnoreCase);
            vm.AvailableAfterLabel = snap.AvailableAfterLabel;
            vm.BookedWindows = snap.BookedWindows;
            vm.IsOwner = currentUserId != ObjectId.Empty && item.OwnerId == currentUserId;
            if (vm.IsOwner)
            {
                var activeStatuses = new[] { "PENDING", "REQUESTED", "ACCEPTED", "APPROVED", "ACTIVE", "ONGOING", "OVERDUE", "RETURN_REQUESTED", "RETURN PENDING", "RETURNED", "DISPUTED" };
                var lockFilter = (Builders<BsonDocument>.Filter.Eq("itemId", item.ItemId) | Builders<BsonDocument>.Filter.Eq("itemId", item.ItemId.ToString())) &
                                 Builders<BsonDocument>.Filter.In("status", activeStatuses);
                vm.IsEditLocked = string.Equals(item.AvailabilityStatus, "RENTED", StringComparison.OrdinalIgnoreCase) ||
                                  MongoDatabase.Bookings.Find(lockFilter).Limit(1).Any() ||
                                  MongoDatabase.Rentals.Find(lockFilter).Limit(1).Any();
            }
            return View(vm);
        }

        public ActionResult Details(string id)
        {
            return RedirectToAction("ItemDetails", new { id = id });
        }

        public ActionResult OwnerProfile(string id)
        {
            ObjectId ownerId;
            if (!ObjectId.TryParse(id, out ownerId)) return HttpNotFound();
            var owner = MongoDatabase.Users.Find(x => x.UserId == ownerId).FirstOrDefault();
            if (owner == null) return HttpNotFound();
            var ownerIsActive = MarketplaceService.IsOwnerActive(ownerId);
            var fullName = (owner.FirstName + " " + owner.LastName).Trim();
            var ownerItems = ownerIsActive
                ? MongoDatabase.Items.Find(x => x.OwnerId == ownerId && x.ApprovalStatus == "APPROVED" && x.AvailabilityStatus == "AVAILABLE")
                    .SortByDescending(x => x.CreatedAt).ToList().Select(MarketplaceService.ToListing).ToList()
                : new System.Collections.Generic.List<ListingItemViewModel>();
            var reviewFilter = Builders<BsonDocument>.Filter.Eq("reviewedUserId", ownerId) | Builders<BsonDocument>.Filter.Eq("reviewedUserId", ownerId.ToString());
            var reviewDocs = MongoDatabase.Ratings.Find(reviewFilter).SortByDescending(x => x["createdAt"]).Limit(50).ToList();
            var reviewers = reviewDocs.Select(x => x.GetValue("reviewerId", BsonNull.Value)).Where(x => x.IsObjectId).Select(x => x.AsObjectId).Distinct().ToList();
            var reviewerMap = reviewers.Count == 0 ? new System.Collections.Generic.List<UserDocument>() : MongoDatabase.Users.Find(Builders<UserDocument>.Filter.In(x => x.UserId, reviewers)).ToList();
            var reviewerNames = reviewerMap.ToDictionary(x => x.UserId, x => ((x.FirstName ?? "") + " " + (x.LastName ?? "")).Trim());

            var isOwnProfile = false;
            var eligibleReviewBookings = new System.Collections.Generic.List<EligibleReviewBookingViewModel>();
            ObjectId currentUserId;
            if (User != null && User.Identity != null && User.Identity.IsAuthenticated && ObjectId.TryParse(User.Identity.Name, out currentUserId))
            {
                isOwnProfile = currentUserId == ownerId;
                if (!isOwnProfile)
                {
                    var borrowerFilter = (Builders<BsonDocument>.Filter.Eq("borrowerId", currentUserId) |
                                          Builders<BsonDocument>.Filter.Eq("renterId", currentUserId) |
                                          Builders<BsonDocument>.Filter.Eq("borrowerId", currentUserId.ToString()) |
                                          Builders<BsonDocument>.Filter.Eq("renterId", currentUserId.ToString())) &
                                         (Builders<BsonDocument>.Filter.Eq("ownerId", ownerId) |
                                          Builders<BsonDocument>.Filter.Eq("ownerId", ownerId.ToString())) &
                                         Builders<BsonDocument>.Filter.Eq("status", "COMPLETED") &
                                         Builders<BsonDocument>.Filter.Exists("itemRating", false) &
                                         Builders<BsonDocument>.Filter.Exists("ownerRating", false);
                    var candidateBookings = MongoDatabase.Bookings.Find(borrowerFilter).SortByDescending(x => x["completedAt"]).ToList();
                    if (candidateBookings.Count > 0)
                    {
                        var candidateIds = candidateBookings.Select(x => x.GetValue("bookingId", BsonNull.Value)).Where(x => x.IsObjectId).Select(x => x.AsObjectId).ToList();
                        var alreadyReviewedIds = new System.Collections.Generic.HashSet<ObjectId>(
                            MongoDatabase.Ratings.Find(
                                Builders<BsonDocument>.Filter.In("bookingId", candidateIds) &
                                (Builders<BsonDocument>.Filter.Eq("reviewerRole", "BORROWER") |
                                 Builders<BsonDocument>.Filter.Eq("reviewerId", currentUserId)))
                            .ToList()
                            .Select(x => x.GetValue("bookingId", BsonNull.Value))
                            .Where(x => x.IsObjectId)
                            .Select(x => x.AsObjectId));

                        var itemIds = candidateBookings
                            .Select(x => x.GetValue("itemId", BsonNull.Value))
                            .Where(x => x.IsObjectId)
                            .Select(x => x.AsObjectId)
                            .Distinct()
                            .ToList();
                        var itemNames = itemIds.Count == 0
                            ? new System.Collections.Generic.Dictionary<ObjectId, string>()
                            : MongoDatabase.Items.Find(Builders<ItemDocument>.Filter.In(x => x.ItemId, itemIds))
                                .ToList()
                                .ToDictionary(x => x.ItemId, x => x.Name);

                        foreach (var b in candidateBookings)
                        {
                            var bId = b.GetValue("bookingId", BsonNull.Value);
                            if (!bId.IsObjectId || alreadyReviewedIds.Contains(bId.AsObjectId)) continue;
                            var itemIdVal = b.GetValue("itemId", BsonNull.Value);
                            var itemName = itemIdVal.IsObjectId && itemNames.ContainsKey(itemIdVal.AsObjectId)
                                ? itemNames[itemIdVal.AsObjectId]
                                : b.GetValue("itemName", "Rental Item").ToString();
                            var completedVal = b.GetValue("completedAt", b.GetValue("returnedAt", b.GetValue("updatedAt", BsonNull.Value)));
                            var completedLabel = completedVal.IsValidDateTime
                                ? completedVal.ToUniversalTime().ToLocalTime().ToString("MMM d, yyyy", CultureInfo.InvariantCulture)
                                : "Completed";
                            eligibleReviewBookings.Add(new EligibleReviewBookingViewModel
                            {
                                BookingId = bId.AsObjectId.ToString(),
                                ItemName = itemName,
                                CompletedDateLabel = completedLabel
                            });
                        }
                    }
                }
            }

            return View("~/Views/BrowseItems/OwnerProfile.cshtml", new OwnerProfileViewModel
            {
                OwnerId = ownerId.ToString(),
                Name = fullName,
                Initials = string.Concat(fullName.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Take(2).Select(x => char.ToUpperInvariant(x[0]))),
                Campus = owner.Campus,
                Program = owner.Program,
                YearLevel = owner.YearLevel,
                Bio = owner.Bio,
                ProfilePhoto = MarketplaceService.ToImageUrl(owner.ProfilePhoto),
                MemberSince = owner.CreatedAt != default(DateTime) ? owner.CreatedAt.ToLocalTime().ToString("MMM yyyy") : "Active",
                IsVerified = string.Equals(owner.VerificationStatus, "APPROVED", StringComparison.OrdinalIgnoreCase),
                Rating = MarketplaceService.GetOwnerRatingSummary(ownerId).Item1,
                ReviewCount = MarketplaceService.GetOwnerRatingSummary(ownerId).Item2,
                BorrowerRating = MarketplaceService.GetBorrowerRatingSummary(ownerId).Item1,
                BorrowerReviewCount = MarketplaceService.GetBorrowerRatingSummary(ownerId).Item2,
                CompletedRentals = MarketplaceService.GetCompletedRentalCount(ownerId),
                Listings = ownerItems,
                IsOwnProfile = isOwnProfile,
                CanLeaveReview = eligibleReviewBookings.Count > 0,
                EligibleReviewBookings = eligibleReviewBookings,
                Reviews = reviewDocs.Select(x =>
                {
                    var reviewerIdValue = x.GetValue("reviewerId", BsonNull.Value);
                    var reviewerId = reviewerIdValue.IsObjectId ? (ObjectId?)reviewerIdValue.AsObjectId : null;
                    var itemValue = x.GetValue("itemConditionRating", x.GetValue("itemRating", BsonNull.Value));
                    var ownerValue = x.GetValue("ownerRating", x.GetValue("rating", BsonNull.Value));
                    var createdValue = x.GetValue("createdAt", BsonDateTime.Create(DateTime.UtcNow));
                    return new PublicReviewViewModel
                    {
                        Id = x.GetValue("ratingId", ObjectId.Empty).ToString(), ReviewerId = reviewerId.HasValue ? reviewerId.Value.ToString() : "",
                        ReviewerName = reviewerId.HasValue && reviewerNames.ContainsKey(reviewerId.Value) ? reviewerNames[reviewerId.Value] : "Student",
                        ReviewerRole = x.GetValue("reviewerRole", "BORROWER").ToString(),
                        ItemRating = itemValue.IsNumeric ? (int?)itemValue.ToInt32() : null, OwnerRating = ownerValue.IsNumeric ? (int?)ownerValue.ToInt32() : null,
                        Review = x.GetValue("review", "").ToString(), CreatedAt = createdValue.IsValidDateTime ? createdValue.ToUniversalTime().ToLocalTime() : DateTime.MinValue
                    };
                }).ToList()
            });
        }

        [HttpGet, VerifiedStudent]
        public ActionResult RequestToRent(string id)
        {
            var item = MarketplaceService.GetItem(id);
            if (item == null) return HttpNotFound();
            ObjectId currentUserId;
            if (ObjectId.TryParse(User.Identity.Name, out currentUserId) && item.OwnerId == currentUserId)
            {
                TempData["Error"] = "You cannot rent or request your own listing.";
                return RedirectToAction("ItemDetails", new { id = id });
            }
            var details = MarketplaceService.ToDetails(item, MongoDatabase.Users.Find(x => x.UserId == item.OwnerId).FirstOrDefault());
            var snapMap = BookingService.GetActiveBookingSnapshots(new[] { item.ItemId });
            var snap = snapMap.ContainsKey(item.ItemId) ? snapMap[item.ItemId] : new BookingService.ItemAvailabilitySnapshot();
            details.IsCurrentlyRented = string.Equals(item.AvailabilityStatus, "RENTED", StringComparison.OrdinalIgnoreCase) || snap.IsCurrentlyRented;
            details.AvailableAfterLabel = snap.AvailableAfterLabel;
            details.BookedWindows = snap.BookedWindows;
            return View(details);
        }

        [HttpGet]
        public ActionResult UnavailableHandoverSlots(string id, string date, int duration = 2)
        {
            ObjectId itemId;
            DateTime selectedDate;
            if (!ObjectId.TryParse(id, out itemId) || !DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out selectedDate))
                return new HttpStatusCodeResult(400);
            if (MarketplaceService.GetItem(id) == null) return HttpNotFound();
            try
            {
                return Json(new
                {
                    handoverSlots = BookingService.GetHandoverSlots(itemId),
                    unavailableSlots = BookingService.GetUnavailableHandoverSlots(itemId, selectedDate, duration)
                }, JsonRequestBehavior.AllowGet);
            }
            catch (BookingException ex) { return new HttpStatusCodeResult(400, ex.Message); }
        }

        [HttpPost, ValidateAntiForgeryToken, VerifiedStudent]
        public ActionResult RequestToRent(string id, string handoverDate, string handoverTime, int duration, string notes)
        {
            ObjectId renterId;
            if (!ObjectId.TryParse(User.Identity.Name, out renterId)) return new HttpStatusCodeResult(401);
            var targetItem = MarketplaceService.GetItem(id);
            if (targetItem != null && targetItem.OwnerId == renterId)
            {
                const string selfRentMsg = "You cannot rent or request your own listing.";
                if (Request.IsAjaxRequest())
                {
                    Response.StatusCode = 403;
                    return Json(new { ok = false, message = selfRentMsg });
                }
                TempData["Error"] = selfRentMsg;
                return RedirectToAction("ItemDetails", new { id = id });
            }
            DateTime selectedDate;
            if (!DateTime.TryParseExact(handoverDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out selectedDate))
            {
                ModelState.AddModelError("handoverDate", "Choose a valid handover date.");
                var invalidDateItem = MarketplaceService.GetItem(id);
                if (invalidDateItem == null) return HttpNotFound();
                return View(MarketplaceService.ToDetails(invalidDateItem, MongoDatabase.Users.Find(x => x.UserId == invalidDateItem.OwnerId).FirstOrDefault()));
            }
            try
            {
                var booking = BookingService.Submit(renterId, id, selectedDate, handoverTime, duration, notes);
                return RedirectToAction("RequestSubmitted", new { id = booking["bookingId"].AsObjectId.ToString() });
            }
            catch (BookingException ex)
            {
                Response.StatusCode = ex.StatusCode;
                if (Request.IsAjaxRequest())
                {
                    return Json(new { ok = false, message = ex.Message });
                }
                ModelState.AddModelError("", ex.Message);
                TempData["BookingError"] = ex.Message;
                var item = MarketplaceService.GetItem(id);
                if (item == null) return HttpNotFound();
                var errDetails = MarketplaceService.ToDetails(item, MongoDatabase.Users.Find(x => x.UserId == item.OwnerId).FirstOrDefault());
                var errSnapMap = BookingService.GetActiveBookingSnapshots(new[] { item.ItemId });
                var errSnap = errSnapMap.ContainsKey(item.ItemId) ? errSnapMap[item.ItemId] : new BookingService.ItemAvailabilitySnapshot();
                errDetails.IsCurrentlyRented = string.Equals(item.AvailabilityStatus, "RENTED", StringComparison.OrdinalIgnoreCase) || errSnap.IsCurrentlyRented;
                errDetails.AvailableAfterLabel = errSnap.AvailableAfterLabel;
                errDetails.BookedWindows = errSnap.BookedWindows;
                return View(errDetails);
            }
            catch (MongoException)
            {
                return new HttpStatusCodeResult(503, "The rental request could not be saved. Please try again.");
            }
        }

        [HttpGet, Authorize]
        public ActionResult RequestSubmitted(string id)
        {
            ObjectId renterId;
            if (!ObjectId.TryParse(User.Identity.Name, out renterId)) return new HttpStatusCodeResult(401);
            var booking = BookingService.GetForParticipant(id, renterId);
            if (booking == null || !booking.GetValue("borrowerId", BsonNull.Value).IsObjectId || booking["borrowerId"].AsObjectId != renterId) return HttpNotFound();
            ObjectId itemId;
            if (!ObjectId.TryParse(booking.GetValue("itemId", "").ToString(), out itemId)) return HttpNotFound();
            var item = MarketplaceService.GetItem(itemId.ToString());
            if (item == null) return HttpNotFound();
            ViewBag.BookingId = booking.GetValue("requestId", booking["bookingId"].ToString()).ToString();
            ViewBag.HandoverDate = booking.GetValue("handoverDate", booking.GetValue("startDate", BsonDateTime.Create(DateTime.UtcNow))).ToUniversalTime().ToLocalTime();
            ViewBag.HandoverTime = booking.GetValue("handoverTime", "").ToString();
            ViewBag.Duration = booking.GetValue("durationHours", 1).ToInt32();
            var feeValue = booking.GetValue("estimatedFee", booking.GetValue("rentalFee", booking.GetValue("totalFee", BsonInt32.Create(0))));
            ViewBag.Total = feeValue.IsNumeric ? feeValue.ToDecimal() : 0m;
            ViewBag.Status = booking.GetValue("status", "PENDING").ToString();
            return View(MarketplaceService.ToDetails(item, MongoDatabase.Users.Find(x => x.UserId == item.OwnerId).FirstOrDefault()));
        }

        [HttpPost, ValidateAntiForgeryToken, VerifiedStudent]
        public ActionResult RequestRental(string id)
        {
            var item = MarketplaceService.GetItem(id);
            if (item == null) return HttpNotFound();
            ObjectId currentUserId;
            if (ObjectId.TryParse(User.Identity.Name, out currentUserId) && item.OwnerId == currentUserId)
            {
                const string selfRentMsg = "You cannot rent or request your own listing.";
                if (Request.IsAjaxRequest())
                {
                    Response.StatusCode = 403;
                    return Json(new { ok = false, message = selfRentMsg });
                }
                TempData["Error"] = selfRentMsg;
                return RedirectToAction("ItemDetails", new { id = id });
            }
            if (!string.Equals(item.AvailabilityStatus, "AVAILABLE", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(item.AvailabilityStatus, "RENTED", StringComparison.OrdinalIgnoreCase))
                return RedirectToAction("ItemDetails", new { id = id });
            return RedirectToAction("RequestToRent", new { id = id });
        }

        private static string ToConditionLabel(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "Good";
            var normalized = value.Replace("_", " ").Replace("-", " ").Trim().ToLowerInvariant();
            if (normalized == "like new" || normalized == "likenew") return "Like New";
            if (normalized == "heavy use" || normalized == "heavyuse") return "Heavy Use";
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(normalized);
        }
    }
}

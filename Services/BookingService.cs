using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Models;

namespace UniShare.Services
{
    /// <summary>Booking persistence and state transitions for the MongoDB-backed MVC app.</summary>
    public static class BookingService
    {
        private static bool IsPermittedDuration(int durationHours)
        {
            return durationHours == -3 || (durationHours >= 1 && durationHours <= 24);
        }
        private static readonly string[] NonBlockingStatuses = { "CANCELLED", "CANCELED", "DECLINED", "EXPIRED", "REJECTED", "COMPLETED", "COMPLETE", "NO_SHOW" };
        private static readonly string[] AcceptedStatuses = { "ACCEPTED", "APPROVED", "ACTIVE", "ONGOING", "OVERDUE", "RETURN_REQUESTED", "RETURN PENDING", "RETURNED", "DISPUTED" };
        private static readonly string[] CandidateHandoverSlots = Enumerable.Range(9, 16)
            .Select(hour => new DateTime(2000, 1, 1).AddHours(hour).ToString("hh:mm tt", CultureInfo.InvariantCulture)).ToArray();

        public static BsonDocument Submit(ObjectId renterId, string itemId, DateTime handoverDate, string handoverTime, int durationHours, string notes)
        {
            ExpirePending();
            if (!ObjectId.TryParse(itemId, out var parsedItemId)) throw new BookingException("The selected item is invalid.");
            if (!IsPermittedDuration(durationHours))
                throw new BookingException("Choose a valid rental duration between 1 and 24 hours.", 400);
            if (!DateTime.TryParseExact(handoverTime, new[] { "hh:mm tt", "h:mm tt" }, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var time)) throw new BookingException("Choose a valid handover time.");
            var start = DateTime.SpecifyKind(handoverDate.Date.Add(time.TimeOfDay), DateTimeKind.Local);
            if (start <= DateTime.Now) throw new BookingException("The handover schedule must be in the future.");

            if (AdminAccountabilityService.IsUserRestricted(renterId))
                throw new BookingException("Your account currently has an active restriction and cannot submit rental requests.");
            var renter = MongoDatabase.Users.Find(x => x.UserId == renterId).FirstOrDefault();
            if (renter == null || !string.Equals((renter.Status ?? "").Trim(), "ACTIVE", StringComparison.OrdinalIgnoreCase))
                throw new BookingException("Your account is not active and cannot submit rental requests.");

            var rawItem = MongoDatabase.Items.Find(x => x.ItemId == parsedItemId).FirstOrDefault();
            if (rawItem != null && rawItem.OwnerId == renterId)
                throw new BookingException("You cannot rent or request your own listing.");
            if (rawItem != null && !MarketplaceService.IsOwnerActive(rawItem.OwnerId))
                throw new BookingException("This item is not available for rental because the owner's account is not active.");

            var item = MarketplaceService.GetItem(itemId);
            if (item == null || item.OwnerId == renterId || !string.Equals(item.ApprovalStatus, "APPROVED", StringComparison.OrdinalIgnoreCase) ||
                (!string.Equals(item.AvailabilityStatus, "AVAILABLE", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(item.AvailabilityStatus, "RENTED", StringComparison.OrdinalIgnoreCase)) ||
                !MarketplaceService.IsOwnerActive(item.OwnerId))
                throw new BookingException("This item is not available for rental.");
            if (!GetHandoverSlots(item).Any(x => string.Equals(x, handoverTime.Trim(), StringComparison.OrdinalIgnoreCase)))
                throw new BookingException("Choose one of the handover times in the owner's schedule.");
            var unitHours = RentalPricing.GetDurationUnitHours(item.RentalDetails);
            if (unitHours >= 1 && (durationHours == -3 || durationHours < unitHours || durationHours % unitHours != 0))
                throw new BookingException(
                    string.Format(CultureInfo.InvariantCulture, "Rental duration must be at least {0} hour{1} and in multiples of {0} hour{1}.", unitHours, unitHours == 1 ? "" : "s"),
                    400);
            var end = RentalPricing.AddDuration(start, durationHours);
            var rateAmount = RentalPricing.GetRateAmount(item.RentalDetails);
            if (!IsWithinListingSchedule(item, start, end))
                throw new BookingException("Choose a day and handover time within the owner's availability schedule.");
            if (rateAmount <= 0m) throw new BookingException("The owner has not configured a valid rental rate.");
            EnsureLockIndex();
            var lockToken = ObjectId.GenerateNewId();
            AcquireItemLock(item.ItemId, lockToken);
            try
            {
            var conflictEnd = GetConflictingBookingEndTime(item.ItemId, start, end);
            if (conflictEnd.HasValue)
            {
                var afterText = conflictEnd.Value.ToLocalTime().ToString("MMM d, h:mm tt", CultureInfo.InvariantCulture);
                throw new BookingException("This item is already booked during your selected schedule. Available after " + afterText + ".", 409);
            }
            var now = DateTime.UtcNow;
            var bookingId = ObjectId.GenerateNewId();
            var fee = (double)RentalPricing.CalculateRentalFee(rateAmount, unitHours, durationHours);
            var pricePerDay = item.RentalDetails != null ? item.RentalDetails.PricePerDay : 0d;
            var pickupLocation = new BsonDocument
            {
                { "campus", item.Location != null ? (item.Location.Campus ?? "") : "" },
                { "building", item.Location != null ? (item.Location.Building ?? "") : "" },
                { "room", item.Location != null && !string.IsNullOrWhiteSpace(item.Location.Room) ? (BsonValue)item.Location.Room : BsonNull.Value }
            };
            var doc = new BsonDocument {
                { "bookingId", bookingId }, { "requestId", "REQ-" + now.ToString("yyyyMMdd") + "-" + ObjectId.GenerateNewId().ToString().Substring(18).ToUpperInvariant() },
                { "itemId", item.ItemId }, { "borrowerId", renterId }, { "ownerId", item.OwnerId }, { "startDate", start }, { "endDate", end },
                { "handoverDate", start }, { "handoverTime", handoverTime }, { "durationHours", durationHours }, { "duration", durationHours == -3 ? "3 mins" : durationHours + " hours" },
                { "quantity", 1 }, { "pricePerDay", pricePerDay }, { "rateAmount", (double)rateAmount }, { "durationUnitHours", unitHours }, { "replacementValue", item.RentalDetails == null ? 0m : item.RentalDetails.ReplacementValue }, { "totalAmount", fee }, { "estimatedFee", fee },
                { "paymentMethod", "CASH" }, { "status", "PENDING" }, { "lateGraceMinutes", 0 }, { "lateGraceSeconds", RentalPricing.DefaultGraceSeconds },
                { "pickupLocation", pickupLocation }, { "purpose", (notes ?? "").Trim() },
                { "createdAt", now }, { "updatedAt", now }, { "expiresAt", now.AddHours(24) }, { "notes", (notes ?? "").Trim() }, { "itemName", item.Name }
            };
            var payment = new BsonDocument {
                { "paymentId", ObjectId.GenerateNewId() }, { "bookingId", bookingId }, { "payerId", renterId },
                { "ownerId", item.OwnerId }, { "amount", doc["estimatedFee"] }, { "paymentMethod", "CASH" },
                { "status", "UNPAID" }, { "createdAt", now }, { "updatedAt", now }
            };

            // Persist the ledger row first so a payment save failure cannot leave a
            // booking with no corresponding payment. If the booking write fails,
            // remove the staged payment when the database confirms no booking exists.
            try { MongoDatabase.Payments.InsertOne(payment); }
            catch
            {
                try { MongoDatabase.Payments.DeleteOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId)); }
                catch { /* Preserve the original write failure; no booking was created. */ }
                throw;
            }

            try { MongoDatabase.Bookings.InsertOne(doc); }
            catch (MongoException ex)
            {
                BsonDocument persisted = null;
                try { persisted = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId)).FirstOrDefault(); }
                catch { /* Keep the payment row if the booking write outcome is unknown. */ }
                if (persisted != null) return persisted;
                if (ex is MongoWriteException || ex is MongoCommandException)
                {
                    try { MongoDatabase.Payments.DeleteOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId)); }
                    catch { /* A payment without a booking is safer than a booking without its payment. */ }
                }
                throw;
            }
            AdminAccountabilityService.LogActivity(
                renterId,
                "BOOKING_SUBMITTED",
                "BOOKING",
                bookingId,
                new BsonDocument
                {
                    { "requestId", doc["requestId"] },
                    { "itemId", item.ItemId },
                    { "itemName", item.Name ?? "" },
                    { "ownerId", item.OwnerId },
                    { "durationHours", durationHours },
                    { "estimatedFee", doc["estimatedFee"] }
                });
            return doc;
            }
            finally
            {
                try { MongoDatabase.BookingLocks.DeleteOne(Builders<BsonDocument>.Filter.Eq("itemId", item.ItemId) & Builders<BsonDocument>.Filter.Eq("token", lockToken)); }
                catch (MongoException) { /* The lock has a TTL; cleanup failure must not mask the saved booking/payment pair. */ }
            }
        }

        public static void ExpirePending()
        {
            var now = DateTime.UtcNow;
            var expiredFilter = Builders<BsonDocument>.Filter.In("status", new[] { "PENDING", "REQUESTED" }) &
                (Builders<BsonDocument>.Filter.Lte("expiresAt", now) | Builders<BsonDocument>.Filter.Lte("createdAt", now.AddHours(-24)));
            var expiredIds = MongoDatabase.Bookings.Find(expiredFilter).Project(x => x["bookingId"]).ToList();
            if (expiredIds.Count == 0) return;
            MongoDatabase.Bookings.UpdateMany(expiredFilter,
                Builders<BsonDocument>.Update.Set("status", "EXPIRED").Set("expiredAt", now).Set("updatedAt", now));
            MongoDatabase.Payments.UpdateMany(Builders<BsonDocument>.Filter.In("bookingId", expiredIds) & Builders<BsonDocument>.Filter.In("status", new[] { "UNPAID", "PENDING" }),
                Builders<BsonDocument>.Update.Set("voidedAt", now).Set("voidReason", "BOOKING_EXPIRED").Set("updatedAt", now));
        }

        public static List<string> GetUnavailableHandoverSlots(ObjectId itemId, DateTime date, int durationHours)
        {
            if (!IsPermittedDuration(durationHours)) throw new BookingException("Choose a valid rental duration between 1 and 24 hours.", 400);
            ExpirePending();
            var bookings = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("itemId", itemId)).ToList();
            var item = MongoDatabase.Items.Find(x => x.ItemId == itemId).FirstOrDefault();
            var ownerActive = item != null && MarketplaceService.IsOwnerActive(item.OwnerId);
            var unavailable = new List<string>();
            foreach (var slot in GetHandoverSlots(item))
            {
                if (!DateTime.TryParseExact(slot, new[] { "hh:mm tt", "h:mm tt" }, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var time)) continue;
                var start = DateTime.SpecifyKind(date.Date.Add(time.TimeOfDay), DateTimeKind.Local);
                var end = RentalPricing.AddDuration(start, durationHours);
                if (start <= DateTime.Now || item == null || !ownerActive ||
                    !string.Equals(item.ApprovalStatus, "APPROVED", StringComparison.OrdinalIgnoreCase) ||
                    (!string.Equals(item.AvailabilityStatus, "AVAILABLE", StringComparison.OrdinalIgnoreCase) &&
                     !string.Equals(item.AvailabilityStatus, "RENTED", StringComparison.OrdinalIgnoreCase)) ||
                    !IsWithinListingSchedule(item, start, end) ||
                    bookings.Any(x => BlocksAvailability(x, DateTime.UtcNow) && Overlaps(x, start, end))) unavailable.Add(slot);
            }
            return unavailable;
        }

        public static List<string> GetHandoverSlots(ObjectId itemId)
        {
            var item = MongoDatabase.Items.Find(x => x.ItemId == itemId).FirstOrDefault();
            return GetHandoverSlots(item);
        }

        private static List<string> GetHandoverSlots(ItemDocument item)
        {
            if (item == null || String.IsNullOrWhiteSpace(item.LatestReturnTime) ||
                !DateTime.TryParseExact(item.LatestReturnTime, new[] { "HH:mm", "H:mm", "hh:mm tt", "h:mm tt" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var latest))
                return CandidateHandoverSlots.Take(12).ToList();

            var earliestMinutes = 9 * 60;
            if (!String.IsNullOrWhiteSpace(item.EarliestHandoverTime) &&
                TryParseScheduleTime(item.EarliestHandoverTime, out var earliestTime))
            {
                earliestMinutes = (int)earliestTime.TotalMinutes;
            }

            var latestMinutes = latest.TimeOfDay == TimeSpan.Zero ? 24 * 60 : (int)latest.TimeOfDay.TotalMinutes;
            if (latestMinutes < earliestMinutes) return new List<string>();

            var result = new List<string>();
            for (var minutes = earliestMinutes; minutes <= latestMinutes; minutes += 60)
            {
                result.Add(minutes == 24 * 60
                    ? "12:00 AM"
                    : DateTime.Today.AddMinutes(minutes).ToString("hh:mm tt", CultureInfo.InvariantCulture));
            }
            return result;
        }

        public static List<BsonDocument> ForRenter(ObjectId id) { ExpirePending(); return MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("borrowerId", id)).SortByDescending(x => x["createdAt"]).ToList(); }
        public static List<BsonDocument> ForOwner(ObjectId id) { ExpirePending(); return MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("ownerId", id)).SortByDescending(x => x["createdAt"]).ToList(); }
        public static BsonDocument GetForParticipant(string id, ObjectId userId)
        {
            ExpirePending();
            FilterDefinition<BsonDocument> idFilter;
            if (ObjectId.TryParse(id, out var oid))
            {
                var handover = MongoDatabase.Handovers.Find(Builders<BsonDocument>.Filter.Eq("handoverId", oid)).FirstOrDefault();
                var resolvedId = handover != null && handover.GetValue("bookingId", BsonNull.Value).IsObjectId
                    ? handover["bookingId"].AsObjectId
                    : oid;
                idFilter = Builders<BsonDocument>.Filter.Eq("bookingId", resolvedId);
            }
            else
            {
                idFilter = Builders<BsonDocument>.Filter.Eq("requestId", id);
            }

            var participantFilter = Builders<BsonDocument>.Filter.Eq("ownerId", userId) |
                                    Builders<BsonDocument>.Filter.Eq("borrowerId", userId) |
                                    Builders<BsonDocument>.Filter.Eq("renterId", userId) |
                                    Builders<BsonDocument>.Filter.Eq("borrowerId", userId.ToString()) |
                                    Builders<BsonDocument>.Filter.Eq("renterId", userId.ToString());
            return MongoDatabase.Bookings.Find(idFilter & participantFilter).FirstOrDefault();
        }

        public static bool Decide(ObjectId bookingId, ObjectId ownerId, bool accept, string reason, string notes)
        {
            EnsureLockIndex();
            var lockId = ObjectId.GenerateNewId();
            var now = DateTime.UtcNow;
            BsonDocument booking = null;
            var ownerFilter = Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) & Builders<BsonDocument>.Filter.Eq("ownerId", ownerId) & Builders<BsonDocument>.Filter.In("status", new[] { "PENDING", "REQUESTED" });
            booking = MongoDatabase.Bookings.Find(ownerFilter).FirstOrDefault();
            if (booking == null) return false;
            var borrowerId = booking.GetValue("borrowerId", BsonNull.Value);
            if ((borrowerId.IsObjectId && borrowerId.AsObjectId == ownerId) ||
                (borrowerId.IsString && string.Equals(borrowerId.AsString, ownerId.ToString(), StringComparison.OrdinalIgnoreCase))) return false;
            if (!accept && string.IsNullOrWhiteSpace(reason)) return false;
            if (IsExpired(booking, now)) { ExpirePending(); return false; }
            var itemId = booking.GetValue("itemId", BsonNull.Value);
            if (!itemId.IsObjectId) return false;
            var ownedItem = MongoDatabase.Items.Find(x => x.ItemId == itemId.AsObjectId && x.OwnerId == ownerId).FirstOrDefault();
            if (ownedItem == null) return false;
            try { AcquireItemLock(itemId.AsObjectId, lockId); }
            catch (BookingException) { return false; }
            try
            {
                booking = MongoDatabase.Bookings.Find(ownerFilter).FirstOrDefault();
                if (booking == null || IsExpired(booking, DateTime.UtcNow)) { ExpirePending(); return false; }
                var start = Date(booking, "startDate", Date(booking, "handoverDate", DateTime.MinValue));
                var end = Date(booking, "endDate", RentalPricing.AddDuration(start, Number(booking, "durationHours", 1)));
                if (accept && (start <= DateTime.UtcNow || !IsPermittedDuration(Number(booking, "durationHours", 0)) ||
                    !IsWithinListingSchedule(ownedItem, start, end))) return false;
                if (accept && HasAcceptedConflict(itemId.AsObjectId, start, end, bookingId)) return false;
                var decisionAt = DateTime.UtcNow;
                var update = accept
                    ? Builders<BsonDocument>.Update
                        .Set("status", "ACCEPTED")
                        .Set("acceptedAt", decisionAt)
                        .Set("handoverConfirmed", false)
                        .Set("ownerHandoverConfirmed", false)
                        .Set("borrowerHandoverConfirmed", false)
                        .Set("updatedAt", decisionAt)
                    : Builders<BsonDocument>.Update
                        .Set("status", "DECLINED")
                        .Set("declinedAt", decisionAt)
                        .Set("declineReason", (reason ?? "").Trim())
                        .Set("declineNotes", (notes ?? "").Trim())
                        .Set("updatedAt", decisionAt);
                var changed = MongoDatabase.Bookings.UpdateOne(ownerFilter, update).ModifiedCount == 1;
                if (changed && !accept)
                    MongoDatabase.Payments.UpdateMany(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) & Builders<BsonDocument>.Filter.In("status", new[] { "UNPAID", "PENDING" }),
                        Builders<BsonDocument>.Update.Set("voidedAt", now).Set("voidReason", "BOOKING_DECLINED").Set("updatedAt", now));
                if (changed && accept)
                {
                    ObjectId borrowerObjectId = ObjectId.Empty;
                    if (borrowerId.IsObjectId) borrowerObjectId = borrowerId.AsObjectId;
                    else if (borrowerId.IsString) ObjectId.TryParse(borrowerId.AsString, out borrowerObjectId);

                    MongoDatabase.EnsureIndex(MongoDatabase.Handovers, new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("bookingId"), new CreateIndexOptions { Unique = true, Name = "bookingIdUnique" }));
                    MongoDatabase.Handovers.UpdateOne(
                        Builders<BsonDocument>.Filter.Eq("bookingId", bookingId),
                        Builders<BsonDocument>.Update
                            .SetOnInsert("handoverId", ObjectId.GenerateNewId())
                            .SetOnInsert("bookingId", bookingId)
                            .SetOnInsert("ownerId", ownerId)
                            .SetOnInsert("borrowerId", borrowerObjectId != ObjectId.Empty ? (BsonValue)borrowerObjectId : borrowerId)
                            .SetOnInsert("handoverType", "PICKUP")
                            .SetOnInsert("scheduledAt", booking.GetValue("handoverDate", booking.GetValue("startDate", BsonNull.Value)))
                            .SetOnInsert("ownerConfirmed", false)
                            .SetOnInsert("borrowerConfirmed", false)
                            .SetOnInsert("status", "PENDING")
                            .SetOnInsert("createdAt", decisionAt)
                            .Set("updatedAt", decisionAt),
                        new UpdateOptions { IsUpsert = true });

                    if (borrowerObjectId != ObjectId.Empty)
                    {
                        var requestCode = booking.GetValue("requestId", booking.GetValue("transactionId", BsonNull.Value)).ToString();
                        ChatroomService.EnsureAcceptedBookingConversation(
                            bookingId,
                            ownerId,
                            borrowerObjectId,
                            itemId.AsObjectId,
                            ownedItem.Name,
                            requestCode);
                    }
                }
                if (changed)
                    AdminAccountabilityService.LogActivity(ownerId, accept ? "BOOKING_ACCEPTED" : "BOOKING_DECLINED", "BOOKING", bookingId,
                        new BsonDocument { { "reason", (reason ?? "").Trim() }, { "notes", (notes ?? "").Trim() } });
                return changed;
            }
            finally { MongoDatabase.BookingLocks.DeleteOne(Builders<BsonDocument>.Filter.Eq("itemId", itemId) & Builders<BsonDocument>.Filter.Eq("token", lockId)); }
        }

        public static bool Cancel(ObjectId bookingId, ObjectId renterId)
        {
            return CancelWithReason(bookingId, renterId, null);
        }

        public static bool CancelWithReason(ObjectId bookingId, ObjectId renterId, string reason)
        {
            var borrowerFilter = Builders<BsonDocument>.Filter.Eq("borrowerId", renterId) |
                                 Builders<BsonDocument>.Filter.Eq("renterId", renterId) |
                                 Builders<BsonDocument>.Filter.Eq("borrowerId", renterId.ToString()) |
                                 Builders<BsonDocument>.Filter.Eq("renterId", renterId.ToString());
            var filter = Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) &
                         borrowerFilter &
                         Builders<BsonDocument>.Filter.In("status", new[] { "PENDING", "REQUESTED" });
            var booking = MongoDatabase.Bookings.Find(filter).FirstOrDefault();
            if (booking == null) return false;

            var now = DateTime.UtcNow;
            var trimmedReason = (reason ?? "").Trim();
            if (trimmedReason.Length > 300) trimmedReason = trimmedReason.Substring(0, 300);

            var update = Builders<BsonDocument>.Update
                .Set("status", "CANCELLED")
                .Set("cancelledAt", now)
                .Set("updatedAt", now);
            if (!string.IsNullOrWhiteSpace(trimmedReason))
            {
                update = update.Set("cancellationReason", trimmedReason);
            }

            var cancelled = MongoDatabase.Bookings.UpdateOne(filter, update).ModifiedCount == 1;
            if (cancelled)
            {
                MongoDatabase.Rentals.UpdateMany(
                    Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) & Builders<BsonDocument>.Filter.In("status", new[] { "PENDING", "REQUESTED" }),
                    update);
                MongoDatabase.Payments.UpdateMany(
                    Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) & Builders<BsonDocument>.Filter.In("status", new[] { "UNPAID", "PENDING" }),
                    Builders<BsonDocument>.Update.Set("voidedAt", now).Set("voidReason", "BOOKING_CANCELLED").Set("updatedAt", now));
                AdminAccountabilityService.LogActivity(renterId, "BOOKING_CANCELLED", "BOOKING", bookingId, new BsonDocument { { "reason", trimmedReason } });

                var ownerValue = booking.GetValue("ownerId", BsonNull.Value);
                ObjectId ownerId = ObjectId.Empty;
                if (ownerValue.IsObjectId) ownerId = ownerValue.AsObjectId;
                else if (ownerValue.IsString) ObjectId.TryParse(ownerValue.AsString, out ownerId);
                if (ownerId != ObjectId.Empty)
                {
                    var itemName = booking.GetValue("itemName", "your item").ToString();
                    var msg = "A borrower cancelled their pending rental request for \"" + itemName + "\". The time slot is now available again.";
                    NotificationService.Create(ownerId, "BOOKING_CANCELLED", "Rental Request Cancelled", msg, "/MyRentals");
                }
            }
            return cancelled;
        }

        public static bool CancelAcceptedByOwner(ObjectId bookingId, ObjectId ownerId)
        {
            var now = DateTime.UtcNow;
            var filter = Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) &
                Builders<BsonDocument>.Filter.Eq("ownerId", ownerId) &
                Builders<BsonDocument>.Filter.In("status", new[] { "ACCEPTED", "APPROVED" }) &
                Builders<BsonDocument>.Filter.Ne("ownerHandoverConfirmed", true) &
                Builders<BsonDocument>.Filter.Ne("borrowerHandoverConfirmed", true) &
                Builders<BsonDocument>.Filter.Ne("handoverConfirmed", true);
            var update = Builders<BsonDocument>.Update.Set("status", "CANCELLED")
                .Set("cancelledAt", now).Set("cancelledBy", ownerId).Set("cancelReason", "OWNER_CANCELLED_BEFORE_HANDOVER")
                .Set("updatedAt", now);
            if (MongoDatabase.Bookings.UpdateOne(filter, update).ModifiedCount != 1) return false;

            MongoDatabase.Payments.UpdateMany(
                Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) &
                Builders<BsonDocument>.Filter.In("status", new[] { "UNPAID", "PENDING" }),
                Builders<BsonDocument>.Update.Set("voidedAt", now).Set("voidReason", "BOOKING_CANCELLED_BY_OWNER").Set("updatedAt", now));
            MongoDatabase.Rentals.UpdateMany(
                Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) &
                Builders<BsonDocument>.Filter.In("status", new[] { "ACCEPTED", "APPROVED" }), update);
            MongoDatabase.Handovers.UpdateOne(
                Builders<BsonDocument>.Filter.Eq("bookingId", bookingId),
                Builders<BsonDocument>.Update.Set("status", "CANCELLED").Set("updatedAt", now));
            AdminAccountabilityService.LogActivity(ownerId, "BOOKING_CANCELLED_BY_OWNER", "BOOKING", bookingId, new BsonDocument());
            return true;
        }

        public class ItemAvailabilitySnapshot
        {
            public bool IsCurrentlyRented { get; set; }
            public string AvailableAfterLabel { get; set; }
            public List<BookedWindowViewModel> BookedWindows { get; set; } = new List<BookedWindowViewModel>();
        }

        public static Dictionary<ObjectId, ItemAvailabilitySnapshot> GetActiveBookingSnapshots(IEnumerable<ObjectId> itemIds)
        {
            var ids = (itemIds ?? Enumerable.Empty<ObjectId>()).Where(x => x != ObjectId.Empty).Distinct().ToList();
            var result = ids.ToDictionary(x => x, _ => new ItemAvailabilitySnapshot());
            if (ids.Count == 0) return result;

            var itemFilter = Builders<BsonDocument>.Filter.In("itemId", ids);
            var statusFilter = Builders<BsonDocument>.Filter.In("status", AcceptedStatuses);
            var docs = MongoDatabase.Bookings.Find(itemFilter & statusFilter).ToList();
            var now = DateTime.UtcNow;

            foreach (var doc in docs)
            {
                var itemVal = doc.GetValue("itemId", BsonNull.Value);
                if (!itemVal.IsObjectId || !result.ContainsKey(itemVal.AsObjectId)) continue;
                var snap = result[itemVal.AsObjectId];

                var startUtc = Date(doc, "startDate", Date(doc, "handoverDate", DateTime.MinValue));
                var endUtc = Date(doc, "endDate", RentalPricing.AddDuration(startUtc, Number(doc, "durationHours", 1)));
                if (startUtc == DateTime.MinValue) continue;

                var rawStatus = doc.GetValue("status", "").ToString().Trim().ToUpperInvariant();
                var startLocal = startUtc.ToLocalTime();
                var endLocal = endUtc.ToLocalTime();

                snap.BookedWindows.Add(new BookedWindowViewModel
                {
                    StartDateTime = startLocal.ToString("o"),
                    EndDateTime = endLocal.ToString("o"),
                    StartLabel = startLocal.ToString("MMM d, h:mm tt", CultureInfo.InvariantCulture),
                    EndLabel = endLocal.ToString("MMM d, h:mm tt", CultureInfo.InvariantCulture),
                    StatusLabel = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(rawStatus.Replace('_', ' ').ToLowerInvariant())
                });

                var isOngoingNow = (startUtc <= now && endUtc >= now) ||
                                   rawStatus == "ONGOING" || rawStatus == "ACTIVE" || rawStatus == "OVERDUE" ||
                                   rawStatus == "RETURN_REQUESTED" || rawStatus == "RETURN PENDING" ||
                                   rawStatus == "RETURNED" || rawStatus == "DISPUTED";
                if (isOngoingNow)
                {
                    snap.IsCurrentlyRented = true;
                    var endText = endLocal.ToString("MMM d, h:mm tt", CultureInfo.InvariantCulture);
                    if (string.IsNullOrWhiteSpace(snap.AvailableAfterLabel))
                    {
                        snap.AvailableAfterLabel = endText;
                    }
                }
            }

            return result;
        }

        private static DateTime? GetConflictingBookingEndTime(ObjectId itemId, DateTime start, DateTime end, ObjectId? except = null)
        {
            var f = (Builders<BsonDocument>.Filter.Eq("itemId", itemId) | Builders<BsonDocument>.Filter.Eq("itemId", itemId.ToString())) &
                    Builders<BsonDocument>.Filter.In("status", AcceptedStatuses);
            if (except.HasValue) f &= Builders<BsonDocument>.Filter.Ne("bookingId", except.Value);
            var conflicts = MongoDatabase.Bookings.Find(f).ToList()
                .Where(x => Overlaps(x, start, end))
                .Select(x =>
                {
                    var s = Date(x, "startDate", Date(x, "handoverDate", DateTime.MinValue));
                    return Date(x, "endDate", RentalPricing.AddDuration(s, Number(x, "durationHours", 1)));
                })
                .OrderByDescending(d => d)
                .ToList();
            return conflicts.Count > 0 ? (DateTime?)conflicts[0] : null;
        }

        private static bool HasAcceptedConflict(ObjectId itemId, DateTime start, DateTime end, ObjectId? except = null)
        {
            return GetConflictingBookingEndTime(itemId, start, end, except).HasValue;
        }
        private static bool BlocksAvailability(BsonDocument booking, DateTime now)
        {
            var status = booking.GetValue("status", "").ToString().Trim().ToUpperInvariant();
            return AcceptedStatuses.Contains(status);
        }
        private static bool Overlaps(BsonDocument booking, DateTime start, DateTime end)
        {
            var otherStart = Date(booking, "startDate", Date(booking, "handoverDate", DateTime.MinValue)).ToLocalTime();
            var otherEnd = Date(booking, "endDate", RentalPricing.AddDuration(otherStart, Number(booking, "durationHours", 1))).ToLocalTime();
            var localStart = start.Kind == DateTimeKind.Utc ? start.ToLocalTime() : start;
            var localEnd = end.Kind == DateTimeKind.Utc ? end.ToLocalTime() : end;
            return otherStart < localEnd && otherEnd > localStart;
        }
        private static bool IsWithinListingSchedule(ItemDocument item, DateTime start, DateTime end)
        {
            start = ToLocalTime(start);
            end = ToLocalTime(end);
            if (end <= start) return false;

            var hasEarliest = !String.IsNullOrWhiteSpace(item.EarliestHandoverTime);
            TimeSpan earliest = TimeSpan.Zero;
            if (hasEarliest && !TryParseScheduleTime(item.EarliestHandoverTime, out earliest)) return false;

            var hasLatest = !String.IsNullOrWhiteSpace(item.LatestReturnTime);
            TimeSpan latest = TimeSpan.Zero;
            if (hasLatest && !TryParseScheduleTime(item.LatestReturnTime, out latest)) return false;

            var isMidnightCutoffSameDay = hasLatest && latest == TimeSpan.Zero && end == start.Date.AddDays(1);
            var isSameDay = end.Date == start.Date || isMidnightCutoffSameDay;

            var availableDays = item.AvailableDays ?? new List<string>();
            if (availableDays.Count > 0 && !IsAvailableDay(availableDays, start.DayOfWeek)) return false;
            if (!isSameDay && availableDays.Count > 0 && !IsAvailableDay(availableDays, end.DayOfWeek)) return false;

            if (hasEarliest && start.TimeOfDay != TimeSpan.Zero && start.TimeOfDay < earliest) return false;

            if (isSameDay)
            {
                if (hasLatest)
                {
                    var latestReturn = latest == TimeSpan.Zero ? start.Date.AddDays(1) : start.Date.Add(latest);
                    if (end > latestReturn) return false;
                }
            }
            else
            {
                if (hasEarliest && end.TimeOfDay < earliest) return false;
                if (hasLatest && latest != TimeSpan.Zero && end.TimeOfDay > latest) return false;
            }

            return true;
        }
        private static bool IsAvailableDay(IEnumerable<string> availableDays, DayOfWeek day)
        {
            var shortDay = day.ToString().Substring(0, 3);
            return availableDays.Any(x => !string.IsNullOrWhiteSpace(x) &&
                (string.Equals(x.Trim(), day.ToString(), StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(x.Trim(), shortDay, StringComparison.OrdinalIgnoreCase)));
        }
        private static bool TryParseScheduleTime(string value, out TimeSpan time)
        {
            if (DateTime.TryParseExact(value.Trim(), new[] { "HH:mm", "H:mm", "hh:mm tt", "h:mm tt" }, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed))
            {
                time = parsed.TimeOfDay;
                return true;
            }
            time = TimeSpan.Zero;
            return false;
        }
        private static DateTime ToLocalTime(DateTime value)
        {
            if (value.Kind == DateTimeKind.Utc) return value.ToLocalTime();
            return value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Local) : value;
        }
        private static bool IsExpired(BsonDocument d, DateTime now) { return Date(d, "expiresAt", Date(d, "createdAt", now).AddHours(24)) <= now; }
        private static DateTime Date(BsonDocument d, string key, DateTime fallback) { var v = d.GetValue(key, BsonNull.Value); return v.IsValidDateTime ? v.ToUniversalTime() : fallback; }
        private static int Number(BsonDocument d, string key, int fallback) { var v = d.GetValue(key, BsonNull.Value); return v.IsNumeric ? v.ToInt32() : fallback; }
        private static void EnsureLockIndex()
        {
            MongoDatabase.EnsureIndex(MongoDatabase.BookingLocks, new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("expiresAt"), new CreateIndexOptions { ExpireAfter = TimeSpan.Zero }));
            MongoDatabase.EnsureIndex(MongoDatabase.BookingLocks, new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("itemId"), new CreateIndexOptions { Unique = true, Name = "itemId_unique" }));
        }
        private static void AcquireItemLock(ObjectId itemId, ObjectId token)
        {
            var now = DateTime.UtcNow;
            MongoDatabase.BookingLocks.DeleteOne(Builders<BsonDocument>.Filter.Eq("itemId", itemId) & Builders<BsonDocument>.Filter.Lte("expiresAt", now));
            try { MongoDatabase.BookingLocks.InsertOne(new BsonDocument { { "bookingLockId", ObjectId.GenerateNewId() }, { "itemId", itemId }, { "token", token }, { "expiresAt", now.AddSeconds(30) } }); }
            catch (MongoWriteException) { throw new BookingException("Another request is updating this item schedule. Please try again.", 409); }
        }
    }

    public class BookingException : Exception
    {
        public int StatusCode { get; }
        public BookingException(string message, int statusCode = 400) : base(message)
        {
            StatusCode = statusCode;
        }
    }
}

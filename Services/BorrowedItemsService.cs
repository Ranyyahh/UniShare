using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Models;

namespace UniShare.Services
{
    /// <summary>Database-backed borrower workflows. Booking and rental documents remain in their existing collections.</summary>
    public static class BorrowedItemsService
    {
        private static readonly string[] DisplayableStatuses = { "ACCEPTED", "APPROVED", "ACTIVE", "ONGOING", "OVERDUE", "RETURN_REQUESTED", "RETURN PENDING", "COMPLETED", "COMPLETE", "RETURNED", "DISPUTED", "CANCELLED", "CANCELED", "DECLINED", "REJECTED", "EXPIRED" };
        private static readonly string[] AwaitingHandover = { "ACCEPTED", "APPROVED" };
        private static readonly Lazy<bool> LifecycleIndexesReady = new Lazy<bool>(() =>
        {
            MongoDatabase.EnsureIndex(MongoDatabase.Handovers, new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("bookingId"), new CreateIndexOptions { Unique = true, Name = "bookingIdUnique" }));
            MongoDatabase.EnsureIndex(MongoDatabase.Returns, new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("bookingId"), new CreateIndexOptions { Unique = true, Name = "bookingIdUnique" }));
            MongoDatabase.EnsureIndex(MongoDatabase.ConditionRecords, new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("bookingId").Ascending("phase").Ascending("createdAt")));
            EnsureBidirectionalRatingIndex();
            return true;
        });

        private static void EnsureBidirectionalRatingIndex()
        {
            try
            {
                var indexes = MongoDatabase.Ratings.Indexes.List().ToList();
                foreach (var idx in indexes)
                {
                    var keyDoc = idx.GetValue("key", BsonNull.Value) as BsonDocument;
                    var isUnique = idx.GetValue("unique", false).ToBoolean();
                    var idxName = idx.GetValue("name", "").ToString();
                    if (isUnique && keyDoc != null && keyDoc.ElementCount == 1 && keyDoc.Contains("bookingId") && !string.IsNullOrWhiteSpace(idxName))
                    {
                        MongoDatabase.Ratings.Indexes.DropOne(idxName);
                    }
                }
            }
            catch
            {
                // Keep startup/review flow resilient if index inspection is unavailable.
            }

            MongoDatabase.EnsureIndex(
                MongoDatabase.Ratings,
                new CreateIndexModel<BsonDocument>(
                    Builders<BsonDocument>.IndexKeys.Ascending("bookingId").Ascending("reviewerRole"),
                    new CreateIndexOptions { Unique = true, Name = "bookingIdReviewerRoleUnique" }));
        }

        public static List<BorrowedItem> GetForBorrower(ObjectId borrowerId)
        {
            BookingService.ExpirePending();
            RefreshOverdue(borrowerId);
            var borrowerFilter = Builders<BsonDocument>.Filter.Eq("borrowerId", borrowerId) |
                                 Builders<BsonDocument>.Filter.Eq("renterId", borrowerId) |
                                 Builders<BsonDocument>.Filter.Eq("borrowerId", borrowerId.ToString()) |
                                 Builders<BsonDocument>.Filter.Eq("renterId", borrowerId.ToString());
            var bookings = MongoDatabase.Bookings.Find(borrowerFilter).ToList()
                .Where(IsDisplayable).ToList();
            var bookingIds = new HashSet<string>(bookings.Select(x => x.GetValue("bookingId", BsonNull.Value).ToString()), StringComparer.OrdinalIgnoreCase);
            var rentals = MongoDatabase.Rentals.Find(borrowerFilter).ToList()
                .Where(IsDisplayable)
                .Where(x => !bookingIds.Contains(x.GetValue("bookingId", BsonNull.Value).ToString()))
                .ToList();
            return bookings.Select(x => Map(x, borrowerId, true))
             .Concat(rentals.Select(x => Map(x, borrowerId, false)))
             .OrderByDescending(x => x.RequestedOn ?? x.Start).ToList();
        }

        public static BorrowedItem GetDetails(ObjectId borrowerId, string recordId)
        {
            RefreshOverdue(borrowerId);
            ObjectId id;
            if (!ObjectId.TryParse(recordId, out id)) return null;
            var booking = FindOwned(MongoDatabase.Bookings, "bookingId", id, borrowerId);
            if (booking != null) return Map(booking, borrowerId, true);
            var rental = FindOwned(MongoDatabase.Rentals, "rentalId", id, borrowerId);
            return rental == null ? null : Map(rental, borrowerId, false);
        }

        public static bool IsValidHandoverCondition(string condition)
        {
            var normalized = NormalizeConditionGrade(condition);
            return new[] { "LIKE_NEW", "GOOD", "FAIR", "HEAVY_USE", "DAMAGED" }.Contains(normalized);
        }

        public static bool HasRecordedHandoverCondition(string recordId, ObjectId actorId)
        {
            ObjectId id;
            if (!TryResolveRecordObjectId(recordId, out id)) return false;
            var filter = Builders<BsonDocument>.Filter.Eq("bookingId", id) &
                         Builders<BsonDocument>.Filter.Eq("recordedBy", actorId) &
                         Builders<BsonDocument>.Filter.Eq("phase", "HANDOVER");
            return MongoDatabase.ConditionRecords.Find(filter).Limit(1).Any();
        }

        public static bool ConfirmHandover(ObjectId borrowerId, string recordId, string condition = null)
        {
            EnsureLifecycleIndexes();
            BsonDocument doc; bool isBooking;
            if (!TryFind(borrowerId, recordId, out doc, out isBooking)) return false;
            var status = Status(doc);
            var canConfirmLegacyPending = status == "PENDING" && (doc.Contains("approvedAt") || doc.Contains("acceptedAt"));
            if (!AwaitingHandover.Contains(status) && status != "ACTIVE" && !canConfirmLegacyPending) return false;
            var borrowerAlreadyConfirmed = doc.GetValue("borrowerHandoverConfirmed", doc.GetValue("handoverConfirmed", false)).ToBoolean();
            var idField = isBooking ? "bookingId" : "rentalId";
            var now = DateTime.UtcNow;
            var normalizedCond = IsValidHandoverCondition(condition) ? NormalizeConditionGrade(condition) : "";
            if (borrowerAlreadyConfirmed)
            {
                SaveHandover(doc, borrowerId, "BORROWER", now, normalizedCond);
                ActivateIfBothConfirmed(doc.GetValue(idField, BsonNull.Value), isBooking);
                return true;
            }
            var update = Builders<BsonDocument>.Update.Set("borrowerHandoverConfirmed", true).Set("borrowerHandoverConfirmedAt", now).Set("updatedAt", now);
            if (!string.IsNullOrEmpty(normalizedCond))
            {
                update = update.Set("borrowerHandoverCondition", normalizedCond);
            }
            var collection = isBooking ? MongoDatabase.Bookings : MongoDatabase.Rentals;
            var borrowerFilter = Builders<BsonDocument>.Filter.Eq("borrowerId", borrowerId) |
                Builders<BsonDocument>.Filter.Eq("renterId", borrowerId) |
                Builders<BsonDocument>.Filter.Eq("borrowerId", borrowerId.ToString()) |
                Builders<BsonDocument>.Filter.Eq("renterId", borrowerId.ToString());
            var notYetConfirmed = Builders<BsonDocument>.Filter.Ne("borrowerHandoverConfirmed", true);
            var changed = collection.UpdateOne(Builders<BsonDocument>.Filter.Eq(idField, doc[idField]) & borrowerFilter &
                Builders<BsonDocument>.Filter.Eq("status", doc.GetValue("status", "")) & notYetConfirmed, update).ModifiedCount == 1;
            if (!changed) return false;
            UpdateLinkedRental(doc, borrowerId, update);
            SaveHandover(doc, borrowerId, "BORROWER", now, normalizedCond);
            AdminAccountabilityService.LogActivity(borrowerId, "HANDOVER_CONFIRMED", "BOOKING", ReadBookingId(doc), new BsonDocument { { "party", "BORROWER" } });
            ActivateIfBothConfirmed(doc.GetValue(idField, BsonNull.Value), isBooking);
            return true;
        }

        public static bool ConfirmHandoverByOwner(ObjectId ownerId, string recordId, string condition = null)
        {
            EnsureLifecycleIndexes();
            ObjectId id;
            if (!TryResolveRecordObjectId(recordId, out id)) return false;
            var ownerFilter = Builders<BsonDocument>.Filter.Eq("ownerId", ownerId);
            var allowedStatuses = new[] { "ACCEPTED", "APPROVED", "ONGOING", "ACTIVE" };
            var allowed = Builders<BsonDocument>.Filter.In("status", allowedStatuses);
            var doc = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", id) & ownerFilter).FirstOrDefault();
            var isBooking = doc != null;
            if (doc == null) doc = MongoDatabase.Rentals.Find(Builders<BsonDocument>.Filter.Eq("rentalId", id) & ownerFilter).FirstOrDefault();
            if (doc == null) return false;
            var now = DateTime.UtcNow;
            var idField = isBooking ? "bookingId" : "rentalId";
            var normalizedCond = IsValidHandoverCondition(condition) ? NormalizeConditionGrade(condition) : "";
            if (doc.GetValue("ownerHandoverConfirmed", BsonBoolean.False) == BsonBoolean.True)
            {
                SaveHandover(doc, ownerId, "OWNER", now, normalizedCond);
                ActivateIfBothConfirmed(doc.GetValue(idField, BsonNull.Value), isBooking);
                return true;
            }
            if (!allowedStatuses.Contains(Status(doc))) return false;

            var update = Builders<BsonDocument>.Update.Set("ownerHandoverConfirmed", true).Set("ownerHandoverConfirmedAt", now).Set("updatedAt", now);
            if (!string.IsNullOrEmpty(normalizedCond))
            {
                update = update.Set("ownerHandoverCondition", normalizedCond);
            }
            var collection = isBooking ? MongoDatabase.Bookings : MongoDatabase.Rentals;
            var ownerNotConfirmed = Builders<BsonDocument>.Filter.Ne("ownerHandoverConfirmed", true);
            var result = collection.UpdateOne(Builders<BsonDocument>.Filter.Eq(idField, id) & ownerFilter & allowed & ownerNotConfirmed, update);
            if (result.ModifiedCount != 1)
            {
                var latest = collection.Find(Builders<BsonDocument>.Filter.Eq(idField, id) & ownerFilter).FirstOrDefault();
                return latest != null && latest.GetValue("ownerHandoverConfirmed", BsonBoolean.False) == BsonBoolean.True;
            }
            UpdateLinkedRental(doc, ownerId, update);
            SaveHandover(doc, ownerId, "OWNER", now, normalizedCond);
            AdminAccountabilityService.LogActivity(ownerId, "HANDOVER_CONFIRMED", "BOOKING", ReadBookingId(doc), new BsonDocument { { "party", "OWNER" } });
            ActivateIfBothConfirmed(doc.GetValue(idField, BsonNull.Value), isBooking);
            return true;
        }

        private static void ActivateIfBothConfirmed(BsonValue id, bool isBooking)
        {
            if (!id.IsObjectId) return;
            var collection = isBooking ? MongoDatabase.Bookings : MongoDatabase.Rentals;
            var idField = isBooking ? "bookingId" : "rentalId";
            var doc = collection.Find(Builders<BsonDocument>.Filter.Eq(idField, id)).FirstOrDefault();
            if (doc == null || !doc.GetValue("borrowerHandoverConfirmed", doc.GetValue("handoverConfirmed", false)).ToBoolean() ||
                !doc.GetValue("ownerHandoverConfirmed", false).ToBoolean()) return;

            var now = DateTime.UtcNow;
            var existingHandoverAt = ReadDate(doc, "handoverAt");
            var actualHandoverAt = existingHandoverAt ?? now;
            var eligible = Builders<BsonDocument>.Filter.Eq(idField, id) &
                Builders<BsonDocument>.Filter.In("status", new[] { "ACCEPTED", "APPROVED", "PENDING", "ACTIVE" }) &
                Builders<BsonDocument>.Filter.Eq("borrowerHandoverConfirmed", true) &
                Builders<BsonDocument>.Filter.Eq("ownerHandoverConfirmed", true);
            var actualHours = ReadHours(doc);
            var endAt = RentalPricing.AddDuration(actualHandoverAt, actualHours);
            var update = Builders<BsonDocument>.Update.Set("status", "ONGOING").Set("handoverConfirmed", true)
                .Set("handoverConfirmedAt", actualHandoverAt).Set("handoverAt", actualHandoverAt)
                .Set("expectedReturnAt", endAt)
                .Set("startDate", actualHandoverAt).Set("endDate", endAt).Set("updatedAt", now);
            if (collection.UpdateOne(eligible, update).ModifiedCount != 1) return;

            var itemValue = doc.GetValue("itemId", BsonNull.Value);
            if (itemValue.IsObjectId)
                MongoDatabase.Items.UpdateOne(x => x.ItemId == itemValue.AsObjectId,
                    Builders<ItemDocument>.Update.Set(x => x.AvailabilityStatus, "RENTED").Set(x => x.UpdatedAt, now));

            var bookingId = doc.GetValue("bookingId", BsonNull.Value);
            if (bookingId.IsObjectId)
                MongoDatabase.Handovers.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId),
                    Builders<BsonDocument>.Update.SetOnInsert("handoverId", ObjectId.GenerateNewId()).SetOnInsert("bookingId", bookingId)
                        .SetOnInsert("ownerId", doc.GetValue("ownerId", BsonNull.Value)).SetOnInsert("borrowerId", doc.GetValue("borrowerId", BsonNull.Value))
                        .SetOnInsert("handoverType", "PICKUP")
                        .SetOnInsert("scheduledAt", doc.GetValue("handoverDate", doc.GetValue("startDate", BsonNull.Value)))
                        .Set("status", "COMPLETED").Set("ownerConfirmed", true).Set("borrowerConfirmed", true)
                        .Set("actualHandoverAt", now).Set("updatedAt", now).SetOnInsert("createdAt", now),
                    new UpdateOptions { IsUpsert = true });

            if (bookingId.IsObjectId)
            {
                if (isBooking)
                {
                    MongoDatabase.Rentals.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) &
                        Builders<BsonDocument>.Filter.Eq("borrowerHandoverConfirmed", true) &
                        Builders<BsonDocument>.Filter.Eq("ownerHandoverConfirmed", true), update);
                }
                else
                {
                    MongoDatabase.Bookings.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) &
                        Builders<BsonDocument>.Filter.Eq("borrowerHandoverConfirmed", true) &
                        Builders<BsonDocument>.Filter.Eq("ownerHandoverConfirmed", true), update);
                }
            }
        }

        public static bool RequestReturn(ObjectId borrowerId, string recordId)
        {
            string error;
            return RequestReturnWithError(borrowerId, recordId, out error);
        }

        public static bool RequestReturnWithError(ObjectId borrowerId, string recordId, out string error)
        {
            EnsureLifecycleIndexes();
            error = null;
            BsonDocument doc; bool isBooking;
            if (!TryFind(borrowerId, recordId, out doc, out isBooking) || (Status(doc) != "ONGOING" && Status(doc) != "OVERDUE") || !doc.GetValue("handoverConfirmed", false).ToBoolean())
            {
                error = "This rental cannot be returned from its current status.";
                return false;
            }
            var overdueInfo = PaymentFeeService.GetOverdueSettlementInfo(doc, DateTime.UtcNow);
            if (overdueInfo.Amount > 0m && !overdueInfo.Confirmed)
            {
                error = "Overdue late fee of ₱" + overdueInfo.Amount.ToString("N2", CultureInfo.InvariantCulture) + " must be paid and confirmed by the lender before returning this item.";
                return false;
            }
            var now = DateTime.UtcNow;
            UpdateRecord(doc, isBooking, borrowerId, Builders<BsonDocument>.Update.Set("status", "RETURN_REQUESTED").Set("returnRequestedAt", now).Set("updatedAt", now));
            UpdateLinkedRental(doc, borrowerId, Builders<BsonDocument>.Update.Set("status", "RETURN_REQUESTED").Set("returnRequestedAt", now).Set("updatedAt", now));
            var bookingId = doc.GetValue("bookingId", BsonNull.Value);
            if (bookingId.IsObjectId)
                MongoDatabase.Returns.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId),
                    Builders<BsonDocument>.Update.SetOnInsert("returnId", ObjectId.GenerateNewId()).SetOnInsert("bookingId", bookingId)
                        .SetOnInsert("rentalId", isBooking ? BsonNull.Value : doc.GetValue("rentalId", BsonNull.Value))
                        .SetOnInsert("returnedBy", borrowerId).SetOnInsert("borrowerId", borrowerId)
                        .Set("status", "RETURN_REQUESTED").Set("requestedAt", now).Set("updatedAt", now)
                        .SetOnInsert("createdAt", now), new UpdateOptions { IsUpsert = true });
            AdminAccountabilityService.LogActivity(borrowerId, "RETURN_REQUESTED", "BOOKING", ReadBookingId(doc), new BsonDocument());
            return true;
        }

        public static bool ConfirmReturnByOwner(ObjectId ownerId, string recordId)
        {
            EnsureLifecycleIndexes();
            ObjectId id;
            if (!TryResolveRecordObjectId(recordId, out id)) return false;
            var doc = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", id) & Builders<BsonDocument>.Filter.Eq("ownerId", ownerId) & Builders<BsonDocument>.Filter.In("status", new[] { "RETURN_REQUESTED", "RETURN PENDING" })).FirstOrDefault();
            var isBooking = doc != null;
            if (doc == null) doc = MongoDatabase.Rentals.Find(Builders<BsonDocument>.Filter.Eq("rentalId", id) & Builders<BsonDocument>.Filter.Eq("ownerId", ownerId) & Builders<BsonDocument>.Filter.In("status", new[] { "RETURN_REQUESTED", "RETURN PENDING" })).FirstOrDefault();
            if (doc == null) return false;
            if (!PaymentFeeService.HasConfirmedPayment(doc)) return false;
            var now = DateTime.UtcNow;
            var update = Builders<BsonDocument>.Update.Set("status", "COMPLETED").Set("returnedAt", now).Set("completedAt", now).Set("updatedAt", now);
            var idField = isBooking ? "bookingId" : "rentalId";
            var filter = Builders<BsonDocument>.Filter.Eq(idField, doc[idField]) & Builders<BsonDocument>.Filter.Eq("ownerId", ownerId) & Builders<BsonDocument>.Filter.Eq("status", doc["status"]);
            var result = isBooking ? MongoDatabase.Bookings.UpdateOne(filter, update) : MongoDatabase.Rentals.UpdateOne(filter, update);
            if (result.ModifiedCount != 1) return false;
            UpdateLinkedRental(doc, ownerId, update);
            PaymentFeeService.AssessLateFee(doc, now);
            var bookingId = doc.GetValue("bookingId", BsonNull.Value);
            if (bookingId.IsObjectId)
                MongoDatabase.Returns.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId),
                    Builders<BsonDocument>.Update.SetOnInsert("returnId", ObjectId.GenerateNewId()).SetOnInsert("bookingId", bookingId)
                        .Set("status", "COMPLETED").Set("confirmedBy", ownerId).Set("confirmedAt", now)
                        .Set("returnedAt", now).Set("updatedAt", now).SetOnInsert("createdAt", now), new UpdateOptions { IsUpsert = true });
            var itemValue = doc.GetValue("itemId", BsonNull.Value);
            if (itemValue.IsObjectId && Status(doc) != "DISPUTED")
                MongoDatabase.Items.UpdateOne(x => x.ItemId == itemValue.AsObjectId && x.AvailabilityStatus == "RENTED",
                    Builders<ItemDocument>.Update.Set(x => x.AvailabilityStatus, "AVAILABLE").Set(x => x.UpdatedAt, now));
            ChatroomService.PostRentalCompletedSystemMessage(doc);
            AdminAccountabilityService.LogActivity(ownerId, "RETURN_CONFIRMED", "BOOKING", ReadBookingId(doc), new BsonDocument());
            return true;
        }

        public static bool RecordCondition(ObjectId actorId, string recordId, string phase, string condition, string notes, IList<string> photos)
        {
            EnsureLifecycleIndexes();
            ObjectId id;
            phase = (phase ?? "").Trim().ToUpperInvariant();
            condition = NormalizeConditionGrade(condition);
            if (!TryResolveRecordObjectId(recordId, out id) || (phase != "HANDOVER" && phase != "RETURN") ||
                !new[] { "LIKE_NEW", "GOOD", "FAIR", "HEAVY_USE", "DAMAGED" }.Contains(condition) ||
                (notes ?? "").Length > 1000 || photos == null || photos.Count > 5) return false;
            var booking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", id)).FirstOrDefault();
            if (booking == null) return false;
            var ownerValue = booking.GetValue("ownerId", BsonNull.Value);
            var borrowerValue = booking.GetValue("borrowerId", BsonNull.Value);
            var isOwner = ownerValue.IsObjectId && ownerValue.AsObjectId == actorId;
            var isBorrower = borrowerValue.IsObjectId && borrowerValue.AsObjectId == actorId;
            if (!isOwner && !isBorrower) return false;
            var status = Status(booking);
            if (phase == "HANDOVER" && status != "ACCEPTED" && status != "ONGOING" && status != "ACTIVE") return false;
            if (phase == "RETURN" && status != "RETURN_REQUESTED" && status != "RETURN PENDING" && status != "COMPLETED" &&
                !(isBorrower && (status == "ONGOING" || status == "OVERDUE"))) return false;
            if (photos.Any(x => !IsSavedConditionPhoto(x))) return false;
            var now = DateTime.UtcNow;
            MongoDatabase.ConditionRecords.InsertOne(new BsonDocument {
                { "conditionRecordId", ObjectId.GenerateNewId() }, { "bookingId", id }, { "itemId", booking.GetValue("itemId", BsonNull.Value) },
                { "recordedBy", actorId }, { "participantRole", isOwner ? "OWNER" : "BORROWER" }, { "phase", phase },
                { "condition", condition }, { "photos", new BsonArray(photos.Select(x => (BsonValue)x)) },
                { "notes", (notes ?? "").Trim() }, { "createdAt", now }
            });
            if (phase == "RETURN")
            {
                var rolePrefix = isOwner ? "owner" : "borrower";
                if (isOwner)
                {
                    MongoDatabase.Bookings.UpdateOne(
                        Builders<BsonDocument>.Filter.Eq("bookingId", id) & Builders<BsonDocument>.Filter.Eq("ownerId", actorId) &
                        Builders<BsonDocument>.Filter.In("status", new[] { "RETURN_REQUESTED", "RETURN PENDING", "COMPLETED" }),
                        Builders<BsonDocument>.Update.Set("ownerReturnConditionConfirmed", true)
                            .Set("ownerReturnCondition", condition).Set("ownerReturnConditionNotes", (notes ?? "").Trim())
                            .Set("ownerReturnConditionAt", now).Set("updatedAt", now));
                }
                MongoDatabase.Returns.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", id),
                    Builders<BsonDocument>.Update.SetOnInsert("returnId", ObjectId.GenerateNewId()).SetOnInsert("bookingId", id)
                        .SetOnInsert("returnedBy", borrowerValue).SetOnInsert("borrowerId", borrowerValue).SetOnInsert("createdAt", now)
                        .Set(rolePrefix + "ConditionAfter", condition).Set(rolePrefix + "ConditionPhotos", new BsonArray(photos.Select(x => (BsonValue)x)))
                        .Set(rolePrefix + "ConditionNotes", (notes ?? "").Trim()).Set(rolePrefix + "ConditionAt", now)
                        .Set(isOwner ? "ownerConditionConfirmed" : "borrowerConditionConfirmed", true)
                        .Set("conditionAfter", condition).Set("conditionPhotos", new BsonArray(photos.Select(x => (BsonValue)x)))
                        .Set("conditionNotes", (notes ?? "").Trim()).Set("conditionRecordedAt", now).Set("updatedAt", now), new UpdateOptions { IsUpsert = true });
            }
            else
            {
                var rolePrefix = isOwner ? "owner" : "borrower";
                MongoDatabase.Handovers.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", id),
                    Builders<BsonDocument>.Update.SetOnInsert("handoverId", ObjectId.GenerateNewId()).SetOnInsert("bookingId", id)
                        .SetOnInsert("ownerId", ownerValue).SetOnInsert("borrowerId", borrowerValue)
                        .SetOnInsert("handoverType", "PICKUP").SetOnInsert("createdAt", now)
                        .Set(rolePrefix + "ConditionBefore", condition).Set(rolePrefix + "ConditionPhotos", new BsonArray(photos.Select(x => (BsonValue)x)))
                        .Set(rolePrefix + "ConditionNotes", (notes ?? "").Trim()).Set(rolePrefix + "ConditionAt", now)
                        .Set("conditionBefore", condition).Set("conditionPhotos", new BsonArray(photos.Select(x => (BsonValue)x)))
                        .Set("conditionNotes", (notes ?? "").Trim()).Set("updatedAt", now), new UpdateOptions { IsUpsert = true });
            }
            return true;
        }

        private static string NormalizeConditionGrade(string condition)
        {
            var value = (condition ?? "").Trim().ToUpperInvariant().Replace(' ', '_').Replace('-', '_');
            if (value == "LIKE_NEW" || value == "EXCELLENT") return "LIKE_NEW";
            if (value == "GOOD") return "GOOD";
            if (value == "FAIR") return "FAIR";
            if (value == "HEAVY_USE" || value == "POOR") return "HEAVY_USE";
            return value == "DAMAGED" ? "DAMAGED" : "";
        }

        private static void SaveHandover(BsonDocument booking, ObjectId actorId, string role, DateTime at, string condition = null)
        {
            var bookingId = booking.GetValue("bookingId", BsonNull.Value);
            if (!bookingId.IsObjectId) return;
            var confirmedField = role == "OWNER" ? "ownerConfirmed" : "borrowerConfirmed";
            var borrowerValue = booking.GetValue("borrowerId", booking.GetValue("renterId", BsonNull.Value));
            var update = Builders<BsonDocument>.Update.SetOnInsert("handoverId", ObjectId.GenerateNewId()).SetOnInsert("bookingId", bookingId)
                    .SetOnInsert("ownerId", booking.GetValue("ownerId", BsonNull.Value)).SetOnInsert("borrowerId", borrowerValue)
                    .SetOnInsert("handoverType", "PICKUP").SetOnInsert("status", "PENDING")
                    .SetOnInsert("scheduledAt", booking.GetValue("handoverDate", booking.GetValue("startDate", BsonNull.Value)))
                    .Set(confirmedField, true).Set(role == "OWNER" ? "ownerConfirmedAt" : "borrowerConfirmedAt", at)
                    .Set("updatedAt", at).SetOnInsert("createdAt", at);
            if (!string.IsNullOrEmpty(condition))
            {
                update = update.Set(role == "OWNER" ? "ownerCondition" : "borrowerCondition", condition);
            }
            MongoDatabase.Handovers.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId), update, new UpdateOptions { IsUpsert = true });
        }

        private static bool TryResolveRecordObjectId(string recordId, out ObjectId id)
        {
            if (!ObjectId.TryParse(recordId, out id)) return false;
            var handover = MongoDatabase.Handovers.Find(Builders<BsonDocument>.Filter.Eq("handoverId", id)).FirstOrDefault();
            if (handover != null && handover.GetValue("bookingId", BsonNull.Value).IsObjectId)
            {
                id = handover["bookingId"].AsObjectId;
                return true;
            }
            var ret = MongoDatabase.Returns.Find(Builders<BsonDocument>.Filter.Eq("returnId", id)).FirstOrDefault();
            if (ret != null && ret.GetValue("bookingId", BsonNull.Value).IsObjectId)
            {
                id = ret["bookingId"].AsObjectId;
                return true;
            }
            return true;
        }

        private static ObjectId? ReadBookingId(BsonDocument doc)
        {
            var value = doc.GetValue("bookingId", BsonNull.Value);
            return value.IsObjectId ? (ObjectId?)value.AsObjectId : null;
        }

        private static void EnsureLifecycleIndexes() { var initialized = LifecycleIndexesReady.Value; }

        private static bool IsSavedConditionPhoto(string photo)
        {
            if (String.IsNullOrWhiteSpace(photo) || photo.Length > 80 || photo.Contains("/") || photo.Contains("\\")) return false;
            var extension = Path.GetExtension(photo).ToLowerInvariant();
            Guid id;
            if ((extension != ".jpg" && extension != ".jpeg" && extension != ".png") ||
                !Guid.TryParseExact(Path.GetFileNameWithoutExtension(photo), "N", out id)) return false;
            var context = HttpContext.Current;
            return context != null && File.Exists(context.Server.MapPath("~/Uploads/" + photo));
        }

        public static bool SubmitDispute(ObjectId participantId, string recordId, string reason, string details, IEnumerable<string> evidenceUrls = null)
        {
            ObjectId id;
            if (!ObjectId.TryParse(recordId, out id)) return false;
            var doc = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", id)).FirstOrDefault();
            var isBooking = doc != null;
            if (doc == null) doc = MongoDatabase.Rentals.Find(Builders<BsonDocument>.Filter.Eq("rentalId", id)).FirstOrDefault();
            if (doc == null) return false;
            var ownerValue = doc.GetValue("ownerId", BsonNull.Value);
            var borrowerValue = doc.GetValue("borrowerId", doc.GetValue("renterId", BsonNull.Value));
            if (!(ownerValue.IsObjectId && ownerValue.AsObjectId == participantId) &&
                !(borrowerValue.IsObjectId && borrowerValue.AsObjectId == participantId)) return false;
            if (Status(doc) != "ONGOING" && Status(doc) != "OVERDUE" && Status(doc) != "ACCEPTED" && Status(doc) != "APPROVED" &&
                Status(doc) != "RETURN_REQUESTED" && Status(doc) != "RETURN PENDING") return false;
            if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 100 || (details ?? "").Length > 400) return false;
            var now = DateTime.UtcNow;
            var text = string.IsNullOrWhiteSpace(details) ? reason.Trim() : reason.Trim() + ": " + details.Trim();
            var update = Builders<BsonDocument>.Update.Set("status", "DISPUTED").Set("disputeReason", text)
                .Set("disputeCategory", reason.Trim()).Set("disputeDetails", (details ?? "").Trim()).Set("disputedAt", now).Set("updatedAt", now);
            var collection = isBooking ? MongoDatabase.Bookings : MongoDatabase.Rentals;
            var idField = isBooking ? "bookingId" : "rentalId";
            var participantFilter = Builders<BsonDocument>.Filter.Eq("ownerId", participantId) |
                Builders<BsonDocument>.Filter.Eq("borrowerId", participantId) | Builders<BsonDocument>.Filter.Eq("renterId", participantId);
            if (collection.UpdateOne(Builders<BsonDocument>.Filter.Eq(idField, id) & participantFilter &
                Builders<BsonDocument>.Filter.In("status", new[] { "ONGOING", "OVERDUE", "ACCEPTED", "APPROVED", "RETURN_REQUESTED", "RETURN PENDING" }), update).ModifiedCount != 1) return false;
            UpdateLinkedRental(doc, participantId, update);
            AdminAccountabilityService.RecordDispute(doc, participantId, reason.Trim(), (details ?? "").Trim(), evidenceUrls);
            return true;
        }

        public class ReviewSubmissionResult
        {
            public bool Success { get; set; }
            public int StatusCode { get; set; }
            public string Message { get; set; }
        }

        public static bool SubmitRating(ObjectId borrowerId, string recordId, int itemRating, int ownerRating, string review)
        {
            return SubmitRatingWithDetails(borrowerId, recordId, itemRating, ownerRating, review).Success;
        }

        public static ReviewSubmissionResult SubmitRatingWithDetails(ObjectId currentUserId, string recordId, int itemRating, int ownerRating, string review)
        {
            _ = LifecycleIndexesReady.Value;
            var trimmedReview = (review ?? "").Trim();
            if (itemRating < 1 || itemRating > 5 || ownerRating < 1 || ownerRating > 5 || trimmedReview.Length > 300)
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "Choose a rating from one to five stars and keep your review under 300 characters." };

            ObjectId recordObjectId;
            if (!ObjectId.TryParse(recordId, out recordObjectId))
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "Invalid booking reference." };

            var doc = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", recordObjectId)).FirstOrDefault();
            var isBooking = doc != null;
            if (doc == null)
            {
                doc = MongoDatabase.Rentals.Find(Builders<BsonDocument>.Filter.Eq("rentalId", recordObjectId)).FirstOrDefault();
                if (doc != null && doc.GetValue("bookingId", BsonNull.Value).IsObjectId)
                {
                    var linkedBooking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", doc["bookingId"].AsObjectId)).FirstOrDefault();
                    if (linkedBooking != null)
                    {
                        doc = linkedBooking;
                        isBooking = true;
                    }
                }
            }
            if (doc == null)
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "Booking not found." };

            var ownerValue = doc.GetValue("ownerId", BsonNull.Value);
            ObjectId docOwnerId = ObjectId.Empty;
            if (ownerValue.IsObjectId) docOwnerId = ownerValue.AsObjectId;
            else if (ownerValue.IsString) ObjectId.TryParse(ownerValue.AsString, out docOwnerId);

            var borrowerValue = doc.GetValue("borrowerId", doc.GetValue("renterId", BsonNull.Value));
            ObjectId docBorrowerId = ObjectId.Empty;
            if (borrowerValue.IsObjectId) docBorrowerId = borrowerValue.AsObjectId;
            else if (borrowerValue.IsString) ObjectId.TryParse(borrowerValue.AsString, out docBorrowerId);

            // Rule 2: Borrower-Only & Anti-Self-Review
            if (docOwnerId == currentUserId)
                return new ReviewSubmissionResult { Success = false, StatusCode = 403, Message = "Lenders cannot review their own rentals." };
            if (docBorrowerId != currentUserId)
                return new ReviewSubmissionResult { Success = false, StatusCode = 403, Message = "Only the borrower on this booking can submit a review." };
            if (docOwnerId == ObjectId.Empty || docOwnerId == docBorrowerId)
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "Invalid rental participant configuration." };

            // Rule 1: Completed Booking Required (strictly COMPLETED only)
            if (Status(doc) != "COMPLETED")
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "Only rentals with COMPLETED status can be reviewed." };

            var itemId = doc.GetValue("itemId", BsonNull.Value);
            if (!itemId.IsObjectId)
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "Invalid item reference on this booking." };

            var idField = isBooking ? "bookingId" : "rentalId";
            var targetDocId = doc.GetValue(idField, BsonNull.Value);
            var bookingId = doc.GetValue("bookingId", BsonNull.Value);

            // Rule 4: One Review Per Completed Rental (Borrower)
            if (doc.Contains("itemRating") || doc.Contains("ownerRating") ||
                (bookingId.IsObjectId && MongoDatabase.Ratings.Find(
                    Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) &
                    (Builders<BsonDocument>.Filter.Eq("reviewerRole", "BORROWER") |
                     Builders<BsonDocument>.Filter.Eq("reviewerId", currentUserId))).Limit(1).Any()))
            {
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "You have already submitted a review for this rental." };
            }

            var now = DateTime.UtcNow;
            var update = Builders<BsonDocument>.Update
                .Set("itemRating", itemRating)
                .Set("itemConditionRating", itemRating)
                .Set("ownerRating", ownerRating)
                .Set("review", trimmedReview)
                .Set("ratedAt", now)
                .Set("updatedAt", now);

            var collection = isBooking ? MongoDatabase.Bookings : MongoDatabase.Rentals;
            var borrowerFilter = Builders<BsonDocument>.Filter.Eq("borrowerId", currentUserId) |
                                 Builders<BsonDocument>.Filter.Eq("renterId", currentUserId) |
                                 Builders<BsonDocument>.Filter.Eq("borrowerId", currentUserId.ToString()) |
                                 Builders<BsonDocument>.Filter.Eq("renterId", currentUserId.ToString());
            var statusFilter = Builders<BsonDocument>.Filter.Eq("status", "COMPLETED");
            var unratedFilter = Builders<BsonDocument>.Filter.Exists("itemRating", false) &
                                Builders<BsonDocument>.Filter.Exists("ownerRating", false);

            if (collection.UpdateOne(Builders<BsonDocument>.Filter.Eq(idField, targetDocId) & borrowerFilter & statusFilter & unratedFilter, update).ModifiedCount != 1)
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "This rental has already been reviewed or is no longer eligible." };

            // Rule 3: Server-Derived Reviewee (always derived from Booking.OwnerId)
            var rating = new BsonDocument
            {
                { "ratingId", ObjectId.GenerateNewId() },
                { "bookingId", bookingId },
                { "itemId", itemId },
                { "reviewerId", currentUserId },
                { "revieweeId", docOwnerId },
                { "reviewedUserId", docOwnerId },
                { "reviewerRole", "BORROWER" },
                { "itemConditionRating", itemRating },
                { "itemRating", itemRating },
                { "ownerRating", ownerRating },
                { "rating", ownerRating },
                { "review", trimmedReview },
                { "isReported", false },
                { "isHidden", false },
                { "createdAt", now }
            };
            MongoDatabase.Ratings.InsertOne(rating);
            UpdateLinkedRental(doc, currentUserId, update);
            AdminAccountabilityService.LogActivity(
                currentUserId,
                "REVIEW_SUBMITTED",
                "RATING",
                rating["ratingId"].AsObjectId,
                new BsonDocument
                {
                    { "bookingId", bookingId },
                    { "itemId", itemId },
                    { "reviewedUserId", docOwnerId },
                    { "itemRating", itemRating },
                    { "ownerRating", ownerRating }
                });
            var reviewedItem = MongoDatabase.Items.Find(x => x.ItemId == itemId.AsObjectId).FirstOrDefault();
            var reviewedItemName = reviewedItem != null && !string.IsNullOrWhiteSpace(reviewedItem.Name)
                ? reviewedItem.Name
                : doc.GetValue("itemName", "your item").ToString();
            NotificationService.Create(
                docOwnerId,
                "REVIEW_RECEIVED",
                "New Rental Review Received",
                "A borrower rated \"" + reviewedItemName + "\" (" + itemRating + "/5 item, " + ownerRating + "/5 communication).",
                "/BrowseItems/OwnerProfile/" + docOwnerId);
            return new ReviewSubmissionResult { Success = true, StatusCode = 200, Message = "Thanks for reviewing this rental." };
        }

        public static ReviewSubmissionResult SubmitBorrowerRatingWithDetails(ObjectId currentUserId, string recordId, int rating, string review)
        {
            _ = LifecycleIndexesReady.Value;
            var trimmedReview = (review ?? "").Trim();
            if (rating < 1 || rating > 5 || trimmedReview.Length > 300)
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "Choose a rating from one to five stars and keep your review under 300 characters." };

            ObjectId recordObjectId;
            if (!ObjectId.TryParse(recordId, out recordObjectId))
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "Invalid booking reference." };

            var doc = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", recordObjectId)).FirstOrDefault();
            var isBooking = doc != null;
            if (doc == null)
            {
                doc = MongoDatabase.Rentals.Find(Builders<BsonDocument>.Filter.Eq("rentalId", recordObjectId)).FirstOrDefault();
                if (doc != null && doc.GetValue("bookingId", BsonNull.Value).IsObjectId)
                {
                    var linkedBooking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", doc["bookingId"].AsObjectId)).FirstOrDefault();
                    if (linkedBooking != null)
                    {
                        doc = linkedBooking;
                        isBooking = true;
                    }
                }
            }
            if (doc == null)
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "Booking not found." };

            var ownerValue = doc.GetValue("ownerId", BsonNull.Value);
            ObjectId docOwnerId = ObjectId.Empty;
            if (ownerValue.IsObjectId) docOwnerId = ownerValue.AsObjectId;
            else if (ownerValue.IsString) ObjectId.TryParse(ownerValue.AsString, out docOwnerId);

            var borrowerValue = doc.GetValue("borrowerId", doc.GetValue("renterId", BsonNull.Value));
            ObjectId docBorrowerId = ObjectId.Empty;
            if (borrowerValue.IsObjectId) docBorrowerId = borrowerValue.AsObjectId;
            else if (borrowerValue.IsString) ObjectId.TryParse(borrowerValue.AsString, out docBorrowerId);

            if (docOwnerId != currentUserId)
                return new ReviewSubmissionResult { Success = false, StatusCode = 403, Message = "Only the lender on this booking can review the borrower." };
            if (docBorrowerId == ObjectId.Empty || docOwnerId == docBorrowerId)
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "Invalid rental participant configuration." };

            if (Status(doc) != "COMPLETED")
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "Only rentals with COMPLETED status can be reviewed." };

            var itemId = doc.GetValue("itemId", BsonNull.Value);
            if (!itemId.IsObjectId)
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "Invalid item reference on this booking." };

            var idField = isBooking ? "bookingId" : "rentalId";
            var targetDocId = doc.GetValue(idField, BsonNull.Value);
            var bookingId = doc.GetValue("bookingId", BsonNull.Value);

            if (doc.Contains("borrowerRating") ||
                (bookingId.IsObjectId && MongoDatabase.Ratings.Find(
                    Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) &
                    (Builders<BsonDocument>.Filter.Eq("reviewerRole", "LENDER") |
                     Builders<BsonDocument>.Filter.Eq("reviewerId", currentUserId))).Limit(1).Any()))
            {
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "You have already reviewed this borrower for this rental." };
            }

            var now = DateTime.UtcNow;
            var update = Builders<BsonDocument>.Update
                .Set("borrowerRating", rating)
                .Set("borrowerReview", trimmedReview)
                .Set("borrowerRatedAt", now)
                .Set("updatedAt", now);

            var collection = isBooking ? MongoDatabase.Bookings : MongoDatabase.Rentals;
            var ownerFilter = Builders<BsonDocument>.Filter.Eq("ownerId", currentUserId) |
                              Builders<BsonDocument>.Filter.Eq("ownerId", currentUserId.ToString());
            var statusFilter = Builders<BsonDocument>.Filter.Eq("status", "COMPLETED");
            var unratedFilter = Builders<BsonDocument>.Filter.Exists("borrowerRating", false);

            if (collection.UpdateOne(Builders<BsonDocument>.Filter.Eq(idField, targetDocId) & ownerFilter & statusFilter & unratedFilter, update).ModifiedCount != 1)
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "This borrower has already been reviewed or the rental is no longer eligible." };

            var ratingDoc = new BsonDocument
            {
                { "ratingId", ObjectId.GenerateNewId() },
                { "bookingId", bookingId },
                { "itemId", itemId },
                { "reviewerId", currentUserId },
                { "revieweeId", docBorrowerId },
                { "reviewedUserId", docBorrowerId },
                { "reviewerRole", "LENDER" },
                { "borrowerRating", rating },
                { "rating", rating },
                { "review", trimmedReview },
                { "comment", trimmedReview },
                { "isReported", false },
                { "isHidden", false },
                { "createdAt", now }
            };
            MongoDatabase.Ratings.InsertOne(ratingDoc);
            UpdateLinkedRental(doc, docBorrowerId, update);

            AdminAccountabilityService.LogActivity(
                currentUserId,
                "REVIEW_SUBMITTED",
                "RATING",
                ratingDoc["ratingId"].AsObjectId,
                new BsonDocument
                {
                    { "bookingId", bookingId },
                    { "itemId", itemId },
                    { "reviewedUserId", docBorrowerId },
                    { "reviewerRole", "LENDER" },
                    { "borrowerRating", rating }
                });

            var reviewedItem = MongoDatabase.Items.Find(x => x.ItemId == itemId.AsObjectId).FirstOrDefault();
            var reviewedItemName = reviewedItem != null && !string.IsNullOrWhiteSpace(reviewedItem.Name)
                ? reviewedItem.Name
                : doc.GetValue("itemName", "a rental").ToString();

            NotificationService.Create(
                docBorrowerId,
                "REVIEW_RECEIVED",
                "New Borrower Review Received",
                "A lender rated your rental of \"" + reviewedItemName + "\" (" + rating + "/5).",
                "/BrowseItems/OwnerProfile/" + docBorrowerId);
            return new ReviewSubmissionResult { Success = true, StatusCode = 200, Message = "Thank you for reviewing this borrower." };
        }

        public static ReviewSubmissionResult SubmitRoleBasedReview(ObjectId currentUserId, string recordId, int rating, int? itemConditionRating, string review)
        {
            ObjectId recordObjectId;
            if (!ObjectId.TryParse(recordId, out recordObjectId))
                return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "Invalid booking reference." };

            var doc = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", recordObjectId)).FirstOrDefault();
            if (doc == null)
            {
                doc = MongoDatabase.Rentals.Find(Builders<BsonDocument>.Filter.Eq("rentalId", recordObjectId)).FirstOrDefault();
                if (doc != null && doc.GetValue("bookingId", BsonNull.Value).IsObjectId)
                {
                    var linkedBooking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", doc["bookingId"].AsObjectId)).FirstOrDefault();
                    if (linkedBooking != null) doc = linkedBooking;
                }
            }
            if (doc == null)
                return new ReviewSubmissionResult { Success = false, StatusCode = 404, Message = "Booking not found." };

            var ownerValue = doc.GetValue("ownerId", BsonNull.Value);
            ObjectId docOwnerId = ObjectId.Empty;
            if (ownerValue.IsObjectId) docOwnerId = ownerValue.AsObjectId;
            else if (ownerValue.IsString) ObjectId.TryParse(ownerValue.AsString, out docOwnerId);

            var borrowerValue = doc.GetValue("borrowerId", doc.GetValue("renterId", BsonNull.Value));
            ObjectId docBorrowerId = ObjectId.Empty;
            if (borrowerValue.IsObjectId) docBorrowerId = borrowerValue.AsObjectId;
            else if (borrowerValue.IsString) ObjectId.TryParse(borrowerValue.AsString, out docBorrowerId);

            if (currentUserId == docBorrowerId && currentUserId != docOwnerId)
            {
                if (!itemConditionRating.HasValue || itemConditionRating.Value < 1 || itemConditionRating.Value > 5)
                    return new ReviewSubmissionResult { Success = false, StatusCode = 400, Message = "Please select an Item Condition Rating from 1 to 5 stars." };
                return SubmitRatingWithDetails(currentUserId, recordId, itemConditionRating.Value, rating, review);
            }
            if (currentUserId == docOwnerId && currentUserId != docBorrowerId)
            {
                return SubmitBorrowerRatingWithDetails(currentUserId, recordId, rating, review);
            }

            return new ReviewSubmissionResult { Success = false, StatusCode = 403, Message = "You are not authorized to review this rental." };
        }

        private static bool IsDisplayable(BsonDocument x)
        {
            var status = Status(x);
            return DisplayableStatuses.Contains(status) || status == "PENDING" || status == "REQUESTED";
        }
        public static void RefreshOverdue(ObjectId userId)
        {
            var users = Builders<BsonDocument>.Filter.Eq("borrowerId", userId) | Builders<BsonDocument>.Filter.Eq("renterId", userId) |
                        Builders<BsonDocument>.Filter.Eq("ownerId", userId) | Builders<BsonDocument>.Filter.Eq("borrowerId", userId.ToString()) |
                        Builders<BsonDocument>.Filter.Eq("renterId", userId.ToString()) | Builders<BsonDocument>.Filter.Eq("ownerId", userId.ToString());
            var active = users & Builders<BsonDocument>.Filter.In("status", new[] { "ONGOING", "ACTIVE" });
            var now = DateTime.UtcNow;
            foreach (var isBookingCol in new[] { true, false })
            {
                var collection = isBookingCol ? MongoDatabase.Bookings : MongoDatabase.Rentals;
                var idField = isBookingCol ? "bookingId" : "rentalId";
                foreach (var doc in collection.Find(active).ToList())
                {
                    var start = ReadDate(doc, "handoverAt") ?? ReadDate(doc, "handoverConfirmedAt");
                    var graceSeconds = RentalPricing.DefaultGraceSeconds;
                    if (!start.HasValue || RentalPricing.AddDuration(start.Value, ReadHours(doc)).AddSeconds(graceSeconds) > now) continue;
                    var modified = collection.UpdateOne(Builders<BsonDocument>.Filter.Eq(idField, doc[idField]) & Builders<BsonDocument>.Filter.Eq("status", doc.GetValue("status", "")),
                        Builders<BsonDocument>.Update.Set("status", "OVERDUE").Set("overdueAt", now).Set("updatedAt", now)).ModifiedCount == 1;
                    if (modified)
                    {
                        var bookingKey = doc.GetValue("bookingId", BsonNull.Value).ToString();
                        var itemName = doc.GetValue("itemName", "your rental item").ToString();
                        var itemValue = doc.GetValue("itemId", BsonNull.Value);
                        if (itemValue.IsObjectId)
                        {
                            var itemDoc = MongoDatabase.Items.Find(x => x.ItemId == itemValue.AsObjectId).FirstOrDefault();
                            if (itemDoc != null && !string.IsNullOrWhiteSpace(itemDoc.Name)) itemName = itemDoc.Name;
                        }

                        ObjectId borrowerId;
                        var bVal = doc.GetValue("borrowerId", doc.GetValue("renterId", BsonNull.Value));
                        if (bVal.IsObjectId) borrowerId = bVal.AsObjectId;
                        else ObjectId.TryParse(bVal.ToString(), out borrowerId);

                        ObjectId ownerId;
                        var oVal = doc.GetValue("ownerId", BsonNull.Value);
                        if (oVal.IsObjectId) ownerId = oVal.AsObjectId;
                        else ObjectId.TryParse(oVal.ToString(), out ownerId);

                        if (borrowerId != ObjectId.Empty)
                        {
                            NotificationService.Create(
                                borrowerId,
                                "RENTAL_OVERDUE",
                                "Rental Overdue",
                                "Your rental for \"" + itemName + "\" is now overdue. Please request and complete the return immediately to avoid additional late fees.",
                                "/BorrowedItems/Index",
                                "overdue:borrower:" + bookingKey);
                        }
                        if (ownerId != ObjectId.Empty)
                        {
                            NotificationService.Create(
                                ownerId,
                                "RENTAL_OVERDUE",
                                "Lending Item Overdue",
                                "The rental for \"" + itemName + "\" has passed its scheduled return time and grace period.",
                                "/MyRentals/Index",
                                "overdue:owner:" + bookingKey);
                        }
                    }
                }
            }
        }
        private static string Status(BsonDocument x) { return x.GetValue("status", "").ToString().Trim().ToUpperInvariant(); }
        private static BsonDocument FindOwned(IMongoCollection<BsonDocument> collection, string idField, ObjectId id, ObjectId borrowerId)
        {
            var filter = Builders<BsonDocument>.Filter.Eq(idField, id) &
                (Builders<BsonDocument>.Filter.Eq("borrowerId", borrowerId) | Builders<BsonDocument>.Filter.Eq("renterId", borrowerId) |
                 Builders<BsonDocument>.Filter.Eq("borrowerId", borrowerId.ToString()) | Builders<BsonDocument>.Filter.Eq("renterId", borrowerId.ToString()));
            return collection.Find(filter).FirstOrDefault();
        }
        private static bool TryFind(ObjectId borrowerId, string recordId, out BsonDocument doc, out bool isBooking)
        {
            ObjectId id;
            doc = null; isBooking = false;
            if (!TryResolveRecordObjectId(recordId, out id)) return false;
            doc = FindOwned(MongoDatabase.Bookings, "bookingId", id, borrowerId);
            if (doc != null) { isBooking = true; return true; }
            doc = FindOwned(MongoDatabase.Rentals, "rentalId", id, borrowerId);
            return doc != null;
        }
        private static void UpdateRecord(BsonDocument doc, bool isBooking, ObjectId borrowerId, UpdateDefinition<BsonDocument> update)
        {
            var collection = isBooking ? MongoDatabase.Bookings : MongoDatabase.Rentals;
            var idField = isBooking ? "bookingId" : "rentalId";
            var filter = Builders<BsonDocument>.Filter.Eq(idField, doc[idField]) &
                (Builders<BsonDocument>.Filter.Eq("borrowerId", borrowerId) | Builders<BsonDocument>.Filter.Eq("renterId", borrowerId) |
                 Builders<BsonDocument>.Filter.Eq("borrowerId", borrowerId.ToString()) | Builders<BsonDocument>.Filter.Eq("renterId", borrowerId.ToString())) &
                Builders<BsonDocument>.Filter.Eq("status", doc.GetValue("status", ""));
            if (collection.UpdateOne(filter, update).ModifiedCount != 1) throw new InvalidOperationException("The borrowing record changed. Refresh and try again.");
        }
        private static void UpdateLinkedRental(BsonDocument doc, ObjectId actingUserId, UpdateDefinition<BsonDocument> update)
        {
            var bookingId = doc.GetValue("bookingId", BsonNull.Value);
            if (!bookingId.IsObjectId) return;
            var filter = Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) &
                (Builders<BsonDocument>.Filter.Eq("borrowerId", actingUserId) | Builders<BsonDocument>.Filter.Eq("ownerId", actingUserId));
            MongoDatabase.Rentals.UpdateOne(filter, update);
        }

        private static BorrowedItem Map(BsonDocument doc, ObjectId borrowerId, bool isBooking)
        {
            var idValue = isBooking ? doc.GetValue("bookingId", BsonNull.Value) : doc.GetValue("rentalId", BsonNull.Value);

            var bookingIdValue = isBooking
            ? idValue
            : doc.GetValue("bookingId", BsonNull.Value);

            var bookingId = bookingIdValue == null || bookingIdValue.IsBsonNull
                ? ""
                : bookingIdValue.ToString();

            var itemIdValue = doc.GetValue("itemId", BsonNull.Value);
            ObjectId parsedItemId;
            var item = itemIdValue.IsObjectId ? MongoDatabase.Items.Find(x => x.ItemId == itemIdValue.AsObjectId).FirstOrDefault() :
                ObjectId.TryParse(itemIdValue.ToString(), out parsedItemId) ? MongoDatabase.Items.Find(x => x.ItemId == parsedItemId).FirstOrDefault() : null;
            var ownerValue = doc.GetValue("ownerId", item == null ? BsonNull.Value : (BsonValue)item.OwnerId);
            ObjectId parsedOwnerId = ObjectId.Empty;
            var owner = ownerValue.IsObjectId ? MongoDatabase.Users.Find(x => x.UserId == ownerValue.AsObjectId).FirstOrDefault() :
                ObjectId.TryParse(ownerValue.ToString(), out parsedOwnerId) ? MongoDatabase.Users.Find(x => x.UserId == parsedOwnerId).FirstOrDefault() : null;
            var ownerName = owner == null ? doc.GetValue("ownerName", "Lender").ToString() : (owner.FirstName + " " + owner.LastName).Trim();
            var ratingOwnerId = ownerValue.IsObjectId ? ownerValue.AsObjectId : parsedOwnerId;
            var ownerRating = !ratingOwnerId.Equals(ObjectId.Empty) ? MarketplaceService.GetOwnerRatingSummary(ratingOwnerId).Item1 : null;
            var actualHandover = ReadDate(doc, "handoverAt") ?? ReadDate(doc, "handoverConfirmedAt");
            var scheduledStart = ReadDate(doc, "handoverDate") ?? ReadDate(doc, "startDate") ?? DateTime.UtcNow;
            var start = actualHandover ?? scheduledStart;
            var docDurationHours = ReadHours(doc);
            var storedEnd = ReadDate(doc, "expectedReturnAt") ?? ReadDate(doc, "endDate") ?? ReadDate(doc, "expectedReturnDate");
            var isThreeMins = docDurationHours == -3 || (storedEnd.HasValue && Math.Abs((storedEnd.Value - start).TotalMinutes - 3d) < 0.5d);
            var hours = isThreeMins ? -3 : (docDurationHours > 0 ? docDurationHours : Math.Max(1, storedEnd.HasValue ? (int)Math.Round((storedEnd.Value - start).TotalHours) : 1));
            var end = actualHandover.HasValue
                ? (ReadDate(doc, "expectedReturnAt") ?? RentalPricing.AddDuration(actualHandover.Value, hours))
                : (storedEnd ?? RentalPricing.AddDuration(start, hours));
            var status = Status(doc);
            var borrowerHandoverConfirmed = doc.GetValue("borrowerHandoverConfirmed", doc.GetValue("handoverConfirmed", false)).ToBoolean();
            var ownerHandoverConfirmed = doc.GetValue("ownerHandoverConfirmed", false).ToBoolean();
            var handoverConfirmed = (borrowerHandoverConfirmed && ownerHandoverConfirmed) ||
                (!doc.Contains("borrowerHandoverConfirmed") && !doc.Contains("ownerHandoverConfirmed") &&
                 (doc.GetValue("handoverConfirmed", false).ToBoolean() || new[] { "ONGOING", "ACTIVE", "OVERDUE", "RETURN_REQUESTED", "RETURN PENDING", "COMPLETED", "COMPLETE", "RETURNED", "DISPUTED" }.Contains(status)));
            var legacyAcceptedPending = status == "PENDING" && (doc.Contains("approvedAt") || doc.Contains("acceptedAt"));
            var isAcceptedPendingHandover = !handoverConfirmed && (status == "ACCEPTED" || status == "APPROVED" ||
                (status == "PENDING" && (doc.Contains("approvedAt") || doc.Contains("acceptedAt"))));
            var displayStatus = handoverConfirmed && (status == "PENDING" || status == "REQUESTED" || status == "ACCEPTED" || status == "APPROVED") ? "Ongoing" :
                isAcceptedPendingHandover ? "Accepted" :
                status == "PENDING" || status == "REQUESTED" ? "Pending" :
                status == "ACTIVE" || status == "ONGOING" || status == "OVERDUE" ? "Ongoing" :
                status == "COMPLETE" || status == "COMPLETED" || status == "RETURNED" ? "Completed" :
                status == "RETURN_REQUESTED" || status == "RETURN PENDING" ? "Return Requested" :
                status == "CANCELLED" || status == "CANCELED" || status == "EXPIRED" ? "Cancelled" :
                status == "DECLINED" ? "Declined" : status == "REJECTED" ? "Rejected" : "Disputed";
            var details = item == null ? null : item.RentalDetails;
            var disputeAt = ReadDate(doc, "disputedAt");
            var returnedAt = ReadDate(doc, "returnedAt") ?? ReadDate(doc, "actualReturnAt");
            var timerStart = actualHandover ?? start;
            var dueAt = end;
            var timerSnapshot = status == "DISPUTED" ? disputeAt : status == "COMPLETED" || status == "COMPLETE" || status == "RETURNED" ? returnedAt : null;
            var lateMilliseconds = timerSnapshot.HasValue && timerSnapshot.Value > dueAt ? (double?)((timerSnapshot.Value - dueAt).TotalMilliseconds) : null;
            var pausedMilliseconds = status == "DISPUTED" && disputeAt.HasValue ? (double?)Math.Max(0, (dueAt - disputeAt.Value).TotalMilliseconds) : null;
            var price = ReadNumber(doc, "pricePerHour", details != null && details.HourlyRate > 0 ? details.HourlyRate : 0d);
            var effectiveHours = hours == -3 ? (3d / 60d) : hours;
            var fee = ReadNumber(doc, "estimatedFee", ReadNumber(doc, "rentalFee", ReadNumber(doc, "totalFee", price * effectiveHours)));
            if (price <= 0 && effectiveHours > 0) price = fee / effectiveHours;
            var docDurationUnit = doc.GetValue("durationUnitHours", BsonNull.Value);
            var durationUnitHours = docDurationUnit.IsNumeric ? docDurationUnit.ToInt32() : RentalPricing.GetDurationUnitHours(details);
            if (durationUnitHours == 0 || (durationUnitHours < 0 && durationUnitHours != -3)) durationUnitHours = 1;
            var docRateAmount = doc.GetValue("rateAmount", BsonNull.Value);
            var rateAmount = docRateAmount.IsNumeric ? docRateAmount.ToDecimal() : RentalPricing.GetRateAmount(details);
            if (rateAmount <= 0m)
            {
                var unitSpan = durationUnitHours == -3 ? (3m / 60m) : durationUnitHours;
                rateAmount = Math.Round((decimal)price * unitSpan, 2, MidpointRounding.AwayFromZero);
            }
            var borrowerName = doc.GetValue("borrowerName", "").ToString();
            var borrowerIdValue = doc.GetValue("borrowerId", doc.GetValue("renterId", BsonNull.Value));
            ObjectId parsedBorrowerId;
            if (!borrowerIdValue.IsObjectId) ObjectId.TryParse(borrowerIdValue.ToString(), out parsedBorrowerId);
            else parsedBorrowerId = borrowerIdValue.AsObjectId;
            if (string.IsNullOrWhiteSpace(borrowerName) && !parsedBorrowerId.Equals(ObjectId.Empty))
            {
                var borrower = MongoDatabase.Users.Find(x => x.UserId == parsedBorrowerId).FirstOrDefault();
                borrowerName = borrower == null ? "Student" : (borrower.FirstName + " " + borrower.LastName).Trim();
            }
            var image = MarketplaceService.GetListingImageUrls(item).FirstOrDefault();
            var location = item == null ? "" : MarketplaceService.FormatLocation(item.Location);
            var itemName = item == null ? doc.GetValue("itemName", "Item").ToString() : item.Name;
            var period = start.ToLocalTime().ToString("MMM d, h:mm tt", CultureInfo.InvariantCulture) + " – " + end.ToLocalTime().ToString("h:mm tt", CultureInfo.InvariantCulture);
            var tx = doc.GetValue("transactionId", doc.GetValue("requestId", "#UNI-" + idValue.ToString().Substring(Math.Max(0, idValue.ToString().Length - 6)).ToUpperInvariant())).ToString();
            var theme = status == "DISPUTED" ? "mint" : status == "COMPLETED" || status == "COMPLETE" ? "peach" : "indigo";
            string disputeCategory = null, disputeStatus = null, disputeSubmittedAt = null, respondentStatement = null, respondentSubmittedAt = null, disputeDetails = null;
            string reporterRole = null, reporterName = null;
            bool isDisputeReporter = false;
            var noShowReported = AdminAccountabilityService.HasOpenNoShowReport(doc);
            var disputeEvidenceUrls = new List<string>();
            var respondentEvidenceUrls = new List<string>();
            if (status == "DISPUTED" || noShowReported)
            {
                ObjectId bookingOid;
                if (ObjectId.TryParse(bookingId, out bookingOid))
                {
                    var disputeDoc = MongoDatabase.Disputes
                        .Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingOid))
                        .SortByDescending(x => x["createdAt"])
                        .FirstOrDefault();
                    if (disputeDoc != null)
                    {
                        disputeCategory = disputeDoc.GetValue("category", "").ToString();
                        disputeStatus = disputeDoc.GetValue("status", "OPEN").ToString();
                        disputeDetails = ReadStringValue(disputeDoc, "details");
                        var created = ReadDate(disputeDoc, "createdAt");
                        if (created.HasValue) disputeSubmittedAt = created.Value.ToLocalTime().ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture);
                        var repVal = disputeDoc.GetValue("reporterId", BsonNull.Value);
                        isDisputeReporter = repVal.IsObjectId && repVal.AsObjectId == borrowerId;
                        var docOwnerVal = doc.GetValue("ownerId", BsonNull.Value);
                        var repIsOwner = repVal.IsObjectId && docOwnerVal.IsObjectId && repVal.AsObjectId == docOwnerVal.AsObjectId;
                        reporterRole = repVal.IsObjectId ? (repIsOwner ? "Lender" : "Borrower") : "";
                        reporterName = repIsOwner ? ownerName : "You";
                        if (disputeDoc.GetValue("evidenceUrls", BsonNull.Value).IsBsonArray)
                        {
                            foreach (var e in disputeDoc["evidenceUrls"].AsBsonArray)
                            {
                                var u = NormalizeWebUrl(e == null || e.IsBsonNull ? "" : e.ToString());
                                if (!string.IsNullOrWhiteSpace(u)) disputeEvidenceUrls.Add(u);
                            }
                        }
                        foreach (var key in new[] { "respondentStatement", "counterStatement", "respondentReply", "response" })
                        {
                            if (disputeDoc.Contains(key) && disputeDoc[key].IsString && !string.IsNullOrWhiteSpace(disputeDoc[key].AsString))
                            {
                                respondentStatement = disputeDoc[key].AsString;
                                break;
                            }
                        }
                        var respAt = ReadDate(disputeDoc, "respondentSubmittedAt");
                        if (respAt.HasValue) respondentSubmittedAt = respAt.Value.ToLocalTime().ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture);
                        if (disputeDoc.GetValue("respondentEvidenceUrls", BsonNull.Value).IsBsonArray)
                        {
                            foreach (var e in disputeDoc["respondentEvidenceUrls"].AsBsonArray)
                            {
                                var u = NormalizeWebUrl(e == null || e.IsBsonNull ? "" : e.ToString());
                                if (!string.IsNullOrWhiteSpace(u)) respondentEvidenceUrls.Add(u);
                            }
                        }
                    }
                }
            }
            ObjectId bookingIdOidForReview;
            var hasValidBookingOid = ObjectId.TryParse(bookingId, out bookingIdOidForReview);
            var hasReviewed = doc.Contains("itemRating") || doc.Contains("ownerRating") ||
                (hasValidBookingOid &&
                 MongoDatabase.Ratings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingIdOidForReview) &
                                            (Builders<BsonDocument>.Filter.Eq("reviewerRole", "BORROWER") |
                                             Builders<BsonDocument>.Filter.Eq("reviewerId", borrowerId))).Limit(1).Any());
            var canReview = status == "COMPLETED" && parsedBorrowerId == borrowerId && !ratingOwnerId.Equals(borrowerId) && !hasReviewed;
            var conversationId = hasValidBookingOid
                ? ChatroomService.FindConversationIdForBooking(borrowerId, bookingIdOidForReview)
                : "";

            string payStatusLabel, dispCode, dispStatusFromHelper, dispRuling, dispSummary;
            decimal refundedAmt, finalChargedAmt;
            var settlement = PopulatePaymentAndDisputeSummary(
                doc,
                bookingIdOidForReview,
                borrowerId,
                (decimal)fee,
                out payStatusLabel,
                out refundedAmt,
                out finalChargedAmt,
                out dispCode,
                out dispStatusFromHelper,
                out dispRuling,
                out dispSummary);

            var record = new BorrowedItem
            {
                RecordId = idValue.ToString(),
                BookingId = bookingId,
                ConversationId = conversationId,
                OwnerId = !ratingOwnerId.Equals(ObjectId.Empty) ? ratingOwnerId.ToString() : "", ItemId = itemIdValue.IsObjectId ? itemIdValue.AsObjectId.ToString() : itemIdValue.ToString(), ItemName = itemName, Category = item == null ? doc.GetValue("category", "Other Items").ToString() : item.Category,
                Lender = ownerName, LenderInitials = Initials(ownerName), LenderProgram = owner == null ? doc.GetValue("ownerProgram", "").ToString() : ((owner.Program ?? "") + (string.IsNullOrWhiteSpace(owner.YearLevel) ? "" : " " + owner.YearLevel)),
                PricePerHour = (decimal)price, RateAmount = rateAmount, DurationUnitHours = durationUnitHours, PaidAmount = (decimal)fee, Start = start.ToLocalTime(), End = end.ToLocalTime(), PickupPoint = doc.GetValue("handoverLocation", location).ToString(),
                PaymentMethod = "Cash",
                PaymentStatus = payStatusLabel,
                RefundedAmount = refundedAmt,
                FinalChargedAmount = finalChargedAmt,
                DisputeCode = dispCode,
                DisputeRuling = dispRuling,
                DisputeResolutionSummary = dispSummary,
                SettlementType = settlement.SettlementType,
                SettlementAmount = settlement.SettlementAmount,
                SettlementStatus = settlement.SettlementStatus,
                SettlementDueAt = settlement.SettlementDueAt,
                SettlementDueAtFormatted = settlement.SettlementDueAtFormatted,
                SettlementProofUrls = settlement.SettlementProofUrls,
                SettledAt = settlement.SettledAt,
                SettledAtFormatted = settlement.SettledAtFormatted,
                SettlementEscalated = settlement.SettlementEscalated,
                PayerSettlementConfirmed = settlement.PayerSettlementConfirmed,
                RecipientSettlementConfirmed = settlement.RecipientSettlementConfirmed,
                BorrowerSettlementConfirmed = settlement.BorrowerSettlementConfirmed,
                LenderSettlementConfirmed = settlement.LenderSettlementConfirmed,
                IsSettlementPayer = settlement.IsSettlementPayer,
                IsSettlementRecipient = settlement.IsSettlementRecipient,
                CanSubmitSettlementProof = settlement.CanSubmitSettlementProof,
                CanConfirmSettlementReceived = settlement.CanConfirmSettlementReceived,
                CanEscalateSettlement = settlement.CanEscalateSettlement,
                OverdueFeeAmount = settlement.OverdueFeeAmount,
                OverduePaymentStatus = settlement.OverduePaymentStatus,
                OverduePaymentProofUrl = settlement.OverduePaymentProofUrl,
                OverduePaymentConfirmed = settlement.OverduePaymentConfirmed,
                OverdueProofSubmittedAtFormatted = settlement.OverdueProofSubmittedAtFormatted,
                OverduePaymentSubmittedAtFormatted = settlement.OverduePaymentSubmittedAtFormatted,
                OverduePaymentConfirmedAtFormatted = settlement.OverduePaymentConfirmedAtFormatted,
                TransactionId = tx, About = item == null ? doc.GetValue("description", "").ToString() : item.Description,
                Status = displayStatus, HandoverConfirmed = handoverConfirmed,
                BorrowerHandoverConfirmed = borrowerHandoverConfirmed, OwnerHandoverConfirmed = ownerHandoverConfirmed,
                CanConfirmHandover = (AwaitingHandover.Contains(status) || legacyAcceptedPending) && !borrowerHandoverConfirmed && !handoverConfirmed,
                CanReportNoShow = AdminAccountabilityService.CanReportNoShow(doc),
                NoShowReported = noShowReported,
                Rating = ReadNullableInt(doc, "itemRating"), ItemRating = ReadNullableDouble(doc, "itemRating"), OwnerRating = ownerRating,
                Review = doc.GetValue("review", "").ToString(),
                CanReview = canReview,
                HasReviewed = hasReviewed,
                DisputeReason = disputeDetails ?? ReadStringValue(doc, "disputeReason") ?? "",
                DisputeCategory = disputeCategory ?? ReadStringValue(doc, "disputeCategory") ?? "",
                DisputeStatus = !string.IsNullOrWhiteSpace(dispStatusFromHelper) ? dispStatusFromHelper : (disputeStatus ?? "OPEN"),
                DisputeSubmittedAtFormatted = disputeSubmittedAt ?? (disputeAt.HasValue ? disputeAt.Value.ToLocalTime().ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture) : ""),
                DisputeEvidenceUrls = disputeEvidenceUrls,
                IsDisputeReporter = isDisputeReporter,
                DisputeReporterRole = reporterRole,
                DisputeReporterName = reporterName,
                RespondentStatement = respondentStatement,
                RespondentSubmittedAtFormatted = respondentSubmittedAt,
                RespondentEvidenceUrls = respondentEvidenceUrls,
                Theme = theme,
                RequestedOn = ReadDate(doc, "createdAt") ?? ReadDate(doc, "requestedAt"), ApprovedOn = ReadDate(doc, "acceptedAt") ?? ReadDate(doc, "approvedAt"),
                HandoverOn = actualHandover, HandoverAt = actualHandover, ExpectedReturnAt = end,
                CompletedOn = ReadDate(doc, "completedAt") ?? ReadDate(doc, "returnedAt") ?? ReadDate(doc, "actualReturnAt"), ReturnedOn = (ReadDate(doc, "returnedAt") ?? ReadDate(doc, "actualReturnAt"))?.ToLocalTime().ToString("MMM d, h:mm tt"),
                ReturnRequested = status == "RETURN_REQUESTED" || status == "RETURN PENDING", ReturnRequestedOn = ReadDate(doc, "returnRequestedAt")?.ToLocalTime().ToString("MMM d, h:mm tt"),
                ImageUrl = image, LateMilliseconds = lateMilliseconds, PausedMilliseconds = pausedMilliseconds, DisputedAt = disputeAt
            };
            return record;
        }

        internal class DisputeSettlementSummary
        {
            public string SettlementType { get; set; } = "NONE";
            public decimal SettlementAmount { get; set; }
            public string SettlementStatus { get; set; } = "NOT_REQUIRED";
            public DateTime? SettlementDueAt { get; set; }
            public string SettlementDueAtFormatted { get; set; }
            public List<string> SettlementProofUrls { get; set; } = new List<string>();
            public DateTime? SettledAt { get; set; }
            public string SettledAtFormatted { get; set; }
            public bool SettlementEscalated { get; set; }
            public bool PayerSettlementConfirmed { get; set; }
            public bool RecipientSettlementConfirmed { get; set; }
            public bool BorrowerSettlementConfirmed { get; set; }
            public bool LenderSettlementConfirmed { get; set; }
            public bool IsSettlementPayer { get; set; }
            public bool IsSettlementRecipient { get; set; }
            public bool CanSubmitSettlementProof { get; set; }
            public bool CanConfirmSettlementReceived { get; set; }
            public bool CanEscalateSettlement { get; set; }
            public decimal OverdueFeeAmount { get; set; }
            public string OverduePaymentStatus { get; set; } = "UNSUBMITTED";
            public string OverduePaymentProofUrl { get; set; }
            public bool OverduePaymentConfirmed { get; set; }
            public string OverdueProofSubmittedAtFormatted { get; set; }
            public string OverduePaymentSubmittedAtFormatted { get; set; }
            public string OverduePaymentConfirmedAtFormatted { get; set; }
        }

        internal static void PopulatePaymentAndDisputeSummary(
            BsonDocument bookingDoc,
            ObjectId bookingOid,
            decimal baseFee,
            out string paymentStatusLabel,
            out decimal refundedAmount,
            out decimal finalChargedAmount,
            out string disputeCode,
            out string disputeStatus,
            out string disputeRuling,
            out string disputeResolutionSummary)
        {
            PopulatePaymentAndDisputeSummary(
                bookingDoc,
                bookingOid,
                ObjectId.Empty,
                baseFee,
                out paymentStatusLabel,
                out refundedAmount,
                out finalChargedAmount,
                out disputeCode,
                out disputeStatus,
                out disputeRuling,
                out disputeResolutionSummary);
        }

        internal static DisputeSettlementSummary PopulatePaymentAndDisputeSummary(
            BsonDocument bookingDoc,
            ObjectId bookingOid,
            ObjectId viewerId,
            decimal baseFee,
            out string paymentStatusLabel,
            out decimal refundedAmount,
            out decimal finalChargedAmount,
            out string disputeCode,
            out string disputeStatus,
            out string disputeRuling,
            out string disputeResolutionSummary)
        {
            paymentStatusLabel = "Unconfirmed";
            refundedAmount = 0m;
            finalChargedAmount = baseFee;
            disputeCode = null;
            disputeStatus = null;
            disputeRuling = null;
            disputeResolutionSummary = null;
            var settlement = new DisputeSettlementSummary();

            BsonDocument paymentDoc = null;
            if (bookingOid != ObjectId.Empty)
            {
                paymentDoc = MongoDatabase.Payments
                    .Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingOid))
                    .SortByDescending(x => x["updatedAt"])
                    .FirstOrDefault();
            }

            var rawPay = (paymentDoc != null
                ? ReadStringValue(paymentDoc, "status") ?? ""
                : (ReadStringValue(bookingDoc, "paymentStatus") ?? ""))
                .Trim().ToUpperInvariant();

            if (rawPay == "PAID" || rawPay == "CONFIRMED" || rawPay == "COMPLETED")
            {
                paymentStatusLabel = "Confirmed";
            }
            else if (rawPay == "VOIDED")
            {
                paymentStatusLabel = "Voided";
                refundedAmount = baseFee;
                finalChargedAmount = 0m;
            }
            else if (rawPay == "REFUNDED")
            {
                paymentStatusLabel = "Refunded";
                var storedRefund = paymentDoc != null ? paymentDoc.GetValue("refundedAmount", BsonNull.Value) : BsonNull.Value;
                refundedAmount = storedRefund.IsNumeric ? storedRefund.ToDecimal() : baseFee;
                finalChargedAmount = Math.Max(0m, baseFee - refundedAmount);
            }
            else if (rawPay == "PARTIALLY_REFUNDED")
            {
                paymentStatusLabel = "Partially Refunded";
                var storedRefund = paymentDoc != null ? paymentDoc.GetValue("refundedAmount", BsonNull.Value) : BsonNull.Value;
                refundedAmount = storedRefund.IsNumeric ? storedRefund.ToDecimal() : Math.Round(baseFee / 2m, 2);
                finalChargedAmount = Math.Max(0m, baseFee - refundedAmount);
            }

            if (bookingOid != ObjectId.Empty)
            {
                var dispDoc = MongoDatabase.Disputes
                    .Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingOid))
                    .SortByDescending(x => x["createdAt"])
                    .FirstOrDefault();
                if (dispDoc != null)
                {
                    var rawIdVal = dispDoc.GetValue("disputeId", BsonNull.Value);
                    var rawId = rawIdVal != null && !rawIdVal.IsBsonNull ? rawIdVal.ToString() : "";
                    disputeCode = ReadStringValue(dispDoc, "disputeCode", "code");
                    if (string.IsNullOrWhiteSpace(disputeCode) && rawId.Length >= 5)
                    {
                        disputeCode = "#DSP-" + rawId.Substring(rawId.Length - 5).ToUpperInvariant();
                    }
                    disputeStatus = (ReadStringValue(dispDoc, "status") ?? "OPEN").Trim().ToUpperInvariant();
                    var rawRuling = (ReadStringValue(dispDoc, "adjudication", "ruling") ?? "").Trim().ToUpperInvariant();
                    if (rawRuling == "FAVOR_BORROWER") disputeRuling = "Favor Borrower / Refund";
                    else if (rawRuling == "FAVOR_LENDER") disputeRuling = "Favor Lender";
                    else if (rawRuling == "MUTUAL_ACCORD") disputeRuling = "Split / Mutual Accord";
                    else disputeRuling = ReadStringValue(dispDoc, "rulingLabel", "adjudication");

                    disputeResolutionSummary = ReadStringValue(dispDoc, "resolutionNotes", "adminNotes", "resolutionSummary");

                    var sType = (ReadStringValue(dispDoc, "settlementType") ?? "NONE").Trim().ToUpperInvariant();
                    var sStatus = (ReadStringValue(dispDoc, "settlementStatus") ?? "NOT_REQUIRED").Trim().ToUpperInvariant();
                    var sAmount = AdminAccountabilityService.ResolveSettlementAmount(dispDoc, bookingDoc, paymentDoc, baseFee);
                    var sDueAt = ReadDate(dispDoc, "settlementDueAt");
                    var sSettledAt = ReadDate(dispDoc, "settledAt");
                    var sEscalatedAt = ReadDate(dispDoc, "settlementEscalatedAt");
                    var proofUrls = new List<string>();
                    var rawProofs = dispDoc.GetValue("settlementProofUrls", BsonNull.Value);
                    if (rawProofs != null && rawProofs.IsBsonArray)
                    {
                        foreach (var p in rawProofs.AsBsonArray)
                        {
                            var u = p == null || p.IsBsonNull ? "" : NormalizeWebUrl(p.ToString());
                            if (!string.IsNullOrWhiteSpace(u)) proofUrls.Add(u);
                        }
                    }
                    var payerConfirmed = dispDoc.GetValue("payerSettlementConfirmed", false).ToBoolean() || proofUrls.Count > 0 || sStatus == "PROOF_SUBMITTED";
                    var recipientConfirmed = dispDoc.GetValue("recipientSettlementConfirmed", false).ToBoolean();
                    if (payerConfirmed && recipientConfirmed && sStatus != "SETTLED" && (sType == "DAMAGE_FINE" || sType == "REFUND"))
                    {
                        sStatus = "SETTLED";
                    }
                    if (sStatus == "PENDING_SETTLEMENT" && sDueAt.HasValue && DateTime.UtcNow >= sDueAt.Value)
                    {
                        sStatus = "OVERDUE";
                    }

                    ObjectId? ownerOid = ReadOidValue(bookingDoc, "ownerId");
                    ObjectId? borrowerOid = ReadOidValue(bookingDoc, "borrowerId") ?? ReadOidValue(bookingDoc, "renterId");
                    var isOwnerViewer = !viewerId.Equals(ObjectId.Empty) && ownerOid.HasValue && ownerOid.Value == viewerId;
                    var isBorrowerViewer = !viewerId.Equals(ObjectId.Empty) && borrowerOid.HasValue && borrowerOid.Value == viewerId;
                    var isPayer = (sType == "DAMAGE_FINE" && isBorrowerViewer) || (sType == "REFUND" && isOwnerViewer);
                    var isRecipient = (sType == "DAMAGE_FINE" && isOwnerViewer) || (sType == "REFUND" && isBorrowerViewer);
                    var borrowerConfirmed = sType == "DAMAGE_FINE" ? payerConfirmed : (sType == "REFUND" ? recipientConfirmed : false);
                    var lenderConfirmed = sType == "DAMAGE_FINE" ? recipientConfirmed : (sType == "REFUND" ? payerConfirmed : false);
                    var isActionableState = sStatus == "PENDING_SETTLEMENT" || sStatus == "PROOF_SUBMITTED" || sStatus == "OVERDUE";
                    var canSubmitProof = isPayer && (sStatus == "PENDING_SETTLEMENT" || sStatus == "OVERDUE") && !payerConfirmed;
                    var hasProof = proofUrls.Count > 0 || sStatus == "PROOF_SUBMITTED" || payerConfirmed;
                    var canConfirmReceived = isRecipient && hasProof && !recipientConfirmed && isActionableState;
                    var canEscalate = isRecipient && sStatus != "SETTLED" && sStatus != "NOT_REQUIRED" &&
                        !recipientConfirmed && sDueAt.HasValue && DateTime.UtcNow >= sDueAt.Value && !sEscalatedAt.HasValue;

                    settlement = new DisputeSettlementSummary
                    {
                        SettlementType = sType,
                        SettlementAmount = sAmount,
                        SettlementStatus = sStatus,
                        SettlementDueAt = sDueAt,
                        SettlementDueAtFormatted = sDueAt.HasValue ? sDueAt.Value.ToLocalTime().ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture) : "",
                        SettlementProofUrls = proofUrls,
                        SettledAt = sSettledAt,
                        SettledAtFormatted = sSettledAt.HasValue ? sSettledAt.Value.ToLocalTime().ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture) : "",
                        SettlementEscalated = sEscalatedAt.HasValue,
                        PayerSettlementConfirmed = payerConfirmed,
                        RecipientSettlementConfirmed = recipientConfirmed,
                        BorrowerSettlementConfirmed = borrowerConfirmed,
                        LenderSettlementConfirmed = lenderConfirmed,
                        IsSettlementPayer = isPayer,
                        IsSettlementRecipient = isRecipient,
                        CanSubmitSettlementProof = canSubmitProof,
                        CanConfirmSettlementReceived = canConfirmReceived,
                        CanEscalateSettlement = canEscalate
                    };
                }
            }

            var overdueInfo = PaymentFeeService.GetOverdueSettlementInfo(bookingDoc, DateTime.UtcNow);
            settlement.OverdueFeeAmount = overdueInfo.Amount;
            settlement.OverduePaymentStatus = overdueInfo.PaymentStatus ?? "UNSUBMITTED";
            settlement.OverduePaymentProofUrl = string.IsNullOrWhiteSpace(overdueInfo.ProofUrl) ? null : NormalizeWebUrl(overdueInfo.ProofUrl);
            settlement.OverduePaymentConfirmed = overdueInfo.Confirmed;
            var subFmt = overdueInfo.SubmittedAt.HasValue ? overdueInfo.SubmittedAt.Value.ToLocalTime().ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture) : "";
            settlement.OverdueProofSubmittedAtFormatted = subFmt;
            settlement.OverduePaymentSubmittedAtFormatted = subFmt;
            settlement.OverduePaymentConfirmedAtFormatted = overdueInfo.ConfirmedAt.HasValue ? overdueInfo.ConfirmedAt.Value.ToLocalTime().ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture) : "";

            return settlement;
        }

        private static string ReadStringValue(BsonDocument doc, params string[] keys)
        {
            if (doc == null) return null;
            foreach (var key in keys)
            {
                var value = doc.GetValue(key, BsonNull.Value);
                if (value != null && !value.IsBsonNull)
                {
                    var text = value.ToString();
                    if (!string.IsNullOrWhiteSpace(text)) return text;
                }
            }
            return null;
        }

        private static ObjectId? ReadOidValue(BsonDocument doc, string key)
        {
            if (doc == null || !doc.Contains(key) || doc[key].IsBsonNull) return null;
            if (doc[key].IsObjectId) return doc[key].AsObjectId;
            ObjectId parsed;
            return ObjectId.TryParse(doc[key].ToString(), out parsed) ? (ObjectId?)parsed : null;
        }

        private static DateTime? ReadDate(BsonDocument doc, string name)
        {
            var v = doc.GetValue(name, BsonNull.Value);
            return v.IsValidDateTime ? (DateTime?)v.ToUniversalTime() : null;
        }
        private static double ReadNumber(BsonDocument doc, string name, double fallback) { var v = doc.GetValue(name, BsonNull.Value); return v.IsNumeric ? v.ToDouble() : fallback; }
        private static int ReadHours(BsonDocument doc)
        {
            var n = ReadNumber(doc, "durationHours", ReadNumber(doc, "hours", 0));
            if ((int)n == -3) return -3;
            if (n > 0) return (int)Math.Ceiling(n);
            var text = doc.GetValue("duration", "").ToString();
            if (text.IndexOf("3 min", StringComparison.OrdinalIgnoreCase) >= 0) return -3;
            int parsed; return int.TryParse(new string(text.TakeWhile(char.IsDigit).ToArray()), out parsed) && parsed > 0 ? parsed : 2;
        }
        private static int? ReadNullableInt(BsonDocument doc, string name) { var v = doc.GetValue(name, BsonNull.Value); return v.IsNumeric ? (int?)v.ToInt32() : null; }
        private static double? ReadNullableDouble(BsonDocument doc, string name) { var v = doc.GetValue(name, BsonNull.Value); return v.IsNumeric ? (double?)v.ToDouble() : null; }
        private static string Initials(string name) { return string.Concat((name ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Take(2).Select(x => char.ToUpperInvariant(x[0]))); }
        private static string NormalizeWebUrl(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var path = raw.Trim().Replace("\\", "/");
            if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return path;
            if (path.StartsWith("wwwroot/", StringComparison.OrdinalIgnoreCase)) path = path.Substring("wwwroot/".Length);
            else if (path.StartsWith("/wwwroot/", StringComparison.OrdinalIgnoreCase)) path = path.Substring("/wwwroot/".Length);
            if (path.StartsWith("~/")) return System.Web.VirtualPathUtility.ToAbsolute(path);
            return path.StartsWith("/") ? path : "/" + path;
        }
    }
}

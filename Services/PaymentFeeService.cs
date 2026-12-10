using System;
using System.Linq;
using MongoDB.Bson;
using MongoDB.Driver;

namespace UniShare.Services
{
    /// <summary>Payment and separately tracked late-fee records for a booking.</summary>
    public static class PaymentFeeService
    {
        private static readonly string[] ClosedBookingStatuses = { "CANCELLED", "CANCELED", "DECLINED", "REJECTED", "EXPIRED" };
        private static readonly Lazy<bool> IndexesReady = new Lazy<bool>(() =>
        {
            MongoDatabase.EnsureIndex(MongoDatabase.Payments, new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("bookingId"), new CreateIndexOptions { Unique = true, Name = "bookingIdUnique" }));
            MongoDatabase.EnsureIndex(MongoDatabase.LateFees, new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("bookingId"), new CreateIndexOptions { Unique = true, Name = "bookingIdUnique" }));
            return true;
        });

        public static BsonDocument GetPayment(string bookingId, ObjectId participantId)
        {
            EnsureIndexes();
            ObjectId id;
            if (!ObjectId.TryParse(bookingId, out id)) return null;
            var booking = GetBooking(id, participantId);
            return booking == null ? null : MongoDatabase.Payments.Find(Builders<BsonDocument>.Filter.Eq("bookingId", id)).FirstOrDefault();
        }

        public static bool SelectMethod(string bookingId, ObjectId borrowerId)
        {
            EnsureIndexes();
            ObjectId id;
            if (!ObjectId.TryParse(bookingId, out id)) return false;
            var booking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", id) &
                Builders<BsonDocument>.Filter.Eq("borrowerId", borrowerId)).FirstOrDefault();
            if (booking == null || ClosedBookingStatuses.Contains(Status(booking))) return false;
            var now = DateTime.UtcNow;
            var amount = Number(booking, "estimatedFee", Number(booking, "rentalFee", Number(booking, "totalFee", 0d)));
            if (amount <= 0) return false;
            var filter = Builders<BsonDocument>.Filter.Eq("bookingId", id) &
                Builders<BsonDocument>.Filter.In("status", new[] { "UNPAID", "PENDING" });
            var update = Builders<BsonDocument>.Update.SetOnInsert("paymentId", ObjectId.GenerateNewId())
                .Set("bookingId", id).Set("payerId", borrowerId)
                .Set("ownerId", booking.GetValue("ownerId", BsonNull.Value)).Set("amount", amount)
                .Set("paymentMethod", "CASH")
                .Set("status", "UNPAID").Set("updatedAt", now).SetOnInsert("createdAt", now);
            UpdateResult saved;
            try { saved = MongoDatabase.Payments.UpdateOne(filter, update, new UpdateOptions { IsUpsert = true }); }
            catch (MongoWriteException ex)
            {
                if (ex.WriteError != null && ex.WriteError.Category == ServerErrorCategory.DuplicateKey) return false;
                throw;
            }
            if (saved.MatchedCount == 0 && saved.UpsertedId == null) return false;
            AdminAccountabilityService.LogActivity(borrowerId, "PAYMENT_METHOD_SELECTED", "PAYMENT", id,
                new BsonDocument { { "method", "CASH" } });
            return true;
        }

        public static bool ConfirmReceipt(string bookingId, ObjectId ownerId)
        {
            EnsureIndexes();
            ObjectId id;
            if (!ObjectId.TryParse(bookingId, out id)) return false;
            var booking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", id) & Builders<BsonDocument>.Filter.Eq("ownerId", ownerId)).FirstOrDefault();
            if (booking == null || ClosedBookingStatuses.Contains(Status(booking))) return false;
            var borrowerId = booking.GetValue("borrowerId", booking.GetValue("renterId", BsonNull.Value));
            var payment = MongoDatabase.Payments.Find(Builders<BsonDocument>.Filter.Eq("bookingId", id)).FirstOrDefault();
            var now = DateTime.UtcNow;
            bool changed;

            if (payment == null)
            {
                var payerOid = ReadObjectId(borrowerId);
                if (!payerOid.HasValue) return false;
                var fee = Number(booking, "estimatedFee", Number(booking, "rentalFee", Number(booking, "totalFee", 0d)));
                var upsertResult = MongoDatabase.Payments.UpdateOne(
                    Builders<BsonDocument>.Filter.Eq("bookingId", id) &
                    Builders<BsonDocument>.Filter.Nin("status", new[] { "PAID", "VOIDED", "REFUNDED", "DISPUTED" }),
                    Builders<BsonDocument>.Update
                        .SetOnInsert("paymentId", ObjectId.GenerateNewId())
                        .SetOnInsert("bookingId", id)
                        .SetOnInsert("payerId", payerOid.Value)
                        .SetOnInsert("ownerId", ownerId)
                        .SetOnInsert("amount", (decimal)fee)
                        .Set("paymentMethod", "CASH")
                        .Set("status", "PAID")
                        .Set("paidAt", now)
                        .Set("confirmedBy", ownerId)
                        .Set("confirmedAt", now)
                        .SetOnInsert("createdAt", now)
                        .Set("updatedAt", now),
                    new UpdateOptions { IsUpsert = true });
                changed = upsertResult.ModifiedCount == 1 || upsertResult.UpsertedId != null;
                payment = MongoDatabase.Payments.Find(Builders<BsonDocument>.Filter.Eq("bookingId", id)).FirstOrDefault();
            }
            else
            {
                var currentStatus = payment.GetValue("status", "UNPAID").ToString().Trim().ToUpperInvariant();
                if (currentStatus == "PAID" || currentStatus == "VOIDED" || currentStatus == "REFUNDED" || currentStatus == "DISPUTED") return false;
                var method = payment.GetValue("paymentMethod", "CASH").ToString();
                if (!String.IsNullOrWhiteSpace(method) && !String.Equals(method, "CASH", StringComparison.OrdinalIgnoreCase)) return false;
                changed = MongoDatabase.Payments.UpdateOne(
                    Builders<BsonDocument>.Filter.Eq("paymentId", payment["paymentId"]) &
                    Builders<BsonDocument>.Filter.Eq("ownerId", ownerId) &
                    Builders<BsonDocument>.Filter.Nin("status", new[] { "PAID", "VOIDED", "REFUNDED", "DISPUTED" }),
                    Builders<BsonDocument>.Update
                        .Set("paymentMethod", "CASH")
                        .Set("status", "PAID")
                        .Set("paidAt", now)
                        .Set("confirmedBy", ownerId)
                        .Set("confirmedAt", now)
                        .Set("updatedAt", now)).ModifiedCount == 1;
            }
            if (changed)
            {
                AdminAccountabilityService.LogActivity(ownerId, "PAYMENT_RECEIPT_CONFIRMED", "PAYMENT", id, new BsonDocument());
                var payerId = ReadObjectId(payment.GetValue("payerId", borrowerId));
                if (payerId.HasValue)
                {
                    var itemName = ResolveBookingItemName(booking);
                    var amount = Number(payment, "amount", Number(booking, "estimatedFee", 0d));
                    NotificationService.Create(
                        payerId.Value,
                        "PAYMENT_CONFIRMED",
                        "Payment Confirmed",
                        "The owner confirmed receipt of your \u20B1" + amount.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " cash payment for \"" + itemName + "\".",
                        "/BorrowedItems/Index");
                }
            }
            return changed;
        }

        /// <summary>Returns true only when the booking has a matching, owner-confirmed payment.</summary>
        public static bool HasConfirmedPayment(BsonDocument booking)
        {
            if (booking == null) return false;
            var bookingId = ReadObjectId(booking.GetValue("bookingId", BsonNull.Value));
            var ownerId = booking.GetValue("ownerId", BsonNull.Value);
            var borrowerId = booking.GetValue("borrowerId", booking.GetValue("renterId", BsonNull.Value));
            if (!bookingId.HasValue || !ReadObjectId(ownerId).HasValue || !ReadObjectId(borrowerId).HasValue) return false;
            var payment = MongoDatabase.Payments.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value) &
                Builders<BsonDocument>.Filter.Eq("status", "PAID")).FirstOrDefault();
            return payment != null && String.Equals(payment.GetValue("paymentMethod", "").ToString(), "CASH", StringComparison.OrdinalIgnoreCase) &&
                SameId(payment.GetValue("ownerId", BsonNull.Value), ownerId) && SameId(payment.GetValue("payerId", BsonNull.Value), borrowerId) &&
                HasMatchingAmount(booking, payment, bookingId.Value);
        }

        public static bool SetDisputed(string bookingId, ObjectId participantId, string reason)
        {
            EnsureIndexes();
            ObjectId id;
            if (!ObjectId.TryParse(bookingId, out id) || String.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500) return false;
            if (GetBooking(id, participantId) == null) return false;
            var now = DateTime.UtcNow;
            var changed = MongoDatabase.Payments.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", id) & Builders<BsonDocument>.Filter.Eq("status", "PAID"),
                Builders<BsonDocument>.Update.Set("status", "DISPUTED").Set("disputeReason", reason.Trim()).Set("disputedAt", now).Set("updatedAt", now)).ModifiedCount == 1;
            if (changed) AdminAccountabilityService.LogActivity(participantId, "PAYMENT_DISPUTED", "PAYMENT", id, new BsonDocument { { "reason", reason.Trim() } });
            return changed;
        }

        public static bool Refund(string bookingId, ObjectId adminId, string reason)
        {
            EnsureIndexes();
            ObjectId id;
            if (!ObjectId.TryParse(bookingId, out id) || String.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500) return false;
            var now = DateTime.UtcNow;
            var changed = MongoDatabase.Payments.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", id) &
                Builders<BsonDocument>.Filter.In("status", new[] { "PAID", "DISPUTED" }),
                Builders<BsonDocument>.Update.Set("status", "REFUNDED").Set("refundReason", reason.Trim())
                    .Set("refundedAt", now).Set("refundedBy", adminId).Set("updatedAt", now)).ModifiedCount == 1;
            if (changed)
            {
                AdminAccountabilityService.LogActivity(adminId, "PAYMENT_REFUNDED", "PAYMENT", id, new BsonDocument { { "reason", reason.Trim() } });
                var payment = MongoDatabase.Payments.Find(Builders<BsonDocument>.Filter.Eq("bookingId", id)).FirstOrDefault();
                var booking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", id)).FirstOrDefault();
                var itemName = ResolveBookingItemName(booking);
                var payerId = payment == null ? null : ReadObjectId(payment.GetValue("payerId", BsonNull.Value));
                var ownerId = payment == null ? null : ReadObjectId(payment.GetValue("ownerId", BsonNull.Value));
                if (payerId.HasValue)
                {
                    NotificationService.Create(
                        payerId.Value,
                        "PAYMENT_REFUNDED",
                        "Payment Refunded",
                        "An administrator recorded a payment refund for \"" + itemName + "\". Reason: " + reason.Trim(),
                        "/BorrowedItems/Index");
                }
                if (ownerId.HasValue)
                {
                    NotificationService.Create(
                        ownerId.Value,
                        "PAYMENT_REFUNDED",
                        "Rental Payment Refunded",
                        "An administrator recorded a payment refund on the booking for \"" + itemName + "\". Reason: " + reason.Trim(),
                        "/MyRentals/Index");
                }
            }
            return changed;
        }

        public static bool FinalizeLateFee(string bookingId, ObjectId actorId, bool isAdmin, decimal finalAmount, string notes)
        {
            EnsureIndexes();
            ObjectId id;
            if (!ObjectId.TryParse(bookingId, out id) || finalAmount < 0m || finalAmount > 100000m || (notes ?? "").Length > 1000) return false;
            var booking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", id)).FirstOrDefault();
            if (booking == null) return false;
            var ownerValue = booking.GetValue("ownerId", BsonNull.Value);
            if (!isAdmin && (!ownerValue.IsObjectId || ownerValue.AsObjectId != actorId)) return false;
            var now = DateTime.UtcNow;
            var result = MongoDatabase.LateFees.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", id) & Builders<BsonDocument>.Filter.Eq("status", "ESTIMATED"),
                Builders<BsonDocument>.Update.Set("finalAmount", (double)finalAmount).Set("status", "FINALIZED")
                    .Set("finalizedBy", actorId).Set("finalizedAt", now).Set("finalizationNotes", (notes ?? "").Trim()).Set("updatedAt", now));
            if (result.ModifiedCount == 1)
                AdminAccountabilityService.LogActivity(actorId, "LATE_FEE_FINALIZED", "LATE_FEE", id,
                    new BsonDocument { { "amount", (double)finalAmount }, { "actorRole", isAdmin ? "ADMIN" : "OWNER" } });
            return result.ModifiedCount == 1;
        }

        /// <summary>Stores a one-time late-fee assessment after the owner confirms return.</summary>
        public static void AssessLateFee(BsonDocument booking, DateTime returnedAt)
        {
            EnsureIndexes();
            var idValue = booking.GetValue("bookingId", BsonNull.Value);
            if (!idValue.IsObjectId) return;
            var bookingId = idValue.AsObjectId;
            var scheduledStart = Date(booking, "handoverAt", Date(booking, "startDate", DateTime.UtcNow));
            var rawDuration = Number(booking, "durationHours", 1);
            var durationHours = rawDuration == -3 ? -3 : Math.Max(1, rawDuration);
            var graceSeconds = RentalPricing.DefaultGraceSeconds;
            var itemValue = booking.GetValue("itemId", BsonNull.Value);
            var item = itemValue.IsObjectId ? MongoDatabase.Items.Find(x => x.ItemId == itemValue.AsObjectId).FirstOrDefault() : null;
            var hourlyRate = RentalPricing.GetHourlyRate(item == null ? null : item.RentalDetails);
            var assessment = RentalPricing.CalculateLateFee(hourlyRate, scheduledStart, durationHours, graceSeconds, returnedAt);
            var now = DateTime.UtcNow;
            MongoDatabase.LateFees.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId),
                Builders<BsonDocument>.Update.SetOnInsert("bookingId", bookingId).SetOnInsert("ownerId", booking.GetValue("ownerId", BsonNull.Value))
                    .SetOnInsert("borrowerId", booking.GetValue("borrowerId", BsonNull.Value)).SetOnInsert("dueAt", assessment.DueAt)
                    .SetOnInsert("returnedAt", returnedAt).SetOnInsert("graceMinutes", 0).SetOnInsert("graceSeconds", assessment.GraceSeconds)
                    .SetOnInsert("chargeableMinutes", assessment.ChargeableMinutes).SetOnInsert("billableHours", assessment.BillableHours)
                    .SetOnInsert("hourlyRate", assessment.HourlyRate).SetOnInsert("amount", assessment.Amount).SetOnInsert("status", "ESTIMATED")
                    .SetOnInsert("createdAt", now).Set("updatedAt", now), new UpdateOptions { IsUpsert = true });
        }

        private static BsonDocument GetBooking(ObjectId id, ObjectId participantId)
        {
            return MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", id) &
                (Builders<BsonDocument>.Filter.Eq("ownerId", participantId) | Builders<BsonDocument>.Filter.Eq("borrowerId", participantId))).FirstOrDefault();
        }
        private static string ResolveBookingItemName(BsonDocument booking)
        {
            if (booking == null) return "your rental";
            var itemValue = booking.GetValue("itemId", BsonNull.Value);
            if (itemValue.IsObjectId)
            {
                var item = MongoDatabase.Items.Find(x => x.ItemId == itemValue.AsObjectId).FirstOrDefault();
                if (item != null && !String.IsNullOrWhiteSpace(item.Name)) return item.Name;
            }
            var fallback = booking.GetValue("itemName", "your rental").ToString();
            return String.IsNullOrWhiteSpace(fallback) ? "your rental" : fallback;
        }
        private static string Status(BsonDocument doc) { return doc.GetValue("status", "").ToString().Trim().ToUpperInvariant(); }
        private static double Number(BsonDocument doc, string field, double fallback) { var value = doc.GetValue(field, BsonNull.Value); return value.IsNumeric ? value.ToDouble() : fallback; }
        private static int Number(BsonDocument doc, string field, int fallback) { var value = doc.GetValue(field, BsonNull.Value); return value.IsNumeric ? value.ToInt32() : fallback; }
        private static DateTime Date(BsonDocument doc, string field, DateTime fallback) { var value = doc.GetValue(field, BsonNull.Value); return value.IsValidDateTime ? value.ToUniversalTime() : fallback; }
        private static ObjectId? ReadObjectId(BsonValue value)
        {
            if (value.IsObjectId) return value.AsObjectId;
            ObjectId parsed;
            return value.IsString && ObjectId.TryParse(value.AsString, out parsed) ? (ObjectId?)parsed : null;
        }
        private static bool SameId(BsonValue actual, BsonValue expected)
        {
            var actualId = ReadObjectId(actual);
            var expectedId = ReadObjectId(expected);
            return actualId.HasValue && expectedId.HasValue && actualId.Value == expectedId.Value;
        }
        private static bool HasMatchingAmount(BsonDocument booking, BsonDocument payment, ObjectId? bookingId = null)
        {
            BsonValue expected = booking.GetValue("estimatedFee", booking.GetValue("rentalFee", booking.GetValue("totalFee", BsonNull.Value)));
            if (!expected.IsNumeric && bookingId.HasValue)
            {
                var original = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value)).FirstOrDefault();
                if (original != null) expected = original.GetValue("estimatedFee", original.GetValue("rentalFee", original.GetValue("totalFee", BsonNull.Value)));
            }
            var actual = payment.GetValue("amount", BsonNull.Value);
            if (!expected.IsNumeric || !actual.IsNumeric) return false;
            return Math.Round(expected.ToDecimal(), 2, MidpointRounding.AwayFromZero) ==
                   Math.Round(actual.ToDecimal(), 2, MidpointRounding.AwayFromZero);
        }
        private static void EnsureIndexes() { var initialized = IndexesReady.Value; }
    }
}

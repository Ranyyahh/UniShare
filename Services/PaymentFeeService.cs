using System;
using System.Globalization;
using System.Linq;
using MongoDB.Bson;
using MongoDB.Driver;

namespace UniShare.Services
{
    public sealed class OverdueSettlementInfo
    {
        public bool IsOverdue { get; set; }
        public decimal Amount { get; set; }
        public string PaymentStatus { get; set; } = "UNSUBMITTED";
        public string ProofUrl { get; set; }
        public bool Confirmed { get; set; }
        public DateTime? SubmittedAt { get; set; }
        public DateTime? ConfirmedAt { get; set; }
    }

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
            var hourlyRate = ResolveHourlyRate(booking, item);
            var assessment = RentalPricing.CalculateLateFee(hourlyRate, scheduledStart, durationHours, graceSeconds, returnedAt);
            var now = DateTime.UtcNow;
            MongoDatabase.LateFees.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId),
                Builders<BsonDocument>.Update.SetOnInsert("bookingId", bookingId).SetOnInsert("ownerId", booking.GetValue("ownerId", BsonNull.Value))
                    .SetOnInsert("borrowerId", booking.GetValue("borrowerId", BsonNull.Value)).SetOnInsert("dueAt", assessment.DueAt)
                    .SetOnInsert("returnedAt", returnedAt).SetOnInsert("graceMinutes", 0).SetOnInsert("graceSeconds", assessment.GraceSeconds)
                    .SetOnInsert("chargeableMinutes", assessment.ChargeableMinutes).SetOnInsert("billableHours", assessment.BillableHours)
                    .SetOnInsert("hourlyRate", assessment.HourlyRate).SetOnInsert("amount", assessment.Amount).SetOnInsert("status", "ESTIMATED")
                    .SetOnInsert("overduePaymentConfirmed", false)
                    .SetOnInsert("createdAt", now).Set("updatedAt", now), new UpdateOptions { IsUpsert = true });
        }

        public static OverdueSettlementInfo GetOverdueSettlementInfo(BsonDocument booking, DateTime nowUtc)
        {
            var info = new OverdueSettlementInfo();
            if (booking == null) return info;

            var bookingId = ReadObjectId(booking.GetValue("bookingId", BsonNull.Value));
            BsonDocument lateFeeDoc = bookingId.HasValue
                ? MongoDatabase.LateFees.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value)).FirstOrDefault()
                : null;

            if (lateFeeDoc != null)
            {
                var pVal = lateFeeDoc.GetValue("overduePaymentProofUrl", BsonNull.Value);
                info.ProofUrl = pVal != null && !pVal.IsBsonNull ? pVal.ToString() : null;
                info.Confirmed = lateFeeDoc.GetValue("overduePaymentConfirmed", false).ToBoolean();
                var psVal = lateFeeDoc.GetValue("overduePaymentStatus", BsonNull.Value);
                var rawStatus = psVal != null && !psVal.IsBsonNull ? psVal.ToString().Trim().ToUpperInvariant() : "";
                info.PaymentStatus = info.Confirmed || rawStatus == "CONFIRMED"
                    ? "CONFIRMED"
                    : (!String.IsNullOrWhiteSpace(info.ProofUrl) || rawStatus == "PROOF_SUBMITTED" ? "PROOF_SUBMITTED" : "UNSUBMITTED");
                var subVal = lateFeeDoc.GetValue("overdueProofSubmittedAt", lateFeeDoc.GetValue("overduePaymentSubmittedAt", BsonNull.Value));
                if (subVal.IsValidDateTime) info.SubmittedAt = subVal.ToUniversalTime();
                var confVal = lateFeeDoc.GetValue("overduePaymentConfirmedAt", BsonNull.Value);
                if (confVal.IsValidDateTime) info.ConfirmedAt = confVal.ToUniversalTime();
            }
            else if (booking.Contains("overduePaymentProofUrl") || booking.Contains("overduePaymentStatus") || booking.GetValue("overduePaymentConfirmed", false).ToBoolean())
            {
                var pVal = booking.GetValue("overduePaymentProofUrl", BsonNull.Value);
                info.ProofUrl = pVal != null && !pVal.IsBsonNull ? pVal.ToString() : null;
                info.Confirmed = booking.GetValue("overduePaymentConfirmed", false).ToBoolean();
                var psVal = booking.GetValue("overduePaymentStatus", BsonNull.Value);
                var rawStatus = psVal != null && !psVal.IsBsonNull ? psVal.ToString().Trim().ToUpperInvariant() : "";
                info.PaymentStatus = info.Confirmed || rawStatus == "CONFIRMED"
                    ? "CONFIRMED"
                    : (!String.IsNullOrWhiteSpace(info.ProofUrl) || rawStatus == "PROOF_SUBMITTED" ? "PROOF_SUBMITTED" : "UNSUBMITTED");
                var subVal = booking.GetValue("overdueProofSubmittedAt", BsonNull.Value);
                if (subVal.IsValidDateTime) info.SubmittedAt = subVal.ToUniversalTime();
            }

            var status = Status(booking);
            var isActiveRental = status == "ONGOING" || status == "ACTIVE" || status == "OVERDUE" || status == "RETURN_REQUESTED" || status == "RETURN PENDING";
            if (!isActiveRental && lateFeeDoc == null) return info;

            var itemValue = booking.GetValue("itemId", BsonNull.Value);
            var itemId = ReadObjectId(itemValue);
            var item = itemId.HasValue ? MongoDatabase.Items.Find(x => x.ItemId == itemId.Value).FirstOrDefault() : null;
            var hourlyRate = ResolveHourlyRate(booking, item);
            var scheduledStart = Date(booking, "handoverAt", Date(booking, "handoverConfirmedAt", Date(booking, "startDate", nowUtc)));
            var rawDuration = Number(booking, "durationHours", 1);
            var durationHours = rawDuration == -3 ? -3 : Math.Max(1, rawDuration);
            var assessment = RentalPricing.CalculateLateFee(hourlyRate, scheduledStart, durationHours, RentalPricing.DefaultGraceSeconds, nowUtc);

            info.IsOverdue = assessment.ChargeableMinutes > 0d || status == "OVERDUE" || !String.IsNullOrWhiteSpace(info.ProofUrl) || info.Confirmed;
            if (lateFeeDoc != null && (!String.IsNullOrWhiteSpace(info.ProofUrl) || info.Confirmed))
            {
                var locked = lateFeeDoc.GetValue("finalAmount", lateFeeDoc.GetValue("amount", BsonNull.Value));
                if (locked.IsNumeric && locked.ToDecimal() > 0m)
                {
                    info.Amount = Math.Round(locked.ToDecimal(), 2, MidpointRounding.AwayFromZero);
                    return info;
                }
            }
            if (isActiveRental && assessment.Amount > 0d)
            {
                info.Amount = Math.Round((decimal)assessment.Amount, 2, MidpointRounding.AwayFromZero);
            }
            else if (lateFeeDoc != null)
            {
                var stored = lateFeeDoc.GetValue("finalAmount", lateFeeDoc.GetValue("amount", BsonNull.Value));
                if (stored.IsNumeric) info.Amount = Math.Round(stored.ToDecimal(), 2, MidpointRounding.AwayFromZero);
            }
            return info;
        }

        public static bool SubmitOverduePaymentProof(ObjectId borrowerId, string recordId, string proofUrl, out decimal amount, out string error)
        {
            EnsureIndexes();
            amount = 0m;
            error = null;
            ObjectId id;
            if (!ObjectId.TryParse(recordId, out id) || String.IsNullOrWhiteSpace(proofUrl))
            {
                error = "Please upload a valid proof of payment image.";
                return false;
            }

            var booking = ResolveParticipantBooking(id, borrowerId, false);
            if (booking == null)
            {
                error = "Overdue rental booking not found.";
                return false;
            }

            var status = Status(booking);
            if (status != "ONGOING" && status != "ACTIVE" && status != "OVERDUE")
            {
                error = "Overdue proof can only be submitted for an active overdue rental.";
                return false;
            }

            var now = DateTime.UtcNow;
            var info = GetOverdueSettlementInfo(booking, now);
            if (!info.IsOverdue || info.Amount <= 0m)
            {
                error = "No overdue late fee is currently due for this rental.";
                return false;
            }
            if (info.Confirmed)
            {
                error = "Overdue payment has already been confirmed by the lender.";
                return false;
            }

            var bookingId = ReadObjectId(booking.GetValue("bookingId", BsonNull.Value)) ?? id;
            var itemId = ReadObjectId(booking.GetValue("itemId", BsonNull.Value));
            var item = itemId.HasValue ? MongoDatabase.Items.Find(x => x.ItemId == itemId.Value).FirstOrDefault() : null;
            var hourlyRate = ResolveHourlyRate(booking, item);
            var scheduledStart = Date(booking, "handoverAt", Date(booking, "handoverConfirmedAt", Date(booking, "startDate", now)));
            var rawDuration = Number(booking, "durationHours", 1);
            var durationHours = rawDuration == -3 ? -3 : Math.Max(1, rawDuration);
            var assessment = RentalPricing.CalculateLateFee(hourlyRate, scheduledStart, durationHours, RentalPricing.DefaultGraceSeconds, now);

            amount = Math.Round(Math.Max(info.Amount, (decimal)assessment.Amount), 2, MidpointRounding.AwayFromZero);

            MongoDatabase.LateFees.UpdateOne(
                Builders<BsonDocument>.Filter.Eq("bookingId", bookingId),
                Builders<BsonDocument>.Update
                    .SetOnInsert("bookingId", bookingId)
                    .SetOnInsert("ownerId", booking.GetValue("ownerId", BsonNull.Value))
                    .SetOnInsert("borrowerId", booking.GetValue("borrowerId", booking.GetValue("renterId", BsonNull.Value)))
                    .SetOnInsert("createdAt", now)
                    .SetOnInsert("status", "ESTIMATED")
                    .Set("dueAt", assessment.DueAt)
                    .Set("graceMinutes", 0)
                    .Set("graceSeconds", assessment.GraceSeconds)
                    .Set("chargeableMinutes", assessment.ChargeableMinutes)
                    .Set("billableHours", assessment.BillableHours)
                    .Set("hourlyRate", assessment.HourlyRate)
                    .Set("amount", (double)amount)
                    .Set("overduePaymentProofUrl", proofUrl)
                    .Set("overduePaymentStatus", "PROOF_SUBMITTED")
                    .Set("overdueProofSubmittedAt", now)
                    .Set("overduePaymentSubmittedAt", now)
                    .Set("overduePaymentSubmittedBy", borrowerId)
                    .Set("overduePaymentConfirmed", false)
                    .Set("updatedAt", now),
                new UpdateOptions { IsUpsert = true });

            var bookingProofUpdate = Builders<BsonDocument>.Update
                .Set("overduePaymentProofUrl", proofUrl)
                .Set("overduePaymentStatus", "PROOF_SUBMITTED")
                .Set("overdueProofSubmittedAt", now)
                .Set("overduePaymentConfirmed", false)
                .Set("updatedAt", now);
            MongoDatabase.Bookings.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId), bookingProofUpdate);
            MongoDatabase.Rentals.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId), bookingProofUpdate);

            AdminAccountabilityService.LogActivity(borrowerId, "OVERDUE_PAYMENT_PROOF_SUBMITTED", "LATE_FEE", bookingId,
                new BsonDocument { { "amount", (double)amount } });

            var ownerId = ReadObjectId(booking.GetValue("ownerId", BsonNull.Value));
            if (ownerId.HasValue && ownerId.Value != ObjectId.Empty)
            {
                var itemName = ResolveBookingItemName(booking);
                NotificationService.Create(
                    ownerId.Value,
                    "OVERDUE_PAYMENT_PROOF_SUBMITTED",
                    "Overdue Payment Proof Submitted",
                    "The borrower uploaded proof of ₱" + amount.ToString("N2", CultureInfo.InvariantCulture) + " overdue payment for \"" + itemName + "\". Please verify and confirm receipt in My Rentals.",
                    "/MyRentals/Index");
            }
            return true;
        }

        public static bool ConfirmOverduePaymentReceived(ObjectId ownerId, string recordId, out string error)
        {
            EnsureIndexes();
            error = null;
            ObjectId id;
            if (!ObjectId.TryParse(recordId, out id))
            {
                error = "Invalid booking identifier.";
                return false;
            }

            var booking = ResolveParticipantBooking(id, ownerId, true);
            if (booking == null)
            {
                error = "Only the item lender can confirm overdue payment receipt.";
                return false;
            }

            var bookingId = ReadObjectId(booking.GetValue("bookingId", BsonNull.Value)) ?? id;
            var lateFeeDoc = MongoDatabase.LateFees.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId)).FirstOrDefault();
            var proofUrl = lateFeeDoc != null && lateFeeDoc.Contains("overduePaymentProofUrl") && !lateFeeDoc["overduePaymentProofUrl"].IsBsonNull
                ? lateFeeDoc["overduePaymentProofUrl"].ToString()
                : "";
            if (lateFeeDoc == null || String.IsNullOrWhiteSpace(proofUrl))
            {
                error = "The borrower must submit proof of overdue payment first.";
                return false;
            }
            if (lateFeeDoc.GetValue("overduePaymentConfirmed", false).ToBoolean())
            {
                error = "Overdue payment receipt has already been confirmed.";
                return false;
            }

            var amount = lateFeeDoc.GetValue("amount", BsonNull.Value).IsNumeric ? lateFeeDoc["amount"].ToDecimal() : 0m;
            var now = DateTime.UtcNow;
            var updated = MongoDatabase.LateFees.UpdateOne(
                Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) &
                Builders<BsonDocument>.Filter.Ne("overduePaymentConfirmed", true),
                Builders<BsonDocument>.Update
                    .Set("overduePaymentConfirmed", true)
                    .Set("overduePaymentStatus", "CONFIRMED")
                    .Set("overduePaymentConfirmedAt", now)
                    .Set("overduePaymentConfirmedBy", ownerId)
                    .Set("finalAmount", (double)amount)
                    .Set("status", "FINALIZED")
                    .Set("finalizedBy", ownerId)
                    .Set("finalizedAt", now)
                    .Set("updatedAt", now));
            if (updated.ModifiedCount != 1)
            {
                error = "Unable to confirm overdue payment. Refresh and try again.";
                return false;
            }

            var bookingConfirmUpdate = Builders<BsonDocument>.Update
                .Set("overduePaymentConfirmed", true)
                .Set("overduePaymentStatus", "CONFIRMED")
                .Set("overduePaymentConfirmedAt", now)
                .Set("updatedAt", now);
            MongoDatabase.Bookings.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId), bookingConfirmUpdate);
            MongoDatabase.Rentals.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId), bookingConfirmUpdate);

            AdminAccountabilityService.LogActivity(ownerId, "OVERDUE_PAYMENT_CONFIRMED", "LATE_FEE", bookingId,
                new BsonDocument { { "amount", (double)amount } });

            var borrowerId = ReadObjectId(booking.GetValue("borrowerId", booking.GetValue("renterId", BsonNull.Value)));
            if (borrowerId.HasValue && borrowerId.Value != ObjectId.Empty)
            {
                var itemName = ResolveBookingItemName(booking);
                NotificationService.Create(
                    borrowerId.Value,
                    "OVERDUE_PAYMENT_CONFIRMED",
                    "Overdue Payment Confirmed — Return Unlocked",
                    "Your ₱" + amount.ToString("N2", CultureInfo.InvariantCulture) + " overdue payment for \"" + itemName + "\" was confirmed. You can now click Return Item.",
                    "/BorrowedItems/Index");
            }
            return true;
        }

        private static BsonDocument ResolveParticipantBooking(ObjectId recordId, ObjectId userId, bool asOwner)
        {
            var participantFilter = asOwner
                ? (Builders<BsonDocument>.Filter.Eq("ownerId", userId) | Builders<BsonDocument>.Filter.Eq("ownerId", userId.ToString()))
                : (Builders<BsonDocument>.Filter.Eq("borrowerId", userId) | Builders<BsonDocument>.Filter.Eq("renterId", userId) |
                   Builders<BsonDocument>.Filter.Eq("borrowerId", userId.ToString()) | Builders<BsonDocument>.Filter.Eq("renterId", userId.ToString()));

            var booking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", recordId) & participantFilter).FirstOrDefault();
            if (booking != null) return booking;

            var rental = MongoDatabase.Rentals.Find(Builders<BsonDocument>.Filter.Eq("rentalId", recordId) & participantFilter).FirstOrDefault();
            if (rental != null)
            {
                var linkedId = ReadObjectId(rental.GetValue("bookingId", BsonNull.Value));
                if (linkedId.HasValue)
                {
                    var linked = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", linkedId.Value)).FirstOrDefault();
                    if (linked != null) return linked;
                }
                return rental;
            }
            return null;
        }

        private static double ResolveHourlyRate(BsonDocument booking, Models.ItemDocument item)
        {
            var fromItem = RentalPricing.GetHourlyRate(item == null ? null : item.RentalDetails);
            if (fromItem > 0d) return fromItem;
            var saved = Number(booking, "hourlyRate", Number(booking, "pricePerHour", 0d));
            if (saved > 0d) return saved;
            var fee = Number(booking, "estimatedFee", Number(booking, "rentalFee", Number(booking, "totalFee", 0d)));
            var rawDuration = Number(booking, "durationHours", 1);
            var effectiveHours = rawDuration == -3 ? (3d / 60d) : Math.Max(1, rawDuration);
            return effectiveHours > 0d ? fee / effectiveHours : 0d;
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

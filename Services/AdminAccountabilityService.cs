using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Models;

namespace UniShare.Services
{
    public static class AdminAccountabilityService
    {
        private static readonly string[] OpenDisputeStatuses = { "OPEN", "UNDER_REVIEW", "INFO_REQUESTED", "AWAITING_SETTLEMENT" };
        private static readonly string[] ResolvedDisputeStatuses = { "RESOLVED", "CLOSED" };
        private static readonly string[] BlockingRestrictionTypes = { "TEMPORARY_SUSPENSION", "PERMANENT_BAN" };

        public static void LogActivity(ObjectId actorId, string action, string entityType, ObjectId? entityId, BsonDocument details)
        {
            WriteAudit(actorId, action, entityType, entityId, details);
        }

        public static AdminDashboardViewModel GetDashboard()
        {
            ExpireOverdueRestrictions();
            ImportLegacyDisputes();

            var verifiedUsers = MongoDatabase.Users.CountDocuments(
                Builders<UserDocument>.Filter.Eq(x => x.Role, "STUDENT") &
                Builders<UserDocument>.Filter.Regex(x => x.VerificationStatus, new BsonRegularExpression("^APPROVED$", "i")) &
                Builders<UserDocument>.Filter.Regex(x => x.Status, new BsonRegularExpression("^ACTIVE$", "i")));
            var totalListedItems = MongoDatabase.Items.CountDocuments(Builders<ItemDocument>.Filter.Empty);
            var approvedItems = MongoDatabase.Items.CountDocuments(
                Builders<ItemDocument>.Filter.Regex(x => x.ApprovalStatus, new BsonRegularExpression("^APPROVED$", "i")));
            var pendingUsers = MongoDatabase.Users.CountDocuments(
                Builders<UserDocument>.Filter.Eq(x => x.Role, "STUDENT") &
                (Builders<UserDocument>.Filter.Regex(x => x.VerificationStatus, new BsonRegularExpression("^PENDING$", "i")) |
                 Builders<UserDocument>.Filter.Exists("verificationStatus", false) |
                 Builders<UserDocument>.Filter.Eq(x => x.VerificationStatus, null) |
                 Builders<UserDocument>.Filter.Eq(x => x.VerificationStatus, "")));
            var pendingItems = MongoDatabase.Items.CountDocuments(
                Builders<ItemDocument>.Filter.Regex(x => x.ApprovalStatus, new BsonRegularExpression("^PENDING$", "i")) |
                Builders<ItemDocument>.Filter.Exists("approvalStatus", false) |
                Builders<ItemDocument>.Filter.Eq(x => x.ApprovalStatus, null) |
                Builders<ItemDocument>.Filter.Eq(x => x.ApprovalStatus, ""));

            var bookingsPending = CountByStatus(MongoDatabase.Bookings, "PENDING", "REQUESTED");
            var bookingsAccepted = CountByStatus(MongoDatabase.Bookings, "ACCEPTED", "APPROVED");
            var bookingsOngoing = CountByStatus(MongoDatabase.Bookings, "ONGOING", "ACTIVE");
            var bookingsCompleted = CountByStatus(MongoDatabase.Bookings, "COMPLETED", "COMPLETE", "RETURNED");
            var bookingsCancelled = CountByStatus(MongoDatabase.Bookings, "CANCELLED", "CANCELED", "DECLINED", "REJECTED", "EXPIRED", "FAILED");
            var bookingsOverdue = CountByStatus(MongoDatabase.Bookings, "OVERDUE");
            var bookingsReturnRequested = CountByStatus(MongoDatabase.Bookings, "RETURN_REQUESTED", "RETURN PENDING");
            var totalBookings = MongoDatabase.Bookings.CountDocuments(Builders<BsonDocument>.Filter.Empty);
            var knownBookingStatuses = bookingsPending + bookingsAccepted + bookingsOngoing + bookingsCompleted + bookingsCancelled + bookingsOverdue + bookingsReturnRequested;
            var bookingsOther = Math.Max(0, totalBookings - knownBookingStatuses);
            var activeBookings = bookingsAccepted + bookingsOngoing + bookingsOverdue + bookingsReturnRequested;

            var rentalsPending = CountByStatus(MongoDatabase.Rentals, "PENDING", "REQUESTED");
            var rentalsAccepted = CountByStatus(MongoDatabase.Rentals, "ACCEPTED", "APPROVED");
            var rentalsOngoing = CountByStatus(MongoDatabase.Rentals, "ONGOING", "ACTIVE");
            var rentalsCompleted = CountByStatus(MongoDatabase.Rentals, "COMPLETED", "COMPLETE", "RETURNED");
            var rentalsLate = CountByStatus(MongoDatabase.Rentals, "OVERDUE");
            var rentalsCancelled = CountByStatus(MongoDatabase.Rentals, "CANCELLED", "CANCELED", "DECLINED", "REJECTED", "EXPIRED", "FAILED");
            var totalRentals = MongoDatabase.Rentals.CountDocuments(Builders<BsonDocument>.Filter.Empty);
            var knownRentalStatuses = rentalsPending + rentalsAccepted + rentalsOngoing + rentalsCompleted + rentalsLate + rentalsCancelled;
            var rentalsOther = Math.Max(0, totalRentals - knownRentalStatuses);

            var paymentsPaid = CountByStatus(MongoDatabase.Payments, "PAID");
            var paymentsUnpaid = CountByStatus(MongoDatabase.Payments, "UNPAID");
            var paymentsPending = CountByStatus(MongoDatabase.Payments, "PENDING");
            var paymentsDisputed = CountByStatus(MongoDatabase.Payments, "DISPUTED");
            var paymentsRefunded = CountByStatus(MongoDatabase.Payments, "REFUNDED");
            var totalPayments = MongoDatabase.Payments.CountDocuments(Builders<BsonDocument>.Filter.Empty);
            var knownPaymentStatuses = paymentsPaid + paymentsUnpaid + paymentsPending + paymentsDisputed + paymentsRefunded;
            var paymentsOther = Math.Max(0, totalPayments - knownPaymentStatuses);

            var openDisputes = CountByStatus(MongoDatabase.Disputes, OpenDisputeStatuses);
            var resolvedDisputes = CountByStatus(MongoDatabase.Disputes, ResolvedDisputeStatuses);
            var totalDisputes = MongoDatabase.Disputes.CountDocuments(Builders<BsonDocument>.Filter.Empty);
            var otherDisputes = Math.Max(0, totalDisputes - openDisputes - resolvedDisputes);
            var pendingNoShowReports = CountByStatus(MongoDatabase.NoShowIncidents, "PENDING");
            var totalNoShowReports = MongoDatabase.NoShowIncidents.CountDocuments(Builders<BsonDocument>.Filter.Empty);
            var reportedReviews = MongoDatabase.Ratings.CountDocuments(
                Builders<BsonDocument>.Filter.Eq("isReported", true));

            var recent = MongoDatabase.AuditLogs.Find(Builders<AuditLogDocument>.Filter.Empty).SortByDescending(x => x.CreatedAt).Limit(8).ToList();
            return new AdminDashboardViewModel
            {
                RegisteredUsers = MongoDatabase.Users.CountDocuments(Builders<UserDocument>.Filter.Empty),
                VerifiedUsers = verifiedUsers,
                TotalListedItems = totalListedItems,
                ApprovedItems = approvedItems,
                PendingUserApprovals = pendingUsers,
                PendingItemApprovals = pendingItems,
                PendingApprovals = pendingUsers + pendingItems,
                ActiveBookings = activeBookings,
                BookingsPending = bookingsPending,
                BookingsAccepted = bookingsAccepted,
                BookingsOngoing = bookingsOngoing,
                BookingsCompleted = bookingsCompleted,
                BookingsCancelled = bookingsCancelled,
                BookingsOverdue = bookingsOverdue,
                BookingsReturnRequested = bookingsReturnRequested,
                TotalTrackedBookings = totalBookings,
                BookingsOther = bookingsOther,
                RentalsPending = rentalsPending,
                RentalsAccepted = rentalsAccepted,
                RentalsOngoing = rentalsOngoing,
                RentalsCompleted = rentalsCompleted,
                RentalsLate = rentalsLate,
                RentalsCancelled = rentalsCancelled,
                TotalTrackedRentals = totalRentals,
                RentalsOther = rentalsOther,
                PaymentsPaid = paymentsPaid,
                PaymentsUnpaid = paymentsUnpaid,
                PaymentsPending = paymentsPending,
                PaymentsDisputed = paymentsDisputed,
                PaymentsRefunded = paymentsRefunded,
                TotalTrackedPayments = totalPayments,
                PaymentsOther = paymentsOther,
                OpenDisputes = openDisputes,
                ResolvedDisputes = resolvedDisputes,
                TotalDisputes = totalDisputes,
                OtherDisputes = otherDisputes,
                PendingNoShowReports = pendingNoShowReports,
                TotalNoShowReports = totalNoShowReports,
                ReportedReviews = reportedReviews,
                TotalReportedConcerns = totalNoShowReports + reportedReviews,
                ActiveRestrictions = MongoDatabase.AccountRestrictions.CountDocuments(
                    Builders<BsonDocument>.Filter.Regex("status", new BsonRegularExpression("^ACTIVE$", "i")) &
                    Builders<BsonDocument>.Filter.Regex("type", new BsonRegularExpression("^(?:" + String.Join("|", BlockingRestrictionTypes.Select(Regex.Escape)) + ")$", "i"))),
                RecentActivity = recent.Select(ToAuditRow).ToList()
            };
        }

        private static long CountByStatus(IMongoCollection<BsonDocument> collection, params string[] statuses)
        {
            var pattern = "^(?:" + String.Join("|", statuses.Select(Regex.Escape)) + ")$";
            return collection.CountDocuments(Builders<BsonDocument>.Filter.Regex("status", new BsonRegularExpression(pattern, "i")));
        }

        public static IList<DisputeViewModel> GetDisputes()
        {
            ImportLegacyDisputes();
            return MongoDatabase.Disputes.Find(Builders<BsonDocument>.Filter.Empty).SortByDescending(x => x["createdAt"]).Limit(500).ToList().Select(ToDispute).ToList();
        }

        public static DisputeViewModel GetDispute(string id)
        {
            ObjectId disputeId;
            if (!ObjectId.TryParse(id, out disputeId)) return null;
            var doc = MongoDatabase.Disputes.Find(Builders<BsonDocument>.Filter.Eq("disputeId", disputeId)).FirstOrDefault();
            return doc == null ? null : ToDispute(doc);
        }

        public static bool UpdateDispute(string id, ObjectId adminId, string decision, string notes, string adjudication = null, bool applyDamageFine = false, decimal? damageFineAmount = null, string overrideReason = null)
        {
            ObjectId disputeId;
            var status = (decision ?? "").Trim().ToUpperInvariant();
            if (!ObjectId.TryParse(id, out disputeId) || !new[] { "UNDER_REVIEW", "INFO_REQUESTED", "ISSUE_RULING", "RESOLVED" }.Contains(status)) return false;
            if (notes != null && notes.Length > 1500) notes = notes.Substring(0, 1500);
            var dispute = MongoDatabase.Disputes.Find(Builders<BsonDocument>.Filter.Eq("disputeId", disputeId)).FirstOrDefault();
            var currentStatus = ReadString(dispute, "status").Trim().ToUpperInvariant();
            if (dispute == null || !OpenDisputeStatuses.Contains(currentStatus)) return false;

            if (currentStatus == "AWAITING_SETTLEMENT" && status != "RESOLVED") return false;
            if (currentStatus != "AWAITING_SETTLEMENT" && status == "RESOLVED") return false;

            var now = DateTime.UtcNow;
            var bookingId = ReadObjectId(dispute, "bookingId");
            BsonDocument booking = null;
            if (bookingId.HasValue) booking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value)).FirstOrDefault();

            var ownerId = booking == null ? (ObjectId?)null : ReadObjectId(booking, "ownerId");
            var borrowerId = booking == null ? (ObjectId?)null : (ReadObjectId(booking, "borrowerId") ?? ReadObjectId(booking, "renterId"));
            var reporterId = ReadObjectId(dispute, "reporterId") ?? ReadObjectId(dispute, "reportedBy");
            var respondentId = ReadObjectId(dispute, "respondentId");
            if (!respondentId.HasValue && booking != null && reporterId.HasValue)
                respondentId = reporterId == ownerId ? borrowerId : ownerId;

            var itemName = ReadString(dispute, "itemName");
            if (String.IsNullOrWhiteSpace(itemName) && booking != null) itemName = ReadString(booking, "itemName", "your rental item");
            if (String.IsNullOrWhiteSpace(itemName)) itemName = "your rental item";

            var replacementValue = ReadDecimal(booking, "replacementValue");
            if (replacementValue <= 0m && booking != null)
            {
                var itemId = ReadObjectId(booking, "itemId");
                var item = itemId.HasValue ? MongoDatabase.Items.Find(x => x.ItemId == itemId.Value).FirstOrDefault() : null;
                if (item != null && item.RentalDetails != null) replacementValue = item.RentalDetails.ReplacementValue;
            }

            var payment = bookingId.HasValue
                ? MongoDatabase.Payments.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value)).FirstOrDefault()
                : null;
            var paymentWasPaid = payment != null && (
                String.Equals(ReadString(payment, "status"), "PAID", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(ReadString(payment, "previousStatus"), "PAID", StringComparison.OrdinalIgnoreCase) ||
                payment.Contains("paidAt") ||
                payment.Contains("confirmedAt"));

            decimal baseFee = 0m;
            if (payment != null && payment.GetValue("amount", BsonNull.Value).IsNumeric)
                baseFee = payment["amount"].ToDecimal();
            if (baseFee <= 0m && booking != null)
            {
                foreach (var k in new[] { "estimatedFee", "rentalFee", "totalFee", "totalAmount" })
                {
                    var feeVal = booking.GetValue(k, BsonNull.Value);
                    if (feeVal.IsNumeric) { baseFee = feeVal.ToDecimal(); break; }
                }
            }
            if (baseFee <= 0m && booking != null)
            {
                var rate = ReadDecimal(booking, "pricePerHour");
                var hrs = ReadDecimal(booking, "durationHours");
                if (rate > 0m && hrs != 0m)
                {
                    baseFee = hrs == -3m ? Math.Round(rate * (3m / 60m), 2, MidpointRounding.AwayFromZero) : Math.Round(rate * hrs, 2, MidpointRounding.AwayFromZero);
                }
            }

            if (status == "RESOLVED")
            {
                var existingSettlementType = ReadString(dispute, "settlementType", "NONE").Trim().ToUpperInvariant();
                var existingSettlementStatus = ReadString(dispute, "settlementStatus", "NOT_REQUIRED").Trim().ToUpperInvariant();
                var existingDueAt = ReadNullableDate(dispute, "settlementDueAt");
                if (existingSettlementStatus == "PENDING_SETTLEMENT" && existingDueAt.HasValue && now >= existingDueAt.Value)
                {
                    existingSettlementStatus = "OVERDUE";
                }

                var payerId = existingSettlementType == "DAMAGE_FINE" ? borrowerId : (existingSettlementType == "REFUND" ? ownerId : (ObjectId?)null);
                var rulingIssuedAt = ReadNullableDate(dispute, "rulingIssuedAt") ?? ReadNullableDate(dispute, "updatedAt");
                var canForceClose = existingSettlementStatus == "OVERDUE" && HasPayerRestriction(payerId, rulingIssuedAt);
                var canResolve = existingSettlementStatus == "SETTLED" || existingSettlementStatus == "NOT_REQUIRED" || existingSettlementType == "NONE" || canForceClose;
                if (!canResolve) return false;

                var existingRuling = NormalizeAdjudication(ReadString(dispute, "adjudication", null), ReadString(dispute, "adminNotes", null));
                if (String.IsNullOrEmpty(existingRuling)) existingRuling = "MUTUAL_ACCORD";
                var existingFullReplacement = Bool(dispute, "isDamageFineApplied") && replacementValue > 0m && ReadDecimal(dispute, "damageFineAmount") >= replacementValue;

                var resolveNotes = String.IsNullOrWhiteSpace(notes) ? ReadString(dispute, "adminNotes", "") : notes.Trim();
                if (resolveNotes != null && resolveNotes.Length > 1500) resolveNotes = resolveNotes.Substring(0, 1500);

                var resolveEvt = new BsonDocument
                {
                    { "action", "RESOLVED" },
                    { "adjudication", existingRuling },
                    { "notes", resolveNotes ?? "" },
                    { "adminId", adminId },
                    { "createdAt", now },
                    { "settlementStatus", existingSettlementStatus },
                    { "forceClosed", canForceClose }
                };
                var resolveUpdate = Builders<BsonDocument>.Update
                    .Set("status", "RESOLVED")
                    .Set("settlementStatus", existingSettlementStatus)
                    .Set("resolvedAt", now)
                    .Set("resolvedBy", adminId)
                    .Set("updatedAt", now)
                    .Set("reviewedBy", adminId)
                    .Push("events", resolveEvt);
                if (!String.IsNullOrWhiteSpace(notes))
                    resolveUpdate = resolveUpdate.Set("adminNotes", resolveNotes);

                var resolvedOk = MongoDatabase.Disputes.UpdateOne(
                    Builders<BsonDocument>.Filter.Eq("disputeId", disputeId) & Builders<BsonDocument>.Filter.Eq("status", "AWAITING_SETTLEMENT"),
                    resolveUpdate).ModifiedCount == 1;
                if (!resolvedOk) return false;

                FinalizeDisputeBookingAndItem(booking, bookingId, existingRuling, paymentWasPaid, existingFullReplacement, now);
                WriteAudit(adminId, "DISPUTE_RESOLVED", "DISPUTE", disputeId, new BsonDocument
                {
                    { "adjudication", existingRuling },
                    { "settlementStatus", existingSettlementStatus },
                    { "forceClosed", canForceClose },
                    { "notes", resolveNotes ?? "" }
                });

                var closeSuffix = String.IsNullOrWhiteSpace(notes) ? "" : " Admin notes: " + notes.Trim();
                NotifyDisputeResolution(existingRuling, paymentWasPaid, itemName, closeSuffix, ownerId, borrowerId, reporterId, respondentId);
                return true;
            }

            if (status == "ISSUE_RULING")
            {
                var rulingUsed = NormalizeAdjudication(adjudication, notes);
                if (String.IsNullOrEmpty(rulingUsed)) return false;

                var disputeCategory = ReadString(dispute, "category");
                var notReturned = IsNotReturned(disputeCategory);
                overrideReason = (overrideReason ?? "").Trim();
                // Not-returned disputes always carry a replacement fee when ruled for the lender; only a documented override may waive it.
                if (notReturned && rulingUsed == "FAVOR_LENDER")
                {
                    var hasPositiveFine = replacementValue > 0m && (!damageFineAmount.HasValue || damageFineAmount.Value > 0m);
                    if (!hasPositiveFine && overrideReason.Length < 10) return false;
                    if (hasPositiveFine) applyDamageFine = true;
                }
                if (overrideReason.Length > 0)
                    notes = (String.IsNullOrWhiteSpace(notes) ? "" : notes.Trim() + " ") + "Override reason: " + overrideReason;
                var fineEligible = (IsItemDamage(disputeCategory) || notReturned) &&
                    (rulingUsed == "FAVOR_LENDER" || rulingUsed == "MUTUAL_ACCORD") && applyDamageFine && replacementValue > 0m;
                var requestedFine = damageFineAmount.HasValue && damageFineAmount.Value > 0m
                    ? damageFineAmount.Value
                    : (rulingUsed == "FAVOR_LENDER" ? replacementValue : replacementValue / 2m);
                var assessedDamageFine = fineEligible
                    ? Math.Round(Math.Min(Math.Max(requestedFine, 0m), replacementValue), 2, MidpointRounding.AwayFromZero)
                    : 0m;
                var fullReplacementAssessed = fineEligible && assessedDamageFine >= replacementValue;
                if (fineEligible && assessedDamageFine > 0m)
                {
                    var fineNote = "Damage fine assessed at replacement value: ₱" + assessedDamageFine.ToString("N2", CultureInfo.InvariantCulture) + ".";
                    notes = String.IsNullOrWhiteSpace(notes) ? fineNote : notes.Trim() + " " + fineNote;
                }
                if (notes != null && notes.Length > 1500) notes = notes.Substring(0, 1500);

                string settlementType = "NONE";
                decimal settlementAmount = 0m;
                string settlementStatus = "NOT_REQUIRED";
                DateTime? settlementDueAt = null;
                if (fineEligible && assessedDamageFine > 0m)
                {
                    settlementType = "DAMAGE_FINE";
                    settlementAmount = assessedDamageFine;
                    settlementStatus = "PENDING_SETTLEMENT";
                    settlementDueAt = now.AddHours(72);
                }
                else if (rulingUsed == "FAVOR_BORROWER" && paymentWasPaid && baseFee > 0m)
                {
                    settlementType = "REFUND";
                    settlementAmount = Math.Round(baseFee, 2, MidpointRounding.AwayFromZero);
                    settlementStatus = "PENDING_SETTLEMENT";
                    settlementDueAt = now.AddHours(72);
                }
                else if (rulingUsed == "MUTUAL_ACCORD" && paymentWasPaid && baseFee > 0m)
                {
                    settlementType = "REFUND";
                    settlementAmount = Math.Round(baseFee * 0.5m, 2, MidpointRounding.AwayFromZero);
                    settlementStatus = "PENDING_SETTLEMENT";
                    settlementDueAt = now.AddHours(72);
                }

                var requiresSettlement = settlementStatus == "PENDING_SETTLEMENT";
                var nextDisputeStatus = requiresSettlement ? "AWAITING_SETTLEMENT" : "RESOLVED";

                var rulingEvt = new BsonDocument
                {
                    { "action", nextDisputeStatus },
                    { "adjudication", rulingUsed },
                    { "notes", notes ?? "" },
                    { "adminId", adminId },
                    { "createdAt", now },
                    { "damageFineAmount", fineEligible ? (BsonValue)Convert.ToDouble(assessedDamageFine) : BsonNull.Value },
                    { "isDamageFineApplied", fineEligible },
                    { "settlementType", settlementType },
                    { "settlementAmount", Convert.ToDouble(settlementAmount) },
                    { "settlementStatus", settlementStatus },
                    { "settlementDueAt", settlementDueAt.HasValue ? (BsonValue)settlementDueAt.Value : BsonNull.Value }
                };

                var rulingUpdate = Builders<BsonDocument>.Update
                    .Set("status", nextDisputeStatus)
                    .Set("adjudication", rulingUsed)
                    .Set("adminNotes", notes ?? "")
                    .Set("rulingIssuedAt", now)
                    .Set("rulingIssuedBy", adminId)
                    .Set("updatedAt", now)
                    .Set("reviewedBy", adminId)
                    .Set("damageFineAmount", fineEligible ? (BsonValue)Convert.ToDouble(assessedDamageFine) : BsonNull.Value)
                    .Set("isDamageFineApplied", fineEligible)
                    .Set("settlementType", settlementType)
                    .Set("settlementAmount", Convert.ToDouble(settlementAmount))
                    .Set("settlementStatus", settlementStatus)
                    .Set("settlementDueAt", settlementDueAt.HasValue ? (BsonValue)settlementDueAt.Value : BsonNull.Value)
                    .Set("settlementProofUrls", new BsonArray())
                    .Set("payerSettlementConfirmed", false)
                    .Set("recipientSettlementConfirmed", false)
                    .Unset("payerSettlementConfirmedAt")
                    .Unset("recipientSettlementConfirmedAt")
                    .Set("settledAt", BsonNull.Value)
                    .Push("events", rulingEvt);
                if (!requiresSettlement)
                {
                    rulingUpdate = rulingUpdate.Set("resolvedAt", now).Set("resolvedBy", adminId);
                }

                var changedRuling = MongoDatabase.Disputes.UpdateOne(
                    Builders<BsonDocument>.Filter.Eq("disputeId", disputeId) &
                    Builders<BsonDocument>.Filter.In("status", new[] { "OPEN", "UNDER_REVIEW", "INFO_REQUESTED" }),
                    rulingUpdate).ModifiedCount == 1;
                if (!changedRuling) return false;

                if (bookingId.HasValue)
                {
                    ApplyRulingPaymentEffects(disputeId, bookingId.Value, adminId, rulingUsed, payment, paymentWasPaid, fineEligible, baseFee, notes, now);

                    if (requiresSettlement)
                    {
                        var bookingRulingUpdate = Builders<BsonDocument>.Update
                            .Set("disputeAdjudication", rulingUsed)
                            .Set("disputeRulingAt", now)
                            .Set("updatedAt", now);
                        MongoDatabase.Bookings.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value), bookingRulingUpdate);
                        MongoDatabase.Rentals.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value), bookingRulingUpdate);

                        if ((fullReplacementAssessed || (notReturned && fineEligible)) && booking != null)
                        {
                            var itemValue = booking.GetValue("itemId", BsonNull.Value);
                            if (itemValue.IsObjectId)
                            {
                                MongoDatabase.Items.UpdateOne(
                                    x => x.ItemId == itemValue.AsObjectId,
                                    Builders<ItemDocument>.Update.Set(x => x.AvailabilityStatus, notReturned ? "UNAVAILABLE" : "DAMAGED").Set(x => x.UpdatedAt, now));
                            }
                        }
                    }
                    else
                    {
                        FinalizeDisputeBookingAndItem(booking, bookingId, rulingUsed, paymentWasPaid, fullReplacementAssessed, now);
                    }
                }

                WriteAudit(adminId, requiresSettlement ? "DISPUTE_RULING_ISSUED" : "DISPUTE_RESOLVED", "DISPUTE", disputeId, new BsonDocument
                {
                    { "adjudication", rulingUsed },
                    { "damageFineAmount", fineEligible ? (BsonValue)assessedDamageFine : BsonNull.Value },
                    { "isDamageFineApplied", fineEligible },
                    { "settlementType", settlementType },
                    { "settlementAmount", settlementAmount },
                    { "notes", notes ?? "" }
                });

                var noteSuffix = String.IsNullOrWhiteSpace(notes) ? "" : " Admin notes: " + notes.Trim();
                if (requiresSettlement)
                {
                    NotifyRulingIssued(rulingUsed, settlementType, settlementAmount, settlementDueAt.Value, itemName, noteSuffix, ownerId, borrowerId);
                    if (fineEligible && assessedDamageFine > 0m && borrowerId.HasValue && borrowerId.Value != ObjectId.Empty)
                    {
                        NotificationService.Create(
                            borrowerId.Value,
                            "DAMAGE_FINE_ASSESSED",
                            "Replacement Fine Assessed",
                            "An assessed replacement fine of ₱" + assessedDamageFine.ToString("N2", CultureInfo.InvariantCulture) + " was applied to the damage dispute for \"" + itemName + "\". Please submit settlement proof within 72 hours.",
                            "/BorrowedItems/Index");
                    }
                }
                else
                {
                    NotifyDisputeResolution(rulingUsed, paymentWasPaid, itemName, noteSuffix, ownerId, borrowerId, reporterId, respondentId);
                }

                return true;
            }

            // UNDER_REVIEW or INFO_REQUESTED
            var statusEvt = new BsonDocument
            {
                { "action", status },
                { "adjudication", BsonNull.Value },
                { "notes", notes ?? "" },
                { "adminId", adminId },
                { "createdAt", now }
            };
            var statusUpdate = Builders<BsonDocument>.Update
                .Set("status", status)
                .Set("adminNotes", notes ?? "")
                .Set("updatedAt", now)
                .Set("reviewedBy", adminId)
                .Push("events", statusEvt);

            var statusChanged = MongoDatabase.Disputes.UpdateOne(
                Builders<BsonDocument>.Filter.Eq("disputeId", disputeId) &
                Builders<BsonDocument>.Filter.In("status", new[] { "OPEN", "UNDER_REVIEW", "INFO_REQUESTED" }),
                statusUpdate).ModifiedCount == 1;
            if (!statusChanged) return false;

            WriteAudit(adminId, "DISPUTE_" + status, "DISPUTE", disputeId, new BsonDocument { { "notes", notes ?? "" } });
            var infoNoteSuffix = String.IsNullOrWhiteSpace(notes) ? "" : " Admin notes: " + notes.Trim();
            string notifTitle = status == "INFO_REQUESTED" ? "Additional Dispute Information Requested" : "Dispute Under Review";
            string notifBody = status == "INFO_REQUESTED"
                ? "An administrator requested additional details regarding the dispute for \"" + itemName + "\"." + infoNoteSuffix
                : "An administrator is now reviewing the dispute for \"" + itemName + "\"." + infoNoteSuffix;
            foreach (var target in new[] { reporterId, respondentId }.Where(x => x.HasValue && x.Value != ObjectId.Empty).Select(x => x.Value).Distinct())
            {
                var targetIsBorrower = borrowerId.HasValue && target == borrowerId.Value;
                NotificationService.Create(target, "DISPUTE_" + status, notifTitle, notifBody, targetIsBorrower ? "/BorrowedItems/Index" : "/MyRentals/Index");
            }
            return true;
        }

        private static bool HasPayerRestriction(ObjectId? payerId, DateTime? sinceUtc)
        {
            if (!payerId.HasValue || payerId.Value == ObjectId.Empty) return false;
            var now = DateTime.UtcNow;
            var records = MongoDatabase.AccountRestrictions
                .Find(Builders<BsonDocument>.Filter.Eq("userId", payerId.Value))
                .ToList();
            return records.Any(x =>
            {
                if (!IsRestrictionCurrent(x, now)) return false;
                var type = ReadString(x, "type").ToUpperInvariant();
                if (BlockingRestrictionTypes.Contains(type)) return true;
                var created = ReadNullableDate(x, "createdAt");
                return sinceUtc.HasValue && created.HasValue && created.Value >= sinceUtc.Value.AddMinutes(-1);
            });
        }

        private static void ApplyRulingPaymentEffects(
            ObjectId disputeId,
            ObjectId bookingId,
            ObjectId adminId,
            string rulingUsed,
            BsonDocument payment,
            bool paymentWasPaid,
            bool fineEligible,
            decimal baseFee,
            string notes,
            DateTime now)
        {
            if (rulingUsed == "FAVOR_BORROWER")
            {
                var refundReason = String.IsNullOrWhiteSpace(notes)
                    ? "Dispute adjudicated in favor of borrower."
                    : notes.Trim();
                if (refundReason.Length > 500) refundReason = refundReason.Substring(0, 500);

                if (payment != null)
                {
                    if (paymentWasPaid)
                    {
                        PaymentFeeService.Refund(bookingId.ToString(), adminId, refundReason);
                        MongoDatabase.Payments.UpdateOne(
                            Builders<BsonDocument>.Filter.Eq("paymentId", payment["paymentId"]),
                            Builders<BsonDocument>.Update
                                .Set("adjudication", "FAVOR_BORROWER")
                                .Set("refundedAmount", Math.Round(baseFee, 2, MidpointRounding.AwayFromZero))
                                .Set("updatedAt", now));
                    }
                    else
                    {
                        MongoDatabase.Payments.UpdateOne(
                            Builders<BsonDocument>.Filter.Eq("paymentId", payment["paymentId"]),
                            Builders<BsonDocument>.Update
                                .Set("status", "VOIDED")
                                .Set("voidedAt", now)
                                .Set("voidReason", "DISPUTE_FAVOR_BORROWER")
                                .Set("adjudication", "FAVOR_BORROWER")
                                .Set("updatedAt", now));
                        WriteAudit(adminId, "PAYMENT_VOIDED_BY_DISPUTE", "PAYMENT", bookingId,
                            new BsonDocument { { "disputeId", disputeId }, { "adjudication", "FAVOR_BORROWER" } });
                    }
                }

                MongoDatabase.LateFees.UpdateMany(
                    Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) &
                    Builders<BsonDocument>.Filter.Eq("status", "ESTIMATED"),
                    Builders<BsonDocument>.Update.Set("finalAmount", 0d).Set("status", "FINALIZED")
                        .Set("finalizedBy", adminId).Set("finalizedAt", now)
                        .Set("finalizationNotes", "Waived due to dispute ruling in favor of borrower.")
                        .Set("updatedAt", now));
                return;
            }

            if (rulingUsed == "FAVOR_LENDER")
            {
                if (payment != null)
                {
                    var payUpdate = Builders<BsonDocument>.Update
                        .Set("status", "PAID")
                        .Set("adjudication", "FAVOR_LENDER")
                        .Set("settledInFavorOf", "LENDER")
                        .Set("settledBy", adminId)
                        .Set("settledAt", now)
                        .Set("updatedAt", now)
                        .Unset("voidedAt")
                        .Unset("voidReason");
                    if (!payment.Contains("paidAt")) payUpdate = payUpdate.Set("paidAt", now);
                    if (!payment.Contains("confirmedAt")) payUpdate = payUpdate.Set("confirmedAt", now);
                    if (!payment.Contains("confirmedBy")) payUpdate = payUpdate.Set("confirmedBy", adminId);
                    MongoDatabase.Payments.UpdateOne(Builders<BsonDocument>.Filter.Eq("paymentId", payment["paymentId"]), payUpdate);
                    WriteAudit(adminId, "PAYMENT_SETTLED_FAVOR_LENDER", "PAYMENT", bookingId,
                        new BsonDocument { { "disputeId", disputeId }, { "adjudication", "FAVOR_LENDER" } });
                }
                return;
            }

            if (payment != null)
            {
                if (!fineEligible && !paymentWasPaid)
                {
                    MongoDatabase.Payments.UpdateOne(
                        Builders<BsonDocument>.Filter.Eq("paymentId", payment["paymentId"]),
                        Builders<BsonDocument>.Update
                            .Set("status", "VOIDED")
                            .Set("voidedAt", now)
                            .Set("voidReason", "DISPUTE_MUTUAL_ACCORD")
                            .Set("adjudication", "MUTUAL_ACCORD")
                            .Set("updatedAt", now));
                    WriteAudit(adminId, "PAYMENT_VOIDED_BY_DISPUTE", "PAYMENT", bookingId,
                        new BsonDocument { { "disputeId", disputeId }, { "adjudication", "MUTUAL_ACCORD" } });
                }
                else if (!fineEligible && paymentWasPaid)
                {
                    var splitRefund = Math.Round(baseFee * 0.5m, 2, MidpointRounding.AwayFromZero);
                    var refundReason = String.IsNullOrWhiteSpace(notes) ? "Split / Mutual Accord 50% refund." : notes.Trim();
                    if (refundReason.Length > 500) refundReason = refundReason.Substring(0, 500);
                    MongoDatabase.Payments.UpdateOne(
                        Builders<BsonDocument>.Filter.Eq("paymentId", payment["paymentId"]),
                        Builders<BsonDocument>.Update
                            .Set("status", "PARTIALLY_REFUNDED")
                            .Set("refundedAmount", splitRefund)
                            .Set("refundReason", refundReason)
                            .Set("refundedAt", now)
                            .Set("refundedBy", adminId)
                            .Set("adjudication", "MUTUAL_ACCORD")
                            .Set("settledBy", adminId)
                            .Set("settledAt", now)
                            .Set("updatedAt", now));
                    WriteAudit(adminId, "PAYMENT_PARTIAL_REFUND_BY_DISPUTE", "PAYMENT", bookingId,
                        new BsonDocument { { "disputeId", disputeId }, { "adjudication", "MUTUAL_ACCORD" }, { "refundedAmount", splitRefund } });
                }
                else if (String.Equals(ReadString(payment, "status"), "DISPUTED", StringComparison.OrdinalIgnoreCase))
                {
                    MongoDatabase.Payments.UpdateOne(
                        Builders<BsonDocument>.Filter.Eq("paymentId", payment["paymentId"]),
                        Builders<BsonDocument>.Update
                            .Set("status", paymentWasPaid ? "PAID" : "UNPAID")
                            .Set("adjudication", "MUTUAL_ACCORD")
                            .Set("settledBy", adminId)
                            .Set("settledAt", now)
                            .Set("updatedAt", now));
                }
            }
        }

        private static void FinalizeDisputeBookingAndItem(
            BsonDocument booking,
            ObjectId? bookingId,
            string rulingUsed,
            bool paymentWasPaid,
            bool fullReplacementAssessed,
            DateTime now)
        {
            if (!bookingId.HasValue) return;
            var targetBookingStatus = (rulingUsed == "FAVOR_BORROWER" && !paymentWasPaid && booking != null && !Bool(booking, "handoverConfirmed"))
                ? "CANCELLED"
                : "COMPLETED";
            var bookingUpdate = Builders<BsonDocument>.Update
                .Set("status", targetBookingStatus)
                .Set("disputeAdjudication", rulingUsed)
                .Set("disputeResolvedAt", now)
                .Set("updatedAt", now);
            bookingUpdate = targetBookingStatus == "CANCELLED"
                ? bookingUpdate.Set("cancelledAt", now).Set("cancelReason", "DISPUTE_FAVOR_BORROWER")
                : bookingUpdate.Set("completedAt", now);

            MongoDatabase.Bookings.UpdateOne(
                Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value) & Builders<BsonDocument>.Filter.Eq("status", "DISPUTED"),
                bookingUpdate);
            MongoDatabase.Rentals.UpdateOne(
                Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value) & Builders<BsonDocument>.Filter.Eq("status", "DISPUTED"),
                bookingUpdate);

            var itemValue = booking == null ? BsonNull.Value : booking.GetValue("itemId", BsonNull.Value);
            if (itemValue.IsObjectId)
            {
                if (fullReplacementAssessed)
                {
                    MongoDatabase.Items.UpdateOne(
                        x => x.ItemId == itemValue.AsObjectId,
                        Builders<ItemDocument>.Update.Set(x => x.AvailabilityStatus, "DAMAGED").Set(x => x.UpdatedAt, now));
                }
                else
                {
                    MongoDatabase.Items.UpdateOne(
                        x => x.ItemId == itemValue.AsObjectId && x.AvailabilityStatus == "RENTED",
                        Builders<ItemDocument>.Update.Set(x => x.AvailabilityStatus, "AVAILABLE").Set(x => x.UpdatedAt, now));
                }
            }
        }

        private static void NotifyRulingIssued(
            string rulingUsed,
            string settlementType,
            decimal settlementAmount,
            DateTime dueAt,
            string itemName,
            string noteSuffix,
            ObjectId? ownerId,
            ObjectId? borrowerId)
        {
            var dueText = dueAt.ToLocalTime().ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture);
            var amtText = "₱" + settlementAmount.ToString("N2", CultureInfo.InvariantCulture);
            var rulingLabel = rulingUsed == "FAVOR_BORROWER" ? "Favor Borrower"
                : (rulingUsed == "FAVOR_LENDER" ? "Favor Lender" : "Split / Mutual Accord");

            if (settlementType == "DAMAGE_FINE")
            {
                if (borrowerId.HasValue && borrowerId.Value != ObjectId.Empty)
                {
                    NotificationService.Create(
                        borrowerId.Value,
                        "DISPUTE_RULING_ISSUED",
                        "Dispute Ruling Issued — Settlement Due",
                        "Admin issued a \"" + rulingLabel + "\" ruling for \"" + itemName + "\". Pay the " + amtText + " damage settlement and submit proof by " + dueText + "." + noteSuffix,
                        "/BorrowedItems/Index");
                }
                if (ownerId.HasValue && ownerId.Value != ObjectId.Empty)
                {
                    NotificationService.Create(
                        ownerId.Value,
                        "DISPUTE_RULING_ISSUED",
                        "Dispute Ruling Issued — Awaiting Settlement",
                        "Admin issued a \"" + rulingLabel + "\" ruling for \"" + itemName + "\". Confirm receipt once the borrower submits the " + amtText + " settlement (due " + dueText + ")." + noteSuffix,
                        "/MyRentals/Index");
                }
                return;
            }

            if (ownerId.HasValue && ownerId.Value != ObjectId.Empty)
            {
                NotificationService.Create(
                    ownerId.Value,
                    "DISPUTE_RULING_ISSUED",
                    "Dispute Ruling Issued — Refund Due",
                    "Admin issued a \"" + rulingLabel + "\" ruling for \"" + itemName + "\". Refund " + amtText + " to the borrower and submit proof by " + dueText + "." + noteSuffix,
                    "/MyRentals/Index");
            }
            if (borrowerId.HasValue && borrowerId.Value != ObjectId.Empty)
            {
                NotificationService.Create(
                    borrowerId.Value,
                    "DISPUTE_RULING_ISSUED",
                    "Dispute Ruling Issued — Awaiting Refund",
                    "Admin issued a \"" + rulingLabel + "\" ruling for \"" + itemName + "\". Confirm receipt once the lender completes the " + amtText + " refund (due " + dueText + ")." + noteSuffix,
                    "/BorrowedItems/Index");
            }
        }

        private static string NormalizeAdjudication(string adjudication, string notes)
        {
            var raw = (adjudication ?? "").Trim().ToUpperInvariant();
            if (raw == "FAVOR_LENDER" || raw == "FAVOR_BORROWER" || raw == "MUTUAL_ACCORD")
                return raw;

            var text = (notes ?? "").Trim();
            if (text.IndexOf("Favor Borrower", StringComparison.OrdinalIgnoreCase) >= 0) return "FAVOR_BORROWER";
            if (text.IndexOf("Favor Lender", StringComparison.OrdinalIgnoreCase) >= 0) return "FAVOR_LENDER";
            if (text.IndexOf("Mutual Accord", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Split", StringComparison.OrdinalIgnoreCase) >= 0) return "MUTUAL_ACCORD";
            return "";
        }

        private static void NotifyDisputeResolution(
            string ruling,
            bool paymentWasPaid,
            string itemName,
            string noteSuffix,
            ObjectId? ownerId,
            ObjectId? borrowerId,
            ObjectId? reporterId,
            ObjectId? respondentId)
        {
            if (ruling == "FAVOR_BORROWER" && (borrowerId.HasValue || ownerId.HasValue))
            {
                var payOutcomeBorrower = paymentWasPaid ? " Your payment has been refunded." : " The unpaid rental charge has been voided.";
                var payOutcomeLender = paymentWasPaid ? " A payment refund has been recorded." : " The unpaid rental charge has been voided.";
                if (borrowerId.HasValue && borrowerId.Value != ObjectId.Empty)
                {
                    NotificationService.Create(
                        borrowerId.Value,
                        "DISPUTE_RESOLVED",
                        "Dispute Resolved in Your Favor",
                        "The dispute for \"" + itemName + "\" was resolved in your favor." + payOutcomeBorrower + noteSuffix,
                        "/BorrowedItems/Index");
                }
                if (ownerId.HasValue && ownerId.Value != ObjectId.Empty)
                {
                    NotificationService.Create(
                        ownerId.Value,
                        "DISPUTE_RESOLVED",
                        "Dispute Resolved — Favor Borrower",
                        "The dispute for \"" + itemName + "\" was resolved in favor of the borrower." + payOutcomeLender + noteSuffix,
                        "/MyRentals/Index");
                }
                return;
            }

            if (ruling == "FAVOR_LENDER" && (borrowerId.HasValue || ownerId.HasValue))
            {
                if (ownerId.HasValue && ownerId.Value != ObjectId.Empty)
                {
                    NotificationService.Create(
                        ownerId.Value,
                        "DISPUTE_RESOLVED",
                        "Dispute Resolved in Your Favor",
                        "The dispute for \"" + itemName + "\" was resolved in your favor and settlement has been recorded." + noteSuffix,
                        "/MyRentals/Index");
                }
                if (borrowerId.HasValue && borrowerId.Value != ObjectId.Empty)
                {
                    NotificationService.Create(
                        borrowerId.Value,
                        "DISPUTE_RESOLVED",
                        "Dispute Resolved — Favor Lender",
                        "The dispute for \"" + itemName + "\" was resolved in favor of the lender and settlement has been recorded." + noteSuffix,
                        "/BorrowedItems/Index");
                }
                return;
            }

            foreach (var target in new[] { ownerId, borrowerId, reporterId, respondentId }.Where(x => x.HasValue && x.Value != ObjectId.Empty).Select(x => x.Value).Distinct())
            {
                var isBorrower = borrowerId.HasValue && target == borrowerId.Value;
                NotificationService.Create(
                    target,
                    "DISPUTE_RESOLVED",
                    "Dispute Resolved — Mutual Accord",
                    "The dispute for \"" + itemName + "\" has been resolved under mutual accord." + noteSuffix,
                    isBorrower ? "/BorrowedItems/Index" : "/MyRentals/Index");
            }
        }

        public static IList<NoShowIncidentViewModel> GetNoShowIncidents()
        {
            return MongoDatabase.NoShowIncidents.Find(Builders<BsonDocument>.Filter.Empty).SortByDescending(x => x["reportedAt"]).Limit(500).ToList().Select(ToNoShow).ToList();
        }

        public static bool HasOpenNoShowReport(BsonDocument booking)
        {
            var bookingId = ReadObjectId(booking, "bookingId");
            if (!bookingId.HasValue) return false;
            return MongoDatabase.NoShowIncidents.Find(
                Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value) &
                Builders<BsonDocument>.Filter.In("status", new[] { "PENDING", "CONFIRMED" })).Limit(1).Any();
        }

        public static bool CanReportNoShow(BsonDocument booking, ObjectId? actingUserId = null)
        {
            if (booking == null || Bool(booking, "handoverConfirmed")) return false;
            var status = ReadString(booking, "status").Trim().ToUpperInvariant();
            var isAccepted = status == "ACCEPTED" || status == "APPROVED" ||
                             (status == "PENDING" && (booking.Contains("acceptedAt") || booking.Contains("approvedAt")));
            if (!isAccepted) return false;
            return !HasOpenNoShowReport(booking);
        }

        public static bool ReportNoShow(ObjectId reporterId, string bookingId, string reason)
        {
            ObjectId parsedBookingId;
            if (!ObjectId.TryParse(bookingId, out parsedBookingId) || String.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500) return false;
            var booking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", parsedBookingId)).FirstOrDefault();
            if (booking == null) return false;
            var ownerId = ReadObjectId(booking, "ownerId");
            var borrowerId = ReadObjectId(booking, "borrowerId") ?? ReadObjectId(booking, "renterId");
            if (!ownerId.HasValue || !borrowerId.HasValue) return false;
            var reporterIsOwner = reporterId == ownerId.Value;
            if (!reporterIsOwner && reporterId != borrowerId.Value) return false;
            if (!CanReportNoShow(booking, reporterId)) return false;

            var now = DateTime.UtcNow;
            var incidentId = ObjectId.GenerateNewId();
            var subjectId = reporterIsOwner ? borrowerId.Value : ownerId.Value;
            var itemName = ReadString(booking, "itemName", "your rental item");
            MongoDatabase.NoShowIncidents.InsertOne(new BsonDocument
            {
                { "noShowIncidentId", incidentId }, { "bookingId", parsedBookingId }, { "requestId", ReadString(booking, "requestId") },
                { "itemName", itemName }, { "reportedBy", reporterId }, { "reporterRole", reporterIsOwner ? "OWNER" : "BORROWER" },
                { "subjectUserId", subjectId }, { "reason", reason.Trim() }, { "status", "PENDING" }, { "reportedAt", now },
                { "evidenceUrls", new BsonArray() }, { "reviewedBy", BsonNull.Value }, { "reviewedAt", BsonNull.Value }, { "createdAt", now }
            });
            var existingOpenDispute = MongoDatabase.Disputes.Find(
                Builders<BsonDocument>.Filter.Eq("bookingId", parsedBookingId) &
                Builders<BsonDocument>.Filter.In("status", OpenDisputeStatuses)).FirstOrDefault();
            if (existingOpenDispute == null)
            {
                var disputeId = ObjectId.GenerateNewId();
                var disputeCode = "DSP-" + disputeId.ToString().Substring(19).ToUpperInvariant();
                MongoDatabase.Disputes.InsertOne(new BsonDocument
                {
                    { "disputeId", disputeId },
                    { "disputeCode", disputeCode },
                    { "bookingId", parsedBookingId },
                    { "itemId", booking.GetValue("itemId", BsonNull.Value) },
                    { "itemName", itemName },
                    { "reporterId", reporterId },
                    { "reportedByUserId", reporterId },
                    { "respondentId", subjectId },
                    { "accusedUserId", subjectId },
                    { "category", "NO_SHOW" },
                    { "reason", "NO_SHOW" },
                    { "details", reason.Trim() },
                    { "evidenceUrls", new BsonArray() },
                    { "status", "OPEN" },
                    { "noShowIncidentId", incidentId },
                    { "createdAt", now },
                    { "updatedAt", now },
                    { "events", new BsonArray { new BsonDocument { { "type", "DISPUTE_OPENED" }, { "actorId", reporterId }, { "createdAt", now }, { "notes", reason.Trim() } } } }
                });
            }
            WriteAudit(reporterId, "NO_SHOW_REPORTED", "NO_SHOW_INCIDENT", incidentId, new BsonDocument { { "bookingId", parsedBookingId }, { "subjectUserId", subjectId } });
            NotificationService.Create(
                reporterId,
                "NO_SHOW_FILED",
                "No-Show Report Submitted",
                "Your no-show report for \"" + itemName + "\" was submitted for administrator review.",
                reporterIsOwner ? "/MyRentals/Index" : "/BorrowedItems/Index");
            NotificationService.Create(
                subjectId,
                "NO_SHOW_REPORTED",
                "No-Show Report Filed",
                "A no-show report was filed regarding the scheduled handover for \"" + itemName + "\". An administrator will review the incident.",
                reporterIsOwner ? "/BorrowedItems/Index" : "/MyRentals/Index");
            return true;
        }

        public static bool ReviewNoShow(string id, ObjectId adminId, bool confirm, string notes)
        {
            ObjectId incidentId;
            if (!ObjectId.TryParse(id, out incidentId)) return false;
            if (notes != null && notes.Length > 1000) notes = notes.Substring(0, 1000);
            var incident = MongoDatabase.NoShowIncidents.Find(Builders<BsonDocument>.Filter.Eq("noShowIncidentId", incidentId) & Builders<BsonDocument>.Filter.Eq("status", "PENDING")).FirstOrDefault();
            if (incident == null) return false;
            var bookingId = ReadObjectId(incident, "bookingId");
            if (!bookingId.HasValue) return false;
            var now = DateTime.UtcNow;
            if (confirm)
            {
                var eligible = Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value) & Builders<BsonDocument>.Filter.In("status", new[] { "ACCEPTED", "PENDING" }) &
                    Builders<BsonDocument>.Filter.Ne("handoverConfirmed", true);
                var cancelled = MongoDatabase.Bookings.UpdateOne(eligible, Builders<BsonDocument>.Update.Set("status", "CANCELLED")
                    .Set("cancelReason", "CONFIRMED_NO_SHOW").Set("cancelledAt", now).Set("updatedAt", now));
                if (cancelled.ModifiedCount != 1) return false;
                MongoDatabase.Rentals.UpdateOne(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value),
                    Builders<BsonDocument>.Update.Set("status", "CANCELLED").Set("cancelReason", "CONFIRMED_NO_SHOW").Set("cancelledAt", now).Set("updatedAt", now));
                MongoDatabase.Payments.UpdateMany(
                    Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value) &
                    Builders<BsonDocument>.Filter.In("status", new[] { "UNPAID", "PENDING" }),
                    Builders<BsonDocument>.Update.Set("voidedAt", now).Set("voidReason", "CONFIRMED_NO_SHOW").Set("updatedAt", now));
            }
            var finalStatus = confirm ? "CONFIRMED" : "REJECTED";
            var update = Builders<BsonDocument>.Update.Set("status", finalStatus).Set("adminNotes", notes ?? "").Set("reviewedBy", adminId).Set("reviewedAt", now);
            if (MongoDatabase.NoShowIncidents.UpdateOne(Builders<BsonDocument>.Filter.Eq("noShowIncidentId", incidentId) & Builders<BsonDocument>.Filter.Eq("status", "PENDING"), update).ModifiedCount != 1) return false;

            var reporterId = ReadObjectId(incident, "reportedBy");
            var subjectId = ReadObjectId(incident, "subjectUserId");
            var reporterIsOwner = String.Equals(ReadString(incident, "reporterRole"), "OWNER", StringComparison.OrdinalIgnoreCase);
            var itemName = ReadString(incident, "itemName", "your rental item");
            var noteSuffix = String.IsNullOrWhiteSpace(notes) ? "" : " Note: " + notes.Trim();

            if (confirm)
            {
                if (reporterId.HasValue)
                {
                    NotificationService.Create(
                        reporterId.Value,
                        "NO_SHOW_CONFIRMED",
                        "No-Show Report Confirmed",
                        "Your no-show report for \"" + itemName + "\" was confirmed and the booking has been cancelled." + noteSuffix,
                        reporterIsOwner ? "/MyRentals/Index" : "/BorrowedItems/Index");
                }
                if (subjectId.HasValue)
                {
                    NotificationService.Create(
                        subjectId.Value,
                        "NO_SHOW_CONFIRMED",
                        "Confirmed No-Show & Booking Cancelled",
                        "A no-show report against you for \"" + itemName + "\" was confirmed by an administrator and the booking was cancelled." + noteSuffix,
                        reporterIsOwner ? "/BorrowedItems/Index" : "/MyRentals/Index");

                    var confirmedCount = MongoDatabase.NoShowIncidents.CountDocuments(
                        Builders<BsonDocument>.Filter.Eq("subjectUserId", subjectId.Value) &
                        Builders<BsonDocument>.Filter.Eq("status", "CONFIRMED"));
                    ApplyNoShowStrikeEscalation(subjectId.Value, incidentId, adminId, confirmedCount, itemName);
                }
            }
            else
            {
                if (reporterId.HasValue)
                {
                    NotificationService.Create(
                        reporterId.Value,
                        "NO_SHOW_DECLINED",
                        "No-Show Report Declined",
                        "Your no-show report for \"" + itemName + "\" was reviewed and declined by an administrator." + noteSuffix,
                        reporterIsOwner ? "/MyRentals/Index" : "/BorrowedItems/Index");
                }
                if (subjectId.HasValue)
                {
                    NotificationService.Create(
                        subjectId.Value,
                        "NO_SHOW_DECLINED",
                        "No-Show Report Dismissed",
                        "The no-show report regarding \"" + itemName + "\" was dismissed by an administrator.",
                        reporterIsOwner ? "/BorrowedItems/Index" : "/MyRentals/Index");
                }
            }
            WriteAudit(adminId, confirm ? "NO_SHOW_CONFIRMED" : "NO_SHOW_REJECTED", "NO_SHOW_INCIDENT", incidentId, new BsonDocument { { "notes", notes ?? "" } });
            return true;
        }

        public static UserManagementViewModel GetUsers(string search)
        {
            ExpireOverdueRestrictions();
            var users = MongoDatabase.Users.Find(Builders<UserDocument>.Filter.Empty).SortByDescending(x => x.CreatedAt).Limit(1000).ToList();
            var restrictions = MongoDatabase.AccountRestrictions.Find(Builders<BsonDocument>.Filter.Eq("status", "ACTIVE")).ToList();
            var vm = new UserManagementViewModel { Search = search ?? "" };
            foreach (var user in users)
            {
                var name = FullName(user);
                var restriction = restrictions.FirstOrDefault(x => ReadObjectId(x, "userId") == user.UserId && IsRestrictionCurrent(x, DateTime.UtcNow));
                var row = new UserAccountRowViewModel
                {
                    Id = user.UserId.ToString(), Name = name, Email = user.SchoolEmail ?? "", StudentNumber = user.StudentIdNumber ?? "",
                    Role = user.Role ?? "STUDENT", Status = user.Status ?? "UNKNOWN", VerificationStatus = user.VerificationStatus ?? "UNKNOWN",
                    RestrictionSummary = restriction == null ? "None" : ReadString(restriction, "type").Replace('_', ' '), CreatedAt = user.CreatedAt
                };
                if (String.IsNullOrWhiteSpace(search) || (row.Name + " " + row.Email + " " + row.StudentNumber).IndexOf(search.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                    vm.Users.Add(row);
            }
            return vm;
        }

        public static AccountRestrictionPageViewModel GetRestrictionsPage()
        {
            ExpireOverdueRestrictions();
            var users = GetUsers(null).Users.Where(x => !String.Equals(x.Role, "ADMIN", StringComparison.OrdinalIgnoreCase)).ToList();
            var records = MongoDatabase.AccountRestrictions.Find(Builders<BsonDocument>.Filter.Empty).SortByDescending(x => x["createdAt"]).Limit(500).ToList();
            return new AccountRestrictionPageViewModel
            {
                Users = users,
                Restrictions = records.Select(ToRestriction).ToList()
            };
        }

        public static bool CreateRestriction(string userId, ObjectId adminId, string type, string reason, int? days)
        {
            ObjectId targetId;
            type = (type ?? "").Trim().ToUpperInvariant();
            if (!ObjectId.TryParse(userId, out targetId) || targetId == adminId || String.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 1000) return false;
            if (type != "WARNING" && type != "TEMPORARY_SUSPENSION" && type != "PERMANENT_BAN") return false;
            var user = MongoDatabase.Users.Find(x => x.UserId == targetId).FirstOrDefault();
            if (user == null || String.Equals(user.Role, "ADMIN", StringComparison.OrdinalIgnoreCase)) return false;
            var now = DateTime.UtcNow;
            DateTime? expiresAt = null;
            if (type == "TEMPORARY_SUSPENSION")
            {
                if (!days.HasValue || days < 1 || days > 365) return false;
                expiresAt = now.AddDays(days.Value);
            }
            var previousStatus = ResolveRestorableStatus(user, targetId);
            var id = ObjectId.GenerateNewId();
            var record = new BsonDocument
            {
                { "accountRestrictionId", id }, { "userId", targetId }, { "type", type }, { "reason", reason.Trim() }, { "status", "ACTIVE" },
                { "startDate", now }, { "endDate", expiresAt.HasValue ? (BsonValue)expiresAt.Value : BsonNull.Value },
                { "createdBy", adminId }, { "createdAt", now }, { "updatedAt", now }, { "source", "ADMIN_REVIEW" }
            };
            if (BlockingRestrictionTypes.Contains(type)) record.Add("previousStatus", previousStatus);
            if (expiresAt.HasValue) record.Add("expiresAt", expiresAt.Value);
            MongoDatabase.AccountRestrictions.InsertOne(record);
            if (type == "TEMPORARY_SUSPENSION")
            {
                if (!String.Equals((user.Status ?? "").Trim(), "BANNED", StringComparison.OrdinalIgnoreCase))
                    MongoDatabase.Users.UpdateOne(x => x.UserId == targetId, Builders<UserDocument>.Update.Set(x => x.Status, "SUSPENDED").Set(x => x.UpdatedAt, now));
                NotificationService.Create(
                    targetId,
                    "ACCOUNT_SUSPENSION",
                    "Account Temporarily Suspended",
                    "Your account has been suspended until " + expiresAt.Value.ToLocalTime().ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture) + ". Reason: " + reason.Trim(),
                    "/Account/Restricted");
            }
            else if (type == "PERMANENT_BAN")
            {
                MongoDatabase.Users.UpdateOne(x => x.UserId == targetId, Builders<UserDocument>.Update.Set(x => x.Status, "BANNED").Set(x => x.UpdatedAt, now));
                NotificationService.Create(
                    targetId,
                    "ACCOUNT_BAN",
                    "Account Permanently Banned",
                    "Your account has been permanently banned from UniShare. Reason: " + reason.Trim(),
                    "/Account/Restricted");
            }
            else
            {
                NotificationService.Create(
                    targetId,
                    "ACCOUNT_WARNING",
                    "Official Account Warning",
                    "An administrator issued an official warning on your account. Reason: " + reason.Trim(),
                    "/Dashboard/Index");
            }
            WriteAudit(adminId, "ACCOUNT_" + type, "USER", targetId, new BsonDocument { { "restrictionId", id }, { "reason", reason.Trim() }, { "expiresAt", expiresAt.HasValue ? (BsonValue)expiresAt.Value : BsonNull.Value } });
            return true;
        }

        public static bool RevokeRestriction(string id, ObjectId adminId, string notes)
        {
            ObjectId restrictionId;
            if (!ObjectId.TryParse(id, out restrictionId)) return false;
            if (notes != null && notes.Length > 1000) notes = notes.Substring(0, 1000);
            var record = MongoDatabase.AccountRestrictions.Find(Builders<BsonDocument>.Filter.Eq("accountRestrictionId", restrictionId) & Builders<BsonDocument>.Filter.Eq("status", "ACTIVE")).FirstOrDefault();
            if (record == null || !BlockingRestrictionTypes.Contains(ReadString(record, "type"))) return false;
            var userId = ReadObjectId(record, "userId");
            var now = DateTime.UtcNow;
            var changed = MongoDatabase.AccountRestrictions.UpdateOne(Builders<BsonDocument>.Filter.Eq("accountRestrictionId", restrictionId) & Builders<BsonDocument>.Filter.Eq("status", "ACTIVE"),
                Builders<BsonDocument>.Update.Set("status", "REVOKED").Set("revokedAt", now).Set("revokedBy", adminId).Set("revocationNotes", notes ?? "").Set("updatedAt", now)).ModifiedCount == 1;
            if (!changed) return false;
            if (userId.HasValue)
            {
                if (!HasCurrentBlockingRestriction(userId.Value)) RestoreUserStatus(userId.Value);
                NotificationService.Create(
                    userId.Value,
                    "ACCOUNT_RESTRICTION_REVOKED",
                    "Account Restriction Lifted",
                    "An administrator revoked your account restriction and restored your marketplace access." + (String.IsNullOrWhiteSpace(notes) ? "" : " Note: " + notes.Trim()),
                    "/Dashboard/Index");
            }
            WriteAudit(adminId, "ACCOUNT_RESTRICTION_REVOKED", "ACCOUNT_RESTRICTION", restrictionId, new BsonDocument { { "notes", notes ?? "" } });
            return true;
        }

        public static void ExpireOverdueRestrictions()
        {
            var now = DateTime.UtcNow;
            var overdueFilter = Builders<BsonDocument>.Filter.Regex("status", new BsonRegularExpression("^ACTIVE$", "i")) &
                                Builders<BsonDocument>.Filter.Regex("type", new BsonRegularExpression("^TEMPORARY_SUSPENSION$", "i")) &
                                Builders<BsonDocument>.Filter.Lte("expiresAt", now);
            var overdueRecords = MongoDatabase.AccountRestrictions.Find(overdueFilter).ToList();
            var affectedUsers = new HashSet<ObjectId>();
            foreach (var record in overdueRecords)
            {
                var restrictionKey = record.GetValue("accountRestrictionId", BsonNull.Value);
                var expired = MongoDatabase.AccountRestrictions.UpdateOne(
                    Builders<BsonDocument>.Filter.Eq("accountRestrictionId", restrictionKey) &
                    Builders<BsonDocument>.Filter.Regex("status", new BsonRegularExpression("^ACTIVE$", "i")),
                    Builders<BsonDocument>.Update.Set("status", "EXPIRED").Set("expiredAt", now).Set("updatedAt", now)).ModifiedCount == 1;
                var uid = ReadObjectId(record, "userId");
                if (uid.HasValue) affectedUsers.Add(uid.Value);
                if (expired && uid.HasValue)
                {
                    WriteAudit(ObjectId.Empty, "ACCOUNT_SUSPENSION_EXPIRED", "USER", uid.Value, new BsonDocument { { "restrictionId", restrictionKey } });
                    NotificationService.Create(
                        uid.Value,
                        "ACCOUNT_SUSPENSION_EXPIRED",
                        "Temporary Suspension Ended",
                        "Your temporary suspension period has ended and your account status has been restored.",
                        "/Dashboard/Index",
                        "suspension-expired:" + restrictionKey);
                }
            }

            foreach (var uid in affectedUsers)
            {
                if (!HasCurrentBlockingRestriction(uid)) RestoreUserStatus(uid);
            }

            var suspendedUsers = MongoDatabase.Users.Find(Builders<UserDocument>.Filter.Regex(x => x.Status, new BsonRegularExpression("^SUSPENDED$", "i"))).Project(x => x.UserId).ToList();
            foreach (var suspendedUserId in suspendedUsers)
            {
                if (!HasCurrentBlockingRestriction(suspendedUserId)) RestoreUserStatus(suspendedUserId);
            }
        }

        public static bool IsUserRestricted(ObjectId userId)
        {
            var user = MongoDatabase.Users.Find(x => x.UserId == userId).FirstOrDefault();
            if (user == null) return false;
            var now = DateTime.UtcNow;
            var records = MongoDatabase.AccountRestrictions.Find(
                Builders<BsonDocument>.Filter.Eq("userId", userId) &
                Builders<BsonDocument>.Filter.Regex("status", new BsonRegularExpression("^ACTIVE$", "i"))).ToList();
            foreach (var record in records.Where(x => String.Equals(ReadString(x, "type"), "TEMPORARY_SUSPENSION", StringComparison.OrdinalIgnoreCase) && ReadDate(x, "expiresAt", DateTime.MaxValue) <= now))
            {
                var restrictionKey = record.GetValue("accountRestrictionId", BsonNull.Value);
                var expired = MongoDatabase.AccountRestrictions.UpdateOne(
                    Builders<BsonDocument>.Filter.Eq("accountRestrictionId", restrictionKey) &
                    Builders<BsonDocument>.Filter.Regex("status", new BsonRegularExpression("^ACTIVE$", "i")),
                    Builders<BsonDocument>.Update.Set("status", "EXPIRED").Set("expiredAt", now).Set("updatedAt", now)).ModifiedCount == 1;
                if (expired)
                {
                    WriteAudit(ObjectId.Empty, "ACCOUNT_SUSPENSION_EXPIRED", "USER", userId, new BsonDocument { { "restrictionId", restrictionKey } });
                    NotificationService.Create(
                        userId,
                        "ACCOUNT_SUSPENSION_EXPIRED",
                        "Temporary Suspension Ended",
                        "Your temporary suspension period has ended and your account status has been restored.",
                        "/Dashboard/Index",
                        "suspension-expired:" + restrictionKey);
                }
            }
            var blocked = records.Any(x => BlockingRestrictionTypes.Contains(ReadString(x, "type").ToUpperInvariant()) && IsRestrictionCurrent(x, now));
            if (blocked) return true;
            if (String.Equals((user.Status ?? "").Trim(), "SUSPENDED", StringComparison.OrdinalIgnoreCase))
            {
                RestoreUserStatus(userId);
                return false;
            }
            return String.Equals((user.Status ?? "").Trim(), "BANNED", StringComparison.OrdinalIgnoreCase);
        }

        public static StudentStandingViewModel GetStudentStanding(ObjectId userId)
        {
            IsUserRestricted(userId);
            var user = MongoDatabase.Users.Find(x => x.UserId == userId).FirstOrDefault();
            if (user == null) return new StudentStandingViewModel { Status = "UNKNOWN" };

            var now = DateTime.UtcNow;
            var activeDocs = MongoDatabase.AccountRestrictions
                .Find(Builders<BsonDocument>.Filter.Eq("userId", userId) &
                      Builders<BsonDocument>.Filter.Regex("status", new BsonRegularExpression("^ACTIVE$", "i")))
                .SortByDescending(x => x["createdAt"])
                .ToList();

            var warnings = activeDocs
                .Where(x => String.Equals(ReadString(x, "type"), "WARNING", StringComparison.OrdinalIgnoreCase))
                .Select(x =>
                {
                    var createdLocal = ReadDate(x, "createdAt", now).ToLocalTime();
                    var source = ReadString(x, "source", "ADMIN_REVIEW");
                    return new StudentWarningInfoViewModel
                    {
                        Id = x.GetValue("accountRestrictionId", ObjectId.Empty).ToString(),
                        Reason = ReadString(x, "reason", "Marketplace policy warning."),
                        Source = source,
                        SourceLabel = String.Equals(source, "CONFIRMED_NO_SHOW", StringComparison.OrdinalIgnoreCase)
                            ? "Confirmed No-Show Strike"
                            : "Administrator Warning",
                        CreatedAt = createdLocal,
                        CreatedAtFormatted = createdLocal.ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture)
                    };
                })
                .ToList();

            var confirmedNoShows = (int)MongoDatabase.NoShowIncidents.CountDocuments(
                Builders<BsonDocument>.Filter.Eq("subjectUserId", userId) &
                Builders<BsonDocument>.Filter.Eq("status", "CONFIRMED"));

            return new StudentStandingViewModel
            {
                Status = (user.Status ?? "ACTIVE").Trim().ToUpperInvariant(),
                ActiveWarningsCount = warnings.Count,
                ConfirmedNoShowsCount = confirmedNoShows,
                StrikesCount = Math.Max(warnings.Count, confirmedNoShows),
                Warnings = warnings,
                ActiveRestriction = BuildActiveRestrictionInfo(user, activeDocs, now)
            };
        }

        public static ActiveRestrictionInfoViewModel GetActiveBlockingRestriction(ObjectId userId)
        {
            return GetStudentStanding(userId).ActiveRestriction;
        }

        private static ActiveRestrictionInfoViewModel BuildActiveRestrictionInfo(UserDocument user, IList<BsonDocument> activeDocs, DateTime now)
        {
            var blockingDoc = activeDocs
                .Where(x => BlockingRestrictionTypes.Contains(ReadString(x, "type").ToUpperInvariant()) && IsRestrictionCurrent(x, now))
                .OrderByDescending(x => String.Equals(ReadString(x, "type"), "PERMANENT_BAN", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenByDescending(x => ReadDate(x, "createdAt", DateTime.MinValue))
                .FirstOrDefault();

            if (blockingDoc != null)
            {
                var type = ReadString(blockingDoc, "type").ToUpperInvariant();
                var isBan = type == "PERMANENT_BAN";
                var createdLocal = ReadDate(blockingDoc, "createdAt", now).ToLocalTime();
                var expiresUtc = ReadNullableDate(blockingDoc, "expiresAt");
                var expiresLocal = expiresUtc.HasValue ? (DateTime?)expiresUtc.Value.ToLocalTime() : null;
                return new ActiveRestrictionInfoViewModel
                {
                    Id = blockingDoc.GetValue("accountRestrictionId", ObjectId.Empty).ToString(),
                    Type = type,
                    TypeLabel = isBan ? "Permanent Ban" : "Temporary Suspension",
                    IsPermanentBan = isBan,
                    Reason = ReadString(blockingDoc, "reason", "Violation of UniShare community and rental policies."),
                    CreatedAt = createdLocal,
                    CreatedAtFormatted = createdLocal.ToString("MMM d, yyyy 'at' h:mm tt", CultureInfo.InvariantCulture),
                    ExpiresAt = expiresLocal,
                    ExpiresAtFormatted = isBan || !expiresLocal.HasValue
                        ? "Permanent (Does not expire)"
                        : expiresLocal.Value.ToString("MMM d, yyyy 'at' h:mm tt", CultureInfo.InvariantCulture),
                    RemainingSummary = isBan || !expiresUtc.HasValue ? null : FormatRemainingDuration(expiresUtc.Value - now)
                };
            }

            var status = (user.Status ?? "").Trim().ToUpperInvariant();
            if (status == "BANNED" || status == "SUSPENDED")
            {
                var isBan = status == "BANNED";
                var updatedLocal = (user.UpdatedAt != default(DateTime) ? user.UpdatedAt : DateTime.UtcNow).ToLocalTime();
                return new ActiveRestrictionInfoViewModel
                {
                    Id = "",
                    Type = isBan ? "PERMANENT_BAN" : "TEMPORARY_SUSPENSION",
                    TypeLabel = isBan ? "Permanent Ban" : "Temporary Suspension",
                    IsPermanentBan = isBan,
                    Reason = "Account access restricted by UniShare administration.",
                    CreatedAt = updatedLocal,
                    CreatedAtFormatted = updatedLocal.ToString("MMM d, yyyy 'at' h:mm tt", CultureInfo.InvariantCulture),
                    ExpiresAt = null,
                    ExpiresAtFormatted = isBan ? "Permanent (Does not expire)" : "Pending administrator review"
                };
            }

            return null;
        }

        private static string FormatRemainingDuration(TimeSpan remaining)
        {
            if (remaining <= TimeSpan.Zero) return "Expiring shortly";
            if (remaining.TotalDays >= 1)
            {
                var days = (int)Math.Floor(remaining.TotalDays);
                var hours = remaining.Hours;
                return days + (days == 1 ? " day" : " days") + (hours > 0 ? ", " + hours + (hours == 1 ? " hour" : " hours") : "") + " remaining";
            }
            if (remaining.TotalHours >= 1)
            {
                var hours = (int)Math.Floor(remaining.TotalHours);
                var mins = remaining.Minutes;
                return hours + (hours == 1 ? " hour" : " hours") + (mins > 0 ? ", " + mins + " min" : "") + " remaining";
            }
            var totalMins = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
            return totalMins + (totalMins == 1 ? " minute" : " minutes") + " remaining";
        }

        public static IList<RatingReviewRowViewModel> GetReviews(string filter)
        {
            var docs = MongoDatabase.Ratings.Find(Builders<BsonDocument>.Filter.Empty).SortByDescending(x => x["createdAt"]).Limit(500).ToList();
            if (String.Equals(filter, "reported", StringComparison.OrdinalIgnoreCase)) docs = docs.Where(x => Bool(x, "isReported")).ToList();
            return docs.Select(ToReview).ToList();
        }

        public static bool ReportReview(ObjectId reporterId, string id, string reason)
        {
            ObjectId ratingId;
            if (!ObjectId.TryParse(id, out ratingId) || String.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500) return false;
            var doc = MongoDatabase.Ratings.Find(Builders<BsonDocument>.Filter.Eq("ratingId", ratingId)).FirstOrDefault();
            if (doc == null || ReadObjectId(doc, "reviewerId") == reporterId) return false;
            var now = DateTime.UtcNow;
            var reports = doc.GetValue("reports", new BsonArray()).AsBsonArray;
            if (reports.Any(x => x.IsBsonDocument && ReadObjectId(x.AsBsonDocument, "reportedBy") == reporterId)) return false;
            var report = new BsonDocument { { "reportedBy", reporterId }, { "reason", reason.Trim() }, { "createdAt", now } };
            MongoDatabase.Ratings.UpdateOne(Builders<BsonDocument>.Filter.Eq("ratingId", ratingId), Builders<BsonDocument>.Update.Set("isReported", true).Set("reportReason", reason.Trim()).Set("reportedAt", now).Push("reports", report));
            WriteAudit(reporterId, "REVIEW_REPORTED", "RATING", ratingId, new BsonDocument { { "reason", reason.Trim() } });
            return true;
        }

        public static bool DismissReviewFlag(string id, ObjectId adminId)
        {
            ObjectId ratingId;
            if (!ObjectId.TryParse(id, out ratingId)) return false;
            var update = Builders<BsonDocument>.Update
                .Set("moderatedAt", DateTime.UtcNow)
                .Set("moderatedBy", adminId)
                .Set("isHidden", false)
                .Set("moderationStatus", "ACTIVE")
                .Set("isReported", false)
                .Set("reportReason", "");
            if (MongoDatabase.Ratings.UpdateOne(Builders<BsonDocument>.Filter.Eq("ratingId", ratingId), update).ModifiedCount != 1) return false;
            WriteAudit(adminId, "REVIEW_DISMISS", "RATING", ratingId, new BsonDocument());
            return true;
        }

        public static IList<AuditLogRowViewModel> GetAuditLogs(string search)
        {
            var docs = MongoDatabase.AuditLogs.Find(Builders<AuditLogDocument>.Filter.Empty).SortByDescending(x => x.CreatedAt).Limit(1000).ToList().Select(ToAuditRow).ToList();
            return String.IsNullOrWhiteSpace(search) ? docs : docs.Where(x => (x.ActorName + " " + x.Action + " " + x.EntityType + " " + x.EntityId + " " + x.Summary).IndexOf(search.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        public static void RecordDispute(BsonDocument booking, ObjectId reporterId, string category, string details, IEnumerable<string> evidenceUrls = null)
        {
            var bookingId = ReadObjectId(booking, "bookingId");
            if (!bookingId.HasValue) return;
            var existing = MongoDatabase.Disputes.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value) & Builders<BsonDocument>.Filter.In("status", OpenDisputeStatuses)).FirstOrDefault();
            if (existing != null) return;
            var ownerId = ReadObjectId(booking, "ownerId");
            var borrowerId = ReadObjectId(booking, "borrowerId") ?? ReadObjectId(booking, "renterId");
            var now = DateTime.UtcNow;
            var id = ObjectId.GenerateNewId();
            var respondentObjectId = ownerId.HasValue && reporterId == ownerId.Value ? borrowerId : ownerId;
            var itemName = ReadString(booking, "itemName", "your rental item");
            MongoDatabase.Disputes.InsertOne(new BsonDocument
            {
                { "disputeId", id }, { "bookingId", bookingId.Value }, { "requestId", ReadString(booking, "requestId") },
                { "itemName", itemName }, { "reporterId", reporterId },
                { "respondentId", respondentObjectId.HasValue ? (BsonValue)respondentObjectId.Value : BsonNull.Value },
                { "category", category ?? "Other" }, { "details", details ?? "" }, { "incidentStatement", String.IsNullOrWhiteSpace(details) ? category ?? "" : (category ?? "") + ": " + details.Trim() },
                { "priority", "MEDIUM" }, { "status", "OPEN" }, { "evidenceUrls", new BsonArray((evidenceUrls ?? Enumerable.Empty<string>()).Select(x => (BsonValue)x)) }, { "events", new BsonArray() },
                { "damageFineAmount", BsonNull.Value }, { "isDamageFineApplied", false },
                { "settlementType", "NONE" }, { "settlementAmount", 0d }, { "settlementStatus", "NOT_REQUIRED" },
                { "settlementDueAt", BsonNull.Value }, { "settlementProofUrls", new BsonArray() },
                { "payerSettlementConfirmed", false }, { "recipientSettlementConfirmed", false },
                { "settledAt", BsonNull.Value },
                { "createdAt", now }, { "updatedAt", now }
            });

            var payment = MongoDatabase.Payments.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value)).FirstOrDefault();
            if (payment != null)
            {
                var prevPaymentStatus = ReadString(payment, "status", "UNPAID").Trim().ToUpperInvariant();
                if (prevPaymentStatus != "REFUNDED" && prevPaymentStatus != "DISPUTED")
                {
                    MongoDatabase.Payments.UpdateOne(
                        Builders<BsonDocument>.Filter.Eq("paymentId", payment["paymentId"]),
                        Builders<BsonDocument>.Update
                            .Set("previousStatus", prevPaymentStatus)
                            .Set("status", "DISPUTED")
                            .Set("disputeReason", category ?? "Rental Dispute")
                            .Set("disputedAt", now)
                            .Set("updatedAt", now));
                }
            }

            WriteAudit(reporterId, "DISPUTE_REPORTED", "DISPUTE", id, new BsonDocument { { "bookingId", bookingId.Value }, { "category", category ?? "Other" } });
            if (respondentObjectId.HasValue && respondentObjectId.Value != ObjectId.Empty)
            {
                NotificationService.Create(
                    respondentObjectId.Value,
                    "DISPUTE_REPORTED",
                    "Dispute Filed on Rental",
                    "A dispute (" + (category ?? "Issue") + ") was filed regarding \"" + itemName + "\". An administrator will review the report.",
                    "/MyRentals/Index");
            }
        }

        public static bool SubmitCounterStatement(ObjectId respondentId, string recordId, string statement, IEnumerable<string> evidenceUrls, out DateTime submittedAt)
        {
            submittedAt = DateTime.UtcNow;
            var trimmed = (statement ?? "").Trim();
            if (String.IsNullOrWhiteSpace(trimmed) || trimmed.Length > 1000) return false;

            ObjectId id;
            if (!ObjectId.TryParse(recordId, out id)) return false;

            var booking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", id)).FirstOrDefault();
            if (booking == null)
            {
                booking = MongoDatabase.Rentals.Find(Builders<BsonDocument>.Filter.Eq("rentalId", id)).FirstOrDefault();
            }
            if (booking == null) return false;

            var bookingId = ReadObjectId(booking, "bookingId");
            if (!bookingId.HasValue) return false;

            var dispute = MongoDatabase.Disputes.Find(
                    Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value) &
                    Builders<BsonDocument>.Filter.In("status", OpenDisputeStatuses))
                .SortByDescending(x => x["createdAt"])
                .FirstOrDefault();
            if (dispute == null) return false;

            var ownerId = ReadObjectId(booking, "ownerId");
            var borrowerId = ReadObjectId(booking, "borrowerId") ?? ReadObjectId(booking, "renterId");
            var reporterId = ReadObjectId(dispute, "reporterId") ?? ReadObjectId(dispute, "reportedByUserId");
            var expectedRespondentId = ReadObjectId(dispute, "respondentId") ?? ReadObjectId(dispute, "accusedUserId");
            if (!expectedRespondentId.HasValue && reporterId.HasValue)
            {
                expectedRespondentId = ownerId.HasValue && reporterId.Value == ownerId.Value ? borrowerId : ownerId;
            }
            if (!expectedRespondentId.HasValue || expectedRespondentId.Value != respondentId) return false;

            foreach (var key in new[] { "respondentStatement", "counterStatement", "respondentReply", "response" })
            {
                if (dispute.Contains(key) && dispute[key].IsString && !String.IsNullOrWhiteSpace(dispute[key].AsString))
                {
                    return false;
                }
            }

            var normalizedUrls = (evidenceUrls ?? Enumerable.Empty<string>())
                .Select(x => (x ?? "").Trim().Replace("\\", "/"))
                .Where(x => !String.IsNullOrWhiteSpace(x))
                .Select(x => x.StartsWith("~/") ? System.Web.VirtualPathUtility.ToAbsolute(x) : (x.StartsWith("/") || x.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? x : "/" + x))
                .Take(5)
                .ToList();

            var now = DateTime.UtcNow;
            submittedAt = now;
            var disputeId = dispute["disputeId"].AsObjectId;
            var noStatementFilter =
                (Builders<BsonDocument>.Filter.Exists("respondentStatement", false) | Builders<BsonDocument>.Filter.Eq("respondentStatement", "") | Builders<BsonDocument>.Filter.Eq("respondentStatement", BsonNull.Value)) &
                (Builders<BsonDocument>.Filter.Exists("counterStatement", false) | Builders<BsonDocument>.Filter.Eq("counterStatement", "") | Builders<BsonDocument>.Filter.Eq("counterStatement", BsonNull.Value));

            var update = Builders<BsonDocument>.Update
                .Set("respondentStatement", trimmed)
                .Set("counterStatement", trimmed)
                .Set("respondentSubmittedAt", now)
                .Set("respondentEvidenceUrls", new BsonArray(normalizedUrls.Select(x => (BsonValue)x)))
                .Set("counterEvidenceUrls", new BsonArray(normalizedUrls.Select(x => (BsonValue)x)))
                .Set("status", "UNDER_REVIEW")
                .Set("updatedAt", now)
                .Push("events", new BsonDocument
                {
                    { "type", "COUNTER_STATEMENT_SUBMITTED" },
                    { "actorId", respondentId },
                    { "createdAt", now },
                    { "notes", trimmed }
                });

            var result = MongoDatabase.Disputes.UpdateOne(
                Builders<BsonDocument>.Filter.Eq("disputeId", disputeId) &
                Builders<BsonDocument>.Filter.In("status", OpenDisputeStatuses) &
                noStatementFilter,
                update);
            if (result.ModifiedCount != 1) return false;

            var linkedIncidentId = ReadObjectId(dispute, "noShowIncidentId");
            if (linkedIncidentId.HasValue)
            {
                MongoDatabase.NoShowIncidents.UpdateOne(
                    Builders<BsonDocument>.Filter.Eq("noShowIncidentId", linkedIncidentId.Value),
                    Builders<BsonDocument>.Update
                        .Set("counterStatement", trimmed)
                        .Set("counterEvidenceUrls", new BsonArray(normalizedUrls.Select(x => (BsonValue)x)))
                        .Set("respondentSubmittedAt", now));
            }

            var itemName = ReadString(booking, "itemName", ReadString(dispute, "itemName", "your rental item"));
            WriteAudit(respondentId, "COUNTER_STATEMENT_SUBMITTED", "DISPUTE", disputeId, new BsonDocument
            {
                { "bookingId", bookingId.Value },
                { "evidenceCount", normalizedUrls.Count }
            });

            if (reporterId.HasValue && reporterId.Value != ObjectId.Empty)
            {
                var reporterIsBorrower = borrowerId.HasValue && reporterId.Value == borrowerId.Value;
                NotificationService.Create(
                    reporterId.Value,
                    "DISPUTE_COUNTER_STATEMENT",
                    "Counter-Statement Submitted",
                    "The other party submitted a counter-statement for the dispute on \"" + itemName + "\".",
                    reporterIsBorrower ? "/BorrowedItems/Index" : "/MyRentals/Index");
            }

            var admins = MongoDatabase.Users.Find(x => x.Role == "ADMIN" && x.Status == "ACTIVE").ToList();
            foreach (var admin in admins)
            {
                NotificationService.Create(
                    admin.UserId,
                    "DISPUTE_COUNTER_STATEMENT",
                    "Respondent Counter-Statement Received",
                    "A respondent submitted a counter-statement for \"" + itemName + "\".",
                    "/DisputeManagement/DisputeDetails/" + disputeId);
            }

            return true;
        }

        public static bool SubmitSettlementProof(ObjectId actorId, string recordId, IEnumerable<string> proofUrls, out BsonDocument updatedDoc, out string error)
        {
            error = null;
            updatedDoc = null;
            var dispute = FindDisputeByRecordId(recordId);
            if (dispute == null) { error = "Dispute record not found."; return false; }

            var booking = FindDisputeBooking(dispute);
            if (booking == null) { error = "Associated booking not found."; return false; }

            var ownerId = ReadObjectId(booking, "ownerId");
            var borrowerId = ReadObjectId(booking, "borrowerId") ?? ReadObjectId(booking, "renterId");
            var settlementType = ReadString(dispute, "settlementType", "NONE").Trim().ToUpperInvariant();
            var settlementStatus = ReadString(dispute, "settlementStatus", "NOT_REQUIRED").Trim().ToUpperInvariant();

            if (settlementType != "DAMAGE_FINE" && settlementType != "REFUND")
            {
                error = "No two-party settlement is required for this dispute.";
                return false;
            }
            if (settlementStatus != "PENDING_SETTLEMENT" && settlementStatus != "OVERDUE")
            {
                error = "Settlement proof has already been submitted or settled.";
                return false;
            }

            var isPayer = (settlementType == "DAMAGE_FINE" && borrowerId.HasValue && borrowerId.Value == actorId) ||
                          (settlementType == "REFUND" && ownerId.HasValue && ownerId.Value == actorId);
            if (!isPayer)
            {
                error = "Only the designated payer can submit proof of payment.";
                return false;
            }

            var urls = (proofUrls ?? Enumerable.Empty<string>())
                .Where(x => !String.IsNullOrWhiteSpace(x))
                .Select(x => x.StartsWith("~/") ? System.Web.VirtualPathUtility.ToAbsolute(x) : (x.StartsWith("/") || x.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? x : "/" + x))
                .Take(5)
                .ToList();
            if (urls.Count == 0)
            {
                error = "Please upload at least one proof of payment image.";
                return false;
            }

            var now = DateTime.UtcNow;
            var disputeId = dispute["disputeId"].AsObjectId;
            var update = Builders<BsonDocument>.Update
                .Set("settlementStatus", "PROOF_SUBMITTED")
                .Set("settlementProofUrls", new BsonArray(urls.Select(x => (BsonValue)x)))
                .Set("payerSettlementConfirmed", true)
                .Set("payerSettlementConfirmedAt", now)
                .Set("settlementSubmittedBy", actorId)
                .Set("status", "AWAITING_SETTLEMENT")
                .Set("updatedAt", now)
                .Push("events", new BsonDocument
                {
                    { "type", "SETTLEMENT_PROOF_SUBMITTED" },
                    { "actorId", actorId },
                    { "createdAt", now },
                    { "proofCount", urls.Count }
                });

            updatedDoc = MongoDatabase.Disputes.FindOneAndUpdate(
                Builders<BsonDocument>.Filter.Eq("disputeId", disputeId) &
                Builders<BsonDocument>.Filter.In("settlementStatus", new[] { "PENDING_SETTLEMENT", "OVERDUE" }),
                update,
                new FindOneAndUpdateOptions<BsonDocument> { ReturnDocument = ReturnDocument.After });
            if (updatedDoc == null)
            {
                error = "Settlement status changed. Refresh and try again.";
                return false;
            }

            var bookingId = ReadObjectId(dispute, "bookingId") ?? ReadObjectId(booking, "bookingId") ?? disputeId;
            var payment = MongoDatabase.Payments.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId)).FirstOrDefault();
            var amount = ResolveSettlementAmount(updatedDoc, booking, payment);
            var itemName = ReadString(booking, "itemName", ReadString(dispute, "itemName", "your rental item"));

            WriteAudit(actorId, "SETTLEMENT_PROOF_SUBMITTED", "DISPUTE", disputeId,
                new BsonDocument { { "bookingId", bookingId }, { "settlementType", settlementType }, { "amount", Convert.ToDouble(amount) }, { "proofCount", urls.Count } });

            var recipientId = settlementType == "DAMAGE_FINE" ? ownerId : borrowerId;
            if (recipientId.HasValue && recipientId.Value != ObjectId.Empty)
            {
                NotificationService.Create(
                    recipientId.Value,
                    "SETTLEMENT_PROOF_SUBMITTED",
                    "Proof of Payment Submitted",
                    "Proof of ₱" + amount.ToString("N2", CultureInfo.InvariantCulture) + " payment for \"" + itemName + "\" was uploaded. Please inspect it and confirm receipt.",
                    settlementType == "DAMAGE_FINE" ? "/MyRentals/Index" : "/BorrowedItems/Index");
            }
            return true;
        }

        public static bool ConfirmSettlementReceived(ObjectId actorId, string recordId, out BsonDocument updatedDoc, out string error)
        {
            error = null;
            updatedDoc = null;
            var dispute = FindDisputeByRecordId(recordId);
            if (dispute == null) { error = "Dispute record not found."; return false; }

            var booking = FindDisputeBooking(dispute);
            if (booking == null) { error = "Associated booking not found."; return false; }

            var ownerId = ReadObjectId(booking, "ownerId");
            var borrowerId = ReadObjectId(booking, "borrowerId") ?? ReadObjectId(booking, "renterId");
            var settlementType = ReadString(dispute, "settlementType", "NONE").Trim().ToUpperInvariant();
            var settlementStatus = ReadString(dispute, "settlementStatus", "NOT_REQUIRED").Trim().ToUpperInvariant();

            if (settlementType != "DAMAGE_FINE" && settlementType != "REFUND")
            {
                error = "No two-party settlement is required for this dispute.";
                return false;
            }
            if (settlementStatus != "PROOF_SUBMITTED" && !ReadStringArray(dispute, "settlementProofUrls").Any())
            {
                error = "The payer must upload proof of payment before receipt can be confirmed.";
                return false;
            }

            var isRecipient = (settlementType == "DAMAGE_FINE" && ownerId.HasValue && ownerId.Value == actorId) ||
                              (settlementType == "REFUND" && borrowerId.HasValue && borrowerId.Value == actorId);
            if (!isRecipient)
            {
                error = "Only the settlement recipient can confirm receipt.";
                return false;
            }

            var now = DateTime.UtcNow;
            var disputeId = dispute["disputeId"].AsObjectId;
            var update = Builders<BsonDocument>.Update
                .Set("recipientSettlementConfirmed", true)
                .Set("recipientSettlementConfirmedAt", now)
                .Set("payerSettlementConfirmed", true)
                .Set("settlementStatus", "SETTLED")
                .Set("settledAt", now)
                .Set("settlementConfirmedBy", actorId)
                .Set("status", "AWAITING_SETTLEMENT")
                .Set("updatedAt", now)
                .Push("events", new BsonDocument
                {
                    { "type", "SETTLEMENT_CONFIRMED" },
                    { "actorId", actorId },
                    { "createdAt", now }
                });

            updatedDoc = MongoDatabase.Disputes.FindOneAndUpdate(
                Builders<BsonDocument>.Filter.Eq("disputeId", disputeId) &
                Builders<BsonDocument>.Filter.In("settlementStatus", new[] { "PENDING_SETTLEMENT", "PROOF_SUBMITTED", "OVERDUE" }),
                update,
                new FindOneAndUpdateOptions<BsonDocument> { ReturnDocument = ReturnDocument.After });
            if (updatedDoc == null)
            {
                error = "Settlement status changed or is already settled. Refresh and try again.";
                return false;
            }

            var bookingId = ReadObjectId(dispute, "bookingId") ?? ReadObjectId(booking, "bookingId") ?? disputeId;
            var payment = MongoDatabase.Payments.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId)).FirstOrDefault();
            var amount = ResolveSettlementAmount(updatedDoc, booking, payment);
            var itemName = ReadString(booking, "itemName", ReadString(dispute, "itemName", "your rental item"));

            WriteAudit(actorId, "SETTLEMENT_CONFIRMED", "DISPUTE", disputeId,
                new BsonDocument { { "bookingId", bookingId }, { "settlementType", settlementType }, { "amount", Convert.ToDouble(amount) } });

            var payerId = settlementType == "DAMAGE_FINE" ? borrowerId : ownerId;
            if (payerId.HasValue && payerId.Value != ObjectId.Empty)
            {
                NotificationService.Create(
                    payerId.Value,
                    "SETTLEMENT_CONFIRMED",
                    "Settlement Confirmed",
                    "Receipt of your ₱" + amount.ToString("N2", CultureInfo.InvariantCulture) + " settlement for \"" + itemName + "\" has been confirmed. Awaiting final case closure by QCU Admin.",
                    settlementType == "DAMAGE_FINE" ? "/BorrowedItems/Index" : "/MyRentals/Index");
            }

            var admins = MongoDatabase.Users.Find(x => x.Role == "ADMIN" && x.Status == "ACTIVE").ToList();
            foreach (var admin in admins)
            {
                NotificationService.Create(
                    admin.UserId,
                    "SETTLEMENT_CONFIRMED",
                    "Settlement Confirmed — Ready to Resolve",
                    "Proof of ₱" + amount.ToString("N2", CultureInfo.InvariantCulture) + " settlement for \"" + itemName + "\" was confirmed received. You can now click Resolve Case.",
                    "/DisputeManagement/Index");
            }
            return true;
        }

        public static bool EscalateOverdueSettlement(ObjectId actorId, string recordId, string notes, out string error)
        {
            error = null;
            var dispute = FindDisputeByRecordId(recordId);
            if (dispute == null) { error = "Dispute record not found."; return false; }

            var booking = FindDisputeBooking(dispute);
            if (booking == null) { error = "Associated booking not found."; return false; }

            var ownerId = ReadObjectId(booking, "ownerId");
            var borrowerId = ReadObjectId(booking, "borrowerId") ?? ReadObjectId(booking, "renterId");
            var settlementType = ReadString(dispute, "settlementType", "NONE").Trim().ToUpperInvariant();
            var settlementStatus = ReadString(dispute, "settlementStatus", "NOT_REQUIRED").Trim().ToUpperInvariant();
            var dueAt = ReadNullableDate(dispute, "settlementDueAt");

            if (settlementType != "DAMAGE_FINE" && settlementType != "REFUND")
            {
                error = "No two-party settlement is required for this dispute.";
                return false;
            }
            if (settlementStatus == "SETTLED" || settlementStatus == "NOT_REQUIRED")
            {
                error = "This settlement is already settled or not required.";
                return false;
            }
            if (!dueAt.HasValue || DateTime.UtcNow < dueAt.Value)
            {
                error = "Settlement cannot be escalated before the 72-hour deadline passes.";
                return false;
            }
            if (ReadNullableDate(dispute, "settlementEscalatedAt").HasValue)
            {
                error = "This overdue settlement has already been escalated to an administrator.";
                return false;
            }

            var isRecipient = (settlementType == "DAMAGE_FINE" && ownerId.HasValue && ownerId.Value == actorId) ||
                              (settlementType == "REFUND" && borrowerId.HasValue && borrowerId.Value == actorId);
            if (!isRecipient)
            {
                error = "Only the settlement recipient can escalate non-payment.";
                return false;
            }

            var now = DateTime.UtcNow;
            var disputeId = dispute["disputeId"].AsObjectId;
            var trimmedNotes = (notes ?? "").Trim();
            if (trimmedNotes.Length > 1000) trimmedNotes = trimmedNotes.Substring(0, 1000);

            var update = Builders<BsonDocument>.Update
                .Set("settlementStatus", "OVERDUE")
                .Set("status", "AWAITING_SETTLEMENT")
                .Set("priority", "URGENT")
                .Set("settlementEscalatedAt", now)
                .Set("settlementEscalatedBy", actorId)
                .Set("updatedAt", now)
                .Push("events", new BsonDocument
                {
                    { "type", "SETTLEMENT_ESCALATED_OVERDUE" },
                    { "actorId", actorId },
                    { "createdAt", now },
                    { "notes", trimmedNotes }
                });
            if (!String.IsNullOrWhiteSpace(trimmedNotes) && String.IsNullOrWhiteSpace(ReadString(dispute, "settlementNotes")))
            {
                update = update.Set("settlementNotes", trimmedNotes);
            }

            var result = MongoDatabase.Disputes.UpdateOne(
                Builders<BsonDocument>.Filter.Eq("disputeId", disputeId) &
                Builders<BsonDocument>.Filter.Ne("settlementStatus", "SETTLED"),
                update);
            if (result.ModifiedCount != 1)
            {
                error = "Unable to escalate this settlement. Refresh and try again.";
                return false;
            }

            var bookingId = ReadObjectId(dispute, "bookingId") ?? ReadObjectId(booking, "bookingId") ?? disputeId;
            var itemName = ReadString(booking, "itemName", ReadString(dispute, "itemName", "your rental item"));
            var amount = ReadDecimal(dispute, "settlementAmount");
            WriteAudit(actorId, "SETTLEMENT_ESCALATED", "DISPUTE", disputeId,
                new BsonDocument { { "bookingId", bookingId }, { "settlementType", settlementType }, { "amount", amount } });

            var payerId = settlementType == "DAMAGE_FINE" ? borrowerId : ownerId;
            if (payerId.HasValue && payerId.Value != ObjectId.Empty)
            {
                NotificationService.Create(
                    payerId.Value,
                    "SETTLEMENT_ESCALATED",
                    "Overdue Settlement Escalated",
                    "Your overdue ₱" + amount.ToString("N2", CultureInfo.InvariantCulture) + " settlement for \"" + itemName + "\" was escalated to QCU Admin for review.",
                    settlementType == "DAMAGE_FINE" ? "/BorrowedItems/Index" : "/MyRentals/Index");
            }

            var admins = MongoDatabase.Users.Find(x => x.Role == "ADMIN" && x.Status == "ACTIVE").ToList();
            foreach (var admin in admins)
            {
                NotificationService.Create(
                    admin.UserId,
                    "SETTLEMENT_ESCALATED",
                    "Overdue Settlement Escalated",
                    "Non-payment escalation filed for ₱" + amount.ToString("N2", CultureInfo.InvariantCulture) + " on \"" + itemName + "\". Review for account restriction.",
                    "/DisputeManagement/Index");
            }

            return true;
        }

        private static BsonDocument FindDisputeByRecordId(string recordId)
        {
            ObjectId id;
            if (!ObjectId.TryParse(recordId, out id)) return null;
            var byDispute = MongoDatabase.Disputes.Find(Builders<BsonDocument>.Filter.Eq("disputeId", id)).FirstOrDefault();
            if (byDispute != null) return byDispute;
            return MongoDatabase.Disputes
                .Find(Builders<BsonDocument>.Filter.Eq("bookingId", id))
                .SortByDescending(x => x["createdAt"])
                .FirstOrDefault();
        }

        private static void ImportLegacyDisputes()
        {
            var bookings = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("status", "DISPUTED")).Limit(500).ToList();
            foreach (var booking in bookings)
            {
                var bookingId = ReadObjectId(booking, "bookingId");
                if (!bookingId.HasValue || MongoDatabase.Disputes.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value)).Limit(1).Any()) continue;
                RecordDispute(booking, ReadObjectId(booking, "borrowerId") ?? ObjectId.Empty, ReadString(booking, "disputeCategory"), ReadString(booking, "disputeDetails"));
            }
        }

        private static void ApplyNoShowStrikeEscalation(ObjectId userId, ObjectId incidentId, ObjectId adminId, long confirmedCount, string itemName)
        {
            var user = MongoDatabase.Users.Find(x => x.UserId == userId).FirstOrDefault();
            if (user == null || String.Equals(user.Role, "ADMIN", StringComparison.OrdinalIgnoreCase)) return;

            var now = DateTime.UtcNow;
            var id = ObjectId.GenerateNewId();
            if (confirmedCount <= 1)
            {
                var reason = "1st confirmed no-show strike (Item: " + itemName + "). Next confirmed no-show results in an automatic 7-day temporary suspension.";
                MongoDatabase.AccountRestrictions.InsertOne(new BsonDocument
                {
                    { "accountRestrictionId", id }, { "userId", userId }, { "type", "WARNING" }, { "reason", reason }, { "status", "ACTIVE" },
                    { "startDate", now }, { "endDate", BsonNull.Value },
                    { "createdBy", adminId }, { "createdAt", now }, { "updatedAt", now }, { "source", "CONFIRMED_NO_SHOW" }, { "sourceIncidentId", incidentId }
                });
                WriteAudit(adminId, "ACCOUNT_WARNING_ISSUED", "USER", userId, new BsonDocument { { "incidentId", incidentId }, { "strike", 1 }, { "reason", reason } });
                NotificationService.Create(
                    userId,
                    "ACCOUNT_WARNING",
                    "Official Warning (1st No-Show Strike)",
                    reason,
                    "/Dashboard/Index");
            }
            else if (confirmedCount == 2)
            {
                var expiresAt = now.AddDays(7);
                var previousStatus = ResolveRestorableStatus(user, userId);
                var reason = "2nd confirmed no-show strike (Item: " + itemName + "). Automatic 7-day temporary suspension applied.";
                MongoDatabase.AccountRestrictions.InsertOne(new BsonDocument
                {
                    { "accountRestrictionId", id }, { "userId", userId }, { "type", "TEMPORARY_SUSPENSION" }, { "reason", reason }, { "status", "ACTIVE" },
                    { "startDate", now }, { "endDate", expiresAt }, { "previousStatus", previousStatus }, { "expiresAt", expiresAt },
                    { "createdBy", adminId }, { "createdAt", now }, { "updatedAt", now }, { "source", "CONFIRMED_NO_SHOW" }, { "sourceIncidentId", incidentId }
                });
                if (!String.Equals((user.Status ?? "").Trim(), "BANNED", StringComparison.OrdinalIgnoreCase))
                {
                    MongoDatabase.Users.UpdateOne(x => x.UserId == userId,
                        Builders<UserDocument>.Update.Set(x => x.Status, "SUSPENDED").Set(x => x.UpdatedAt, now));
                }
                WriteAudit(adminId, "ACCOUNT_TEMPORARY_SUSPENSION", "USER", userId, new BsonDocument { { "restrictionId", id }, { "incidentId", incidentId }, { "strike", 2 }, { "reason", reason }, { "expiresAt", expiresAt } });
                NotificationService.Create(
                    userId,
                    "ACCOUNT_SUSPENSION",
                    "7-Day Suspension (2nd No-Show Strike)",
                    "Your account has been suspended until " + expiresAt.ToLocalTime().ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture) + " due to a 2nd confirmed no-show (" + itemName + ").",
                    "/Account/Restricted");
            }
            else
            {
                var previousStatus = ResolveRestorableStatus(user, userId);
                var reason = "Confirmed no-show strike #" + confirmedCount + " (Item: " + itemName + "). Automatic permanent ban applied after 3 or more confirmed no-shows.";
                MongoDatabase.AccountRestrictions.InsertOne(new BsonDocument
                {
                    { "accountRestrictionId", id }, { "userId", userId }, { "type", "PERMANENT_BAN" }, { "reason", reason }, { "status", "ACTIVE" },
                    { "startDate", now }, { "endDate", BsonNull.Value }, { "previousStatus", previousStatus },
                    { "createdBy", adminId }, { "createdAt", now }, { "updatedAt", now }, { "source", "CONFIRMED_NO_SHOW" }, { "sourceIncidentId", incidentId }
                });
                MongoDatabase.Users.UpdateOne(x => x.UserId == userId,
                    Builders<UserDocument>.Update.Set(x => x.Status, "BANNED").Set(x => x.UpdatedAt, now));
                WriteAudit(adminId, "ACCOUNT_PERMANENT_BAN", "USER", userId, new BsonDocument { { "restrictionId", id }, { "incidentId", incidentId }, { "strike", confirmedCount }, { "reason", reason } });
                NotificationService.Create(
                    userId,
                    "ACCOUNT_BAN",
                    "Account Permanently Banned (3rd+ No-Show Strike)",
                    reason,
                    "/Account/Restricted");
            }
        }

        private static string ResolveRestorableStatus(UserDocument user, ObjectId userId)
        {
            var current = (user.Status ?? "").Trim().ToUpperInvariant();
            if (!String.IsNullOrWhiteSpace(current) && current != "SUSPENDED" && current != "BANNED")
                return current;

            var fromHistory = MongoDatabase.AccountRestrictions
                .Find(Builders<BsonDocument>.Filter.Eq("userId", userId) & Builders<BsonDocument>.Filter.In("type", BlockingRestrictionTypes))
                .SortBy(x => x["createdAt"])
                .ToList()
                .Select(x => ReadString(x, "previousStatus").Trim().ToUpperInvariant())
                .FirstOrDefault(x => !String.IsNullOrWhiteSpace(x) && x != "SUSPENDED" && x != "BANNED");

            if (!String.IsNullOrWhiteSpace(fromHistory)) return fromHistory;
            return String.Equals(user.VerificationStatus, "APPROVED", StringComparison.OrdinalIgnoreCase) ? "ACTIVE" : "PENDING";
        }

        private static bool HasCurrentBlockingRestriction(ObjectId userId)
        {
            var now = DateTime.UtcNow;
            return MongoDatabase.AccountRestrictions
                .Find(Builders<BsonDocument>.Filter.Eq("userId", userId) &
                      Builders<BsonDocument>.Filter.Regex("status", new BsonRegularExpression("^ACTIVE$", "i")))
                .ToList()
                .Any(x => BlockingRestrictionTypes.Contains(ReadString(x, "type").ToUpperInvariant()) && IsRestrictionCurrent(x, now));
        }

        private static bool IsRestrictionCurrent(BsonDocument record, DateTime now)
        {
            var expires = ReadDate(record, "expiresAt", DateTime.MaxValue);
            return expires > now;
        }

        private static void RestoreUserStatus(ObjectId userId)
        {
            var user = MongoDatabase.Users.Find(x => x.UserId == userId).FirstOrDefault();
            if (user == null || HasCurrentBlockingRestriction(userId)) return;
            var status = ResolveRestorableStatus(user, userId);
            MongoDatabase.Users.UpdateOne(
                Builders<UserDocument>.Filter.Eq(x => x.UserId, userId) &
                Builders<UserDocument>.Filter.Regex(x => x.Status, new BsonRegularExpression("^(?:SUSPENDED|BANNED)$", "i")),
                Builders<UserDocument>.Update.Set(x => x.Status, status).Set(x => x.UpdatedAt, DateTime.UtcNow));
        }

        private static void WriteAudit(ObjectId actorId, string action, string entityType, ObjectId? entityId, BsonDocument details)
        {
            string ipAddress = null;
            try { ipAddress = System.Web.HttpContext.Current?.Request?.UserHostAddress; } catch { }
            MongoDatabase.AuditLogs.InsertOne(new AuditLogDocument
            {
                AuditLogId = ObjectId.GenerateNewId(), UserId = actorId, Action = action, EntityType = entityType,
                EntityId = entityId, Details = details ?? new BsonDocument(), IpAddress = ipAddress, CreatedAt = DateTime.UtcNow
            });
        }

        private static DisputeViewModel ToDispute(BsonDocument doc)
        {
            var booking = FindDisputeBooking(doc);
            var ownerId = ReadObjectId(booking, "ownerId");
            var borrowerId = ReadObjectId(booking, "borrowerId") ?? ReadObjectId(booking, "renterId");
            var reporterId = ReadObjectId(doc, "reporterId") ?? ReadObjectId(doc, "reportedBy") ?? ReadObjectId(doc, "userId");
            if (!reporterId.HasValue)
                reporterId = String.Equals(ReadString(doc, "reporterRole"), "OWNER", StringComparison.OrdinalIgnoreCase) || String.Equals(ReadString(doc, "reporterRole"), "LENDER", StringComparison.OrdinalIgnoreCase) ? ownerId : borrowerId;
            var respondentId = ReadObjectId(doc, "respondentId");
            if (!respondentId.HasValue && reporterId.HasValue)
                respondentId = reporterId == ownerId ? borrowerId : ownerId;
            var reporter = reporterId.HasValue ? MongoDatabase.Users.Find(x => x.UserId == reporterId.Value).FirstOrDefault() : null;
            var respondent = respondentId.HasValue ? MongoDatabase.Users.Find(x => x.UserId == respondentId.Value).FirstOrDefault() : null;
            if (reporter == null && (ownerId.HasValue || borrowerId.HasValue))
            {
                var reporterIsOwner = reporterId.HasValue && reporterId == ownerId ||
                    String.Equals(ReadString(doc, "reporterRole"), "OWNER", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(ReadString(doc, "reporterRole"), "LENDER", StringComparison.OrdinalIgnoreCase);
                reporterId = reporterIsOwner ? ownerId : borrowerId;
                reporter = reporterId.HasValue ? MongoDatabase.Users.Find(x => x.UserId == reporterId.Value).FirstOrDefault() : null;
            }
            if (respondent == null && reporterId.HasValue)
            {
                respondentId = reporterId == ownerId ? borrowerId : ownerId;
                respondent = respondentId.HasValue ? MongoDatabase.Users.Find(x => x.UserId == respondentId.Value).FirstOrDefault() : null;
            }
            var itemId = ReadObjectId(booking, "itemId") ?? ReadObjectId(doc, "itemId");
            var item = itemId.HasValue ? MongoDatabase.Items.Find(x => x.ItemId == itemId.Value).FirstOrDefault() : null;
            var replacementValue = ReadDecimal(booking, "replacementValue");
            if (replacementValue <= 0m && item != null && item.RentalDetails != null) replacementValue = item.RentalDetails.ReplacementValue;
            var bookingReference = ReadString(doc, "requestId");
            if (String.IsNullOrWhiteSpace(bookingReference)) bookingReference = ReadString(booking, "requestId");
            if (String.IsNullOrWhiteSpace(bookingReference)) bookingReference = booking == null ? ReadString(doc, "bookingId") : ReadString(booking, "bookingId");
            var disputeObjectId = ReadObjectId(doc, "disputeId");
            var rawStatus = ReadString(doc, "status", "OPEN").Trim().ToUpperInvariant();
            var displayStatus = rawStatus == "OPEN" ? "Open"
                : rawStatus == "UNDER_REVIEW" ? "Under Review"
                : rawStatus == "INFO_REQUESTED" ? "Info Requested"
                : rawStatus == "AWAITING_SETTLEMENT" ? "Awaiting Settlement"
                : (rawStatus == "RESOLVED" || rawStatus == "CLOSED") ? "Resolved"
                : ReadString(doc, "status", "Open");
            var settlementType = ReadString(doc, "settlementType", "NONE").Trim().ToUpperInvariant();
            var settlementStatus = ReadString(doc, "settlementStatus", "NOT_REQUIRED").Trim().ToUpperInvariant();
            var settlementDueAt = ReadNullableDate(doc, "settlementDueAt");
            var settledAt = ReadNullableDate(doc, "settledAt");
            var escalatedAt = ReadNullableDate(doc, "settlementEscalatedAt");
            if (settlementStatus == "PENDING_SETTLEMENT" && settlementDueAt.HasValue && DateTime.UtcNow >= settlementDueAt.Value)
            {
                settlementStatus = "OVERDUE";
            }
            var payerId = settlementType == "DAMAGE_FINE" ? borrowerId : (settlementType == "REFUND" ? ownerId : (ObjectId?)null);
            var payerUser = payerId.HasValue ? MongoDatabase.Users.Find(x => x.UserId == payerId.Value).FirstOrDefault() : null;
            var rulingIssuedAt = ReadNullableDate(doc, "rulingIssuedAt") ?? ReadNullableDate(doc, "updatedAt");
            var hasPayerRestriction = HasPayerRestriction(payerId, rulingIssuedAt);
            var hasRulingIssued = rawStatus == "AWAITING_SETTLEMENT" || rawStatus == "RESOLVED" || rawStatus == "CLOSED";
            var canResolveCase = rawStatus == "AWAITING_SETTLEMENT" &&
                (settlementStatus == "SETTLED" || (settlementStatus == "OVERDUE" && hasPayerRestriction) || settlementStatus == "NOT_REQUIRED" || settlementType == "NONE");
            var payerConfirmed = Bool(doc, "payerSettlementConfirmed");
            var recipientConfirmed = Bool(doc, "recipientSettlementConfirmed");
            var borrowerConfirmed = settlementType == "DAMAGE_FINE" ? payerConfirmed : (settlementType == "REFUND" ? recipientConfirmed : false);
            var lenderConfirmed = settlementType == "DAMAGE_FINE" ? recipientConfirmed : (settlementType == "REFUND" ? payerConfirmed : false);
            var bookingIdVal = ReadObjectId(doc, "bookingId") ?? ReadObjectId(booking, "bookingId");
            var paymentDoc = bookingIdVal.HasValue
                ? MongoDatabase.Payments.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingIdVal.Value)).FirstOrDefault()
                : null;
            var resolvedSettlementAmount = ResolveSettlementAmount(doc, booking, paymentDoc);
            return new DisputeViewModel
            {
                Id = disputeObjectId.HasValue ? disputeObjectId.Value.ToString() : "", DisputeId = disputeObjectId.HasValue ? disputeObjectId.Value.ToString() : "",
                BookingId = bookingReference,
                ItemName = item != null && !String.IsNullOrWhiteSpace(item.Name) ? item.Name : ReadString(booking, "itemName", ReadString(doc, "itemName", "—")),
                ItemImageUrl = MarketplaceService.GetListingImageUrls(item).FirstOrDefault(),
                ReporterName = reporter == null ? "—" : FullName(reporter), ReporterId = GetStudentNumber(reporter),
                ReporterRole = ParticipantRole(booking, reporterId),
                RespondentName = respondent == null ? "—" : FullName(respondent), RespondentId = GetStudentNumber(respondent),
                RespondentRole = ParticipantRole(booking, respondentId),
                Category = ReadString(doc, "category"), IncidentStatement = ReadString(doc, "incidentStatement", ReadString(doc, "details")),
                Priority = ReadString(doc, "priority", "MEDIUM").Replace("URGENT", "Urgent").Replace("HIGH", "High").Replace("MEDIUM", "Medium").Replace("LOW", "Low"),
                Status = displayStatus,
                DateReported = ReadDate(doc, "createdAt", DateTime.UtcNow).ToLocalTime().ToString("MMM d, yyyy"), AdminNotes = ReadString(doc, "adminNotes", null),
                ReplacementValue = replacementValue,
                DamageFineAmount = ReadDecimal(doc, "damageFineAmount") > 0m ? (decimal?)ReadDecimal(doc, "damageFineAmount") : null,
                IsDamageFineApplied = Bool(doc, "isDamageFineApplied"),
                Adjudication = ReadString(doc, "adjudication", null),
                HasRulingIssued = hasRulingIssued,
                CanResolveCase = canResolveCase,
                PayerUserOid = payerId.HasValue ? payerId.Value.ToString() : "",
                PayerDisplayName = payerUser == null ? "" : FullName(payerUser),
                HasPayerRestriction = hasPayerRestriction,
                SettlementType = settlementType,
                SettlementAmount = resolvedSettlementAmount,
                SettlementStatus = settlementStatus,
                SettlementDueAt = settlementDueAt,
                SettlementDueAtFormatted = settlementDueAt.HasValue ? settlementDueAt.Value.ToLocalTime().ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture) : "",
                SettlementProofUrls = ReadStringArray(doc, "settlementProofUrls"),
                PayerSettlementConfirmed = payerConfirmed,
                RecipientSettlementConfirmed = recipientConfirmed,
                BorrowerSettlementConfirmed = borrowerConfirmed,
                LenderSettlementConfirmed = lenderConfirmed,
                SettledAt = settledAt,
                SettledAtFormatted = settledAt.HasValue ? settledAt.Value.ToLocalTime().ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture) : "",
                SettlementEscalated = escalatedAt.HasValue,
                SettlementEscalatedAtFormatted = escalatedAt.HasValue ? escalatedAt.Value.ToLocalTime().ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture) : "",
                EvidenceUrls = ReadStringArray(doc, "evidenceUrls")
            };
        }

        private static BsonDocument FindDisputeBooking(BsonDocument dispute)
        {
            var bookingId = ReadObjectId(dispute, "bookingId");
            if (bookingId.HasValue)
            {
                var booking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId.Value)).FirstOrDefault();
                if (booking != null) return booking;
            }

            var reference = ReadString(dispute, "requestId");
            if (String.IsNullOrWhiteSpace(reference)) reference = ReadString(dispute, "bookingId");
            if (String.IsNullOrWhiteSpace(reference)) return null;
            return MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("requestId", reference)).FirstOrDefault();
        }

        private static string GetStudentNumber(UserDocument user)
        {
            if (user == null) return "—";
            if (!String.IsNullOrWhiteSpace(user.StudentIdNumber)) return user.StudentIdNumber;
            var application = MongoDatabase.Verifications.Find(x => x.UserId == user.UserId).SortByDescending(x => x.SubmittedAt).FirstOrDefault();
            return application != null && !String.IsNullOrWhiteSpace(application.StudentIdNumber) ? application.StudentIdNumber : "—";
        }

        private static NoShowIncidentViewModel ToNoShow(BsonDocument doc)
        {
            var reporter = ReadObjectId(doc, "reportedBy"); var subject = ReadObjectId(doc, "subjectUserId");
            var reporterUser = reporter.HasValue ? MongoDatabase.Users.Find(x => x.UserId == reporter.Value).FirstOrDefault() : null;
            var subjectUser = subject.HasValue ? MongoDatabase.Users.Find(x => x.UserId == subject.Value).FirstOrDefault() : null;
            return new NoShowIncidentViewModel
            {
                Id = doc.GetValue("noShowIncidentId", ObjectId.Empty).ToString(), BookingId = ReadString(doc, "bookingId"), RequestId = ReadString(doc, "requestId"),
                ItemName = ReadString(doc, "itemName", "Rental item"), ReporterName = reporterUser == null ? "Student" : FullName(reporterUser),
                ReporterRole = ReadString(doc, "reporterRole"), SubjectName = subjectUser == null ? "Student" : FullName(subjectUser),
                Status = ReadString(doc, "status", "PENDING"), Reason = ReadString(doc, "reason"), AdminNotes = ReadString(doc, "adminNotes"),
                ReportedAt = ReadDate(doc, "reportedAt", DateTime.UtcNow).ToLocalTime(), ReviewedAt = ReadNullableDate(doc, "reviewedAt")
            };
        }

        private static UserAccountRowViewModel ToUserRow(UserDocument user)
        {
            return new UserAccountRowViewModel { Id = user.UserId.ToString(), Name = FullName(user), Email = user.SchoolEmail ?? "", StudentNumber = user.StudentIdNumber ?? "", Role = user.Role ?? "STUDENT", Status = user.Status ?? "UNKNOWN", VerificationStatus = user.VerificationStatus ?? "UNKNOWN", CreatedAt = user.CreatedAt };
        }

        private static AccountRestrictionRowViewModel ToRestriction(BsonDocument doc)
        {
            var userId = ReadObjectId(doc, "userId"); var user = userId.HasValue ? MongoDatabase.Users.Find(x => x.UserId == userId.Value).FirstOrDefault() : null;
            var createdBy = ReadObjectId(doc, "createdBy"); var admin = createdBy.HasValue ? MongoDatabase.Users.Find(x => x.UserId == createdBy.Value).FirstOrDefault() : null;
            return new AccountRestrictionRowViewModel
            {
                Id = doc.GetValue("accountRestrictionId", ObjectId.Empty).ToString(), UserId = userId.HasValue ? userId.Value.ToString() : "",
                UserName = user == null ? "Student" : FullName(user), Type = ReadString(doc, "type"), Status = ReadString(doc, "status"),
                Reason = ReadString(doc, "reason"), CreatedBy = admin == null ? "Administrator" : FullName(admin),
                CreatedAt = ReadDate(doc, "createdAt", DateTime.UtcNow).ToLocalTime(), ExpiresAt = ReadNullableDate(doc, "expiresAt")?.ToLocalTime()
            };
        }

        private static RatingReviewRowViewModel ToReview(BsonDocument doc)
        {
            var reviewerId = ReadObjectId(doc, "reviewerId"); var reviewedId = ReadObjectId(doc, "reviewedUserId");
            var reviewer = reviewerId.HasValue ? MongoDatabase.Users.Find(x => x.UserId == reviewerId.Value).FirstOrDefault() : null;
            var reviewed = reviewedId.HasValue ? MongoDatabase.Users.Find(x => x.UserId == reviewedId.Value).FirstOrDefault() : null;
            var itemId = ReadObjectId(doc, "itemId"); var item = itemId.HasValue ? MongoDatabase.Items.Find(x => x.ItemId == itemId.Value).FirstOrDefault() : null;
            var id = doc.GetValue("ratingId", ObjectId.Empty).ToString();
            return new RatingReviewRowViewModel
            {
                Id = id, BookingId = ReadString(doc, "bookingId"), ItemName = item == null ? "Rental item" : item.Name,
                ReviewerName = reviewer == null ? "Student" : FullName(reviewer), ReviewedUserName = reviewed == null ? "Student" : FullName(reviewed),
                ItemRating = ReadNullableInt(doc, "itemRating"), OwnerRating = ReadNullableInt(doc, "ownerRating") ?? ReadNullableInt(doc, "rating"),
                Review = ReadString(doc, "review"), Status = Bool(doc, "isReported") ? "REPORTED" : "VISIBLE",
                ReportReason = ReadString(doc, "reportReason"), CreatedAt = ReadDate(doc, "createdAt", DateTime.UtcNow).ToLocalTime()
            };
        }

        private static AuditLogRowViewModel ToAuditRow(AuditLogDocument doc)
        {
            var actor = MongoDatabase.Users.Find(x => x.UserId == doc.UserId).FirstOrDefault();
            return new AuditLogRowViewModel { Id = doc.AuditLogId.ToString(), ActorName = actor == null ? "System" : FullName(actor), Action = doc.Action ?? "", EntityType = doc.EntityType ?? "", EntityId = doc.EntityId.HasValue ? doc.EntityId.Value.ToString() : "", Summary = FormatAuditDetails(doc.Details), CreatedAt = doc.CreatedAt.ToLocalTime() };
        }

        private static string FormatAuditDetails(BsonDocument details)
        {
            if (details == null || details.ElementCount == 0) return "No additional details";
            return String.Join(" · ", details.Elements.Select(element =>
                Regex.Replace(element.Name, "([a-z0-9])([A-Z])", "$1 $2").Replace('_', ' ').Trim()
                + ": " + FormatAuditValue(element.Value)));
        }

        private static string FormatAuditValue(BsonValue value)
        {
            if (value == null || value.IsBsonNull) return "—";
            if (value.IsString) return value.AsString;
            if (value.IsObjectId) return value.AsObjectId.ToString();
            if (value.IsBsonDocument)
                return String.Join(", ", value.AsBsonDocument.Elements.Select(element =>
                    Regex.Replace(element.Name, "([a-z0-9])([A-Z])", "$1 $2").Replace('_', ' ').Trim()
                    + ": " + FormatAuditValue(element.Value)));
            if (value.IsBsonArray) return String.Join(", ", value.AsBsonArray.Select(FormatAuditValue));
            return value.ToString();
        }

        private static string FullName(UserDocument user)
        {
            var name = ((user.FirstName ?? "") + " " + (user.LastName ?? "")).Trim();
            return String.IsNullOrWhiteSpace(name) ? (user.Username ?? user.SchoolEmail ?? "Student") : name;
        }

        private static string ParticipantRole(BsonDocument booking, ObjectId? userId)
        {
            var ownerId = ReadObjectId(booking, "ownerId");
            if (!ownerId.HasValue || !userId.HasValue) return "Student";
            return ownerId.Value == userId.Value ? "Lender" : "Borrower";
        }

        private static string ReadString(BsonDocument doc, string key, string fallback = "")
        {
            if (doc == null || !doc.Contains(key) || doc[key].IsBsonNull) return fallback;
            return doc[key].ToString();
        }

        private static decimal ReadDecimal(BsonDocument doc, string key, decimal fallback = 0m)
        {
            if (doc == null || !doc.Contains(key) || doc[key].IsBsonNull) return fallback;
            var val = doc[key];
            if (val.IsNumeric) return val.ToDecimal();
            decimal parsed;
            return val.IsString && decimal.TryParse(val.AsString, NumberStyles.Any, CultureInfo.InvariantCulture, out parsed) ? parsed : fallback;
        }

        internal static decimal ResolveSettlementAmount(BsonDocument dispDoc, BsonDocument bookingDoc, BsonDocument paymentDoc, decimal baseFee = 0m)
        {
            if (dispDoc == null) return 0m;
            var sType = ReadString(dispDoc, "settlementType", "NONE").Trim().ToUpperInvariant();
            if (sType != "DAMAGE_FINE" && sType != "REFUND") return 0m;

            var sAmount = ReadDecimal(dispDoc, "settlementAmount");
            if (sAmount > 0m) return Math.Round(sAmount, 2, MidpointRounding.AwayFromZero);

            if (sType == "DAMAGE_FINE")
            {
                var fineAmt = ReadDecimal(dispDoc, "damageFineAmount");
                if (fineAmt > 0m) return Math.Round(fineAmt, 2, MidpointRounding.AwayFromZero);

                if (Bool(dispDoc, "isDamageFineApplied") && bookingDoc != null)
                {
                    var repVal = ReadDecimal(bookingDoc, "replacementValue");
                    if (repVal <= 0m)
                    {
                        var itemId = ReadObjectId(bookingDoc, "itemId");
                        var item = itemId.HasValue ? MongoDatabase.Items.Find(x => x.ItemId == itemId.Value).FirstOrDefault() : null;
                        if (item != null && item.RentalDetails != null) repVal = item.RentalDetails.ReplacementValue;
                    }
                    if (repVal > 0m)
                    {
                        var adj = ReadString(dispDoc, "adjudication", "").Trim().ToUpperInvariant();
                        return Math.Round(adj == "MUTUAL_ACCORD" ? repVal / 2m : repVal, 2, MidpointRounding.AwayFromZero);
                    }
                }
                return 0m;
            }

            var refunded = ReadDecimal(paymentDoc, "refundedAmount");
            if (refunded > 0m) return Math.Round(refunded, 2, MidpointRounding.AwayFromZero);

            if (baseFee <= 0m) baseFee = ReadDecimal(paymentDoc, "amount");
            if (baseFee <= 0m && bookingDoc != null)
            {
                foreach (var k in new[] { "estimatedFee", "rentalFee", "totalFee", "totalAmount" })
                {
                    var v = ReadDecimal(bookingDoc, k);
                    if (v > 0m) { baseFee = v; break; }
                }
            }
            if (baseFee > 0m)
            {
                var adj = ReadString(dispDoc, "adjudication", "").Trim().ToUpperInvariant();
                return Math.Round(adj == "MUTUAL_ACCORD" ? baseFee * 0.5m : baseFee, 2, MidpointRounding.AwayFromZero);
            }
            return 0m;
        }

        /// <summary>True when the dispute category denotes an item that was never returned.</summary>
        private static bool IsNotReturned(string category)
        {
            if (String.IsNullOrWhiteSpace(category)) return false;
            var norm = category.Replace("_", " ").Replace("-", " ").Trim();
            return norm.IndexOf("NOT RETURNED", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   norm.IndexOf("NOTRETURNED", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsItemDamage(string category)
        {
            return !String.IsNullOrWhiteSpace(category) &&
                (category.IndexOf("ITEM DAMAGE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 category.IndexOf("DAMAGE", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static ObjectId? ReadObjectId(BsonDocument doc, string key)
        {
            if (doc == null || !doc.Contains(key) || doc[key].IsBsonNull) return null;
            if (doc[key].IsObjectId) return doc[key].AsObjectId;
            ObjectId id; return ObjectId.TryParse(doc[key].ToString(), out id) ? (ObjectId?)id : null;
        }

        private static DateTime ReadDate(BsonDocument doc, string key, DateTime fallback)
        {
            if (doc == null || !doc.Contains(key) || !doc[key].IsValidDateTime) return fallback;
            return doc[key].ToUniversalTime();
        }

        private static DateTime? ReadNullableDate(BsonDocument doc, string key)
        {
            if (doc == null || !doc.Contains(key) || !doc[key].IsValidDateTime) return null;
            return doc[key].ToUniversalTime();
        }

        private static int? ReadNullableInt(BsonDocument doc, string key)
        {
            if (doc == null || !doc.Contains(key) || !doc[key].IsNumeric) return null;
            return doc[key].ToInt32();
        }

        private static bool Bool(BsonDocument doc, string key)
        {
            return doc != null && doc.Contains(key) && doc[key].IsBoolean && doc[key].AsBoolean;
        }

        private static IList<string> ReadStringArray(BsonDocument doc, string key)
        {
            if (doc == null || !doc.Contains(key) || !doc[key].IsBsonArray) return new List<string>();
            return doc[key].AsBsonArray.Where(x => !x.IsBsonNull).Select(x => x.ToString()).ToList();
        }
    }
}

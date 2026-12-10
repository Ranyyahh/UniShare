using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Services;
using UniShare.Models;

namespace UniShare.Controllers
{
    [Authorize]
    public class MyRentalsController : Controller
    {
        // GET: /MyRentals or /MyRentals/Index
        [HttpGet]
        public ActionResult Index()
        {
            ViewBag.Title = "Rentals";
            ObjectId userId;
            if (!ObjectId.TryParse(User.Identity.Name, out userId)) return new HttpStatusCodeResult(401);
            BorrowedItemsService.RefreshOverdue(userId);
            var model = new MyRentalsViewModel
            {
                Rentals = BookingService.ForOwner(userId)
                    .Where(x => x.GetValue("borrowerId", BsonNull.Value).ToString() != userId.ToString())
                    .Select(x => MapBooking(x, userId))
                    .OrderByDescending(x => x.RequestDate).ToList(),
                IncomingRequests = BookingService.ForOwner(userId)
                    .Where(x => new[] { "PENDING", "REQUESTED" }.Contains(x.GetValue("status", "").ToString().Trim().ToUpperInvariant()))
                    .Where(x => x.GetValue("borrowerId", BsonNull.Value).ToString() != userId.ToString())
                    .Select(x => MapBooking(x, userId)).ToList()
            };

            // Summary cards are counted from the records, so they always agree with the table
            // (the page script keeps them in sync when a rental changes status).
            int overdue = model.Rentals.Count(r => r.Status == "Overdue");
            int disputed = model.Rentals.Count(r => r.Status == "Disputed");
            model.Summary = new RentalSummaryDto
            {
                TotalRentals = model.Rentals.Count,
                PendingRequests = model.Rentals.Count(r => r.Status == "Pending"),
                ActiveRentals = model.Rentals.Count(r => r.Status == "Ongoing"),
                NeedAttention = overdue + disputed,
                OverdueCount = overdue,
                DisputedCount = disputed
            };

            return View(model);
        }

        [HttpGet]
        public ActionResult Details(string id)
        {
            ObjectId userId;
            if (!ObjectId.TryParse(User.Identity.Name, out userId)) return new HttpStatusCodeResult(401);
            var booking = BookingService.GetForParticipant(id, userId);
            if (booking == null) return HttpNotFound();
            var model = MapBooking(booking, userId);
            var ownerValue = booking.GetValue("ownerId", BsonNull.Value);
            var isOwner = ownerValue.IsObjectId && ownerValue.AsObjectId == userId;
            var payment = PaymentFeeService.GetPayment(id, userId);
            ObjectId bookingObjectId;
            var lateFee = ObjectId.TryParse(id, out bookingObjectId)
                ? MongoDatabase.LateFees.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingObjectId)).FirstOrDefault() : null;
            var savedMethod = payment == null ? "CASH" : payment.GetValue("paymentMethod", "CASH").ToString();
            model.PaymentMethod = String.Equals(savedMethod, "CASH", StringComparison.OrdinalIgnoreCase) ? "Cash" : savedMethod;
            model.PaymentStatus = payment == null ? "UNPAID" : payment.GetValue("status", "UNPAID").ToString();
            var amountValue = payment == null ? BsonNull.Value : payment.GetValue("amount", BsonNull.Value);
            model.PaymentAmount = amountValue.IsNumeric ? amountValue.ToDecimal() : model.RentalFee;
            model.PaymentPaidAt = PaymentDate(payment, "paidAt");
            model.PaymentConfirmedAt = PaymentDate(payment, "confirmedAt");
            model.EstimatedLateFee = lateFee != null && lateFee.GetValue("amount", BsonNull.Value).IsNumeric ? lateFee["amount"].ToDecimal() : 0m;
            model.FinalLateFee = lateFee != null && lateFee.GetValue("finalAmount", BsonNull.Value).IsNumeric ? (decimal?)lateFee["finalAmount"].ToDecimal() : null;
            model.LateFeeStatus = lateFee == null ? "" : lateFee.GetValue("status", "").ToString();
            model.CanFinalizeLateFee = isOwner && model.LateFeeStatus == "ESTIMATED";
            model.CanChoosePayment = !isOwner && (model.PaymentStatus == "UNPAID" || model.PaymentStatus == "PENDING") &&
                !new[] { "CANCELLED", "CANCELED", "DECLINED", "REJECTED", "EXPIRED" }.Contains(booking.GetValue("status", "").ToString().ToUpperInvariant());
            model.CanConfirmPayment = isOwner && (model.PaymentStatus == "UNPAID" || model.PaymentStatus == "PENDING") && !String.IsNullOrWhiteSpace(model.PaymentMethod);
            var status = booking.GetValue("status", "").ToString().Trim().ToUpperInvariant();
            var isPast = new[] { "COMPLETED", "COMPLETE", "RETURNED", "CANCELLED", "CANCELED", "DECLINED", "REJECTED", "EXPIRED" }.Contains(status);
            model.BackAction = isOwner ? (isPast ? "PastTransactions" : "Ongoing") : "Index";
            model.BackController = isOwner ? "MyListings" : "MyRentals";
            return View(model);
        }

        private static string PaymentDate(BsonDocument payment, string field)
        {
            if (payment == null) return null;
            var value = payment.GetValue(field, BsonNull.Value);
            return value.IsValidDateTime ? value.ToUniversalTime().ToLocalTime().ToString("MMM d, yyyy h:mm tt") : null;
        }

        [HttpPost, ValidateAntiForgeryToken, VerifiedStudent]
        public ActionResult ChoosePayment(string bookingId)
        {
            ObjectId borrowerId;
            if (!ObjectId.TryParse(User.Identity.Name, out borrowerId)) return new HttpStatusCodeResult(401);
            var saved = PaymentFeeService.SelectMethod(bookingId, borrowerId);
            TempData[saved ? "Success" : "Error"] = saved ? "Payment method saved. Ask the owner to confirm receipt after payment." : "Payment method could not be saved.";
            return RedirectToAction("Details", new { id = bookingId });
        }

        [HttpPost, ValidateAntiForgeryToken, VerifiedStudent]
        public ActionResult ConfirmPayment(string bookingId)
        {
            ObjectId ownerId;
            var isAjax = Request.IsAjaxRequest() ||
                string.Equals(Request.Headers["Accept"], "application/json", StringComparison.OrdinalIgnoreCase) ||
                (Request.Headers["Accept"] ?? "").IndexOf("application/json", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!ObjectId.TryParse(User.Identity.Name, out ownerId))
            {
                if (isAjax) return Json(new { ok = false, message = "Please sign in again." });
                return new HttpStatusCodeResult(401);
            }
            var saved = PaymentFeeService.ConfirmReceipt(bookingId, ownerId);
            if (isAjax)
            {
                return Json(new
                {
                    ok = saved,
                    message = saved ? "Cash payment receipt confirmed." : "No unpaid cash payment awaits confirmation.",
                    paymentStatus = saved ? "PAID" : ""
                });
            }
            TempData[saved ? "Success" : "Error"] = saved ? "Payment receipt confirmed." : "No unpaid payment awaits confirmation.";
            return RedirectToAction("Details", new { id = bookingId });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult FinalizeLateFee(string bookingId, decimal finalAmount, string notes)
        {
            ObjectId actorId;
            if (!ObjectId.TryParse(User.Identity.Name, out actorId)) return new HttpStatusCodeResult(401);
            var saved = PaymentFeeService.FinalizeLateFee(bookingId, actorId, User.IsInRole("ADMIN"), finalAmount, notes);
            TempData[saved ? "Success" : "Error"] = saved ? "Final late fee saved." : "The late fee could not be finalized.";
            return RedirectToAction("Details", new { id = bookingId });
        }

        [HttpGet]
        public ActionResult History()
        {
            ObjectId userId;
            if (!ObjectId.TryParse(User.Identity.Name, out userId)) return new HttpStatusCodeResult(401);
            var history = BookingService.ForRenter(userId).Where(x => new[] { "COMPLETED", "COMPLETE", "DECLINED", "CANCELLED", "CANCELED", "EXPIRED" }.Contains(x.GetValue("status", "").ToString().ToUpperInvariant())).ToList();
            return View(history.Select(MapBooking).ToList());
        }

        [HttpGet]
        public ActionResult HistoryData()
        {
            ObjectId userId;
            if (!ObjectId.TryParse(User.Identity.Name, out userId)) return new HttpStatusCodeResult(401);
            var closed = new[] { "COMPLETED", "COMPLETE", "RETURNED", "DECLINED", "CANCELLED", "CANCELED", "EXPIRED", "REJECTED" };
            var ownerRows = BookingService.ForOwner(userId)
                .Where(x => closed.Contains(x.GetValue("status", "").ToString().Trim().ToUpperInvariant()))
                .Select(x => MapBooking(x, userId))
                .Select(x => new { x.RequestDate, row = new { x.RequestId, x.ItemName, Participant = x.BorrowerName, Role = "Owner", x.RequestDateFormatted, x.Status, x.RentalFeeFormatted } });
            var renterRows = BookingService.ForRenter(userId)
                .Where(x => closed.Contains(x.GetValue("status", "").ToString().Trim().ToUpperInvariant()))
                .Select(x => MapBooking(x, userId))
                .Select(x => new { x.RequestDate, row = new { x.RequestId, x.ItemName, Participant = x.OwnerName, Role = "Borrower", x.RequestDateFormatted, x.Status, x.RentalFeeFormatted } });
            var rows = ownerRows.Concat(renterRows).OrderByDescending(x => x.RequestDate).Select(x => x.row).ToList();
            return Json(rows, JsonRequestBehavior.AllowGet);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult ConfirmHandover(string id, string condition)
        {
            ObjectId userId;
            if (!ObjectId.TryParse(User.Identity.Name, out userId)) return Json(new { ok = false, message = "Please sign in again." });
            if (!BorrowedItemsService.IsValidHandoverCondition(condition) && !BorrowedItemsService.HasRecordedHandoverCondition(id, userId))
            {
                Response.StatusCode = 400;
                return Json(new { ok = false, message = "Select an item handover condition before confirming handover." });
            }
            var booking = BookingService.GetForParticipant(id, userId);
            var saved = false;
            if (booking != null)
            {
                var ownerValue = booking.GetValue("ownerId", BsonNull.Value);
                var borrowerValue = booking.GetValue("borrowerId", booking.GetValue("renterId", BsonNull.Value));
                var isOwner = ownerValue.IsObjectId && ownerValue.AsObjectId == userId;
                var isBorrower = (borrowerValue.IsObjectId && borrowerValue.AsObjectId == userId) ||
                                 (borrowerValue.IsString && string.Equals(borrowerValue.AsString, userId.ToString(), StringComparison.OrdinalIgnoreCase));
                if (isOwner) saved = BorrowedItemsService.ConfirmHandoverByOwner(userId, id, condition);
                else if (isBorrower) saved = BorrowedItemsService.ConfirmHandover(userId, id, condition);
            }
            booking = BookingService.GetForParticipant(id, userId);
            var handoverValue = booking == null ? BsonNull.Value : booking.GetValue("handoverAt", BsonNull.Value);
            var expectedReturnValue = booking == null ? BsonNull.Value : booking.GetValue("expectedReturnAt", booking.GetValue("endDate", BsonNull.Value));
            return Json(new { ok = saved, message = saved ? "Your handover confirmation has been saved." : "This handover is no longer awaiting your confirmation.", ownerConfirmed = booking != null && booking.GetValue("ownerHandoverConfirmed", false).ToBoolean(), borrowerConfirmed = booking != null && booking.GetValue("borrowerHandoverConfirmed", booking.GetValue("handoverConfirmed", false)).ToBoolean(), status = booking == null ? "" : booking.GetValue("status", "").ToString(), handoverAt = handoverValue.IsValidDateTime ? handoverValue.ToUniversalTime().ToString("o") : "", expectedReturnAt = expectedReturnValue.IsValidDateTime ? expectedReturnValue.ToUniversalTime().ToString("o") : "" });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult ConfirmReturn(string id)
        {
            ObjectId ownerId;
            if (!ObjectId.TryParse(User.Identity.Name, out ownerId)) return Json(new { ok = false, message = "Please sign in again." });
            ObjectId bookingId;
            var booking = ObjectId.TryParse(id, out bookingId)
                ? MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) & Builders<BsonDocument>.Filter.Eq("ownerId", ownerId)).FirstOrDefault()
                : null;
            if (booking == null || !new[] { "RETURN_REQUESTED", "RETURN PENDING" }.Contains(booking.GetValue("status", "").ToString().Trim().ToUpperInvariant()))
                return Json(new { ok = false, message = "This return is no longer awaiting owner confirmation." });
            if (!PaymentFeeService.HasConfirmedPayment(booking))
                return Json(new { ok = false, message = "Cannot complete return while rental payment is still unpaid. Confirm payment receipt first." });
            var saved = BorrowedItemsService.ConfirmReturnByOwner(ownerId, id);
            return Json(new { ok = saved, message = saved ? "The return confirmation has been saved." : "This return is no longer awaiting owner confirmation, or the rental payment is still unpaid." });
        }

        internal static RentalRecordDto MapBooking(BsonDocument booking)
        {
            return MapBooking(booking, ObjectId.Empty);
        }

        private static RentalRecordDto MapBooking(BsonDocument booking, ObjectId viewerId)
        {
            var itemValue = booking.GetValue("itemId", BsonNull.Value);
            var item = itemValue.IsObjectId ? MongoDatabase.Items.Find(x => x.ItemId == itemValue.AsObjectId).FirstOrDefault() : null;
            var borrowerValue = booking.GetValue("borrowerId", BsonNull.Value);
            var borrower = borrowerValue.IsObjectId ? MongoDatabase.Users.Find(x => x.UserId == borrowerValue.AsObjectId).FirstOrDefault() : null;
            var ownerValue = booking.GetValue("ownerId", BsonNull.Value);
            var owner = ownerValue.IsObjectId ? MongoDatabase.Users.Find(x => x.UserId == ownerValue.AsObjectId).FirstOrDefault() : null;
            var itemLocation = item == null ? "" : MarketplaceService.FormatLocation(item.Location);
            var handoverLocation = FirstAvailableOr("Location not recorded",
                booking.GetValue("handoverLocation", "").ToString(),
                item == null || item.Location == null ? "" : item.Location.HandoverLocation,
                itemLocation,
                owner == null ? "" : owner.Campus);
            var requestedStartValue = booking.GetValue("handoverDate", booking.GetValue("startDate", BsonDateTime.Create(DateTime.UtcNow)));
            var requestedStartUtc = requestedStartValue.IsValidDateTime ? requestedStartValue.ToUniversalTime() : DateTime.UtcNow;
            var requestedStart = requestedStartUtc.ToLocalTime();
            var actualStartValue = booking.GetValue("handoverAt", booking.GetValue("handoverConfirmedAt", BsonNull.Value));
            DateTime? actualStartUtc = actualStartValue.IsValidDateTime ? (DateTime?)actualStartValue.ToUniversalTime() : null;
            var startUtc = actualStartUtc ?? requestedStartUtc;
            var start = startUtc.ToLocalTime();
            var hoursValue = booking.GetValue("durationHours", 1);
            var hours = hoursValue.IsNumeric ? hoursValue.ToInt32() : 1;
            var storedExpectedValue = booking.GetValue("expectedReturnAt", booking.GetValue("endDate", BsonNull.Value));
            var expectedReturnUtc = actualStartUtc.HasValue
                ? (booking.Contains("expectedReturnAt") && booking["expectedReturnAt"].IsValidDateTime
                    ? booking["expectedReturnAt"].ToUniversalTime()
                    : RentalPricing.AddDuration(actualStartUtc.Value, hours))
                : (storedExpectedValue.IsValidDateTime ? storedExpectedValue.ToUniversalTime() : RentalPricing.AddDuration(startUtc, hours));
            var expectedReturn = expectedReturnUtc.ToLocalTime();
            var status = booking.GetValue("status", "PENDING").ToString();
            var feeValue = booking.GetValue("estimatedFee", booking.GetValue("rentalFee", booking.GetValue("totalFee", BsonInt32.Create(0))));
            decimal fee = feeValue.IsNumeric ? feeValue.ToDecimal() : 0m;
            var replacementValueValue = booking.GetValue("replacementValue", BsonNull.Value);
            var replacementValue = replacementValueValue.IsNumeric
                ? replacementValueValue.ToDecimal()
                : (item == null || item.RentalDetails == null ? 0m : item.RentalDetails.ReplacementValue);
            var fullName = borrower == null ? "Student" : (borrower.FirstName + " " + borrower.LastName).Trim();
            if (String.IsNullOrWhiteSpace(fullName)) fullName = booking.GetValue("borrowerName", "Student").ToString();
            var hourlyRate = item == null ? 0d : RentalPricing.GetHourlyRate(item.RentalDetails);
            if (hourlyRate <= 0d)
            {
                var savedRate = booking.GetValue("hourlyRate", booking.GetValue("pricePerHour", BsonNull.Value));
                var effectiveHours = hours == -3 ? (3d / 60d) : hours;
                hourlyRate = savedRate.IsNumeric ? savedRate.ToDouble() : (effectiveHours > 0 ? (double)fee / effectiveHours : 0d);
            }
            var docDurationUnit = booking.GetValue("durationUnitHours", BsonNull.Value);
            var durationUnitHours = docDurationUnit.IsNumeric
                ? docDurationUnit.ToInt32()
                : (item != null ? RentalPricing.GetDurationUnitHours(item.RentalDetails) : 1);
            if (durationUnitHours == 0 || (durationUnitHours < 0 && durationUnitHours != -3)) durationUnitHours = 1;
            var docRateAmount = booking.GetValue("rateAmount", BsonNull.Value);
            var rateAmount = docRateAmount.IsNumeric
                ? docRateAmount.ToDecimal()
                : (item != null ? RentalPricing.GetRateAmount(item.RentalDetails) : 0m);
            if (rateAmount <= 0m && hourlyRate > 0d)
            {
                var unitSpan = durationUnitHours == -3 ? (3m / 60m) : durationUnitHours;
                rateAmount = Math.Round((decimal)hourlyRate * unitSpan, 2, MidpointRounding.AwayFromZero);
            }
            var ownerName = owner == null ? booking.GetValue("ownerName", "Owner").ToString() : FirstAvailableOr("Owner", (owner.FirstName + " " + owner.LastName).Trim(), owner.Username, booking.GetValue("ownerName", "Owner").ToString());
            var noShowReported = AdminAccountabilityService.HasOpenNoShowReport(booking);
            var isDisputed = String.Equals(status, "DISPUTED", StringComparison.OrdinalIgnoreCase) || booking.Contains("disputedAt") || booking.Contains("disputeAdjudication") || booking.Contains("disputeResolvedAt");
            BsonDocument disputeDoc = null;
            if (isDisputed || noShowReported)
            {
                var bookingObjectId = booking.GetValue("bookingId", BsonNull.Value);
                if (bookingObjectId.IsObjectId)
                {
                    disputeDoc = MongoDatabase.Disputes
                        .Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingObjectId.AsObjectId))
                        .SortByDescending(x => x["createdAt"])
                        .FirstOrDefault();
                }
            }
            var reporterValue = disputeDoc == null ? BsonNull.Value : disputeDoc.GetValue("reporterId", BsonNull.Value);
            var reporterByOwner = reporterValue.IsObjectId && ownerValue.IsObjectId && reporterValue.AsObjectId == ownerValue.AsObjectId;
            var reporterRole = reporterValue.IsObjectId ? (reporterByOwner ? "Lender" : "Borrower") : "";
            var reporterName = reporterRole == "Lender" ? ownerName : (reporterRole == "Borrower" ? fullName : "");
            var disputeCategory = FirstAvailableOr("",
                disputeDoc == null ? "" : disputeDoc.GetValue("category", "").ToString(),
                booking.GetValue("disputeCategory", "").ToString(),
                booking.GetValue("disputeReason", "").ToString());
            var disputeDescription = FirstAvailableOr("",
                disputeDoc == null ? "" : disputeDoc.GetValue("details", "").ToString(),
                booking.GetValue("disputeDetails", "").ToString(),
                disputeDoc == null ? "" : disputeDoc.GetValue("incidentStatement", "").ToString(),
                booking.GetValue("disputeReason", "").ToString());
            var disputeSubmittedAt = disputeDoc != null
                ? FirstAvailableOr(FormatDate(booking, "disputedAt"), FormatDate(disputeDoc, "createdAt"))
                : FormatDate(booking, "disputedAt");
            var disputeEvidence = new List<string>();
            if (disputeDoc != null)
            {
                var rawEvidence = disputeDoc.GetValue("evidenceUrls", BsonNull.Value);
                if (rawEvidence.IsBsonArray)
                {
                    foreach (var entry in rawEvidence.AsBsonArray)
                    {
                        var url = entry == null || entry.IsBsonNull ? "" : NormalizeEvidenceUrl(entry.ToString());
                        if (!String.IsNullOrWhiteSpace(url)) disputeEvidence.Add(url);
                    }
                }
                else if (rawEvidence.IsString && !String.IsNullOrWhiteSpace(rawEvidence.AsString))
                {
                    var text = rawEvidence.AsString.Trim();
                    if (text.StartsWith("["))
                    {
                        try
                        {
                            var arr = MongoDB.Bson.Serialization.BsonSerializer.Deserialize<BsonArray>(text);
                            foreach (var entry in arr)
                            {
                                var url = entry == null || entry.IsBsonNull ? "" : NormalizeEvidenceUrl(entry.ToString());
                                if (!String.IsNullOrWhiteSpace(url)) disputeEvidence.Add(url);
                            }
                        }
                        catch
                        {
                            var url = NormalizeEvidenceUrl(text);
                            if (!String.IsNullOrWhiteSpace(url)) disputeEvidence.Add(url);
                        }
                    }
                    else
                    {
                        var url = NormalizeEvidenceUrl(text);
                        if (!String.IsNullOrWhiteSpace(url)) disputeEvidence.Add(url);
                    }
                }
            }
            var respondentStatement = "";
            var respondentSubmittedAt = "";
            var respondentEvidence = new List<string>();
            if (disputeDoc != null)
            {
                foreach (var key in new[] { "respondentStatement", "counterStatement", "respondentReply", "response" })
                {
                    if (disputeDoc.Contains(key) && disputeDoc[key].IsString && !String.IsNullOrWhiteSpace(disputeDoc[key].AsString))
                    {
                        respondentStatement = disputeDoc[key].AsString;
                        break;
                    }
                }
                respondentSubmittedAt = FormatDate(disputeDoc, "respondentSubmittedAt");
                var rawRespEv = disputeDoc.GetValue("respondentEvidenceUrls", BsonNull.Value);
                if (rawRespEv.IsBsonArray)
                {
                    foreach (var entry in rawRespEv.AsBsonArray)
                    {
                        var url = entry == null || entry.IsBsonNull ? "" : NormalizeEvidenceUrl(entry.ToString());
                        if (!String.IsNullOrWhiteSpace(url)) respondentEvidence.Add(url);
                    }
                }
            }
            var bookingObjectIdForPayment = booking.GetValue("bookingId", BsonNull.Value);
            var paymentDoc = bookingObjectIdForPayment.IsObjectId
                ? MongoDatabase.Payments.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingObjectIdForPayment.AsObjectId)).FirstOrDefault()
                : null;
            var rawPayStatus = paymentDoc == null ? "UNPAID" : paymentDoc.GetValue("status", "UNPAID").ToString().Trim().ToUpperInvariant();
            if (String.IsNullOrWhiteSpace(rawPayStatus) || rawPayStatus == "UNCONFIRMED") rawPayStatus = "UNPAID";
            var rawPayMethod = paymentDoc == null ? "CASH" : paymentDoc.GetValue("paymentMethod", "CASH").ToString();
            var isOwnerViewer = !viewerId.Equals(ObjectId.Empty) &&
                ownerValue.IsObjectId && ownerValue.AsObjectId == viewerId &&
                borrowerValue.IsObjectId && borrowerValue.AsObjectId != viewerId;
            var normalizedBookingStatus = (status ?? "").Trim().ToUpperInvariant();
            var isClosedForPayment = new[] { "CANCELLED", "CANCELED", "DECLINED", "REJECTED", "EXPIRED", "COMPLETED", "COMPLETE" }.Contains(normalizedBookingStatus);
            var canConfirmPay = isOwnerViewer && !isClosedForPayment &&
                rawPayStatus != "PAID" && rawPayStatus != "CONFIRMED" && rawPayStatus != "COMPLETED" &&
                rawPayStatus != "VOIDED" && rawPayStatus != "REFUNDED" && rawPayStatus != "DISPUTED";

            var bookingIdOid = booking.GetValue("bookingId", BsonNull.Value).IsObjectId
                ? booking["bookingId"].AsObjectId
                : ObjectId.Empty;
            var conversationId = !viewerId.Equals(ObjectId.Empty) && bookingIdOid != ObjectId.Empty
                ? ChatroomService.FindConversationIdForBooking(viewerId, bookingIdOid)
                : "";

            string payStatusLabel, dispCode, dispStatusFromHelper, dispRuling, dispSummary;
            decimal refundedAmt, finalChargedAmt;
            var settlement = BorrowedItemsService.PopulatePaymentAndDisputeSummary(
                booking,
                bookingIdOid,
                viewerId,
                fee,
                out payStatusLabel,
                out refundedAmt,
                out finalChargedAmt,
                out dispCode,
                out dispStatusFromHelper,
                out dispRuling,
                out dispSummary);

            var borrowerOid = borrowerValue.IsObjectId ? borrowerValue.AsObjectId : ObjectId.Empty;
            var borrowerRatingSummary = MarketplaceService.GetBorrowerRatingSummary(borrowerOid);
            BsonDocument lenderReviewDoc = null;
            if (bookingIdOid != ObjectId.Empty)
            {
                lenderReviewDoc = MongoDatabase.Ratings.Find(
                    Builders<BsonDocument>.Filter.Eq("bookingId", bookingIdOid) &
                    Builders<BsonDocument>.Filter.Eq("reviewerRole", "LENDER")).FirstOrDefault();
            }
            var rawBorrowerRating = booking.GetValue("borrowerRating", lenderReviewDoc == null ? BsonNull.Value : lenderReviewDoc.GetValue("rating", lenderReviewDoc.GetValue("borrowerRating", BsonNull.Value)));
            int? submittedBorrowerRating = rawBorrowerRating.IsNumeric ? (int?)rawBorrowerRating.ToInt32() : null;
            var submittedBorrowerReview = FirstAvailableOr("",
                booking.GetValue("borrowerReview", "").ToString(),
                lenderReviewDoc == null ? "" : lenderReviewDoc.GetValue("review", lenderReviewDoc.GetValue("comment", "")).ToString());
            var submittedBorrowerRatedAt = FirstAvailableOr("",
                FormatDate(booking, "borrowerRatedAt"),
                lenderReviewDoc == null ? "" : FormatDate(lenderReviewDoc, "createdAt"));
            var hasReviewedBorrower = submittedBorrowerRating.HasValue || lenderReviewDoc != null;
            var isCompletedStatus = String.Equals(status, "COMPLETED", StringComparison.OrdinalIgnoreCase);
            var canReviewBorrower = isCompletedStatus && viewerId != ObjectId.Empty && ownerValue.IsObjectId && ownerValue.AsObjectId == viewerId && !hasReviewedBorrower;

            return new RentalRecordDto
            {
                BookingObjectId = booking.GetValue("bookingId", ObjectId.Empty).ToString(),
                ConversationId = conversationId,
                BorrowerId = borrowerValue.IsObjectId ? borrowerValue.AsObjectId.ToString() : borrowerValue.ToString(),
                OwnerId = ownerValue.IsObjectId ? ownerValue.AsObjectId.ToString() : ownerValue.ToString(),
                ItemId = itemValue.IsObjectId ? itemValue.AsObjectId.ToString() : itemValue.ToString(),
                PaymentStatusLabel = payStatusLabel,
                RefundedAmount = refundedAmt,
                FinalChargedAmount = finalChargedAmt,
                DisputeCode = dispCode,
                DisputeRuling = dispRuling,
                DisputeResolutionSummary = dispSummary,
                DamageFineAmount = disputeDoc == null || !disputeDoc.GetValue("damageFineAmount", BsonNull.Value).IsNumeric
                    ? (decimal?)null : disputeDoc["damageFineAmount"].ToDecimal(),
                IsDamageFineApplied = disputeDoc != null && disputeDoc.GetValue("isDamageFineApplied", false).ToBoolean(),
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
                CanManageRequest = isOwnerViewer,
                BorrowerRating = borrowerRatingSummary.Item1,
                BorrowerReviewCount = borrowerRatingSummary.Item2,
                CanReviewBorrower = canReviewBorrower,
                HasReviewedBorrower = hasReviewedBorrower,
                SubmittedBorrowerRating = submittedBorrowerRating,
                SubmittedBorrowerReview = submittedBorrowerReview,
                SubmittedBorrowerRatedAtFormatted = submittedBorrowerRatedAt,
                PaymentMethod = String.Equals(rawPayMethod, "CASH", StringComparison.OrdinalIgnoreCase) ? "Cash" : rawPayMethod,
                PaymentStatus = rawPayStatus,
                CanConfirmPayment = canConfirmPay,
                RequestId = booking.GetValue("requestId", booking.GetValue("bookingId", "").ToString()).ToString(),
                ItemName = item == null ? booking.GetValue("itemName", "Item").ToString() : item.Name,
                BorrowerName = fullName, BorrowerInitials = string.Concat(fullName.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Take(2).Select(x => char.ToUpperInvariant(x[0]))),
                BorrowerProgram = ProfileDetails(borrower),
                RequestDate = booking.GetValue("createdAt", BsonDateTime.Create(DateTime.UtcNow)).ToUniversalTime().ToLocalTime(),
                RequestDateFormatted = booking.GetValue("createdAt", BsonDateTime.Create(DateTime.UtcNow)).ToUniversalTime().ToLocalTime().ToString("MMM d, yyyy"),
                HandoverDate = start,
                HandoverAt = actualStartUtc.HasValue ? actualStartUtc.Value.ToString("o") : "",
                ExpectedReturnAt = expectedReturnUtc.ToString("o"),
                HandoverDateFormatted = start.ToString("MMM d, yyyy"),
                ExpectedReturnDate = expectedReturn, ExpectedReturnFormatted = expectedReturn.ToString("MMM d, yyyy h:mm tt"),
                HandoverTimeFormatted = start.ToString("h:mm tt"),
                HandoverScheduleFormatted = actualStartUtc.HasValue
                    ? start.ToString("MMM d, yyyy · h:mm tt")
                    : (requestedStart.ToString("MMM d, yyyy") + " · " + booking.GetValue("handoverTime", requestedStart.ToString("hh:mm tt"))),
                Duration = hours == -3 ? "3 mins" : hours + " hour" + (hours == 1 ? "" : "s"), DurationHours = hours,
                GracePeriodMinutes = 0,
                GracePeriodSeconds = RentalPricing.DefaultGraceSeconds,
                RentalFee = fee, RentalFeeFormatted = "₱" + fee.ToString("N2"), ReplacementValue = replacementValue, Status = ToDisplayStatus(status),
                ReturnedAtFormatted = FormatDate(booking, "returnedAt", "returnRequestedAt", "actualReturnAt", "actualReturnDate", "returnDate"),
                CompletedAtFormatted = FormatDate(booking, "completedAt", "returnedAt", "actualReturnAt", "actualReturnDate", "returnDate"),
                OwnerReturnConditionConfirmed = booking.GetValue("ownerReturnConditionConfirmed", false).ToBoolean(),
                OwnerReturnCondition = booking.GetValue("ownerReturnCondition", "").ToString(),
                OwnerReturnConditionNotes = booking.GetValue("ownerReturnConditionNotes", "").ToString(),
                OwnerName = ownerName,
                OwnerInitials = string.Concat(ownerName.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Take(2).Select(x => char.ToUpperInvariant(x[0]))),
                DisputeCategory = disputeCategory,
                DisputeDescription = disputeDescription,
                DisputeStatus = !string.IsNullOrWhiteSpace(dispStatusFromHelper) ? dispStatusFromHelper : (disputeDoc != null && disputeDoc.GetValue("status", BsonNull.Value).IsString ? disputeDoc["status"].AsString.Trim().ToUpperInvariant() : ""),
                DisputeSubmittedAtFormatted = disputeSubmittedAt,
                DisputeEvidenceUrls = disputeEvidence,
                IsDisputeReporter = !viewerId.Equals(ObjectId.Empty) && reporterValue.IsObjectId && reporterValue.AsObjectId == viewerId,
                DisputeReporterRole = reporterRole,
                DisputeReporterName = reporterName,
                RespondentStatement = respondentStatement,
                RespondentSubmittedAtFormatted = respondentSubmittedAt,
                RespondentEvidenceUrls = respondentEvidence,
                OwnerProgram = ProfileDetails(owner),
                ItemLocation = FirstAvailableOr("Location not recorded", itemLocation, owner == null ? "" : owner.Campus),
                HandoverLocation = handoverLocation,
                ItemImageUrl = item == null ? "" : MarketplaceService.GetListingImageUrls(item).FirstOrDefault() ?? "",
                HourlyRate = (decimal)hourlyRate,
                HourlyRateFormatted = rateAmount > 0m ? "₱" + rateAmount.ToString("N2") : (hourlyRate > 0d ? "₱" + hourlyRate.ToString("N2") : "Rate not recorded"),
                RateAmount = rateAmount,
                DurationUnitHours = durationUnitHours,
                RateUnitLabel = RentalPricing.FormatUnitSuffix(durationUnitHours),
                RateDisplayFormatted = rateAmount > 0m ? RentalPricing.FormatRateDisplay(rateAmount, durationUnitHours, true) : "Rate not recorded",
                RequestNote = booking.GetValue("notes", "").ToString(), Category = item == null ? booking.GetValue("category", "Rental item").ToString() : FirstAvailableOr("Rental item", item.Category, booking.GetValue("category", "Rental item").ToString()),
                BorrowerHandoverConfirmed = booking.GetValue("borrowerHandoverConfirmed", booking.GetValue("handoverConfirmed", false)).ToBoolean() ||
                    new[] { "ONGOING", "ACTIVE", "OVERDUE", "RETURN_REQUESTED", "RETURN PENDING", "COMPLETED", "COMPLETE", "RETURNED", "DISPUTED" }.Contains(status.Trim().ToUpperInvariant()),
                OwnerHandoverConfirmed = booking.GetValue("ownerHandoverConfirmed", false).ToBoolean() ||
                    new[] { "ONGOING", "ACTIVE", "OVERDUE", "RETURN_REQUESTED", "RETURN PENDING", "COMPLETED", "COMPLETE", "RETURNED", "DISPUTED" }.Contains(status.Trim().ToUpperInvariant()),
                BorrowerHandoverConfirmedAt = FormatDate(booking, "borrowerHandoverConfirmedAt"),
                OwnerHandoverConfirmedAt = FormatDate(booking, "ownerHandoverConfirmedAt"),
                CanReportNoShow = AdminAccountabilityService.CanReportNoShow(booking, viewerId),
                NoShowReported = AdminAccountabilityService.HasOpenNoShowReport(booking),
                DeclineReason = booking.GetValue("declineReason", "").ToString(), DeclineNote = booking.GetValue("declineNotes", "").ToString(),
                DeclinedAtFormatted = FormatDate(booking, "declinedAt"), AcceptedAtFormatted = FormatDate(booking, "acceptedAt")
            };
        }

        private static string NormalizeEvidenceUrl(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return "";
            var path = raw.Trim().Replace("\\", "/");
            if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }
            if (path.StartsWith("wwwroot/", StringComparison.OrdinalIgnoreCase))
            {
                path = path.Substring("wwwroot/".Length);
            }
            else if (path.StartsWith("/wwwroot/", StringComparison.OrdinalIgnoreCase))
            {
                path = path.Substring("/wwwroot/".Length);
            }
            if (path.StartsWith("~/"))
            {
                return System.Web.VirtualPathUtility.ToAbsolute(path);
            }
            if (!path.StartsWith("/"))
            {
                path = "/" + path;
            }
            return path;
        }

        private static string ProfileDetails(UserDocument user)
        {
            if (user == null) return "Verified student";
            var details = new[] { user.Program, user.YearLevel, user.Section }
                .Where(value => !String.IsNullOrWhiteSpace(value)).Select(value => value.Trim()).ToList();
            if (details.Count == 0 && !String.IsNullOrWhiteSpace(user.Campus)) details.Add(user.Campus.Trim());
            return details.Count > 0 ? String.Join(" · ", details) : "Verified student";
        }

        private static string FirstAvailableOr(string fallback, params string[] values)
        {
            return values.FirstOrDefault(value => !String.IsNullOrWhiteSpace(value))?.Trim() ?? fallback;
        }

        private static string FormatDate(BsonDocument booking, params string[] keys)
        {
            foreach (var key in keys)
            {
                var value = booking.GetValue(key, BsonNull.Value);
                if (value.IsValidDateTime) return value.ToUniversalTime().ToLocalTime().ToString("MMM d, yyyy h:mm tt");
                DateTime parsed;
                if (value.IsString && DateTime.TryParse(value.AsString, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out parsed))
                    return parsed.ToLocalTime().ToString("MMM d, yyyy h:mm tt");
            }
            return "";
        }

        private static string ToDisplayStatus(string status)
        {
            if (string.IsNullOrWhiteSpace(status)) return "Pending";
            var raw = status.Trim().ToUpperInvariant();
            if (raw == "RETURN_REQUESTED" || raw == "RETURN PENDING") return "Returned";
            var normalized = raw.Replace('_', ' ').ToLowerInvariant();
            return char.ToUpperInvariant(normalized[0]) + normalized.Substring(1);
        }

        // Preserve the earlier pending-request cancellation endpoint.
        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Cancel(string id)
        {
            ObjectId bookingId, renterId;
            if (!ObjectId.TryParse(id, out bookingId) || !ObjectId.TryParse(User.Identity.Name, out renterId)) return new HttpStatusCodeResult(400);
            var cancelled = BookingService.Cancel(bookingId, renterId);
            TempData[cancelled ? "Success" : "Error"] = cancelled ? "Request cancelled." : "Only your pending request can be cancelled.";
            return RedirectToAction("Index");
        }

        [HttpPost, ValidateAntiForgeryToken, VerifiedStudent]
        public ActionResult CancelAccepted(string id)
        {
            ObjectId bookingId, ownerId;
            if (!ObjectId.TryParse(id, out bookingId) || !ObjectId.TryParse(User.Identity.Name, out ownerId))
                return Json(new { ok = false, message = "Please sign in again." });

            var cancelled = BookingService.CancelAcceptedByOwner(bookingId, ownerId);
            if (!cancelled) Response.StatusCode = 409;
            return Json(new
            {
                ok = cancelled,
                message = cancelled
                    ? "The accepted rental has been cancelled."
                    : "This rental can no longer be cancelled. It may have started or already changed state."
            });
        }

        [HttpPost, ValidateAntiForgeryToken, VerifiedStudent]
        public ActionResult SubmitBorrowerReview(string id, int rating, string review)
        {
            ObjectId ownerId;
            if (!ObjectId.TryParse(User.Identity.Name, out ownerId))
                return Json(new { ok = false, message = "Please sign in again." });

            var result = BorrowedItemsService.SubmitRoleBasedReview(ownerId, id, rating, null, review);
            if (!result.Success)
            {
                Response.StatusCode = result.StatusCode > 0 ? result.StatusCode : 400;
                return Json(new { ok = false, message = result.Message });
            }

            double? borrowerRating = null;
            int borrowerReviewCount = 0;
            ObjectId bookingId;
            if (ObjectId.TryParse(id, out bookingId))
            {
                var booking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId)).FirstOrDefault();
                if (booking != null)
                {
                    var bVal = booking.GetValue("borrowerId", booking.GetValue("renterId", BsonNull.Value));
                    ObjectId bOid;
                    if (bVal.IsObjectId) bOid = bVal.AsObjectId;
                    else if (bVal.IsString && ObjectId.TryParse(bVal.AsString, out bOid)) { }
                    else bOid = ObjectId.Empty;

                    if (bOid != ObjectId.Empty)
                    {
                        var summary = MarketplaceService.GetBorrowerRatingSummary(bOid);
                        borrowerRating = summary.Item1;
                        borrowerReviewCount = summary.Item2;
                    }
                }
            }

            return Json(new
            {
                ok = true,
                message = result.Message,
                rating = rating,
                review = (review ?? "").Trim(),
                ratedAtFormatted = DateTime.UtcNow.ToLocalTime().ToString("MMM d, yyyy h:mm tt"),
                borrowerRating = borrowerRating,
                borrowerReviewCount = borrowerReviewCount
            });
        }

    }
}


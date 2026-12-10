using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Models;
using UniShare.Services;

namespace UniShare.Controllers
{
    [Authorize]
    [VerifiedStudent]
    public class BorrowedItemsController : Controller
    {
        [HttpGet]
        public ActionResult Index(string status)
        {
            ObjectId borrowerId;
            if (!ObjectId.TryParse(User.Identity.Name, out borrowerId)) return new HttpStatusCodeResult(401);
            ViewBag.Status = NormalizeTab(status);
            return View(BorrowedItemsService.GetForBorrower(borrowerId));
        }

        [HttpGet]
        public ActionResult Details(string id)
        {
            ObjectId borrowerId;
            if (!ObjectId.TryParse(User.Identity.Name, out borrowerId)) return new HttpStatusCodeResult(401);
            var record = BorrowedItemsService.GetDetails(borrowerId, id);
            return record == null ? (ActionResult)HttpNotFound() : Json(record, JsonRequestBehavior.AllowGet);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult ConfirmHandover(string id, bool received, string condition)
        {
            if (!received) return Json(new { ok = false, message = "Confirm that you received the item before continuing." });
            ObjectId borrowerId;
            if (!ObjectId.TryParse(User.Identity.Name, out borrowerId)) return Json(new { ok = false, message = "Please sign in again." });
            if (!BorrowedItemsService.IsValidHandoverCondition(condition) && !BorrowedItemsService.HasRecordedHandoverCondition(id, borrowerId))
            {
                Response.StatusCode = 400;
                return Json(new { ok = false, message = "Select an item handover condition before confirming handover." });
            }
            return Run(() => BorrowedItemsService.ConfirmHandover(borrowerId, id, condition), "Your handover confirmation has been recorded.", "This handover is no longer awaiting your confirmation.");
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult ConfirmHandoverByOwner(string id)
        {
            ObjectId ownerId;
            if (!ObjectId.TryParse(User.Identity.Name, out ownerId)) return new HttpStatusCodeResult(401);
            var confirmed = BorrowedItemsService.ConfirmHandoverByOwner(ownerId, id);
            TempData[confirmed ? "Success" : "Error"] = confirmed
                ? "Your handover confirmation has been recorded. The rental is active once both parties confirm."
                : "This rental is no longer awaiting your handover confirmation.";
            return RedirectToAction("Ongoing", "MyListings");
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult ReturnItem(string id, bool returned)
        {
            if (!returned) return Json(new { ok = false, message = "Confirm that you returned the item before continuing." });
            ObjectId borrowerId;
            if (!ObjectId.TryParse(User.Identity.Name, out borrowerId)) return Json(new { ok = false, message = "Please sign in again." });
            try
            {
                string error;
                var changed = BorrowedItemsService.RequestReturnWithError(borrowerId, id, out error);
                if (!changed) Response.StatusCode = 400;
                return Json(new { ok = changed, message = changed ? "Return request sent to the item owner." : (error ?? "This rental cannot be returned from its current status.") });
            }
            catch
            {
                Response.StatusCode = 409;
                return Json(new { ok = false, message = "This rental changed while you were viewing it. Refresh the page and try again." });
            }
        }

        // Owner confirmation is kept separate from the borrower's return request.
        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult ConfirmReturn(string id)
        {
            ObjectId ownerId;
            if (!ObjectId.TryParse(User.Identity.Name, out ownerId)) return Json(new { ok = false, message = "Please sign in again." });
            return Run(() => BorrowedItemsService.ConfirmReturnByOwner(ownerId, id), "Return confirmed.", "The return is not awaiting confirmation, or the rental payment is still unpaid.");
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Rate(string id, int? itemConditionRating, int? itemRating, int? ownerRating, int? rating, string review)
        {
            ObjectId userId;
            if (!ObjectId.TryParse(User.Identity.Name, out userId))
            {
                Response.StatusCode = 401;
                return Json(new { ok = false, message = "Please sign in again." });
            }
            var resolvedOwnerRating = ownerRating ?? rating ?? 0;
            var resolvedItemRating = itemConditionRating ?? itemRating;
            var result = BorrowedItemsService.SubmitRoleBasedReview(userId, id, resolvedOwnerRating, resolvedItemRating, review);
            if (!result.Success)
            {
                Response.StatusCode = result.StatusCode > 0 ? result.StatusCode : 400;
            }
            return Json(new { ok = result.Success, message = result.Message });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult CancelRequest(string id, string reason)
        {
            ObjectId borrowerId;
            if (!ObjectId.TryParse(User.Identity.Name, out borrowerId))
            {
                Response.StatusCode = 401;
                return Json(new { ok = false, message = "Please sign in again." });
            }

            ObjectId recordId;
            if (!ObjectId.TryParse(id, out recordId))
            {
                Response.StatusCode = 400;
                return Json(new { ok = false, message = "Invalid booking reference." });
            }

            var bookingId = recordId;
            var booking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", recordId)).FirstOrDefault();
            if (booking == null)
            {
                var rental = MongoDatabase.Rentals.Find(Builders<BsonDocument>.Filter.Eq("rentalId", recordId)).FirstOrDefault();
                if (rental != null && rental.GetValue("bookingId", BsonNull.Value).IsObjectId)
                {
                    bookingId = rental["bookingId"].AsObjectId;
                }
            }

            var cancelled = BookingService.CancelWithReason(bookingId, borrowerId, reason);
            if (!cancelled)
            {
                Response.StatusCode = 400;
                return Json(new { ok = false, message = "Only pending requests that have not been approved or started can be cancelled." });
            }

            return Json(new { ok = true, message = "Your rental request has been cancelled and the slot has been released.", status = "Cancelled" });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Dispute(string id, string reason, string details, System.Web.HttpPostedFileBase[] evidenceFiles)
        {
            ObjectId participantId;
            if (!ObjectId.TryParse(User.Identity.Name, out participantId)) return Json(new { ok = false, message = "Please sign in again." });
            if (string.IsNullOrWhiteSpace(reason) || reason.Length > 100 || (details ?? "").Length > 400)
                return Json(new { ok = false, message = "Select a reason and check the details." });
            var evidence = new List<string>();
            try
            {
                evidence = SaveEvidencePhotos(evidenceFiles);
                var evidenceUrls = evidence.Select(x => System.Web.VirtualPathUtility.ToAbsolute("~/Uploads/" + x)).ToList();
                var saved = BorrowedItemsService.SubmitDispute(participantId, id, reason, details, evidenceUrls);
                if (!saved) DeleteConditionPhotos(evidence);
                return Json(new { ok = saved, message = saved ? "Dispute sent for review." : "A dispute cannot be submitted for this rental." });
            }
            catch (InvalidDataException ex)
            {
                DeleteConditionPhotos(evidence);
                return Json(new { ok = false, message = ex.Message });
            }
            catch (MongoException)
            {
                DeleteConditionPhotos(evidence);
                Response.StatusCode = 503;
                return Json(new { ok = false, message = "The dispute could not be saved." });
            }
        }

        [HttpPost, ValidateAntiForgeryToken, VerifiedStudent]
        public ActionResult CounterStatement(string id, string statement, System.Web.HttpPostedFileBase[] evidenceFiles)
        {
            ObjectId respondentId;
            if (!ObjectId.TryParse(User.Identity.Name, out respondentId))
                return Json(new { ok = false, message = "Please sign in again." });

            var trimmed = (statement ?? "").Trim();
            if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length > 1000)
                return Json(new { ok = false, message = "Enter a counter-statement (up to 1,000 characters)." });

            var evidence = new List<string>();
            try
            {
                evidence = SaveEvidencePhotos(evidenceFiles);
                var evidenceUrls = evidence.Select(x => System.Web.VirtualPathUtility.ToAbsolute("~/Uploads/" + x)).ToList();
                DateTime submittedAt;
                var saved = AdminAccountabilityService.SubmitCounterStatement(respondentId, id, trimmed, evidenceUrls, out submittedAt);
                if (!saved)
                {
                    DeleteConditionPhotos(evidence);
                    return Json(new { ok = false, message = "A counter-statement cannot be submitted for this dispute." });
                }
                return Json(new
                {
                    ok = true,
                    message = "Counter-statement submitted for administrator review.",
                    respondentStatement = trimmed,
                    respondentSubmittedAtFormatted = submittedAt.ToLocalTime().ToString("MMM d, yyyy h:mm tt", System.Globalization.CultureInfo.InvariantCulture),
                    respondentEvidenceUrls = evidenceUrls
                });
            }
            catch (InvalidDataException ex)
            {
                DeleteConditionPhotos(evidence);
                return Json(new { ok = false, message = ex.Message });
            }
            catch (MongoException)
            {
                DeleteConditionPhotos(evidence);
                Response.StatusCode = 503;
                return Json(new { ok = false, message = "The counter-statement could not be saved." });
            }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult RecordCondition(string id, string phase, string condition, string notes, System.Web.HttpPostedFileBase[] photos)
        {
            ObjectId actorId;
            if (!ObjectId.TryParse(User.Identity.Name, out actorId)) return Json(new { ok = false, message = "Please sign in again." });
            if ((notes ?? "").Length > 1000 || (photos ?? new System.Web.HttpPostedFileBase[0]).Length > 5)
                return Json(new { ok = false, message = "Check the notes and photo count." });
            var savedPhotos = new List<string>();
            try
            {
                savedPhotos = SaveEvidencePhotos(photos);
                var saved = BorrowedItemsService.RecordCondition(actorId, id, phase, condition, notes, savedPhotos);
                if (!saved) DeleteConditionPhotos(savedPhotos);
                return Json(new { ok = saved, message = saved ? "Condition record saved." : "Condition records can only be added by a booking participant during handover or return." });
            }
            catch (InvalidDataException ex)
            {
                DeleteConditionPhotos(savedPhotos);
                return Json(new { ok = false, message = ex.Message });
            }
            catch (IOException)
            {
                DeleteConditionPhotos(savedPhotos);
                Response.StatusCode = 500;
                return Json(new { ok = false, message = "The condition photos could not be saved." });
            }
            catch (MongoException)
            {
                DeleteConditionPhotos(savedPhotos);
                Response.StatusCode = 503;
                return Json(new { ok = false, message = "The condition record could not be saved." });
            }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult SubmitOverduePaymentProof(string id, System.Web.HttpPostedFileBase proofFile)
        {
            ObjectId borrowerId;
            if (!ObjectId.TryParse(User.Identity.Name, out borrowerId))
                return Json(new { ok = false, message = "Please sign in again." });

            var savedPhotos = new List<string>();
            try
            {
                if (proofFile == null || proofFile.ContentLength == 0)
                    return Json(new { ok = false, message = "Please attach a proof of payment image." });

                savedPhotos = SaveEvidencePhotos(new[] { proofFile });
                var proofUrl = savedPhotos.Select(x => System.Web.VirtualPathUtility.ToAbsolute("~/Uploads/" + x)).FirstOrDefault();
                decimal amount;
                string error;
                var saved = PaymentFeeService.SubmitOverduePaymentProof(borrowerId, id, proofUrl, out amount, out error);
                if (!saved)
                {
                    DeleteConditionPhotos(savedPhotos);
                    Response.StatusCode = 400;
                }
                return Json(new
                {
                    ok = saved,
                    message = saved ? "Overdue proof of payment submitted. Waiting for lender confirmation." : (error ?? "Unable to submit overdue payment proof."),
                    overdueFeeAmount = saved ? amount : 0m,
                    overduePaymentStatus = saved ? "PROOF_SUBMITTED" : null,
                    overduePaymentProofUrl = saved ? proofUrl : null,
                    overdueProofSubmittedAtFormatted = saved ? DateTime.Now.ToString("MMM d, yyyy h:mm tt", System.Globalization.CultureInfo.InvariantCulture) : "",
                    overduePaymentConfirmed = false
                });
            }
            catch (InvalidDataException ex)
            {
                DeleteConditionPhotos(savedPhotos);
                Response.StatusCode = 400;
                return Json(new { ok = false, message = ex.Message });
            }
            catch (IOException)
            {
                DeleteConditionPhotos(savedPhotos);
                Response.StatusCode = 500;
                return Json(new { ok = false, message = "The proof of payment image could not be saved." });
            }
            catch (MongoException)
            {
                DeleteConditionPhotos(savedPhotos);
                Response.StatusCode = 503;
                return Json(new { ok = false, message = "The overdue payment proof could not be saved." });
            }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult ConfirmOverduePayment(string id)
        {
            ObjectId ownerId;
            if (!ObjectId.TryParse(User.Identity.Name, out ownerId))
                return Json(new { ok = false, message = "Please sign in again." });
            try
            {
                string error;
                var saved = PaymentFeeService.ConfirmOverduePaymentReceived(ownerId, id, out error);
                if (!saved) Response.StatusCode = 400;
                return Json(new
                {
                    ok = saved,
                    message = saved ? "Overdue payment confirmed. The borrower can now return the item." : (error ?? "Unable to confirm overdue payment."),
                    overduePaymentStatus = saved ? "CONFIRMED" : null,
                    overduePaymentConfirmed = saved
                });
            }
            catch (MongoException)
            {
                Response.StatusCode = 503;
                return Json(new { ok = false, message = "Overdue payment confirmation could not be saved." });
            }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult SubmitSettlementProof(string id, System.Web.HttpPostedFileBase[] proofFiles)
        {
            ObjectId actorId;
            if (!ObjectId.TryParse(User.Identity.Name, out actorId))
                return Json(new { ok = false, message = "Please sign in again." });

            var savedPhotos = new List<string>();
            try
            {
                savedPhotos = SaveEvidencePhotos(proofFiles);
                var proofUrls = savedPhotos.Select(x => System.Web.VirtualPathUtility.ToAbsolute("~/Uploads/" + x)).ToList();
                string error;
                BsonDocument updated;
                var saved = AdminAccountabilityService.SubmitSettlementProof(actorId, id, proofUrls, out updated, out error);
                if (!saved)
                {
                    DeleteConditionPhotos(savedPhotos);
                    Response.StatusCode = 400;
                }
                var sType = updated != null && updated.Contains("settlementType") && !updated["settlementType"].IsBsonNull
                    ? updated["settlementType"].AsString.Trim().ToUpperInvariant() : "NONE";
                return Json(new
                {
                    ok = saved,
                    message = saved ? "Proof of payment submitted. Waiting for recipient confirmation." : (error ?? "Unable to submit proof of payment."),
                    settlementStatus = saved ? "PROOF_SUBMITTED" : null,
                    settlementProofUrls = saved ? proofUrls : null,
                    payerSettlementConfirmed = saved,
                    borrowerSettlementConfirmed = saved && sType == "DAMAGE_FINE",
                    lenderSettlementConfirmed = saved && sType == "REFUND"
                });
            }
            catch (InvalidDataException ex)
            {
                DeleteConditionPhotos(savedPhotos);
                Response.StatusCode = 400;
                return Json(new { ok = false, message = ex.Message });
            }
            catch (IOException)
            {
                DeleteConditionPhotos(savedPhotos);
                Response.StatusCode = 500;
                return Json(new { ok = false, message = "The proof of payment photos could not be saved." });
            }
            catch (MongoException)
            {
                DeleteConditionPhotos(savedPhotos);
                Response.StatusCode = 503;
                return Json(new { ok = false, message = "The proof of payment could not be saved." });
            }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult ConfirmSettlementReceived(string id)
        {
            ObjectId actorId;
            if (!ObjectId.TryParse(User.Identity.Name, out actorId))
                return Json(new { ok = false, message = "Please sign in again." });
            try
            {
                string error;
                BsonDocument updated;
                var saved = AdminAccountabilityService.ConfirmSettlementReceived(actorId, id, out updated, out error);
                if (!saved) Response.StatusCode = 400;
                var settledVal = updated != null ? updated.GetValue("settledAt", BsonNull.Value) : BsonNull.Value;
                var settledFmt = settledVal.IsValidDateTime
                    ? settledVal.ToUniversalTime().ToLocalTime().ToString("MMM d, yyyy h:mm tt", System.Globalization.CultureInfo.InvariantCulture)
                    : "";
                return Json(new
                {
                    ok = saved,
                    message = saved ? "Settlement receipt confirmed. Admin can now Resolve Case." : (error ?? "Unable to confirm settlement receipt."),
                    settlementStatus = saved ? "SETTLED" : null,
                    payerSettlementConfirmed = saved,
                    recipientSettlementConfirmed = saved,
                    borrowerSettlementConfirmed = saved,
                    lenderSettlementConfirmed = saved,
                    settledAtFormatted = settledFmt
                });
            }
            catch (MongoException)
            {
                Response.StatusCode = 503;
                return Json(new { ok = false, message = "Settlement confirmation could not be saved." });
            }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult EscalateSettlement(string id, string notes)
        {
            ObjectId actorId;
            if (!ObjectId.TryParse(User.Identity.Name, out actorId))
                return Json(new { ok = false, message = "Please sign in again." });
            try
            {
                string error;
                var saved = AdminAccountabilityService.EscalateOverdueSettlement(actorId, id, notes, out error);
                if (!saved) Response.StatusCode = 400;
                return Json(new
                {
                    ok = saved,
                    message = saved ? "Non-payment escalated to QCU Admin Dispute Management for review." : (error ?? "Unable to escalate this settlement."),
                    settlementStatus = saved ? "OVERDUE" : null
                });
            }
            catch (MongoException)
            {
                Response.StatusCode = 503;
                return Json(new { ok = false, message = "Settlement escalation could not be saved." });
            }
        }
        
        private void DeleteConditionPhotos(IEnumerable<string> photos)
        {
            var folder = Server.MapPath("~/Uploads");
            foreach (var photo in photos)
            {
                try { System.IO.File.Delete(Path.Combine(folder, Path.GetFileName(photo))); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private List<string> SaveEvidencePhotos(System.Web.HttpPostedFileBase[] files)
        {
            if ((files ?? new System.Web.HttpPostedFileBase[0]).Length > 5) throw new InvalidDataException("Upload up to five photos.");
            var saved = new List<string>();
            try
            {
                foreach (var file in files ?? new System.Web.HttpPostedFileBase[0])
                {
                    if (file == null || file.ContentLength == 0) continue;
                    var ext = Path.GetExtension(Path.GetFileName(file.FileName)).ToLowerInvariant();
                    if (file.ContentLength > 5 * 1024 * 1024 || (ext != ".jpg" && ext != ".jpeg" && ext != ".png" && ext != ".webp" && ext != ".gif"))
                        throw new InvalidDataException("Use JPG, PNG, WEBP, or GIF photos up to 5 MB each.");
                    var header = new byte[12];
                    var read = file.InputStream.Read(header, 0, header.Length);
                    file.InputStream.Position = 0;
                    var isJpeg = read >= 3 && header[0] == 0xff && header[1] == 0xd8 && header[2] == 0xff;
                    var isPng = read >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4e && header[3] == 0x47 && header[4] == 0x0d && header[5] == 0x0a && header[6] == 0x1a && header[7] == 0x0a;
                    var isGif = read >= 6 && header[0] == 0x47 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x38;
                    var isWebp = read >= 12 && header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46 && header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50;
                    if (!isJpeg && !isPng && !isGif && !isWebp) throw new InvalidDataException("The uploaded file is not a valid image (JPG, PNG, WEBP, or GIF).");
                    var fileName = Guid.NewGuid().ToString("N") + ext;
                    var folder = Server.MapPath("~/Uploads");
                    Directory.CreateDirectory(folder);
                    file.SaveAs(Path.Combine(folder, fileName));
                    saved.Add(fileName);
                }
                return saved;
            }
            catch { DeleteConditionPhotos(saved); throw; }
        }

        private JsonResult Run(Func<bool> action, string success, string failure)
        {
            try
            {
                var changed = action();
                return Json(new { ok = changed, message = changed ? success : failure });
            }
            catch
            {
                Response.StatusCode = 409;
                return Json(new { ok = false, message = "This rental changed while you were viewing it. Refresh the page and try again." });
            }
        }

        private static string NormalizeTab(string status)
        {
            var allowed = new[] { "Pending", "Ongoing", "Completed", "Disputed" };
            return allowed.FirstOrDefault(x => string.Equals(x, status, StringComparison.OrdinalIgnoreCase)) ?? "Pending";
        }
    }
}

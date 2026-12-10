using System;
using System.Linq;
using System.Web.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Services;

namespace UniShare.Controllers
{
    [Authorize(Roles = "ADMIN")]
    public class DisputeManagementController : Controller
    {
        [HttpGet]
        public ActionResult Index()
        {
            try
            {
                var disputes = AdminAccountabilityService.GetDisputes();
                ViewBag.TotalDisputes = disputes.Count;
                ViewBag.OpenDisputes = disputes.Count(x => x.Status == "Open");
                ViewBag.UnderReview = disputes.Count(x => x.Status == "Under Review" || x.Status == "Info Requested");
                ViewBag.AwaitingSettlement = disputes.Count(x => x.Status == "Awaiting Settlement");
                ViewBag.ResolvedDisputes = disputes.Count(x => x.Status == "Resolved");
                return View("DisputeManagement", disputes);
            }
            catch (Exception ex) when (ex is MongoException || ex is InvalidOperationException)
            {
                ViewBag.DatabaseUnavailable = true;
                return View("DisputeManagement", new System.Collections.Generic.List<UniShare.Models.DisputeViewModel>());
            }
        }

        [HttpGet]
        public ActionResult DisputeManagement() { return Index(); }

        [HttpGet]
        public ActionResult GetDisputeDetails(string id)
        {
            try
            {
                var details = AdminAccountabilityService.GetDispute(id);
                return details == null ? (ActionResult)HttpNotFound() : PartialView("DisputeDetails", details);
            }
            catch (Exception ex) when (ex is MongoException || ex is InvalidOperationException)
            { return new HttpStatusCodeResult(503, "Dispute details are unavailable."); }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult UpdateDispute(string id, string decision, string notes, string adjudication = null, bool applyDamageFine = false, decimal? damageFineAmount = null, string overrideReason = null)
        {
            ObjectId adminId;
            if (!ObjectId.TryParse(User.Identity.Name, out adminId)) return new HttpStatusCodeResult(401);
            try
            {
                var saved = AdminAccountabilityService.UpdateDispute(id, adminId, decision, notes, adjudication, applyDamageFine, damageFineAmount, overrideReason);
                var normDecision = (decision ?? "").Trim().ToUpperInvariant();
                var okMsg = normDecision == "ISSUE_RULING"
                    ? "Admin ruling issued."
                    : (normDecision == "RESOLVED" ? "Dispute case resolved and closed." : "Dispute decision saved.");
                var failMsg = normDecision == "RESOLVED"
                    ? "Cannot resolve yet. Settlement must be confirmed received, or an account restriction must be applied on the delinquent payer after the 72-hour deadline."
                    : (normDecision == "ISSUE_RULING"
                        ? "Ruling not issued. Not-returned disputes ruled for the lender need a replacement fee above ₱0.00, or a documented override reason (10+ characters)."
                        : "This dispute is no longer in a valid state for that action.");
                TempData[saved ? "Success" : "Error"] = saved ? okMsg : failMsg;
            }
            catch (MongoException) { TempData["Error"] = "The dispute could not be saved because the database is unavailable."; }
            return RedirectToAction("Index");
        }
    }
}

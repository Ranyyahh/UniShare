using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Models;
using UniShare.Services;

namespace UniShare.Controllers
{
    [Authorize(Roles = "ADMIN")]
    public class SupportTicketsController : Controller
    {
        [HttpGet]
        public ActionResult Index()
        {
            try
            {
                var tickets = SupportTicketService.GetAllTickets();
                ViewBag.TotalTickets = tickets.Count;
                ViewBag.OpenTickets = tickets.Count(x => x.Status == "OPEN");
                ViewBag.InProgressTickets = tickets.Count(x => x.Status == "IN_PROGRESS");
                ViewBag.ResolvedTickets = tickets.Count(x => x.Status == "RESOLVED");
                return View("Index", tickets);
            }
            catch (Exception ex) when (ex is MongoException || ex is InvalidOperationException)
            {
                ViewBag.DatabaseUnavailable = true;
                return View("Index", new List<SupportTicketViewModel>());
            }
        }

        [HttpGet]
        public ActionResult Details(string id)
        {
            try
            {
                var ticket = SupportTicketService.GetTicketById(id);
                return ticket == null ? (ActionResult)HttpNotFound() : PartialView("_TicketDetails", ticket);
            }
            catch (Exception ex) when (ex is MongoException || ex is InvalidOperationException)
            {
                return new HttpStatusCodeResult(503, "Ticket details are unavailable.");
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult UpdateTicket(string id, string status, string adminReply)
        {
            ObjectId adminId;
            if (!ObjectId.TryParse(User.Identity.Name, out adminId))
                return new HttpStatusCodeResult(401);

            try
            {
                string error;
                var saved = SupportTicketService.UpdateTicket(id, adminId, status, adminReply, out error);
                var normStatus = (status ?? "").Trim().ToUpperInvariant();
                var okMsg = normStatus == "RESOLVED"
                    ? "Support ticket resolved and reporter notified."
                    : (normStatus == "IN_PROGRESS" ? "Support ticket marked In Progress." : "Support ticket updated.");
                TempData[saved ? "Success" : "Error"] = saved ? okMsg : (error ?? "Unable to update support ticket.");
            }
            catch (MongoException)
            {
                TempData["Error"] = "The support ticket could not be updated because the database is unavailable.";
            }

            return RedirectToAction("Index");
        }
    }
}

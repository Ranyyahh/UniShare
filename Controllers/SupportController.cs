using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web;
using System.Web.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Models;
using UniShare.Services;

namespace UniShare.Controllers
{
    [AllowAnonymous]
    public class SupportController : Controller
    {
        private static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".gif" };
        private const int MaxFileBytes = 5 * 1024 * 1024;
        private const int MaxFiles = 5;

        [HttpGet]
        public ActionResult Index()
        {
            var vm = BuildPageViewModel();
            return View("Index", vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Submit(
            string fullName,
            string schoolEmail,
            string category,
            string referenceId,
            string subject,
            string description,
            HttpPostedFileBase[] attachments)
        {
            ObjectId? userId = null;
            ObjectId parsedId;
            if (User != null && User.Identity != null && User.Identity.IsAuthenticated && ObjectId.TryParse(User.Identity.Name, out parsedId))
            {
                userId = parsedId;
            }

            var savedPaths = new List<string>();
            try
            {
                savedPaths = SaveAttachments(attachments);
                var urls = savedPaths.Select(p => VirtualPathUtility.ToAbsolute("~/Uploads/Support/" + p)).ToList();

                string error;
                SupportTicketViewModel created;
                var ok = SupportTicketService.CreateTicket(
                    userId,
                    fullName,
                    schoolEmail,
                    category,
                    referenceId,
                    subject,
                    description,
                    urls,
                    out error,
                    out created);

                if (!ok)
                {
                    CleanupSavedFiles(savedPaths);
                    TempData["SupportError"] = error ?? "Unable to submit your support request.";
                    var retryVm = BuildPageViewModel();
                    retryVm.FullName = fullName;
                    retryVm.SchoolEmail = schoolEmail;
                    retryVm.Category = category;
                    retryVm.ReferenceId = referenceId;
                    retryVm.Subject = subject;
                    retryVm.Description = description;
                    return View("Index", retryVm);
                }

                TempData["SupportSuccess"] = "Support ticket " + created.TicketCode + " submitted. Our QCU Admin team will review it shortly.";
                return RedirectToAction("Index");
            }
            catch (InvalidDataException ex)
            {
                CleanupSavedFiles(savedPaths);
                TempData["SupportError"] = ex.Message;
            }
            catch (IOException)
            {
                CleanupSavedFiles(savedPaths);
                TempData["SupportError"] = "Could not save your uploaded screenshots. Please try again.";
            }
            catch (MongoException)
            {
                CleanupSavedFiles(savedPaths);
                TempData["SupportError"] = "Support service is temporarily unavailable. Please try again shortly.";
            }

            var vm = BuildPageViewModel();
            vm.FullName = fullName;
            vm.SchoolEmail = schoolEmail;
            vm.Category = category;
            vm.ReferenceId = referenceId;
            vm.Subject = subject;
            vm.Description = description;
            return View("Index", vm);
        }

        private ContactSupportPageViewModel BuildPageViewModel()
        {
            var vm = new ContactSupportPageViewModel
            {
                IsAuthenticated = User != null && User.Identity != null && User.Identity.IsAuthenticated
            };

            ObjectId userId;
            if (vm.IsAuthenticated && ObjectId.TryParse(User.Identity.Name, out userId))
            {
                var user = MongoDatabase.Users.Find(x => x.UserId == userId).FirstOrDefault();
                if (user != null)
                {
                    var full = ((user.FirstName ?? "") + " " + (user.LastName ?? "")).Trim();
                    vm.FullName = String.IsNullOrWhiteSpace(full) ? (user.Username ?? "") : full;
                    vm.SchoolEmail = user.SchoolEmail ?? "";
                }
                vm.RecentReferences = SupportTicketService.GetRecentBookingReferences(userId);
                vm.MyTickets = SupportTicketService.GetTicketsForUser(userId, vm.SchoolEmail);
            }

            return vm;
        }

        private List<string> SaveAttachments(HttpPostedFileBase[] files)
        {
            var saved = new List<string>();
            if (files == null || files.Length == 0) return saved;

            var nonEmpty = files.Where(f => f != null && f.ContentLength > 0).ToList();
            if (nonEmpty.Count > MaxFiles)
                throw new InvalidDataException("You may upload up to 5 screenshots.");

            var dir = Server.MapPath("~/Uploads/Support");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            foreach (var file in nonEmpty)
            {
                if (file.ContentLength > MaxFileBytes)
                    throw new InvalidDataException("Each screenshot must be 5 MB or smaller.");

                var ext = Path.GetExtension(file.FileName ?? "").ToLowerInvariant();
                if (!AllowedExtensions.Contains(ext))
                    throw new InvalidDataException("Only JPG, PNG, WEBP, or GIF images are supported.");

                var fileName = Guid.NewGuid().ToString("N") + ext;
                file.SaveAs(Path.Combine(dir, fileName));
                saved.Add(fileName);
            }
            return saved;
        }

        private void CleanupSavedFiles(IEnumerable<string> fileNames)
        {
            if (fileNames == null) return;
            var dir = Server.MapPath("~/Uploads/Support");
            foreach (var f in fileNames)
            {
                try
                {
                    var full = Path.Combine(dir, f);
                    if (System.IO.File.Exists(full)) System.IO.File.Delete(full);
                }
                catch
                {
                    // Best-effort cleanup only.
                }
            }
        }
    }
}

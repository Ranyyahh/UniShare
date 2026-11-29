using System;
using MongoDB.Driver;
using System.Web.Mvc;
using UniShare.Services;

namespace UniShare.Controllers
{
    [Authorize(Roles = "ADMIN")]
    public class AdminDashboardController : Controller
    {
        public ActionResult Index()
        {
            try { return View(AdminAccountabilityService.GetDashboard()); }
            catch (MongoException) { ViewBag.DatabaseUnavailable = true; return View(new UniShare.Models.AdminDashboardViewModel()); }
        }

        [HttpGet]
        public ActionResult Metrics()
        {
            try { return Json(new { success = true, data = AdminAccountabilityService.GetDashboard() }, JsonRequestBehavior.AllowGet); }
            catch (MongoException)
            {
                Response.StatusCode = 503;
                return Json(new { success = false, message = "Dashboard data is unavailable." }, JsonRequestBehavior.AllowGet);
            }
        }
    }
}

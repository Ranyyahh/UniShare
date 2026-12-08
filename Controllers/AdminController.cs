using System.Web.Mvc;

namespace UniShare.Controllers
{
    [Authorize(Roles = "ADMIN")]
    public class AdminController : Controller
    {
        public ActionResult Index() { return RedirectToAction("Index", "AdminDashboard"); }

        [HttpGet]
        public ActionResult StudentVerification(string status = "PENDING")
        {
            return RedirectToAction("Index", "AdminStudentVerification");
        }

        public ActionResult ItemListings() { return RedirectToAction("Index", "AdminItemBooking"); }
        public ActionResult DisputeReports() { return RedirectToAction("Index", "DisputeManagement"); }
        public ActionResult ReportsAndAnalytics() { return RedirectToAction("Index", "AdminReportsAnalytics"); }
    }
}

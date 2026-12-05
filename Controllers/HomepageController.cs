using System.Web.Mvc;

namespace UniShare.Controllers
{
    public class HomepageController : Controller
    {
        // GET: Homepage
        [HttpGet]
        public ActionResult Index()
        {
            return View();
        }
    }
}
using System.Web.Mvc;

namespace UniShare.Controllers
{
    public class HomepageController : Controller
    {
        [HttpGet]
        public ActionResult Index()
        {
            return View();
        }
    }
}

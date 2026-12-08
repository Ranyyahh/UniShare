using System;
using System.Web.Mvc;
using System.Web.Routing;
using System.Web.Security;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Controllers;

namespace UniShare.Services
{
    public class AccountRestrictionFilter : ActionFilterAttribute
    {
        public override void OnActionExecuting(ActionExecutingContext filterContext)
        {
            var principal = filterContext.HttpContext.User;
            if (principal == null || !principal.Identity.IsAuthenticated || principal.IsInRole("ADMIN")) return;
            ObjectId userId;
            if (!ObjectId.TryParse(principal.Identity.Name, out userId)) return;
            try
            {
                if (AdminAccountabilityService.IsUserRestricted(userId))
                {
                    FormsAuthentication.SignOut();
                    filterContext.Result = new RedirectToRouteResult(new RouteValueDictionary(new { controller = "Account", action = "Restricted" }));
                    return;
                }
                var user = MongoDatabase.Users.Find(x => x.Id == userId).FirstOrDefault();
                if (user == null) { FormsAuthentication.SignOut(); filterContext.Result = new HttpUnauthorizedResult(); return; }
                var status = (user.Status ?? "").Trim().ToUpperInvariant();
                if (status != "ACTIVE")
                {
                    FormsAuthentication.SignOut();
                    var loginStatus = status == "PENDING" ? "pending" : status == "REJECTED" ? "rejected" : "deactivated";
                    filterContext.Result = new RedirectToRouteResult(new RouteValueDictionary(new { controller = "Account", action = "Login", status = loginStatus }));
                    return;
                }
                AccountController.RefreshUserSession(filterContext.HttpContext.Session, principal.Identity.Name);
            }
            catch (MongoException)
            {
                // Other secured pages still report their own database availability errors.
            }
        }
    }
}

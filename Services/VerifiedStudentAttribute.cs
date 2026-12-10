using System;
using System.Web.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Models;

namespace UniShare.Services
{
    public sealed class VerifiedStudentAttribute : ActionFilterAttribute
    {
        public override void OnActionExecuting(ActionExecutingContext filterContext)
        {
            var http = filterContext.HttpContext;
            if (http.User == null || http.User.Identity == null || !http.User.Identity.IsAuthenticated)
            {
                var url = new UrlHelper(filterContext.RequestContext).Action("Login", "Account", new { returnUrl = http.Request.RawUrl });
                filterContext.Result = new RedirectResult(url);
                return;
            }
            if (http.User.IsInRole("ADMIN")) return;
            var isJson = http.Request.IsAjaxRequest() ||
                         ((http.Request.Headers["Accept"] ?? "").IndexOf("application/json", StringComparison.OrdinalIgnoreCase) >= 0);
            try
            {
                ObjectId userId;
                if (!ObjectId.TryParse(http.User.Identity.Name, out userId))
                {
                    filterContext.Result = new HttpUnauthorizedResult();
                    return;
                }
                var user = MongoDatabase.Users.Find(x => x.UserId == userId).FirstOrDefault();
                if (user == null || !string.Equals(user.VerificationStatus, "APPROVED", StringComparison.OrdinalIgnoreCase))
                {
                    if (isJson)
                    {
                        http.Response.StatusCode = 403;
                        http.Response.TrySkipIisCustomErrors = true;
                        filterContext.Result = new JsonResult
                        {
                            Data = new { ok = false, success = false, message = "Approved student verification is required to perform this marketplace action." },
                            JsonRequestBehavior = JsonRequestBehavior.AllowGet
                        };
                    }
                    else
                    {
                        filterContext.Result = new RedirectToRouteResult(new System.Web.Routing.RouteValueDictionary(new { controller = "Verification", action = "Status" }));
                    }
                }
            }
            catch (Exception ex) when (ex is MongoException || ex is InvalidOperationException || ex is FormatException)
            { filterContext.Result = new HttpStatusCodeResult(503, "Student verification is temporarily unavailable."); }
        }
    }
}

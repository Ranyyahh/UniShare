using System;
using System.Diagnostics;
using System.Web;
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
            var http = filterContext.HttpContext;
            var principal = http.User;
            if (principal == null || principal.Identity == null || !principal.Identity.IsAuthenticated || principal.IsInRole("ADMIN"))
                return;

            // Allow anonymous/sign-out/restricted endpoints to execute without redirect loops.
            if (IsExemptEndpoint(filterContext))
                return;

            var isJson = IsAjaxOrJsonRequest(http.Request);
            ObjectId userId;
            if (!ObjectId.TryParse(principal.Identity.Name, out userId))
            {
                FormsAuthentication.SignOut();
                filterContext.Result = isJson
                    ? BuildJsonError(http.Response, 401, "Your session is invalid. Please sign in again.")
                    : (ActionResult)new HttpUnauthorizedResult();
                return;
            }

            try
            {
                if (AdminAccountabilityService.IsUserRestricted(userId))
                {
                    if (http.Session != null) http.Session["RestrictedUserId"] = userId.ToString();
                    var token = AccountController.CreateRestrictedToken(userId);
                    FormsAuthentication.SignOut();

                    if (isJson)
                    {
                        var redirectUrl = new UrlHelper(filterContext.RequestContext).Action("Restricted", "Account", new { t = token });
                        filterContext.Result = BuildJsonError(
                            http.Response,
                            403,
                            "Your account currently has an active restriction and cannot perform this action.",
                            redirectUrl);
                    }
                    else
                    {
                        filterContext.Result = new RedirectToRouteResult(new RouteValueDictionary(new
                        {
                            controller = "Account",
                            action = "Restricted",
                            t = token
                        }));
                    }
                    return;
                }

                var user = MongoDatabase.Users.Find(x => x.UserId == userId).FirstOrDefault();
                if (user == null)
                {
                    FormsAuthentication.SignOut();
                    filterContext.Result = isJson
                        ? BuildJsonError(http.Response, 403, "Account could not be verified. Please sign in again.")
                        : (ActionResult)new HttpUnauthorizedResult();
                    return;
                }

                var status = (user.Status ?? "").Trim().ToUpperInvariant();
                if (status == "SUSPENDED" || status == "BANNED")
                {
                    if (http.Session != null) http.Session["RestrictedUserId"] = userId.ToString();
                    var token = AccountController.CreateRestrictedToken(userId);
                    FormsAuthentication.SignOut();
                    if (isJson)
                    {
                        var redirectUrl = new UrlHelper(filterContext.RequestContext).Action("Restricted", "Account", new { t = token });
                        filterContext.Result = BuildJsonError(
                            http.Response,
                            403,
                            "Your account currently has an active restriction and cannot perform this action.",
                            redirectUrl);
                    }
                    else
                    {
                        filterContext.Result = new RedirectToRouteResult(new RouteValueDictionary(new
                        {
                            controller = "Account",
                            action = "Restricted",
                            t = token
                        }));
                    }
                    return;
                }

                if (status != "ACTIVE")
                {
                    FormsAuthentication.SignOut();
                    var loginStatus = status == "PENDING" ? "pending" : status == "REJECTED" ? "rejected" : "deactivated";
                    if (isJson)
                    {
                        var message = status == "PENDING"
                            ? "Your account is pending administrator verification."
                            : status == "REJECTED"
                                ? "Your account registration was not approved."
                                : "Your account is currently inactive.";
                        filterContext.Result = BuildJsonError(http.Response, 403, message);
                    }
                    else
                    {
                        filterContext.Result = new RedirectToRouteResult(new RouteValueDictionary(new
                        {
                            controller = "Account",
                            action = "Login",
                            status = loginStatus
                        }));
                    }
                    return;
                }

                AccountController.RefreshUserSession(http.Session, principal.Identity.Name);
            }
            catch (Exception ex) when (ex is MongoException || ex is TimeoutException || ex is InvalidOperationException)
            {
                Trace.TraceError("AccountRestrictionFilter database verification failed for user {0}: {1}", userId, ex.Message);
                filterContext.Result = isJson
                    ? BuildJsonError(http.Response, 503, "Account standing verification is temporarily unavailable. Please try again shortly.")
                    : (ActionResult)new HttpStatusCodeResult(503, "Account verification is temporarily unavailable. Please try again.");
            }
        }

        private static bool IsExemptEndpoint(ActionExecutingContext filterContext)
        {
            if (filterContext.ActionDescriptor.IsDefined(typeof(AllowAnonymousAttribute), true) ||
                filterContext.ActionDescriptor.ControllerDescriptor.IsDefined(typeof(AllowAnonymousAttribute), true))
            {
                return true;
            }

            var controller = (filterContext.ActionDescriptor.ControllerDescriptor.ControllerName ?? "").Trim();
            var action = (filterContext.ActionDescriptor.ActionName ?? "").Trim();
            return string.Equals(controller, "Account", StringComparison.OrdinalIgnoreCase) &&
                   (string.Equals(action, "Logout", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(action, "Restricted", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(action, "Login", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(action, "Pending", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsAjaxOrJsonRequest(HttpRequestBase request)
        {
            if (request == null) return false;
            if (request.IsAjaxRequest()) return true;
            var accept = request.Headers["Accept"] ?? "";
            if (accept.IndexOf("application/json", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            var contentType = request.ContentType ?? "";
            return contentType.IndexOf("application/json", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static JsonResult BuildJsonError(HttpResponseBase response, int statusCode, string message, string redirectUrl = null)
        {
            if (response != null)
            {
                response.StatusCode = statusCode;
                response.TrySkipIisCustomErrors = true;
            }
            return new JsonResult
            {
                Data = new
                {
                    success = false,
                    ok = false,
                    restricted = statusCode == 403,
                    redirectUrl = redirectUrl,
                    message = message
                },
                JsonRequestBehavior = JsonRequestBehavior.AllowGet
            };
        }
    }
}

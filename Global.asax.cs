using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Web;
using System.Web.Mvc;
using System.Web.Optimization;
using System.Web.Routing;
using System.Web.Security;
using UniShare.Services;

namespace UniShare
{
    public class MvcApplication : System.Web.HttpApplication
    {
        private static Timer _bookingExpiryTimer;
        private static long _lastBeginRequestSweepTicks;
        private static int _sweepRunning;
        private static readonly long SweepThrottleTicks = TimeSpan.FromSeconds(60).Ticks;

        protected void Application_BeginRequest()
        {
            var nowTicks = DateTime.UtcNow.Ticks;
            var lastTicks = Interlocked.Read(ref _lastBeginRequestSweepTicks);
            if (nowTicks - lastTicks < SweepThrottleTicks) return;
            if (Interlocked.CompareExchange(ref _lastBeginRequestSweepTicks, nowTicks, lastTicks) != lastTicks) return;

            ThreadPool.QueueUserWorkItem(_ => RunExpirationSweeps());
        }

        protected void Application_AuthenticateRequest()
        {
            var cookie = Request.Cookies[FormsAuthentication.FormsCookieName];
            if (cookie == null || String.IsNullOrEmpty(cookie.Value)) return;
            try
            {
                var ticket = FormsAuthentication.Decrypt(cookie.Value);
                if (ticket == null || ticket.Expired) return;
                var identity = new FormsIdentity(ticket);
                var rawRole = (ticket.UserData ?? "STUDENT").Trim().ToUpperInvariant();
                var rolesList = new List<string> { rawRole };
                if (rawRole == "STUDENT" || rawRole == "OWNER" || rawRole == "BORROWER")
                {
                    if (!rolesList.Contains("STUDENT")) rolesList.Add("STUDENT");
                    if (!rolesList.Contains("OWNER")) rolesList.Add("OWNER");
                    if (!rolesList.Contains("BORROWER")) rolesList.Add("BORROWER");
                }
                else if (rawRole == "ADMIN")
                {
                    if (!rolesList.Contains("ADMIN")) rolesList.Add("ADMIN");
                    if (!rolesList.Contains("STUDENT")) rolesList.Add("STUDENT");
                    if (!rolesList.Contains("OWNER")) rolesList.Add("OWNER");
                    if (!rolesList.Contains("BORROWER")) rolesList.Add("BORROWER");
                }
                Context.User = new GenericPrincipal(identity, rolesList.ToArray());
            }
            catch { FormsAuthentication.SignOut(); }
        }

        protected void Application_Start()
        {
            AreaRegistration.RegisterAllAreas();
            FilterConfig.RegisterGlobalFilters(GlobalFilters.Filters);
            RouteConfig.RegisterRoutes(RouteTable.Routes);
            BundleConfig.RegisterBundles(BundleTable.Bundles);
            // Expire stale booking requests and overdue temporary account suspensions periodically.
            _bookingExpiryTimer = new Timer(_ => RunExpirationSweeps(), null, TimeSpan.Zero, TimeSpan.FromMinutes(5));
        }

        private static void RunExpirationSweeps()
        {
            if (Interlocked.Exchange(ref _sweepRunning, 1) == 1) return;
            try
            {
                try { BookingService.ExpirePending(); }
                catch (Exception ex) { Trace.TraceWarning("ExpirePending sweep warning: " + ex.Message); }

                try { AdminAccountabilityService.ExpireOverdueRestrictions(); }
                catch (Exception ex) { Trace.TraceWarning("ExpireOverdueRestrictions sweep warning: " + ex.Message); }
            }
            finally
            {
                Interlocked.Exchange(ref _sweepRunning, 0);
            }
        }

        protected void Application_End() { if (_bookingExpiryTimer != null) _bookingExpiryTimer.Dispose(); }
    }
}

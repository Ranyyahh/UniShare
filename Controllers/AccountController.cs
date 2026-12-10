using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using System.Web.Mvc;
using System.Web.Security;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Models;
using UniShare.Services;

namespace UniShare.Controllers
{
    public class AccountController : Controller
    {
        [HttpGet] public ActionResult Login(string returnUrl, string status)
        {
            Response.Cache.SetCacheability(HttpCacheability.NoCache);
            Response.Cache.SetNoStore();
            Response.Cache.SetRevalidation(HttpCacheRevalidation.AllCaches);

            if (User != null && User.Identity != null && User.Identity.IsAuthenticated && String.IsNullOrWhiteSpace(status))
            {
                return RedirectToSignedInLanding(returnUrl);
            }

            ViewBag.ReturnUrl = returnUrl;
            ViewBag.AccountStatusMessage = status == "pending" ? "Your account is still under administrator review." :
                status == "rejected" ? "Your registration was not approved. Please contact UniShare administration for assistance." :
                status == "deactivated" ? "This account has been deactivated. Please contact UniShare administration for assistance." :
                status == "session-expired" ? "Your sign-in form expired. Please sign in again." : null;
            return View();
        }

        [AllowAnonymous, HttpGet]
        public ActionResult Pending() { return View("PendingApproval"); }

        private static readonly string[] RestrictedTokenPurpose = { "UniShare.RestrictedAccount.v1" };

        public static string CreateRestrictedToken(ObjectId userId)
        {
            if (userId == ObjectId.Empty) return null;
            try
            {
                var payload = Encoding.UTF8.GetBytes(userId.ToString() + "|" + DateTime.UtcNow.AddHours(12).Ticks.ToString(CultureInfo.InvariantCulture));
                var protectedBytes = MachineKey.Protect(payload, RestrictedTokenPurpose);
                return HttpServerUtility.UrlTokenEncode(protectedBytes);
            }
            catch
            {
                return null;
            }
        }

        private static bool TryReadRestrictedToken(string token, out ObjectId userId)
        {
            userId = ObjectId.Empty;
            if (string.IsNullOrWhiteSpace(token)) return false;
            try
            {
                var protectedBytes = HttpServerUtility.UrlTokenDecode(token);
                if (protectedBytes == null) return false;
                var payload = Encoding.UTF8.GetString(MachineKey.Unprotect(protectedBytes, RestrictedTokenPurpose));
                var parts = payload.Split('|');
                long expiryTicks;
                if (parts.Length != 2 || !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out expiryTicks))
                    return false;
                if (new DateTime(expiryTicks, DateTimeKind.Utc) < DateTime.UtcNow) return false;
                return ObjectId.TryParse(parts[0], out userId);
            }
            catch
            {
                return false;
            }
        }

        [AllowAnonymous, HttpGet]
        public ActionResult Restricted(string t = null)
        {
            ActiveRestrictionInfoViewModel restriction = null;
            ObjectId userId = ObjectId.Empty;
            if (!TryReadRestrictedToken(t, out userId) && Session != null && Session["RestrictedUserId"] != null)
            {
                ObjectId.TryParse(Session["RestrictedUserId"].ToString(), out userId);
            }

            if (userId != ObjectId.Empty)
            {
                try
                {
                    restriction = AdminAccountabilityService.GetActiveBlockingRestriction(userId);
                    var user = MongoDatabase.Users.Find(x => x.UserId == userId).FirstOrDefault();
                    if (user != null)
                    {
                        ViewBag.RestrictedStudentName = string.Join(" ", new[] { user.FirstName, user.LastName }.Where(x => !string.IsNullOrWhiteSpace(x))).Trim();
                        ViewBag.RestrictedStudentEmail = user.SchoolEmail;
                    }
                }
                catch (MongoException) { }
            }

            return View(restriction);
        }

        public static void RefreshUserSession(HttpSessionStateBase session, string userIdString)
        {
            if (session == null || string.IsNullOrWhiteSpace(userIdString)) return;
            ObjectId userId;
            if (!ObjectId.TryParse(userIdString, out userId)) return;
            try
            {
                var user = MongoDatabase.Users.Find(x => x.UserId == userId).FirstOrDefault();
                if (user != null)
                {
                    session["UserStatus"] = user.Status;
                    session["VerificationStatus"] = user.VerificationStatus;
                }
            }
            catch { }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Login(LoginViewModel model, string returnUrl)
        {
            if (!ModelState.IsValid) return View(model);
            try
            {
                var identifier = (model.SchoolEmail ?? "").Trim();
                if (string.IsNullOrWhiteSpace(identifier))
                {
                    ModelState.AddModelError("", "The email or username is required.");
                    return View(model);
                }

                var regex = new BsonRegularExpression("^" + Regex.Escape(identifier) + "$", "i");
                var filter = Builders<UserDocument>.Filter.Or(
                    Builders<UserDocument>.Filter.Regex(x => x.SchoolEmail, regex),
                    Builders<UserDocument>.Filter.Regex(x => x.Username, regex)
                );
                var user = MongoDatabase.Users.Find(filter).FirstOrDefault();

                if (user != null)
                {
                    AdminAccountabilityService.IsUserRestricted(user.UserId);
                    user = MongoDatabase.Users.Find(x => x.UserId == user.UserId).FirstOrDefault();
                }
                if (user == null || String.IsNullOrEmpty(user.PasswordHash) || !PasswordHasher.Verify(model.Password, user.PasswordHash))
                {
                    ModelState.AddModelError("", "The email/username or password is incorrect.");
                    return View(model);
                }
                var accountStatus = (user.Status ?? "").Trim().ToUpperInvariant();
                if (accountStatus == "PENDING") return RedirectToAction("Pending");
                if (accountStatus == "REJECTED")
                {
                    // Migrate legacy rejected student records to ACTIVE account status with REJECTED verificationStatus
                    // so they can sign in to view rejection notes on Verification/Status and re-upload via Verification/Apply.
                    MongoDatabase.Users.UpdateOne(
                        x => x.UserId == user.UserId && x.Status == user.Status,
                        Builders<UserDocument>.Update.Set(x => x.Status, "ACTIVE").Set(x => x.VerificationStatus, "REJECTED").Set(x => x.UpdatedAt, DateTime.UtcNow));
                    user.Status = "ACTIVE";
                    user.VerificationStatus = "REJECTED";
                    accountStatus = "ACTIVE";
                }
                if (accountStatus == "DEACTIVATED" || accountStatus == "INACTIVE" || accountStatus == "DISABLED")
                    return RedirectToAction("Login", new { status = "deactivated" });
                if (accountStatus == "SUSPENDED" || accountStatus == "BANNED" || AdminAccountabilityService.IsUserRestricted(user.UserId))
                {
                    if (Session != null) Session["RestrictedUserId"] = user.UserId.ToString();
                    return RedirectToAction("Restricted", "Account", new { t = CreateRestrictedToken(user.UserId) });
                }
                if (accountStatus != "ACTIVE")
                {
                    ModelState.AddModelError("", "This account cannot sign in. Please contact UniShare administration.");
                    return View(model);
                }
                Session["UserStatus"] = user.Status;
                Session["VerificationStatus"] = user.VerificationStatus;
                var role = (user.Role ?? "STUDENT").Trim().ToUpperInvariant();
                var isPersistent = model.RememberMe;
                var ticket = new FormsAuthenticationTicket(1, user.UserId.ToString(), DateTime.Now,
                    DateTime.Now.Add(isPersistent ? TimeSpan.FromDays(14) : TimeSpan.FromHours(8)), isPersistent, role);
                var authCookie = new HttpCookie(FormsAuthentication.FormsCookieName, FormsAuthentication.Encrypt(ticket))
                {
                    Path = FormsAuthentication.FormsCookiePath,
                    HttpOnly = true,
                    Secure = Request.IsSecureConnection,
                    SameSite = SameSiteMode.Lax
                };
                if (isPersistent)
                {
                    authCookie.Expires = ticket.Expiration;
                }
                Response.Cookies.Add(authCookie);
                return RedirectToSignedInLanding(returnUrl, role, user.VerificationStatus);
            }
            catch (Exception ex) when (ex is MongoException || ex is InvalidOperationException)
            {
                ModelState.AddModelError("", "Sign in is temporarily unavailable. Check the database connection and try again.");
                return View(model);
            }
        }

        [HttpGet] public ActionResult Register() { return View(new RegisterViewModel { Phone = "+63" }); }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Register(RegisterViewModel model)
        {
            var email = (model.SchoolEmail ?? "").Trim().ToLowerInvariant();
            if (!email.EndsWith("@unishare.qcu.edu.ph") && !email.EndsWith("@qcu.edu.ph"))
                ModelState.AddModelError("SchoolEmail", "Must be @qcu.edu.ph email");

            var birthdate = model.Birthdate.HasValue ? model.Birthdate.Value.Date : DateTime.MinValue;
            if (birthdate == DateTime.MinValue || birthdate > DateTime.Today)
                ModelState.AddModelError("Birthdate", "Select a valid birthdate. Future dates are not allowed.");
            var phone = (model.Phone ?? "").Trim();
            if (!Regex.IsMatch(phone, @"^\+63[0-9]{10}$"))
                ModelState.AddModelError("Phone", "Enter +63 followed by 10 digits.");
            if (!Regex.IsMatch(model.StudentIdNumber ?? "", @"^[0-9]{2}-[0-9]{4}$"))
                ModelState.AddModelError("StudentIdNumber", "Use the format 00-0000.");
            var allowedPrograms = new[] { "BSA", "BSIT", "BSECE", "BSIE", "BSCpE", "BSIS", "BECEd", "BSEntrep" };
            if (!allowedPrograms.Contains(model.Program))
                ModelState.AddModelError("Program", "Choose a valid program / course.");
            var allowedYearLevels = new[] { "1st Year", "2nd Year", "3rd Year", "4th Year", "Irregular" };
            if (!allowedYearLevels.Contains(model.YearLevel))
                ModelState.AddModelError("YearLevel", "Choose a valid year level.");
            var section = (model.Section ?? "").Trim().ToUpperInvariant();
            if (section != "IRREG" && !Regex.IsMatch(section, @"^[A-Z]{2,8}-[0-9][A-Z]$"))
                ModelState.AddModelError("Section", "Use the format BSIT-3D or IRREG.");
            ValidateDocument(model.SchoolIdDocument, "SchoolIdDocument");
            ValidateDocument(model.RegistrationFormDocument, "RegistrationFormDocument");
            if (!ModelState.IsValid) return View(model);

            ObjectId userId = ObjectId.Empty;
            var userInserted = false;
            string schoolIdPath = null;
            string regFormPath = null;
            try
            {
                if (MongoDatabase.Users.Find(x => x.SchoolEmail == email).Any())
                {
                    ModelState.AddModelError("SchoolEmail", "Email already exists");
                    return View(model);
                }
                var localPhone = phone.StartsWith("+63") && phone.Length == 13 ? "0" + phone.Substring(3) : phone;
                if (MongoDatabase.Users.Find(x => x.Phone == phone || x.ContactNumber == phone || x.Phone == localPhone || x.ContactNumber == localPhone).Any())
                {
                    ModelState.AddModelError("Phone", "Contact number already exists in the system.");
                    return View(model);
                }
                var studentNo = model.StudentIdNumber.Trim();
                if (MongoDatabase.Users.Find(x => x.StudentIdNumber == studentNo).Any())
                {
                    ModelState.AddModelError("StudentIdNumber", "Student ID already exists");
                    return View(model);
                }
                userId = ObjectId.GenerateNewId();
                var now = DateTime.UtcNow;
                schoolIdPath = SaveDocument(model.SchoolIdDocument, userId, "school-id");
                regFormPath = SaveDocument(model.RegistrationFormDocument, userId, "reg-form");
                MongoDatabase.Users.InsertOne(new UserDocument
                {
                    UserId = userId, SchoolEmail = email,
                    FirstName = model.FirstName.Trim(), MiddleName = "", LastName = model.LastName.Trim(), Birthdate = birthdate,
                    Phone = phone, ContactNumber = phone, Section = section, StudentIdNumber = model.StudentIdNumber.Trim(),
                    Program = model.Program.Trim(), YearLevel = model.YearLevel,
                    SchoolIdPhoto = schoolIdPath, RegistrationForm = regFormPath,
                    Role = "STUDENT", Status = "PENDING", PasswordHash = PasswordHasher.Hash(model.Password),
                    VerificationStatus = "PENDING", CreatedAt = now, UpdatedAt = now
                });
                userInserted = true;
                MongoDatabase.Verifications.InsertOne(new VerificationApplicationDocument
                {
                    VerificationApplicationId = ObjectId.GenerateNewId(), UserId = userId, SchoolEmail = email,
                    FirstName = model.FirstName.Trim(), LastName = model.LastName.Trim(),
                    StudentIdNumber = model.StudentIdNumber.Trim(), Program = model.Program.Trim(), YearLevel = model.YearLevel, Section = section,
                    SchoolIdPath = schoolIdPath, RegistrationFormPath = regFormPath, SubmittedDocument = schoolIdPath,
                    Status = "PENDING", SubmittedAt = now, CreatedAt = now, UpdatedAt = now
                });
                return RedirectToAction("Pending");
            }
            catch (Exception ex) when (ex is MongoException || ex is InvalidOperationException || ex is IOException)
            {
                if (userInserted) MongoDatabase.Users.DeleteOne(x => x.UserId == userId);
                DeleteUpload(schoolIdPath);
                DeleteUpload(regFormPath);
                ModelState.AddModelError("", "Registration could not be saved. Check the database connection and try again.");
                return View(model);
            }
        }

        [HttpGet, Authorize, OutputCache(NoStore = true, Duration = 0, VaryByParam = "*")]
        public new ActionResult Profile()
        {
            try
            {
                var user = MongoDatabase.Users.Find(x => x.UserId == ObjectId.Parse(User.Identity.Name)).FirstOrDefault();
                if (user == null) return new HttpUnauthorizedResult();

                var role = (user.Role ?? "STUDENT").Trim().ToUpperInvariant();
                if (role == "ADMIN")
                {
                    var adminName = !string.IsNullOrWhiteSpace(user.Username) ? user.Username : "Administrator";
                    return Json(new
                    {
                        userId                 = user.UserId.ToString(),
                        displayName            = adminName,
                        initials               = "A",
                        email                  = user.SchoolEmail,
                        role                   = role,
                        status                 = "ACTIVE",
                        isAdmin                = true,
                        username               = user.Username ?? "admin",
                        contactNumber          = user.ContactNumber ?? user.Phone ?? "",
                        profilePhoto           = MarketplaceService.ToImageUrl(user.ProfilePhoto),
                        activeWarningsCount    = 0,
                        confirmedNoShowsCount  = 0,
                        strikesCount           = 0,
                        warnings               = new object[0],
                        activeRestriction      = (object)null,
                        registered             = user.CreatedAt != default(DateTime)
                                                   ? user.CreatedAt.ToLocalTime().ToString("MMM d, yyyy")
                                                   : "Active"
                    }, JsonRequestBehavior.AllowGet);
                }

                var verifications = MongoDatabase.Verifications.Find(x => x.UserId == user.UserId)
                    .SortByDescending(x => x.SubmittedAt).ToList();
                var registeredStudentId = !string.IsNullOrWhiteSpace(user.StudentIdNumber) ? user.StudentIdNumber :
                    verifications.Select(x => x.StudentIdNumber).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "";
                var registeredProgram = !string.IsNullOrWhiteSpace(user.Program) ? user.Program :
                    verifications.Select(x => x.Program).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "";
                var registeredYearLevel = !string.IsNullOrWhiteSpace(user.YearLevel) ? user.YearLevel :
                    verifications.Select(x => x.YearLevel).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "";
                var registeredSection = !string.IsNullOrWhiteSpace(user.Section) ? user.Section :
                    verifications.Select(x => x.Section).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "";
                var standing = AdminAccountabilityService.GetStudentStanding(user.UserId);
                var studentName = string.Join(" ", new[] { user.FirstName, user.MiddleName, user.LastName }.Where(x => !string.IsNullOrWhiteSpace(x))).Trim();
                var sFn = (user.FirstName ?? "").Trim();
                var sLn = (user.LastName ?? "").Trim();
                var studentInitials = "ST";
                if (!string.IsNullOrEmpty(sFn) && !string.IsNullOrEmpty(sLn))
                {
                    studentInitials = (sFn.Substring(0, 1) + sLn.Substring(0, 1)).ToUpperInvariant();
                }
                else if (!string.IsNullOrEmpty(sFn))
                {
                    studentInitials = sFn.Substring(0, Math.Min(2, sFn.Length)).ToUpperInvariant();
                }
                else if (!string.IsNullOrEmpty(sLn))
                {
                    studentInitials = sLn.Substring(0, Math.Min(2, sLn.Length)).ToUpperInvariant();
                }

                var lenderSummary = MarketplaceService.GetOwnerRatingSummary(user.UserId);
                var borrowerSummary = MarketplaceService.GetBorrowerRatingSummary(user.UserId);

                return Json(new
                {
                    userId                 = user.UserId.ToString(),
                    lenderRating           = lenderSummary.Item1,
                    lenderReviewCount      = lenderSummary.Item2,
                    borrowerRating         = borrowerSummary.Item1,
                    borrowerReviewCount    = borrowerSummary.Item2,
                    displayName            = string.IsNullOrWhiteSpace(studentName) ? "Student" : studentName,
                    initials               = studentInitials,
                    email                  = user.SchoolEmail,
                    role                   = role,
                    status                 = standing.Status,
                    isAdmin                = false,
                    verificationStatus     = user.VerificationStatus ?? "PENDING",
                    studentId              = registeredStudentId,
                    program                = registeredProgram,
                    yearLevel              = registeredYearLevel,
                    section                = registeredSection,
                    phone                  = user.ContactNumber ?? user.Phone ?? "",
                    profilePhoto           = MarketplaceService.ToImageUrl(user.ProfilePhoto),
                    activeWarningsCount    = standing.ActiveWarningsCount,
                    confirmedNoShowsCount  = standing.ConfirmedNoShowsCount,
                    strikesCount           = standing.StrikesCount,
                    warnings               = standing.Warnings.Select(w => new
                    {
                        id          = w.Id,
                        reason      = w.Reason,
                        source      = w.Source,
                        sourceLabel = w.SourceLabel,
                        createdAt   = w.CreatedAtFormatted
                    }).ToList(),
                    activeRestriction      = standing.ActiveRestriction == null ? null : new
                    {
                        type             = standing.ActiveRestriction.Type,
                        typeLabel        = standing.ActiveRestriction.TypeLabel,
                        isPermanentBan   = standing.ActiveRestriction.IsPermanentBan,
                        reason           = standing.ActiveRestriction.Reason,
                        createdAt        = standing.ActiveRestriction.CreatedAtFormatted,
                        expiresAt        = standing.ActiveRestriction.ExpiresAtFormatted,
                        remainingSummary = standing.ActiveRestriction.RemainingSummary
                    },
                    registered             = user.CreatedAt != default(DateTime)
                                               ? user.CreatedAt.ToLocalTime().ToString("MMM d, yyyy")
                                               : "Active"
                }, JsonRequestBehavior.AllowGet);
            }
            catch { return new HttpUnauthorizedResult(); }
        }

        [HttpGet, Authorize]
        public ActionResult Settings()
        {
            ObjectId userId;
            if (!ObjectId.TryParse(User.Identity.Name, out userId)) return new HttpUnauthorizedResult();
            var user = MongoDatabase.Users.Find(x => x.UserId == userId).FirstOrDefault();
            if (user == null) return new HttpUnauthorizedResult();

            if (User.IsInRole("ADMIN"))
            {
                ViewBag.ShowAdminSidebar = true;
                return View("AdminSettings", new AdminSettingsViewModel
                {
                    SchoolEmail  = user.SchoolEmail,
                    Username     = user.Username
                });
            }

            return View(new OwnerProfileEditViewModel
            {
                Program   = user.Program,
                YearLevel = user.YearLevel,
                Campus    = user.Campus,
                Bio       = user.Bio
            });
        }

        [HttpPost, Authorize, ValidateAntiForgeryToken]
        public ActionResult AdminSettings(AdminSettingsViewModel model)
        {
            ViewBag.ShowAdminSidebar = true;
            var isJson = IsJsonRequest();
            ObjectId userId;
            if (!ObjectId.TryParse(User.Identity.Name, out userId))
            {
                return isJson ? JsonError(401, "Your session has expired. Sign in again.") : (ActionResult)new HttpUnauthorizedResult();
            }
            var user = MongoDatabase.Users.Find(x => x.UserId == userId).FirstOrDefault();
            if (user == null)
            {
                return isJson ? JsonError(401, "Your session has expired. Sign in again.") : (ActionResult)new HttpUnauthorizedResult();
            }

            if (string.IsNullOrWhiteSpace(model.NewPassword))
            {
                ModelState.AddModelError("NewPassword", "Please provide a new password to update.");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(model.CurrentPassword) || !PasswordHasher.Verify(model.CurrentPassword, user.PasswordHash))
                    ModelState.AddModelError("CurrentPassword", "Current password is incorrect.");
            }

            if (!ModelState.IsValid)
            {
                if (isJson)
                {
                    var fieldErrors = ModelState
                        .Where(kv => kv.Value != null && kv.Value.Errors.Count > 0)
                        .ToDictionary(kv => kv.Key, kv => kv.Value.Errors[0].ErrorMessage);
                    var firstMessage = fieldErrors.Values.FirstOrDefault() ?? "Please check the password fields and try again.";
                    Response.StatusCode = 400;
                    Response.TrySkipIisCustomErrors = true;
                    return Json(new { success = false, message = firstMessage, errors = fieldErrors });
                }

                model.SchoolEmail = user.SchoolEmail;
                model.Username    = user.Username;
                return View(model);
            }

            var update = Builders<UserDocument>.Update
                .Set(x => x.PasswordHash, PasswordHasher.Hash(model.NewPassword))
                .Set(x => x.UpdatedAt, DateTime.UtcNow);

            MongoDatabase.Users.UpdateOne(x => x.UserId == userId, update);

            if (isJson)
            {
                return Json(new { success = true, message = "Password updated successfully." });
            }

            TempData["ProfileSaved"] = "Password updated successfully.";
            return RedirectToAction("Settings");
        }

        [HttpPost, Authorize, ValidateAntiForgeryToken]
        public ActionResult UploadProfilePhoto(HttpPostedFileBase photo)
        {
            ObjectId userId;
            if (!ObjectId.TryParse(User.Identity.Name, out userId))
                return JsonError(401, "Your session has expired. Sign in again.");

            var user = MongoDatabase.Users.Find(x => x.UserId == userId).FirstOrDefault();
            if (user == null)
                return JsonError(401, "Your session has expired. Sign in again.");

            if (photo == null || photo.ContentLength == 0)
                return JsonError(400, "Please choose an image file to upload.");

            const int maxBytes = 5 * 1024 * 1024;
            if (photo.ContentLength > maxBytes)
                return JsonError(400, "Profile photo must be 5 MB or smaller.");

            var extension = Path.GetExtension(Path.GetFileName(photo.FileName)).ToLowerInvariant();
            var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".webp" };
            if (!allowedExtensions.Contains(extension))
                return JsonError(400, "Only JPG, PNG, and WebP images are supported.");

            var contentType = (photo.ContentType ?? "").ToLowerInvariant();
            var allowedMimeTypes = new[] { "image/jpeg", "image/jpg", "image/pjpeg", "image/png", "image/webp" };
            if (!string.IsNullOrWhiteSpace(contentType) && !allowedMimeTypes.Contains(contentType))
                return JsonError(400, "Invalid image file type.");

            var uploadDir = Server.MapPath("~/Uploads");
            Directory.CreateDirectory(uploadDir);
            var fileName = Guid.NewGuid().ToString("N") + extension;
            var savePath = Path.Combine(uploadDir, fileName);
            photo.SaveAs(savePath);

            var previousPhoto = user.ProfilePhoto;
            var update = Builders<UserDocument>.Update
                .Set(x => x.ProfilePhoto, fileName)
                .Set(x => x.UpdatedAt, DateTime.UtcNow);
            MongoDatabase.Users.UpdateOne(x => x.UserId == userId, update);

            DeleteProfilePhotoFile(previousPhoto);

            return Json(new
            {
                success = true,
                profilePhoto = MarketplaceService.ToImageUrl(fileName),
                message = "Profile photo updated."
            });
        }

        [HttpPost, Authorize, ValidateAntiForgeryToken]
        public ActionResult RemoveProfilePhoto()
        {
            ObjectId userId;
            if (!ObjectId.TryParse(User.Identity.Name, out userId))
                return JsonError(401, "Your session has expired. Sign in again.");

            var user = MongoDatabase.Users.Find(x => x.UserId == userId).FirstOrDefault();
            if (user == null)
                return JsonError(401, "Your session has expired. Sign in again.");

            var previousPhoto = user.ProfilePhoto;
            var update = Builders<UserDocument>.Update
                .Set(x => x.ProfilePhoto, (string)null)
                .Set(x => x.UpdatedAt, DateTime.UtcNow);
            MongoDatabase.Users.UpdateOne(x => x.UserId == userId, update);

            DeleteProfilePhotoFile(previousPhoto);

            return Json(new
            {
                success = true,
                profilePhoto = (string)null,
                message = "Profile photo removed."
            });
        }

        [HttpPost, Authorize, ValidateAntiForgeryToken]
        public ActionResult UpdateProfile(UpdateStudentProfileViewModel model)
        {
            ObjectId userId;
            if (!ObjectId.TryParse(User.Identity.Name, out userId))
                return JsonError(401, "Your session has expired. Sign in again.");

            if (!ModelState.IsValid)
            {
                var firstError = ModelState.Values
                    .SelectMany(v => v.Errors)
                    .Select(e => e.ErrorMessage)
                    .FirstOrDefault() ?? "Please check your profile details.";
                return JsonError(400, firstError);
            }

            var phone = (model.Phone ?? "").Trim();
            var update = Builders<UserDocument>.Update
                .Set(x => x.Program, (model.Program ?? "").Trim())
                .Set(x => x.YearLevel, (model.YearLevel ?? "").Trim())
                .Set(x => x.Section, (model.Section ?? "").Trim())
                .Set(x => x.Phone, phone)
                .Set(x => x.ContactNumber, phone)
                .Set(x => x.UpdatedAt, DateTime.UtcNow);

            var result = MongoDatabase.Users.UpdateOne(x => x.UserId == userId, update);
            if (result.MatchedCount == 0)
                return JsonError(401, "Your session has expired. Sign in again.");

            return Json(new
            {
                success = true,
                program = (model.Program ?? "").Trim(),
                yearLevel = (model.YearLevel ?? "").Trim(),
                section = (model.Section ?? "").Trim(),
                phone = phone,
                message = "Profile details updated."
            });
        }

        private bool IsJsonRequest()
        {
            var accept = Request.Headers["Accept"] ?? "";
            return Request.IsAjaxRequest() || accept.IndexOf("application/json", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private ActionResult JsonError(int statusCode, string message)
        {
            Response.StatusCode = statusCode;
            Response.TrySkipIisCustomErrors = true;
            return Json(new { success = false, message = message });
        }

        private void DeleteProfilePhotoFile(string photo)
        {
            if (string.IsNullOrWhiteSpace(photo) || photo.Contains("/") || photo.Contains("\\")) return;
            var uploadDir = Server.MapPath("~/Uploads");
            if (string.IsNullOrWhiteSpace(uploadDir) || !Directory.Exists(uploadDir)) return;
            var fileName = Path.GetFileName(photo);
            Guid generatedName;
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(fileName), "N", out generatedName)) return;
            var path = Path.Combine(uploadDir, fileName);
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }

        [HttpPost, Authorize, ValidateAntiForgeryToken]
        public ActionResult Settings(OwnerProfileEditViewModel model)
        {
            if (!ModelState.IsValid) return View(model);
            ObjectId userId;
            if (!ObjectId.TryParse(User.Identity.Name, out userId)) return new HttpUnauthorizedResult();
            var update = Builders<UserDocument>.Update
                .Set(x => x.Program,   (model.Program   ?? "").Trim())
                .Set(x => x.YearLevel, (model.YearLevel ?? "").Trim())
                .Set(x => x.Campus,    (model.Campus    ?? "").Trim())
                .Set(x => x.Bio,       (model.Bio       ?? "").Trim())
                .Set(x => x.UpdatedAt, DateTime.UtcNow);
            var result = MongoDatabase.Users.UpdateOne(x => x.UserId == userId, update);
            if (result.MatchedCount == 0) return new HttpUnauthorizedResult();
            TempData["ProfileSaved"] = "Your owner profile has been updated.";
            return RedirectToAction("Settings");
        }

        [HttpPost, ValidateAntiForgeryToken]
        public ActionResult Logout()
        {
            FormsAuthentication.SignOut(); Session.Clear(); Session.Abandon();
            Response.Cache.SetCacheability(HttpCacheability.NoCache); Response.Cache.SetNoStore();
            return RedirectToAction("Login", "Account");
        }

        private void ValidateDocument(HttpPostedFileBase file, string key, bool allowPdf = true)
        {
            if (file == null || file.ContentLength == 0) { ModelState.AddModelError(key, "Document required"); return; }
            var extension = Path.GetExtension(Path.GetFileName(file.FileName)).ToLowerInvariant();
            if (file.ContentLength > 8 * 1024 * 1024) ModelState.AddModelError(key, "Max 8 MB allowed");
            var allowed = allowPdf ? new[] { ".jpg", ".jpeg", ".png", ".pdf" } : new[] { ".jpg", ".jpeg", ".png" };
            if (!allowed.Contains(extension)) ModelState.AddModelError(key, allowPdf ? "JPG, PNG, or PDF only" : "JPG or PNG only");
        }

        private string SaveDocument(HttpPostedFileBase file, ObjectId userId, string prefix)
        {
            var extension = Path.GetExtension(Path.GetFileName(file.FileName)).ToLowerInvariant();
            var directory = Server.MapPath("~/App_Data/Verification");
            Directory.CreateDirectory(directory);
            var filename = userId + "-" + prefix + "-" + Guid.NewGuid().ToString("N") + extension;
            file.SaveAs(Path.Combine(directory, filename));
            return filename;
        }

        private void DeleteUpload(string name)
        {
            if (String.IsNullOrEmpty(name)) return;
            var path = Server.MapPath("~/App_Data/Verification/" + Path.GetFileName(name));
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }

        private ActionResult RedirectToSignedInLanding(string returnUrl = null, string role = null, string verificationStatus = null)
        {
            if (!String.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
                return Redirect(returnUrl);

            if (String.IsNullOrWhiteSpace(role) && User != null && User.IsInRole("ADMIN"))
                role = "ADMIN";

            if (String.Equals(role, "ADMIN", StringComparison.OrdinalIgnoreCase))
                return RedirectToAction("Index", "AdminDashboard");

            if (String.IsNullOrWhiteSpace(verificationStatus) && Session != null)
                verificationStatus = Session["VerificationStatus"] as string;

            if (String.IsNullOrWhiteSpace(verificationStatus) && User != null && User.Identity != null)
            {
                ObjectId userId;
                if (ObjectId.TryParse(User.Identity.Name, out userId))
                {
                    try
                    {
                        var user = MongoDatabase.Users.Find(x => x.UserId == userId).FirstOrDefault();
                        if (user != null)
                        {
                            verificationStatus = user.VerificationStatus;
                            if (Session != null)
                            {
                                Session["UserStatus"] = user.Status;
                                Session["VerificationStatus"] = user.VerificationStatus;
                            }
                        }
                    }
                    catch { }
                }
            }

            if (String.Equals(verificationStatus, "APPROVED", StringComparison.OrdinalIgnoreCase))
                return RedirectToAction("Index", "Dashboard");

            return RedirectToAction("Status", "Verification");
        }

        protected override void OnException(ExceptionContext filterContext)
        {
            if (!filterContext.ExceptionHandled && filterContext.Exception is HttpAntiForgeryException)
            {
                filterContext.ExceptionHandled = true;
                if (User != null && User.Identity != null && User.Identity.IsAuthenticated)
                {
                    var returnUrl = filterContext.HttpContext.Request["ReturnUrl"] ?? filterContext.HttpContext.Request["returnUrl"];
                    filterContext.Result = RedirectToSignedInLanding(returnUrl);
                    return;
                }

                filterContext.Result = RedirectToAction("Login", new { status = "session-expired" });
                return;
            }

            base.OnException(filterContext);
        }

    }
}

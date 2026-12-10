using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Models;

namespace UniShare.Services
{
    public static class SupportTicketService
    {
        public static readonly string[] AllowedCategories =
        {
            "ACCOUNT_VERIFICATION",
            "BOOKING_HANDOVER",
            "LISTING_APPEAL",
            "SAFETY_CONDUCT",
            "BUG_REPORT"
        };

        public static readonly string[] AllowedStatuses = { "OPEN", "IN_PROGRESS", "RESOLVED" };

        private static readonly Regex EmailPattern = new Regex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

        private static readonly Lazy<bool> IndexesReady = new Lazy<bool>(() =>
        {
            MongoDatabase.EnsureIndex(MongoDatabase.SupportTickets, new CreateIndexModel<SupportTicketDocument>(
                Builders<SupportTicketDocument>.IndexKeys.Ascending(x => x.SupportTicketId),
                new CreateIndexOptions { Unique = true, Name = "supportTicketIdUnique" }));
            MongoDatabase.EnsureIndex(MongoDatabase.SupportTickets, new CreateIndexModel<SupportTicketDocument>(
                Builders<SupportTicketDocument>.IndexKeys.Ascending(x => x.SchoolEmail),
                new CreateIndexOptions { Name = "schoolEmailIdx" }));
            MongoDatabase.EnsureIndex(MongoDatabase.SupportTickets, new CreateIndexModel<SupportTicketDocument>(
                Builders<SupportTicketDocument>.IndexKeys.Ascending(x => x.Status),
                new CreateIndexOptions { Name = "statusIdx" }));
            MongoDatabase.EnsureIndex(MongoDatabase.SupportTickets, new CreateIndexModel<SupportTicketDocument>(
                Builders<SupportTicketDocument>.IndexKeys.Descending(x => x.CreatedAt),
                new CreateIndexOptions { Name = "createdAtDescIdx" }));
            return true;
        });

        private static void EnsureIndexes() { _ = IndexesReady.Value; }

        public static string FormatCategoryLabel(string category)
        {
            switch ((category ?? "").Trim().ToUpperInvariant())
            {
                case "ACCOUNT_VERIFICATION": return "Account & Verification";
                case "BOOKING_HANDOVER": return "Booking & Handover";
                case "LISTING_APPEAL": return "Listing Appeal";
                case "SAFETY_CONDUCT": return "Safety & Conduct";
                case "BUG_REPORT": return "Bug Report";
                default: return "General Support";
            }
        }

        public static string FormatStatusLabel(string status)
        {
            switch ((status ?? "OPEN").Trim().ToUpperInvariant())
            {
                case "IN_PROGRESS": return "In Progress";
                case "RESOLVED": return "Resolved";
                default: return "Open";
            }
        }

        public static bool CreateTicket(
            ObjectId? userId,
            string fullName,
            string schoolEmail,
            string category,
            string referenceId,
            string subject,
            string description,
            IEnumerable<string> attachmentUrls,
            out string error,
            out SupportTicketViewModel created)
        {
            EnsureIndexes();
            error = null;
            created = null;

            var name = (fullName ?? "").Trim();
            var email = (schoolEmail ?? "").Trim().ToLowerInvariant();
            var cat = (category ?? "").Trim().ToUpperInvariant();
            var refId = (referenceId ?? "").Trim();
            var subj = (subject ?? "").Trim();
            var desc = (description ?? "").Trim();

            if (String.IsNullOrWhiteSpace(name) || name.Length > 120)
            {
                error = "Please enter your full name (up to 120 characters).";
                return false;
            }
            if (String.IsNullOrWhiteSpace(email) || email.Length > 160 || !EmailPattern.IsMatch(email))
            {
                error = "Please enter a valid email address.";
                return false;
            }
            if (!AllowedCategories.Contains(cat))
            {
                error = "Please select a valid support category.";
                return false;
            }
            if (String.IsNullOrWhiteSpace(subj) || subj.Length > 150)
            {
                error = "Please enter a subject (up to 150 characters).";
                return false;
            }
            if (String.IsNullOrWhiteSpace(desc) || desc.Length > 2500)
            {
                error = "Please describe your issue (up to 2,500 characters).";
                return false;
            }
            if (refId.Length > 80) refId = refId.Substring(0, 80);

            var urls = (attachmentUrls ?? Enumerable.Empty<string>())
                .Where(x => !String.IsNullOrWhiteSpace(x))
                .Take(5)
                .ToList();

            var now = DateTime.UtcNow;
            var oid = ObjectId.GenerateNewId();
            var oidStr = oid.ToString();
            var code = "SUP-" + oidStr.Substring(oidStr.Length - 5).ToUpperInvariant();

            var doc = new SupportTicketDocument
            {
                SupportTicketId = oidStr,
                TicketCode = code,
                UserId = userId,
                FullName = name,
                SchoolEmail = email,
                Category = cat,
                ReferenceId = String.IsNullOrWhiteSpace(refId) ? null : refId,
                Subject = subj,
                Description = desc,
                AttachmentUrls = urls,
                Status = "OPEN",
                AdminReply = null,
                ResolvedBy = null,
                CreatedAt = now,
                UpdatedAt = now
            };

            MongoDatabase.SupportTickets.InsertOne(doc);

            if (userId.HasValue && userId.Value != ObjectId.Empty)
            {
                AdminAccountabilityService.LogActivity(userId.Value, "SUPPORT_TICKET_CREATED", "SUPPORT_TICKET", oid,
                    new BsonDocument { { "ticketCode", code }, { "category", cat } });
            }

            var admins = MongoDatabase.Users.Find(x => x.Role == "ADMIN" && x.Status == "ACTIVE").ToList();
            foreach (var admin in admins)
            {
                NotificationService.Create(
                    admin.UserId,
                    "SUPPORT_TICKET_CREATED",
                    "New Support Ticket (" + code + ")",
                    name + " submitted a " + FormatCategoryLabel(cat) + " ticket: \"" + subj + "\".",
                    "/SupportTickets/Index");
            }

            created = ToViewModel(doc, null);
            return true;
        }

        public static IList<SupportTicketViewModel> GetTicketsForUser(ObjectId userId, string schoolEmail)
        {
            EnsureIndexes();
            var filters = new List<FilterDefinition<SupportTicketDocument>>
            {
                Builders<SupportTicketDocument>.Filter.Eq(x => x.UserId, userId)
            };
            if (!String.IsNullOrWhiteSpace(schoolEmail))
            {
                filters.Add(Builders<SupportTicketDocument>.Filter.Eq(x => x.SchoolEmail, schoolEmail.Trim().ToLowerInvariant()));
            }
            var combined = filters.Count == 1 ? filters[0] : Builders<SupportTicketDocument>.Filter.Or(filters);
            var docs = MongoDatabase.SupportTickets
                .Find(combined)
                .SortByDescending(x => x.CreatedAt)
                .Limit(50)
                .ToList();
            return MapList(docs);
        }

        public static IList<SupportReferenceOption> GetRecentBookingReferences(ObjectId userId)
        {
            var filter = Builders<BsonDocument>.Filter.Eq("borrowerId", userId) |
                         Builders<BsonDocument>.Filter.Eq("renterId", userId) |
                         Builders<BsonDocument>.Filter.Eq("ownerId", userId);
            var bookings = MongoDatabase.Bookings
                .Find(filter)
                .SortByDescending(x => x["createdAt"])
                .Limit(15)
                .ToList();

            var options = new List<SupportReferenceOption>();
            foreach (var b in bookings)
            {
                var reqId = b.Contains("requestId") && !b["requestId"].IsBsonNull ? b["requestId"].ToString() : "";
                var bId = b.Contains("bookingId") && !b["bookingId"].IsBsonNull ? b["bookingId"].ToString() : "";
                var code = !String.IsNullOrWhiteSpace(reqId) ? reqId : (bId.Length >= 5 ? "#BKG-" + bId.Substring(bId.Length - 5).ToUpperInvariant() : bId);
                if (String.IsNullOrWhiteSpace(code)) continue;
                var itemName = b.Contains("itemName") && !b["itemName"].IsBsonNull ? b["itemName"].ToString() : "Rental Booking";
                var status = b.Contains("status") && !b["status"].IsBsonNull ? b["status"].ToString() : "";
                options.Add(new SupportReferenceOption
                {
                    Code = code,
                    Label = code + " — " + itemName + (String.IsNullOrWhiteSpace(status) ? "" : " (" + status + ")")
                });
            }
            return options;
        }

        public static IList<SupportTicketViewModel> GetAllTickets()
        {
            EnsureIndexes();
            var docs = MongoDatabase.SupportTickets
                .Find(Builders<SupportTicketDocument>.Filter.Empty)
                .SortByDescending(x => x.CreatedAt)
                .Limit(500)
                .ToList();
            return MapList(docs);
        }

        public static SupportTicketViewModel GetTicketById(string id)
        {
            EnsureIndexes();
            ObjectId oid;
            if (!ObjectId.TryParse(id, out oid)) return null;
            var doc = MongoDatabase.SupportTickets
                .Find(Builders<SupportTicketDocument>.Filter.Eq(x => x.SupportTicketId, oid.ToString()))
                .FirstOrDefault();
            if (doc == null) return null;
            UserDocument resolver = null;
            if (doc.ResolvedBy.HasValue)
            {
                resolver = MongoDatabase.Users.Find(x => x.UserId == doc.ResolvedBy.Value).FirstOrDefault();
            }
            return ToViewModel(doc, resolver);
        }

        public static bool UpdateTicket(string id, ObjectId adminId, string status, string adminReply, out string error)
        {
            EnsureIndexes();
            error = null;
            ObjectId oid;
            if (!ObjectId.TryParse(id, out oid))
            {
                error = "Invalid ticket identifier.";
                return false;
            }
            var normStatus = (status ?? "").Trim().ToUpperInvariant();
            if (!AllowedStatuses.Contains(normStatus))
            {
                error = "Invalid ticket status.";
                return false;
            }
            var reply = (adminReply ?? "").Trim();
            if (reply.Length > 2000) reply = reply.Substring(0, 2000);

            var existing = MongoDatabase.SupportTickets
                .Find(Builders<SupportTicketDocument>.Filter.Eq(x => x.SupportTicketId, oid.ToString()))
                .FirstOrDefault();
            if (existing == null)
            {
                error = "Support ticket not found.";
                return false;
            }

            var now = DateTime.UtcNow;
            var update = Builders<SupportTicketDocument>.Update
                .Set(x => x.Status, normStatus)
                .Set(x => x.UpdatedAt, now);

            if (!String.IsNullOrWhiteSpace(reply))
                update = update.Set(x => x.AdminReply, reply);
            if (normStatus == "RESOLVED")
                update = update.Set(x => x.ResolvedBy, adminId);

            var modified = MongoDatabase.SupportTickets.UpdateOne(
                Builders<SupportTicketDocument>.Filter.Eq(x => x.SupportTicketId, oid.ToString()),
                update).ModifiedCount == 1;
            if (!modified)
            {
                error = "Unable to update support ticket.";
                return false;
            }

            AdminAccountabilityService.LogActivity(adminId, "SUPPORT_TICKET_" + normStatus, "SUPPORT_TICKET", oid,
                new BsonDocument { { "ticketCode", existing.TicketCode ?? "" }, { "status", normStatus } });

            if (existing.UserId.HasValue && existing.UserId.Value != ObjectId.Empty)
            {
                var statusLabel = FormatStatusLabel(normStatus);
                var body = "Your support ticket " + (existing.TicketCode ?? "") + " (\"" + (existing.Subject ?? "") + "\") is now " + statusLabel + "."
                    + (String.IsNullOrWhiteSpace(reply) ? "" : " Reply: " + reply);
                NotificationService.Create(
                    existing.UserId.Value,
                    "SUPPORT_TICKET_" + normStatus,
                    "Support Ticket Update (" + (existing.TicketCode ?? "") + ")",
                    body,
                    "/Support");
            }

            return true;
        }

        private static IList<SupportTicketViewModel> MapList(IList<SupportTicketDocument> docs)
        {
            var resolverIds = docs.Where(x => x.ResolvedBy.HasValue).Select(x => x.ResolvedBy.Value).Distinct().ToList();
            var resolvers = resolverIds.Count > 0
                ? MongoDatabase.Users.Find(Builders<UserDocument>.Filter.In(x => x.UserId, resolverIds)).ToList().ToDictionary(x => x.UserId)
                : new Dictionary<ObjectId, UserDocument>();

            return docs.Select(d =>
            {
                UserDocument res = null;
                if (d.ResolvedBy.HasValue) resolvers.TryGetValue(d.ResolvedBy.Value, out res);
                return ToViewModel(d, res);
            }).ToList();
        }

        private static SupportTicketViewModel ToViewModel(SupportTicketDocument doc, UserDocument resolver)
        {
            var createdLocal = doc.CreatedAt.ToUniversalTime().ToLocalTime();
            var updatedLocal = doc.UpdatedAt.ToUniversalTime().ToLocalTime();
            var span = DateTime.UtcNow - doc.CreatedAt.ToUniversalTime();
            string relative;
            if (span.TotalMinutes < 1) relative = "Just now";
            else if (span.TotalMinutes < 60) relative = ((int)span.TotalMinutes) + "m ago";
            else if (span.TotalHours < 24) relative = ((int)span.TotalHours) + "h ago";
            else if (span.TotalDays < 7) relative = ((int)span.TotalDays) + "d ago";
            else relative = createdLocal.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

            string resolverName = null;
            if (resolver != null)
            {
                var full = ((resolver.FirstName ?? "") + " " + (resolver.LastName ?? "")).Trim();
                resolverName = String.IsNullOrWhiteSpace(full) ? (resolver.Username ?? "Administrator") : full;
            }

            return new SupportTicketViewModel
            {
                Id = doc.SupportTicketId,
                TicketCode = doc.TicketCode ?? "",
                IsAuthenticatedUser = doc.UserId.HasValue,
                FullName = doc.FullName ?? "",
                SchoolEmail = doc.SchoolEmail ?? "",
                Category = (doc.Category ?? "BUG_REPORT").ToUpperInvariant(),
                CategoryLabel = FormatCategoryLabel(doc.Category),
                ReferenceId = doc.ReferenceId,
                Subject = doc.Subject ?? "",
                Description = doc.Description ?? "",
                AttachmentUrls = doc.AttachmentUrls ?? new List<string>(),
                Status = (doc.Status ?? "OPEN").ToUpperInvariant(),
                StatusLabel = FormatStatusLabel(doc.Status),
                AdminReply = doc.AdminReply,
                ResolvedByName = resolverName,
                CreatedAtFormatted = createdLocal.ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture),
                UpdatedAtFormatted = updatedLocal.ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture),
                RelativeCreated = relative
            };
        }
    }
}

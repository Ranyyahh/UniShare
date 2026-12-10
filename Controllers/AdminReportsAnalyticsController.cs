using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Models;
using UniShare.Services;

namespace UniShare.Controllers
{
    [Authorize(Roles = "ADMIN")]
    public class AdminReportsAnalyticsController : Controller
    {
        private static readonly string[] ExcludedStatuses = { "CANCELLED", "CANCELED", "DECLINED", "REJECTED", "EXPIRED", "FAILED", "REFUNDED" };

        [HttpGet]
        public ActionResult Index()
        {
            ViewBag.Title = "Reports & Analytics";
            ViewBag.ShowAdminSidebar = true;
            return View();
        }

        [HttpGet]
        public ActionResult Data(string from = null, string to = null, string status = "", string reportType = "all", string period = "monthly")
        {
            DateTime? fromDate, toDate;
            if (!TryDate(from, out fromDate) || !TryDate(to, out toDate) || (fromDate.HasValue && toDate.HasValue && fromDate.Value > toDate.Value))
                return new HttpStatusCodeResult(400, "Choose a valid date range.");
            var selectedType = (reportType ?? "all").Trim().ToLowerInvariant();
            if (!new[] { "all", "rentals", "bookings", "payments", "item-performance", "late-returns", "disputes" }.Contains(selectedType))
                return new HttpStatusCodeResult(400, "Choose a valid report.");
            var selectedPeriod = (period ?? "monthly").Trim().ToLowerInvariant();
            if (!new[] { "daily", "weekly", "monthly", "yearly" }.Contains(selectedPeriod))
                return new HttpStatusCodeResult(400, "Choose a valid reporting period.");
            var selectedStatus = (status ?? "").Trim();

            try
            {
                var bookingDocuments = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Empty).ToList();
                var bookings = bookingDocuments
                    .GroupBy(RecordKey, StringComparer.OrdinalIgnoreCase).Select(x => x.First()).ToList();
                var legacyRentals = MongoDatabase.Rentals.Find(Builders<BsonDocument>.Filter.Empty).ToList();
                var bookingCollectionCount = MongoDatabase.Bookings.CountDocuments(Builders<BsonDocument>.Filter.Empty);
                var rentalCollectionCount = MongoDatabase.Rentals.CountDocuments(Builders<BsonDocument>.Filter.Empty);
                var legacyBookingKeys = new HashSet<string>(bookings.SelectMany(IdentityKeys), StringComparer.OrdinalIgnoreCase);
                var canonicalRows = bookings.Select(x => ToRow(x, "booking", "BOOKING"))
                    .Concat(legacyRentals.Where(x => !IdentityKeys(x).Any(legacyBookingKeys.Contains)).Select(x => ToRow(x, "rental", "LEGACY RENTAL")))
                    .GroupBy(x => x["id"].ToString(), StringComparer.OrdinalIgnoreCase).Select(x => x.First()).ToList();

                var bookingRows = bookingDocuments.Select(x => ToRow(x, "booking", "BOOKING")).ToList();
                var rentalRows = FilterRows(canonicalRows, fromDate, toDate, selectedStatus);
                bookingRows = FilterRows(bookingRows, fromDate, toDate, selectedStatus);

                var paymentDocs = MongoDatabase.Payments.Find(Builders<BsonDocument>.Filter.Empty).ToList();
                var bookingById = bookingDocuments.Where(x => x.GetValue("bookingId", BsonNull.Value).IsObjectId)
                    .ToDictionary(x => x["bookingId"].AsObjectId.ToString(), x => x, StringComparer.OrdinalIgnoreCase);
                var payments = paymentDocs.Select(x => PaymentRow(x, bookingById)).ToList();
                var paymentRows = FilterRows(payments, fromDate, toDate, selectedStatus);

                var itemDocs = MongoDatabase.Items.Find(Builders<ItemDocument>.Filter.Empty).ToList();
                var itemNames = itemDocs.ToDictionary(x => x.ItemId.ToString(), x => String.IsNullOrWhiteSpace(x.Name) ? "Untitled item" : x.Name, StringComparer.OrdinalIgnoreCase);
                var paidByBooking = paymentDocs.Where(x => Status(x) == "PAID")
                    .GroupBy(x => IdText(x, "bookingId"), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(x => x.Key, x => Number(x.OrderByDescending(y => ReadDate(y, "paidAt", "createdAt")).First(), "amount"), StringComparer.OrdinalIgnoreCase);
                var performance = PerformanceRows(rentalRows, itemNames, paidByBooking);

                var lateRows = LateRows(legacyRentals);
                lateRows = FilterRows(lateRows, fromDate, toDate, selectedStatus);

                var disputeDocs = MongoDatabase.Disputes.Find(Builders<BsonDocument>.Filter.Empty).ToList();
                var disputeBookingIds = new HashSet<string>(disputeDocs.SelectMany(IdentityKeys), StringComparer.OrdinalIgnoreCase);
                var disputes = disputeDocs.Select(x => DisputeRow(x, bookingById))
                    .Concat(bookings.Where(x => Status(x) == "DISPUTED" && !disputeBookingIds.Contains(IdText(x, "bookingId"))).Select(x => ToRow(x, "dispute", "LEGACY DISPUTE")))
                    .ToList();
                disputes = FilterRows(disputes, fromDate, toDate, selectedStatus);

                var filteredItems = itemDocs.Where(x => InRange(x.CreatedAt, fromDate, toDate) &&
                    MatchesStatus(String.IsNullOrWhiteSpace(x.ApprovalStatus) ? "UNKNOWN" : x.ApprovalStatus, selectedStatus)).ToList();
                var listingStatuses = new
                {
                    pending = filteredItems.Count(x => StatusIs(x.ApprovalStatus, "PENDING")),
                    approved = filteredItems.Count(x => StatusIs(x.ApprovalStatus, "APPROVED")),
                    rejected = filteredItems.Count(x => StatusIs(x.ApprovalStatus, "REJECTED")),
                    unknown = filteredItems.Count(x => String.IsNullOrWhiteSpace(x.ApprovalStatus)),
                    total = filteredItems.Count
                };
                var rentalsByDate = rentalRows.Where(x => !String.IsNullOrEmpty(x["date"].ToString()))
                    .Select(x => new { date = DateTime.ParseExact(x["date"].ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture), row = x })
                    .GroupBy(x => Bucket(x.date, selectedPeriod))
                    .OrderBy(x => x.Key).Select(x => new { label = x.Key.ToString(selectedPeriod == "yearly" ? "yyyy" : "yyyy-MM-dd"), count = x.Count() }).ToList();
                var topItems = rentalRows.Where(x => !ExcludedStatuses.Contains(x["status"].ToString().ToUpperInvariant()))
                    .GroupBy(x => x["itemKey"].ToString(), StringComparer.OrdinalIgnoreCase)
                    .Select(g => new { name = itemNames.ContainsKey(g.Key) ? itemNames[g.Key] : g.First()["item"].ToString(), count = g.Count() }).OrderByDescending(x => x.count).ThenBy(x => x.name).Take(10).ToList();
                var activity = ActivityRows(rentalRows);
                var statusOptions = bookingDocuments.Select(Status).Concat(paymentDocs.Select(Status)).Concat(disputeDocs.Select(Status))
                    .Concat(legacyRentals.Select(Status)).Concat(itemDocs.Select(x => (x.ApprovalStatus ?? "").Trim().ToUpperInvariant()))
                    .Concat(new[] { "LATE", "OVERDUE", "UNKNOWN" }).Where(x => x.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();

                return Json(new
                {
                    cards = new { rentals = rentalRows.Count, bookings = bookingRows.Count, payments = paymentRows.Count,
                        lateReturns = lateRows.Count, disputes = disputes.Count, itemPerformance = performance.Count },
                    reconciliation = new { bookingRecords = bookingCollectionCount, legacyRentalRecords = rentalCollectionCount,
                        matchedLegacyRecords = legacyRentals.Count(x => IdentityKeys(x).Any(legacyBookingKeys.Contains)),
                        uniqueRentalTransactions = canonicalRows.Count },
                    rows = new { rentals = rentalRows, bookings = bookingRows, payments = paymentRows,
                        itemPerformance = performance, lateReturns = lateRows, disputes = disputes },
                    rentalsByDate, listingStatuses, topItems, activity,
                    bookingStatuses = BookingStatusCounts(bookingRows), paymentStatuses = StatusCounts(paymentRows),
                    lateReturnStatuses = StatusCounts(lateRows), disputeStatuses = StatusCounts(disputes),
                    statusOptions, period = selectedPeriod
                }, JsonRequestBehavior.AllowGet);
            }
            catch (Exception ex) when (ex is MongoException || ex is InvalidOperationException || ex is FormatException || ex is KeyNotFoundException || ex is ArgumentException)
            {
                Response.StatusCode = 503;
                return Json(new { error = "Analytics could not be loaded. Check the database connection and try again." }, JsonRequestBehavior.AllowGet);
            }
        }

        private static Dictionary<string, object> ToRow(BsonDocument doc, string type, string source)
        {
            var amount = Number(doc, "estimatedFee", Number(doc, "rentalFee", Number(doc, "totalFee", Number(doc, "amount", 0))));
            return new Dictionary<string, object>
            {
                { "type", type }, { "id", FirstText(doc, "requestId", "bookingId", "rentalId", "disputeId", "paymentId") },
                { "date", DateText(ReadDate(doc, "createdAt", "requestedAt", "startDate")) },
                { "item", FirstText(doc, "itemName", "name", "itemId", "Rental item") },
                { "itemKey", FirstText(doc, "itemId", "itemName", "Rental item") },
                { "bookingKey", FirstText(doc, "bookingId", "rentalId") },
                { "renter", FirstText(doc, "borrowerId", "renterId") }, { "owner", FirstText(doc, "ownerId") },
                { "status", String.IsNullOrWhiteSpace(Status(doc)) ? "UNKNOWN" : Status(doc) },
                { "amount", amount }, { "source", source },
                { "category", FirstText(doc, "category", "disputeCategory", "—") },
                { "details", ReadableDetails(doc) },
                { "dueDate", "" }, { "returnedDate", "" }, { "bookings", 0 }, { "completed", 0 }, { "revenue", 0d }
            };
        }

        private static Dictionary<string, object> PaymentRow(BsonDocument payment, IDictionary<string, BsonDocument> bookingById)
        {
            var row = ToRow(payment, "payment", "PAYMENT");
            row["paymentId"] = FirstText(payment, "paymentId");
            var bookingId = IdText(payment, "bookingId");
            BsonDocument booking;
            if (bookingById.TryGetValue(bookingId, out booking))
            {
                row["item"] = FirstText(booking, "itemName", "itemId", "Rental item");
                row["id"] = FirstText(booking, "requestId", "bookingId");
                row["date"] = DateText(ReadDate(payment, "paidAt", "createdAt"));
            }
            else row["date"] = DateText(ReadDate(payment, "paidAt", "createdAt"));
            return row;
        }

        private static Dictionary<string, object> DisputeRow(BsonDocument dispute, IDictionary<string, BsonDocument> bookingById)
        {
            var row = ToRow(dispute, "dispute", "DISPUTE");
            row["date"] = DateText(ReadDate(dispute, "createdAt", "reportedAt"));
            var bookingId = IdText(dispute, "bookingId");
            BsonDocument booking;
            if (bookingById.TryGetValue(bookingId, out booking))
            {
                row["item"] = FirstText(dispute, "itemName", "") == "" ? FirstText(booking, "itemName", "itemId", "Rental item") : dispute["itemName"].ToString();
                row["id"] = FirstText(dispute, "requestId", "") == "" ? FirstText(booking, "requestId", "bookingId") : dispute["requestId"].ToString();
            }
            return row;
        }

        private static List<Dictionary<string, object>> PerformanceRows(IList<Dictionary<string, object>> rows, IDictionary<string, string> itemNames, IDictionary<string, double> paidByBooking)
        {
            return rows.GroupBy(x => x["itemKey"].ToString(), StringComparer.OrdinalIgnoreCase).Select(g =>
            {
                var completed = g.Where(x => new[] { "COMPLETED", "COMPLETE", "RETURNED" }.Contains(x["status"].ToString().ToUpperInvariant())).ToList();
                var revenue = completed.Sum(x =>
                {
                    double paid;
                    return paidByBooking.TryGetValue(x["bookingKey"].ToString(), out paid) ? paid : Convert.ToDouble(x["amount"], CultureInfo.InvariantCulture);
                });
                return new Dictionary<string, object>
                {
                { "type", "item-performance" }, { "id", "" }, { "date", "" }, { "item", itemNames.ContainsKey(g.Key) ? itemNames[g.Key] : g.First()["item"].ToString() }, { "itemKey", g.Key }, { "status", "" },
                    { "bookingKey", "" }, { "paymentId", "" }, { "renter", "" }, { "owner", "" }, { "amount", 0d }, { "source", "BOOKINGS + LEGACY RENTALS" }, { "category", "" }, { "details", "" },
                    { "dueDate", "" }, { "returnedDate", "" }, { "bookings", g.Count() }, { "completed", completed.Count }, { "revenue", revenue }
                };
            }).OrderByDescending(x => Convert.ToInt32(x["bookings"])).ThenBy(x => x["item"].ToString()).ToList();
        }

        private static List<Dictionary<string, object>> LateRows(IList<BsonDocument> legacyRentals)
        {
            var bookingDocs = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Empty).ToList();
            var returnDocs = MongoDatabase.Returns.Find(Builders<BsonDocument>.Filter.Empty).ToList();
            var feeDocs = MongoDatabase.LateFees.Find(Builders<BsonDocument>.Filter.Empty).ToList();
            var rows = new List<Dictionary<string, object>>();
            foreach (var doc in bookingDocs.Concat(legacyRentals.Where(x => !bookingDocs.Any(b => IdentityKeys(b).Intersect(IdentityKeys(x), StringComparer.OrdinalIgnoreCase).Any()))))
            {
                var bookingKey = FirstText(doc, "bookingId", "rentalId");
                var fee = feeDocs.FirstOrDefault(x => IdText(x, "bookingId").Equals(bookingKey, StringComparison.OrdinalIgnoreCase));
                var due = ReadDate(doc, "dueAt", "expectedReturnDate", "endDate") ?? (fee == null ? (DateTime?)null : ReadDate(fee, "dueAt"));
                if (!due.HasValue)
                {
                    var start = ReadDate(doc, "handoverAt", "handoverDate", "startDate");
                    if (start.HasValue) due = start.Value.AddHours(Math.Max(1, Number(doc, "durationHours", 1)));
                }
                if (!due.HasValue) continue;
                var returnDoc = returnDocs.FirstOrDefault(x => IdText(x, "bookingId", "rentalId").Equals(bookingKey, StringComparison.OrdinalIgnoreCase));
                var returned = ReadDate(doc, "returnedAt", "actualReturnAt", "actualReturnDate") ??
                    (returnDoc == null ? (fee == null ? (DateTime?)null : ReadDate(fee, "returnedAt")) : ReadDate(returnDoc, "returnedAt", "returnDate", "confirmedAt"));
                var grace = Math.Max(0, Math.Min(60, Number(doc, "lateGraceMinutes", fee == null ? 30 : Number(fee, "graceMinutes", 30))));
                var threshold = due.Value.AddMinutes(grace);
                var currentStatus = Status(doc);
                if (IsCancelledStatus(currentStatus)) continue;
                var lateFlag = returnDoc == null ? BsonNull.Value : returnDoc.GetValue("lateReturn", BsonNull.Value);
                var explicitlyLate = lateFlag.IsBoolean && lateFlag.AsBoolean;
                var isLate = explicitlyLate || (returned.HasValue ? returned.Value > threshold : (currentStatus == "OVERDUE" || (currentStatus == "ONGOING" || currentStatus == "ACTIVE" || currentStatus == "RETURN_REQUESTED" || currentStatus == "RETURN PENDING") && DateTime.Now > threshold));
                if (!isLate) continue;
                var row = ToRow(doc, "late-return", "BOOKING");
                var returnFee = returnDoc == null ? BsonNull.Value : returnDoc.GetValue("lateFee", BsonNull.Value);
                row["status"] = returned.HasValue ? "LATE" : "OVERDUE";
                row["date"] = DateText(returned ?? due);
                row["dueDate"] = DateText(due);
                row["returnedDate"] = DateText(returned);
                row["amount"] = fee == null ? (returnFee.IsNumeric ? returnFee.ToDouble() : 0d) : Number(fee, fee.Contains("finalAmount") ? "finalAmount" : "amount", 0);
                row["source"] = fee == null ? "BOOKINGS / RETURNS" : "LATE FEES";
                rows.Add(row);
            }
            return rows.GroupBy(x => x["id"].ToString(), StringComparer.OrdinalIgnoreCase).Select(x => x.First()).ToList();
        }

        private static List<Dictionary<string, object>> ActivityRows(IList<Dictionary<string, object>> rows)
        {
            var counts = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                AddActivity(counts, row["renter"].ToString(), 0);
                AddActivity(counts, row["owner"].ToString(), 1);
            }
            var ids = counts.Keys.Select(TryObjectId).Where(x => x.HasValue).Select(x => x.Value).ToList();
            var names = ids.Count == 0 ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) :
                MongoDatabase.Users.Find(Builders<UserDocument>.Filter.In(x => x.UserId, ids)).ToList()
                    .ToDictionary(x => x.UserId.ToString(), x => ((x.FirstName ?? "") + " " + (x.LastName ?? "")).Trim(), StringComparer.OrdinalIgnoreCase);
            return counts.Select(x => new Dictionary<string, object>
                {
                    { "user", names.ContainsKey(x.Key) && names[x.Key].Length > 0 ? names[x.Key] : "User " + x.Key.Substring(0, Math.Min(6, x.Key.Length)) },
                    { "renting", x.Value[0] }, { "borrowing", x.Value[1] }
                }).OrderByDescending(x => Convert.ToInt32(x["renting"]) + Convert.ToInt32(x["borrowing"])).Take(12).ToList();
        }

        private static void AddActivity(IDictionary<string, int[]> counts, string id, int index)
        {
            if (String.IsNullOrWhiteSpace(id)) return;
            if (!counts.ContainsKey(id)) counts[id] = new int[2];
            counts[id][index]++;
        }

        private static List<object> StatusCounts(IEnumerable<Dictionary<string, object>> rows)
        {
            return rows.GroupBy(x => x["status"].ToString(), StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x.Key).Select(x => (object)new { status = x.Key, count = x.Count() }).ToList();
        }

        private static List<object> BookingStatusCounts(IEnumerable<Dictionary<string, object>> rows)
        {
            return rows.GroupBy(x => BookingStatusBucket(x["status"].ToString()), StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x.Key).Select(x => (object)new { status = x.Key, count = x.Count() }).ToList();
        }

        private static string BookingStatusBucket(string status)
        {
            var value = (status ?? "").Trim().ToUpperInvariant().Replace('_', ' ');
            if (new[] { "COMPLETED", "COMPLETE", "RETURNED" }.Contains(value)) return "Completed";
            if (new[] { "ONGOING", "ACTIVE", "ACCEPTED", "APPROVED", "RETURN REQUESTED", "RETURN PENDING" }.Contains(value)) return "Ongoing / Active";
            if (new[] { "PENDING", "REQUESTED" }.Contains(value)) return "Pending";
            if (value == "OVERDUE" || IsCancelledStatus(value)) return "Overdue / Cancelled";
            return String.IsNullOrWhiteSpace(value) ? "Unknown" : "Other";
        }

        private static bool IsCancelledStatus(string status)
        {
            var value = (status ?? "").Trim().ToUpperInvariant();
            return new[] { "CANCELLED", "CANCELED", "DECLINED", "REJECTED", "EXPIRED", "FAILED" }.Contains(value);
        }

        private static List<Dictionary<string, object>> FilterRows(IEnumerable<Dictionary<string, object>> rows, DateTime? from, DateTime? to, string status)
        {
            var toExclusive = to.HasValue ? to.Value.Date.AddDays(1) : (DateTime?)null;
            return rows.Where(x =>
            {
                var rowDate = ParseRowDate(x["date"].ToString());
                if ((from.HasValue || toExclusive.HasValue) && !rowDate.HasValue) return false;
                if (from.HasValue && rowDate.Value.Date < from.Value.Date) return false;
                if (toExclusive.HasValue && rowDate.Value >= toExclusive.Value) return false;
                return MatchesStatus(x["status"].ToString(), status);
            }).ToList();
        }

        private static bool InRange(DateTime date, DateTime? from, DateTime? to)
        {
            return (!from.HasValue || date.Date >= from.Value.Date) && (!to.HasValue || date < to.Value.Date.AddDays(1));
        }

        private static bool MatchesStatus(string value, string selected)
        {
            return String.IsNullOrWhiteSpace(selected) || String.Equals((value ?? "").Trim(), selected.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryDate(string value, out DateTime? result)
        {
            result = null;
            if (String.IsNullOrWhiteSpace(value)) return true;
            DateTime parsed;
            if (!DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)) return false;
            result = parsed.Date;
            return true;
        }

        private static DateTime? ParseRowDate(string value)
        {
            DateTime parsed;
            return DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed) ? (DateTime?)parsed : null;
        }

        private static DateTime? ReadDate(BsonDocument doc, params string[] fields)
        {
            foreach (var field in fields)
            {
                var value = doc.GetValue(field, BsonNull.Value);
                if (value.IsValidDateTime) return value.ToUniversalTime().ToLocalTime();
            }
            return null;
        }

        private static string DateText(DateTime? value) { return value.HasValue ? value.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : ""; }
        private static DateTime Bucket(DateTime date, string period)
        {
            if (period == "daily") return date.Date;
            if (period == "weekly") return date.Date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
            if (period == "yearly") return new DateTime(date.Year, 1, 1);
            return new DateTime(date.Year, date.Month, 1);
        }

        private static string RecordKey(BsonDocument doc) { return FirstText(doc, "requestId", "bookingId", "rentalId"); }
        private static IEnumerable<string> IdentityKeys(BsonDocument doc)
        {
            foreach (var key in new[] { "bookingId", "rentalId", "requestId" })
            {
                var value = doc.GetValue(key, BsonNull.Value);
                if (!value.IsBsonNull && !String.IsNullOrWhiteSpace(value.ToString())) yield return value.ToString();
            }
        }
        private static string FirstText(BsonDocument doc, params string[] fields)
        {
            foreach (var field in fields)
            {
                var value = doc.GetValue(field, BsonNull.Value);
                if (!value.IsBsonNull && !String.IsNullOrWhiteSpace(value.ToString())) return value.ToString();
            }
            return "";
        }
        private static string ReadableDetails(BsonDocument doc)
        {
            foreach (var field in new[] { "details", "disputeDetails" })
            {
                var value = doc.GetValue(field, BsonNull.Value);
                if (value.IsBsonNull) continue;
                if (value.IsString) return value.AsString;
                if (value.IsBsonDocument)
                    return String.Join(" · ", value.AsBsonDocument.Elements.Select(element =>
                        Regex.Replace(element.Name, "([a-z0-9])([A-Z])", "$1 $2").Replace('_', ' ').Trim()
                        + ": " + FormatDetailValue(element.Value)));
                if (!String.IsNullOrWhiteSpace(value.ToString())) return FormatDetailValue(value);
            }
            return "—";
        }
        private static string FormatDetailValue(BsonValue value)
        {
            if (value == null || value.IsBsonNull) return "—";
            if (value.IsString) return value.AsString;
            if (value.IsObjectId) return value.AsObjectId.ToString();
            if (value.IsBsonDocument)
                return String.Join(", ", value.AsBsonDocument.Elements.Select(element =>
                    Regex.Replace(element.Name, "([a-z0-9])([A-Z])", "$1 $2").Replace('_', ' ').Trim()
                    + ": " + FormatDetailValue(element.Value)));
            if (value.IsBsonArray) return String.Join(", ", value.AsBsonArray.Select(FormatDetailValue));
            return value.ToString();
        }
        private static string IdText(BsonDocument doc, params string[] fields) { return FirstText(doc, fields); }
        private static string Status(BsonDocument doc) { return FirstText(doc, "status").Trim().ToUpperInvariant(); }
        private static bool StatusIs(string value, string expected) { return String.Equals(value, expected, StringComparison.OrdinalIgnoreCase); }
        private static ObjectId? TryObjectId(string value)
        {
            ObjectId id;
            return ObjectId.TryParse(value, out id) ? (ObjectId?)id : null;
        }
        private static double Number(BsonDocument doc, string field, double fallback = 0)
        {
            var value = doc.GetValue(field, BsonNull.Value);
            return value.IsNumeric ? value.ToDouble() : fallback;
        }
    }
}

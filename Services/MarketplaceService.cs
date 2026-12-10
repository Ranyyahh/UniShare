using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Models;

namespace UniShare.Services
{
    public static class MarketplaceService
    {
        public static bool IsOwnerActive(ObjectId ownerId)
        {
            if (ownerId == ObjectId.Empty) return false;
            if (AdminAccountabilityService.IsUserRestricted(ownerId)) return false;
            var owner = MongoDatabase.Users.Find(x => x.UserId == ownerId).FirstOrDefault();
            return owner != null && string.Equals((owner.Status ?? "").Trim(), "ACTIVE", StringComparison.OrdinalIgnoreCase);
        }

        public static List<ItemDocument> GetApprovedItems()
        {
            AdminAccountabilityService.ExpireOverdueRestrictions();
            var items = MongoDatabase.Items.Find(x => x.ApprovalStatus == "APPROVED" &&
                    (x.AvailabilityStatus == "AVAILABLE" || x.AvailabilityStatus == "RENTED"))
                .SortByDescending(x => x.CreatedAt).ToList();
            if (items.Count == 0) return items;

            var ownerIds = items.Select(x => x.OwnerId).Distinct().ToList();
            var activeOwnerIds = new HashSet<ObjectId>(
                MongoDatabase.Users.Find(
                    Builders<UserDocument>.Filter.In(x => x.UserId, ownerIds) &
                    Builders<UserDocument>.Filter.Regex(x => x.Status, new BsonRegularExpression("^ACTIVE$", "i")))
                .Project(x => x.UserId)
                .ToList());

            return items.Where(x => activeOwnerIds.Contains(x.OwnerId)).ToList();
        }

        public static ItemDocument GetItem(string id)
        {
            ObjectId objectId;
            if (!ObjectId.TryParse(id, out objectId)) return null;
            var item = MongoDatabase.Items.Find(x => x.ItemId == objectId && x.ApprovalStatus == "APPROVED" &&
                (x.AvailabilityStatus == "AVAILABLE" || x.AvailabilityStatus == "RENTED")).FirstOrDefault();
            return item != null && IsOwnerActive(item.OwnerId) ? item : null;
        }

        public static ItemDocument GetApprovedItemForDetails(string id)
        {
            ObjectId objectId;
            if (!ObjectId.TryParse(id, out objectId)) return null;
            var item = MongoDatabase.Items.Find(x => x.ItemId == objectId && x.ApprovalStatus == "APPROVED").FirstOrDefault();
            return item != null && IsOwnerActive(item.OwnerId) ? item : null;
        }

        public static List<ListingItemViewModel> GetOwnerListings(ObjectId ownerId)
        {
            var rawItems = MongoDatabase.Items.Database.GetCollection<BsonDocument>("items");
            var ownerString = ownerId.ToString();
            var ownerFilter = Builders<BsonDocument>.Filter.Eq("ownerId", ownerId) |
                              Builders<BsonDocument>.Filter.Eq("ownerId", ownerString);
            var documents = rawItems.Find(ownerFilter).ToList();
            var ids = new List<ObjectId>();
            foreach (var document in documents)
            {
                var idValue = document.GetValue("itemId", BsonNull.Value);
                if (!idValue.IsObjectId) continue;
                var storedOwner = document.GetValue("ownerId", BsonNull.Value);
                if (storedOwner.IsString && string.Equals(storedOwner.AsString, ownerString, StringComparison.OrdinalIgnoreCase))
                {
                    // Normalize direct Mongo inserts that stored ObjectId as text so the
                    // rest of the typed item operations (edit/delete/booking) can match it.
                    rawItems.UpdateOne(Builders<BsonDocument>.Filter.Eq("itemId", idValue) & Builders<BsonDocument>.Filter.Eq("ownerId", storedOwner),
                        Builders<BsonDocument>.Update.Set("ownerId", ownerId));
                }
                ids.Add(idValue.AsObjectId);
            }
            if (ids.Count == 0) return new List<ListingItemViewModel>();
            var items = MongoDatabase.Items.Find(x => ids.Contains(x.ItemId)).SortByDescending(x => x.CreatedAt).ToList();
            foreach (var item in items) RepairStaleRentedStatus(item);
            return items.Select(ToListing).ToList();
        }

        public static ItemDocument GetOwnerItem(ObjectId ownerId, string id)
        {
            ObjectId objectId;
            if (!ObjectId.TryParse(id, out objectId)) return null;
            var rawItems = MongoDatabase.Items.Database.GetCollection<BsonDocument>("items");
            var raw = rawItems.Find(Builders<BsonDocument>.Filter.Eq("itemId", objectId)).FirstOrDefault();
            if (raw == null) return null;
            var storedOwner = raw.GetValue("ownerId", BsonNull.Value);
            if (storedOwner.IsString)
            {
                ObjectId parsedOwnerId;
                if (!ObjectId.TryParse(storedOwner.AsString, out parsedOwnerId) || parsedOwnerId != ownerId) return null;
                rawItems.UpdateOne(Builders<BsonDocument>.Filter.Eq("itemId", objectId) & Builders<BsonDocument>.Filter.Eq("ownerId", storedOwner),
                    Builders<BsonDocument>.Update.Set("ownerId", ownerId));
            }
            else if (!storedOwner.IsObjectId || storedOwner.AsObjectId != ownerId) return null;
            var item = MongoDatabase.Items.Find(x => x.ItemId == objectId && x.OwnerId == ownerId).FirstOrDefault();
            if (item != null) RepairStaleRentedStatus(item);
            return item;
        }

        private static void RepairStaleRentedStatus(ItemDocument item)
        {
            if (item == null || !string.Equals(item.AvailabilityStatus, "RENTED", StringComparison.OrdinalIgnoreCase)) return;
            var activeStatuses = new[] { "PENDING", "REQUESTED", "ACCEPTED", "APPROVED", "ACTIVE", "ONGOING", "OVERDUE", "RETURN_REQUESTED", "RETURN PENDING", "DISPUTED" };
            var activeFilter = Builders<BsonDocument>.Filter.Eq("itemId", item.ItemId) &
                               Builders<BsonDocument>.Filter.In("status", activeStatuses);
            var hasBlockingBooking = MongoDatabase.Bookings.Find(activeFilter).Limit(1).Any() ||
                                     MongoDatabase.Rentals.Find(activeFilter).Limit(1).Any();
            if (hasBlockingBooking) return;
            var previousStatus = item.AvailabilityStatus;
            MongoDatabase.Items.UpdateOne(x => x.ItemId == item.ItemId && x.OwnerId == item.OwnerId && x.AvailabilityStatus == previousStatus,
                Builders<ItemDocument>.Update.Set(x => x.AvailabilityStatus, "AVAILABLE").Set(x => x.UpdatedAt, DateTime.UtcNow));
            item.AvailabilityStatus = "AVAILABLE";
        }

        public static Tuple<double?, int> GetOwnerRatingSummary(ObjectId ownerId)
        {
            var revieweeFilter = Builders<BsonDocument>.Filter.Eq("reviewedUserId", ownerId) |
                                 Builders<BsonDocument>.Filter.Eq("revieweeId", ownerId);
            var roleFilter = Builders<BsonDocument>.Filter.Eq("reviewerRole", "BORROWER") |
                             Builders<BsonDocument>.Filter.Exists("reviewerRole", false);
            var visibleFilter = Builders<BsonDocument>.Filter.Ne("isHidden", true);
            var documents = MongoDatabase.Ratings.Find(revieweeFilter & roleFilter & visibleFilter).ToList();
            var values = documents.Select(x => x.GetValue("rating", BsonNull.Value))
                .Where(x => x.IsNumeric).Select(x => x.ToDouble()).ToList();
            return Tuple.Create(values.Count == 0 ? (double?)null : values.Average(), values.Count);
        }

        public static Tuple<double?, int> GetBorrowerRatingSummary(ObjectId borrowerId)
        {
            if (borrowerId == ObjectId.Empty) return Tuple.Create((double?)null, 0);
            var revieweeFilter = Builders<BsonDocument>.Filter.Eq("reviewedUserId", borrowerId) |
                                 Builders<BsonDocument>.Filter.Eq("revieweeId", borrowerId);
            var roleFilter = Builders<BsonDocument>.Filter.Eq("reviewerRole", "LENDER");
            var visibleFilter = Builders<BsonDocument>.Filter.Ne("isHidden", true);
            var documents = MongoDatabase.Ratings.Find(revieweeFilter & roleFilter & visibleFilter).ToList();
            var values = documents.Select(x => x.GetValue("rating", x.GetValue("borrowerRating", BsonNull.Value)))
                .Where(x => x.IsNumeric).Select(x => x.ToDouble()).ToList();
            return Tuple.Create(values.Count == 0 ? (double?)null : values.Average(), values.Count);
        }

        public static int GetCompletedRentalCount(ObjectId ownerId)
        {
            var filter = Builders<BsonDocument>.Filter.Eq("ownerId", ownerId) &
                Builders<BsonDocument>.Filter.In("status", new[] { "COMPLETED", "COMPLETE" });
            return (int)MongoDatabase.Rentals.CountDocuments(filter);
        }

        public static ListingItemViewModel ToListing(ItemDocument item)
        {
            var details = item.RentalDetails ?? new ItemRentalDetailsDocument();
            var location = item.Location ?? new ItemLocationDocument();
            var unitHours = details.PricingUnitHours;
            if (unitHours == 0 || (unitHours < 0 && unitHours != -3)) unitHours = 24;
            var unitSpan = unitHours == -3 ? (3d / 60d) : unitHours;
            var price = details.HourlyRate > 0
                ? (decimal)(details.HourlyRate * unitSpan)
                : (decimal)(details.PricePerDay > 0 ? details.PricePerDay : details.DailyRate);
            var category = ItemCategoryCatalog.Normalize(item.Category);
            var categoryId = CategoryId(category);
            var status = string.Equals(item.AvailabilityStatus, "RENTED", StringComparison.OrdinalIgnoreCase)
                ? ListingStatus.Rented
                : string.Equals(item.AvailabilityStatus, "PAUSED", StringComparison.OrdinalIgnoreCase)
                    ? ListingStatus.Paused
                    : string.Equals(item.AvailabilityStatus, "DAMAGED", StringComparison.OrdinalIgnoreCase)
                        ? ListingStatus.Damaged : ListingStatus.Available;

            var imageUrls = GetListingImageUrls(item);
            return new ListingItemViewModel
            {
                Id = item.ItemId.ToString(),
                Title = item.Name,
                CategoryLabel = category,
                CategoryBadge = CategoryBadge(category),
                CategoryId = categoryId,
                ImageUrl = imageUrls.FirstOrDefault(),
                ImageUrls = imageUrls,
                Condition = NormalizeCondition(item.Condition),
                Price = price,
                PerHours = unitHours,
                PriceNote = details.EnableFullDayBundle ? "₱" + (decimal)details.DailyRate + " whole day" : "Daily rate ₱" + (decimal)details.PricePerDay,
                Location = FormatLocation(location),
                Status = status,
                EarliestHandoverTime = item.EarliestHandoverTime,
                LatestReturnTime = item.LatestReturnTime,
                Description = item.Description,
                EnableFullDayBundle = details.EnableFullDayBundle,
                AvailableDays = item.AvailableDays ?? new List<string>(),
                ReplacementValue = details.ReplacementValue,
                Accessories = item.Accessories,
                ApprovalStatus = string.IsNullOrWhiteSpace(item.ApprovalStatus) ? "PENDING" : item.ApprovalStatus,
                RejectionReason = item.ApprovalRejectionReason,
                CreatedAt = item.CreatedAt
            };
        }

        public static ItemDetailsViewModel ToDetails(ItemDocument item, UserDocument owner)
        {
            var details = item.RentalDetails ?? new ItemRentalDetailsDocument();
            var location = item.Location ?? new ItemLocationDocument();
            var rate = (decimal)RentalPricing.GetHourlyRate(details);
            var is24HourOnly = details.Is24HourOnly ||
                string.Equals(details.RentalDurationMode, "24_HOURS", StringComparison.OrdinalIgnoreCase) ||
                details.PricingUnitHours == 24;
            var ownerName = owner == null ? null : (owner.FirstName + " " + owner.LastName).Trim();
            var images = GetListingImageUrls(item);
            var rating = GetOwnerRatingSummary(item.OwnerId);
            var ownerLocation = owner != null && !string.IsNullOrWhiteSpace(owner.Campus) ? owner.Campus : location.Campus;

            return new ItemDetailsViewModel
            {
                ItemId = item.ItemId.ToString(),
                OwnerId = item.OwnerId.ToString(),
                ItemCode = "QCU-" + item.ItemId.ToString().Substring(18).ToUpperInvariant(),
                Name = item.Name,
                Title = item.Name,
                Category = ItemCategoryCatalog.Normalize(item.Category),
                CategoryLabel = ItemCategoryCatalog.Normalize(item.Category),
                Subcategory = item.Category,
                Condition = NormalizeCondition(item.Condition),
                Campus = location.Campus,
                Description = item.Description,
                HourlyRate = rate,
                DailyRate = (decimal)(details.DailyRate > 0 ? details.DailyRate : details.PricePerDay),
                PricingUnitHours = details.PricingUnitHours,
                Is24HourOnly = is24HourOnly,
                RentalDurationMode = is24HourOnly ? "24_HOURS" : "HOURLY",
                IsAvailable = string.Equals(item.AvailabilityStatus, "AVAILABLE", StringComparison.OrdinalIgnoreCase),
                ListedText = item.CreatedAt == default(DateTime) ? null : item.CreatedAt.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.InvariantCulture),
                AvailableHours = FormatHandoverWindow(item.EarliestHandoverTime, item.LatestReturnTime),
                HandoverZones = FormatLocation(location),
                ConditionNotes = null,
                ReplacementValue = (decimal)details.ReplacementValue,
                Accessories = item.Accessories,
                Gallery = images.Select((image, index) => new GalleryImageViewModel
                {
                    ImageUrl = image, Label = index == 0 ? "Cover" : "Photo " + (index + 1)
                }).ToList(),
                Rating = rating.Item1,
                ReviewCount = rating.Item2,
                AvailableDays = item.AvailableDays ?? new List<string>(),
                Lender = new LenderViewModel
                {
                    Name = ownerName,
                    Initials = Initials(ownerName),
                    College = ownerLocation,
                    Program = owner != null ? string.Join(" ", new[] { owner.Program, owner.YearLevel }.Where(x => !string.IsNullOrWhiteSpace(x))) : null,
                    ProgramCode = owner != null ? owner.Program : null,
                    Rating = rating.Item1,
                    ReviewCount = rating.Item2,
                    CompletedRentals = GetCompletedRentalCount(item.OwnerId),
                    IsVerified = owner != null && string.Equals(owner.VerificationStatus, "APPROVED", StringComparison.OrdinalIgnoreCase)
                }
            };
        }

        private static string FormatHandoverWindow(string earliest, string latest)
        {
            var formats = new[] { "HH:mm", "H:mm", "hh:mm tt", "h:mm tt" };
            DateTime start, end;
            var hasStart = DateTime.TryParseExact(earliest ?? "", formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out start);
            var hasEnd = DateTime.TryParseExact(latest ?? "", formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out end);
            if (!hasStart && !hasEnd) return null;
            var startText = hasStart ? start.ToString("h:mm tt", CultureInfo.InvariantCulture) : "";
            var endText = hasEnd ? end.ToString("h:mm tt", CultureInfo.InvariantCulture) : "";
            if (!hasStart) return "Until " + endText;
            if (!hasEnd) return "From " + startText;
            return startText + " – " + endText;
        }

        public static List<string> GetListingImageUrls(ItemDocument item)
        {
            if (item == null) return new List<string>();
            var storedValues = new List<string>();
            if (item.Photos != null) storedValues.AddRange(item.Photos);
            if (item.ImagePaths != null) storedValues.AddRange(item.ImagePaths);
            storedValues.Add(item.LegacyImagePath);
            storedValues.Add(item.PhotoUrl);
            storedValues.Add(item.ImageUrl);
            storedValues.Add(item.ImagePathsJson);

            var imageUrls = storedValues.Where(x => !string.IsNullOrWhiteSpace(x))
                .SelectMany(ParseImagePathList)
                .Select(ResolveImageUrl)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            if (imageUrls.Count == 0 && item.ItemId != ObjectId.Empty)
                imageUrls = GetChildItemImageUrls(item.ItemId);
            return imageUrls;
        }

        private static List<string> GetChildItemImageUrls(ObjectId itemId)
        {
            try
            {
                var id = itemId.ToString();
                var filter = Builders<BsonDocument>.Filter.Or(
                    Builders<BsonDocument>.Filter.Eq("itemId", itemId),
                    Builders<BsonDocument>.Filter.Eq("itemId", id),
                    Builders<BsonDocument>.Filter.Eq("listingId", itemId),
                    Builders<BsonDocument>.Filter.Eq("listingId", id));
                var records = MongoDatabase.ItemImages.Find(filter).ToList();
                var values = new List<string>();
                foreach (var record in records)
                {
                    foreach (var field in new[] { "photos", "images", "imagePath", "imageUrl", "photoUrl", "url", "path", "filePath", "filename" })
                    {
                        BsonValue value;
                        if (record.TryGetValue(field, out value)) values.AddRange(ParseImagePathList(value));
                    }
                }
                return values.Select(ResolveImageUrl).Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (MongoException)
            {
                return new List<string>();
            }
        }

        private static IEnumerable<string> ParseImagePathList(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return Enumerable.Empty<string>();
            var raw = value.Trim();
            if (raw.StartsWith("[", StringComparison.Ordinal))
            {
                try
                {
                    var array = MongoDB.Bson.Serialization.BsonSerializer.Deserialize<BsonArray>(raw);
                    return array.SelectMany(ParseImagePathList);
                }
                catch (FormatException) { }
            }
            return raw.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim().Trim('"', '\''))
                .Where(x => !string.IsNullOrWhiteSpace(x));
        }

        private static IEnumerable<string> ParseImagePathList(BsonValue value)
        {
            if (value == null || value.IsBsonNull) return Enumerable.Empty<string>();
            if (value.IsBsonArray) return value.AsBsonArray.SelectMany(ParseImagePathList);
            if (value.IsBsonDocument)
            {
                return new[] { "url", "imageUrl", "photoUrl", "imagePath", "path", "filePath", "filename" }
                    .Where(value.AsBsonDocument.Contains)
                    .SelectMany(key => ParseImagePathList(value.AsBsonDocument[key]));
            }
            return value.IsString ? ParseImagePathList(value.AsString) : Enumerable.Empty<string>();
        }

        public static string ToImageUrl(string photo)
        {
            return ResolveImageUrl(photo);
        }

        private static string ResolveImageUrl(string photo)
        {
            if (string.IsNullOrWhiteSpace(photo)) return null;
            var value = photo.Trim();
            if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return value;

            value = value.Replace('\\', '/');
            if (value.StartsWith("~/", StringComparison.Ordinal)) value = value.Substring(2);
            if (value.StartsWith("/", StringComparison.Ordinal)) value = value.Substring(1);
            if (value.StartsWith("wwwroot/", StringComparison.OrdinalIgnoreCase)) value = value.Substring("wwwroot/".Length);
            else
            {
                var webRootIndex = value.IndexOf("wwwroot/", StringComparison.OrdinalIgnoreCase);
                if (webRootIndex >= 0) value = value.Substring(webRootIndex + "wwwroot/".Length);
                else if (value.Length > 2 && value[1] == ':')
                {
                    var uploadsIndex = value.IndexOf("uploads/", StringComparison.OrdinalIgnoreCase);
                    if (uploadsIndex >= 0) value = value.Substring(uploadsIndex);
                }
            }
            if (value.Length == 0) return null;
            if (!value.Contains("/")) value = "Uploads/" + value;
            var normalized = "/" + value.TrimStart('/');

            var context = HttpContext.Current;
            if (context != null)
            {
                var physical = TryMapPath(context, normalized);
                if (physical != null && System.IO.File.Exists(physical)) return normalized;

                var uploadFallback = "/Uploads/" + System.IO.Path.GetFileName(value);
                physical = TryMapPath(context, uploadFallback);
                if (physical != null && System.IO.File.Exists(physical)) return uploadFallback;
                return null;
            }

            return VirtualPathUtility.ToAbsolute("~" + normalized);
        }

        private static string TryMapPath(HttpContext context, string virtualPath)
        {
            try { return context.Server.MapPath("~" + virtualPath); }
            catch (HttpException) { return null; }
            catch (ArgumentException) { return null; }
        }

        public static string FormatLocation(ItemLocationDocument location)
        {
            if (location == null) return null;
            if (!string.IsNullOrWhiteSpace(location.HandoverLocation)) return location.HandoverLocation;
            return string.Join(", ", new[] { location.Building, location.Room, location.Campus }.Where(x => !string.IsNullOrWhiteSpace(x)));
        }

        private static DateTime? ReadDate(BsonDocument document, string field)
        {
            BsonValue value;
            if (!document.TryGetValue(field, out value) || value == BsonNull.Value) return null;
            if (value.IsValidDateTime) return value.ToUniversalTime();
            DateTime parsed;
            return DateTime.TryParse(value.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out parsed)
                ? parsed.ToUniversalTime() : (DateTime?)null;
        }

        private static string NormalizeCondition(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "Not specified";
            var normalized = value.Replace('_', ' ').ToLowerInvariant();
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(normalized);
        }

        private static string Initials(string name)
        {
            var parts = (name ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Concat(parts.Take(2).Select(p => char.ToUpperInvariant(p[0])));
        }

        private static int CategoryId(string category)
        {
            if (category.IndexOf("accessor", StringComparison.OrdinalIgnoreCase) >= 0) return 7;
            if (category.IndexOf("camera", StringComparison.OrdinalIgnoreCase) >= 0) return 2;
            if (category.IndexOf("book", StringComparison.OrdinalIgnoreCase) >= 0) return 3;
            if (category.IndexOf("draft", StringComparison.OrdinalIgnoreCase) >= 0 || category.IndexOf("school supplies", StringComparison.OrdinalIgnoreCase) >= 0) return 4;
            if (category.IndexOf("sport", StringComparison.OrdinalIgnoreCase) >= 0) return 5;
            if (category.IndexOf("electronic", StringComparison.OrdinalIgnoreCase) >= 0 || category.IndexOf("camera", StringComparison.OrdinalIgnoreCase) >= 0) return 1;
            return 6;
        }

        private static string CategoryBadge(string category)
        {
            switch (CategoryId(category))
            {
                case 1: return "Gadgets";
                case 2: return "Cameras";
                case 3: return "Books";
                case 4: return "School Supplies";
                case 5: return "Sports";
                case 7: return "Accessories";
                default: return "Other";
            }
        }
    }
}

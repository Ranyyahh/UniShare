using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Models;

namespace UniShare.Services
{
    public static class NotificationService
    {
        private const string PersistentKeyPrefix = "notif:";

        private static readonly Lazy<bool> IndexesReady = new Lazy<bool>(() =>
        {
            try
            {
                MongoDatabase.EnsureIndex(MongoDatabase.Notifications, new CreateIndexModel<BsonDocument>(
                    Builders<BsonDocument>.IndexKeys.Ascending("userId").Descending("createdAt"),
                    new CreateIndexOptions { Name = "userId_createdAt_idx" }));
                MongoDatabase.EnsureIndex(MongoDatabase.Notifications, new CreateIndexModel<BsonDocument>(
                    Builders<BsonDocument>.IndexKeys.Ascending("userId").Ascending("dedupeKey"),
                    new CreateIndexOptions { Name = "userId_dedupeKey_idx" }));
                MongoDatabase.EnsureIndex(MongoDatabase.NotificationReads, new CreateIndexModel<BsonDocument>(
                    Builders<BsonDocument>.IndexKeys.Ascending("userId").Ascending("eventKey"),
                    new CreateIndexOptions { Unique = true, Name = "userEventRead" }));
            }
            catch (MongoException) { }
            return true;
        });

        public static void Create(ObjectId userId, string type, string title, string message, string linkUrl = null, string dedupeKey = null)
        {
            if (userId == ObjectId.Empty || string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(message)) return;
            try
            {
                var ready = IndexesReady.Value;
                var normalizedType = string.IsNullOrWhiteSpace(type) ? "INFO" : type.Trim().ToUpperInvariant();
                var normalizedLink = string.IsNullOrWhiteSpace(linkUrl) ? "/Notifications" : linkUrl.Trim();
                var now = DateTime.UtcNow;

                if (!string.IsNullOrWhiteSpace(dedupeKey))
                {
                    var key = dedupeKey.Trim();
                    var existing = MongoDatabase.Notifications.Find(
                        (Builders<BsonDocument>.Filter.Eq("userId", userId) | Builders<BsonDocument>.Filter.Eq("userId", userId.ToString())) &
                        Builders<BsonDocument>.Filter.Eq("dedupeKey", key)).Limit(1).Any();
                    if (existing) return;
                }

                var doc = new BsonDocument
                {
                    { "notificationId", ObjectId.GenerateNewId() },
                    { "userId", userId },
                    { "type", normalizedType },
                    { "title", title.Trim() },
                    { "message", message.Trim() },
                    { "linkUrl", normalizedLink },
                    { "isRead", false },
                    { "createdAt", now }
                };
                if (!string.IsNullOrWhiteSpace(dedupeKey))
                {
                    doc.Add("dedupeKey", dedupeKey.Trim());
                }

                MongoDatabase.Notifications.InsertOne(doc);
            }
            catch (MongoException)
            {
                // Do not fail primary business operations if notification persistence encounters a transient error.
            }
        }

        public static List<NotificationItem> GetForUser(ObjectId userId)
        {
            var entries = new List<SortableNotification>();

            // 1. Persistent notifications from MongoDatabase.Notifications
            var userFilter = Builders<BsonDocument>.Filter.Eq("userId", userId) |
                             Builders<BsonDocument>.Filter.Eq("userId", userId.ToString());
            var persistentDocs = MongoDatabase.Notifications.Find(userFilter).SortByDescending(x => x["createdAt"]).Limit(50).ToList();
            foreach (var doc in persistentDocs)
            {
                var idValue = doc.GetValue("notificationId", BsonNull.Value);
                if (idValue == null || idValue.IsBsonNull) continue;
                var created = ReadDate(doc, "createdAt") ?? DateTime.UtcNow;
                var link = doc.GetValue("linkUrl", "/Notifications").ToString();
                entries.Add(new SortableNotification
                {
                    CreatedAt = created,
                    Type = doc.GetValue("type", "INFO").ToString(),
                    EventKey = PersistentKeyPrefix + idValue.ToString(),
                    Title = doc.GetValue("title", "UniShare Notification").ToString(),
                    Body = doc.GetValue("message", "").ToString(),
                    Unread = !doc.GetValue("isRead", false).ToBoolean(),
                    LinkUrl = string.IsNullOrWhiteSpace(link) ? "/Notifications" : link
                });
            }

            // 2. Booking lifecycle updates synthesized from MongoDatabase.Bookings
            var bookingFilter = Builders<BsonDocument>.Filter.Eq("borrowerId", userId) |
                                Builders<BsonDocument>.Filter.Eq("ownerId", userId) |
                                Builders<BsonDocument>.Filter.Eq("borrowerId", userId.ToString()) |
                                Builders<BsonDocument>.Filter.Eq("ownerId", userId.ToString());
            var bookings = MongoDatabase.Bookings.Find(bookingFilter).SortByDescending(x => x["createdAt"]).Limit(40).ToList();
            var keys = bookings.Select(x => EventKey(x)).ToList();
            var readKeys = keys.Count == 0
                ? new HashSet<string>()
                : new HashSet<string>(MongoDatabase.NotificationReads
                    .Find((Builders<BsonDocument>.Filter.Eq("userId", userId) | Builders<BsonDocument>.Filter.Eq("userId", userId.ToString())) & Builders<BsonDocument>.Filter.In("eventKey", keys))
                    .ToList()
                    .Where(x => x.GetValue("isRead", false).ToBoolean())
                    .Select(x => x.GetValue("eventKey", "").ToString()));

            for (var i = 0; i < bookings.Count; i++)
            {
                var booking = bookings[i];
                var owner = booking.GetValue("ownerId", BsonNull.Value).ToString() == userId.ToString();
                var itemName = ResolveItemName(booking);
                var status = booking.GetValue("status", "PENDING").ToString().Trim().ToUpperInvariant();
                var created = ReadDate(booking, "updatedAt") ?? ReadDate(booking, "createdAt") ?? DateTime.UtcNow;
                string title, body;
                switch (status)
                {
                    case "PENDING":
                    case "REQUESTED":
                        title = owner ? "New rental request" : "Rental request submitted";
                        body = owner
                            ? BorrowerName(booking) + " requested to rent " + itemName + "."
                            : "Your request to rent " + itemName + " is awaiting the owner.";
                        break;
                    case "ACCEPTED":
                    case "APPROVED":
                        title = "Rental request accepted";
                        body = "The request for " + itemName + " was accepted.";
                        break;
                    case "DECLINED":
                    case "REJECTED":
                        title = "Rental request declined";
                        body = "The request for " + itemName + " was declined.";
                        break;
                    case "ONGOING":
                    case "ACTIVE":
                        title = "Rental started";
                        body = "The rental for " + itemName + " is now active.";
                        break;
                    case "OVERDUE":
                        title = "Rental overdue";
                        body = owner
                            ? "The rental for " + itemName + " is past its scheduled return time."
                            : "Your rental for " + itemName + " is overdue. Please request a return promptly.";
                        break;
                    case "RETURN_REQUESTED":
                    case "RETURN PENDING":
                        title = "Return requested";
                        body = "A return was requested for " + itemName + ".";
                        break;
                    case "COMPLETED":
                    case "COMPLETE":
                    case "RETURNED":
                        title = "Rental completed";
                        body = "The rental for " + itemName + " has been completed.";
                        break;
                    case "DISPUTED":
                        title = "Rental issue reported";
                        body = "A reported issue needs attention for " + itemName + ".";
                        break;
                    case "CANCELLED":
                    case "CANCELED":
                    case "EXPIRED":
                        title = "Rental request updated";
                        body = "The request for " + itemName + " is " + status.ToLowerInvariant() + ".";
                        break;
                    default:
                        title = "Rental update";
                        body = "There is an update for " + itemName + ".";
                        break;
                }

                entries.Add(new SortableNotification
                {
                    CreatedAt = created,
                    Type = "BOOKING_" + status.Replace(' ', '_'),
                    EventKey = keys[i],
                    Title = title,
                    Body = body,
                    Unread = !readKeys.Contains(keys[i]),
                    LinkUrl = owner ? "/MyRentals/Index" : "/BorrowedItems/Index"
                });
            }

            return entries
                .OrderByDescending(x => x.CreatedAt)
                .Take(60)
                .Select((entry, index) => new NotificationItem
                {
                    Id = index + 1,
                    Type = entry.Type,
                    EventKey = entry.EventKey,
                    Title = entry.Title,
                    Body = entry.Body,
                    Time = entry.CreatedAt.ToLocalTime().ToString("MMM d, h:mm tt", CultureInfo.InvariantCulture),
                    Unread = entry.Unread,
                    LinkUrl = entry.LinkUrl
                })
                .ToList();
        }

        public static void MarkAllRead(ObjectId userId)
        {
            var now = DateTime.UtcNow;
            var persistentFilter = (Builders<BsonDocument>.Filter.Eq("userId", userId) |
                                    Builders<BsonDocument>.Filter.Eq("userId", userId.ToString())) &
                                   Builders<BsonDocument>.Filter.Ne("isRead", true);
            MongoDatabase.Notifications.UpdateMany(
                persistentFilter,
                Builders<BsonDocument>.Update.Set("isRead", true).Set("readAt", now));

            foreach (var item in GetForUser(userId))
            {
                if (IsPersistentKey(item.EventKey)) continue;
                var filter = Builders<BsonDocument>.Filter.Eq("userId", userId) &
                             Builders<BsonDocument>.Filter.Eq("eventKey", item.EventKey);
                MongoDatabase.NotificationReads.UpdateOne(
                    filter,
                    Builders<BsonDocument>.Update.SetOnInsert("userId", userId).SetOnInsert("eventKey", item.EventKey)
                        .Set("isRead", true).Set("readAt", now),
                    new UpdateOptions { IsUpsert = true });
            }
        }

        public static bool MarkRead(ObjectId userId, string eventKey)
        {
            return SetRead(userId, eventKey, true);
        }

        public static bool SetRead(ObjectId userId, string eventKey, bool isRead)
        {
            if (string.IsNullOrWhiteSpace(eventKey)) return false;

            ObjectId notificationId;
            if (TryParsePersistentId(eventKey, out notificationId))
            {
                var persistentFilter = Builders<BsonDocument>.Filter.Eq("notificationId", notificationId) &
                                       (Builders<BsonDocument>.Filter.Eq("userId", userId) |
                                        Builders<BsonDocument>.Filter.Eq("userId", userId.ToString()));
                var persistentUpdate = Builders<BsonDocument>.Update
                    .Set("isRead", isRead)
                    .Set("readAt", isRead ? (BsonValue)DateTime.UtcNow : BsonNull.Value);
                var persistentResult = MongoDatabase.Notifications.UpdateOne(persistentFilter, persistentUpdate);
                return persistentResult.MatchedCount > 0;
            }

            if (!GetForUser(userId).Any(x => string.Equals(x.EventKey, eventKey, StringComparison.Ordinal))) return false;
            var filter = Builders<BsonDocument>.Filter.Eq("userId", userId) &
                         Builders<BsonDocument>.Filter.Eq("eventKey", eventKey);
            var update = Builders<BsonDocument>.Update
                .SetOnInsert("userId", userId)
                .SetOnInsert("eventKey", eventKey)
                .Set("isRead", isRead)
                .Set("readAt", isRead ? (BsonValue)DateTime.UtcNow : BsonNull.Value);
            var result = MongoDatabase.NotificationReads.UpdateOne(filter, update, new UpdateOptions { IsUpsert = true });
            return result.MatchedCount > 0 || result.UpsertedId != null;
        }

        private static bool IsPersistentKey(string eventKey)
        {
            return !string.IsNullOrWhiteSpace(eventKey) &&
                   eventKey.StartsWith(PersistentKeyPrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryParsePersistentId(string eventKey, out ObjectId notificationId)
        {
            notificationId = ObjectId.Empty;
            if (IsPersistentKey(eventKey))
            {
                return ObjectId.TryParse(eventKey.Substring(PersistentKeyPrefix.Length).Trim(), out notificationId);
            }
            return ObjectId.TryParse(eventKey.Trim(), out notificationId);
        }

        private static string EventKey(BsonDocument booking)
        {
            return booking.GetValue("bookingId", ObjectId.Empty).ToString() + ":" +
                   booking.GetValue("status", "PENDING").ToString().Trim().ToUpperInvariant() + ":" +
                   (ReadDate(booking, "updatedAt") ?? ReadDate(booking, "createdAt") ?? DateTime.MinValue).Ticks;
        }

        private static DateTime? ReadDate(BsonDocument document, string key)
        {
            var value = document.GetValue(key, BsonNull.Value);
            return value.IsValidDateTime ? (DateTime?)value.ToUniversalTime() : null;
        }

        private static string ResolveItemName(BsonDocument booking)
        {
            var id = booking.GetValue("itemId", BsonNull.Value);
            if (id.IsObjectId)
            {
                var item = MongoDatabase.Items.Find(x => x.ItemId == id.AsObjectId).FirstOrDefault();
                if (item != null && !string.IsNullOrWhiteSpace(item.Name)) return item.Name;
            }
            return booking.GetValue("itemName", "the item").ToString();
        }

        private static string BorrowerName(BsonDocument booking)
        {
            var id = booking.GetValue("borrowerId", BsonNull.Value);
            ObjectId borrowerId;
            if (id.IsObjectId) borrowerId = id.AsObjectId;
            else if (!ObjectId.TryParse(id.ToString(), out borrowerId)) return "A student";
            var user = MongoDatabase.Users.Find(x => x.UserId == borrowerId).FirstOrDefault();
            return user == null ? "A student" : (user.FirstName + " " + user.LastName).Trim();
        }

        private sealed class SortableNotification
        {
            public DateTime CreatedAt { get; set; }
            public string Type { get; set; }
            public string EventKey { get; set; }
            public string Title { get; set; }
            public string Body { get; set; }
            public bool Unread { get; set; }
            public string LinkUrl { get; set; }
        }
    }
}

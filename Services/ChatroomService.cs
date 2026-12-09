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
    public static class ChatroomService
    {
        private static readonly Lazy<bool> IndexesReady = new Lazy<bool>(() =>
        {
            // Create the new unique index, including bookingId.
            MongoDatabase.Conversations.Indexes.CreateOne(new CreateIndexModel<BsonDocument>(
                Builders<BsonDocument>.IndexKeys
                    .Ascending("itemId")
                    .Ascending("participantA")
                    .Ascending("participantB")
                    .Ascending("bookingId"),
                new CreateIndexOptions
                {
                    Unique = true,
                    Name = "item_participants_booking_unique"
                }));

            // Remove the old index after the new one exists.
            var conversationIndexes = MongoDatabase.Conversations.Indexes.List().ToList();

            if (conversationIndexes.Any(x =>
                x.GetValue("name", "").AsString == "item_participants_unique"))
            {
                MongoDatabase.Conversations.Indexes.DropOne("item_participants_unique");
            }

            // Message indexes remain unchanged.
            MongoDatabase.Messages.Indexes.CreateOne(new CreateIndexModel<BsonDocument>(
                Builders<BsonDocument>.IndexKeys.Ascending("conversationId").Ascending("createdAt"),
                new CreateIndexOptions { Name = "conversation_created" }));

            MongoDatabase.Messages.Indexes.CreateOne(new CreateIndexModel<BsonDocument>(
                Builders<BsonDocument>.IndexKeys.Ascending("conversationId").Ascending("readBy"),
                new CreateIndexOptions { Name = "conversation_readby" }));

            return true;
        });

        public static ObjectId? StartOrFind(
            ObjectId currentUserId,
            ObjectId ownerId,
            ObjectId itemId,
            ObjectId? bookingId = null)
        {
            EnsureIndexes();

            if (currentUserId == ownerId) return null;

            var item = MongoDatabase.Items
                .Find(x => x.Id == itemId && x.OwnerId == ownerId)
                .FirstOrDefault();

            if (item == null) return null;

            var participants = new[] { currentUserId, ownerId }
                .OrderBy(x => x.ToString(), StringComparer.Ordinal)
                .ToArray();

            BsonValue bookingValue = bookingId.HasValue
                ? (BsonValue)bookingId.Value
                : BsonNull.Value;

            var filter =
                Builders<BsonDocument>.Filter.Eq("itemId", itemId) &
                Builders<BsonDocument>.Filter.Eq("participantA", participants[0]) &
                Builders<BsonDocument>.Filter.Eq("participantB", participants[1]) &
                Builders<BsonDocument>.Filter.Eq("bookingId", bookingValue);

            var found = MongoDatabase.Conversations.Find(filter).FirstOrDefault();

            if (found != null)
                return found.GetValue("_id").AsObjectId;

            var now = DateTime.UtcNow;

            var conversation = new BsonDocument
            {
                { "_id", ObjectId.GenerateNewId() },
                { "itemId", itemId },
                { "participantA", participants[0] },
                { "participantB", participants[1] },
                { "bookingId", bookingValue },
                { "createdAt", now },
                { "updatedAt", now },
                { "lastMessage", "" },
                { "lastMessageAt", BsonNull.Value },
                { "lastMessageBy", BsonNull.Value }
            };

            try
            {
                MongoDatabase.Conversations.InsertOne(conversation);
                return conversation["_id"].AsObjectId;
            }
            catch (MongoWriteException ex)
                when (ex.WriteError != null &&
                      ex.WriteError.Category == ServerErrorCategory.DuplicateKey)
            {
                found = MongoDatabase.Conversations.Find(filter).FirstOrDefault();

                return found == null
                    ? (ObjectId?)null
                    : found.GetValue("_id").AsObjectId;
            }
        }

        public static ObjectId? EnsureAcceptedBookingConversation(
            ObjectId bookingId,
            ObjectId ownerId,
            ObjectId borrowerId,
            ObjectId itemId,
            string itemName,
            string requestCode)
        {
            var conversationId = StartOrFind(borrowerId, ownerId, itemId, bookingId);
            if (!conversationId.HasValue) return null;

            var hasMessages = MongoDatabase.Messages
                .Find(Builders<BsonDocument>.Filter.Eq("conversationId", conversationId.Value))
                .Limit(1)
                .Any();

            if (!hasMessages)
            {
                var now = DateTime.UtcNow;
                var code = string.IsNullOrWhiteSpace(requestCode)
                    ? "#UNI-" + bookingId.ToString().Substring(Math.Max(0, bookingId.ToString().Length - 6)).ToUpperInvariant()
                    : requestCode.Trim();
                var title = string.IsNullOrWhiteSpace(itemName) ? "your item" : itemName.Trim();
                var starterText = $"Rental request {code} for {title} was accepted. Use this chat to coordinate pickup location and handover time.";

                var message = new BsonDocument
                {
                    { "_id", ObjectId.GenerateNewId() },
                    { "conversationId", conversationId.Value },
                    { "senderId", ownerId },
                    { "text", starterText },
                    { "isSystemStarter", true },
                    { "readBy", new BsonArray { ownerId } },
                    { "createdAt", now }
                };
                MongoDatabase.Messages.InsertOne(message);
                MongoDatabase.Conversations.UpdateOne(
                    Builders<BsonDocument>.Filter.Eq("_id", conversationId.Value),
                    Builders<BsonDocument>.Update
                        .Set("lastMessage", starterText)
                        .Set("lastMessageAt", now)
                        .Set("lastMessageBy", ownerId)
                        .Set("updatedAt", now));
            }

            return conversationId;
        }

        public static string FindConversationIdForBooking(ObjectId userId, ObjectId bookingId)
        {
            EnsureIndexes();
            if (userId == ObjectId.Empty || bookingId == ObjectId.Empty) return "";
            var filter = Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) &
                         (Builders<BsonDocument>.Filter.Eq("participantA", userId) |
                          Builders<BsonDocument>.Filter.Eq("participantB", userId));
            var doc = MongoDatabase.Conversations.Find(filter).FirstOrDefault();
            return doc == null ? "" : doc.GetValue("_id", BsonNull.Value).ToString();
        }
        public static List<ChatConversationViewModel> GetConversations(ObjectId userId)
        {
            EnsureIndexes();
            var filter = Builders<BsonDocument>.Filter.Eq("participantA", userId) | Builders<BsonDocument>.Filter.Eq("participantB", userId);
            var conversations = MongoDatabase.Conversations.Find(filter).Sort(Builders<BsonDocument>.Sort.Descending("updatedAt")).ToList();
            var result = new List<ChatConversationViewModel>();
            foreach (var conversation in conversations)
            {
                ObjectId otherId;
                if (!TryOtherParticipant(conversation, userId, out otherId)) continue;
                var person = MongoDatabase.Users.Find(x => x.Id == otherId).FirstOrDefault();
                var itemIdValue = conversation.GetValue("itemId", BsonNull.Value);
                var item = itemIdValue.IsObjectId ? MongoDatabase.Items.Find(x => x.Id == itemIdValue.AsObjectId).FirstOrDefault() : null;
                var id = conversation.GetValue("_id", BsonNull.Value);
                if (!id.IsObjectId || person == null) continue;
                var lastMessage = conversation.GetValue("lastMessage", "").ToString();
                var lastAt = ReadDate(conversation, "lastMessageAt");
                var unreadFilter = Builders<BsonDocument>.Filter.Eq("conversationId", id) &
                                   Builders<BsonDocument>.Filter.Ne("senderId", userId) &
                                   Builders<BsonDocument>.Filter.Not(Builders<BsonDocument>.Filter.AnyEq("readBy", userId));
                var unread = MongoDatabase.Messages.Find(unreadFilter).Limit(1).Any();
                var bookingVal = conversation.GetValue("bookingId", BsonNull.Value);
                BsonDocument bookingDoc = null;
                if (bookingVal.IsObjectId)
                {
                    bookingDoc = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("_id", bookingVal.AsObjectId)).FirstOrDefault();
                }
                var bookingCode = "";
                var bookingStatus = "";
                var isActiveRental = false;
                if (bookingDoc != null)
                {
                    bookingCode = bookingDoc.GetValue("requestId", bookingDoc.GetValue("transactionId", BsonNull.Value)).ToString();
                    if (string.IsNullOrWhiteSpace(bookingCode))
                    {
                        var rawBid = bookingVal.AsObjectId.ToString();
                        bookingCode = "#REQ-" + rawBid.Substring(Math.Max(0, rawBid.Length - 6)).ToUpperInvariant();
                    }
                    bookingStatus = bookingDoc.GetValue("status", "").ToString().Trim().ToUpperInvariant();
                    isActiveRental = new[] { "PENDING", "REQUESTED", "ACCEPTED", "APPROVED", "ACTIVE", "ONGOING", "OVERDUE", "RETURN_REQUESTED", "RETURN PENDING", "RETURNED", "DISPUTED" }.Contains(bookingStatus);
                }
                result.Add(new ChatConversationViewModel
                {
                    Id = id.AsObjectId.ToString(), With = FullName(person), Initials = Initials(person),
                    ItemName = item == null ? "Rental item" : item.Name,
                    LastMessage = lastMessage, Time = RelativeTime(lastAt), Unread = unread,
                    ItemId = item == null ? "" : item.Id.ToString(),
                    ItemImage = MarketplaceService.GetListingImageUrls(item).FirstOrDefault() ?? "",
                    ItemUrl = item == null ? "" : VirtualPathUtility.ToAbsolute("~/BrowseItems/ItemDetails/" + item.Id),
                    ItemPrice = item == null ? "" : FormatPrice(item),
                    RentalUrl = VirtualPathUtility.ToAbsolute(item != null && item.OwnerId == userId ? "~/MyRentals" : "~/BorrowedItems"),
                    BookingId = bookingVal.IsObjectId ? bookingVal.AsObjectId.ToString() : "",
                    BookingCode = bookingCode,
                    BookingStatus = bookingStatus,
                    IsActiveRental = isActiveRental
                });
            }
            return result;
        }


        public static ChatThreadViewModel GetThread(ObjectId userId, string conversationId)
        {
            EnsureIndexes();

            ObjectId id;
            if (!ObjectId.TryParse(conversationId, out id)) return null;

            var conversation = FindParticipantConversation(id, userId);
            if (conversation == null) return null;

            ObjectId otherId;
            if (!TryOtherParticipant(conversation, userId, out otherId)) return null;

            var person = MongoDatabase.Users.Find(x => x.Id == otherId).FirstOrDefault();

            var itemValue = conversation.GetValue("itemId", BsonNull.Value);
            var item = itemValue.IsObjectId
                ? MongoDatabase.Items.Find(x => x.Id == itemValue.AsObjectId).FirstOrDefault()
                : null;

            // Mark incoming messages as read before retrieving them.
            MongoDatabase.Messages.UpdateMany(
                Builders<BsonDocument>.Filter.Eq("conversationId", id) &
                Builders<BsonDocument>.Filter.Ne("senderId", userId),
                Builders<BsonDocument>.Update.AddToSet("readBy", userId));

            // Retrieve messages after updating their read status.
            var messages = MongoDatabase.Messages
                .Find(Builders<BsonDocument>.Filter.Eq("conversationId", id))
                .Sort(Builders<BsonDocument>.Sort.Descending("createdAt"))
                .Limit(500)
                .ToList();

            messages.Reverse();

            var now = DateTime.UtcNow;
            var bookingVal = conversation.GetValue("bookingId", BsonNull.Value);
            BsonDocument bookingDoc = bookingVal.IsObjectId
                ? MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("_id", bookingVal.AsObjectId)).FirstOrDefault()
                : null;
            var bookingCode = "";
            var bookingStatus = "";
            if (bookingDoc != null)
            {
                bookingCode = bookingDoc.GetValue("requestId", bookingDoc.GetValue("transactionId", BsonNull.Value)).ToString();
                if (string.IsNullOrWhiteSpace(bookingCode))
                {
                    var rawBid = bookingVal.AsObjectId.ToString();
                    bookingCode = "#REQ-" + rawBid.Substring(Math.Max(0, rawBid.Length - 6)).ToUpperInvariant();
                }
                bookingStatus = bookingDoc.GetValue("status", "").ToString().Trim().ToUpperInvariant();
            }

            return new ChatThreadViewModel
            {
                Id = id.ToString(),
                With = person == null ? "Student" : FullName(person),
                WithUserId = otherId.ToString(),
                WithProfileUrl = VirtualPathUtility.ToAbsolute("~/BrowseItems/OwnerProfile/" + otherId),
                WithVerified = person != null && string.Equals(person.VerificationStatus, "APPROVED", StringComparison.OrdinalIgnoreCase),
                Initials = person == null ? "ST" : Initials(person),
                ItemName = item == null ? "Rental item" : item.Name,
                ItemId = item == null ? "" : item.Id.ToString(),
                ItemImage = MarketplaceService.GetListingImageUrls(item).FirstOrDefault() ?? "",
                ItemUrl = item == null
                    ? ""
                    : VirtualPathUtility.ToAbsolute("~/BrowseItems/ItemDetails/" + item.Id),
                ItemPrice = item == null ? "" : FormatPrice(item),
                RentalUrl = VirtualPathUtility.ToAbsolute(item != null && item.OwnerId == userId ? "~/MyRentals" : "~/BorrowedItems"),
                BookingId = bookingVal.IsObjectId ? bookingVal.AsObjectId.ToString() : "",
                BookingCode = bookingCode,
                BookingStatus = bookingStatus,

                Messages = messages.Select(m =>
                {
                    var createdAt = ReadDate(m, "createdAt") ?? now;

                    bool isUnsent = m.GetValue("isUnsent", false).ToBoolean();

                    bool mine =
                        m.GetValue("senderId", BsonNull.Value).IsObjectId &&
                        m["senderId"].AsObjectId == userId;

                    BsonValue readByValue;

                    bool isSeen =
                        mine &&
                        !isUnsent &&
                        m.TryGetValue("readBy", out readByValue) &&
                        readByValue.IsBsonArray &&
                        readByValue.AsBsonArray.Any(x =>
                            x.IsObjectId && x.AsObjectId == otherId);

                    return new ChatMessageViewModel
                    {
                        Id = m.GetValue("_id", BsonNull.Value).ToString(),

                        Mine = mine,
                        IsUnsent = isUnsent,
                        IsSeen = isSeen,
                        IsSystem = m.GetValue("isSystemStarter", false).ToBoolean(),

                        Text = isUnsent
                            ? "This message was unsent."
                            : m.GetValue("text", "").ToString(),

                        CreatedAt = createdAt,

                        Time = createdAt.ToLocalTime().ToString(
                            "h:mm tt", CultureInfo.InvariantCulture),

                        Day = createdAt.ToLocalTime().ToString(
                            "MMM d, yyyy", CultureInfo.InvariantCulture),

                        Attachments = isUnsent
                            ? new List<ChatAttachmentViewModel>()
                            : MapAttachments(m)
                    };
                }).ToList()
            };
        }

        public static ChatMessageViewModel Send(ObjectId userId, string conversationId, string text)
        {
            EnsureIndexes();
            ObjectId id;
            text = (text ?? "").Trim();
            if (!ObjectId.TryParse(conversationId, out id) || text.Length == 0 || text.Length > 500 || FindParticipantConversation(id, userId) == null) return null;
            var now = DateTime.UtcNow;
            var message = new BsonDocument
            {
                { "_id", ObjectId.GenerateNewId() }, { "conversationId", id }, { "senderId", userId },
                { "text", text }, { "readBy", new BsonArray { userId } }, { "createdAt", now }
            };
            MongoDatabase.Messages.InsertOne(message);
            MongoDatabase.Conversations.UpdateOne(Builders<BsonDocument>.Filter.Eq("_id", id),
                Builders<BsonDocument>.Update.Set("lastMessage", text).Set("lastMessageAt", now)
                    .Set("lastMessageBy", userId).Set("updatedAt", now));
            return new ChatMessageViewModel { Id = message["_id"].AsObjectId.ToString(), Mine = true, Text = text, CreatedAt = now, Time = now.ToLocalTime().ToString("h:mm tt", CultureInfo.InvariantCulture), Day = now.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.InvariantCulture) };
        }

        public static ChatMessageViewModel SendWithAttachments(
        ObjectId userId,
        string conversationId,
        string text,
        List<BsonDocument> attachments)
        {
            EnsureIndexes();

            ObjectId id;

            text = (text ?? "").Trim();

            attachments = attachments ?? new List<BsonDocument>();

            if (!ObjectId.TryParse(conversationId, out id))
                return null;

            if (text.Length > 500)
                return null;

            if (text.Length == 0 && attachments.Count == 0)
                return null;

            if (FindParticipantConversation(id, userId) == null)
                return null;

            var now = DateTime.UtcNow;

            var messageText = text;

            if (string.IsNullOrWhiteSpace(messageText))
                messageText = "Attachment";

            var message = new BsonDocument
    {
        { "_id", ObjectId.GenerateNewId() },
        { "conversationId", id },
        { "senderId", userId },
        { "text", text },
        { "attachments", new BsonArray(attachments) },
        { "readBy", new BsonArray { userId } },
        { "createdAt", now }
    };

            MongoDatabase.Messages.InsertOne(message);

            MongoDatabase.Conversations.UpdateOne(
                Builders<BsonDocument>.Filter.Eq("_id", id),

                Builders<BsonDocument>.Update
                    .Set("lastMessage", messageText)
                    .Set("lastMessageAt", now)
                    .Set("lastMessageBy", userId)
                    .Set("updatedAt", now));

            return new ChatMessageViewModel
            {
                Id = message["_id"].AsObjectId.ToString(),

                Mine = true,

                Text = text,

                CreatedAt = now,

                Time = now.ToLocalTime().ToString(
                    "h:mm tt", CultureInfo.InvariantCulture),

                Day = now.ToLocalTime().ToString(
                    "MMM d, yyyy", CultureInfo.InvariantCulture),

                Attachments = MapAttachments(message)
            };
        }

        public static List<BsonDocument> UnsendMessage(
    ObjectId userId,
    string messageId)
        {
            EnsureIndexes();

            ObjectId parsedMessageId;

            if (!ObjectId.TryParse(messageId, out parsedMessageId))
                return null;

            var filter =
                Builders<BsonDocument>.Filter.Eq("_id", parsedMessageId) &
                Builders<BsonDocument>.Filter.Eq("senderId", userId) &
                Builders<BsonDocument>.Filter.Ne("isUnsent", true);

            var message = MongoDatabase.Messages
                .Find(filter)
                .FirstOrDefault();

            if (message == null)
                return null;

            var conversationValue = message.GetValue(
            "conversationId", BsonNull.Value);

            if (!conversationValue.IsObjectId ||
                FindParticipantConversation(conversationValue.AsObjectId, userId) == null)
            {
                return null;
            }

            var attachments = message.GetValue(
                "attachments", new BsonArray());

            var attachmentsToDelete = new List<BsonDocument>();

            if (attachments.IsBsonArray)
            {
                foreach (var value in attachments.AsBsonArray)
                {
                    if (value.IsBsonDocument)
                        attachmentsToDelete.Add(value.AsBsonDocument);
                }
            }

            var now = DateTime.UtcNow;

            var update = Builders<BsonDocument>.Update
                .Set("isUnsent", true)
                .Set("text", "")
                .Set("attachments", new BsonArray())
                .Set("unsentAt", now);

            var result = MongoDatabase.Messages.UpdateOne(filter, update);

            if (result.ModifiedCount == 0)
                return null;

            // Update the conversation preview only if this was its latest message.
            var conversationId = message.GetValue(
                "conversationId", BsonNull.Value);

            var createdAt = message.GetValue(
                "createdAt", BsonNull.Value);

            if (conversationId.IsObjectId && createdAt.IsValidDateTime)
            {
                var conversationFilter =
                    Builders<BsonDocument>.Filter.Eq(
                        "_id", conversationId.AsObjectId) &
                    Builders<BsonDocument>.Filter.Eq(
                        "lastMessageAt", createdAt) &
                    Builders<BsonDocument>.Filter.Eq(
                        "lastMessageBy", userId);

                MongoDatabase.Conversations.UpdateOne(
                    conversationFilter,
                    Builders<BsonDocument>.Update
                        .Set("lastMessage", "This message was unsent.")
                        .Set("updatedAt", now));
            }

            return attachmentsToDelete;
        }

        private static List<ChatAttachmentViewModel> MapAttachments(
        BsonDocument message)
        {
            var result = new List<ChatAttachmentViewModel>();

            var attachments = message.GetValue(
                "attachments", new BsonArray()).AsBsonArray;

            var messageId = message.GetValue(
                "_id", BsonNull.Value).ToString();

            foreach (var attachmentValue in attachments)
            {
                if (!attachmentValue.IsBsonDocument)
                    continue;

                var attachment = attachmentValue.AsBsonDocument;

                var attachmentId = attachment.GetValue(
                    "id", BsonNull.Value);

                if (!attachmentId.IsObjectId)
                    continue;

                var attachmentIdString = attachmentId.AsObjectId.ToString();

                result.Add(new ChatAttachmentViewModel
                {
                    Id = attachmentIdString,

                    FileName = attachment.GetValue(
                        "fileName", "").AsString,

                    ContentType = attachment.GetValue(
                        "contentType", "").AsString,

                    Type = attachment.GetValue(
                        "type", "file").AsString,

                    Size = attachment.GetValue(
                        "size", 0).ToInt64(),

                    Url = VirtualPathUtility.ToAbsolute(
                        "~/Messages/Attachment?id=" +
                        HttpUtility.UrlEncode(messageId) +
                        "&attachmentId=" +
                        HttpUtility.UrlEncode(attachmentIdString))
                });
            }

            return result;
        }

        public static bool IsParticipant(
        ObjectId userId,
        string conversationId)
        {
            EnsureIndexes();

            ObjectId id;

            if (!ObjectId.TryParse(conversationId, out id))
                return false;

            return FindParticipantConversation(id, userId) != null;
        }


        public static BsonDocument GetAttachment(
            ObjectId userId,
            string messageId,
            string attachmentId)
        {
            EnsureIndexes();

            ObjectId parsedMessageId;
            ObjectId parsedAttachmentId;

            if (!ObjectId.TryParse(messageId, out parsedMessageId) ||
                !ObjectId.TryParse(attachmentId, out parsedAttachmentId))
                return null;

            var message = MongoDatabase.Messages
                .Find(Builders<BsonDocument>.Filter.Eq("_id", parsedMessageId))
                .FirstOrDefault();

            if (message == null)
                return null;

            // Do not retrieve attachments from unsent messages.
            if (message.GetValue("isUnsent", false).ToBoolean())
                return null;

            var conversationValue = message.GetValue(
                "conversationId", BsonNull.Value);

            if (!conversationValue.IsObjectId)
                return null;

            // Verify that the signed-in user belongs to this conversation.
            var conversation = FindParticipantConversation(
                conversationValue.AsObjectId, userId);

            if (conversation == null)
                return null;

            var attachments = message.GetValue(
                "attachments", new BsonArray());

            if (!attachments.IsBsonArray)
                return null;

            foreach (var value in attachments.AsBsonArray)
            {
                if (!value.IsBsonDocument)
                    continue;

                var attachment = value.AsBsonDocument;

                var storedId = attachment.GetValue("id", BsonNull.Value);

                if (storedId.IsObjectId &&
                    storedId.AsObjectId == parsedAttachmentId)
                {
                    return attachment;
                }
            }

            return null;
        }


        private static BsonDocument FindParticipantConversation(ObjectId id, ObjectId userId)
        {
            return MongoDatabase.Conversations.Find(Builders<BsonDocument>.Filter.Eq("_id", id) &
                (Builders<BsonDocument>.Filter.Eq("participantA", userId) | Builders<BsonDocument>.Filter.Eq("participantB", userId))).FirstOrDefault();
        }

        private static bool TryOtherParticipant(BsonDocument doc, ObjectId userId, out ObjectId otherId)
        {
            otherId = ObjectId.Empty;
            var a = doc.GetValue("participantA", BsonNull.Value);
            var b = doc.GetValue("participantB", BsonNull.Value);
            if (!a.IsObjectId || !b.IsObjectId) return false;
            if (a.AsObjectId == userId) otherId = b.AsObjectId;
            else if (b.AsObjectId == userId) otherId = a.AsObjectId;
            else return false;
            return true;
        }

        private static string FullName(UserDocument user)
        {
            return string.Join(" ", new[] { user.FirstName, user.MiddleName, user.LastName }.Where(x => !string.IsNullOrWhiteSpace(x)));
        }

        private static string Initials(UserDocument user)
        {
            return string.Concat(new[] { user.FirstName, user.LastName }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => char.ToUpperInvariant(x.Trim()[0])));
        }

        private static string FormatPrice(ItemDocument item)
        {
            var amount = item.RentalDetails == null ? 0 : item.RentalDetails.HourlyRate;
            return amount > 0 ? "₱" + amount.ToString("0.##", CultureInfo.InvariantCulture) : "";
        }

        private static DateTime? ReadDate(BsonDocument doc, string field)
        {
            var value = doc.GetValue(field, BsonNull.Value);
            return value.IsValidDateTime ? (DateTime?)value.ToUniversalTime() : null;
        }

        private static string RelativeTime(DateTime? date)
        {
            if (!date.HasValue) return "";
            var local = date.Value.ToLocalTime();
            if (local.Date == DateTime.Now.Date) return local.ToString("h:mm tt", CultureInfo.InvariantCulture);
            if (local.Date == DateTime.Now.Date.AddDays(-1)) return "Yesterday";
            return local.ToString("MMM d", CultureInfo.InvariantCulture);
        }

        private static void EnsureIndexes() { var ready = IndexesReady.Value; }
    }
}

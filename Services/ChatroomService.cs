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
            MongoDatabase.EnsureIndex(MongoDatabase.Conversations, new CreateIndexModel<BsonDocument>(
                Builders<BsonDocument>.IndexKeys
                    .Ascending("itemId")
                    .Ascending("participantA")
                    .Ascending("participantB"),
                new CreateIndexOptions
                {
                    Unique = true,
                    Name = "itemParticipantsUnique"
                }));

            MongoDatabase.EnsureIndex(MongoDatabase.Messages, new CreateIndexModel<BsonDocument>(
                Builders<BsonDocument>.IndexKeys.Ascending("conversationId").Ascending("createdAt"),
                new CreateIndexOptions { Name = "conversationCreated" }));

            MongoDatabase.EnsureIndex(MongoDatabase.Messages, new CreateIndexModel<BsonDocument>(
                Builders<BsonDocument>.IndexKeys.Ascending("conversationId").Ascending("readBy"),
                new CreateIndexOptions { Name = "conversationReadby" }));

            MongoDatabase.EnsureIndex(MongoDatabase.Messages, new CreateIndexModel<BsonDocument>(
                Builders<BsonDocument>.IndexKeys.Ascending("bookingId").Ascending("type"),
                new CreateIndexOptions { Name = "bookingSystemTypeIdx" }));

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
                .Find(x => x.ItemId == itemId && x.OwnerId == ownerId)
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
                Builders<BsonDocument>.Filter.Eq("participantB", participants[1]);

            var found = MongoDatabase.Conversations.Find(filter).FirstOrDefault();

            if (found != null)
            {
                if (bookingId.HasValue && found.GetValue("bookingId", BsonNull.Value) != bookingValue)
                {
                    MongoDatabase.Conversations.UpdateOne(
                        Builders<BsonDocument>.Filter.Eq("conversationId", found["conversationId"]),
                        Builders<BsonDocument>.Update.Set("bookingId", bookingValue).Set("updatedAt", DateTime.UtcNow));
                }
                return found.GetValue("conversationId").AsObjectId;
            }

            var now = DateTime.UtcNow;

            var conversation = new BsonDocument
            {
                { "conversationId", ObjectId.GenerateNewId() },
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
                return conversation["conversationId"].AsObjectId;
            }
            catch (MongoWriteException ex)
                when (ex.WriteError != null &&
                      ex.WriteError.Category == ServerErrorCategory.DuplicateKey)
            {
                found = MongoDatabase.Conversations.Find(filter).FirstOrDefault();

                return found == null
                    ? (ObjectId?)null
                    : found.GetValue("conversationId").AsObjectId;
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
                    { "messageId", ObjectId.GenerateNewId() },
                    { "conversationId", conversationId.Value },
                    { "senderId", ownerId },
                    { "text", starterText },
                    { "isSystemStarter", true },
                    { "readBy", new BsonArray { ownerId } },
                    { "createdAt", now }
                };
                MongoDatabase.Messages.InsertOne(message);
                MongoDatabase.Conversations.UpdateOne(
                    Builders<BsonDocument>.Filter.Eq("conversationId", conversationId.Value),
                    Builders<BsonDocument>.Update
                        .Set("lastMessage", starterText)
                        .Set("lastMessageAt", now)
                        .Set("lastMessageBy", ownerId)
                        .Set("updatedAt", now));
            }

            return conversationId;
        }

        public static void PostRentalCompletedSystemMessage(BsonDocument bookingDoc)
        {
            if (bookingDoc == null) return;
            EnsureIndexes();

            var bookingIdVal = bookingDoc.GetValue("bookingId", BsonNull.Value);
            ObjectId bookingId;
            if (bookingIdVal.IsObjectId) bookingId = bookingIdVal.AsObjectId;
            else if (!ObjectId.TryParse(bookingIdVal.ToString(), out bookingId)) return;

            var sourceDoc = bookingDoc;
            if (!sourceDoc.Contains("itemId") || !sourceDoc.Contains("ownerId"))
            {
                var linked = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId)).FirstOrDefault();
                if (linked != null) sourceDoc = linked;
            }

            var itemVal = sourceDoc.GetValue("itemId", BsonNull.Value);
            var ownerVal = sourceDoc.GetValue("ownerId", BsonNull.Value);
            var borrowerVal = sourceDoc.GetValue("borrowerId", sourceDoc.GetValue("renterId", BsonNull.Value));

            ObjectId itemId, ownerId, borrowerId;
            if (itemVal.IsObjectId) itemId = itemVal.AsObjectId;
            else if (!ObjectId.TryParse(itemVal.ToString(), out itemId)) return;
            if (ownerVal.IsObjectId) ownerId = ownerVal.AsObjectId;
            else if (!ObjectId.TryParse(ownerVal.ToString(), out ownerId)) return;
            if (borrowerVal.IsObjectId) borrowerId = borrowerVal.AsObjectId;
            else if (!ObjectId.TryParse(borrowerVal.ToString(), out borrowerId)) return;
            if (ownerId == borrowerId) return;

            var conversationId = StartOrFind(borrowerId, ownerId, itemId, bookingId);
            var participants = new[] { ownerId, borrowerId }.OrderBy(x => x.ToString(), StringComparer.Ordinal).ToArray();
            var convFilter = Builders<BsonDocument>.Filter.Eq("itemId", itemId) &
                             Builders<BsonDocument>.Filter.Eq("participantA", participants[0]) &
                             Builders<BsonDocument>.Filter.Eq("participantB", participants[1]);

            if (!conversationId.HasValue)
            {
                var existingConv = MongoDatabase.Conversations.Find(convFilter).FirstOrDefault();
                if (existingConv != null && existingConv.GetValue("conversationId", BsonNull.Value).IsObjectId)
                {
                    conversationId = existingConv["conversationId"].AsObjectId;
                }
                else
                {
                    var nowConv = DateTime.UtcNow;
                    var newConvId = ObjectId.GenerateNewId();
                    var convDoc = new BsonDocument
                    {
                        { "conversationId", newConvId },
                        { "itemId", itemId },
                        { "participantA", participants[0] },
                        { "participantB", participants[1] },
                        { "bookingId", bookingId },
                        { "createdAt", nowConv },
                        { "updatedAt", nowConv },
                        { "lastMessage", "" },
                        { "lastMessageAt", BsonNull.Value },
                        { "lastMessageBy", BsonNull.Value }
                    };
                    try
                    {
                        MongoDatabase.Conversations.InsertOne(convDoc);
                        conversationId = newConvId;
                    }
                    catch (MongoWriteException ex) when (ex.WriteError != null && ex.WriteError.Category == ServerErrorCategory.DuplicateKey)
                    {
                        var dup = MongoDatabase.Conversations.Find(convFilter).FirstOrDefault();
                        if (dup != null && dup.GetValue("conversationId", BsonNull.Value).IsObjectId)
                            conversationId = dup["conversationId"].AsObjectId;
                    }
                }
            }

            if (!conversationId.HasValue) return;

            var eventKey = "RENTAL_COMPLETED:" + bookingId;
            var alreadyPosted = MongoDatabase.Messages.Find(
                Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) &
                (Builders<BsonDocument>.Filter.Eq("eventKey", eventKey) |
                 (Builders<BsonDocument>.Filter.Eq("type", "SYSTEM") &
                  Builders<BsonDocument>.Filter.Regex("text", new BsonRegularExpression("^Rental completed", "i")))))
                .Limit(1)
                .Any();
            if (alreadyPosted) return;

            var codeVal = sourceDoc.GetValue("requestId", sourceDoc.GetValue("transactionId", BsonNull.Value));
            var code = codeVal != null && !codeVal.IsBsonNull ? codeVal.ToString().Trim() : "";
            if (string.IsNullOrWhiteSpace(code))
            {
                var rawBid = bookingId.ToString();
                code = "#BKG-" + rawBid.Substring(Math.Max(0, rawBid.Length - 5)).ToUpperInvariant();
            }

            var text = "Rental completed (" + code + ") — return confirmed by both parties.";
            var now = DateTime.UtcNow;
            var message = new BsonDocument
            {
                { "messageId", ObjectId.GenerateNewId() },
                { "conversationId", conversationId.Value },
                { "bookingId", bookingId },
                { "type", "SYSTEM" },
                { "isSystem", true },
                { "eventKey", eventKey },
                { "senderId", BsonNull.Value },
                { "text", text },
                { "readBy", new BsonArray() },
                { "createdAt", now }
            };

            MongoDatabase.Messages.InsertOne(message);
            MongoDatabase.Conversations.UpdateOne(
                Builders<BsonDocument>.Filter.Eq("conversationId", conversationId.Value),
                Builders<BsonDocument>.Update
                    .Set("bookingId", bookingId)
                    .Set("lastMessage", text)
                    .Set("lastMessageAt", now)
                    .Set("lastMessageBy", BsonNull.Value)
                    .Set("updatedAt", now));
        }

        public static string FindConversationIdForBooking(ObjectId userId, ObjectId bookingId)
        {
            EnsureIndexes();
            if (userId == ObjectId.Empty || bookingId == ObjectId.Empty) return "";
            var participantFilter = Builders<BsonDocument>.Filter.Eq("participantA", userId) |
                                    Builders<BsonDocument>.Filter.Eq("participantB", userId);
            var doc = MongoDatabase.Conversations.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId) & participantFilter).FirstOrDefault();
            if (doc != null) return doc.GetValue("conversationId", BsonNull.Value).ToString();

            var booking = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingId)).FirstOrDefault();
            if (booking == null) return "";
            var itemVal = booking.GetValue("itemId", BsonNull.Value);
            var ownerVal = booking.GetValue("ownerId", BsonNull.Value);
            var borrowerVal = booking.GetValue("borrowerId", booking.GetValue("renterId", BsonNull.Value));
            ObjectId itemId, ownerId, borrowerId;
            if (!itemVal.IsObjectId) return "";
            itemId = itemVal.AsObjectId;
            if (ownerVal.IsObjectId) ownerId = ownerVal.AsObjectId;
            else if (!ObjectId.TryParse(ownerVal.ToString(), out ownerId)) return "";
            if (borrowerVal.IsObjectId) borrowerId = borrowerVal.AsObjectId;
            else if (!ObjectId.TryParse(borrowerVal.ToString(), out borrowerId)) return "";
            if (userId != ownerId && userId != borrowerId) return "";

            var participants = new[] { ownerId, borrowerId }.OrderBy(x => x.ToString(), StringComparer.Ordinal).ToArray();
            doc = MongoDatabase.Conversations.Find(
                Builders<BsonDocument>.Filter.Eq("itemId", itemId) &
                Builders<BsonDocument>.Filter.Eq("participantA", participants[0]) &
                Builders<BsonDocument>.Filter.Eq("participantB", participants[1])).FirstOrDefault();
            return doc == null ? "" : doc.GetValue("conversationId", BsonNull.Value).ToString();
        }
        public static List<ChatConversationViewModel> GetConversations(ObjectId userId)
        {
            EnsureIndexes();
            var filter = Builders<BsonDocument>.Filter.Eq("participantA", userId) | Builders<BsonDocument>.Filter.Eq("participantB", userId);
            var conversations = MongoDatabase.Conversations.Find(filter).Sort(Builders<BsonDocument>.Sort.Descending("updatedAt")).ToList();
            var result = new List<ChatConversationViewModel>();
            foreach (var conversation in conversations)
            {
                if (!TryOtherParticipant(conversation, userId, out var otherId)) continue;
                var person = MongoDatabase.Users.Find(x => x.UserId == otherId).FirstOrDefault();
                var itemIdValue = conversation.GetValue("itemId", BsonNull.Value);
                var item = itemIdValue.IsObjectId ? MongoDatabase.Items.Find(x => x.ItemId == itemIdValue.AsObjectId).FirstOrDefault() : null;
                var id = conversation.GetValue("conversationId", BsonNull.Value);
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
                    bookingDoc = MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingVal.AsObjectId)).FirstOrDefault();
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
                    ItemId = item == null ? "" : item.ItemId.ToString(),
                    ItemImage = MarketplaceService.GetListingImageUrls(item).FirstOrDefault() ?? "",
                    ItemUrl = item == null ? "" : VirtualPathUtility.ToAbsolute("~/BrowseItems/ItemDetails/" + item.ItemId),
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

            if (!ObjectId.TryParse(conversationId, out var id)) return null;

            var conversation = FindParticipantConversation(id, userId);
            if (conversation == null) return null;

            if (!TryOtherParticipant(conversation, userId, out var otherId)) return null;

            var person = MongoDatabase.Users.Find(x => x.UserId == otherId).FirstOrDefault();

            var itemValue = conversation.GetValue("itemId", BsonNull.Value);
            var item = itemValue.IsObjectId
                ? MongoDatabase.Items.Find(x => x.ItemId == itemValue.AsObjectId).FirstOrDefault()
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
                ? MongoDatabase.Bookings.Find(Builders<BsonDocument>.Filter.Eq("bookingId", bookingVal.AsObjectId)).FirstOrDefault()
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
                ItemId = item == null ? "" : item.ItemId.ToString(),
                ItemImage = MarketplaceService.GetListingImageUrls(item).FirstOrDefault() ?? "",
                ItemUrl = item == null
                    ? ""
                    : VirtualPathUtility.ToAbsolute("~/BrowseItems/ItemDetails/" + item.ItemId),
                ItemPrice = item == null ? "" : FormatPrice(item),
                RentalUrl = VirtualPathUtility.ToAbsolute(item != null && item.OwnerId == userId ? "~/MyRentals" : "~/BorrowedItems"),
                BookingId = bookingVal.IsObjectId ? bookingVal.AsObjectId.ToString() : "",
                BookingCode = bookingCode,
                BookingStatus = bookingStatus,

                Messages = messages.Select(m =>
                {
                    var createdAt = ReadDate(m, "createdAt") ?? now;

                    bool isSystem =
                        string.Equals(m.GetValue("type", "").ToString(), "SYSTEM", StringComparison.OrdinalIgnoreCase) ||
                        m.GetValue("isSystem", false).ToBoolean() ||
                        m.GetValue("isSystemStarter", false).ToBoolean();

                    bool isUnsent = !isSystem && m.GetValue("isUnsent", false).ToBoolean();

                    bool mine =
                        !isSystem &&
                        m.GetValue("senderId", BsonNull.Value).IsObjectId &&
                        m["senderId"].AsObjectId == userId;

                    bool isSeen =
                        mine &&
                        !isUnsent &&
                        m.TryGetValue("readBy", out var readByValue) &&
                        readByValue.IsBsonArray &&
                        readByValue.AsBsonArray.Any(x =>
                            x.IsObjectId && x.AsObjectId == otherId);

                    return new ChatMessageViewModel
                    {
                        Id = m.GetValue("messageId", BsonNull.Value).ToString(),
                        Type = isSystem ? "SYSTEM" : "USER",

                        Mine = mine,
                        IsUnsent = isUnsent,
                        IsSeen = isSeen,
                        IsSystem = isSystem,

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
            text = (text ?? "").Trim();
            if (!ObjectId.TryParse(conversationId, out var id) || text.Length == 0 || text.Length > 500 || FindParticipantConversation(id, userId) == null) return null;
            var now = DateTime.UtcNow;
            var message = new BsonDocument
            {
                { "messageId", ObjectId.GenerateNewId() }, { "conversationId", id }, { "senderId", userId },
                { "text", text }, { "readBy", new BsonArray { userId } }, { "createdAt", now }
            };
            MongoDatabase.Messages.InsertOne(message);
            MongoDatabase.Conversations.UpdateOne(Builders<BsonDocument>.Filter.Eq("conversationId", id),
                Builders<BsonDocument>.Update.Set("lastMessage", text).Set("lastMessageAt", now)
                    .Set("lastMessageBy", userId).Set("updatedAt", now));
            return new ChatMessageViewModel { Id = message["messageId"].AsObjectId.ToString(), Mine = true, Text = text, CreatedAt = now, Time = now.ToLocalTime().ToString("h:mm tt", CultureInfo.InvariantCulture), Day = now.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.InvariantCulture) };
        }

        public static ChatMessageViewModel SendWithAttachments(
        ObjectId userId,
        string conversationId,
        string text,
        List<BsonDocument> attachments)
        {
            EnsureIndexes();

            text = (text ?? "").Trim();

            attachments = attachments ?? new List<BsonDocument>();

            if (!ObjectId.TryParse(conversationId, out var id))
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
        { "messageId", ObjectId.GenerateNewId() },
        { "conversationId", id },
        { "senderId", userId },
        { "text", text },
        { "attachments", new BsonArray(attachments) },
        { "readBy", new BsonArray { userId } },
        { "createdAt", now }
    };

            MongoDatabase.Messages.InsertOne(message);

            MongoDatabase.Conversations.UpdateOne(
                Builders<BsonDocument>.Filter.Eq("conversationId", id),

                Builders<BsonDocument>.Update
                    .Set("lastMessage", messageText)
                    .Set("lastMessageAt", now)
                    .Set("lastMessageBy", userId)
                    .Set("updatedAt", now));

            return new ChatMessageViewModel
            {
                Id = message["messageId"].AsObjectId.ToString(),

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

            if (!ObjectId.TryParse(messageId, out var parsedMessageId))
                return null;

            var filter =
                Builders<BsonDocument>.Filter.Eq("messageId", parsedMessageId) &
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
                        "conversationId", conversationId.AsObjectId) &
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
                "messageId", BsonNull.Value).ToString();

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

            if (!ObjectId.TryParse(conversationId, out var id))
                return false;

            return FindParticipantConversation(id, userId) != null;
        }


        public static BsonDocument GetAttachment(
            ObjectId userId,
            string messageId,
            string attachmentId)
        {
            EnsureIndexes();

            if (!ObjectId.TryParse(messageId, out var parsedMessageId) ||
                !ObjectId.TryParse(attachmentId, out var parsedAttachmentId))
                return null;

            var message = MongoDatabase.Messages
                .Find(Builders<BsonDocument>.Filter.Eq("messageId", parsedMessageId))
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
            return MongoDatabase.Conversations.Find(Builders<BsonDocument>.Filter.Eq("conversationId", id) &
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

        private static void EnsureIndexes() { _ = IndexesReady.Value; }
    }
}

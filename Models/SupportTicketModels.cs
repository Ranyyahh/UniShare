using System;
using System.Collections.Generic;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace UniShare.Models
{
    [BsonIgnoreExtraElements]
    public class SupportTicketDocument
    {
        [BsonElement("supportTicketId")]
        [BsonRepresentation(BsonType.ObjectId)]
        public string SupportTicketId { get; set; }

        [BsonElement("ticketCode")]
        public string TicketCode { get; set; }

        [BsonIgnoreIfNull]
        [BsonElement("userId")]
        public ObjectId? UserId { get; set; }

        [BsonElement("fullName")]
        public string FullName { get; set; }

        [BsonElement("schoolEmail")]
        public string SchoolEmail { get; set; }

        [BsonElement("category")]
        public string Category { get; set; }

        [BsonIgnoreIfNull]
        [BsonElement("referenceId")]
        public string ReferenceId { get; set; }

        [BsonElement("subject")]
        public string Subject { get; set; }

        [BsonElement("description")]
        public string Description { get; set; }

        [BsonElement("attachmentUrls")]
        public List<string> AttachmentUrls { get; set; } = new List<string>();

        [BsonElement("status")]
        public string Status { get; set; } = "OPEN";

        [BsonIgnoreIfNull]
        [BsonElement("adminReply")]
        public string AdminReply { get; set; }

        [BsonIgnoreIfNull]
        [BsonElement("resolvedBy")]
        public ObjectId? ResolvedBy { get; set; }

        [BsonElement("createdAt")]
        public DateTime CreatedAt { get; set; }

        [BsonElement("updatedAt")]
        public DateTime UpdatedAt { get; set; }
    }

    public class SupportTicketViewModel
    {
        public string Id { get; set; }
        public string TicketCode { get; set; }
        public bool IsAuthenticatedUser { get; set; }
        public string FullName { get; set; }
        public string SchoolEmail { get; set; }
        public string Category { get; set; }
        public string CategoryLabel { get; set; }
        public string ReferenceId { get; set; }
        public string Subject { get; set; }
        public string Description { get; set; }
        public IList<string> AttachmentUrls { get; set; } = new List<string>();
        public string Status { get; set; }
        public string StatusLabel { get; set; }
        public string AdminReply { get; set; }
        public string ResolvedByName { get; set; }
        public string CreatedAtFormatted { get; set; }
        public string UpdatedAtFormatted { get; set; }
        public string RelativeCreated { get; set; }
    }

    public class SupportReferenceOption
    {
        public string Code { get; set; }
        public string Label { get; set; }
    }

    public class ContactSupportPageViewModel
    {
        public bool IsAuthenticated { get; set; }
        public string FullName { get; set; }
        public string SchoolEmail { get; set; }
        public string Category { get; set; }
        public string ReferenceId { get; set; }
        public string Subject { get; set; }
        public string Description { get; set; }
        public IList<SupportReferenceOption> RecentReferences { get; set; } = new List<SupportReferenceOption>();
        public IList<SupportTicketViewModel> MyTickets { get; set; } = new List<SupportTicketViewModel>();
    }
}

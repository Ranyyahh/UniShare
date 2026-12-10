using System;
using System.Collections.Generic;

namespace UniShare.Models
{
    public class ChatConversationViewModel
    {
        public string Id { get; set; }
        public string With { get; set; }
        public string WithUserId { get; set; }
        public string WithProfileUrl { get; set; }
        public bool WithVerified { get; set; }
        public string Initials { get; set; }
        public string ItemName { get; set; }
        public string LastMessage { get; set; }
        public string Time { get; set; }
        public bool Unread { get; set; }
        public string ItemId { get; set; }
        public string ItemImage { get; set; }
        public string ItemUrl { get; set; }
        public string ItemPrice { get; set; }
        public string RentalUrl { get; set; }
        public string BookingId { get; set; }
        public string BookingCode { get; set; }
        public string BookingStatus { get; set; }
        public bool IsActiveRental { get; set; }
    }

    public class ChatMessageViewModel
    {
        public string Id { get; set; }
        public string Type { get; set; }
        public bool Mine { get; set; }
        public bool IsUnsent { get; set; }
        public bool IsSeen { get; set; }
        public bool IsSystem { get; set; }

        public string Text { get; set; }
        public string Time { get; set; }
        public string Day { get; set; }
        public DateTime CreatedAt { get; set; }

        public List<ChatAttachmentViewModel> Attachments { get; set; }
            = new List<ChatAttachmentViewModel>();
    }

    public class ChatAttachmentViewModel
    {
        public string Id { get; set; }
        public string FileName { get; set; }
        public string ContentType { get; set; }
        public string Type { get; set; }
        public long Size { get; set; }
        public string Url { get; set; }
    }

    public class ChatThreadViewModel
    {
        public string Id { get; set; }
        public string With { get; set; }
        public string WithUserId { get; set; }
        public string WithProfileUrl { get; set; }
        public bool WithVerified { get; set; }
        public string Initials { get; set; }
        public string ItemName { get; set; }
        public string ItemId { get; set; }
        public string ItemImage { get; set; }
        public string ItemUrl { get; set; }
        public string ItemPrice { get; set; }
        public string RentalUrl { get; set; }
        public string BookingId { get; set; }
        public string BookingCode { get; set; }
        public string BookingStatus { get; set; }
        public List<ChatMessageViewModel> Messages { get; set; } = new List<ChatMessageViewModel>();
    }
}

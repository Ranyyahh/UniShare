using System.Collections.Generic;
using System.Linq;

namespace UniShare.Models
{
    public enum ListingStatus
    {
        Available,
        Rented,
        Paused,
        Damaged
    }

    public class ListingsPageViewModel
    {
        public List<ListingItemViewModel>
    Listings
        { get; set; } = new List<ListingItemViewModel>
        ();

        public bool HasListings => Listings.Any();
        public int TotalCount => Listings.Count;
        public int AvailableCount => Listings.Count(l => l.Status == ListingStatus.Available);
        public int UnavailableCount => TotalCount - AvailableCount;
        public int PendingRequestCount { get; set; }
        public int ActiveRentalCount { get; set; }
        public int PendingListingCount => Listings.Count(l => string.Equals(l.ApprovalStatus, "PENDING", System.StringComparison.OrdinalIgnoreCase));
        public int RejectedListingCount => Listings.Count(l => string.Equals(l.ApprovalStatus, "REJECTED", System.StringComparison.OrdinalIgnoreCase));
    }

    public class ListingItemViewModel
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string CategoryLabel { get; set; }   // small text above the title, e.g. "Electronics & Gadgets"
        public string CategoryBadge { get; set; }   // badge on the image, e.g. "Electronics"
        public string ImageUrl { get; set; }
        public List<string> ImageUrls { get; set; } = new List<string>();
        public string Condition { get; set; }       // e.g. "Like New"
        public decimal Price { get; set; }
        public int PerHours { get; set; } = 4;
        public decimal RateAmount { get; set; }
        public int DurationUnitHours { get; set; } = 4;
        public string PriceNote { get; set; }       // e.g. "₱50 whole day" or "Fixed flat rate"
        public string Location { get; set; }
        public ListingStatus Status { get; set; }
        // New fields to store handover schedule
        public string EarliestHandoverTime { get; set; } = "08:00";
        public string LatestReturnTime { get; set; } = "17:30";
        public int CategoryId { get; set; }
        public string Description { get; set; }
        public bool EnableFullDayBundle { get; set; }
        public List<string> AvailableDays { get; set; } = new List<string>();
        public decimal ReplacementValue { get; set; }
        public string Accessories { get; set; }
        public string ApprovalStatus { get; set; }
        public string RejectionReason { get; set; }
        public System.DateTime CreatedAt { get; set; }
        public bool HasActiveRentalOrReservation { get; set; }
        public bool IsEditLocked { get { return HasActiveRentalOrReservation; } }
        public string BlockingBookingStatus { get; set; }
        public int BlockingBookingCount { get; set; }

        public bool IsAvailable => Status == ListingStatus.Available;
    }

}

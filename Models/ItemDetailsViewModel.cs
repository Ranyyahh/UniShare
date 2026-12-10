using System;
using System.Collections.Generic;

namespace UniShare.Models
{
    public class ItemDetailsViewModel
    {
        public string ItemId { get; set; }
        public string ItemCode { get; set; }            // e.g. QCU-EL-8842
        public string Name { get; set; }                // short name (breadcrumb)
        public string Title { get; set; }               // full page title
        public string Category { get; set; }
        public string CategoryLabel { get; set; }
        public string Subcategory { get; set; }         // e.g. Electronics & Calculators
        public string Condition { get; set; }           // Like New, Excellent, Good, Fair
        public string Campus { get; set; }
        public string Description { get; set; }
        public decimal HourlyRate { get; set; }
        public decimal DailyRate { get; set; }
        public decimal RateAmount { get; set; }
        public int DurationUnitHours { get; set; } = 1;
        public int PricingUnitHours { get; set; }
        public bool Is24HourOnly { get; set; }
        public string RentalDurationMode { get; set; }
        public double? Rating { get; set; }
        public int ReviewCount { get; set; }
        public bool IsAvailable { get; set; }
        public string ListedText { get; set; }          // e.g. "2 hours ago"
        public string AvailableHours { get; set; }
        public string HandoverZones { get; set; }
        public string ConditionNotes { get; set; }
        public List<string> ConditionTags { get; set; }
        public List<GalleryImageViewModel> Gallery { get; set; }
        public LenderViewModel Lender { get; set; }
        public List<DateTime> BookedDates { get; set; }
        public decimal ReplacementValue { get; set; }
        public string Accessories { get; set; }
        public string OwnerId { get; set; }
        public bool IsOwner { get; set; }
        public bool IsEditLocked { get; set; }
        public bool IsCurrentlyRented { get; set; }
        public string AvailableAfterLabel { get; set; }
        public List<BookedWindowViewModel> BookedWindows { get; set; } = new List<BookedWindowViewModel>();
        public List<string> AvailableDays { get; set; } = new List<string>();

        public ItemDetailsViewModel()
        {
            ConditionTags = new List<string>();
            Gallery = new List<GalleryImageViewModel>();
        }
    }

    public class GalleryImageViewModel
    {
        public string ImageUrl { get; set; }
        public string Label { get; set; }
        public string Transform { get; set; }          // CSS crop (sample only)
        public string TransformOrigin { get; set; }

        public GalleryImageViewModel()
        {
            Transform = "scale(1)";
            TransformOrigin = "50% 50%";
        }
    }

    public class LenderViewModel
    {
        public string Name { get; set; }
        public string Initials { get; set; }
        public string College { get; set; }
        public string Program { get; set; }             // e.g. "BSCE 3rd Year"
        public string ProgramCode { get; set; }         // e.g. "BSCE"
        public double? Rating { get; set; }
        public int ReviewCount { get; set; }
        public double? BorrowerRating { get; set; }
        public int BorrowerReviewCount { get; set; }
        public int CompletedRentals { get; set; }
        public bool IsVerified { get; set; }
    }

    public class OwnerProfileViewModel
    {
        public string OwnerId { get; set; }
        public bool IsOwner { get; set; }
        public bool IsEditLocked { get; set; }
        public bool IsCurrentlyRented { get; set; }
        public string AvailableAfterLabel { get; set; }
        public List<BookedWindowViewModel> BookedWindows { get; set; } = new List<BookedWindowViewModel>();
        public string Name { get; set; }
        public string Initials { get; set; }
        public string Campus { get; set; }
        public string Program { get; set; }
        public string YearLevel { get; set; }
        public string Bio { get; set; }
        public string ProfilePhoto { get; set; }
        public string MemberSince { get; set; }
        public bool IsVerified { get; set; }
        public double? Rating { get; set; }
        public int ReviewCount { get; set; }
        public double? BorrowerRating { get; set; }
        public int BorrowerReviewCount { get; set; }
        public int CompletedRentals { get; set; }
        public List<ListingItemViewModel> Listings { get; set; } = new List<ListingItemViewModel>();
        public List<PublicReviewViewModel> Reviews { get; set; } = new List<PublicReviewViewModel>();
        public bool IsOwnProfile { get; set; }
        public bool CanLeaveReview { get; set; }
        public List<EligibleReviewBookingViewModel> EligibleReviewBookings { get; set; } = new List<EligibleReviewBookingViewModel>();
    }

    public class EligibleReviewBookingViewModel
    {
        public string BookingId { get; set; }
        public string ItemName { get; set; }
        public string CompletedDateLabel { get; set; }
    }

    public class BookedWindowViewModel
    {
        public string StartDateTime { get; set; }
        public string EndDateTime { get; set; }
        public string StartLabel { get; set; }
        public string EndLabel { get; set; }
        public string StatusLabel { get; set; }
    }

    public class PublicReviewViewModel
    {
        public string Id { get; set; }
        public string ReviewerId { get; set; }
        public string ReviewerName { get; set; }
        public string ReviewerRole { get; set; }
        public int? ItemRating { get; set; }
        public int? OwnerRating { get; set; }
        public string Review { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}

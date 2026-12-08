using System;
using System.Collections.Generic;

namespace UniShare.Models
{
    public class AdminDashboardViewModel
    {
        public long RegisteredUsers { get; set; }
        public long VerifiedUsers { get; set; }
        public long TotalListedItems { get; set; }
        public long ApprovedItems { get; set; }
        public long PendingUserApprovals { get; set; }
        public long PendingItemApprovals { get; set; }
        public long PendingApprovals { get; set; }
        public long ActiveBookings { get; set; }
        public long BookingsPending { get; set; }
        public long BookingsAccepted { get; set; }
        public long BookingsOngoing { get; set; }
        public long BookingsCompleted { get; set; }
        public long BookingsCancelled { get; set; }
        public long BookingsOverdue { get; set; }
        public long BookingsReturnRequested { get; set; }
        public long TotalTrackedBookings { get; set; }
        public long BookingsOther { get; set; }
        public long RentalsPending { get; set; }
        public long RentalsAccepted { get; set; }
        public long RentalsOngoing { get; set; }
        public long RentalsCompleted { get; set; }
        public long RentalsLate { get; set; }
        public long RentalsCancelled { get; set; }
        public long TotalTrackedRentals { get; set; }
        public long RentalsOther { get; set; }
        public long PaymentsPaid { get; set; }
        public long PaymentsUnpaid { get; set; }
        public long PaymentsPending { get; set; }
        public long PaymentsDisputed { get; set; }
        public long PaymentsRefunded { get; set; }
        public long TotalTrackedPayments { get; set; }
        public long PaymentsOther { get; set; }
        public long OpenDisputes { get; set; }
        public long ResolvedDisputes { get; set; }
        public long TotalDisputes { get; set; }
        public long OtherDisputes { get; set; }
        public long PendingNoShowReports { get; set; }
        public long TotalNoShowReports { get; set; }
        public long ReportedReviews { get; set; }
        public long TotalReportedConcerns { get; set; }
        public long ActiveRestrictions { get; set; }
        public IList<AuditLogRowViewModel> RecentActivity { get; set; } = new List<AuditLogRowViewModel>();
    }

    public class NoShowIncidentViewModel
    {
        public string Id { get; set; }
        public string BookingId { get; set; }
        public string RequestId { get; set; }
        public string ItemName { get; set; }
        public string ReporterName { get; set; }
        public string ReporterRole { get; set; }
        public string SubjectName { get; set; }
        public string Status { get; set; }
        public string Reason { get; set; }
        public string AdminNotes { get; set; }
        public DateTime ReportedAt { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public bool CanReview { get { return Status == "PENDING"; } }
    }

    public class UserManagementViewModel
    {
        public string Search { get; set; }
        public IList<UserAccountRowViewModel> Users { get; set; } = new List<UserAccountRowViewModel>();
    }

    public class UserAccountRowViewModel
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Email { get; set; }
        public string StudentNumber { get; set; }
        public string Role { get; set; }
        public string Status { get; set; }
        public string VerificationStatus { get; set; }
        public string RestrictionSummary { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class AccountRestrictionPageViewModel
    {
        public IList<UserAccountRowViewModel> Users { get; set; } = new List<UserAccountRowViewModel>();
        public IList<AccountRestrictionRowViewModel> Restrictions { get; set; } = new List<AccountRestrictionRowViewModel>();
    }

    public class AccountRestrictionRowViewModel
    {
        public string Id { get; set; }
        public string UserId { get; set; }
        public string UserName { get; set; }
        public string Type { get; set; }
        public string Status { get; set; }
        public string Reason { get; set; }
        public string CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public bool CanRevoke { get { return Status == "ACTIVE" && Type != "WARNING" && (!ExpiresAt.HasValue || ExpiresAt.Value > DateTime.Now); } }
    }

    public class StudentWarningInfoViewModel
    {
        public string Id { get; set; }
        public string Reason { get; set; }
        public string Source { get; set; }
        public string SourceLabel { get; set; }
        public DateTime CreatedAt { get; set; }
        public string CreatedAtFormatted { get; set; }
    }

    public class ActiveRestrictionInfoViewModel
    {
        public string Id { get; set; }
        public string Type { get; set; }
        public string TypeLabel { get; set; }
        public bool IsPermanentBan { get; set; }
        public string Reason { get; set; }
        public DateTime CreatedAt { get; set; }
        public string CreatedAtFormatted { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public string ExpiresAtFormatted { get; set; }
        public string RemainingSummary { get; set; }
    }

    public class StudentStandingViewModel
    {
        public string Status { get; set; }
        public int ActiveWarningsCount { get; set; }
        public int ConfirmedNoShowsCount { get; set; }
        public int StrikesCount { get; set; }
        public IList<StudentWarningInfoViewModel> Warnings { get; set; } = new List<StudentWarningInfoViewModel>();
        public ActiveRestrictionInfoViewModel ActiveRestriction { get; set; }
    }

    public class RatingsReviewsViewModel
    {
        public string Filter { get; set; }
        public IList<RatingReviewRowViewModel> Reviews { get; set; } = new List<RatingReviewRowViewModel>();
    }

    public class RatingReviewRowViewModel
    {
        public string Id { get; set; }
        public string BookingId { get; set; }
        public string ItemName { get; set; }
        public string ReviewerName { get; set; }
        public string ReviewedUserName { get; set; }
        public int? ItemRating { get; set; }
        public int? OwnerRating { get; set; }
        public string Review { get; set; }
        public string Status { get; set; }
        public string ReportReason { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class AuditLogRowViewModel
    {
        public string Id { get; set; }
        public string ActorName { get; set; }
        public string Action { get; set; }
        public string EntityType { get; set; }
        public string EntityId { get; set; }
        public string Summary { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}

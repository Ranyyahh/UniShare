using System;
using System.Collections.Generic;

namespace UniShare.Models
{
    /// <summary>Summary values shown above the rentals list.</summary>
    public class RentalSummaryDto
    {
        public int TotalRentals { get; set; }
        public int PendingRequests { get; set; }
        public int ActiveRentals { get; set; }
        public int NeedAttention { get; set; }
        public int OverdueCount { get; set; }
        public int DisputedCount { get; set; }
    }

    /// <summary>Rental fields shared by My Rentals, Rental Requests, and My Listings.</summary>
    public class RentalRecordDto
    {
        public string BookingObjectId { get; set; }
        public string ConversationId { get; set; }
        public string BorrowerId { get; set; }
        public string OwnerId { get; set; }
        public string ItemId { get; set; }
        public string RequestId { get; set; }
        public string ItemName { get; set; }
        public string BorrowerName { get; set; }
        public string BorrowerInitials { get; set; }
        public string BorrowerProgram { get; set; }
        public DateTime RequestDate { get; set; }
        public string RequestDateFormatted { get; set; }
        public DateTime HandoverDate { get; set; }
        public string HandoverAt { get; set; }
        public string ExpectedReturnAt { get; set; }
        public string HandoverScheduleFormatted { get; set; }
        public string Duration { get; set; }
        public decimal RentalFee { get; set; }
        public string RentalFeeFormatted { get; set; }
        public decimal ReplacementValue { get; set; }
        public string Status { get; set; }
        public bool CanManageRequest { get; set; }
        public string Category { get; set; }
        public string BackAction { get; set; }
        public string BackController { get; set; }
        public string OwnerName { get; set; }
        public string OwnerInitials { get; set; }
        public string OwnerProgram { get; set; }
        public string ItemLocation { get; set; }
        public string HandoverLocation { get; set; }
        public string ItemImageUrl { get; set; }
        public string RequestNote { get; set; }
        public double DurationHours { get; set; }
        public decimal HourlyRate { get; set; }
        public string HourlyRateFormatted { get; set; }
        public decimal RateAmount { get; set; }
        public int DurationUnitHours { get; set; } = 1;
        public string RateUnitLabel { get; set; }
        public string RateDisplayFormatted { get; set; }
        public string HandoverDateFormatted { get; set; }
        public string HandoverTimeFormatted { get; set; }
        public DateTime ExpectedReturnDate { get; set; }
        public string ExpectedReturnFormatted { get; set; }
        public int GracePeriodMinutes { get; set; }
        public int GracePeriodSeconds { get; set; }
        public bool OwnerHandoverConfirmed { get; set; }
        public string OwnerHandoverConfirmedAt { get; set; }
        public bool BorrowerHandoverConfirmed { get; set; }
        public string BorrowerHandoverConfirmedAt { get; set; }
        public string DeclineReason { get; set; }
        public string DeclineNote { get; set; }
        public string DeclinedAtFormatted { get; set; }
        public string AcceptedAtFormatted { get; set; }
        public string DisputeCategory { get; set; }
        public string DisputeDescription { get; set; }
        public string DisputeStatus { get; set; }
        public string DisputeSubmittedAtFormatted { get; set; }
        public List<string> DisputeEvidenceUrls { get; set; }
        public bool IsDisputeReporter { get; set; }
        public string DisputeReporterRole { get; set; }
        public string DisputeReporterName { get; set; }
        public string RespondentStatement { get; set; }
        public string RespondentSubmittedAtFormatted { get; set; }
        public List<string> RespondentEvidenceUrls { get; set; }
        public string ReturnedAtFormatted { get; set; }
        public bool OwnerReturnConditionConfirmed { get; set; }
        public string OwnerReturnCondition { get; set; }
        public string OwnerReturnConditionNotes { get; set; }
        public string CompletedAtFormatted { get; set; }
        public string PaymentMethod { get; set; }
        public string PaymentStatus { get; set; }
        public string PaymentStatusLabel { get; set; }
        public decimal RefundedAmount { get; set; }
        public decimal FinalChargedAmount { get; set; }
        public string DisputeCode { get; set; }
        public string DisputeRuling { get; set; }
        public string DisputeResolutionSummary { get; set; }
        public decimal? DamageFineAmount { get; set; }
        public bool IsDamageFineApplied { get; set; }
        public string SettlementType { get; set; }
        public decimal SettlementAmount { get; set; }
        public string SettlementStatus { get; set; }
        public DateTime? SettlementDueAt { get; set; }
        public string SettlementDueAtFormatted { get; set; }
        public List<string> SettlementProofUrls { get; set; }
        public DateTime? SettledAt { get; set; }
        public string SettledAtFormatted { get; set; }
        public bool SettlementEscalated { get; set; }
        public bool PayerSettlementConfirmed { get; set; }
        public bool RecipientSettlementConfirmed { get; set; }
        public bool BorrowerSettlementConfirmed { get; set; }
        public bool LenderSettlementConfirmed { get; set; }
        public bool IsSettlementPayer { get; set; }
        public bool IsSettlementRecipient { get; set; }
        public bool CanSubmitSettlementProof { get; set; }
        public bool CanConfirmSettlementReceived { get; set; }
        public bool CanEscalateSettlement { get; set; }
        public decimal OverdueFeeAmount { get; set; }
        public string OverduePaymentStatus { get; set; }
        public string OverduePaymentProofUrl { get; set; }
        public bool OverduePaymentConfirmed { get; set; }
        public string OverdueProofSubmittedAtFormatted { get; set; }
        public string OverduePaymentSubmittedAtFormatted { get; set; }
        public string OverduePaymentConfirmedAtFormatted { get; set; }
        public decimal PaymentAmount { get; set; }
        public string PaymentPaidAt { get; set; }
        public string PaymentConfirmedAt { get; set; }
        public decimal EstimatedLateFee { get; set; }
        public decimal? FinalLateFee { get; set; }
        public string LateFeeStatus { get; set; }
        public bool CanChoosePayment { get; set; }
        public bool CanConfirmPayment { get; set; }
        public bool CanFinalizeLateFee { get; set; }
        public bool CanReportNoShow { get; set; }
        public bool NoShowReported { get; set; }
        public double? BorrowerRating { get; set; }
        public int BorrowerReviewCount { get; set; }
        public bool CanReviewBorrower { get; set; }
        public bool HasReviewedBorrower { get; set; }
        public int? SubmittedBorrowerRating { get; set; }
        public string SubmittedBorrowerReview { get; set; }
        public string SubmittedBorrowerRatedAtFormatted { get; set; }
    }

    /// <summary>Strongly typed page model for Views/MyRentals/Index.cshtml.</summary>
    public class MyRentalsViewModel
    {
        public RentalSummaryDto Summary { get; set; }
        public List<RentalRecordDto> Rentals { get; set; }
        public List<RentalRecordDto> IncomingRequests { get; set; }

        public MyRentalsViewModel()
        {
            Summary = new RentalSummaryDto();
            Rentals = new List<RentalRecordDto>();
            IncomingRequests = new List<RentalRecordDto>();
        }
    }
}

using System;
using System.Collections.Generic;

namespace UniShare.Models
{
    public class DisputeViewModel
    {
        public string Id { get; set; }
        public string DisputeId { get; set; }
        public string BookingId { get; set; }
        public string ItemName { get; set; }
        public string ItemImageUrl { get; set; }
        public string ReporterName { get; set; }
        public string Reporter
        {
            get => ReporterName;
            set => ReporterName = value;
        }
        public string ReporterId { get; set; }
        public string ReporterRole { get; set; }
        public string RespondentName { get; set; }
        public string Respondent
        {
            get => RespondentName;
            set => RespondentName = value;
        }
        public string RespondentId { get; set; }
        public string RespondentRole { get; set; }
        public string Priority { get; set; }
        public string Status { get; set; }
        public string DateReported { get; set; }
        public string IncidentStatement { get; set; }
        public string Category { get; set; }
        public string AdminNotes { get; set; }
        public decimal ReplacementValue { get; set; }
        public decimal? DamageFineAmount { get; set; }
        public bool IsDamageFineApplied { get; set; }
        public string Adjudication { get; set; }
        public bool HasRulingIssued { get; set; }
        public bool CanResolveCase { get; set; }
        public string PayerUserOid { get; set; }
        public string PayerDisplayName { get; set; }
        public bool HasPayerRestriction { get; set; }
        public string SettlementType { get; set; } = "NONE";
        public decimal SettlementAmount { get; set; }
        public string SettlementStatus { get; set; } = "NOT_REQUIRED";
        public DateTime? SettlementDueAt { get; set; }
        public string SettlementDueAtFormatted { get; set; }
        public IList<string> SettlementProofUrls { get; set; } = new List<string>();
        public bool PayerSettlementConfirmed { get; set; }
        public bool RecipientSettlementConfirmed { get; set; }
        public bool BorrowerSettlementConfirmed { get; set; }
        public bool LenderSettlementConfirmed { get; set; }
        public DateTime? SettledAt { get; set; }
        public string SettledAtFormatted { get; set; }
        public bool SettlementEscalated { get; set; }
        public string SettlementEscalatedAtFormatted { get; set; }
        public IList<string> EvidenceUrls { get; set; } = new List<string>();
    }
}

using System;
using UniShare.Models;

namespace UniShare.Services
{
    public sealed class LateFeeCalculation
    {
        public DateTime DueAt { get; set; }
        public int GraceMinutes { get; set; }
        public double ChargeableMinutes { get; set; }
        public int BillableHours { get; set; }
        public double HourlyRate { get; set; }
        public double Amount { get; set; }
    }

    /// <summary>Shared hourly pricing and fee rounding rules for rental quotes and saved fees.</summary>
    public static class RentalPricing
    {
        public static double GetHourlyRate(ItemRentalDetailsDocument details)
        {
            if (details == null) return 0d;
            if (details.HourlyRate > 0d) return details.HourlyRate;
            var dailyRate = details.PricePerDay > 0d ? details.PricePerDay : details.DailyRate;
            return dailyRate > 0d ? dailyRate / 24d : 0d;
        }

        public static DateTime AddDuration(DateTime start, int durationHours)
        {
            return durationHours == -3 ? start.AddMinutes(3) : start.AddHours(Math.Max(1, durationHours));
        }

        public static double CalculateRentalFee(double hourlyRate, int durationHours)
        {
            var effectiveHours = durationHours == -3 ? (3d / 60d) : durationHours;
            return Math.Round(hourlyRate * effectiveHours, 2, MidpointRounding.AwayFromZero);
        }

        public static LateFeeCalculation CalculateLateFee(double hourlyRate, DateTime handoverAt, int durationHours,
            int graceMinutes, DateTime returnedAt)
        {
            var dueAt = AddDuration(handoverAt, durationHours);
            var grace = Math.Max(0, Math.Min(60, graceMinutes));
            var chargeableMinutes = Math.Max(0d, (returnedAt - dueAt.AddMinutes(grace)).TotalMinutes);
            var billableHours = chargeableMinutes <= 0d ? 0 : (int)Math.Ceiling(chargeableMinutes / 60d);
            return new LateFeeCalculation
            {
                DueAt = dueAt,
                GraceMinutes = grace,
                ChargeableMinutes = chargeableMinutes,
                BillableHours = billableHours,
                HourlyRate = hourlyRate,
                Amount = CalculateRentalFee(hourlyRate, billableHours)
            };
        }
    }
}

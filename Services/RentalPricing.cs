using System;
using System.Globalization;
using UniShare.Models;

namespace UniShare.Services
{
    public sealed class LateFeeCalculation
    {
        public DateTime DueAt { get; set; }
        public int GraceMinutes { get; set; }
        public int GraceSeconds { get; set; }
        public double ChargeableMinutes { get; set; }
        public int BillableHours { get; set; }
        public double HourlyRate { get; set; }
        public double Amount { get; set; }
    }

    /// <summary>Shared hourly pricing and fee rounding rules for rental quotes and saved fees.</summary>
    public static class RentalPricing
    {
        public const int DefaultGraceSeconds = 30;

        public static int GetDurationUnitHours(ItemRentalDetailsDocument details)
        {
            if (details == null) return 1;
            if (details.DurationUnitHours == -3 || (details.DurationUnitHours >= 1 && details.DurationUnitHours <= 24))
                return details.DurationUnitHours;
            if (details.PricingUnitHours == -3 || (details.PricingUnitHours >= 1 && details.PricingUnitHours <= 24))
                return details.PricingUnitHours;
            if (details.Is24HourOnly || string.Equals(details.RentalDurationMode, "24_HOURS", StringComparison.OrdinalIgnoreCase))
                return 24;
            return 1;
        }

        public static decimal GetRateAmount(ItemRentalDetailsDocument details)
        {
            if (details == null) return 0m;
            if (details.RateAmount > 0m)
                return Math.Round(details.RateAmount, 2, MidpointRounding.AwayFromZero);

            var unitHours = GetDurationUnitHours(details);
            var unitSpan = unitHours == -3 ? (3m / 60m) : unitHours;
            if (details.HourlyRate > 0d)
                return Math.Round((decimal)details.HourlyRate * unitSpan, 2, MidpointRounding.AwayFromZero);

            var dailyRate = details.PricePerDay > 0d ? (decimal)details.PricePerDay : (decimal)details.DailyRate;
            return dailyRate > 0m
                ? Math.Round(dailyRate * unitSpan / 24m, 2, MidpointRounding.AwayFromZero)
                : 0m;
        }

        public static double GetHourlyRate(ItemRentalDetailsDocument details)
        {
            if (details == null) return 0d;
            if (details.HourlyRate > 0d) return details.HourlyRate;
            if (details.RateAmount > 0m)
            {
                var unitHours = GetDurationUnitHours(details);
                var unitSpan = unitHours == -3 ? (3d / 60d) : unitHours;
                return (double)details.RateAmount / unitSpan;
            }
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

        public static decimal CalculateRentalFee(decimal rateAmount, int durationUnitHours, int selectedDurationHours)
        {
            if (selectedDurationHours == -3)
            {
                if (durationUnitHours == -3)
                    return Math.Round(rateAmount, 2, MidpointRounding.AwayFromZero);
                var hourly = rateAmount / Math.Max(1, durationUnitHours);
                return Math.Round(hourly * (3m / 60m), 2, MidpointRounding.AwayFromZero);
            }

            var unit = durationUnitHours == -3 ? (3m / 60m) : Math.Max(1, durationUnitHours);
            return Math.Round((selectedDurationHours / unit) * rateAmount, 2, MidpointRounding.AwayFromZero);
        }

        public static string FormatUnitSuffix(int durationUnitHours)
        {
            if (durationUnitHours == -3) return "3 mins";
            return durationUnitHours == 1 ? "hr" : durationUnitHours + " hrs";
        }

        public static string FormatRateDisplay(decimal rateAmount, int durationUnitHours, bool includeTwoDecimals = false)
        {
            var amountText = includeTwoDecimals
                ? rateAmount.ToString("0.00", CultureInfo.InvariantCulture)
                : rateAmount.ToString("0.##", CultureInfo.InvariantCulture);
            return "\u20B1" + amountText + " / " + FormatUnitSuffix(durationUnitHours);
        }

        public static LateFeeCalculation CalculateLateFee(double hourlyRate, DateTime handoverAt, int durationHours,
            int graceSeconds, DateTime returnedAt)
        {
            var dueAt = AddDuration(handoverAt, durationHours);
            var grace = Math.Max(0, Math.Min(3600, graceSeconds));
            var chargeableMinutes = Math.Max(0d, (returnedAt - dueAt.AddSeconds(grace)).TotalMinutes);
            var billableHours = chargeableMinutes <= 0d ? 0 : (int)Math.Ceiling(chargeableMinutes / 60d);
            return new LateFeeCalculation
            {
                DueAt = dueAt,
                GraceMinutes = 0,
                GraceSeconds = grace,
                ChargeableMinutes = chargeableMinutes,
                BillableHours = billableHours,
                HourlyRate = hourlyRate,
                Amount = CalculateRentalFee(hourlyRate, billableHours)
            };
        }
    }
}

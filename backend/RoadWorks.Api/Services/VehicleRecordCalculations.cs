namespace RoadWorks.Api.Services;

internal sealed record VehicleRecordData(
    long Id,
    string RecordType,
    long MachineId,
    string MachineName,
    string MeasurementType,
    long? HireContractId,
    string? RentalVendor,
    DateOnly StartDate,
    DateOnly? EndDate,
    decimal StartingMeter,
    decimal? EndingMeter,
    decimal? RentalAmount,
    decimal? DieselQuantity,
    decimal? DieselRate,
    decimal? DieselCost,
    string? MaintenanceType,
    string? IssueDescription,
    string? WorkPerformed,
    decimal? PartsCost,
    decimal? LabourCost,
    string? Workshop,
    DateOnly? NextServiceDate,
    string? Notes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? BillingBasis,
    decimal? MonthlyRent,
    string? DivisorRule,
    decimal? HourlyRate,
    decimal? KmRate);

internal sealed record VehicleRecordDerived(decimal? MeterUsage, int? RentalDurationDays, decimal? DieselEfficiency, decimal? ContractRentalCost, decimal? TotalOperatingCost);

internal static class VehicleRecordCalculator
{
    public static VehicleRecordDerived Calculate(VehicleRecordData data)
    {
        decimal? meterUsage = data.EndingMeter is decimal ending ? ending - data.StartingMeter : null;
        int? duration = data.EndDate is DateOnly end ? end.DayNumber - data.StartDate.DayNumber + 1 : null;
        decimal? dieselEfficiency = meterUsage is decimal usage && data.DieselQuantity is > 0
            ? usage / data.DieselQuantity.Value
            : null;
        var contractCost = ContractCost(data, meterUsage, duration);
        var baseCost = contractCost ?? data.RentalAmount;
        decimal? totalOperatingCost = baseCost.HasValue || data.DieselCost.HasValue
            ? (baseCost ?? 0) + (data.DieselCost ?? 0)
            : null;
        return new(meterUsage, duration, dieselEfficiency, contractCost, totalOperatingCost);
    }

    private static decimal? ContractCost(VehicleRecordData data, decimal? meterUsage, int? duration)
    {
        if (data.HireContractId is null) return null;
        return data.BillingBasis switch
        {
            "MONTHLY" => data.MonthlyRent,
            "DAILY" when data.MonthlyRent.HasValue && duration.HasValue => data.MonthlyRent.Value * duration.Value / (data.DivisorRule == "FIXED_30" ? 30 : DateTime.DaysInMonth(data.StartDate.Year, data.StartDate.Month)),
            "HOURLY" when data.HourlyRate.HasValue && meterUsage.HasValue => data.HourlyRate.Value * meterUsage.Value,
            "KM" when data.KmRate.HasValue && meterUsage.HasValue => data.KmRate.Value * meterUsage.Value,
            _ => data.MonthlyRent
        };
    }
}

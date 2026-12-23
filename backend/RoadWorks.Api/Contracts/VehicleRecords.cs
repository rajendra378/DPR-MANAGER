namespace RoadWorks.Api.Contracts;

/// <summary>Creates or updates a maintenance or rental-usage vehicle record.</summary>
public sealed record VehicleRecordRequest(
    string? RecordType,
    long MachineId,
    long? HireContractId,
    DateOnly? StartDate,
    DateOnly? EndDate,
    decimal? StartingMeter,
    decimal? EndingMeter,
    decimal? RentalAmount,
    decimal? DieselQuantity,
    decimal? DieselRate,
    decimal? DieselCost,
    string? MaintenanceType = null,
    string? IssueDescription = null,
    string? WorkPerformed = null,
    decimal? PartsCost = null,
    decimal? LabourCost = null,
    string? Workshop = null,
    DateOnly? NextServiceDate = null,
    string? Notes = null);

/// <summary>Existing hire-contract option for a selected vehicle.</summary>
public sealed record VehicleContractLookup(long Id, long MachineId, string VendorName, DateOnly StartDate, DateOnly? EndDate, decimal MonthlyRent, string BillingBasis);

/// <summary>A vehicle record with calculated usage and operating values.</summary>
public sealed record VehicleRecordResponse(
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
    decimal? MeterUsage,
    int? RentalDurationDays,
    decimal? RentalAmount,
    decimal? DieselQuantity,
    decimal? DieselRate,
    decimal? DieselCost,
    decimal? DieselEfficiency,
    decimal? ContractRentalCost,
    decimal? TotalOperatingCost,
    string? MaintenanceType,
    string? IssueDescription,
    string? WorkPerformed,
    decimal? PartsCost,
    decimal? LabourCost,
    string? Workshop,
    DateOnly? NextServiceDate,
    string? Notes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>A filtered vehicle-record list with calculated totals.</summary>
public sealed record VehicleRecordListResponse(IReadOnlyList<VehicleRecordResponse> Items, decimal TotalOperatingCost, int ActiveRentalCount);

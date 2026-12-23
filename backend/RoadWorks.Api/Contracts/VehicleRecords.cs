namespace RoadWorks.Api.Contracts;

/// <summary>Creates or updates one maintenance or rental-usage vehicle record.</summary>
public sealed record VehicleRecordRequest(
    string? RecordType,
    long MachineId,
    DateOnly? MaintenanceDate,
    DateOnly? EndDate,
    decimal? RentalAmount,
    string? MaintenanceType = null,
    string? IssueDescription = null,
    string? WorkPerformed = null,
    decimal? PartsCost = null,
    decimal? LabourCost = null,
    string? Workshop = null,
    string? Notes = null);

/// <summary>A vehicle record with only the fields relevant to its record type.</summary>
public sealed record VehicleRecordResponse(
    long Id,
    string RecordType,
    long MachineId,
    string MachineName,
    DateOnly? MaintenanceDate,
    DateOnly? RegisteredStartDate,
    DateOnly? EndDate,
    decimal? RentalAmount,
    string? MaintenanceType,
    string? IssueDescription,
    string? WorkPerformed,
    decimal? PartsCost,
    decimal? LabourCost,
    string? Workshop,
    string? Notes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>A filtered vehicle-record list with simple calculated totals.</summary>
public sealed record VehicleRecordListResponse(IReadOnlyList<VehicleRecordResponse> Items, decimal TotalAmount, int ActiveRentalCount);

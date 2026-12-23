namespace RoadWorks.Api.Services;

internal sealed record VehicleRecordData(
    long Id,
    string RecordType,
    long MachineId,
    string MachineName,
    DateOnly RecordDate,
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

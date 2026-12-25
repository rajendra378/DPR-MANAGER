namespace RoadWorks.Api.Contracts;

/// <summary>Creates or updates one labour attendance and cost record.</summary>
public sealed record LabourRecordRequest(
    DateOnly? LabourDate,
    long? ProjectId,
    long? PersonId,
    string? LabourCategory,
    string? AttendanceStatus,
    decimal Quantity,
    string? Unit,
    decimal Rate,
    string? PaymentStatus,
    string? Notes = null);

/// <summary>A labour record with non-sensitive person and project labels.</summary>
public sealed record LabourRecordResponse(
    long Id,
    DateOnly LabourDate,
    long ProjectId,
    string ProjectName,
    long? PersonId,
    string? PersonName,
    string? LabourCategory,
    string AttendanceStatus,
    decimal Quantity,
    string Unit,
    decimal Rate,
    decimal TotalAmount,
    string PaymentStatus,
    string? Notes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>A filtered labour-record list with C#-calculated totals.</summary>
public sealed record LabourRecordListResponse(
    IReadOnlyList<LabourRecordResponse> Items,
    decimal TotalAmount,
    decimal TotalQuantity);

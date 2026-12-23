namespace RoadWorks.Api.Contracts;

/// <summary>Requests one of the approved read-only reports.</summary>
public sealed record ReportRequest(
    string? Prompt,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    long? MachineId = null,
    long? ProjectId = null,
    decimal? DieselRate = null);

/// <summary>Describes one column in an approved report result.</summary>
public sealed record ReportColumn(string Key, string Label);

/// <summary>Contains the structured result of an approved read-only report.</summary>
public sealed record ReportResponse(
    string ReportType,
    string Title,
    string Summary,
    IReadOnlyList<ReportColumn> Columns,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows,
    DateOnly FromDate,
    DateOnly ToDate);

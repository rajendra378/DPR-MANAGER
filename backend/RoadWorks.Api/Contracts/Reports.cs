namespace RoadWorks.Api.Contracts;

/// <summary>Names of the deterministic, read-only report types supported by the planner.</summary>
public static class ReportTypes
{
    public const string DieselByVehicle = "DIESEL_BY_VEHICLE";
    public const string WorkByVehicle = "WORK_BY_VEHICLE";
    public const string ProjectSummary = "PROJECT_SUMMARY";
    public const string LabourCost = "LABOUR_COST";
    public const string ExpenseSummary = "EXPENSE_SUMMARY";
    public const string Maintenance = "MAINTENANCE";
    public const string DieselEfficiency = "DIESEL_EFFICIENCY";
    public const string MaintenanceCost = "MAINTENANCE_COST";
    public const string ActiveRentedVehicles = "ACTIVE_RENTED_VEHICLES";
    public const string RentalUsage = "RENTAL_USAGE";
    public const string MaintenanceHistory = "MAINTENANCE_HISTORY";
}

/// <summary>Requests one of the approved read-only reports.</summary>
public sealed record ReportRequest(
    string? Prompt,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    long? MachineId = null,
    long? ProjectId = null,
    decimal? DieselRate = null,
    string? Category = null,
    long? PersonId = null,
    string? PaymentStatus = null);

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

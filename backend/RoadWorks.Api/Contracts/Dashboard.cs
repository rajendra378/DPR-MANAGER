namespace RoadWorks.Api.Contracts;

/// <summary>Read-only operational totals used by the dashboard summary cards.</summary>
public sealed record DashboardSummaryResponse(
    DateOnly AsOfDate,
    DateOnly MonthStart,
    long TodayDprCount,
    long ActiveVehicleCount,
    decimal DieselUsedTodayLitres,
    decimal MonthExpenseTotal,
    long ActiveRentalUsageCount,
    long MaintenanceRecordsThisMonth);

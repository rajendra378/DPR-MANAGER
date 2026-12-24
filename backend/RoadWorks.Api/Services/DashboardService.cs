using System.Data;
using Npgsql;
using RoadWorks.Api.Contracts;

namespace RoadWorks.Api.Services;

public interface IDashboardService
{
    Task<DashboardSummaryResponse> Summary(CancellationToken ct);
}

public sealed class DashboardService(NpgsqlDataSource source) : IDashboardService
{
    public async Task<DashboardSummaryResponse> Summary(CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await using (var readOnly = Command(connection, transaction, "SET TRANSACTION READ ONLY"))
            await readOnly.ExecuteNonQueryAsync(ct);

        await using var command = Command(connection, transaction, """
            SELECT
                (SELECT COUNT(*) FROM daily_reports WHERE report_date=$1) todayDprCount,
                (SELECT COUNT(*)
                   FROM machines m
                   JOIN companies c USING(company_id)
                  WHERE m.active AND c.active) activeVehicleCount,
                (SELECT COALESCE(SUM(quantity_litres),0)
                   FROM diesel_issues
                  WHERE issue_date=$1) dieselUsedTodayLitres,
                (SELECT COALESCE(SUM(amount),0)
                   FROM expenses
                  WHERE expense_date >= $2 AND expense_date <= $1) monthExpenseTotal,
                (SELECT COUNT(*)
                   FROM vehicle_records
                  WHERE record_type='RENTAL_USAGE' AND end_date IS NULL) activeRentalUsageCount,
                (SELECT COUNT(*)
                   FROM vehicle_records
                  WHERE record_type='MAINTENANCE'
                    AND start_date >= $2 AND start_date <= $1) maintenanceRecordsThisMonth
            """, today, monthStart);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) throw new InvalidOperationException("Dashboard summary could not be read.");
        var result = new DashboardSummaryResponse(
            today,
            monthStart,
            reader.GetInt64(0),
            reader.GetInt64(1),
            reader.GetFieldValue<decimal>(2),
            reader.GetFieldValue<decimal>(3),
            reader.GetInt64(4),
            reader.GetInt64(5));
        await reader.DisposeAsync();
        await transaction.CommitAsync(ct);
        return result;
    }

    private static NpgsqlCommand Command(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, params object?[] args)
    {
        var command = new NpgsqlCommand(sql, connection) { Transaction = transaction };
        foreach (var value in args) command.Parameters.Add(new NpgsqlParameter { Value = value ?? DBNull.Value });
        return command;
    }
}

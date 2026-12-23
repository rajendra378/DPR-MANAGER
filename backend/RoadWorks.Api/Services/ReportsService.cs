using System.Data;
using System.Globalization;
using Npgsql;
using RoadWorks.Api.Contracts;

namespace RoadWorks.Api.Services;

public interface IReportsService
{
    Task<ReportResponse> Generate(ReportRequest request, CancellationToken ct);
}

public sealed class ReportsService(NpgsqlDataSource source) : IReportsService
{
    private const string DieselByVehicle = ReportTypes.DieselByVehicle;
    private const string WorkByVehicle = ReportTypes.WorkByVehicle;
    private const string ProjectSummary = ReportTypes.ProjectSummary;
    private const string LabourCost = ReportTypes.LabourCost;
    private const string ExpenseSummary = ReportTypes.ExpenseSummary;
    private const string Maintenance = ReportTypes.Maintenance;
    private const string DieselEfficiency = ReportTypes.DieselEfficiency;

    private sealed record PlannedReport(string Type, string Title);

    public async Task<ReportResponse> Generate(ReportRequest request, CancellationToken ct)
    {
        var plan = Plan(request.Prompt);
        var (fromDate, toDate) = ResolveDates(request);
        Require(toDate >= fromDate, "To date cannot be before From date.");
        Require(toDate.DayNumber - fromDate.DayNumber <= 366, "Date range cannot exceed 367 days.");
        Require(request.DieselRate is null or >= 0, "Diesel rate must be null or non-negative.");
        Require(request.Category is null || request.Category.Length <= 100, "Category must be at most 100 characters.");

        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await using (var readOnly = Command(connection, transaction, "SET TRANSACTION READ ONLY"))
            await readOnly.ExecuteNonQueryAsync(ct);

        if (request.MachineId is long machineId)
        {
            Require(machineId > 0, "MachineId must be a positive vehicle id.");
            await EnsureExists(connection, transaction, "SELECT EXISTS(SELECT 1 FROM machines WHERE machine_id=$1)", "MachineId does not identify a registered vehicle.", ct, machineId);
        }
        if (request.ProjectId is long projectId)
        {
            Require(projectId > 0, "ProjectId must be a positive project id.");
            await EnsureExists(connection, transaction, "SELECT EXISTS(SELECT 1 FROM projects WHERE project_id=$1)", "ProjectId does not identify a registered project.", ct, projectId);
        }

        var columns = Columns(plan.Type, request.DieselRate.HasValue);
        var rows = plan.Type switch
        {
            DieselByVehicle => await DieselRows(connection, transaction, fromDate, toDate, request.MachineId, request.DieselRate, ct),
            WorkByVehicle => await WorkRows(connection, transaction, fromDate, toDate, request.MachineId, ct),
            ProjectSummary => await ProjectRows(connection, transaction, fromDate, toDate, request.ProjectId, ct),
            DieselEfficiency => await DieselEfficiencyRows(connection, transaction, fromDate, toDate, request.MachineId, ct),
            ExpenseSummary => await ExpenseRows(connection, transaction, fromDate, toDate, request.ProjectId, request.Category, ct),
            LabourCost => throw new ArgumentException("Labour cost reports are not available because the current data model has no worker salary or labour-cost data."),
            Maintenance => throw new ArgumentException("Maintenance reports are not available because the current data model has no maintenance amount and date data."),
            _ => throw new InvalidOperationException("The report planner returned an unsupported report type.")
        };

        var summary = BuildSummary(plan.Type, rows, request.DieselRate);
        await transaction.CommitAsync(ct);
        return new(plan.Type, plan.Title, summary, columns, ToReadOnly(rows), fromDate, toDate);
    }

    private static PlannedReport Plan(string? prompt)
    {
        Text(prompt, "Prompt", 500);
        var normalized = prompt!.Trim().ToLowerInvariant();
        if (normalized.Contains("efficiency") || (normalized.Contains("diesel") && normalized.Contains("working") && normalized.Contains("hour")))
            return new(DieselEfficiency, "Diesel efficiency by vehicle");
        if (normalized.Contains("labour") || normalized.Contains("labor") || normalized.Contains("salary") || normalized.Contains("worker"))
            return new(LabourCost, "Labour cost report");
        if (normalized.Contains("maintenance") || normalized.Contains("repair"))
            return new(Maintenance, "Vehicle maintenance report");
        if (normalized.Contains("expense") || normalized.Contains("expenses"))
            return new(ExpenseSummary, "Expense summary");
        if (normalized.Contains("diesel") || normalized.Contains("fuel") || normalized.Contains("litre") || normalized.Contains("liter"))
            return new(DieselByVehicle, "Diesel consumed by vehicle");
        if (normalized.Contains("working") || normalized.Contains("hours") || normalized.Contains("kilometre") || normalized.Contains("kilometer") || normalized.Contains("trips"))
            return new(WorkByVehicle, "Working quantity and trips by vehicle");
        if (normalized.Contains("project") || normalized.Contains("dpr summary") || normalized.Contains("daily report"))
            return new(ProjectSummary, "Project DPR summary");
        throw new ArgumentException("I could not understand that report request. Try diesel by vehicle, diesel efficiency, working hours and trips by vehicle, or project DPR summary.");
    }

    private static (DateOnly FromDate, DateOnly ToDate) ResolveDates(ReportRequest request)
    {
        var toDate = request.ToDate ?? DateOnly.FromDateTime(DateTime.Today);
        var fromDate = request.FromDate ?? new DateOnly(toDate.Year, toDate.Month, 1);
        return (fromDate, toDate);
    }

    private static IReadOnlyList<ReportColumn> Columns(string type, bool includeCost)
        => type switch
        {
            DieselByVehicle when includeCost => new[]
            {
                new ReportColumn("vehicle", "Vehicle"),
                new ReportColumn("company", "Company"),
                new ReportColumn("totalLitres", "Total litres"),
                new ReportColumn("estimatedCost", "Estimated cost")
            },
            DieselByVehicle => new[]
            {
                new ReportColumn("vehicle", "Vehicle"),
                new ReportColumn("company", "Company"),
                new ReportColumn("totalLitres", "Total litres")
            },
            WorkByVehicle => new[]
            {
                new ReportColumn("vehicle", "Vehicle"),
                new ReportColumn("company", "Company"),
                new ReportColumn("measurementUnit", "Unit"),
                new ReportColumn("totalWorkingQuantity", "Working quantity"),
                new ReportColumn("workingDays", "Working days"),
                new ReportColumn("trips", "Trips")
            },
            ProjectSummary => new[]
            {
                new ReportColumn("project", "Project"),
                new ReportColumn("dprCount", "DPRs"),
                new ReportColumn("vehicleCount", "Vehicles"),
                new ReportColumn("workingDays", "Working days"),
                new ReportColumn("trips", "Trips")
            },
            DieselEfficiency => new[]
            {
                new ReportColumn("vehicle", "Vehicle"),
                new ReportColumn("company", "Company"),
                new ReportColumn("measurementUnit", "Unit"),
                new ReportColumn("workingQuantity", "Working quantity"),
                new ReportColumn("totalLitres", "Total litres"),
                new ReportColumn("efficiency", "Unit per litre")
            },
            ExpenseSummary => new[]
            {
                new ReportColumn("category", "Category"),
                new ReportColumn("project", "Project"),
                new ReportColumn("totalAmount", "Total expense"),
                new ReportColumn("expenseCount", "Expenses")
            },
            _ => Array.Empty<ReportColumn>()
        };

    private static async Task<List<Dictionary<string, object?>>> DieselRows(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        DateOnly fromDate,
        DateOnly toDate,
        long? machineId,
        decimal? dieselRate,
        CancellationToken ct)
    {
        const string sql = """
            SELECT m.machine_name_or_number vehicle,
                   c.company_name company,
                   SUM(i.quantity_litres) totalLitres
            FROM diesel_issues i
            JOIN machines m ON m.machine_id=i.machine_id
            JOIN companies c ON c.company_id=i.company_id
            WHERE i.issue_date BETWEEN $1 AND $2
              AND ($3::bigint IS NULL OR i.machine_id=$3)
            GROUP BY m.machine_id,m.machine_name_or_number,c.company_id,c.company_name
            ORDER BY totalLitres DESC,vehicle,company
            """;
        var rows = await ReadRows(connection, transaction, sql, new[] { "vehicle", "company", "totalLitres" }, ct, fromDate, toDate, machineId);
        if (dieselRate is decimal rate)
            foreach (var row in rows)
                row["estimatedCost"] = DecimalValue(row, "totalLitres") * rate;
        return rows;
    }

    private static async Task<List<Dictionary<string, object?>>> DieselEfficiencyRows(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        DateOnly fromDate,
        DateOnly toDate,
        long? machineId,
        CancellationToken ct)
    {
        const string sql = """
            SELECT m.machine_id machineId,
                   m.machine_name_or_number vehicle,
                   c.company_name company,
                   m.measurement_type measurementUnit,
                   i.quantity_litres dieselLitres,
                   NULL::numeric workingQuantity
            FROM diesel_issues i
            JOIN machines m ON m.machine_id=i.machine_id
            JOIN companies c ON c.company_id=i.company_id
            WHERE i.issue_date BETWEEN $1 AND $2
              AND ($3::bigint IS NULL OR i.machine_id=$3)
            UNION ALL
            SELECT m.machine_id machineId,
                   m.machine_name_or_number vehicle,
                   c.company_name company,
                   m.measurement_type measurementUnit,
                   NULL::numeric dieselLitres,
                   e.derived_hours_or_km workingQuantity
            FROM machine_shift_summaries s
            JOIN machine_daily_summaries d ON d.daily_summary_id=s.daily_summary_id
            JOIN machines m ON m.machine_id=s.machine_id
            JOIN companies c ON c.company_id=d.company_id
            JOIN company_work_entries e ON e.summary_id=s.summary_id AND e.work_status='WORKING'
            WHERE s.report_date BETWEEN $1 AND $2
              AND ($3::bigint IS NULL OR s.machine_id=$3)
            """;
        var rawRows = await ReadRows(connection, transaction, sql, new[] { "machineId", "vehicle", "company", "measurementUnit", "dieselLitres", "workingQuantity" }, ct, fromDate, toDate, machineId);
        return rawRows
            .GroupBy(row => Convert.ToInt64(row["machineId"], CultureInfo.InvariantCulture))
            .Select(group =>
            {
                var first = group.First();
                var litres = group.Sum(row => DecimalValue(row, "dieselLitres"));
                var workingQuantity = group.Sum(row => DecimalValue(row, "workingQuantity"));
                return new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["vehicle"] = first["vehicle"],
                    ["company"] = first["company"],
                    ["measurementUnit"] = first["measurementUnit"],
                    ["workingQuantity"] = workingQuantity,
                    ["totalLitres"] = litres,
                    ["efficiency"] = litres > 0 && workingQuantity > 0 ? workingQuantity / litres : null
                };
            })
            .Where(row => DecimalValue(row, "totalLitres") > 0)
            .OrderByDescending(row => row["efficiency"] is null ? -1m : DecimalValue(row, "efficiency"))
            .ThenBy(row => row["vehicle"]?.ToString())
            .ToList();
    }

    private static async Task<List<Dictionary<string, object?>>> ExpenseRows(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        DateOnly fromDate,
        DateOnly toDate,
        long? projectId,
        string? category,
        CancellationToken ct)
    {
        const string sql = """
            SELECT e.category,
                   COALESCE(p.project_name,'General') project,
                   e.amount
            FROM expenses e
            LEFT JOIN projects p ON p.project_id=e.project_id
            WHERE e.expense_date BETWEEN $1 AND $2
              AND ($3::bigint IS NULL OR e.project_id=$3)
              AND ($4::text IS NULL OR e.category=$4)
            ORDER BY e.expense_date,e.expense_id
            """;
        var rawRows = await ReadRows(connection, transaction, sql, new[] { "category", "project", "amount" }, ct, fromDate, toDate, projectId, category);
        return rawRows
            .GroupBy(row => new { Category = row["category"]?.ToString() ?? "Uncategorized", Project = row["project"]?.ToString() ?? "General" })
            .Select(group => new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["category"] = group.Key.Category,
                ["project"] = group.Key.Project,
                ["totalAmount"] = group.Sum(row => DecimalValue(row, "amount")),
                ["expenseCount"] = group.Count()
            })
            .OrderByDescending(row => DecimalValue(row, "totalAmount"))
            .ThenBy(row => row["category"]?.ToString())
            .ThenBy(row => row["project"]?.ToString())
            .ToList();
    }

    private static Task<List<Dictionary<string, object?>>> WorkRows(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        DateOnly fromDate,
        DateOnly toDate,
        long? machineId,
        CancellationToken ct)
    {
        const string sql = """
            WITH entry_totals AS (
                SELECT e.summary_id,
                       COALESCE(SUM(e.derived_hours_or_km),0) totalWorkingQuantity
                FROM company_work_entries e
                WHERE e.work_status='WORKING'
                GROUP BY e.summary_id
            )
            SELECT m.machine_name_or_number vehicle,
                   c.company_name company,
                   m.measurement_type measurementUnit,
                   COALESCE(SUM(et.totalWorkingQuantity),0) totalWorkingQuantity,
                   COALESCE(SUM(s.working_day),0) workingDays,
                   COALESCE(SUM(s.total_trips),0) trips
            FROM machine_shift_summaries s
            JOIN machine_daily_summaries d ON d.daily_summary_id=s.daily_summary_id
            JOIN machines m ON m.machine_id=s.machine_id
            JOIN companies c ON c.company_id=d.company_id
            LEFT JOIN entry_totals et ON et.summary_id=s.summary_id
            WHERE s.report_date BETWEEN $1 AND $2
              AND ($3::bigint IS NULL OR s.machine_id=$3)
            GROUP BY m.machine_id,m.machine_name_or_number,m.measurement_type,c.company_id,c.company_name
            ORDER BY totalWorkingQuantity DESC,vehicle,company
            """;
        return ReadRows(connection, transaction, sql, new[] { "vehicle", "company", "measurementUnit", "totalWorkingQuantity", "workingDays", "trips" }, ct, fromDate, toDate, machineId);
    }

    private static Task<List<Dictionary<string, object?>>> ProjectRows(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        DateOnly fromDate,
        DateOnly toDate,
        long? projectId,
        CancellationToken ct)
    {
        const string sql = """
            WITH report_totals AS (
                SELECT r.report_id,
                       r.project_id,
                       COUNT(DISTINCT d.machine_id) vehicleCount,
                       COALESCE(SUM(s.working_day),0) workingDays,
                       COALESCE(SUM(s.total_trips),0) trips
                FROM daily_reports r
                LEFT JOIN machine_daily_summaries d ON d.report_id=r.report_id
                LEFT JOIN machine_shift_summaries s ON s.daily_summary_id=d.daily_summary_id
                WHERE r.report_date BETWEEN $1 AND $2
                  AND ($3::bigint IS NULL OR r.project_id=$3)
                GROUP BY r.report_id,r.project_id
            )
            SELECT p.project_name project,
                   COUNT(rt.report_id) dprCount,
                   COALESCE(SUM(rt.vehicleCount),0) vehicleCount,
                   COALESCE(SUM(rt.workingDays),0) workingDays,
                   COALESCE(SUM(rt.trips),0) trips
            FROM report_totals rt
            JOIN projects p ON p.project_id=rt.project_id
            GROUP BY p.project_id,p.project_name
            ORDER BY p.project_name
            """;
        return ReadRows(connection, transaction, sql, new[] { "project", "dprCount", "vehicleCount", "workingDays", "trips" }, ct, fromDate, toDate, projectId);
    }

    private static async Task<List<Dictionary<string, object?>>> ReadRows(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        IReadOnlyList<string> keys,
        CancellationToken ct,
        params object?[] args)
    {
        await using var command = Command(connection, transaction, sql, args);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rows = new List<Dictionary<string, object?>>();
        while (await reader.ReadAsync(ct))
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var i = 0; i < keys.Count; i++)
                row[keys[i]] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    private static IReadOnlyList<IReadOnlyDictionary<string, object?>> ToReadOnly(IEnumerable<Dictionary<string, object?>> rows)
        => rows.Select(row => (IReadOnlyDictionary<string, object?>)row).ToArray();

    private static string BuildSummary(string type, IReadOnlyList<Dictionary<string, object?>> rows, decimal? dieselRate)
    {
        return type switch
        {
            DieselByVehicle => dieselRate is decimal rate
                ? $"{rows.Count} vehicle(s), {Number(rows.Sum(row => DecimalValue(row, "totalLitres")))} litres, estimated cost {Number(rows.Sum(row => DecimalValue(row, "estimatedCost")))} at {Number(rate)} per litre."
                : $"{rows.Count} vehicle(s), {Number(rows.Sum(row => DecimalValue(row, "totalLitres")))} litres consumed.",
            WorkByVehicle => $"{rows.Count} vehicle(s), {Number(rows.Sum(row => DecimalValue(row, "totalWorkingQuantity")))} total working quantity, {Number(rows.Sum(row => DecimalValue(row, "workingDays")))} working days and {Number(rows.Sum(row => DecimalValue(row, "trips")))} trips.",
            ProjectSummary => $"{rows.Count} project(s), {Number(rows.Sum(row => DecimalValue(row, "dprCount")))} DPRs, {Number(rows.Sum(row => DecimalValue(row, "vehicleCount")))} vehicle entries, {Number(rows.Sum(row => DecimalValue(row, "workingDays")))} working days and {Number(rows.Sum(row => DecimalValue(row, "trips")))} trips.",
            DieselEfficiency => $"{rows.Count} vehicle(s), {Number(rows.Sum(row => DecimalValue(row, "workingQuantity")))} working quantity and {Number(rows.Sum(row => DecimalValue(row, "totalLitres")))} litres. Efficiency is calculated as the vehicle unit per litre where both values are available.",
            ExpenseSummary => $"{rows.Count} category/project group(s), total expense {Number(rows.Sum(row => DecimalValue(row, "totalAmount")))}.",
            _ => "Report generated."
        };
    }

    private static decimal DecimalValue(IReadOnlyDictionary<string, object?> row, string key)
        => row.TryGetValue(key, out var value) && value is not null ? Convert.ToDecimal(value, CultureInfo.InvariantCulture) : 0m;

    private static string Number(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static async Task EnsureExists(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, string message, CancellationToken ct, params object?[] args)
    {
        await using var command = Command(connection, transaction, sql, args);
        Require(Convert.ToBoolean(await command.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture), message);
    }

    private static NpgsqlCommand Command(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, params object?[] args)
    {
        var command = new NpgsqlCommand(sql, connection) { Transaction = transaction };
        foreach (var value in args) command.Parameters.Add(new NpgsqlParameter { Value = value ?? DBNull.Value });
        return command;
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new ArgumentException(message);
    }

    private static void Text(string? value, string field, int max)
    {
        Require(!string.IsNullOrWhiteSpace(value) && value.Length <= max, $"{field} is required (maximum {max} characters).");
    }
}

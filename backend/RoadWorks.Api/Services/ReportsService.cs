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
    private const string MaintenanceCost = ReportTypes.MaintenanceCost;
    private const string ActiveRentedVehicles = ReportTypes.ActiveRentedVehicles;
    private const string RentalUsage = ReportTypes.RentalUsage;
    private const string MaintenanceHistory = ReportTypes.MaintenanceHistory;

    private sealed record PlannedReport(string Type, string Title, string LabourGrouping = "PROJECT", string? LabourPaymentStatus = null);

    public async Task<ReportResponse> Generate(ReportRequest request, CancellationToken ct)
    {
        var plan = Plan(request.Prompt);
        var (fromDate, toDate) = ResolveDates(request);
        Require(toDate >= fromDate, "To date cannot be before From date.");
        Require(toDate.DayNumber - fromDate.DayNumber <= 366, "Date range cannot exceed 367 days.");
        Require(request.DieselRate is null or >= 0, "Diesel rate must be null or non-negative.");
        Require(request.Category is null || request.Category.Length <= 100, "Category must be at most 100 characters.");
        Require(request.PersonId is null or > 0, "PersonId must be a positive person id.");
        var paymentStatus = NormalizePaymentStatus(request.PaymentStatus);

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
        if (request.PersonId is long personId)
            await EnsureExists(connection, transaction, "SELECT EXISTS(SELECT 1 FROM persons WHERE person_id=$1 AND active)", "PersonId does not identify an active staff person.", ct, personId);

        var columns = Columns(plan, request.DieselRate.HasValue);
        var rows = plan.Type switch
        {
            DieselByVehicle => await DieselRows(connection, transaction, fromDate, toDate, request.MachineId, request.DieselRate, ct),
            WorkByVehicle => await WorkRows(connection, transaction, fromDate, toDate, request.MachineId, ct),
            ProjectSummary => await ProjectRows(connection, transaction, fromDate, toDate, request.ProjectId, ct),
            DieselEfficiency => await DieselEfficiencyRows(connection, transaction, fromDate, toDate, request.MachineId, ct),
            ExpenseSummary => await ExpenseRows(connection, transaction, fromDate, toDate, request.ProjectId, request.Category, ct),
            LabourCost => await LabourRows(connection, transaction, fromDate, toDate, request.ProjectId, request.PersonId, request.Category, paymentStatus ?? plan.LabourPaymentStatus, plan.LabourGrouping, ct),
            MaintenanceCost => await MaintenanceCostRows(connection, transaction, fromDate, toDate, request.MachineId, ct),
            ActiveRentedVehicles => await ActiveRentalRows(connection, transaction, request.MachineId, ct),
            RentalUsage => await RentalUsageRows(connection, transaction, fromDate, toDate, request.MachineId, ct),
            MaintenanceHistory => await MaintenanceHistoryRows(connection, transaction, fromDate, toDate, request.MachineId, ct),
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
        {
            var grouping = normalized.Contains("worker") || normalized.Contains("staff") || normalized.Contains("person") ? "PERSON" : normalized.Contains("categor") ? "CATEGORY" : "PROJECT";
            var paymentStatus = normalized.Contains("unpaid") ? "UNPAID" : normalized.Contains("partially paid") ? "PARTIALLY_PAID" : normalized.Contains("paid") ? "PAID" : null;
            var title = grouping switch { "PERSON" => "Labour cost by worker", "CATEGORY" => "Labour cost by category", _ => "Labour cost by project" };
            return new(LabourCost, title, grouping, paymentStatus);
        }
        if ((normalized.Contains("active") || normalized.Contains("current")) && (normalized.Contains("rental") || normalized.Contains("rented")))
            return new(ActiveRentedVehicles, "Active rented vehicles");
        if (normalized.Contains("maintenance") && (normalized.Contains("cost") || normalized.Contains("expense")))
            return new(MaintenanceCost, "Maintenance cost by vehicle");
        if (normalized.Contains("maintenance") || normalized.Contains("repair"))
            return new(MaintenanceHistory, "Maintenance history");
        if (normalized.Contains("rental") || normalized.Contains("rented"))
            return new(RentalUsage, "Rental usage by vehicle");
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

    private static IReadOnlyList<ReportColumn> Columns(PlannedReport plan, bool includeCost)
        => plan.Type switch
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
            LabourCost => new[]
            {
                new ReportColumn("group", "Project / worker / category"),
                new ReportColumn("totalAmount", "Total labour cost"),
                new ReportColumn("totalQuantity", "Total quantity"),
                new ReportColumn("recordCount", "Labour records"),
                new ReportColumn("paidAmount", "Paid amount/status"),
                new ReportColumn("partiallyPaidAmount", "Partially paid"),
                new ReportColumn("unpaidAmount", "Unpaid amount")
            },
            MaintenanceCost => new[]
            {
                new ReportColumn("vehicle", "Vehicle"),
                new ReportColumn("maintenanceType", "Maintenance type"),
                new ReportColumn("totalPartsCost", "Parts cost"),
                new ReportColumn("totalLabourCost", "Labour cost"),
                new ReportColumn("totalCost", "Total cost"),
                new ReportColumn("recordCount", "Records")
            },
            ActiveRentedVehicles => new[]
            {
                new ReportColumn("vehicle", "Vehicle"),
                new ReportColumn("startDate", "Start date"),
                new ReportColumn("rentalAmount", "Rental amount"),
                new ReportColumn("notes", "Notes")
            },
            RentalUsage => new[]
            {
                new ReportColumn("vehicle", "Vehicle"),
                new ReportColumn("recordCount", "Records"),
                new ReportColumn("rentalAmount", "Rental amount")
            },
            MaintenanceHistory => new[]
            {
                new ReportColumn("startDate", "Date"),
                new ReportColumn("vehicle", "Vehicle"),
                new ReportColumn("maintenanceType", "Maintenance type"),
                new ReportColumn("issueDescription", "Issue"),
                new ReportColumn("workPerformed", "Work performed"),
                new ReportColumn("partsCost", "Parts cost"),
                new ReportColumn("labourCost", "Labour cost"),
                new ReportColumn("totalCost", "Total cost"),
                new ReportColumn("workshop", "Workshop")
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

    private static async Task<List<Dictionary<string, object?>>> LabourRows(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        DateOnly fromDate,
        DateOnly toDate,
        long? projectId,
        long? personId,
        string? category,
        string? paymentStatus,
        string grouping,
        CancellationToken ct)
    {
        const string sql = """
            SELECT projects.project_name project,
                   persons.person_name personName,
                   labour_records.labour_category labourCategory,
                   labour_records.quantity,
                   labour_records.total_amount totalAmount,
                   labour_records.payment_status paymentStatus
              FROM labour_records
              JOIN projects ON projects.project_id=labour_records.project_id
              LEFT JOIN persons ON persons.person_id=labour_records.person_id
             WHERE labour_records.labour_date BETWEEN $1 AND $2
               AND ($3::bigint IS NULL OR labour_records.project_id=$3)
               AND ($4::bigint IS NULL OR labour_records.person_id=$4)
               AND ($5::text IS NULL OR labour_records.labour_category=$5)
               AND ($6::text IS NULL OR labour_records.payment_status=$6)
             ORDER BY labour_records.labour_date,labour_records.labour_record_id
            """;
        var rawRows = await ReadRows(connection, transaction, sql, new[] { "project", "personName", "labourCategory", "quantity", "totalAmount", "paymentStatus" }, ct, fromDate, toDate, projectId, personId, category, paymentStatus);
        return rawRows
            .GroupBy(row => LabourGroup(row, grouping))
            .Select(group => new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["group"] = group.Key,
                ["totalAmount"] = group.Sum(row => DecimalValue(row, "totalAmount")),
                ["totalQuantity"] = group.Sum(row => DecimalValue(row, "quantity")),
                ["recordCount"] = group.Count(),
                ["paidAmount"] = group.Where(row => string.Equals(row["paymentStatus"]?.ToString(), "PAID", StringComparison.Ordinal)).Sum(row => DecimalValue(row, "totalAmount")),
                ["partiallyPaidAmount"] = group.Where(row => string.Equals(row["paymentStatus"]?.ToString(), "PARTIALLY_PAID", StringComparison.Ordinal)).Sum(row => DecimalValue(row, "totalAmount")),
                ["unpaidAmount"] = group.Where(row => string.Equals(row["paymentStatus"]?.ToString(), "UNPAID", StringComparison.Ordinal)).Sum(row => DecimalValue(row, "totalAmount"))
            })
            .OrderByDescending(row => DecimalValue(row, "totalAmount"))
            .ThenBy(row => row["group"]?.ToString())
            .ToList();
    }

    private static string LabourGroup(IReadOnlyDictionary<string, object?> row, string grouping)
        => grouping switch
        {
            "PERSON" when !string.IsNullOrWhiteSpace(row["personName"]?.ToString()) => row["personName"]!.ToString()!,
            "PERSON" => $"Category: {row["labourCategory"]?.ToString() ?? "Uncategorized"}",
            "CATEGORY" => row["labourCategory"]?.ToString() ?? "Uncategorized",
            _ => row["project"]?.ToString() ?? "Unknown project"
        };

    private static async Task<List<Dictionary<string, object?>>> MaintenanceCostRows(NpgsqlConnection connection, NpgsqlTransaction transaction, DateOnly fromDate, DateOnly toDate, long? machineId, CancellationToken ct)
    {
        var records = await ReadVehicleRecords(connection, transaction, fromDate, toDate, machineId, "MAINTENANCE", null, ct);
        return records.GroupBy(record => new { record.MachineId, record.MachineName, record.MaintenanceType })
            .Select(group =>
            {
                var parts = group.Sum(record => record.PartsCost ?? 0);
                var labour = group.Sum(record => record.LabourCost ?? 0);
                return new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["vehicle"] = group.Key.MachineName,
                    ["maintenanceType"] = group.Key.MaintenanceType ?? "Not specified",
                    ["totalPartsCost"] = parts,
                    ["totalLabourCost"] = labour,
                    ["totalCost"] = parts + labour,
                    ["recordCount"] = group.Count()
                };
            })
            .OrderByDescending(row => DecimalValue(row, "totalCost"))
            .ToList();
    }

    private static async Task<List<Dictionary<string, object?>>> ActiveRentalRows(NpgsqlConnection connection, NpgsqlTransaction transaction, long? machineId, CancellationToken ct)
    {
        var records = await ReadVehicleRecords(connection, transaction, null, null, machineId, "RENTAL_USAGE", true, ct);
        return records.Select(record =>
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["vehicle"] = record.MachineName,
                ["startDate"] = record.RegisteredStartDate,
                ["rentalAmount"] = record.RentalAmount,
                ["notes"] = record.Notes ?? "Not specified"
            }).ToList();
    }

    private static async Task<List<Dictionary<string, object?>>> RentalUsageRows(NpgsqlConnection connection, NpgsqlTransaction transaction, DateOnly fromDate, DateOnly toDate, long? machineId, CancellationToken ct)
    {
        var records = await ReadVehicleRecords(connection, transaction, fromDate, toDate, machineId, "RENTAL_USAGE", null, ct);
        return records.GroupBy(record => new { record.MachineId, record.MachineName })
            .Select(group =>
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["vehicle"] = group.Key.MachineName,
                    ["recordCount"] = group.Count(),
                    ["rentalAmount"] = group.Sum(record => record.RentalAmount ?? 0)
                })
            .OrderByDescending(row => DecimalValue(row, "rentalAmount"))
            .ToList();
    }

    private static async Task<List<Dictionary<string, object?>>> MaintenanceHistoryRows(NpgsqlConnection connection, NpgsqlTransaction transaction, DateOnly fromDate, DateOnly toDate, long? machineId, CancellationToken ct)
    {
        var records = await ReadVehicleRecords(connection, transaction, fromDate, toDate, machineId, "MAINTENANCE", null, ct);
        return records.Select(record => new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["startDate"] = record.RecordDate,
            ["vehicle"] = record.MachineName,
            ["maintenanceType"] = record.MaintenanceType ?? "Not specified",
            ["issueDescription"] = record.IssueDescription ?? "Not specified",
            ["workPerformed"] = record.WorkPerformed ?? "Not specified",
            ["partsCost"] = record.PartsCost,
            ["labourCost"] = record.LabourCost,
            ["totalCost"] = (record.PartsCost ?? 0) + (record.LabourCost ?? 0),
            ["workshop"] = record.Workshop ?? "Not specified"
        }).ToList();
    }

    private static async Task<List<VehicleRecordData>> ReadVehicleRecords(NpgsqlConnection connection, NpgsqlTransaction transaction, DateOnly? fromDate, DateOnly? toDate, long? machineId, string recordType, bool? activeRental, CancellationToken ct)
    {
        const string sql = """
            SELECT vr.vehicle_record_id,vr.record_type,vr.machine_id,m.machine_name_or_number,
                   vr.start_date,m.start_date,vr.end_date,vr.rental_amount,vr.maintenance_type,
                   vr.issue_description,vr.work_performed,vr.parts_cost,vr.labour_cost,vr.workshop,
                   vr.notes,vr.created_at,vr.updated_at
            FROM vehicle_records vr
            JOIN machines m ON m.machine_id=vr.machine_id
            WHERE ($1::date IS NULL OR vr.start_date >= $1)
              AND ($2::date IS NULL OR vr.start_date <= $2)
              AND ($3::bigint IS NULL OR vr.machine_id=$3)
              AND vr.record_type=$4
              AND ($5::boolean IS NULL OR ($5 AND vr.end_date IS NULL) OR (NOT $5 AND vr.end_date IS NOT NULL))
            ORDER BY vr.start_date DESC,vr.vehicle_record_id DESC
            """;
        await using var command = Command(connection, transaction, sql, fromDate, toDate, machineId, recordType, activeRental);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var records = new List<VehicleRecordData>();
        while (await reader.ReadAsync(ct)) records.Add(ReadVehicleRecordData(reader));
        return records;
    }

    private static VehicleRecordData ReadVehicleRecordData(NpgsqlDataReader reader)
        => new(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), reader.GetString(3), reader.GetFieldValue<DateOnly>(4), reader.IsDBNull(5) ? null : reader.GetFieldValue<DateOnly>(5), reader.IsDBNull(6) ? null : reader.GetFieldValue<DateOnly>(6), reader.IsDBNull(7) ? null : reader.GetFieldValue<decimal>(7), reader.IsDBNull(8) ? null : reader.GetString(8), reader.IsDBNull(9) ? null : reader.GetString(9), reader.IsDBNull(10) ? null : reader.GetString(10), reader.IsDBNull(11) ? null : reader.GetFieldValue<decimal>(11), reader.IsDBNull(12) ? null : reader.GetFieldValue<decimal>(12), reader.IsDBNull(13) ? null : reader.GetString(13), reader.IsDBNull(14) ? null : reader.GetString(14), reader.GetFieldValue<DateTimeOffset>(15), reader.GetFieldValue<DateTimeOffset>(16));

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
            LabourCost => $"{Number(rows.Sum(row => DecimalValue(row, "recordCount")))} labour record(s), {Number(rows.Sum(row => DecimalValue(row, "totalQuantity")))} total quantity and labour cost {Number(rows.Sum(row => DecimalValue(row, "totalAmount")))}; paid {Number(rows.Sum(row => DecimalValue(row, "paidAmount")))}, partially paid {Number(rows.Sum(row => DecimalValue(row, "partiallyPaidAmount")))}, unpaid {Number(rows.Sum(row => DecimalValue(row, "unpaidAmount")))}.",
            MaintenanceCost => $"{rows.Count} vehicle/maintenance group(s), total maintenance cost {Number(rows.Sum(row => DecimalValue(row, "totalCost")))}.",
            ActiveRentedVehicles => $"{rows.Count} active rented vehicle record(s).",
            RentalUsage => $"{rows.Count} vehicle(s), total rental amount {Number(rows.Sum(row => DecimalValue(row, "rentalAmount")))}.",
            MaintenanceHistory => $"{rows.Count} maintenance record(s), total maintenance cost {Number(rows.Sum(row => DecimalValue(row, "totalCost")))}.",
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

    private static string? NormalizePaymentStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim().ToUpperInvariant();
        Require(normalized is "UNPAID" or "PARTIALLY_PAID" or "PAID", "Payment status must be UNPAID, PARTIALLY_PAID or PAID.");
        return normalized;
    }
}

using System.Data;
using Npgsql;
using RoadWorks.Api.Contracts;

namespace RoadWorks.Api.Services;

public interface IVehicleRecordsService
{
    Task<VehicleRecordResponse> Create(VehicleRecordRequest request, CancellationToken ct);
    Task<VehicleRecordListResponse> List(long? machineId, string? recordType, DateOnly? fromDate, DateOnly? toDate, bool? activeRental, CancellationToken ct);
    Task<VehicleRecordResponse?> Get(long id, CancellationToken ct);
    Task<VehicleRecordResponse?> Update(long id, VehicleRecordRequest request, CancellationToken ct);
    Task<IReadOnlyList<VehicleContractLookup>> Contracts(long? machineId, CancellationToken ct);
}

public sealed class VehicleRecordsService(NpgsqlDataSource source) : IVehicleRecordsService
{
    private const string RecordSql = """
        SELECT vr.vehicle_record_id,vr.record_type,vr.machine_id,m.machine_name_or_number,m.measurement_type,
               vr.hire_contract_id,v.vendor_name,vr.start_date,vr.end_date,vr.starting_meter,vr.ending_meter,
               vr.rental_amount,vr.diesel_quantity,vr.diesel_rate,vr.diesel_cost,vr.maintenance_type,
               vr.issue_description,vr.work_performed,vr.parts_cost,vr.labour_cost,vr.workshop,vr.next_service_date,
               vr.notes,vr.created_at,vr.updated_at,hc.billing_basis,hc.monthly_rent,hc.divisor_rule,hc.hourly_rate,hc.km_rate
        FROM vehicle_records vr
        JOIN machines m ON m.machine_id=vr.machine_id
        LEFT JOIN hire_contracts hc ON hc.contract_id=vr.hire_contract_id
        LEFT JOIN vendors v ON v.vendor_id=hc.vendor_id
        """;

    public async Task<VehicleRecordResponse> Create(VehicleRecordRequest request, CancellationToken ct)
    {
        var clean = Normalize(request);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await EnsureMachine(connection, transaction, clean.MachineId, ct);
        await EnsureContract(connection, transaction, clean, ct);
        var id = await Insert(connection, transaction, clean, ct);
        var result = await Read(connection, transaction, id, ct) ?? throw new InvalidOperationException("The vehicle record could not be read after saving.");
        await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<VehicleRecordListResponse> List(long? machineId, string? recordType, DateOnly? fromDate, DateOnly? toDate, bool? activeRental, CancellationToken ct)
    {
        Require(machineId is null or > 0, "MachineId must be a positive vehicle id.");
        Require(fromDate is null || fromDate.Value != default, "From date is invalid.");
        Require(toDate is null || toDate.Value != default, "To date is invalid.");
        Require(fromDate is null || toDate is null || toDate >= fromDate, "To date cannot be before From date.");
        var cleanType = NormalizeRecordType(recordType, false);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await using (var readOnly = Command(connection, transaction, "SET TRANSACTION READ ONLY"))
            await readOnly.ExecuteNonQueryAsync(ct);
        var sql = RecordSql + "\n" + """
            WHERE ($1::bigint IS NULL OR vr.machine_id=$1)
              AND ($2::text IS NULL OR vr.record_type=$2)
              AND ($3::date IS NULL OR vr.start_date >= $3)
              AND ($4::date IS NULL OR vr.start_date <= $4)
              AND ($5::boolean IS NULL OR ($5 AND vr.record_type='RENTAL_USAGE' AND vr.end_date IS NULL) OR (NOT $5 AND NOT (vr.record_type='RENTAL_USAGE' AND vr.end_date IS NULL)))
            ORDER BY vr.start_date DESC,vr.vehicle_record_id DESC
            """;
        sql = sql.Replace("$1", "@machineId").Replace("$2", "@recordType").Replace("$3", "@fromDate").Replace("$4", "@toDate").Replace("$5", "@activeRental");
        await using var command = new NpgsqlCommand(sql, connection) { Transaction = transaction };
        command.Parameters.AddWithValue("machineId", (object?)machineId ?? DBNull.Value);
        command.Parameters.AddWithValue("recordType", (object?)cleanType ?? DBNull.Value);
        command.Parameters.AddWithValue("fromDate", (object?)fromDate ?? DBNull.Value);
        command.Parameters.AddWithValue("toDate", (object?)toDate ?? DBNull.Value);
        command.Parameters.AddWithValue("activeRental", (object?)activeRental ?? DBNull.Value);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var items = new List<VehicleRecordResponse>();
        var totalOperatingCost = 0m;
        var activeCount = 0;
        while (await reader.ReadAsync(ct))
        {
            var data = ReadData(reader);
            var item = ToResponse(data);
            items.Add(item);
            totalOperatingCost += item.TotalOperatingCost ?? 0;
            if (item.RecordType == "RENTAL_USAGE" && item.EndDate is null) activeCount++;
        }
        await reader.DisposeAsync();
        await transaction.CommitAsync(ct);
        return new(items, totalOperatingCost, activeCount);
    }

    public async Task<VehicleRecordResponse?> Get(long id, CancellationToken ct)
    {
        Require(id > 0, "Vehicle record id must be positive.");
        await using var connection = await source.OpenConnectionAsync(ct);
        return await Read(connection, null, id, ct);
    }

    public async Task<VehicleRecordResponse?> Update(long id, VehicleRecordRequest request, CancellationToken ct)
    {
        Require(id > 0, "Vehicle record id must be positive.");
        var clean = Normalize(request);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await EnsureMachine(connection, transaction, clean.MachineId, ct);
        await EnsureContract(connection, transaction, clean, ct);
        await using var command = Command(connection, transaction, """
            UPDATE vehicle_records
            SET record_type=$2,machine_id=$3,hire_contract_id=$4,start_date=$5,end_date=$6,starting_meter=$7,ending_meter=$8,
                rental_amount=$9,diesel_quantity=$10,diesel_rate=$11,diesel_cost=$12,maintenance_type=$13,issue_description=$14,
                work_performed=$15,parts_cost=$16,labour_cost=$17,workshop=$18,next_service_date=$19,notes=$20,updated_at=NOW()
            WHERE vehicle_record_id=$1
            RETURNING vehicle_record_id
            """, id, clean.RecordType, clean.MachineId, clean.HireContractId, clean.StartDate!.Value, clean.EndDate, clean.StartingMeter!.Value,
            clean.EndingMeter, clean.RentalAmount, clean.DieselQuantity, clean.DieselRate, clean.DieselCost, clean.MaintenanceType,
            clean.IssueDescription, clean.WorkPerformed, clean.PartsCost, clean.LabourCost, clean.Workshop, clean.NextServiceDate, clean.Notes);
        if (await command.ExecuteScalarAsync(ct) is null)
        {
            await transaction.RollbackAsync(ct);
            return null;
        }
        var result = await Read(connection, transaction, id, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<IReadOnlyList<VehicleContractLookup>> Contracts(long? machineId, CancellationToken ct)
    {
        Require(machineId is null or > 0, "MachineId must be a positive vehicle id.");
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var command = Command(connection, null, """
            SELECT h.contract_id,h.machine_id,v.vendor_name,h.start_date,h.end_date,h.monthly_rent,h.billing_basis
            FROM hire_contracts h
            JOIN vendors v ON v.vendor_id=h.vendor_id
            WHERE ($1::bigint IS NULL OR h.machine_id=$1)
            ORDER BY h.start_date DESC,h.contract_id DESC
            """, machineId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var result = new List<VehicleContractLookup>();
        while (await reader.ReadAsync(ct))
            result.Add(new(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2), reader.GetFieldValue<DateOnly>(3), reader.IsDBNull(4) ? null : reader.GetFieldValue<DateOnly>(4), reader.GetFieldValue<decimal>(5), reader.GetString(6)));
        return result;
    }

    private async Task<long> Insert(NpgsqlConnection connection, NpgsqlTransaction transaction, VehicleRecordRequest request, CancellationToken ct)
    {
        await using var command = Command(connection, transaction, """
            INSERT INTO vehicle_records(record_type,machine_id,hire_contract_id,start_date,end_date,starting_meter,ending_meter,
                rental_amount,diesel_quantity,diesel_rate,diesel_cost,maintenance_type,issue_description,work_performed,
                parts_cost,labour_cost,workshop,next_service_date,notes)
            VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17,$18,$19)
            RETURNING vehicle_record_id
            """, request.RecordType, request.MachineId, request.HireContractId, request.StartDate!.Value, request.EndDate, request.StartingMeter!.Value,
            request.EndingMeter, request.RentalAmount, request.DieselQuantity, request.DieselRate, request.DieselCost, request.MaintenanceType,
            request.IssueDescription, request.WorkPerformed, request.PartsCost, request.LabourCost, request.Workshop, request.NextServiceDate, request.Notes);
        return Convert.ToInt64(await command.ExecuteScalarAsync(ct));
    }

    private static async Task<VehicleRecordResponse?> Read(NpgsqlConnection connection, NpgsqlTransaction? transaction, long id, CancellationToken ct)
    {
        await using var command = Command(connection, transaction, RecordSql + " WHERE vr.vehicle_record_id=$1", id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ToResponse(ReadData(reader)) : null;
    }

    private static VehicleRecordResponse ToResponse(VehicleRecordData data)
    {
        var derived = VehicleRecordCalculator.Calculate(data);
        return new(data.Id, data.RecordType, data.MachineId, data.MachineName, data.MeasurementType, data.HireContractId, data.RentalVendor,
            data.StartDate, data.EndDate, data.StartingMeter, data.EndingMeter, derived.MeterUsage, derived.RentalDurationDays,
            data.RentalAmount, data.DieselQuantity, data.DieselRate, data.DieselCost, derived.DieselEfficiency, derived.ContractRentalCost,
            derived.TotalOperatingCost, data.MaintenanceType, data.IssueDescription, data.WorkPerformed, data.PartsCost, data.LabourCost,
            data.Workshop, data.NextServiceDate, data.Notes, data.CreatedAt, data.UpdatedAt);
    }

    private static VehicleRecordData ReadData(NpgsqlDataReader reader)
        => new(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), reader.GetString(3), reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetInt64(5),
            reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetFieldValue<DateOnly>(7), reader.IsDBNull(8) ? null : reader.GetFieldValue<DateOnly>(8),
            reader.GetFieldValue<decimal>(9), reader.IsDBNull(10) ? null : reader.GetFieldValue<decimal>(10), reader.IsDBNull(11) ? null : reader.GetFieldValue<decimal>(11),
            reader.IsDBNull(12) ? null : reader.GetFieldValue<decimal>(12), reader.IsDBNull(13) ? null : reader.GetFieldValue<decimal>(13), reader.IsDBNull(14) ? null : reader.GetFieldValue<decimal>(14),
            reader.IsDBNull(15) ? null : reader.GetString(15), reader.IsDBNull(16) ? null : reader.GetString(16), reader.IsDBNull(17) ? null : reader.GetString(17),
            reader.IsDBNull(18) ? null : reader.GetFieldValue<decimal>(18), reader.IsDBNull(19) ? null : reader.GetFieldValue<decimal>(19), reader.IsDBNull(20) ? null : reader.GetString(20),
            reader.IsDBNull(21) ? null : reader.GetFieldValue<DateOnly>(21), reader.IsDBNull(22) ? null : reader.GetString(22), reader.GetFieldValue<DateTimeOffset>(23), reader.GetFieldValue<DateTimeOffset>(24),
            reader.IsDBNull(25) ? null : reader.GetString(25), reader.IsDBNull(26) ? null : reader.GetFieldValue<decimal>(26), reader.IsDBNull(27) ? null : reader.GetString(27),
            reader.IsDBNull(28) ? null : reader.GetFieldValue<decimal>(28), reader.IsDBNull(29) ? null : reader.GetFieldValue<decimal>(29));

    private static VehicleRecordRequest Normalize(VehicleRecordRequest request)
    {
        var recordType = RequiredText(request.RecordType, "Record type", 20).ToUpperInvariant();
        Require(recordType is "MAINTENANCE" or "RENTAL_USAGE", "Record type must be MAINTENANCE or RENTAL_USAGE.");
        Require(request.MachineId > 0, "MachineId is required.");
        Require(request.StartDate.HasValue && request.StartDate.Value != default, "Start date is required.");
        Require(request.StartingMeter.HasValue && request.StartingMeter.Value >= 0 && DecimalPlaces(request.StartingMeter.Value, 3), "Starting meter is required and must be non-negative with at most three decimal places.");
        Require(request.EndDate is null || request.EndDate >= request.StartDate, "End date cannot be before start date.");
        Require(request.EndingMeter is null || (request.EndingMeter >= request.StartingMeter && DecimalPlaces(request.EndingMeter.Value, 3)), "Ending meter cannot be less than starting meter.");
        Require(NonNegative(request.RentalAmount, 2), "Rental amount must be non-negative with at most two decimal places.");
        Require(NonNegative(request.DieselQuantity, 3), "Diesel quantity must be non-negative with at most three decimal places.");
        Require(NonNegative(request.DieselRate, 2), "Diesel rate must be non-negative with at most two decimal places.");
        Require(NonNegative(request.DieselCost, 2), "Diesel cost must be non-negative with at most two decimal places.");
        Require(NonNegative(request.PartsCost, 2), "Parts cost must be non-negative with at most two decimal places.");
        Require(NonNegative(request.LabourCost, 2), "Labour cost must be non-negative with at most two decimal places.");
        Require(request.HireContractId is null or > 0, "HireContractId must be positive when supplied.");
        Require(recordType == "RENTAL_USAGE" || request.HireContractId is null, "Hire contracts can only be linked to rental-usage records.");
        return request with
        {
            RecordType = recordType,
            MaintenanceType = OptionalText(request.MaintenanceType, "Maintenance type", 100),
            IssueDescription = OptionalText(request.IssueDescription, "Issue description", 500),
            WorkPerformed = OptionalText(request.WorkPerformed, "Work performed", 500),
            Workshop = OptionalText(request.Workshop, "Workshop", 200),
            Notes = OptionalText(request.Notes, "Notes", 2000)
        };
    }

    private static async Task EnsureMachine(NpgsqlConnection connection, NpgsqlTransaction transaction, long machineId, CancellationToken ct)
    {
        await using var command = Command(connection, transaction, "SELECT EXISTS(SELECT 1 FROM machines WHERE machine_id=$1)", machineId);
        Require(Convert.ToBoolean(await command.ExecuteScalarAsync(ct)), "MachineId does not identify a registered vehicle.");
    }

    private static async Task EnsureContract(NpgsqlConnection connection, NpgsqlTransaction transaction, VehicleRecordRequest request, CancellationToken ct)
    {
        if (request.HireContractId is not long contractId) return;
        await using var command = Command(connection, transaction, "SELECT EXISTS(SELECT 1 FROM hire_contracts WHERE contract_id=$1 AND machine_id=$2)", contractId, request.MachineId);
        Require(Convert.ToBoolean(await command.ExecuteScalarAsync(ct)), "HireContractId does not belong to the selected vehicle.");
    }

    private static bool NonNegative(decimal? value, int scale) => value is null || (value >= 0 && DecimalPlaces(value.Value, scale));
    private static bool DecimalPlaces(decimal value, int scale) => decimal.Round(value, scale) == value;
    private static string RequiredText(string? value, string field, int max)
    {
        Require(!string.IsNullOrWhiteSpace(value) && value.Length <= max, $"{field} is required (maximum {max} characters).");
        return value!.Trim();
    }
    private static string? OptionalText(string? value, string field, int max)
    {
        if (value is null) return null;
        Require(value.Length <= max, $"{field} must be at most {max} characters.");
        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
    private static string? NormalizeRecordType(string? value, bool required)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required) throw new ArgumentException("Record type is required.");
            return null;
        }
        var normalized = value.Trim().ToUpperInvariant();
        Require(normalized is "MAINTENANCE" or "RENTAL_USAGE", "Record type must be MAINTENANCE or RENTAL_USAGE.");
        return normalized;
    }
    private static NpgsqlCommand Command(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params object?[] args)
    {
        var command = new NpgsqlCommand(sql, connection) { Transaction = transaction };
        foreach (var value in args) command.Parameters.Add(new NpgsqlParameter { Value = value ?? DBNull.Value });
        return command;
    }
    private static void Require(bool valid, string message) { if (!valid) throw new ArgumentException(message); }
}

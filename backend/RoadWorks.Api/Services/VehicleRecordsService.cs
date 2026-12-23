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
}

public sealed class VehicleRecordsService(NpgsqlDataSource source) : IVehicleRecordsService
{
    private const string RecordSql = """
        SELECT vr.vehicle_record_id,vr.record_type,vr.machine_id,m.machine_name_or_number,
               vr.start_date,m.start_date,vr.end_date,vr.rental_amount,vr.maintenance_type,
               vr.issue_description,vr.work_performed,vr.parts_cost,vr.labour_cost,vr.workshop,
               vr.notes,vr.created_at,vr.updated_at
        FROM vehicle_records vr
        JOIN machines m ON m.machine_id=vr.machine_id
        """;

    public async Task<VehicleRecordResponse> Create(VehicleRecordRequest request, CancellationToken ct)
    {
        var clean = Normalize(request);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await EnsureMachine(connection, transaction, clean.MachineId, ct);
        var registeredStart = await MachineStartDate(connection, transaction, clean.MachineId, ct);
        clean = Canonicalize(clean, registeredStart);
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
        await using var command = Command(connection, transaction, sql, machineId, cleanType, fromDate, toDate, activeRental);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var items = new List<VehicleRecordResponse>();
        var totalAmount = 0m;
        var activeCount = 0;
        while (await reader.ReadAsync(ct))
        {
            var item = ToResponse(ReadData(reader));
            items.Add(item);
            totalAmount += item.RecordType == "MAINTENANCE" ? (item.PartsCost ?? 0) + (item.LabourCost ?? 0) : item.RentalAmount ?? 0;
            if (item.RecordType == "RENTAL_USAGE" && item.EndDate is null) activeCount++;
        }
        await reader.DisposeAsync();
        await transaction.CommitAsync(ct);
        return new(items, totalAmount, activeCount);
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
        var registeredStart = await MachineStartDate(connection, transaction, clean.MachineId, ct);
        clean = Canonicalize(clean, registeredStart);
        await using var command = Command(connection, transaction, """
            UPDATE vehicle_records
            SET record_type=$2,machine_id=$3,start_date=$4,end_date=$5,rental_amount=$6,maintenance_type=$7,
                issue_description=$8,work_performed=$9,parts_cost=$10,labour_cost=$11,workshop=$12,notes=$13,updated_at=NOW()
            WHERE vehicle_record_id=$1
            RETURNING vehicle_record_id
            """, id, clean.RecordType, clean.MachineId, clean.MaintenanceDate!.Value, clean.EndDate, clean.RentalAmount, clean.MaintenanceType,
            clean.IssueDescription, clean.WorkPerformed, clean.PartsCost, clean.LabourCost, clean.Workshop, clean.Notes);
        if (await command.ExecuteScalarAsync(ct) is null)
        {
            await transaction.RollbackAsync(ct);
            return null;
        }
        var result = await Read(connection, transaction, id, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<long> Insert(NpgsqlConnection connection, NpgsqlTransaction transaction, VehicleRecordRequest request, CancellationToken ct)
    {
        await using var command = Command(connection, transaction, """
            INSERT INTO vehicle_records(record_type,machine_id,start_date,end_date,rental_amount,maintenance_type,issue_description,work_performed,parts_cost,labour_cost,workshop,notes)
            VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12)
            RETURNING vehicle_record_id
            """, request.RecordType, request.MachineId, request.MaintenanceDate!.Value, request.EndDate, request.RentalAmount, request.MaintenanceType,
            request.IssueDescription, request.WorkPerformed, request.PartsCost, request.LabourCost, request.Workshop, request.Notes);
        return Convert.ToInt64(await command.ExecuteScalarAsync(ct));
    }

    private static async Task<VehicleRecordResponse?> Read(NpgsqlConnection connection, NpgsqlTransaction? transaction, long id, CancellationToken ct)
    {
        await using var command = Command(connection, transaction, RecordSql + " WHERE vr.vehicle_record_id=$1", id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ToResponse(ReadData(reader)) : null;
    }

    private static VehicleRecordResponse ToResponse(VehicleRecordData data)
        => data.RecordType == "MAINTENANCE"
            ? new(data.Id, data.RecordType, data.MachineId, data.MachineName, data.RecordDate, null, null, null, data.MaintenanceType, data.IssueDescription, data.WorkPerformed, data.PartsCost, data.LabourCost, data.Workshop, data.Notes, data.CreatedAt, data.UpdatedAt)
            : new(data.Id, data.RecordType, data.MachineId, data.MachineName, null, data.RegisteredStartDate, data.EndDate, data.RentalAmount, null, null, null, null, null, null, data.Notes, data.CreatedAt, data.UpdatedAt);

    private static VehicleRecordData ReadData(NpgsqlDataReader reader)
        => new(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), reader.GetString(3), reader.GetFieldValue<DateOnly>(4), reader.IsDBNull(5) ? null : reader.GetFieldValue<DateOnly>(5), reader.IsDBNull(6) ? null : reader.GetFieldValue<DateOnly>(6), reader.IsDBNull(7) ? null : reader.GetFieldValue<decimal>(7), reader.IsDBNull(8) ? null : reader.GetString(8), reader.IsDBNull(9) ? null : reader.GetString(9), reader.IsDBNull(10) ? null : reader.GetString(10), reader.IsDBNull(11) ? null : reader.GetFieldValue<decimal>(11), reader.IsDBNull(12) ? null : reader.GetFieldValue<decimal>(12), reader.IsDBNull(13) ? null : reader.GetString(13), reader.IsDBNull(14) ? null : reader.GetString(14), reader.GetFieldValue<DateTimeOffset>(15), reader.GetFieldValue<DateTimeOffset>(16));

    private static VehicleRecordRequest Normalize(VehicleRecordRequest request)
    {
        var type = RequiredText(request.RecordType, "Record type", 20).ToUpperInvariant();
        Require(type is "MAINTENANCE" or "RENTAL_USAGE", "Record type must be MAINTENANCE or RENTAL_USAGE.");
        Require(request.MachineId > 0, "MachineId is required.");
        if (type == "MAINTENANCE")
        {
            Require(request.MaintenanceDate.HasValue && request.MaintenanceDate.Value != default, "Maintenance date is required.");
            Require(request.EndDate is null, "Ending date is only valid for rental/usage records.");
        }
        Require(request.RentalAmount is null || request.RentalAmount >= 0 && DecimalPlaces(request.RentalAmount.Value, 2), "Rental amount must be non-negative with at most two decimal places.");
        Require(request.PartsCost is null || request.PartsCost >= 0 && DecimalPlaces(request.PartsCost.Value, 2), "Parts cost must be non-negative with at most two decimal places.");
        Require(request.LabourCost is null || request.LabourCost >= 0 && DecimalPlaces(request.LabourCost.Value, 2), "Labour cost must be non-negative with at most two decimal places.");
        return request with
        {
            RecordType = type,
            MaintenanceType = type == "MAINTENANCE" ? OptionalText(request.MaintenanceType, "Maintenance type", 100) : null,
            IssueDescription = type == "MAINTENANCE" ? OptionalText(request.IssueDescription, "Issue description", 500) : null,
            WorkPerformed = type == "MAINTENANCE" ? OptionalText(request.WorkPerformed, "Work performed", 500) : null,
            PartsCost = type == "MAINTENANCE" ? request.PartsCost : null,
            LabourCost = type == "MAINTENANCE" ? request.LabourCost : null,
            Workshop = type == "MAINTENANCE" ? OptionalText(request.Workshop, "Workshop", 200) : null,
            MaintenanceDate = type == "MAINTENANCE" ? request.MaintenanceDate : null,
            EndDate = type == "RENTAL_USAGE" ? request.EndDate : null,
            RentalAmount = type == "RENTAL_USAGE" ? request.RentalAmount : null,
            Notes = OptionalText(request.Notes, "Notes", 2000)
        };
    }

    private static VehicleRecordRequest Canonicalize(VehicleRecordRequest request, DateOnly? registeredStart)
    {
        if (request.RecordType == "RENTAL_USAGE")
        {
            Require(registeredStart.HasValue, "This vehicle has no starting date. Add it in Setup before creating a rental/usage record.");
            Require(request.EndDate is null || request.EndDate >= registeredStart, "Ending date cannot be before the vehicle's registered starting date.");
            return request with { MaintenanceDate = registeredStart };
        }
        return request;
    }

    private static async Task EnsureMachine(NpgsqlConnection connection, NpgsqlTransaction transaction, long machineId, CancellationToken ct)
    {
        await using var command = Command(connection, transaction, "SELECT EXISTS(SELECT 1 FROM machines WHERE machine_id=$1)", machineId);
        Require(Convert.ToBoolean(await command.ExecuteScalarAsync(ct)), "MachineId does not identify a registered vehicle.");
    }

    private static async Task<DateOnly?> MachineStartDate(NpgsqlConnection connection, NpgsqlTransaction transaction, long machineId, CancellationToken ct)
    {
        await using var command = Command(connection, transaction, "SELECT start_date FROM machines WHERE machine_id=$1", machineId);
        var value = await command.ExecuteScalarAsync(ct);
        return value is null || value is DBNull ? null : (DateOnly)value;
    }

    private static bool DecimalPlaces(decimal value, int scale) => decimal.Round(value, scale) == value;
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
    private static string RequiredText(string? value, string field, int max) { Require(!string.IsNullOrWhiteSpace(value) && value.Length <= max, $"{field} is required (maximum {max} characters)."); return value!.Trim(); }
    private static string? OptionalText(string? value, string field, int max) { if (value is null) return null; Require(value.Length <= max, $"{field} must be at most {max} characters."); var trimmed = value.Trim(); return trimmed.Length == 0 ? null : trimmed; }
    private static NpgsqlCommand Command(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params object?[] args) { var command = new NpgsqlCommand(sql, connection) { Transaction = transaction }; foreach (var value in args) command.Parameters.Add(new NpgsqlParameter { Value = value ?? DBNull.Value }); return command; }
    private static void Require(bool valid, string message) { if (!valid) throw new ArgumentException(message); }
}

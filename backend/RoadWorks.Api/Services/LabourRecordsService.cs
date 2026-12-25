using System.Data;
using Npgsql;
using RoadWorks.Api.Contracts;

namespace RoadWorks.Api.Services;

public interface ILabourRecordsService
{
    Task<LabourRecordResponse> Create(LabourRecordRequest request, CancellationToken ct);
    Task<LabourRecordListResponse> List(DateOnly? fromDate, DateOnly? toDate, long? projectId, long? personId, string? category, string? paymentStatus, CancellationToken ct);
    Task<LabourRecordResponse?> Get(long id, CancellationToken ct);
    Task<LabourRecordResponse?> Update(long id, LabourRecordRequest request, CancellationToken ct);
}

public sealed class LabourRecordsService(NpgsqlDataSource source) : ILabourRecordsService
{
    private const string SelectSql = """
        SELECT labour_records.labour_record_id,labour_records.labour_date,labour_records.project_id,projects.project_name,labour_records.person_id,persons.person_name,
               labour_records.labour_category,labour_records.attendance_status,labour_records.quantity,labour_records.unit,labour_records.rate,labour_records.total_amount,
               labour_records.payment_status,labour_records.notes,labour_records.created_at,labour_records.updated_at
        FROM labour_records
        JOIN projects ON projects.project_id=labour_records.project_id
        LEFT JOIN persons ON persons.person_id=labour_records.person_id
        """;

    public async Task<LabourRecordResponse> Create(LabourRecordRequest request, CancellationToken ct)
    {
        var clean = Normalize(request);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await EnsureReferences(connection, transaction, clean, ct);
        var id = await Insert(connection, transaction, clean, ct);
        var result = await Read(connection, transaction, id, ct) ?? throw new InvalidOperationException("The labour record could not be read after saving.");
        await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<LabourRecordListResponse> List(DateOnly? fromDate, DateOnly? toDate, long? projectId, long? personId, string? category, string? paymentStatus, CancellationToken ct)
    {
        Require(fromDate is null || fromDate.Value != default, "From date is invalid.");
        Require(toDate is null || toDate.Value != default, "To date is invalid.");
        Require(fromDate is null || toDate is null || toDate >= fromDate, "To date cannot be before From date.");
        Require(projectId is null or > 0, "ProjectId must be a positive project id.");
        Require(personId is null or > 0, "PersonId must be a positive person id.");
        var cleanCategory = OptionalText(category, "Labour category", 100);
        var cleanPaymentStatus = NormalizePaymentStatus(paymentStatus, false);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await using (var readOnly = Command(connection, transaction, "SET TRANSACTION READ ONLY"))
            await readOnly.ExecuteNonQueryAsync(ct);
        await EnsureFilterReferences(connection, transaction, projectId, personId, ct);
        await using var command = Command(connection, transaction, SelectSql + " " + """
            WHERE ($1::date IS NULL OR labour_records.labour_date >= $1)
              AND ($2::date IS NULL OR labour_records.labour_date <= $2)
              AND ($3::bigint IS NULL OR labour_records.project_id=$3)
              AND ($4::bigint IS NULL OR labour_records.person_id=$4)
              AND ($5::text IS NULL OR labour_records.labour_category=$5)
              AND ($6::text IS NULL OR labour_records.payment_status=$6)
            ORDER BY labour_records.labour_date DESC,labour_records.labour_record_id DESC
            """, fromDate, toDate, projectId, personId, cleanCategory, cleanPaymentStatus);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var items = new List<LabourRecordResponse>();
        while (await reader.ReadAsync(ct)) items.Add(ReadResponse(reader));
        await reader.DisposeAsync();
        await transaction.CommitAsync(ct);
        return new(items, items.Sum(item => item.TotalAmount), items.Sum(item => item.Quantity));
    }

    public async Task<LabourRecordResponse?> Get(long id, CancellationToken ct)
    {
        Require(id > 0, "Labour record id must be positive.");
        await using var connection = await source.OpenConnectionAsync(ct);
        return await Read(connection, null, id, ct);
    }

    public async Task<LabourRecordResponse?> Update(long id, LabourRecordRequest request, CancellationToken ct)
    {
        Require(id > 0, "Labour record id must be positive.");
        var clean = Normalize(request);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await EnsureReferences(connection, transaction, clean, ct);
        await using var command = Command(connection, transaction, """
            UPDATE labour_records
               SET labour_date=$2,project_id=$3,person_id=$4,labour_category=$5,attendance_status=$6,
                   quantity=$7,unit=$8,rate=$9,total_amount=$10,payment_status=$11,notes=$12,updated_at=NOW()
             WHERE labour_record_id=$1
             RETURNING labour_record_id
            """, id, clean.LabourDate!.Value, clean.ProjectId, clean.PersonId, clean.LabourCategory,
            clean.AttendanceStatus, clean.Quantity, clean.Unit, clean.Rate, CalculatedTotal(clean), clean.PaymentStatus, clean.Notes);
        if (await command.ExecuteScalarAsync(ct) is null)
        {
            await transaction.RollbackAsync(ct);
            return null;
        }
        var result = await Read(connection, transaction, id, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private static async Task<long> Insert(NpgsqlConnection connection, NpgsqlTransaction transaction, LabourRecordRequest request, CancellationToken ct)
    {
        await using var command = Command(connection, transaction, """
            INSERT INTO labour_records(labour_date,project_id,person_id,labour_category,attendance_status,quantity,unit,rate,total_amount,payment_status,notes)
            VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11)
            RETURNING labour_record_id
            """, request.LabourDate!.Value, request.ProjectId, request.PersonId, request.LabourCategory, request.AttendanceStatus,
            request.Quantity, request.Unit, request.Rate, CalculatedTotal(request), request.PaymentStatus, request.Notes);
        return Convert.ToInt64(await command.ExecuteScalarAsync(ct));
    }

    private static async Task<LabourRecordResponse?> Read(NpgsqlConnection connection, NpgsqlTransaction? transaction, long id, CancellationToken ct)
    {
        await using var command = Command(connection, transaction, SelectSql + " WHERE labour_records.labour_record_id=$1", id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadResponse(reader) : null;
    }

    private static LabourRecordResponse ReadResponse(NpgsqlDataReader reader)
        => new(reader.GetInt64(0), reader.GetFieldValue<DateOnly>(1), reader.GetInt64(2), reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetInt64(4), reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetString(7), reader.GetFieldValue<decimal>(8),
            reader.GetString(9), reader.GetFieldValue<decimal>(10), reader.GetFieldValue<decimal>(11), reader.GetString(12),
            reader.IsDBNull(13) ? null : reader.GetString(13), reader.GetFieldValue<DateTimeOffset>(14), reader.GetFieldValue<DateTimeOffset>(15));

    private static LabourRecordRequest Normalize(LabourRecordRequest request)
    {
        Require(request.LabourDate.HasValue && request.LabourDate.Value != default, "Labour date is required.");
        Require(request.ProjectId is > 0, "Project is required.");
        Require(request.PersonId is null or > 0, "PersonId must be a positive person id.");
        var category = OptionalText(request.LabourCategory, "Labour category", 100);
        Require(request.PersonId.HasValue || category is not null, "Select a staff/person or enter a labour category.");
        var attendance = NormalizeAttendance(request.AttendanceStatus);
        Require(request.Quantity >= 0 && request.Quantity <= 99999999999.999m && decimal.Round(request.Quantity, 3) == request.Quantity, "Quantity must be non-negative with at most three decimal places.");
        Require(attendance == "ABSENT" ? request.Quantity == 0 : request.Quantity > 0, attendance == "ABSENT" ? "Absent labour quantity must be zero." : "Quantity must be greater than zero.");
        var unit = RequiredEnum(request.Unit, "Unit", "DAY", "HOUR");
        Require(request.Rate >= 0 && request.Rate <= 999999999999.99m && decimal.Round(request.Rate, 2) == request.Rate, "Rate must be non-negative with at most two decimal places.");
        var payment = NormalizePaymentStatus(request.PaymentStatus, true)!;
        return request with { LabourCategory = category, AttendanceStatus = attendance, Unit = unit, PaymentStatus = payment, Notes = OptionalText(request.Notes, "Notes", 2000) };
    }

    private static async Task EnsureReferences(NpgsqlConnection connection, NpgsqlTransaction transaction, LabourRecordRequest request, CancellationToken ct)
    {
        await EnsureFilterReferences(connection, transaction, request.ProjectId, request.PersonId, ct);
        if (request.PersonId is long personId)
            Require(await Count(connection, transaction, "SELECT count(*) FROM persons WHERE person_id=$1 AND active", ct, personId) == 1, "Select an active staff person.");
    }

    private static async Task EnsureFilterReferences(NpgsqlConnection connection, NpgsqlTransaction transaction, long? projectId, long? personId, CancellationToken ct)
    {
        if (projectId is long selectedProject)
            Require(await Count(connection, transaction, "SELECT count(*) FROM projects WHERE project_id=$1 AND active", ct, selectedProject) == 1, "Select an active project.");
        if (personId is long selectedPerson)
            Require(await Count(connection, transaction, "SELECT count(*) FROM persons WHERE person_id=$1 AND active", ct, selectedPerson) == 1, "Select an active staff person.");
    }

    private static string NormalizeAttendance(string? value)
        => RequiredEnum(value, "Attendance status", "PRESENT", "HALF_DAY", "ABSENT");

    private static string? NormalizePaymentStatus(string? value, bool required)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required) throw new ArgumentException("Payment status is required.");
            return null;
        }
        return RequiredEnum(value, "Payment status", "UNPAID", "PARTIALLY_PAID", "PAID");
    }

    private static string RequiredEnum(string? value, string field, params string[] allowed)
    {
        Require(!string.IsNullOrWhiteSpace(value), $"{field} is required.");
        var normalized = value!.Trim().ToUpperInvariant();
        Require(allowed.Contains(normalized, StringComparer.Ordinal), $"{field} must be {string.Join(", ", allowed)}.");
        return normalized;
    }

    private static string? OptionalText(string? value, string field, int max)
    {
        if (value is null) return null;
        Require(value.Length <= max, $"{field} must be at most {max} characters.");
        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static decimal CalculatedTotal(LabourRecordRequest request)
        => decimal.Round(request.Quantity * request.Rate, 2);

    private static async Task<long> Count(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, CancellationToken ct, params object?[] args)
    {
        await using var command = Command(connection, transaction, sql, args);
        return Convert.ToInt64(await command.ExecuteScalarAsync(ct));
    }

    private static NpgsqlCommand Command(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params object?[] args)
    {
        var command = new NpgsqlCommand(sql, connection) { Transaction = transaction };
        foreach (var value in args) command.Parameters.Add(new NpgsqlParameter { Value = value ?? DBNull.Value });
        return command;
    }

    private static void Require(bool valid, string message) { if (!valid) throw new ArgumentException(message); }
}

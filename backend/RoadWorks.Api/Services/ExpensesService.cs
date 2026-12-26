using System.Data;
using Npgsql;
using RoadWorks.Api.Contracts;

namespace RoadWorks.Api.Services;

public interface IExpensesService
{
    Task<ExpenseResponse> Create(ExpenseRequest request, CancellationToken ct);
    Task<ExpenseListResponse> List(DateOnly? fromDate, DateOnly? toDate, long? projectId, string? category, string? vendorOrPayee, CancellationToken ct);
    Task<ExpenseResponse?> Get(long id, CancellationToken ct);
    Task<ExpenseResponse?> Update(long id, ExpenseRequest request, CancellationToken ct);
    Task<ExpenseReceiptResponse> UploadReceipt(long expenseId, string fileName, string contentType, byte[] data, CancellationToken ct);
    Task<(byte[] Data, string ContentType, string FileName)?> GetReceipt(long expenseId, CancellationToken ct);
}

public sealed class ExpensesService(NpgsqlDataSource source) : IExpensesService
{
    public async Task<ExpenseResponse> Create(ExpenseRequest request, CancellationToken ct)
    {
        var clean = Normalize(request);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await EnsureProject(connection, transaction, clean.ProjectId, ct);
        var party = await ResolveParty(connection, transaction, clean, ct);
        var paidByPersonId = party?.PersonId ?? clean.PaidByPersonId;
        var vendorOrPayee = party?.DisplayName ?? clean.VendorOrPayee;
        await EnsurePerson(connection, transaction, paidByPersonId, ct);
        await using var command = Command(connection, transaction, """
            INSERT INTO expenses(expense_date,project_id,paid_by_person_id,ledger_party_id,category,description,amount,vendor_or_payee,payment_method,receipt_reference,notes)
            VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11)
            RETURNING expense_id
            """, clean.ExpenseDate!.Value, clean.ProjectId, paidByPersonId, party?.Id, clean.Category, clean.Description, clean.Amount,
            vendorOrPayee, clean.PaymentMethod, clean.ReceiptReference, clean.Notes);
        var id = Convert.ToInt64(await command.ExecuteScalarAsync(ct));
        var result = await ReadExpense(connection, transaction, id, ct) ?? throw new InvalidOperationException("The expense could not be read after saving.");
        await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<ExpenseListResponse> List(DateOnly? fromDate, DateOnly? toDate, long? projectId, string? category, string? vendorOrPayee, CancellationToken ct)
    {
        Require(fromDate is null || fromDate.Value != default, "From date is invalid.");
        Require(toDate is null || toDate.Value != default, "To date is invalid.");
        Require(fromDate is null || toDate is null || toDate >= fromDate, "To date cannot be before From date.");
        Require(projectId is null or > 0, "ProjectId must be a positive project id.");
        var cleanCategory = OptionalText(category, "Category filter", 100);
        var cleanVendorOrPayee = OptionalText(vendorOrPayee, "Vendor or payee filter", 200);

        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await using (var readOnly = Command(connection, transaction, "SET TRANSACTION READ ONLY"))
            await readOnly.ExecuteNonQueryAsync(ct);
        if (projectId is long selectedProject)
            await EnsureProject(connection, transaction, selectedProject, ct);

        await using var command = Command(connection, transaction, """
            SELECT e.expense_id,e.expense_date,e.project_id,p.project_name,e.category,e.description,e.amount,
                   e.vendor_or_payee,e.payment_method,e.receipt_reference,e.notes,e.created_at,
                   r.receipt_id,r.original_file_name,r.content_type,r.file_size,r.created_at,
                   e.paid_by_person_id,paid.person_name,
                   a.attachment_id,a.original_file_name,a.content_type,a.file_size,a.created_at,
                   e.ledger_party_id,lp.display_name,lp.party_type
            FROM expenses e
            LEFT JOIN projects p ON p.project_id=e.project_id
            LEFT JOIN expense_receipts r ON r.expense_id=e.expense_id
            LEFT JOIN persons paid ON paid.person_id=e.paid_by_person_id
            LEFT JOIN reimbursement_attachments a ON a.expense_id=e.expense_id
            LEFT JOIN reimbursement_parties lp ON lp.party_id=e.ledger_party_id
            WHERE ($1::date IS NULL OR e.expense_date >= $1)
              AND ($2::date IS NULL OR e.expense_date <= $2)
              AND ($3::bigint IS NULL OR e.project_id=$3)
              AND ($4::text IS NULL OR e.category=$4)
              AND ($5::text IS NULL OR e.vendor_or_payee=$5)
            ORDER BY e.expense_date DESC,e.expense_id DESC
            """, fromDate, toDate, projectId, cleanCategory, cleanVendorOrPayee);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var items = new List<ExpenseResponse>();
        var total = 0m;
        while (await reader.ReadAsync(ct))
        {
            var amount = reader.GetFieldValue<decimal>(6);
            total += amount;
            items.Add(ReadExpense(reader, amount));
        }
        await reader.DisposeAsync();
        await transaction.CommitAsync(ct);
        return new(items, total);
    }

    public async Task<ExpenseResponse?> Get(long id, CancellationToken ct)
    {
        Require(id > 0, "Expense id must be positive.");
        await using var connection = await source.OpenConnectionAsync(ct);
        return await ReadExpense(connection, null, id, ct);
    }

    public async Task<ExpenseResponse?> Update(long id, ExpenseRequest request, CancellationToken ct)
    {
        Require(id > 0, "Expense id must be positive.");
        var clean = Normalize(request);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await EnsureProject(connection, transaction, clean.ProjectId, ct);
        var party = await ResolveParty(connection, transaction, clean, ct);
        var paidByPersonId = party?.PersonId ?? clean.PaidByPersonId;
        var vendorOrPayee = party?.DisplayName ?? clean.VendorOrPayee;
        await EnsurePerson(connection, transaction, paidByPersonId, ct);
        await using var command = Command(connection, transaction, """
            UPDATE expenses
            SET expense_date=$2,project_id=$3,paid_by_person_id=$4,ledger_party_id=$5,category=$6,description=$7,amount=$8,vendor_or_payee=$9,
                payment_method=$10,receipt_reference=$11,notes=$12
            WHERE expense_id=$1
            RETURNING expense_id
            """, id, clean.ExpenseDate!.Value, clean.ProjectId, paidByPersonId, party?.Id, clean.Category, clean.Description, clean.Amount,
            vendorOrPayee, clean.PaymentMethod, clean.ReceiptReference, clean.Notes);
        var changed = await command.ExecuteScalarAsync(ct);
        if (changed is null)
        {
            await transaction.RollbackAsync(ct);
            return null;
        }
        var result = await ReadExpense(connection, transaction, id, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<ExpenseReceiptResponse> UploadReceipt(long expenseId, string fileName, string contentType, byte[] data, CancellationToken ct)
    {
        Require(expenseId > 0, "Expense id must be positive.");
        var cleanFileName = ReceiptFileName(fileName);
        var cleanContentType = contentType.Trim().ToLowerInvariant();
        ValidateReceipt(cleanFileName, cleanContentType, data);

        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var expense = Command(connection, transaction, "SELECT EXISTS(SELECT 1 FROM expenses WHERE expense_id=$1)", expenseId))
            Require(Convert.ToBoolean(await expense.ExecuteScalarAsync(ct)), "Expense was not found.");

        var storageKey = Guid.NewGuid();
        await using var command = Command(connection, transaction, """
            INSERT INTO expense_receipts(expense_id,original_file_name,storage_key,content_type,file_size,file_data)
            VALUES($1,$2,$3,$4,$5,$6)
            ON CONFLICT(expense_id) DO UPDATE SET
                original_file_name=EXCLUDED.original_file_name,
                storage_key=EXCLUDED.storage_key,
                content_type=EXCLUDED.content_type,
                file_size=EXCLUDED.file_size,
                file_data=EXCLUDED.file_data,
                created_at=NOW()
            RETURNING receipt_id,expense_id,original_file_name,content_type,file_size,created_at
            """, expenseId, cleanFileName, storageKey, cleanContentType, data.LongLength, data);
        await using var reader = await command.ExecuteReaderAsync(ct);
        Require(await reader.ReadAsync(ct), "Receipt could not be saved.");
        var result = new ExpenseReceiptResponse(
            reader.GetInt64(0),
            reader.GetInt64(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetInt64(4),
            reader.GetFieldValue<DateTimeOffset>(5));
        await reader.DisposeAsync();
        await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<(byte[] Data, string ContentType, string FileName)?> GetReceipt(long expenseId, CancellationToken ct)
    {
        Require(expenseId > 0, "Expense id must be positive.");
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var command = Command(connection, null, "SELECT file_data,content_type,original_file_name FROM expense_receipts WHERE expense_id=$1", expenseId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return ((byte[])reader[0], reader.GetString(1), reader.GetString(2));
    }

    private static ExpenseRequest Normalize(ExpenseRequest request)
    {
        Require(request.ExpenseDate.HasValue && request.ExpenseDate.Value != default, "Expense date is required.");
        var category = RequiredText(request.Category, "Category", 100);
        var description = RequiredText(request.Description, "Description", 500);
        Require(request.Amount > 0 && decimal.Round(request.Amount, 2) == request.Amount, "Amount must be greater than zero with at most two decimal places.");
        return request with
        {
            Category = category,
            Description = description,
            VendorOrPayee = OptionalText(request.VendorOrPayee, "Vendor or payee", 200),
            PaymentMethod = OptionalText(request.PaymentMethod, "Payment method", 50),
            ReceiptReference = OptionalText(request.ReceiptReference, "Receipt reference", 100),
            Notes = OptionalText(request.Notes, "Notes", 2000)
        };
    }

    private static async Task EnsureProject(NpgsqlConnection connection, NpgsqlTransaction transaction, long? projectId, CancellationToken ct)
    {
        if (projectId is not long selectedProject) return;
        Require(selectedProject > 0, "ProjectId must be a positive project id.");
        await using var command = Command(connection, transaction, "SELECT EXISTS(SELECT 1 FROM projects WHERE project_id=$1)", selectedProject);
        Require(Convert.ToBoolean(await command.ExecuteScalarAsync(ct)), "ProjectId does not identify a registered project.");
    }

    private sealed record PartyInfo(long Id, long? PersonId, string DisplayName, string PartyType);

    private static async Task<PartyInfo?> ResolveParty(NpgsqlConnection connection, NpgsqlTransaction transaction, ExpenseRequest request, CancellationToken ct)
    {
        if (request.LedgerPartyId is long selectedParty)
        {
            Require(selectedParty > 0, "LedgerPartyId must be a positive party id.");
            await using var command = Command(connection, transaction, "SELECT party_id,person_id,display_name,party_type FROM reimbursement_parties WHERE party_id=$1", selectedParty);
            await using var reader = await command.ExecuteReaderAsync(ct);
            Require(await reader.ReadAsync(ct), "The selected Vendor / Payee / Employee does not exist.");
            return new(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1), reader.GetString(2), reader.GetString(3));
        }
        if (request.PaidByPersonId is long personId)
        {
            await using var person = Command(connection, transaction, "SELECT person_id,person_name FROM persons WHERE person_id=$1", personId);
            await using var reader = await person.ExecuteReaderAsync(ct);
            Require(await reader.ReadAsync(ct), "PaidByPersonId does not identify a registered employee.");
            var id = reader.GetInt64(0);
            var name = reader.GetString(1);
            await reader.DisposeAsync();
            return await UpsertParty(connection, transaction, id, name, "EMPLOYEE", ct);
        }
        if (string.IsNullOrWhiteSpace(request.VendorOrPayee)) return null;
        var displayName = request.VendorOrPayee.Trim();
        var normalized = NormalizePartyName(displayName);
        await using var existing = Command(connection, transaction, "SELECT party_id,person_id,display_name,party_type FROM reimbursement_parties WHERE normalized_name=$1", normalized);
        await using var existingReader = await existing.ExecuteReaderAsync(ct);
        if (await existingReader.ReadAsync(ct))
            return new(existingReader.GetInt64(0), existingReader.IsDBNull(1) ? null : existingReader.GetInt64(1), existingReader.GetString(2), existingReader.GetString(3));
        await existingReader.DisposeAsync();
        await using var employee = Command(connection, transaction, "SELECT person_id,person_name FROM persons WHERE lower(regexp_replace(btrim(person_name),'\\s+',' ','g'))=$1 ORDER BY person_id LIMIT 1", normalized);
        await using var employeeReader = await employee.ExecuteReaderAsync(ct);
        if (await employeeReader.ReadAsync(ct))
        {
            var id = employeeReader.GetInt64(0);
            var name = employeeReader.GetString(1);
            await employeeReader.DisposeAsync();
            return await UpsertParty(connection, transaction, id, name, "EMPLOYEE", ct);
        }
        await employeeReader.DisposeAsync();
        return await UpsertParty(connection, transaction, null, displayName, "DYNAMIC_NAME", ct);
    }

    private static async Task<PartyInfo> UpsertParty(NpgsqlConnection connection, NpgsqlTransaction transaction, long? personId, string displayName, string partyType, CancellationToken ct)
    {
        var normalized = NormalizePartyName(displayName);
        await using var command = Command(connection, transaction, """
            INSERT INTO reimbursement_parties(person_id,display_name,party_type,normalized_name)
            VALUES($1,$2,$3,$4)
            ON CONFLICT(normalized_name) DO UPDATE SET
                person_id=EXCLUDED.person_id,display_name=EXCLUDED.display_name,party_type=EXCLUDED.party_type,updated_at=NOW()
            RETURNING party_id,person_id,display_name,party_type
            """, personId, displayName.Trim(), partyType, normalized);
        await using var reader = await command.ExecuteReaderAsync(ct);
        Require(await reader.ReadAsync(ct), "The Vendor / Payee / Employee could not be linked.");
        return new(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1), reader.GetString(2), reader.GetString(3));
    }

    private static string NormalizePartyName(string value)
        => string.Join(' ', value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    private static async Task EnsurePerson(NpgsqlConnection connection, NpgsqlTransaction transaction, long? personId, CancellationToken ct)
    {
        if (personId is not long selectedPerson) return;
        Require(selectedPerson > 0, "Employee id must be a positive person id.");
        await using var command = Command(connection, transaction, "SELECT EXISTS(SELECT 1 FROM persons WHERE person_id=$1)", selectedPerson);
        Require(Convert.ToBoolean(await command.ExecuteScalarAsync(ct)), "PaidByPersonId does not identify a registered employee.");
    }

    private static async Task<ExpenseResponse?> ReadExpense(NpgsqlConnection connection, NpgsqlTransaction? transaction, long id, CancellationToken ct)
    {
        await using var command = Command(connection, transaction, """
            SELECT e.expense_id,e.expense_date,e.project_id,p.project_name,e.category,e.description,e.amount,
                   e.vendor_or_payee,e.payment_method,e.receipt_reference,e.notes,e.created_at,
                   r.receipt_id,r.original_file_name,r.content_type,r.file_size,r.created_at,
                   e.paid_by_person_id,paid.person_name,
                   a.attachment_id,a.original_file_name,a.content_type,a.file_size,a.created_at,
                   e.ledger_party_id,lp.display_name,lp.party_type
            FROM expenses e
            LEFT JOIN projects p ON p.project_id=e.project_id
            LEFT JOIN expense_receipts r ON r.expense_id=e.expense_id
            LEFT JOIN persons paid ON paid.person_id=e.paid_by_person_id
            LEFT JOIN reimbursement_attachments a ON a.expense_id=e.expense_id
            LEFT JOIN reimbursement_parties lp ON lp.party_id=e.ledger_party_id
            WHERE e.expense_id=$1
            """, id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadExpense(reader, reader.GetFieldValue<decimal>(6)) : null;
    }

    private static ExpenseResponse ReadExpense(NpgsqlDataReader reader, decimal amount)
        => new(
            reader.GetInt64(0),
            reader.GetFieldValue<DateOnly>(1),
            reader.IsDBNull(2) ? null : reader.GetInt64(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            amount,
            reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.IsDBNull(8) ? null : reader.GetString(8),
            reader.IsDBNull(9) ? null : reader.GetString(9),
            reader.IsDBNull(10) ? null : reader.GetString(10),
            reader.GetFieldValue<DateTimeOffset>(11),
            reader.IsDBNull(12) ? null : new ExpenseReceiptResponse(
                reader.GetInt64(12),
                reader.GetInt64(0),
                reader.GetString(13),
                reader.GetString(14),
                reader.GetInt64(15),
                reader.GetFieldValue<DateTimeOffset>(16)),
            reader.IsDBNull(17) ? null : reader.GetInt64(17),
            reader.IsDBNull(18) ? null : reader.GetString(18),
            reader.IsDBNull(19) ? null : new ReimbursementAttachmentResponse(
                reader.GetInt64(19),
                reader.GetInt64(0),
                null,
                reader.GetString(20),
                reader.GetString(21),
                reader.GetInt64(22),
                reader.GetFieldValue<DateTimeOffset>(23)),
            reader.IsDBNull(24) ? null : reader.GetInt64(24),
            reader.IsDBNull(25) ? null : reader.GetString(25),
            reader.IsDBNull(26) ? null : reader.GetString(26));

    private static string ReceiptFileName(string fileName)
    {
        Require(!string.IsNullOrWhiteSpace(fileName) && fileName.Length <= 255, "Receipt file name is required and must be at most 255 characters.");
        var clean = Path.GetFileName(fileName.Trim());
        clean = new string(clean.Where(character => !char.IsControl(character) && character != '"' && character != '\'').ToArray());
        Require(clean.Length > 0 && clean.Length <= 255, "Receipt file name is invalid.");
        return clean;
    }

    private static void ValidateReceipt(string fileName, string contentType, byte[] data)
    {
        Require(data.Length > 0 && data.Length <= 10_000_000, "Receipt must be between 1 byte and 10 MB.");
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        var expectedContentType = extension switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            ".pdf" => "application/pdf",
            _ => null
        };
        Require(expectedContentType is not null, "Only JPG, JPEG, PNG, WEBP, GIF and PDF receipts are supported.");
        Require(contentType == expectedContentType, "Receipt content type does not match its file extension.");
        var validSignature = extension switch
        {
            ".jpg" or ".jpeg" => data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF,
            ".png" => HasPrefix(data, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A),
            ".webp" => HasPrefix(data, 0x52, 0x49, 0x46, 0x46) && data.Length >= 12 && HasPrefix(data[8..], 0x57, 0x45, 0x42, 0x50),
            ".gif" => HasPrefix(data, "GIF87a") || HasPrefix(data, "GIF89a"),
            ".pdf" => HasPrefix(data, "%PDF-"),
            _ => false
        };
        Require(validSignature, "Receipt file content is not a valid image or PDF.");
    }

    private static bool HasPrefix(byte[] data, params byte[] prefix)
        => data.Length >= prefix.Length && data.AsSpan(0, prefix.Length).SequenceEqual(prefix);

    private static bool HasPrefix(byte[] data, string prefix)
        => HasPrefix(data, System.Text.Encoding.ASCII.GetBytes(prefix));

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

    private static NpgsqlCommand Command(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params object?[] args)
    {
        var command = new NpgsqlCommand(sql, connection) { Transaction = transaction };
        foreach (var value in args) command.Parameters.Add(new NpgsqlParameter { Value = value ?? DBNull.Value });
        return command;
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new ArgumentException(message);
    }
}

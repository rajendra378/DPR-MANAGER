using System.Data;
using System.Text;
using Npgsql;
using RoadWorks.Api.Contracts;

namespace RoadWorks.Api.Services;

public interface IReimbursementLedgerService
{
    Task<IReadOnlyList<ReimbursementPartySuggestionResponse>> PartySuggestions(string? query, CancellationToken ct);
    Task<PartySpendingLedgerResponse> PartySpending(long? partyId, DateOnly? fromDate, DateOnly? toDate, long? projectId, CancellationToken ct);
    Task<ReimbursementLedgerResponse> List(DateOnly? fromDate, DateOnly? toDate, long? personId, long? projectId, CancellationToken ct);
    Task<ReimbursementTransferResponse> CreateTransfer(ReimbursementTransferRequest request, long createdBy, CancellationToken ct);
    Task<ReimbursementAttachmentResponse> UploadExpenseAttachment(long expenseId, string fileName, string contentType, byte[] data, CancellationToken ct);
    Task<ReimbursementAttachmentResponse> UploadTransferAttachment(long transferId, string fileName, string contentType, byte[] data, CancellationToken ct);
    Task<(byte[] Data, string ContentType, string FileName)?> GetExpenseAttachment(long expenseId, CancellationToken ct);
    Task<(byte[] Data, string ContentType, string FileName)?> GetTransferAttachment(long transferId, CancellationToken ct);
}

public sealed class ReimbursementLedgerService(NpgsqlDataSource source) : IReimbursementLedgerService
{
    private const int MaxAttachmentSize = 10_000_000;

    public async Task<IReadOnlyList<ReimbursementPartySuggestionResponse>> PartySuggestions(string? query, CancellationToken ct)
    {
        var cleanQuery = query?.Trim() ?? string.Empty;
        Require(cleanQuery.Length <= 200, "Party search must be at most 200 characters.");
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await SyncEmployeeParties(connection, transaction, ct);
        await using var command = Command(connection, transaction, """
            SELECT party_id,display_name,party_type
            FROM reimbursement_parties
            WHERE $1::text='' OR display_name ILIKE '%' || $1 || '%'
            ORDER BY display_name,party_type
            LIMIT 50
            """, cleanQuery);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var result = new List<ReimbursementPartySuggestionResponse>();
        while (await reader.ReadAsync(ct)) result.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
        await reader.DisposeAsync();
        await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<PartySpendingLedgerResponse> PartySpending(long? partyId, DateOnly? fromDate, DateOnly? toDate, long? projectId, CancellationToken ct)
    {
        Require(partyId is null or > 0, "Party id must be positive.");
        Require(fromDate is null || fromDate.Value != default, "From date is invalid.");
        Require(toDate is null || toDate.Value != default, "To date is invalid.");
        Require(fromDate is null || toDate is null || toDate >= fromDate, "To date cannot be before From date.");
        Require(projectId is null or > 0, "Project id must be positive.");
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await using (var readOnly = Command(connection, transaction, "SET TRANSACTION READ ONLY")) await readOnly.ExecuteNonQueryAsync(ct);
        await using var command = Command(connection, transaction, """
            SELECT * FROM (
                SELECT e.expense_id, NULL::bigint AS transfer_id, p.party_id,p.display_name,p.party_type,person.role,
                       e.expense_date AS entry_date,e.project_id,pr.project_name,e.description,e.amount AS employee_spent,0::numeric AS company_transfer,
                       'EMPLOYEE_SPENT'::text AS entry_type,e.payment_method,e.receipt_reference AS transaction_details,NULL::text AS transaction_number,
                       a.attachment_id,a.original_file_name,a.content_type,a.file_size,a.created_at,
                       er.receipt_id,er.original_file_name,er.content_type,er.file_size,er.created_at,e.created_at AS uploaded_at
                FROM expenses e
                JOIN reimbursement_parties p ON p.party_id=e.ledger_party_id
                LEFT JOIN persons person ON person.person_id=p.person_id
                LEFT JOIN projects pr ON pr.project_id=e.project_id
                LEFT JOIN reimbursement_attachments a ON a.expense_id=e.expense_id
                LEFT JOIN expense_receipts er ON er.expense_id=e.expense_id
                WHERE ($1::bigint IS NULL OR e.ledger_party_id=$1)
                  AND ($2::date IS NULL OR e.expense_date >= $2)
                  AND ($3::date IS NULL OR e.expense_date <= $3)
                  AND ($4::bigint IS NULL OR e.project_id=$4)
                UNION ALL
                SELECT NULL::bigint AS expense_id,t.transfer_id,p.party_id,p.display_name,p.party_type,person.role,
                       t.transfer_date AS entry_date,t.project_id,pr.project_name,'Company transfer'::text,0::numeric,t.amount,
                       'COMPANY_TRANSFER'::text,t.payment_mode,t.transaction_details,t.transaction_number,
                       a.attachment_id,a.original_file_name,a.content_type,a.file_size,a.created_at,
                       NULL::bigint,NULL::text,NULL::text,NULL::bigint,NULL::timestamptz,t.created_at AS uploaded_at
                FROM reimbursement_transfers t
                JOIN reimbursement_parties p ON p.party_id=t.party_id
                LEFT JOIN persons person ON person.person_id=p.person_id
                LEFT JOIN projects pr ON pr.project_id=t.project_id
                LEFT JOIN reimbursement_attachments a ON a.transfer_id=t.transfer_id
                WHERE ($1::bigint IS NULL OR t.party_id=$1)
                  AND ($2::date IS NULL OR t.transfer_date >= $2)
                  AND ($3::date IS NULL OR t.transfer_date <= $3)
                  AND ($4::bigint IS NULL OR t.project_id=$4)
            ) ledger
            ORDER BY entry_date,uploaded_at,CASE WHEN entry_type='COMPANY_TRANSFER' THEN 0 ELSE 1 END,COALESCE(expense_id,transfer_id)
            """, partyId, fromDate, toDate, projectId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var items = new List<PartySpendingLedgerEntry>();
        var total = 0m;
        var transferredTotal = 0m;
        var runningBalance = 0m;
        long? resolvedPartyId = null;
        string? partyName = null;
        string? partyType = null;
        string? partyRole = null;
        while (await reader.ReadAsync(ct))
        {
            long? expenseId = reader.IsDBNull(0) ? null : reader.GetInt64(0);
            long? transferId = reader.IsDBNull(1) ? null : reader.GetInt64(1);
            resolvedPartyId = reader.GetInt64(2); partyName = reader.GetString(3); partyType = reader.GetString(4); partyRole = reader.IsDBNull(5) ? null : reader.GetString(5);
            var spent = reader.GetFieldValue<decimal>(10); var transferred = reader.GetFieldValue<decimal>(11); total += spent; transferredTotal += transferred; runningBalance += transferred - spent;
            var attachment = reader.IsDBNull(16) ? null : new ReimbursementAttachmentResponse(reader.GetInt64(16), expenseId, transferId, reader.GetString(17), reader.GetString(18), reader.GetInt64(19), reader.GetFieldValue<DateTimeOffset>(20));
            var receipt = reader.IsDBNull(21) ? null : new ExpenseReceiptResponse(reader.GetInt64(21), expenseId!.Value, reader.GetString(22), reader.GetString(23), reader.GetInt64(24), reader.GetFieldValue<DateTimeOffset>(25));
            var entryType = reader.GetString(12);
            items.Add(new(expenseId, transferId, reader.GetInt64(2), reader.GetFieldValue<DateOnly>(6), reader.GetFieldValue<DateTimeOffset>(26), reader.GetString(3), reader.GetString(4), reader.IsDBNull(7) ? null : reader.GetInt64(7), reader.IsDBNull(8) ? null : reader.GetString(8), reader.GetString(9), spent, transferred, runningBalance, entryType, reader.IsDBNull(13) ? null : reader.GetString(13), reader.IsDBNull(14) ? null : reader.GetString(14), reader.IsDBNull(15) ? null : reader.GetString(15), entryType == "COMPANY_TRANSFER" ? "Company Transfer" : "Employee Spent", attachment, receipt));
        }
        await reader.DisposeAsync();
        await transaction.CommitAsync(ct);
        var balance = transferredTotal - total;
        var status = balance == 0 ? "Equal / Settled" : balance < 0 ? "Company owes employee" : "Advance available";
        return partyId is null
            ? new(items, null, "All parties", null, total, transferredTotal, balance, status, null)
            : new(items, resolvedPartyId, partyName, partyType, total, transferredTotal, balance, status, partyRole);
    }

    private static async Task SyncEmployeeParties(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken ct)
    {
        await using var command = Command(connection, transaction, """
            INSERT INTO reimbursement_parties(person_id,display_name,party_type,normalized_name)
            SELECT person_id,btrim(person_name),'EMPLOYEE',lower(regexp_replace(btrim(person_name),'\\s+',' ','g'))
            FROM persons WHERE active AND btrim(person_name)<>''
            ON CONFLICT(normalized_name) DO UPDATE SET person_id=EXCLUDED.person_id,display_name=EXCLUDED.display_name,party_type='EMPLOYEE',updated_at=NOW()
            """);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<ReimbursementLedgerResponse> List(DateOnly? fromDate, DateOnly? toDate, long? personId, long? projectId, CancellationToken ct)
    {
        Require(fromDate is null || fromDate.Value != default, "From date is invalid.");
        Require(toDate is null || toDate.Value != default, "To date is invalid.");
        Require(fromDate is null || toDate is null || toDate >= fromDate, "To date cannot be before From date.");
        Require(personId is null or > 0, "Employee id must be a positive person id.");
        Require(projectId is null or > 0, "Project id must be a positive project id.");

        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await using (var readOnly = Command(connection, transaction, "SET TRANSACTION READ ONLY"))
            await readOnly.ExecuteNonQueryAsync(ct);
        if (personId is long selectedPerson) await EnsurePerson(connection, transaction, selectedPerson, ct, false);
        if (projectId is long selectedProject) await EnsureProject(connection, transaction, selectedProject, ct);

        await using var command = Command(connection, transaction, """
            SELECT * FROM (
                SELECT e.expense_id AS expense_id,
                       NULL::bigint AS transfer_id,
                       e.expense_date AS entry_date,
                       e.paid_by_person_id AS person_id,
                       paid.person_name AS employee_name,
                       e.project_id AS project_id,
                       p.project_name AS project_name,
                       'EMPLOYEE_SPENT'::text AS entry_type,
                       e.description AS description,
                       e.amount AS employee_spent,
                       0::numeric AS company_transfer,
                       e.payment_method AS payment_mode,
                       e.receipt_reference AS transaction_details,
                       1 AS sort_order,
                       a.attachment_id AS attachment_id,
                       a.original_file_name AS attachment_file_name,
                       a.content_type AS attachment_content_type,
                       a.file_size AS attachment_file_size,
                       a.created_at AS attachment_created_at,
                       er.receipt_id AS receipt_id,
                       er.original_file_name AS receipt_file_name,
                       er.content_type AS receipt_content_type,
                       er.file_size AS receipt_file_size,
                       er.created_at AS receipt_created_at
                FROM expenses e
                JOIN persons paid ON paid.person_id=e.paid_by_person_id
                LEFT JOIN projects p ON p.project_id=e.project_id
                LEFT JOIN reimbursement_attachments a ON a.expense_id=e.expense_id
                LEFT JOIN expense_receipts er ON er.expense_id=e.expense_id
                WHERE e.paid_by_person_id IS NOT NULL
                  AND ($1::bigint IS NULL OR e.paid_by_person_id=$1)
                  AND ($2::bigint IS NULL OR e.project_id=$2)
                  AND ($3::date IS NULL OR e.expense_date >= $3)
                  AND ($4::date IS NULL OR e.expense_date <= $4)
                UNION ALL
                SELECT NULL::bigint AS expense_id,
                       t.transfer_id AS transfer_id,
                       t.transfer_date AS entry_date,
                       t.person_id AS person_id,
                       paid.person_name AS employee_name,
                       t.project_id AS project_id,
                       p.project_name AS project_name,
                       'COMPANY_TRANSFER'::text AS entry_type,
                       'Company transfer'::text AS description,
                       0::numeric AS employee_spent,
                       t.amount AS company_transfer,
                       t.payment_mode AS payment_mode,
                       t.transaction_details AS transaction_details,
                       0 AS sort_order,
                       a.attachment_id AS attachment_id,
                       a.original_file_name AS attachment_file_name,
                       a.content_type AS attachment_content_type,
                       a.file_size AS attachment_file_size,
                       a.created_at AS attachment_created_at,
                       NULL::bigint AS receipt_id,
                       NULL::varchar AS receipt_file_name,
                       NULL::varchar AS receipt_content_type,
                       NULL::bigint AS receipt_file_size,
                       NULL::timestamptz AS receipt_created_at
                FROM reimbursement_transfers t
                JOIN persons paid ON paid.person_id=t.person_id
                LEFT JOIN projects p ON p.project_id=t.project_id
                LEFT JOIN reimbursement_attachments a ON a.transfer_id=t.transfer_id
                WHERE ($1::bigint IS NULL OR t.person_id=$1)
                  AND ($2::bigint IS NULL OR t.project_id=$2)
                  AND ($3::date IS NULL OR t.transfer_date >= $3)
                  AND ($4::date IS NULL OR t.transfer_date <= $4)
            ) ledger
            ORDER BY entry_date, sort_order, COALESCE(expense_id, transfer_id)
            """, personId, projectId, fromDate, toDate);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var items = new List<ReimbursementLedgerEntry>();
        var employeeSpent = 0m;
        var companyTransferred = 0m;
        var balance = 0m;
        while (await reader.ReadAsync(ct))
        {
            long? expenseId = reader.IsDBNull(0) ? null : reader.GetInt64(0);
            long? transferId = reader.IsDBNull(1) ? null : reader.GetInt64(1);
            var spent = reader.GetFieldValue<decimal>(9);
            var transferred = reader.GetFieldValue<decimal>(10);
            employeeSpent += spent;
            companyTransferred += transferred;
            balance += transferred - spent;
            var entryType = reader.GetString(7);
            var attachment = reader.IsDBNull(14) ? null : new ReimbursementAttachmentResponse(
                reader.GetInt64(14), expenseId, transferId, reader.GetString(15), reader.GetString(16), reader.GetInt64(17), reader.GetFieldValue<DateTimeOffset>(18));
            var receipt = reader.IsDBNull(19) ? null : new ExpenseReceiptResponse(
                reader.GetInt64(19), expenseId!.Value, reader.GetString(20), reader.GetString(21), reader.GetInt64(22), reader.GetFieldValue<DateTimeOffset>(23));
            items.Add(new(
                expenseId,
                transferId,
                reader.GetFieldValue<DateOnly>(2),
                reader.GetInt64(3),
                reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetInt64(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                entryType,
                reader.GetString(8),
                spent,
                transferred,
                balance,
                reader.IsDBNull(11) ? null : reader.GetString(11),
                reader.IsDBNull(12) ? null : reader.GetString(12),
                SettlementStatus(balance),
                attachment,
                receipt));
        }
        await reader.DisposeAsync();
        await transaction.CommitAsync(ct);
        return new(items, employeeSpent, companyTransferred, balance, SettlementStatus(balance));
    }

    public async Task<ReimbursementTransferResponse> CreateTransfer(ReimbursementTransferRequest request, long createdBy, CancellationToken ct)
    {
        var clean = NormalizeTransfer(request);
        Require(createdBy > 0, "The authenticated user is required.");
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var party = await ResolveTransferParty(connection, transaction, clean, ct);
        await EnsureProject(connection, transaction, clean.ProjectId, ct);
        await EnsureUser(connection, transaction, createdBy, ct);
        await using var command = Command(connection, transaction, """
            INSERT INTO reimbursement_transfers(person_id,party_id,project_id,transfer_date,amount,payment_mode,transaction_number,transaction_details,notes,created_by)
            VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10)
            RETURNING transfer_id
            """, party.PersonId, party.Id, clean.ProjectId, clean.TransferDate!.Value, clean.Amount, clean.PaymentMode,
            clean.TransactionNumber, clean.TransactionDetails, clean.Notes, createdBy);
        var id = Convert.ToInt64(await command.ExecuteScalarAsync(ct));
        var result = await ReadTransfer(connection, transaction, id, ct) ?? throw new InvalidOperationException("The company transfer could not be read after saving.");
        await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<ReimbursementAttachmentResponse> UploadExpenseAttachment(long expenseId, string fileName, string contentType, byte[] data, CancellationToken ct)
    {
        Require(expenseId > 0, "Expense id must be positive.");
        var clean = ValidateAttachment(fileName, contentType, data);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var check = Command(connection, transaction, "SELECT paid_by_person_id FROM expenses WHERE expense_id=$1 FOR UPDATE", expenseId);
        await using var reader = await check.ExecuteReaderAsync(ct);
        Require(await reader.ReadAsync(ct), "Expense was not found.");
        Require(!reader.IsDBNull(0), "Link the expense to an employee before adding a reimbursement attachment.");
        await reader.DisposeAsync();
        var result = await UpsertAttachment(connection, transaction, "expense_id", expenseId, clean.FileName, clean.ContentType, data, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<ReimbursementAttachmentResponse> UploadTransferAttachment(long transferId, string fileName, string contentType, byte[] data, CancellationToken ct)
    {
        Require(transferId > 0, "Transfer id must be positive.");
        var clean = ValidateAttachment(fileName, contentType, data);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var check = Command(connection, transaction, "SELECT EXISTS(SELECT 1 FROM reimbursement_transfers WHERE transfer_id=$1)", transferId);
        Require(Convert.ToBoolean(await check.ExecuteScalarAsync(ct)), "Company transfer was not found.");
        var result = await UpsertAttachment(connection, transaction, "transfer_id", transferId, clean.FileName, clean.ContentType, data, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<(byte[] Data, string ContentType, string FileName)?> GetExpenseAttachment(long expenseId, CancellationToken ct)
        => await GetAttachment(expenseId, true, ct);

    public async Task<(byte[] Data, string ContentType, string FileName)?> GetTransferAttachment(long transferId, CancellationToken ct)
        => await GetAttachment(transferId, false, ct);

    private async Task<(byte[] Data, string ContentType, string FileName)?> GetAttachment(long id, bool expense, CancellationToken ct)
    {
        Require(id > 0, "Attachment owner id must be positive.");
        await using var connection = await source.OpenConnectionAsync(ct);
        var column = expense ? "expense_id" : "transfer_id";
        await using var command = Command(connection, null, $"SELECT file_data,content_type,original_file_name FROM reimbursement_attachments WHERE {column}=$1", id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return ((byte[])reader[0], reader.GetString(1), reader.GetString(2));
    }

    private static async Task<ReimbursementAttachmentResponse> UpsertAttachment(NpgsqlConnection connection, NpgsqlTransaction transaction, string ownerColumn, long ownerId, string fileName, string contentType, byte[] data, CancellationToken ct)
    {
        await using var existing = Command(connection, transaction, $"SELECT attachment_id FROM reimbursement_attachments WHERE {ownerColumn}=$1", ownerId);
        var existingId = await existing.ExecuteScalarAsync(ct);
        if (existingId is not null && existingId is not DBNull)
        {
            await using var update = Command(connection, transaction, $"""
                UPDATE reimbursement_attachments
                SET original_file_name=$2,storage_key=$3,content_type=$4,file_size=$5,file_data=$6,created_at=NOW()
                WHERE attachment_id=$1
                RETURNING attachment_id,expense_id,transfer_id,original_file_name,content_type,file_size,created_at
                """, Convert.ToInt64(existingId), fileName, Guid.NewGuid(), contentType, data.LongLength, data);
            await using var reader = await update.ExecuteReaderAsync(ct);
            Require(await reader.ReadAsync(ct), "Attachment could not be replaced.");
            return ReadAttachment(reader);
        }
        await using var insert = Command(connection, transaction, """
            INSERT INTO reimbursement_attachments(expense_id,transfer_id,original_file_name,storage_key,content_type,file_size,file_data)
            VALUES($1,$2,$3,$4,$5,$6,$7)
            RETURNING attachment_id,expense_id,transfer_id,original_file_name,content_type,file_size,created_at
            """, ownerColumn == "expense_id" ? (long?)ownerId : null, ownerColumn == "transfer_id" ? (long?)ownerId : null,
            fileName, Guid.NewGuid(), contentType, data.LongLength, data);
        await using var inserted = await insert.ExecuteReaderAsync(ct);
        Require(await inserted.ReadAsync(ct), "Attachment could not be saved.");
        return ReadAttachment(inserted);
    }

    private static ReimbursementAttachmentResponse ReadAttachment(NpgsqlDataReader reader)
        => new(
            reader.GetInt64(0),
            reader.IsDBNull(1) ? null : reader.GetInt64(1),
            reader.IsDBNull(2) ? null : reader.GetInt64(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetInt64(5),
            reader.GetFieldValue<DateTimeOffset>(6));

    private static async Task<ReimbursementTransferResponse?> ReadTransfer(NpgsqlConnection connection, NpgsqlTransaction? transaction, long id, CancellationToken ct)
    {
        await using var command = Command(connection, transaction, """
            SELECT t.transfer_id,t.party_id,party.display_name,party.party_type,person.person_id,person.person_name,person.role,
                   t.project_id,p.project_name,t.transfer_date,t.amount,t.payment_mode,t.transaction_number,t.transaction_details,t.notes,
                   t.created_by,t.created_at,t.updated_at,
                   a.attachment_id,a.original_file_name,a.content_type,a.file_size,a.created_at
            FROM reimbursement_transfers t
            JOIN reimbursement_parties party ON party.party_id=t.party_id
            LEFT JOIN persons person ON person.person_id=t.person_id
            LEFT JOIN projects p ON p.project_id=t.project_id
            LEFT JOIN reimbursement_attachments a ON a.transfer_id=t.transfer_id
            WHERE t.transfer_id=$1
            """, id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var attachment = reader.IsDBNull(18) ? null : new ReimbursementAttachmentResponse(
            reader.GetInt64(18), null, reader.GetInt64(0), reader.GetString(19), reader.GetString(20), reader.GetInt64(21), reader.GetFieldValue<DateTimeOffset>(22));
        return new(
            reader.GetInt64(0), reader.IsDBNull(4) ? null : reader.GetInt64(4), reader.IsDBNull(5) ? reader.GetString(2) : reader.GetString(5),
            reader.IsDBNull(7) ? null : reader.GetInt64(7), reader.IsDBNull(8) ? null : reader.GetString(8), reader.GetFieldValue<DateOnly>(9), reader.GetFieldValue<decimal>(10),
            reader.GetString(11), reader.IsDBNull(13) ? null : reader.GetString(13), reader.IsDBNull(14) ? null : reader.GetString(14),
            reader.GetInt64(15), reader.GetFieldValue<DateTimeOffset>(16), reader.GetFieldValue<DateTimeOffset>(17), attachment,
            reader.IsDBNull(1) ? null : reader.GetInt64(1), reader.GetString(2), reader.GetString(3), reader.IsDBNull(6) ? null : reader.GetString(6), reader.IsDBNull(12) ? null : reader.GetString(12));
    }

    private static ReimbursementTransferRequest NormalizeTransfer(ReimbursementTransferRequest request)
    {
        Require(request.TransferDate.HasValue && request.TransferDate.Value != default, "Transfer date is required.");
        Require(request.PersonId is > 0 || request.PartyId is > 0, "Employee / Vendor / Payee is required.");
        Require(request.Amount > 0 && decimal.Round(request.Amount, 2) == request.Amount, "Transfer amount must be greater than zero with at most two decimal places.");
        var mode = RequiredPaymentMode(request.PaymentMode);
        return request with
        {
            PaymentMode = mode,
            TransactionDetails = OptionalText(request.TransactionDetails, "Transaction details", 500),
            Notes = OptionalText(request.Notes, "Notes", 2000),
            TransactionNumber = OptionalText(request.TransactionNumber, "Transaction number", 200)
        };
    }

    private static string RequiredPaymentMode(string? value)
    {
        var mode = value?.Trim().ToUpperInvariant();
        Require(mode is "BANK_TRANSFER" or "NEFT" or "RTGS" or "UPI" or "CASH" or "CHECK" or "IMPS" or "OTHER", "Select a valid payment mode.");
        return mode!;
    }

    private sealed record TransferParty(long Id, long? PersonId, string DisplayName, string PartyType);

    private static async Task<TransferParty> ResolveTransferParty(NpgsqlConnection connection, NpgsqlTransaction transaction, ReimbursementTransferRequest request, CancellationToken ct)
    {
        if (request.PartyId is long partyId)
        {
            await using var selected = Command(connection, transaction, "SELECT party_id,person_id,display_name,party_type FROM reimbursement_parties WHERE party_id=$1", partyId);
            await using var reader = await selected.ExecuteReaderAsync(ct);
            Require(await reader.ReadAsync(ct), "Select a valid Employee / Vendor / Payee.");
            var result = new TransferParty(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1), reader.GetString(2), reader.GetString(3));
            await reader.DisposeAsync();
            if (result.PersonId is long personId) await EnsurePerson(connection, transaction, personId, ct, true);
            return result;
        }
        var legacyPersonId = request.PersonId ?? throw new ArgumentException("Employee / Vendor / Payee is required.");
        Require(legacyPersonId > 0, "Employee / Vendor / Payee is required.");
        await EnsurePerson(connection, transaction, legacyPersonId, ct, true);
        await using var employee = Command(connection, transaction, "SELECT person_id,person_name FROM persons WHERE person_id=$1", legacyPersonId);
        await using var employeeReader = await employee.ExecuteReaderAsync(ct);
        Require(await employeeReader.ReadAsync(ct), "Select an active employee.");
        var displayName = employeeReader.GetString(1);
        await employeeReader.DisposeAsync();
        var normalized = NormalizePartyName(displayName);
        await using var upsert = Command(connection, transaction, """
            INSERT INTO reimbursement_parties(person_id,display_name,party_type,normalized_name)
            VALUES($1,$2,'EMPLOYEE',$3)
            ON CONFLICT(normalized_name) DO UPDATE SET person_id=EXCLUDED.person_id,display_name=EXCLUDED.display_name,party_type='EMPLOYEE',updated_at=NOW()
            RETURNING party_id,person_id,display_name,party_type
            """, legacyPersonId, displayName, normalized);
        await using var partyReader = await upsert.ExecuteReaderAsync(ct);
        Require(await partyReader.ReadAsync(ct), "The employee party could not be linked.");
        return new(partyReader.GetInt64(0), partyReader.GetInt64(1), partyReader.GetString(2), partyReader.GetString(3));
    }

    private static string NormalizePartyName(string value)
        => string.Join(' ', value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    private static async Task EnsurePerson(NpgsqlConnection connection, NpgsqlTransaction transaction, long personId, CancellationToken ct, bool activeOnly)
    {
        var predicate = activeOnly ? " AND active" : string.Empty;
        await using var command = Command(connection, transaction, $"SELECT EXISTS(SELECT 1 FROM persons WHERE person_id=$1{predicate})", personId);
        Require(Convert.ToBoolean(await command.ExecuteScalarAsync(ct)), activeOnly ? "Select an active employee." : "Employee does not identify a registered person.");
    }

    private static async Task EnsureProject(NpgsqlConnection connection, NpgsqlTransaction transaction, long? projectId, CancellationToken ct)
    {
        if (projectId is not long selectedProject) return;
        Require(selectedProject > 0, "Project id must be a positive project id.");
        await using var command = Command(connection, transaction, "SELECT EXISTS(SELECT 1 FROM projects WHERE project_id=$1)", selectedProject);
        Require(Convert.ToBoolean(await command.ExecuteScalarAsync(ct)), "Project does not identify a registered project.");
    }

    private static async Task EnsureUser(NpgsqlConnection connection, NpgsqlTransaction transaction, long userId, CancellationToken ct)
    {
        await using var command = Command(connection, transaction, "SELECT EXISTS(SELECT 1 FROM users WHERE user_id=$1 AND active)", userId);
        Require(Convert.ToBoolean(await command.ExecuteScalarAsync(ct)), "The authenticated user is not active.");
    }

    private static (string FileName, string ContentType) ValidateAttachment(string fileName, string contentType, byte[] data)
    {
        Require(!string.IsNullOrWhiteSpace(fileName) && fileName.Length <= 255, "Attachment file name is required and must be at most 255 characters.");
        var cleanFileName = Path.GetFileName(fileName.Trim());
        cleanFileName = new string(cleanFileName.Where(character => !char.IsControl(character) && character != '"' && character != '\'').ToArray());
        Require(cleanFileName.Length > 0 && cleanFileName.Length <= 255, "Attachment file name is invalid.");
        Require(data.Length > 0 && data.Length <= MaxAttachmentSize, "Attachment must be between 1 byte and 10 MB.");
        var cleanContentType = contentType.Trim().ToLowerInvariant();
        var extension = Path.GetExtension(cleanFileName).ToLowerInvariant();
        var expected = extension switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".pdf" => "application/pdf",
            ".doc" => "application/msword",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            _ => null
        };
        Require(expected is not null, "Only JPG, JPEG, PNG, WEBP, PDF, DOC and DOCX attachments are supported.");
        Require(cleanContentType == expected, "Attachment content type does not match its file extension.");
        var validSignature = extension switch
        {
            ".jpg" or ".jpeg" => data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF,
            ".png" => HasPrefix(data, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A),
            ".webp" => data.Length >= 12 && HasPrefix(data, 0x52, 0x49, 0x46, 0x46) && HasPrefix(data[8..], 0x57, 0x45, 0x42, 0x50),
            ".pdf" => HasPrefix(data, "%PDF-"),
            ".doc" => HasPrefix(data, 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1),
            ".docx" => HasPrefix(data, 0x50, 0x4B, 0x03, 0x04),
            _ => false
        };
        Require(validSignature, "Attachment file content is not a valid supported document.");
        return (cleanFileName, cleanContentType);
    }

    private static bool HasPrefix(byte[] data, params byte[] prefix)
        => data.Length >= prefix.Length && data.AsSpan(0, prefix.Length).SequenceEqual(prefix);

    private static bool HasPrefix(byte[] data, string prefix)
        => HasPrefix(data, Encoding.ASCII.GetBytes(prefix));

    private static string SettlementStatus(decimal balance)
        => balance == 0 ? "Equal" : balance < 0 ? "Company owes employee" : "Advance available";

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

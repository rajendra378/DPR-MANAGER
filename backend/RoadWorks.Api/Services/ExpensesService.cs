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
}

public sealed class ExpensesService(NpgsqlDataSource source) : IExpensesService
{
    public async Task<ExpenseResponse> Create(ExpenseRequest request, CancellationToken ct)
    {
        var clean = Normalize(request);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await EnsureProject(connection, transaction, clean.ProjectId, ct);
        await using var command = Command(connection, transaction, """
            INSERT INTO expenses(expense_date,project_id,category,description,amount,vendor_or_payee,payment_method,receipt_reference,notes)
            VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9)
            RETURNING expense_id
            """, clean.ExpenseDate!.Value, clean.ProjectId, clean.Category, clean.Description, clean.Amount,
            clean.VendorOrPayee, clean.PaymentMethod, clean.ReceiptReference, clean.Notes);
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
                   e.vendor_or_payee,e.payment_method,e.receipt_reference,e.notes,e.created_at
            FROM expenses e
            LEFT JOIN projects p ON p.project_id=e.project_id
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
        await using var command = Command(connection, transaction, """
            UPDATE expenses
            SET expense_date=$2,project_id=$3,category=$4,description=$5,amount=$6,vendor_or_payee=$7,
                payment_method=$8,receipt_reference=$9,notes=$10
            WHERE expense_id=$1
            RETURNING expense_id
            """, id, clean.ExpenseDate!.Value, clean.ProjectId, clean.Category, clean.Description, clean.Amount,
            clean.VendorOrPayee, clean.PaymentMethod, clean.ReceiptReference, clean.Notes);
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

    private static async Task<ExpenseResponse?> ReadExpense(NpgsqlConnection connection, NpgsqlTransaction? transaction, long id, CancellationToken ct)
    {
        await using var command = Command(connection, transaction, """
            SELECT e.expense_id,e.expense_date,e.project_id,p.project_name,e.category,e.description,e.amount,
                   e.vendor_or_payee,e.payment_method,e.receipt_reference,e.notes,e.created_at
            FROM expenses e
            LEFT JOIN projects p ON p.project_id=e.project_id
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
            reader.GetFieldValue<DateTimeOffset>(11));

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

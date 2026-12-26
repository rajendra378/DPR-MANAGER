namespace RoadWorks.Api.Contracts;

/// <summary>Metadata for an optional employee-expense or company-transfer attachment.</summary>
public sealed record ReimbursementAttachmentResponse(
    long Id,
    long? ExpenseId,
    long? TransferId,
    string FileName,
    string ContentType,
    long FileSize,
    DateTimeOffset CreatedAt);

/// <summary>Creates one cumulative company transfer for an employee.</summary>
public sealed record ReimbursementTransferRequest(
    DateOnly? TransferDate,
    long? PersonId,
    long? ProjectId,
    decimal Amount,
    string? PaymentMode,
    string? TransactionDetails = null,
    string? Notes = null,
    long? PartyId = null,
    string? TransactionNumber = null);

/// <summary>Represents a saved company transfer without sensitive staff information.</summary>
public sealed record ReimbursementTransferResponse(
    long Id,
    long? PersonId,
    string EmployeeName,
    long? ProjectId,
    string? ProjectName,
    DateOnly TransferDate,
    decimal Amount,
    string PaymentMode,
    string? TransactionDetails,
    string? Notes,
    long CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    ReimbursementAttachmentResponse? Attachment = null,
    long? PartyId = null,
    string? PartyName = null,
    string? PartyType = null,
    string? PartyRole = null,
    string? TransactionNumber = null);

/// <summary>A party suggestion for the Vendor / Payee / Employee expense combobox.</summary>
public sealed record ReimbursementPartySuggestionResponse(long Id, string DisplayName, string PartyType);

/// <summary>One spending-only entry in a generic party ledger.</summary>
public sealed record PartySpendingLedgerEntry(
    long? ExpenseId,
    long? TransferId,
    long PartyId,
    DateOnly Date,
    DateTimeOffset CreatedAt,
    string PartyName,
    string PartyType,
    long? ProjectId,
    string? ProjectName,
    string Description,
    decimal EmployeeSpent,
    decimal CompanyTransfer,
    decimal RunningBalance,
    string EntryType,
    string? PaymentMode,
    string? TransactionDetails,
    string? TransactionNumber,
    string Status,
    ReimbursementAttachmentResponse? Attachment = null,
    ExpenseReceiptResponse? Receipt = null);

/// <summary>A filtered spending-only ledger for one generic party.</summary>
public sealed record PartySpendingLedgerResponse(
    IReadOnlyList<PartySpendingLedgerEntry> Items,
    long? PartyId,
    string? PartyName,
    string? PartyType,
    decimal TotalSpent,
    decimal TotalTransferred,
    decimal Balance,
    string Status,
    string? PartyRole = null);

/// <summary>One chronological employee-spent or company-transfer ledger entry.</summary>
public sealed record ReimbursementLedgerEntry(
    long? ExpenseId,
    long? TransferId,
    DateOnly Date,
    long PersonId,
    string EmployeeName,
    long? ProjectId,
    string? ProjectName,
    string EntryType,
    string Description,
    decimal EmployeeSpent,
    decimal CompanyTransfer,
    decimal RunningBalance,
    string? PaymentMode,
    string? TransactionDetails,
    string Status,
    ReimbursementAttachmentResponse? Attachment = null,
    ExpenseReceiptResponse? Receipt = null);

/// <summary>A filtered cumulative reimbursement ledger and settlement totals.</summary>
public sealed record ReimbursementLedgerResponse(
    IReadOnlyList<ReimbursementLedgerEntry> Items,
    decimal EmployeeSpent,
    decimal CompanyTransferred,
    decimal Balance,
    string Status);

namespace RoadWorks.Api.Contracts;

/// <summary>Creates or updates one project or general expense.</summary>
public sealed record ExpenseRequest(
    DateOnly? ExpenseDate,
    long? ProjectId,
    string? Category,
    string? Description,
    decimal Amount,
    string? VendorOrPayee = null,
    string? PaymentMethod = null,
    string? ReceiptReference = null,
    string? Notes = null,
    long? PaidByPersonId = null,
    long? LedgerPartyId = null);

/// <summary>Represents a stored expense with its optional project label.</summary>
public sealed record ExpenseResponse(
    long Id,
    DateOnly ExpenseDate,
    long? ProjectId,
    string? ProjectName,
    string Category,
    string Description,
    decimal Amount,
    string? VendorOrPayee,
    string? PaymentMethod,
    string? ReceiptReference,
    string? Notes,
    DateTimeOffset CreatedAt,
    ExpenseReceiptResponse? Receipt = null,
    long? PaidByPersonId = null,
    string? PaidByPersonName = null,
    ReimbursementAttachmentResponse? ReimbursementAttachment = null,
    long? LedgerPartyId = null,
    string? LedgerPartyName = null,
    string? LedgerPartyType = null);

/// <summary>A filtered expense list with its C#-calculated total.</summary>
public sealed record ExpenseListResponse(IReadOnlyList<ExpenseResponse> Items, decimal TotalAmount);

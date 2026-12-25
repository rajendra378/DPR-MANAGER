namespace RoadWorks.Api.Contracts;

/// <summary>Metadata for an optional receipt attached to an expense.</summary>
public sealed record ExpenseReceiptResponse(
    long Id,
    long ExpenseId,
    string FileName,
    string ContentType,
    long FileSize,
    DateTimeOffset CreatedAt);

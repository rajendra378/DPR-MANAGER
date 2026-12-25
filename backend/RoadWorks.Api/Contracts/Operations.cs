namespace RoadWorks.Api.Contracts;

/// <summary>A selectable master record.</summary>
public sealed record Lookup(long Id, string Name, string? Type = null, long? CompanyId = null, long? ProjectId = null, DateOnly? StartDate = null,
    string? CompanyName = null, string? CompanyType = null, decimal? MonthlyRentalAmount = null);
/// <summary>A staff master record with optional identity, bank and tax details.</summary>
public sealed record PersonLookup(
    long Id,
    string Name,
    string? Type = null,
    string? AadhaarNumber = null,
    string? BankAccountNumber = null,
    string? BankIfscCode = null,
    string? PanCardNumber = null,
    long? AadhaarDocumentId = null,
    long? BankDocumentId = null,
    long? PanCardDocumentId = null,
    DateOnly? StartDate = null);
/// <summary>Master records required for daily entry.</summary>
public sealed record Masters(IReadOnlyList<Lookup> Companies, IReadOnlyList<Lookup> Machines, IReadOnlyList<Lookup> Projects, IReadOnlyList<Lookup> Locations, IReadOnlyList<Lookup> Users, IReadOnlyList<Lookup> Persons, IReadOnlyList<Lookup> Vendors);
/// <summary>Creates a company, vehicle, project, or location.</summary>
public sealed record MasterRequest(string Name, string? Type, long? CompanyId, long? ProjectId, DateOnly? StartDate = null,
    string? AadhaarNumber = null, string? BankAccountNumber = null, string? BankIfscCode = null, string? PanCardNumber = null,
    decimal? MonthlyRentalAmount = null);
/// <summary>Metadata for a staff identity, bank or tax document image.</summary>
public sealed record PersonDocumentResponse(long Id, long PersonId, string DocumentType, string FileName, string ContentType, long FileSize, DateTimeOffset CreatedAt);
/// <summary>A work point or section, optionally tagged with road side and shift; no duplicate meter readings.</summary>
public sealed record WorkLocation(long? LocationId = null, long? EndLocationId = null, string? Side = null, string? Shift = null, string? LocationText = null, string? EndLocationText = null);
/// <summary>Reported company hours/km and optional trips. Partial allocations are allowed; missing values are not inferred.</summary>
public sealed record WorkAllocation(long CompanyId, decimal Quantity, int? Trips = null, string? Shift = null, string? Remarks = null);
/// <summary>A vehicle shift and its work entry. LocationId alone means a single point; EndLocationId adds the other endpoint of a worked section. CompanyId is the company worked for, not the vehicle owner.</summary>
public sealed record DprRow(long MachineId, string Shift, decimal? WorkingDay, int? TotalTrips, bool Issue, string? IssueDescription,
    string? OtherRemarks, long? EngineerId, long? SupervisorId, long? CompanyId, long? LocationId, string? WorkDescription, decimal? StartingReading, decimal? ClosingReading, long? EndLocationId = null,
    string WorkStatus = "WORKING", IReadOnlyList<WorkLocation>? Locations = null, IReadOnlyList<WorkAllocation>? Allocations = null,
    decimal? DieselMorningLitres = null, decimal? DieselNightLitres = null, decimal? DieselTotalLitres = null, long? PersonId = null);
/// <summary>A complete daily report to create or replace while in draft.</summary>
public sealed record SaveDprRequest(DateOnly ReportDate, long ProjectId, long PreparedBy, string? Remarks, IReadOnlyList<DprRow> Rows);
/// <summary>A saved daily report.</summary>
public sealed record DprResponse(long Id, DateOnly ReportDate, long ProjectId, long PreparedBy, string Status, string? Remarks, IReadOnlyList<DprRow> Rows, IReadOnlyList<DprImageResponse>? Images = null);
/// <summary>Metadata for an image attached to a daily DPR.</summary>
public sealed record DprImageResponse(long Id, string FileName, string ContentType, long FileSize, DateTimeOffset CreatedAt);
/// <summary>A dated, shift-specific diesel issue.</summary>
public sealed record DieselRequest(DateOnly IssueDate, long MachineId, string? Shift, decimal QuantityLitres, long IssuedBy, string? Remarks);
/// <summary>A diesel issue including its vehicle and owning company.</summary>
public sealed record DieselResponse(long Id, DateOnly IssueDate, long MachineId, string MachineName, string CompanyName, string CompanyType, string? Shift, decimal QuantityLitres, long IssuedBy, string? Remarks);
/// <summary>Persisted daily total with shift breakdown and all vehicle issues.</summary>
public sealed record DieselDayResponse(DateOnly IssueDate, decimal TotalLitres, decimal MorningLitres, decimal NightLitres, decimal UnknownLitres, IReadOnlyList<DieselResponse> Issues, decimal OpeningStockLitres, decimal AvailableStockLitres);
/// <summary>A daily diesel aggregate inside a selected date range.</summary>
public sealed record DieselRangeDay(DateOnly IssueDate, decimal OpeningStockLitres, decimal MorningLitres, decimal NightLitres, decimal UnknownLitres, decimal UsedDieselLitres, decimal AvailableStockLitres);
/// <summary>Diesel inventory and issue totals for one day or an inclusive date range.</summary>
public sealed record DieselRangeResponse(DateOnly FromDate, DateOnly ToDate, decimal OpeningStockLitres, decimal MorningLitres, decimal NightLitres, decimal UnknownLitres, decimal UsedDieselLitres, decimal AvailableStockLitres, IReadOnlyList<DieselRangeDay> Days);
/// <summary>One vehicle's diesel totals for one date.</summary>
public sealed record DieselVehicleRangeDay(DateOnly IssueDate, decimal MorningLitres, decimal NightLitres, decimal UnknownLitres, decimal TotalLitres);
/// <summary>Read-only diesel history for one vehicle across an inclusive date range.</summary>
public sealed record DieselVehicleRangeResponse(long MachineId, string MachineName, string CompanyName, DateOnly FromDate, DateOnly ToDate, decimal MorningLitres, decimal NightLitres, decimal UnknownLitres, decimal TotalLitres, IReadOnlyList<DieselVehicleRangeDay> Days);
/// <summary>An inventory delivery.</summary>
public sealed record RestockRequest(DateOnly TransactionDate, decimal QuantityLitres, string? Supplier, long CreatedBy, string? Remarks);
/// <summary>The current diesel stock.</summary>
public sealed record StockResponse(decimal CurrentStockLitres);
/// <summary>A saved report available for read-only review.</summary>
public sealed record StoredDprSummary(long Id, DateOnly ReportDate, long ProjectId, string ProjectName, string PreparedByName, string Status, long VehicleCount, DateTimeOffset UpdatedAt);
/// <summary>A page of stored reports and all projects that have saved reports, including inactive projects.</summary>
public sealed record StoredDprPage(IReadOnlyList<StoredDprSummary> Items, long TotalCount, int Page, int PageSize, IReadOnlyList<Lookup> Projects);
/// <summary>A report read back from the database, with labels including inactive master records and saved ownership.</summary>
public sealed record StoredDprDetail(DprResponse Report, string ProjectName, string PreparedByName, DateTimeOffset UpdatedAt, IReadOnlyList<Lookup> Machines, IReadOnlyList<Lookup> Companies, IReadOnlyList<Lookup> Locations, IReadOnlyList<Lookup> Persons);
/// <summary>One read-only DPR work entry for a selected vehicle and date range.</summary>
public sealed record VehicleDprHistoryItem(DateOnly ReportDate, string ProjectName, DprRow Row);
/// <summary>Read-only DPR history for one vehicle across an inclusive date range and optional shift.</summary>
public sealed record VehicleDprHistoryResponse(long MachineId, string MachineName, string MeasurementType, string CompanyName, DateOnly FromDate, DateOnly ToDate, string? Shift, IReadOnlyList<Lookup> Companies, IReadOnlyList<Lookup> Locations, IReadOnlyList<Lookup> Persons, IReadOnlyList<VehicleDprHistoryItem> Items);

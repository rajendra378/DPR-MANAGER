using System.Text.Json;
using Npgsql;
using RoadWorks.Api.Contracts;

namespace RoadWorks.Api.Services;

public interface IOperationsService
{
    Task<Masters> Masters(CancellationToken ct);
    Task<Lookup> CreateMaster(string kind, MasterRequest request, CancellationToken ct);
    Task<IReadOnlyList<Lookup>> ActiveCompanies(CancellationToken ct);
    Task<IReadOnlyList<Lookup>> ActiveMachines(CancellationToken ct);
    Task<IReadOnlyList<PersonLookup>> ActivePersons(bool includeSensitiveStaff, CancellationToken ct);
    Task<IReadOnlyList<Lookup>> ActiveProjects(CancellationToken ct);
    Task<IReadOnlyList<Lookup>> ActiveLocations(CancellationToken ct);
    Task<Lookup?> UpdateCompany(long companyId, MasterRequest request, CancellationToken ct);
    Task<Lookup?> UpdateMachine(long machineId, MasterRequest request, CancellationToken ct);
    Task<Lookup?> UpdatePerson(long personId, MasterRequest request, CancellationToken ct);
    Task<Lookup?> UpdateProject(long projectId, MasterRequest request, CancellationToken ct);
    Task<Lookup?> UpdateLocation(long locationId, MasterRequest request, CancellationToken ct);
    Task<bool> DeactivateCompany(long companyId, CancellationToken ct);
    Task<bool> DeactivateMachine(long machineId, CancellationToken ct);
    Task<bool> DeactivatePerson(long personId, CancellationToken ct);
    Task<bool> DeactivateProject(long projectId, CancellationToken ct);
    Task<bool> DeactivateLocation(long locationId, CancellationToken ct);
    Task<DprResponse?> GetDpr(long projectId, DateOnly date, CancellationToken ct);
    Task<DprResponse> SaveDpr(SaveDprRequest request, CancellationToken ct);
    Task<DieselDayResponse> DieselDay(DateOnly date, CancellationToken ct);
    Task<DieselRangeResponse> DieselRange(DateOnly fromDate, DateOnly toDate, CancellationToken ct);
    Task<DieselVehicleRangeResponse?> DieselVehicleRange(long machineId, DateOnly fromDate, DateOnly toDate, CancellationToken ct);
    Task<DieselResponse> IssueDiesel(DieselRequest request, CancellationToken ct);
    Task<StockResponse> Stock(CancellationToken ct);
    Task<long> Restock(RestockRequest request, CancellationToken ct);
    Task<StoredDprPage> StoredDprs(DateOnly? date, long? projectId, int page, int pageSize, CancellationToken ct);
    Task<StoredDprDetail?> StoredDpr(long id, CancellationToken ct);
    Task<VehicleDprHistoryResponse?> VehicleDprHistory(long machineId, DateOnly fromDate, DateOnly toDate, string? shift, CancellationToken ct);
    Task<bool> DeleteDpr(long id, CancellationToken ct);
    Task<DprImageResponse> AddDprImage(long reportId, string fileName, string contentType, byte[] data, CancellationToken ct);
    Task<(byte[] Data, string ContentType, string FileName)?> GetDprImage(long imageId, CancellationToken ct);
    Task<PersonDocumentResponse> SavePersonDocument(long personId, string documentType, string fileName, string contentType, byte[] data, CancellationToken ct);
    Task<(byte[] Data, string ContentType, string FileName)?> GetPersonDocument(long personId, string documentType, CancellationToken ct);
}

public sealed class OperationsService(NpgsqlDataSource source) : IOperationsService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed record VehicleDprHeader(long Id, DateOnly ReportDate, long ProjectId, string ProjectName);
    public async Task<StoredDprPage> StoredDprs(DateOnly? date, long? projectId, int page, int pageSize, CancellationToken ct)
    {
        Require(page >= 1 && page <= 1000000 && pageSize >= 1 && pageSize <= 100,"Page must be positive and page size between 1 and 100.");
        Require(projectId is null or > 0,"Select a valid project.");
        await using var c=await source.OpenConnectionAsync(ct);
        await using var tx=await c.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        const string filter=" WHERE ($1::date IS NULL OR r.report_date=$1) AND ($2::bigint IS NULL OR r.project_id=$2)";
        var total=await Id(c,"SELECT count(*) FROM daily_reports r"+filter,ct,date,projectId);
        var items=await Query<StoredDprSummary>(c,"""
            SELECT r.report_id id,r.report_date reportDate,r.project_id projectId,p.project_name projectName,u.username preparedByName,r.status,r.updated_at updatedAt,
                (SELECT count(*) FROM machine_daily_summaries d WHERE d.report_id=r.report_id) vehicleCount
            FROM daily_reports r JOIN projects p USING(project_id) JOIN users u ON u.user_id=r.prepared_by
            """+filter+" ORDER BY r.report_date DESC,r.report_id DESC LIMIT $3 OFFSET $4",ct,date,projectId,pageSize,(page-1)*pageSize);
        var projects=await Query<Lookup>(c,"SELECT p.project_id id,p.project_name name FROM projects p WHERE EXISTS(SELECT 1 FROM daily_reports r WHERE r.project_id=p.project_id) ORDER BY p.project_name,p.project_id",ct);
        await tx.CommitAsync(ct);
        return new(items,total,page,pageSize,projects);
    }
    public async Task<StoredDprDetail?> StoredDpr(long id,CancellationToken ct)
    {
        await using var c=await source.OpenConnectionAsync(ct);
        await using var tx=await c.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var headers=await Query<StoredDprSummary>(c,"SELECT r.report_id id,r.report_date reportDate,r.project_id projectId,p.project_name projectName,u.username preparedByName,r.status,r.updated_at updatedAt,0 vehicleCount FROM daily_reports r JOIN projects p USING(project_id) JOIN users u ON u.user_id=r.prepared_by WHERE r.report_id=$1",ct,id);
        if(headers.Count==0) return null;
        var h=headers[0];
        var report=(await ReadDpr(c,h.ProjectId,h.ReportDate,ct))!;
        var machines=await Query<Lookup>(c,"SELECT m.machine_id id,m.machine_name_or_number name,m.measurement_type type,d.company_id companyId FROM machine_daily_summaries d JOIN machines m USING(machine_id) WHERE d.report_id=$1 ORDER BY m.machine_id",ct,id);
        var companyIds=machines.Select(m=>m.CompanyId).Concat(report.Rows.Select(r=>r.CompanyId)).Concat(report.Rows.SelectMany(r=>r.Allocations ?? []).Select(a=>(long?)a.CompanyId)).Where(x=>x.HasValue).Select(x=>x!.Value).Distinct().ToArray();
        var locationIds=report.Rows.SelectMany(r=>r.Locations ?? []).SelectMany(l=>new long?[]{l.LocationId,l.EndLocationId}).Where(x=>x.HasValue).Select(x=>x!.Value).Distinct().ToArray();
        var personIds=report.Rows.SelectMany(r=>new[]{r.PersonId,r.EngineerId,r.SupervisorId}).Where(x=>x.HasValue).Select(x=>x!.Value).Distinct().ToArray();
        var companies=await Query<Lookup>(c,"SELECT company_id id,company_name name,company_type type FROM companies WHERE company_id=ANY($1)",ct,companyIds);
        var locations=await Query<Lookup>(c,"SELECT location_id id,location_name name,project_id projectId FROM locations WHERE location_id=ANY($1)",ct,locationIds);
        var persons=await Query<Lookup>(c,"SELECT person_id id,person_name name,role type FROM persons WHERE person_id=ANY($1)",ct,personIds);
        await tx.CommitAsync(ct);
        return new(report,h.ProjectName,h.PreparedByName,h.UpdatedAt,machines,companies,locations,persons);
    }

    public async Task<VehicleDprHistoryResponse?> VehicleDprHistory(long machineId, DateOnly fromDate, DateOnly toDate, string? shift, CancellationToken ct)
    {
        Require(machineId > 0, "Select a vehicle.");
        Require(fromDate != default && toDate != default, "Select both vehicle history dates.");
        Require(toDate >= fromDate, "To date cannot be before From date.");
        Require(toDate.DayNumber - fromDate.DayNumber <= 366, "Vehicle history range cannot exceed 367 days.");
        shift = string.IsNullOrWhiteSpace(shift) ? null : shift.ToUpperInvariant();
        Require(shift is null or "MORNING" or "NIGHT" or "DAILY", "Select Morning, Evening/Night or Whole day shift.");
        await using var c = await source.OpenConnectionAsync(ct);
        var machines = await Query<Lookup>(c, "SELECT m.machine_id id,m.machine_name_or_number name,m.measurement_type type,m.company_id companyId FROM machines m JOIN companies c USING(company_id) WHERE m.machine_id=$1", ct, machineId);
        if (machines.Count == 0) return null;
        var owners = await Query<Lookup>(c, "SELECT company_id id,company_name name FROM companies WHERE company_id=$1", ct, machines[0].CompanyId);
        var headers = await Query<VehicleDprHeader>(c, """
            SELECT DISTINCT r.report_id id,r.report_date reportDate,r.project_id projectId,p.project_name projectName
            FROM daily_reports r JOIN projects p USING(project_id)
            JOIN machine_daily_summaries d USING(report_id)
            WHERE d.machine_id=$1 AND r.report_date BETWEEN $2 AND $3
            ORDER BY r.report_date,r.report_id
            """, ct, machineId, fromDate, toDate);
        var items = new List<VehicleDprHistoryItem>();
        foreach (var header in headers)
        {
            var report = await ReadDpr(c, header.ProjectId, header.ReportDate, ct);
            if (report is null) continue;
            items.AddRange(report.Rows.Where(row => row.MachineId == machineId && (shift is null || row.Shift == shift)).Select(row => new VehicleDprHistoryItem(header.ReportDate, header.ProjectName, row)));
        }
        var companyIds = items.SelectMany(item => (item.Row.Allocations ?? []).Select(allocation => (long?)allocation.CompanyId).Append(item.Row.CompanyId)).Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToArray();
        var locationIds = items.SelectMany(item => item.Row.Locations ?? []).SelectMany(location => new long?[] { location.LocationId, location.EndLocationId }).Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToArray();
        var personIds = items.Select(item => item.Row.PersonId ?? item.Row.EngineerId ?? item.Row.SupervisorId).Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToArray();
        var companies = await Query<Lookup>(c, "SELECT company_id id,company_name name,company_type type FROM companies WHERE company_id=ANY($1)", ct, companyIds);
        var locations = await Query<Lookup>(c, "SELECT location_id id,location_name name,project_id projectId FROM locations WHERE location_id=ANY($1)", ct, locationIds);
        var persons = await Query<Lookup>(c, "SELECT person_id id,person_name name,role type FROM persons WHERE person_id=ANY($1)", ct, personIds);
        return new(machineId, machines[0].Name, machines[0].Type!, owners[0].Name, fromDate, toDate, shift, companies, locations, persons, items);
    }

    public async Task<bool> DeleteDpr(long id, CancellationToken ct)
    {
        await using var c=await source.OpenConnectionAsync(ct);
        await using var tx=await c.BeginTransactionAsync(ct);
        var reports=await Query<Lookup>(c,"SELECT report_id id,status name FROM daily_reports WHERE report_id=$1 FOR UPDATE",ct,id);
        if(reports.Count==0){await tx.RollbackAsync(ct);return false;}
        if(reports[0].Name!="DRAFT") throw new InvalidOperationException("Only draft DPRs can be deleted.");
        await Execute(c,"UPDATE diesel_issues SET summary_id=NULL WHERE summary_id IN (SELECT s.summary_id FROM machine_shift_summaries s JOIN machine_daily_summaries d USING(daily_summary_id) WHERE d.report_id=$1)",ct,id);
        await Execute(c,"DELETE FROM daily_reports WHERE report_id=$1",ct,id);
        await tx.CommitAsync(ct); return true;
    }
    public async Task<DprImageResponse> AddDprImage(long reportId,string fileName,string contentType,byte[] data,CancellationToken ct)
    {
        Text(fileName,"Image file name",255); Require(data.Length>0 && data.Length<=10_000_000,"Image must be between 1 byte and 10 MB.");
        Require(contentType is "image/jpeg" or "image/png" or "image/webp" or "image/gif","Only JPEG, PNG, WEBP and GIF images are supported.");
        await using var c=await source.OpenConnectionAsync(ct);
        var reports=await Query<Lookup>(c,"SELECT report_id id,status name FROM daily_reports WHERE report_id=$1",ct,reportId);
        Require(reports.Count==1,"Saved DPR was not found.");
        if(reports[0].Name!="DRAFT") throw new InvalidOperationException("Only draft DPRs can receive new images.");
        var dates=await Query<Lookup>(c,"SELECT report_id id,report_date name FROM daily_reports WHERE report_id=$1",ct,reportId);
        await using var command=Command(c,"INSERT INTO daily_report_images(report_id,report_date,file_name,content_type,file_size,image_data) VALUES($1,$2,$3,$4,$5,$6) RETURNING image_id",reportId,DateOnly.Parse(dates[0].Name),fileName,contentType,data.LongLength,data);
        var id=Convert.ToInt64(await command.ExecuteScalarAsync(ct));
        return new(id,fileName,contentType,data.LongLength,DateTimeOffset.UtcNow);
    }
    public async Task<(byte[] Data,string ContentType,string FileName)?> GetDprImage(long imageId,CancellationToken ct)
    {
        await using var c=await source.OpenConnectionAsync(ct);
        await using var command=Command(c,"SELECT image_data,content_type,file_name FROM daily_report_images WHERE image_id=$1",imageId);
        await using var reader=await command.ExecuteReaderAsync(ct);
        if(!await reader.ReadAsync(ct))return null;
        return ((byte[])reader[0],(string)reader[1],(string)reader[2]);
    }
    public async Task<PersonDocumentResponse> SavePersonDocument(long personId, string documentType, string fileName, string contentType, byte[] data, CancellationToken ct)
    {
        var type = PersonDocumentType(documentType);
        Text(fileName, "Image file name", 255);
        Require(data.Length > 0 && data.Length <= 10_000_000, "Image must be between 1 byte and 10 MB.");
        Require(contentType is "image/jpeg" or "image/png" or "image/webp" or "image/gif", "Only JPEG, PNG, WEBP and GIF images are supported.");
        await using var c = await source.OpenConnectionAsync(ct);
        Require(await Id(c, "SELECT count(*) FROM persons WHERE person_id=$1 AND active", ct, personId) == 1, "Active staff record was not found.");
        await using var command = Command(c, """
            INSERT INTO person_documents(person_id,document_type,file_name,content_type,file_size,image_data)
            VALUES($1,$2,$3,$4,$5,$6)
            ON CONFLICT(person_id,document_type) DO UPDATE SET
                file_name=EXCLUDED.file_name,content_type=EXCLUDED.content_type,file_size=EXCLUDED.file_size,image_data=EXCLUDED.image_data,created_at=NOW()
            RETURNING document_id,person_id,document_type,file_name,content_type,file_size,created_at
            """, personId, type, fileName.Trim(), contentType, data.LongLength, data);
        await using var reader = await command.ExecuteReaderAsync(ct);
        Require(await reader.ReadAsync(ct), "Staff document could not be saved.");
        return new(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetInt64(5), reader.GetFieldValue<DateTimeOffset>(6));
    }
    public async Task<(byte[] Data,string ContentType,string FileName)?> GetPersonDocument(long personId, string documentType, CancellationToken ct)
    {
        var type = PersonDocumentType(documentType);
        await using var c = await source.OpenConnectionAsync(ct);
        await using var command = Command(c, "SELECT image_data,content_type,file_name FROM person_documents WHERE person_id=$1 AND document_type=$2", personId, type);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return ((byte[])reader[0], (string)reader[1], (string)reader[2]);
    }
    private static NpgsqlCommand Command(NpgsqlConnection connection, string sql, params object?[] args)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach (var value in args) command.Parameters.Add(new NpgsqlParameter { Value = value ?? DBNull.Value });
        return command;
    }
    private static async Task<List<T>> Query<T>(NpgsqlConnection connection, string sql, CancellationToken ct, params object?[] args)
    {
        await using var command = Command(connection, $"SELECT COALESCE(json_agg(result), '[]'::json)::text FROM ({sql}) result", args);
        var json = (string)(await command.ExecuteScalarAsync(ct))!;
        return JsonSerializer.Deserialize<List<T>>(json, Json)!;
    }
    private static async Task<long> Id(NpgsqlConnection connection, string sql, CancellationToken ct, params object?[] args)
    {
        await using var command = Command(connection, sql, args);
        return Convert.ToInt64(await command.ExecuteScalarAsync(ct));
    }
    private static async Task Execute(NpgsqlConnection connection, string sql, CancellationToken ct, params object?[] args)
    {
        await using var command = Command(connection, sql, args);
        await command.ExecuteNonQueryAsync(ct);
    }
    private static void Require(bool valid, string message) { if (!valid) throw new ArgumentException(message); }
    private static void Text(string? value, string field, int max = 200) => Require(!string.IsNullOrWhiteSpace(value) && value.Length <= max, $"{field} is required (maximum {max} characters).");
    private static string? OptionalText(string? value, string field, int max)
    {
        if (value is null) return null;
        Require(value.Length <= max, $"{field} must be at most {max} characters.");
        return value.Trim();
    }
    private static string PersonDocumentType(string value)
    {
        var normalized = value.Trim().ToUpperInvariant();
        Require(normalized is "AADHAAR" or "BANK" or "PAN", "Document type must be Aadhaar, Bank or PAN.");
        return normalized;
    }
    private static string PersonQuery(string predicate, bool includeSensitive) => includeSensitive ? $"""
        SELECT p.person_id id,p.person_name name,p.role type,p.start_date startDate,
            p.aadhaar_number aadhaarNumber,p.bank_account_number bankAccountNumber,p.bank_ifsc_code bankIfscCode,p.pan_card_number panCardNumber,
            MAX(d.document_id) FILTER (WHERE d.document_type='AADHAAR') aadhaarDocumentId,
            MAX(d.document_id) FILTER (WHERE d.document_type='BANK') bankDocumentId,
            MAX(d.document_id) FILTER (WHERE d.document_type='PAN') panCardDocumentId
        FROM persons p LEFT JOIN person_documents d ON d.person_id=p.person_id
        WHERE {predicate}
        GROUP BY p.person_id,p.person_name,p.role,p.start_date,p.aadhaar_number,p.bank_account_number,p.bank_ifsc_code,p.pan_card_number
        """ : $"""
        SELECT p.person_id id,p.person_name name,p.role type,p.start_date startDate
        FROM persons p
        WHERE {predicate}
        """;
    private static void Quantity(decimal value) => Require(value > 0 && value <= 99999999999.999m && decimal.Round(value, 3) == value, "Quantity must be positive with at most three decimal places.");
    private static void Shift(string? shift) => Require(shift is "MORNING" or "NIGHT", "Select Morning or Evening/Night shift.");
    private static IReadOnlyList<WorkLocation> WorkLocations(DprRow row) => row.Locations ??
        (row.LocationId is long id ? new[] { new WorkLocation(id,row.EndLocationId) } : Array.Empty<WorkLocation>());
    private static void Measurement(decimal value) => Require(value >= 0 && value <= 99999999999.999m && decimal.Round(value,3)==value, "Readings and allocations must be nonnegative with at most three decimal places.");
    private static void DieselLitres(decimal? value) => Require(value is null || (value.Value >= 0 && value.Value <= 99999999999.999m && decimal.Round(value.Value, 3) == value.Value), "Diesel litres must be blank or nonnegative with at most three decimal places.");
    private static decimal? ConsistentDiesel(IEnumerable<decimal?> values, string field)
    {
        var specified = values.Where(value => value.HasValue).Select(value => value!.Value).Distinct().ToArray();
        Require(specified.Length <= 1, $"{field} must be the same on repeated entries for one vehicle.");
        return specified.Length == 0 ? null : specified[0];
    }
    private static async Task User(NpgsqlConnection c, long id, CancellationToken ct) => Require(await Id(c, "SELECT count(*) FROM users WHERE user_id=$1 AND active", ct, id) == 1, "Select an active recorder.");

    public async Task<Masters> Masters(CancellationToken ct)
    {
        await using var c = await source.OpenConnectionAsync(ct);
        return new(
            await Query<Lookup>(c, "SELECT company_id id, company_name name, company_type type, start_date startDate FROM companies WHERE active ORDER BY company_name", ct),
            await Query<Lookup>(c, "SELECT m.machine_id id, m.machine_name_or_number name, m.measurement_type type, m.company_id companyId, m.start_date startDate, c.company_name companyName, c.company_type companyType, m.monthly_rental_amount monthlyRentalAmount FROM machines m JOIN companies c USING(company_id) WHERE m.active AND c.active ORDER BY m.machine_name_or_number", ct),
            await Query<Lookup>(c, "SELECT project_id id, project_name name, start_date startDate FROM projects WHERE active ORDER BY project_name", ct),
            await Query<Lookup>(c, "SELECT location_id id, location_name name, project_id projectId FROM locations ORDER BY location_name", ct),
            await Query<Lookup>(c, "SELECT user_id id, username name FROM users WHERE active ORDER BY username", ct),
            await Query<Lookup>(c, "SELECT person_id id, person_name name, role type FROM persons WHERE active ORDER BY person_name", ct),
            await Query<Lookup>(c, "SELECT vendor_id id, vendor_name name FROM vendors WHERE active ORDER BY vendor_name", ct));
    }

    public async Task<Lookup> CreateMaster(string kind, MasterRequest r, CancellationToken ct)
    {
        Text(r.Name, "Name");
        await using var c = await source.OpenConnectionAsync(ct);
        long id;
        switch (kind)
        {
            case "companies":
                Require(r.Type is "OWN" or "EXTERNAL" or "VENDOR", "Company ownership must be Own, Other company, or Vendor.");
                id = await Id(c, "INSERT INTO companies(company_name,company_type,start_date) VALUES($1,$2,$3) RETURNING company_id", ct, r.Name.Trim(), r.Type, r.StartDate);
                break;
            case "machines":
                Require(r.Type is "HOURS" or "KM", "Measurement must be HOURS or KM.");
                var company = await Query<Lookup>(c, "SELECT company_id id,company_name name,company_type type FROM companies WHERE company_id=$1 AND active", ct, r.CompanyId);
                Require(company.Count == 1, "Select an active owning company.");
                var monthlyRental = RentalAmount(r.MonthlyRentalAmount, company[0].Type);
                id = await Id(c, "INSERT INTO machines(machine_name_or_number,measurement_type,company_id,start_date,monthly_rental_amount) VALUES($1,$2,$3,$4,$5) RETURNING machine_id", ct, r.Name.Trim(), r.Type, r.CompanyId, r.StartDate, monthlyRental);
                break;
            case "projects":
                id = await Id(c, "INSERT INTO projects(project_name,start_date) VALUES($1,$2) RETURNING project_id", ct, r.Name.Trim(), r.StartDate);
                break;
            case "locations":
                Require(!r.Name.Contains('+') || System.Text.RegularExpressions.Regex.IsMatch(r.Name.Trim(), @"\A[0-9]+\+[0-9]{3}\z"), "Use chainage such as 39+700, or a named location such as 36 BA.");
                Require(await Id(c, "SELECT count(*) FROM projects WHERE project_id=$1 AND active", ct, r.ProjectId) == 1, "Select an active project.");
                id = await Id(c, "INSERT INTO locations(location_name,chainage_or_reference,project_id) VALUES($1,$1,$2) RETURNING location_id", ct, r.Name.Trim(), r.ProjectId);
                break;
            case "recorders":
                Text(r.Name, "Recorder name", 100);
                // Recording identity only: deliberately no usable login credential.
                id = await Id(c, "INSERT INTO users(username,password_hash,role) VALUES($1,'!LOGIN_DISABLED','OPERATOR') RETURNING user_id", ct, r.Name.Trim());
                break;
            case "persons":
                Text(r.Type, "Staff role", 100);
                var aadhaarNumber = OptionalText(r.AadhaarNumber, "Aadhaar number", 50);
                var bankAccountNumber = OptionalText(r.BankAccountNumber, "Bank account number", 50);
                var bankIfscCode = OptionalText(r.BankIfscCode, "IFSC code", 20);
                var panCardNumber = OptionalText(r.PanCardNumber, "PAN card number", 50);
                id = await Id(c, "INSERT INTO persons(person_name,role,start_date,aadhaar_number,bank_account_number,bank_ifsc_code,pan_card_number) VALUES($1,$2,$3,NULLIF(BTRIM($4),''),NULLIF(BTRIM($5),''),NULLIF(BTRIM($6),''),NULLIF(BTRIM($7),'')) RETURNING person_id", ct, r.Name.Trim(), r.Type!.Trim(), r.StartDate, aadhaarNumber, bankAccountNumber, bankIfscCode, panCardNumber);
                break;
            case "vendors":
                id = await Id(c, "INSERT INTO vendors(vendor_name) VALUES($1) RETURNING vendor_id", ct, r.Name.Trim());
                break;
            default: throw new ArgumentException("Unknown master record type.");
        }
        if (kind == "machines")
        {
            var machine = await Query<Lookup>(c, "SELECT m.machine_id id,m.machine_name_or_number name,m.measurement_type type,m.company_id companyId,m.start_date startDate,c.company_name companyName,c.company_type companyType,m.monthly_rental_amount monthlyRentalAmount FROM machines m JOIN companies c USING(company_id) WHERE m.machine_id=$1", ct, id);
            if (machine.Count == 1) return machine[0];
        }
        return new(id, r.Name.Trim(), r.Type, r.CompanyId, r.ProjectId, r.StartDate);
    }

    public async Task<IReadOnlyList<Lookup>> ActiveCompanies(CancellationToken ct)
    {
        await using var c=await source.OpenConnectionAsync(ct);
        return await Query<Lookup>(c,"SELECT company_id id,company_name name,company_type type,start_date startDate FROM companies WHERE active ORDER BY company_name",ct);
    }

    public async Task<IReadOnlyList<Lookup>> ActiveMachines(CancellationToken ct)
    {
        await using var c=await source.OpenConnectionAsync(ct);
        return await Query<Lookup>(c,"SELECT m.machine_id id,m.machine_name_or_number name,m.measurement_type type,m.company_id companyId,m.start_date startDate,c.company_name companyName,c.company_type companyType,m.monthly_rental_amount monthlyRentalAmount FROM machines m JOIN companies c USING(company_id) WHERE m.active AND c.active ORDER BY m.machine_name_or_number",ct);
    }
    public async Task<IReadOnlyList<PersonLookup>> ActivePersons(bool includeSensitiveStaff, CancellationToken ct)
    {
        await using var c=await source.OpenConnectionAsync(ct);
        return await Query<PersonLookup>(c,PersonQuery("p.active", includeSensitiveStaff) + " ORDER BY p.person_name",ct);
    }
    public async Task<IReadOnlyList<Lookup>> ActiveProjects(CancellationToken ct)
    {
        await using var c=await source.OpenConnectionAsync(ct);
        return await Query<Lookup>(c,"SELECT project_id id,project_name name,start_date startDate FROM projects WHERE active ORDER BY project_name",ct);
    }
    public async Task<IReadOnlyList<Lookup>> ActiveLocations(CancellationToken ct)
    {
        await using var c=await source.OpenConnectionAsync(ct);
        return await Query<Lookup>(c,"SELECT l.location_id id,l.location_name name,l.project_id projectId FROM locations l JOIN projects p ON p.project_id=l.project_id WHERE l.active AND p.active ORDER BY l.location_name",ct);
    }

    public async Task<Lookup?> UpdateCompany(long companyId, MasterRequest r, CancellationToken ct)
    {
        Text(r.Name, "Company name");
        Require(r.Type is "OWN" or "EXTERNAL" or "VENDOR", "Company ownership must be Own, Other company, or Vendor.");
        await using var c = await source.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var changed = await Id(c,"UPDATE companies SET company_name=$2,company_type=$3,start_date=COALESCE($4,start_date) WHERE company_id=$1 RETURNING company_id",ct,companyId,r.Name.Trim(),r.Type,r.StartDate);
        if (changed == 0) { await tx.RollbackAsync(ct); return null; }
        await tx.CommitAsync(ct);
        return new(changed,r.Name.Trim(),r.Type,null,null,r.StartDate);
    }

    public async Task<bool> DeactivateCompany(long companyId, CancellationToken ct)
    {
        await using var c = await source.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var changed = await Id(c,"UPDATE companies SET active=false WHERE company_id=$1 AND active RETURNING company_id",ct,companyId);
        if (changed == 0) { await tx.RollbackAsync(ct); return false; }
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<Lookup?> UpdateMachine(long machineId, MasterRequest r, CancellationToken ct)
    {
        Text(r.Name, "Vehicle name");
        Require(r.Type is "HOURS" or "KM", "Measurement must be Hours or Kilometres.");
        await using var c=await source.OpenConnectionAsync(ct);
        await using var tx=await c.BeginTransactionAsync(ct);
        var company = await Query<Lookup>(c, "SELECT company_id id,company_name name,company_type type FROM companies WHERE company_id=$1 AND active", ct, r.CompanyId);
        Require(company.Count == 1, "Select an active owning company.");
        var monthlyRental = RentalAmount(r.MonthlyRentalAmount, company[0].Type);
        var changed=await Id(c,"UPDATE machines SET machine_name_or_number=$2,measurement_type=$3,company_id=$4,start_date=COALESCE($5,start_date),monthly_rental_amount=$6 WHERE machine_id=$1 RETURNING machine_id",ct,machineId,r.Name.Trim(),r.Type,r.CompanyId,r.StartDate,monthlyRental);
        if(changed==0){await tx.RollbackAsync(ct);return null;}
        await tx.CommitAsync(ct);
        return new(changed,r.Name.Trim(),r.Type,r.CompanyId,null,r.StartDate,company[0].Name,company[0].Type,monthlyRental);
    }

    public async Task<bool> DeactivateMachine(long machineId, CancellationToken ct)
    {
        await using var c=await source.OpenConnectionAsync(ct);
        await using var tx=await c.BeginTransactionAsync(ct);
        var changed=await Id(c,"UPDATE machines SET active=false WHERE machine_id=$1 AND active RETURNING machine_id",ct,machineId);
        if(changed==0){await tx.RollbackAsync(ct);return false;}
        await tx.CommitAsync(ct);return true;
    }

    public async Task<Lookup?> UpdatePerson(long personId, MasterRequest r, CancellationToken ct)
    {
        Text(r.Name,"Staff name"); Text(r.Type,"Staff role",100);
        var aadhaarNumber = OptionalText(r.AadhaarNumber, "Aadhaar number", 50);
        var bankAccountNumber = OptionalText(r.BankAccountNumber, "Bank account number", 50);
        var bankIfscCode = OptionalText(r.BankIfscCode, "IFSC code", 20);
        var panCardNumber = OptionalText(r.PanCardNumber, "PAN card number", 50);
        await using var c=await source.OpenConnectionAsync(ct); await using var tx=await c.BeginTransactionAsync(ct);
        var changed=await Id(c,"UPDATE persons SET person_name=$2,role=$3,start_date=$4,aadhaar_number=CASE WHEN $5::text IS NULL THEN aadhaar_number ELSE NULLIF(BTRIM($5),'') END,bank_account_number=CASE WHEN $6::text IS NULL THEN bank_account_number ELSE NULLIF(BTRIM($6),'') END,bank_ifsc_code=CASE WHEN $7::text IS NULL THEN bank_ifsc_code ELSE NULLIF(BTRIM($7),'') END,pan_card_number=CASE WHEN $8::text IS NULL THEN pan_card_number ELSE NULLIF(BTRIM($8),'') END WHERE person_id=$1 RETURNING person_id",ct,personId,r.Name.Trim(),r.Type!.Trim(),r.StartDate,aadhaarNumber,bankAccountNumber,bankIfscCode,panCardNumber);
        if(changed==0){await tx.RollbackAsync(ct);return null;} await tx.CommitAsync(ct); return new(changed,r.Name.Trim(),r.Type,null,null,r.StartDate);
    }
    public async Task<Lookup?> UpdateProject(long projectId, MasterRequest r, CancellationToken ct)
    {
        Text(r.Name,"Project name"); await using var c=await source.OpenConnectionAsync(ct); await using var tx=await c.BeginTransactionAsync(ct);
        var changed=await Id(c,"UPDATE projects SET project_name=$2,start_date=COALESCE($3,start_date) WHERE project_id=$1 RETURNING project_id",ct,projectId,r.Name.Trim(),r.StartDate);
        if(changed==0){await tx.RollbackAsync(ct);return null;} await tx.CommitAsync(ct); return new(changed,r.Name.Trim(),null,null,changed,r.StartDate);
    }
    public async Task<Lookup?> UpdateLocation(long locationId, MasterRequest r, CancellationToken ct)
    {
        Text(r.Name,"Location name"); await using var c=await source.OpenConnectionAsync(ct);
        Require(await Id(c,"SELECT count(*) FROM projects WHERE project_id=$1 AND active",ct,r.ProjectId)==1,"Select an active project.");
        await using var tx=await c.BeginTransactionAsync(ct);
        var changed=await Id(c,"UPDATE locations SET location_name=$2,chainage_or_reference=$2,project_id=$3 WHERE location_id=$1 RETURNING location_id",ct,locationId,r.Name.Trim(),r.ProjectId);
        if(changed==0){await tx.RollbackAsync(ct);return null;} await tx.CommitAsync(ct); return new(changed,r.Name.Trim(),null,null,r.ProjectId);
    }
    private async Task<bool> DeactivateMaster(string table,string key,long id,CancellationToken ct)
    {
        Require(table is "persons" or "projects" or "locations","Invalid master table.");
        await using var c=await source.OpenConnectionAsync(ct); await using var tx=await c.BeginTransactionAsync(ct);
        var changed=await Id(c,$"UPDATE {table} SET active=false WHERE {key}=$1 AND active RETURNING {key}",ct,id);
        if(changed==0){await tx.RollbackAsync(ct);return false;} await tx.CommitAsync(ct);return true;
    }
    public Task<bool> DeactivatePerson(long id,CancellationToken ct)=>DeactivateMaster("persons","person_id",id,ct);
    public Task<bool> DeactivateProject(long id,CancellationToken ct)=>DeactivateMaster("projects","project_id",id,ct);
    public Task<bool> DeactivateLocation(long id,CancellationToken ct)=>DeactivateMaster("locations","location_id",id,ct);

    private static decimal? RentalAmount(decimal? value, string? companyType)
    {
        Require(value is null || value >= 0 && decimal.Round(value.Value, 2) == value.Value, "Monthly rental amount must be non-negative with at most two decimal places.");
        if (companyType == "VENDOR")
        {
            Require(value.HasValue, "Monthly rental amount is required for vendor-hired vehicles.");
            return value;
        }
        return null;
    }

    public async Task<DprResponse?> GetDpr(long projectId, DateOnly date, CancellationToken ct)
    {
        await using var c = await source.OpenConnectionAsync(ct);
        return await ReadDpr(c, projectId, date, ct);
    }
    private static async Task<DprResponse?> ReadDpr(NpgsqlConnection c, long projectId, DateOnly date, CancellationToken ct)
    {
        var headers = await Query<DprResponse>(c, "SELECT report_id id, report_date reportDate, project_id projectId, prepared_by preparedBy, status, remarks, '[]'::json rows FROM daily_reports WHERE project_id=$1 AND report_date=$2", ct, projectId, date);
        if (headers.Count == 0) return null;
        var header = headers[0];
        var rows = await Query<DprRow>(c, """
            SELECT s.machine_id machineId,s.shift,s.working_day workingDay,s.total_trips totalTrips,s.issue,
                s.issue_description issueDescription,s.other_remarks otherRemarks,COALESCE(s.person_id,s.engineer_id,s.supervisor_id) personId,s.engineer_id engineerId,s.supervisor_id supervisorId,
                e.company_id companyId,e.location_id locationId,e.end_location_id endLocationId,e.work_description workDescription,e.starting_reading startingReading,e.closing_reading closingReading,e.work_status workStatus,
                vd.morning_litres dieselMorningLitres,vd.night_litres dieselNightLitres,vd.total_litres dieselTotalLitres,
                COALESCE((SELECT json_agg(json_build_object('locationId',wl.location_id,'endLocationId',wl.end_location_id,
                    'locationText',COALESCE(wl.location_text,(SELECT location_name FROM locations WHERE location_id=wl.location_id)),
                    'endLocationText',COALESCE(wl.end_location_text,(SELECT location_name FROM locations WHERE location_id=wl.end_location_id)),
                    'side',wl.side,'shift',wl.shift) ORDER BY wl.work_location_id) FROM work_entry_locations wl WHERE wl.entry_id=e.entry_id),'[]'::json) locations,
                COALESCE((SELECT json_agg(json_build_object('companyId',a.company_id,'quantity',a.quantity,'trips',a.trips,'shift',a.shift,'remarks',a.remarks) ORDER BY a.allocation_id) FROM work_entry_allocations a WHERE a.entry_id=e.entry_id),'[]'::json) allocations
            FROM machine_daily_summaries d JOIN machine_shift_summaries s USING(daily_summary_id)
            JOIN company_work_entries e USING(summary_id)
            LEFT JOIN vehicle_daily_diesel vd ON vd.report_id=d.report_id AND vd.machine_id=d.machine_id
            WHERE d.report_id=$1 ORDER BY s.machine_id,s.shift,e.entry_id
            """, ct, header.Id);
        var images = await Query<DprImageResponse>(c,"SELECT image_id id,file_name fileName,content_type contentType,file_size fileSize,created_at createdAt FROM daily_report_images WHERE report_id=$1 ORDER BY created_at,image_id",ct,header.Id);
        return header with { Rows = rows, Images = images };
    }

    public async Task<DprResponse> SaveDpr(SaveDprRequest r, CancellationToken ct)
    {
        Require(r.ReportDate != default, "Report date is required.");
        Require(r.Rows is { Count: > 0 and <= 1000 }, "Add between 1 and 1000 work entries.");
        Require(r.Rows.All(row => row is not null), "Work entries cannot be null.");
        foreach (var row in r.Rows)
        {
            Require(row.Shift is "MORNING" or "NIGHT" or "DAILY", "Select Morning, Evening/Night or Whole day.");
            Require(row.WorkingDay is null or 0m or 0.5m or 1m || (row.Shift=="DAILY" && row.WorkingDay is 1.5m or 2m), "Working days must be 0, 0.5 or 1 per shift (up to 2 for whole day), or blank if unknown.");
            Require(row.TotalTrips is null or >= 0, "Trips cannot be negative.");
            DieselLitres(row.DieselMorningLitres); DieselLitres(row.DieselNightLitres);
            Require(row.WorkStatus is "WORKING" or "BREAKDOWN" or "NO_WORK", "Select Working, Breakdown or No work.");
            Require(row.StartingReading.HasValue == row.ClosingReading.HasValue, "Provide both readings, or leave both blank for breakdown/no work.");
            if(row.StartingReading is decimal start && row.ClosingReading is decimal close)
            {
                Measurement(start); Measurement(close);
                Require(close >= start, "Closing reading cannot be less than starting reading.");
            }
            var locations=WorkLocations(row);
            var allocations=row.Allocations ?? Array.Empty<WorkAllocation>();
            Require(locations.Count<=100 && locations.All(x=>x is not null), "Provide at most 100 valid work locations per entry.");
            Require(allocations.Count<=100 && allocations.All(x=>x is not null), "Provide at most 100 valid company allocations per entry.");
            Require(row.EndLocationId is null || row.LocationId is not null, "An ending location requires a starting location.");
            if (row.WorkStatus=="WORKING")
            {
                Require(row.StartingReading.HasValue, "Working entries require starting and closing readings.");
                Require(locations.Count>0, "Add at least one work location.");
                Text(row.WorkDescription, "Work description", 4000);
            }
            else
            {
                Require(row.StartingReading is null || row.StartingReading==row.ClosingReading, "Breakdown/no-work entries cannot record worked hours/km.");
                Require(row.TotalTrips is null or 0, "Breakdown/no-work entries cannot have trips.");
                if (row.WorkStatus == "NO_WORK")
                    Require(row.WorkingDay is null or 0m, "No-work entries cannot have working days.");
                Require(allocations.Count==0, "Breakdown/no-work entries cannot have company work allocations.");
                Text(row.IssueDescription ?? row.OtherRemarks, "Breakdown/no-work reason",4000);
            }
            foreach(var location in locations)
            {
                Require(location.Side is null or "LHS" or "RHS" or "BOTH", "Road side must be LHS, RHS, Both, or unspecified.");
                if(location.Shift is not null) { Shift(location.Shift); Require(row.Shift=="DAILY" || location.Shift==row.Shift,"Location shift must match the entry shift."); }
                Require(location.LocationId is not null || !string.IsNullOrWhiteSpace(location.LocationText), "Enter a location or section starting point.");
                Require(location.EndLocationId is null || location.EndLocationId != location.LocationId || !string.Equals(location.LocationText?.Trim(), location.EndLocationText?.Trim(), StringComparison.OrdinalIgnoreCase), "Choose different location endpoints or leave the ending location blank.");
                Require(location.LocationText is null || location.LocationText.Trim().Length <= 200, "Location text must be at most 200 characters.");
                Require(location.EndLocationText is null || location.EndLocationText.Trim().Length <= 200, "Ending location text must be at most 200 characters.");
            }
            foreach(var allocation in allocations)
            {
                Measurement(allocation.Quantity);
                Require(allocation.Trips is null or >= 0,"Allocated trips cannot be negative.");
                if(allocation.Shift is not null) { Shift(allocation.Shift); Require(row.Shift=="DAILY" || allocation.Shift==row.Shift,"Allocation shift must match the entry shift."); }
            }
            Require(allocations.Sum(a=>a.Quantity) <= (row.ClosingReading-row.StartingReading ?? 0),"Company allocations cannot exceed total worked hours/km. Partial allocation is allowed.");
            Require(row.TotalTrips is null || allocations.Sum(a=>a.Trips ?? 0)<=row.TotalTrips,"Allocated trips cannot exceed total trips.");
            if (row.Issue) Text(row.IssueDescription, "Issue description", 4000);
        }
        // A shift may have several work locations/companies, but its summary must agree.
        foreach (var group in r.Rows.GroupBy(x => (x.MachineId, x.Shift)))
            Require(group.Select(x => (x.WorkingDay,x.TotalTrips,x.Issue,x.IssueDescription,x.OtherRemarks,x.EngineerId,x.SupervisorId)).Distinct().Count() == 1, "Repeated work entries for a vehicle shift must have matching shift details.");
        foreach(var machine in r.Rows.GroupBy(x=>x.MachineId))
            Require(!machine.Any(x=>x.Shift=="DAILY") || machine.Count()==1,"Use either one whole-day entry or separate shift entries for a vehicle, not both.");
        var dprDiesel = r.Rows.GroupBy(x => x.MachineId).ToDictionary(
            group => group.Key,
            group => (Morning: ConsistentDiesel(group.Select(x => x.DieselMorningLitres), "Morning diesel"),
                      Night: ConsistentDiesel(group.Select(x => x.DieselNightLitres), "Evening/Night diesel")));
        await using var c = await source.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        // Serializes create/replace for the same project and day, including initial insert.
        await Execute(c, "SELECT pg_advisory_xact_lock(hashtextextended($1,0))", ct, $"dpr:{r.ProjectId}:{r.ReportDate:yyyy-MM-dd}");
        await User(c, r.PreparedBy, ct);
        Require(await Id(c, "SELECT count(*) FROM projects WHERE project_id=$1 AND active", ct, r.ProjectId) == 1, "Select an active project.");
        var existing = await Query<DprResponse>(c, "SELECT report_id id, report_date reportDate, project_id projectId, prepared_by preparedBy,status,remarks,'[]'::json rows FROM daily_reports WHERE project_id=$1 AND report_date=$2 FOR UPDATE", ct, r.ProjectId,r.ReportDate);
        if (existing.Count > 0 && existing[0].Status != "DRAFT") throw new InvalidOperationException("Only draft DPRs can be changed.");
        var reportId = existing.Count == 0
            ? await Id(c,"INSERT INTO daily_reports(report_date,project_id,prepared_by,remarks) VALUES($1,$2,$3,$4) RETURNING report_id",ct,r.ReportDate,r.ProjectId,r.PreparedBy,r.Remarks)
            : existing[0].Id;
        // DPR-linked diesel is replaced atomically with the draft. Manual Diesel-tab issues are preserved.
        await Execute(c,"SELECT pg_advisory_xact_lock(752401)",ct);
        await Execute(c,"DELETE FROM diesel_issues WHERE dpr_report_id=$1",ct,reportId);
        await Execute(c,"DELETE FROM vehicle_daily_diesel WHERE report_id=$1",ct,reportId);
        var requestedDprDiesel = dprDiesel.Values.Sum(value => (value.Morning ?? 0) + (value.Night ?? 0));
        await using (var stock = Command(c,"SELECT current_stock_litres FROM diesel_balance"))
            Require(Convert.ToDecimal(await stock.ExecuteScalarAsync(ct)) >= requestedDprDiesel, "Insufficient diesel stock for this DPR. Record a delivery first or reduce the vehicle fuel entries.");
        // Keep non-DPR diesel history when replacing work rows; work and fuel are independently shifted.
        await Execute(c,"UPDATE diesel_issues SET summary_id=NULL WHERE summary_id IN (SELECT s.summary_id FROM machine_shift_summaries s JOIN machine_daily_summaries d USING(daily_summary_id) WHERE d.report_id=$1)",ct,reportId);
        await Execute(c,"DELETE FROM machine_daily_summaries WHERE report_id=$1",ct,reportId);
        foreach (var machine in r.Rows.GroupBy(x=>x.MachineId).OrderBy(x=>x.Key))
        {
            await Execute(c,"SELECT pg_advisory_xact_lock(hashtextextended($1,0))",ct,$"vehicle-day:{machine.Key}:{r.ReportDate:yyyy-MM-dd}");
            Require(await Id(c,"SELECT count(*) FROM machine_shift_summaries s JOIN machine_daily_summaries d USING(daily_summary_id) WHERE s.machine_id=$1 AND s.report_date=$2 AND d.report_id<>$3 AND (s.shift='DAILY' OR $4)",ct,machine.Key,r.ReportDate,reportId,machine.Any(x=>x.Shift=="DAILY"))==0,"A whole-day entry cannot overlap another project's entry for this vehicle and date.");
            var owner = await Id(c,"SELECT m.company_id FROM machines m JOIN companies c USING(company_id) WHERE m.machine_id=$1 AND m.active AND c.active",ct,machine.Key);
            Require(owner > 0,"Select an active vehicle with an owning company.");
            if (dprDiesel.TryGetValue(machine.Key, out var fuel) && (fuel.Morning.HasValue || fuel.Night.HasValue))
            {
                await Execute(c,"INSERT INTO vehicle_daily_diesel(report_id,machine_id,report_date,morning_litres,night_litres) VALUES($1,$2,$3,$4,$5)",ct,reportId,machine.Key,r.ReportDate,fuel.Morning,fuel.Night);
                if (fuel.Morning is > 0)
                    await Execute(c,"INSERT INTO diesel_issues(issue_date,machine_id,company_id,shift,source,dpr_report_id,quantity_litres,issued_by,remarks) VALUES($1,$2,$3,'MORNING','DPR',$4,$5,$6,'Daily DPR vehicle fuel')",ct,r.ReportDate,machine.Key,owner,reportId,fuel.Morning,r.PreparedBy);
                if (fuel.Night is > 0)
                    await Execute(c,"INSERT INTO diesel_issues(issue_date,machine_id,company_id,shift,source,dpr_report_id,quantity_litres,issued_by,remarks) VALUES($1,$2,$3,'NIGHT','DPR',$4,$5,$6,'Daily DPR vehicle fuel')",ct,r.ReportDate,machine.Key,owner,reportId,fuel.Night,r.PreparedBy);
            }
            var day = await Id(c,"INSERT INTO machine_daily_summaries(report_id,machine_id,company_id,report_date,derived_total_working_day) VALUES($1,$2,$3,$4,$5) RETURNING daily_summary_id",ct,reportId,machine.Key,owner,r.ReportDate,machine.Any(x=>x.WorkingDay is null)?null:machine.GroupBy(x=>x.Shift).Sum(g=>g.First().WorkingDay));
            foreach (var shift in machine.GroupBy(x=>x.Shift))
            {
                var s=shift.First();
                foreach (var person in new[]{s.EngineerId,s.SupervisorId}.Where(x=>x.HasValue))
                    Require(await Id(c,"SELECT count(*) FROM persons WHERE person_id=$1 AND active",ct,person)==1,"Select an active engineer/supervisor.");
                if (s.PersonId is long personId)
                    Require(await Id(c,"SELECT count(*) FROM persons WHERE person_id=$1 AND active",ct,personId)==1,"Select an active staff person.");
                var summary = await Id(c,"""
                    INSERT INTO machine_shift_summaries(daily_summary_id,machine_id,report_date,shift,working_day,total_trips,issue,issue_description,other_remarks,person_id,engineer_id,supervisor_id)
                    VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12) RETURNING summary_id
                    """,ct,day,machine.Key,r.ReportDate,s.Shift,s.WorkingDay,s.TotalTrips,s.Issue,s.Issue?s.IssueDescription:null,s.OtherRemarks ?? (s.WorkStatus!="WORKING"?s.IssueDescription:null),s.PersonId,s.EngineerId,s.SupervisorId);
                foreach(var work in shift)
                {
                    var locations=WorkLocations(work);
                    foreach(var location in locations)
                    {
                        if (location.LocationId is long locationId)
                            Require(await Id(c,"SELECT count(*) FROM locations WHERE location_id=$1 AND project_id=$2",ct,locationId,r.ProjectId)==1,"Location must belong to the report project.");
                        if(location.EndLocationId is long endLocationId)
                            Require(await Id(c,"SELECT count(*) FROM locations WHERE location_id=$1 AND project_id=$2",ct,endLocationId,r.ProjectId)==1,"Ending location must belong to the report project.");
                    }
                    if(work.CompanyId is not null)
                        Require(await Id(c,"SELECT count(*) FROM companies WHERE company_id=$1 AND active",ct,work.CompanyId)==1,"Select an active work company.");
                    var first=locations.FirstOrDefault();
                    var entry=await Id(c,"INSERT INTO company_work_entries(summary_id,company_id,location_id,work_description,starting_reading,closing_reading,end_location_id,work_status) VALUES($1,$2,$3,$4,$5,$6,$7,$8) RETURNING entry_id",ct,summary,work.CompanyId,first?.LocationId,work.WorkDescription?.Trim(),work.StartingReading,work.ClosingReading,first?.EndLocationId,work.WorkStatus);
                    foreach(var location in locations)
                        await Execute(c,"INSERT INTO work_entry_locations(entry_id,location_id,end_location_id,location_text,end_location_text,side,shift) VALUES($1,$2,$3,$4,$5,$6,$7)",ct,entry,location.LocationId,location.EndLocationId,location.LocationText?.Trim(),location.EndLocationText?.Trim(),location.Side,location.Shift);
                    foreach(var allocation in work.Allocations ?? Array.Empty<WorkAllocation>())
                    {
                        Require(await Id(c,"SELECT count(*) FROM companies WHERE company_id=$1 AND active",ct,allocation.CompanyId)==1,"Select an active allocation company.");
                        await Execute(c,"INSERT INTO work_entry_allocations(entry_id,company_id,quantity,trips,shift,remarks) VALUES($1,$2,$3,$4,$5,$6)",ct,entry,allocation.CompanyId,allocation.Quantity,allocation.Trips,allocation.Shift,allocation.Remarks);
                    }
                }
            }
        }
        await Execute(c,"UPDATE daily_reports SET remarks=$2,prepared_by=$3,updated_at=NOW() WHERE report_id=$1",ct,reportId,r.Remarks,r.PreparedBy);
        var result = (await ReadDpr(c,r.ProjectId,r.ReportDate,ct))!;
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<DieselDayResponse> DieselDay(DateOnly date, CancellationToken ct)
    {
        await using var c = await source.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var issues = await Query<DieselResponse>(c,"""
            SELECT d.issue_id id,d.issue_date issueDate,d.machine_id machineId,m.machine_name_or_number machineName,
                c.company_name companyName,c.company_type companyType,d.shift,d.quantity_litres quantityLitres,d.issued_by issuedBy,d.remarks
            FROM diesel_issues d JOIN machines m USING(machine_id) JOIN companies c ON c.company_id=d.company_id
            WHERE d.issue_date=$1 ORDER BY d.issue_id
            """,ct,date);
        await using var command=Command(c,"SELECT COALESCE((SELECT total_litres FROM diesel_daily_totals WHERE issue_date=$1),0)",date);
        var total = Convert.ToDecimal(await command.ExecuteScalarAsync(ct));
        await using var openingCommand=Command(c,"SELECT COALESCE((SELECT SUM(quantity_litres) FROM diesel_inventory WHERE transaction_date <= $1),0) - COALESCE((SELECT SUM(quantity_litres) FROM diesel_issues WHERE issue_date < $1),0)",date);
        var opening = Convert.ToDecimal(await openingCommand.ExecuteScalarAsync(ct));
        await tx.CommitAsync(ct);
        return new(date,total,issues.Where(x=>x.Shift=="MORNING").Sum(x=>x.QuantityLitres),issues.Where(x=>x.Shift=="NIGHT").Sum(x=>x.QuantityLitres),issues.Where(x=>x.Shift==null).Sum(x=>x.QuantityLitres),issues,opening,opening-total);
    }

    public async Task<DieselRangeResponse> DieselRange(DateOnly fromDate, DateOnly toDate, CancellationToken ct)
    {
        Require(fromDate != default && toDate != default, "Select both diesel dates.");
        Require(toDate >= fromDate, "To date cannot be before From date.");
        Require(toDate.DayNumber - fromDate.DayNumber <= 366, "Diesel range cannot exceed 367 days.");
        await using var c = await source.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var days = await Query<DieselRangeDay>(c, """
            SELECT dates.issue_date::date issueDate,
                COALESCE((SELECT SUM(quantity_litres) FROM diesel_inventory WHERE transaction_date <= dates.issue_date),0)
                    - COALESCE((SELECT SUM(quantity_litres) FROM diesel_issues WHERE issue_date < dates.issue_date),0) openingStockLitres,
                COALESCE(SUM(d.quantity_litres) FILTER (WHERE d.shift='MORNING'),0) morningLitres,
                COALESCE(SUM(d.quantity_litres) FILTER (WHERE d.shift='NIGHT'),0) nightLitres,
                COALESCE(SUM(d.quantity_litres) FILTER (WHERE d.shift IS NULL),0) unknownLitres,
                COALESCE(SUM(d.quantity_litres),0) usedDieselLitres,
                COALESCE((SELECT SUM(quantity_litres) FROM diesel_inventory WHERE transaction_date <= dates.issue_date),0)
                    - COALESCE((SELECT SUM(quantity_litres) FROM diesel_issues WHERE issue_date <= dates.issue_date),0) availableStockLitres
            FROM generate_series($1::date,$2::date,interval '1 day') dates(issue_date)
            LEFT JOIN diesel_issues d ON d.issue_date=dates.issue_date
            GROUP BY dates.issue_date
            ORDER BY dates.issue_date
            """, ct, fromDate, toDate);
        await using var openingCommand = Command(c, "SELECT COALESCE((SELECT SUM(quantity_litres) FROM diesel_inventory WHERE transaction_date <= $1),0) - COALESCE((SELECT SUM(quantity_litres) FROM diesel_issues WHERE issue_date < $1),0)", fromDate);
        var opening = Convert.ToDecimal(await openingCommand.ExecuteScalarAsync(ct));
        await tx.CommitAsync(ct);
        var morning = days.Sum(day => day.MorningLitres);
        var night = days.Sum(day => day.NightLitres);
        var unknown = days.Sum(day => day.UnknownLitres);
        var used = days.Sum(day => day.UsedDieselLitres);
        return new(fromDate, toDate, opening, morning, night, unknown, used, opening - used, days);
    }

    public async Task<DieselVehicleRangeResponse?> DieselVehicleRange(long machineId, DateOnly fromDate, DateOnly toDate, CancellationToken ct)
    {
        Require(machineId > 0,"Select a vehicle."); Require(fromDate != default && toDate != default,"Select both diesel dates.");
        Require(toDate >= fromDate,"To date cannot be before From date."); Require(toDate.DayNumber-fromDate.DayNumber<=366,"Diesel range cannot exceed 367 days.");
        await using var c=await source.OpenConnectionAsync(ct);
        var machines=await Query<Lookup>(c,"SELECT m.machine_id id,m.machine_name_or_number name,c.company_name type FROM machines m JOIN companies c USING(company_id) WHERE m.machine_id=$1",ct,machineId);
        if(machines.Count==0)return null;
        var days=await Query<DieselVehicleRangeDay>(c,"""
            SELECT dates.issue_date::date issueDate,
                COALESCE(SUM(d.quantity_litres) FILTER(WHERE d.shift='MORNING'),0) morningLitres,
                COALESCE(SUM(d.quantity_litres) FILTER(WHERE d.shift='NIGHT'),0) nightLitres,
                COALESCE(SUM(d.quantity_litres) FILTER(WHERE d.shift IS NULL),0) unknownLitres,
                COALESCE(SUM(d.quantity_litres),0) totalLitres
            FROM generate_series($1::date,$2::date,interval '1 day') dates(issue_date)
            LEFT JOIN diesel_issues d ON d.issue_date=dates.issue_date AND d.machine_id=$3
            GROUP BY dates.issue_date ORDER BY dates.issue_date
            """,ct,fromDate,toDate,machineId);
        return new(machineId,machines[0].Name,machines[0].Type!,fromDate,toDate,days.Sum(x=>x.MorningLitres),days.Sum(x=>x.NightLitres),days.Sum(x=>x.UnknownLitres),days.Sum(x=>x.TotalLitres),days);
    }

    public async Task<DieselResponse> IssueDiesel(DieselRequest r,CancellationToken ct)
    {
        Require(r.IssueDate!=default,"Issue date is required."); if(r.Shift is not null) Shift(r.Shift); Quantity(r.QuantityLitres);
        await using var c=await source.OpenConnectionAsync(ct);
        await using var tx=await c.BeginTransactionAsync(ct);
        // All inventory writes use the same lock to prevent concurrent over-issuing.
        await Execute(c,"SELECT pg_advisory_xact_lock(752401)",ct);
        await User(c,r.IssuedBy,ct);
        var vehicles=await Query<Lookup>(c,"SELECT m.machine_id id,m.machine_name_or_number name,m.company_id companyId,c.company_type type FROM machines m JOIN companies c USING(company_id) WHERE m.machine_id=$1 AND m.active AND c.active",ct,r.MachineId);
        Require(vehicles.Count==1,"Select an active vehicle with an owning company.");
        await using(var stock=Command(c,"SELECT current_stock_litres FROM diesel_balance"))
            Require(Convert.ToDecimal(await stock.ExecuteScalarAsync(ct))>=r.QuantityLitres,"Insufficient diesel stock. Record a delivery first.");
        var id=await Id(c,"INSERT INTO diesel_issues(issue_date,machine_id,company_id,shift,quantity_litres,issued_by,remarks) VALUES($1,$2,$3,$4,$5,$6,$7) RETURNING issue_id",ct,r.IssueDate,r.MachineId,vehicles[0].CompanyId,r.Shift,r.QuantityLitres,r.IssuedBy,r.Remarks);
        var company=await Query<Lookup>(c,"SELECT company_id id,company_name name FROM companies WHERE company_id=$1",ct,vehicles[0].CompanyId);
        await tx.CommitAsync(ct);
        return new(id,r.IssueDate,r.MachineId,vehicles[0].Name,company[0].Name,vehicles[0].Type!,r.Shift,r.QuantityLitres,r.IssuedBy,r.Remarks);
    }
    public async Task<StockResponse> Stock(CancellationToken ct)
    {
        await using var c=await source.OpenConnectionAsync(ct);
        await using var command=Command(c,"SELECT current_stock_litres FROM diesel_balance");
        return new(Convert.ToDecimal(await command.ExecuteScalarAsync(ct)));
    }
    public async Task<long> Restock(RestockRequest r,CancellationToken ct)
    {
        Require(r.TransactionDate!=default,"Delivery date is required.");Quantity(r.QuantityLitres);
        Require(r.Supplier is null || r.Supplier.Length<=200,"Supplier must be at most 200 characters.");
        await using var c=await source.OpenConnectionAsync(ct);
        await using var tx=await c.BeginTransactionAsync(ct);
        await Execute(c,"SELECT pg_advisory_xact_lock(752401)",ct);
        await User(c,r.CreatedBy,ct);
        var id=await Id(c,"INSERT INTO diesel_inventory(transaction_date,transaction_type,quantity_litres,supplier,created_by,remarks) VALUES($1,'RESTOCK',$2,$3,$4,$5) RETURNING inventory_id",ct,r.TransactionDate,r.QuantityLitres,r.Supplier,r.CreatedBy,r.Remarks);
        await tx.CommitAsync(ct);return id;
    }
}

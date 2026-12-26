# RoadWorks Fleet & DPR Management System

Construction fleet, daily DPR, diesel inventory, vendor payments, invoices, and audit history.

## Initial stack

- Frontend: React + TypeScript + Vite
- Backend: ASP.NET Core Web API (.NET 11)
- Database: PostgreSQL
- Authentication: secure cookie sessions with server-side role-based access control

## Repository layout

```text
frontend/       React application
backend/        ASP.NET Core API
database/       PostgreSQL schema and seed scripts
docs/           Architecture and workflow notes
```

## First milestone

Login → register vendor/machine → create daily DPR → enter morning/night shifts → calculate readings and working days → save DPR.

## Local development

### Frontend

```powershell
cd frontend
npm.cmd install
npm.cmd run dev
```

### Backend

```powershell
dotnet restore backend/RoadWorks.Api
dotnet run --project backend/RoadWorks.Api -- --urls http://localhost:5000 --environment Development
```

The API exposes `GET /health`. In Development, OpenAPI is available at `/openapi/v1.json`.

### Database

Create a PostgreSQL database named `roadworks` and run `database/schema.sql` after PostgreSQL is available on the command line.

## DPR and diesel entry

### View and verify saved records

Open the **Records** tab. It reads saved DPR records from PostgreSQL, not unsaved entry-form values.

1. Leave the filters blank to browse all previous DPRs, newest first.
2. Select a **DPR date** to find reports for that exact day, and optionally choose a **Project**.
3. Click **View DPR** to open a read-only report with own/external vehicles, locations and road sides, readings and totals, working days/trips, company allocations, people, issues, and remarks.
4. Review the separate diesel section for that date. Vehicle fuel is labelled as all-project usage for the selected vehicles; it is not claimed to be exclusive to the report project.
5. Use **Refresh saved records** after saving elsewhere. **Show all dates and projects** clears the filters; Previous/Next navigates the list.
6. Use **Vehicle DPR details** below the report list to choose a vehicle, inclusive date range and optional Morning/Evening-Night shift. Leaving shift as **Both shifts** shows every saved period for that vehicle; this view is read-only.

Empty results are shown explicitly. Older records remain visible even if their project, vehicle, company or recorder is inactive. This view does not approve or modify records; use Daily DPR to edit drafts. No database migration is needed for this tab.

API: `GET /api/dpr/records?date=YYYY-MM-DD&projectId=1&page=1&pageSize=25` (all filters optional) and `GET /api/dpr/records/{id}`.

Vehicle history API: `GET /api/dpr/vehicle-history?machineId=1&fromDate=YYYY-MM-DD&toDate=YYYY-MM-DD&shift=MORNING` (`shift` is optional; omit it for both shifts).

- **Setup:** register companies (Own/External), vehicles and owners, projects, locations, staff, and recorders. Staff roles are free text. Aadhaar number/image, bank account/IFSC/image, and PAN number/image are optional staff details. Engineers/supervisors are optional. Existing recorder entries remain recording identities with login disabled.
- **Daily DPR:** own/external tables have the same fields. Choose **Whole day** for combined readings, or Morning/Night when separate readings are known. Never mix whole-day and shift entries for a vehicle/date. Only drafts can be edited.
- **Daily DPR images:** before the report remarks, choose one or more JPEG, PNG, WEBP or GIF images (up to 10 MB each). Images upload when the DPR is saved, remain attached to that report, and can be opened from its Records view.
- **Vehicle diesel in Daily DPR:** every vehicle row has **Morning (L)**, **Evening/Night (L)** and a calculated **Total**. The total is stored as morning + evening/night, saved with the DPR vehicle, and synchronized into the diesel register as DPR-linked issues. Editing a draft replaces its linked fuel entries; clearing both fields removes them. The API checks available diesel stock before saving.
- **Locations:** register chainages such as `39+700` (three digits after `+`) or names such as `36 BA`. Add any number of points/sections under one reading pair. One endpoint means work at that point; two mean work between them. Each section has optional LHS/RHS/Both and shift. Endpoints must belong to the project; either direction is supported.
- **Dynamic DPR locations:** locations in Daily DPR are free text and can change at any time. Type a new chainage/name directly (for example `41+250` to `41+900`); existing Setup locations appear as suggestions but are not required. A typed location is stored with that DPR work entry and remains visible in Stored DPRs. The Setup location master is now optional for recurring reference points.
- **Readings:** recorded once per entry, irrespective of location count. Hours/km are calculated as closing minus starting. Location distances are not substituted for meter readings.
- **Status:** Working requires readings, a description and at least one location. Breakdown/No work allows blank readings, no location and no description, but requires a reason such as `BD FULL`. It cannot record positive work, days or trips. If readings are supplied, they must be equal.
- **Missing values:** blank working days/trips are stored as NULL (not reported), distinct from zero. Do not invent working days or readings from historical sheets.
- **Company allocations:** record reported company hours/km, optional trips, shift and notes without needing separate meter readings. Partial allocation is allowed; the screen shows the unallocated balance. Allocations cannot exceed total hours/km or known total trips. Keep ambiguous source notes in remarks.
- **Diesel:** record stock deliveries, then issues by date/vehicle. For known morning/night splits, save each issue separately. If the source only gives a daily quantity, select **Not specified** (`shift: null`). These litres remain part of the persisted daily total and have a separate unspecified-shift subtotal. Do not add a second daily issue for quantities already entered by shift. Zero diesel means no issue record.
- **Diesel date/range view:** select From date and To date in the Diesel tab and click Get. Use the same date for one day or different dates for an inclusive range. Results show Opening stock, Morning, Evening/Night, Used diesel, and Available stock (`opening - used`).
- **DPR diesel column:** displays that vehicle's all-shift/all-project diesel for the date from the independent register; it does not create another fuel issue. Editing DPR work preserves diesel history.
- **Stock/totals:** stock includes all dates and cannot be overdrawn through the API, including concurrent issues. A database trigger maintains daily totals for inserts, corrections and deletions. Quantities/readings support three decimal places.

### Upgrade an existing database

Back up first. Apply only missing migrations in order with `psql -v ON_ERROR_STOP=1 -d roadworks -f <migration-file>`:

1. [001: vehicle ownership and diesel totals](database/migrations/001_vehicle_ownership_diesel.sql)
2. [002: work location ranges](database/migrations/002_work_location_range.sql)
3. [003: flexible DPR entries](database/migrations/003_flexible_dpr.sql)
4. [004: per-vehicle DPR diesel](database/migrations/004_dpr_vehicle_diesel.sql)
5. [005: dynamic DPR locations](database/migrations/005_dynamic_dpr_locations.sql)
6. [006: generic DPR people](database/migrations/006_generic_dpr_people.sql)
7. [007: vendor ownership](database/migrations/007_vendor_ownership.sql)
8. [008: master starting dates](database/migrations/008_master_start_dates.sql)
9. [009: master register controls](database/migrations/009_master_register_controls.sql)
10. [010: daily DPR images](database/migrations/010_daily_dpr_images.sql)
11. [011: staff identity and bank documents](database/migrations/011_staff_identity_documents.sql)
12. [012: staff starting date](database/migrations/012_staff_start_date.sql)
13. [013: expenses](database/migrations/013_expenses.sql)
14. [014: flexible vehicle records](database/migrations/014_vehicle_records.sql)
15. [015: final conditional vehicle-record fields](database/migrations/015_vehicle_record_final_fields.sql)
16. [016: authentication, sessions and security audit](database/migrations/016_authentication.sql)
17. [017: labour records](database/migrations/017_labour_records.sql)
18. [018: vendor vehicle rental amounts](database/migrations/018_vendor_vehicle_rental_amount.sql)
19. [019: expense receipts](database/migrations/019_expense_receipts.sql)
20. [020: employee reimbursement ledger](database/migrations/020_employee_reimbursement_ledger.sql)
21. [021: generic reimbursement parties](database/migrations/021_generic_reimbursement_parties.sql)
22. [022: reimbursement transfer details](database/migrations/022_reimbursement_transfer_details.sql)

Use [schema.sql](database/schema.sql) only for an empty database; do not rerun migrations. Migration 001 assigns existing vehicles to an Own company; review ownership. Migration 003 preserves meter readings and backfills location lists, including recognized LHS/RHS/BOTH values. Migration 004 leaves old fuel records as manual and does not guess DPR fuel. Migration 005 leaves existing location IDs intact and enables free-text DPR locations. Migration 010 creates the attachment table; existing DPRs start with no images. Migration 011 makes staff roles free text and adds optional Aadhaar, bank-account/IFSC and PAN fields with one replaceable image per document type. Migration 012 adds the optional staff starting date displayed in the Registered staff table. Migration 013 adds project/general expense tracking. Migration 014 adds flexible maintenance and rental-usage records without altering existing hire contracts or payments. Migration 015 makes legacy starting-meter data nullable so new conditional records need not depend on meter fields. Migration 016 adds authenticated sessions and security audit events; legacy `!LOGIN_DISABLED` recording identities are preserved. Migration 017 adds separate labour attendance/cost records without modifying existing person rows. Migration 018 adds nullable monthly rental amounts to vehicle masters; existing vehicles remain valid without rent. Migration 019 adds optional receipt metadata and protected receipt bytes for expenses; existing expenses remain valid without an uploaded receipt. Migration 020 adds optional employee links on expenses, cumulative reimbursement transfers, and protected reimbursement attachments. Migration 021 adds normalized generic employee, Vendor/Payee and dynamic party identities while preserving existing expense text. Original remarks remain intact; company allocations are not guessed from free text.

API work rows now contain `locations` and `allocations` arrays plus `workStatus`. The legacy scalar `locationId`/`endLocationId` request remains accepted when `locations` is omitted. Use `DAILY` for combined readings; nested location/allocation shifts are MORNING, NIGHT or null. New diesel issues accept null shift when the source does not specify it.

Configure `ConnectionStrings:RoadWorks` through user secrets or `ConnectionStrings__RoadWorks`, not source control. Before first use, configure `Auth__BootstrapSecret` as a strong secret outside source control. The first-admin setup accepts that secret once, creates one hashed Admin account, and then disables itself. `Auth__SessionLifetimeMinutes` is optional (15–43200 minutes; defaults to 480). The bootstrap secret is never returned to the frontend. After bootstrap, use the Admin-only User Management screen to create ADMIN, MANAGER, RECORDER or VIEWER accounts. Passwords are PBKDF2 hashes, sessions are opaque HttpOnly cookies backed by hashed tokens, and sensitive staff documents are Admin-only.

### Verification

```powershell
dotnet build backend/RoadWorks.Api
cd frontend
npm.cmd run build
cd ..
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/verify-operations.ps1
```

The integration script creates randomly named disposable PostgreSQL databases, starts the API on port 5081, checks DPR/diesel workflows and concurrent stock protection, then removes its test databases. It also verifies the migration if the configured database still has the original schema. It does not change application records. PostgreSQL create-database permission is required. Example requests are in [operations.http](backend/RoadWorks.Api/operations.http).



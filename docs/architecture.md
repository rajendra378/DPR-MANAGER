# Architecture

The application has one web frontend, one central backend API, and one PostgreSQL database. All business calculations remain in the backend.

```text
Browser → React frontend → ASP.NET Core API → PostgreSQL
                                      └────→ local file storage/backups
```

## Build phases

1. Authentication and database foundation
2. Companies, vendors, machines, projects, locations, and persons
3. Hire contracts
4. Daily DPR and approval workflow
5. Diesel inventory
6. Vendor payment calculations
7. Invoices and reports
8. Audit history, backups, testing, and deployment

## Core calculation rules

- `hoursOrKm = closingReading - startingReading`
- `dailyWorkingDay = morningWorkingDay + nightWorkingDay`
- `dieselBalance = restocked + adjustments - issued`
- `dailyRent = monthlyRent / calendarDays`
- `vendorAmount = dailyRent * approvedWorkingDays`


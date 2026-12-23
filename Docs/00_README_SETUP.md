# AeroFlow — Setup Guide

## 1. Requirements
.NET 10 SDK, SQL Server (the connection string targets `UMAR_LAPTOP`), `dotnet-ef` tool (`dotnet tool install --global dotnet-ef`).

## 2. Connection string
Default is in `appsettings.json` → `ConnectionStrings:DefaultConnection`
(`Server=UMAR_LAPTOP;Database=AeroFlowDB;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true`).
To use another server, either edit it there, or copy `appsettings.Local.template.json` to `appsettings.Local.json` (git-ignored, overrides the default) and change `Server=`.

## 3. Create the database (run in the project folder)
```
dotnet restore
dotnet ef migrations add AeroFlowSchema
dotnet ef database update
dotnet run
```
`migrations add` is required because the migration for the new tables cannot be pre-generated without your SDK. The existing empty `InitialDatabaseSetup` migration stays in place; the new one is generated on top of it.
On startup the app also applies pending migrations and runs the **idempotent seed** (roles, demo users, airports, fleet, routes, fares, 60 days of schedules). Running it again changes nothing; schedules extend daily automatically.

### 3b. After pulling the seat-map / admin update
New tables were added (seat assignments, cancellation rules, pricing tiers, system settings). Run again:
```
dotnet ef migrations add AdminConfigAndSeatMaps
dotnet ef database update
```

## 4. Login (the only hard-coded account)
| Role | Email | Password | Sign-in page |
|---|---|---|---|
| Admin | admin@aeroflow.com | aeroflow123 | /Account/StaffLogin |

This account is created at start-up, always verified, never locked out and never asked for an OTP. Customers register themselves and verify by emailed OTP. The admin creates Clerk accounts under **Staff Accounts**; clerks never need an OTP (or add staff in SQL with `Docs/SQL_AddStaff.sql`).
Database login: Windows (trusted) authentication, database `AeroFlowDB`.

## 5. Simulated payments (NO Stripe / gateway)
`IPaymentService` → `SimulatedPaymentService`. Charges succeed; a card whose last four digits equal `Payment:FailingCardLast4` (default `0002`) is declined, which lets you demonstrate a failed payment. All payments/refunds are labelled simulated. No credentials are required.

## 6. Email
Empty `Email:Host` → messages (reminders, schedule-change notices) are written to the console log. Fill `Email` settings for SMTP.

## 7. Business-rule configuration (`AeroFlow` section)
Blocking window (14 days), reminder (21 days), max advance booking (60 days), layover (90 min), max legs (3), child/senior fare factors, `PricingTiers` (flexible pricing) and `RefundRules` (cancellation table).

## 8. SQL Server backup (deliverable "Database backup")
SSMS: right-click `AeroFlowDB` → Tasks → Back Up… → Full → destination `AeroFlowDB.bak`. Or T-SQL:
```sql
BACKUP DATABASE AeroFlowDB TO DISK = N'C:\Backups\AeroFlowDB.bak' WITH INIT, FORMAT;
```
Restore: `RESTORE DATABASE AeroFlowDB FROM DISK = N'C:\Backups\AeroFlowDB.bak' WITH REPLACE;`
Place the `.bak` file in the submission ZIP.

## 9. Card encryption keys
Data Protection keys persist to `App_Data/keys`. Keep this folder with the app; if lost, saved card numbers cannot be decrypted (the app only displays the stored last four digits, so booking still works).

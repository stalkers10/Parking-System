# Parking System – Online Parking Reservation

.NET Technology practical exam, Topic 4. Institut Universitaire Saint Jean, Bachelor 3 Computer Science, 2026/2027.

A web application that lets drivers find and reserve a parking space for a time slot, pay (simulated), and enter or leave a car park with a reservation code. Managers configure car parks, spaces and prices; agents control vehicle access.

> Status: project scaffold. Features are tracked against the requirement IDs (FR-xx, BR-xx) of the SRS.

## Tech stack

| Area | Choice |
|---|---|
| Language / platform | C# and .NET 10 (LTS), ASP.NET Core |
| Front end | Blazor Web App (interactive server) |
| Database | Microsoft SQL Server, EF Core Code First with migrations |
| Auth | ASP.NET Core Identity with role-based access control |
| Tests | xUnit |
| Version control | Git |

## Solution structure

```
ParkingSystem.sln
├── Parking.Data       Entities, DbContext, Fluent API configurations, migrations, seed data
├── Parking.Services   Business logic (reservation, pricing, access control), interfaces, DTOs
├── Parking.Web        Blazor components and pages, Identity UI, Program.cs (composition root)
└── Parking.Tests      xUnit unit tests for the services
```

Dependencies go one way: `Parking.Web` → `Parking.Services` → `Parking.Data`. Components never use the DbContext directly; they call services through dependency injection.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download) (`dotnet --version` should print 10.x)
- Docker (for SQL Server on Linux and macOS) or SQL Server LocalDB / Express on Windows
- Git
- EF Core CLI, version 10 (must match the .NET version): `dotnet tool install --global dotnet-ef --version "10.0.*"`

## Installation

### 1. Clone

```bash
git clone <repository-url>
cd ParkingSystem
```

### 2. Start SQL Server

With Docker:

```bash
docker run -d --name parking-sql \
  -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD='YourStrong!Passw0rd' \
  -p 1433:1433 mcr.microsoft.com/mssql/server:2022-latest
```

If the container already exists, start it with `docker start parking-sql`.

### 3. Configure the connection string

The connection string is stored in user secrets and never committed:

```bash
dotnet user-secrets init --project Parking.Web
dotnet user-secrets set "ConnectionStrings:DefaultConnection" \
  'Server=localhost,1433;Database=ParkingDb;User Id=sa;Password=YourStrong!Passw0rd;TrustServerCertificate=True' \
  --project Parking.Web
```

Use **single quotes** around the connection string on Linux and macOS: in double quotes, bash reads the `!` as history expansion and fails with `event not found`. If `init` says the project is already initialized, that is fine, continue with `set`.

Using LocalDB on Windows instead:

```
Server=(localdb)\MSSQLLocalDB;Database=ParkingDb;Trusted_Connection=True;TrustServerCertificate=True
```

### 4. Create the database

```bash
dotnet ef database update -p Parking.Data -s Parking.Web
```

This applies all migrations. Seed data (roles, test accounts, demonstration car parks) is inserted automatically on first run.

### 5. Run

```bash
dotnet run --project Parking.Web
```

Open the URL printed in the console (for example `https://localhost:5001`).

## Test accounts

Created by the seed data on first run. Change these passwords outside local development.

| Role | Email | Password |
|---|---|---|
| Administrator | admin@parking.test | `Admin#12345` |
| Parking manager | manager@parking.test | `Manager#12345` |
| Parking agent | agent@parking.test | `Agent#12345` |
| Driver | driver@parking.test | `Driver#12345` |

A driver can also register a new account from the login page. Staff accounts are created by the administrator.

## Running the tests

```bash
dotnet test
```

## Package versions

The project targets **net10.0**. NuGet now also publishes version 11 packages, which do not install on net10.0 (error `NU1202`). When adding a Microsoft package, always pin the major version:

```bash
dotnet add <project> package Microsoft.EntityFrameworkCore.SqlServer --version "10.0.*"
```

Rules for the team:

- Use `10.0.*` for every `Microsoft.EntityFrameworkCore.*`, `Microsoft.AspNetCore.*` and `Microsoft.Extensions.*` package, and for the `dotnet-ef` tool.
- Keep the same version of these packages in all projects.
- Check the result with `dotnet list package` before committing.

## Common tasks

Add a migration after changing entities:

```bash
dotnet ef migrations add <MigrationName> -p Parking.Data -s Parking.Web
dotnet ef database update -p Parking.Data -s Parking.Web
```

Reset the database (development only):

```bash
dotnet ef database drop -p Parking.Data -s Parking.Web
dotnet ef database update -p Parking.Data -s Parking.Web
```

## Roles

| Role | Main capabilities |
|---|---|
| Administrator | Creates staff accounts and roles, global reports |
| Parking manager | Car parks, spaces, pricing rules, dashboard, exports |
| Parking agent | Validates entries and exits, expected arrivals, vehicles inside |
| Driver | Manages vehicles, searches, reserves, pays, extends, cancels |

## Team workflow

- `main` always compiles and passes tests. Work happens on `feature/<module>` branches and is merged through pull requests.
- Every member commits regularly. Commit messages reference requirement IDs, for example `FR-11: auto-assign space on reservation`.
- Secrets (connection strings, keys) are never committed.

## Documentation

- Software Requirements Specification: requirements, business rules, UML diagrams
- Technical report (PDF): to be added at delivery

## Team

| Member | Main responsibility |
|---|---|
| _Name 1_ | Identity, roles, profiles, agent screens |
| _Name 2_ | Car parks, spaces, pricing, manager dashboard |
| _Name 3_ | Search, availability, reservation, payment |
| _Name 4_ | Tests, notifications, reports, documentation |

## Troubleshooting

- **Cannot connect to SQL Server:** check that the container is running (`docker ps`), the port 1433 is free, and the password meets SQL Server's complexity rules.
- **`dotnet ef` not found:** install it with `dotnet tool install --global dotnet-ef --version "10.0.*"` and make sure `~/.dotnet/tools` is in your `PATH`.
- **`NU1202: Package ... is not compatible with net10.0`:** a version 11 package was installed. Remove it (`dotnet remove <project> package <name>`) and add it again with `--version "10.0.*"`.
- **`NU1902` vulnerability warning:** update the package to the latest 10.0.x patch with `dotnet add <project> package <name> --version "10.0.*"`.
- **First `dotnet restore` is very slow:** normal on a fresh machine, packages are cached in `~/.nuget/packages` afterwards. Do not interrupt it.
- **Migration errors after pulling:** run `dotnet ef database update -p Parking.Data -s Parking.Web` again.

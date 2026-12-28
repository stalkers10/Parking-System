# Parking System – Online Parking Reservation

.NET Technology practical exam, Topic 4. Institut Universitaire Saint Jean, Bachelor 3 Computer Science, 2026/2027.

A web application where drivers find and reserve a parking space for a time slot, pay (simulated), and enter or leave a car park with a reservation code. Managers configure car parks, spaces and prices; agents control vehicle access; the administrator manages staff accounts.

**Status:** the project scaffold is complete (layered solution, SQL Server, Identity with roles, seeded test accounts). Business modules are being built by the team, see [CONTRIBUTING.md](CONTRIBUTING.md) for who builds what and how we work.

## Contents

1. [Tech stack](#tech-stack)
2. [Solution structure](#solution-structure)
3. [Quick start (new team member)](#quick-start-new-team-member)
4. [Test accounts](#test-accounts)
5. [Roles](#roles)
6. [Package versions](#package-versions)
7. [Common tasks](#common-tasks)
8. [How the scaffold was built](#how-the-scaffold-was-built)
9. [Troubleshooting](#troubleshooting)
10. [Documentation and team](#documentation-and-team)

## Tech stack

| Area | Choice |
|---|---|
| Language / platform | C# and .NET 10 (LTS), ASP.NET Core |
| Front end | Blazor Web App (interactive server) with Bootstrap |
| Database | Microsoft SQL Server 2022, EF Core Code First with migrations |
| Authentication | ASP.NET Core Identity, role-based authorization |
| Tests | xUnit (SQLite in-memory for data-dependent tests) |
| Version control | Git |

## Solution structure

```
ParkingSystem.slnx
├── Parking.Data            Data layer
│   ├── Entities/           Entity classes (ApplicationUser, and the domain entities)
│   ├── Configurations/     Fluent API configuration, one class per entity
│   ├── Seed/               IdentitySeeder and demo data seeders
│   ├── Migrations/         EF Core migrations (never edit an applied migration)
│   └── ApplicationDbContext.cs
├── Parking.Services        Business logic
│   ├── Interfaces/         IReservationService, IPricingService, ...
│   ├── Implementations/    The services (all business rules live here)
│   └── Dtos/               Data transfer objects and view models
├── Parking.Web             Presentation (Blazor) and composition root
│   ├── Components/
│   │   ├── Account/        Identity pages (login, register, manage)
│   │   ├── Layout/         MainLayout, NavMenu
│   │   ├── Pages/          One folder per module
│   │   └── Shared/         Reusable components (pager, search box, dialogs)
│   └── Program.cs          Service registration, Identity setup, seeding
└── Parking.Tests           xUnit tests for the services
```

Dependencies go one way: `Parking.Web` → `Parking.Services` → `Parking.Data`. Blazor components never use the DbContext directly; they call services injected through dependency injection.

## Quick start (new team member)

### 1. Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download): `dotnet --version` must print 10.x
- Docker (SQL Server runs in a container; LocalDB is only available on Windows)
- Git
- EF Core CLI, version 10 (must match the .NET version):
  ```bash
  dotnet tool install --global dotnet-ef --version "10.0.*"
  ```
  Make sure `~/.dotnet/tools` is in your `PATH`.

### 2. Clone

```bash
git clone <repository-url>
cd ParkingSystem
```

### 3. Start SQL Server

```bash
docker run -d --name parking-sql \
  -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD='YourStrong!Passw0rd' \
  -p 1433:1433 -v parking-sql-data:/var/opt/mssql \
  mcr.microsoft.com/mssql/server:2022-latest
```

- The `-v` option keeps the data in a Docker volume, so it survives restarts.
- Wait about 20 seconds. `docker logs parking-sql` shows "ready for client connections" when the server is up.
- Next time, just run `docker start parking-sql`.
- The password is stored in the volume on first start. To change it: `docker rm -f parking-sql && docker volume rm parking-sql-data`, then run the command above again.

Windows alternative: LocalDB, with the connection string `Server=(localdb)\MSSQLLocalDB;Database=ParkingDb;Trusted_Connection=True;TrustServerCertificate=True`.

### 4. Set your connection string (user secrets, never committed)

```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" \
  'Server=localhost,1433;Database=ParkingDb;User Id=sa;Password=YourStrong!Passw0rd;TrustServerCertificate=True' \
  --project Parking.Web
```

Use **single quotes** around the connection string on Linux and macOS: in double quotes, bash reads the `!` as history expansion and fails with `event not found`. The project already has a user-secrets id, so no `init` is needed. Check with `dotnet user-secrets list --project Parking.Web`.

### 5. Create the database

```bash
dotnet ef database update -p Parking.Data -s Parking.Web
```

The output ends with `Done.`. Run this command again every time you pull new migrations.

### 6. Run

```bash
dotnet run --project Parking.Web
```

Open the URL printed in the console (for example `http://localhost:5204`). On start, the application creates the four roles and the test accounts if they are missing. For automatic reload while coding, use `dotnet watch --project Parking.Web`.

### 7. Run the tests

```bash
dotnet test
```

## Test accounts

Created by the seeder on start if missing, only when `ASPNETCORE_ENVIRONMENT` is `Development`. Other environments get the roles but no accounts, so the first administrator must be created by hand.

| Role | Email | Password |
|---|---|---|
| Administrator | admin@parking.test | `Admin#12345` |
| Parking manager | manager@parking.test | `Manager#12345` |
| Parking agent | agent@parking.test | `Agent#12345` |
| Driver | driver@parking.test | `Driver#12345` |

Anyone can register a new account from the login page: it automatically receives the **Driver** role. Staff accounts are created by the administrator.

Password policy: at least 8 characters, with a digit, a lowercase letter, an uppercase letter and a symbol. Five failed logins lock the account for 5 minutes.

## Roles

| Role | Main capabilities |
|---|---|
| Administrator | Creates staff accounts and assigns roles, global reports |
| Parking manager | Car parks, spaces, pricing rules, dashboard, exports |
| Parking agent | Validates entries and exits, expected arrivals, vehicles inside |
| Driver | Manages vehicles, searches, reserves, pays, extends, cancels |

## Package versions

The project targets **net10.0**. NuGet also publishes version 11 packages, which do not install on net10.0 (error `NU1202`). When adding a Microsoft package, always pin the major version:

```bash
dotnet add <project> package Microsoft.EntityFrameworkCore.SqlServer --version "10.0.*"
```

Rules for the team:

- Use `10.0.*` for every `Microsoft.EntityFrameworkCore.*`, `Microsoft.AspNetCore.*` and `Microsoft.Extensions.*` package, and for the `dotnet-ef` tool.
- Keep the same version of these packages in all projects.
- Check the result with `dotnet list package` before committing.

Packages used per project:

| Project | Packages |
|---|---|
| Parking.Data | `Microsoft.EntityFrameworkCore.SqlServer`, `Microsoft.AspNetCore.Identity.EntityFrameworkCore` |
| Parking.Services | none yet (references Parking.Data) |
| Parking.Web | `Microsoft.EntityFrameworkCore.Design` plus the template's ASP.NET Core packages |
| Parking.Tests | `Microsoft.EntityFrameworkCore.Sqlite`, xUnit packages |

## Common tasks

Add a migration after changing entities (always pull first, see CONTRIBUTING.md):

```bash
dotnet ef migrations add <MigrationName> -p Parking.Data -s Parking.Web -o Migrations
dotnet ef database update -p Parking.Data -s Parking.Web
```

`-p` is the project that holds the DbContext and the Migrations folder (`Parking.Data`). `-s` is the startup project that EF runs to read the configuration and connection string (`Parking.Web`).

Reset the database (development only, destroys all data):

```bash
dotnet ef database drop -p Parking.Data -s Parking.Web
dotnet ef database update -p Parking.Data -s Parking.Web
```

Inspect the database from the terminal:

```bash
docker exec -it parking-sql /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P 'YourStrong!Passw0rd' -C -d ParkingDb -Q "SELECT Email FROM AspNetUsers"
```

## How the scaffold was built

Reference only: a new member does **not** run these steps, they clone the repository. This section documents how the structure came to be.

1. Solution and projects:
   ```bash
   dotnet new sln -n ParkingSystem
   dotnet new classlib -n Parking.Data     -f net10.0
   dotnet new classlib -n Parking.Services -f net10.0
   dotnet new blazor   -n Parking.Web      -f net10.0 --auth Individual --interactivity Server --all-interactive
   dotnet new xunit    -n Parking.Tests    -f net10.0
   dotnet new gitignore
   dotnet sln add Parking.Data Parking.Services Parking.Web Parking.Tests
   dotnet add Parking.Services reference Parking.Data
   dotnet add Parking.Web      reference Parking.Services Parking.Data
   dotnet add Parking.Tests    reference Parking.Services Parking.Data
   ```
2. Packages pinned to 10.0.x (see [Package versions](#package-versions)).
3. `ApplicationUser` and `ApplicationDbContext` moved from `Parking.Web/Data` to `Parking.Data`; the template's SQLite migrations and database file deleted. The context inherits `IdentityDbContext<ApplicationUser>`.
4. `Program.cs` changes:
   - `UseSqlServer(connectionString, b => b.MigrationsAssembly("Parking.Data"))`
   - Identity options: `RequireConfirmedAccount = false`, unique e-mail, password policy, lockout
   - `.AddRoles<IdentityRole>()`
   - a startup scope that calls `IdentitySeeder.SeedAsync`
5. `Register.razor` assigns the Driver role to every new registration.
6. `IdentitySeeder` (in `Parking.Data/Seed`) creates the four roles and four test accounts.
7. First migration: `InitialIdentity`, applied to `ParkingDb`.

## Troubleshooting

| Problem | Cause and fix |
|---|---|
| First `dotnet restore` takes minutes | Normal on a fresh machine; packages are cached in `~/.nuget/packages` afterwards. Do not interrupt it. |
| `NU1202: Package ... is not compatible with net10.0` | A version 11 package was installed. `dotnet remove <project> package <name>`, then add it again with `--version "10.0.*"`. |
| `NU1902` vulnerability warning | Update to the latest 10.0.x patch: `dotnet add <project> package <name> --version "10.0.*"`. |
| `bash: !Passw0rd: event not found` | Use single quotes around strings that contain `!`. |
| `Login failed for user 'sa'` (error 18456) | The password in your user secret differs from the container's. Check with `dotnet user-secrets list --project Parking.Web`; if needed recreate the container and volume (see Quick start, step 3). |
| `sqlcmd` or the app times out on connect | SQL Server is still starting. Wait for "ready for client connections" in `docker logs parking-sql`. SQL Server needs at least 2 GB of RAM. |
| Port 1433 already in use | Another SQL Server is running. `docker ps` and stop it, or map another port (`-p 1434:1433`) and update the secret. |
| `dotnet ef` not found | `dotnet tool install --global dotnet-ef --version "10.0.*"` and add `~/.dotnet/tools` to `PATH`. |
| `Connection string 'DefaultConnection' not found` | Your user secret is missing: repeat Quick start, step 4. |
| Registered but cannot log in ("confirm your account") | `RequireConfirmedAccount` must be `false` in `Program.cs`. |
| Pending model changes or migration errors after a pull | Run `dotnet ef database update -p Parking.Data -s Parking.Web`. If two migrations conflict, see CONTRIBUTING.md. |

## Documentation and team

- [CONTRIBUTING.md](CONTRIBUTING.md): team workflow, module ownership, Git and migration rules
- [Shared components](docs/shared-components.md): reusable UI and paging examples
- [UI guidelines](docs/ui-guidelines.md): design tokens, states, breakpoints and checks before a merge
- [CamPay integration](docs/campay.md): payment and refund setup
- [Technical notes](docs/technical-notes.md): architecture, workflows and test coverage
- Software Requirements Specification: requirements (FR-xx), business rules (BR-xx), UML diagrams
- Technical report (PDF): added at delivery

| Member | Main responsibility |
|---|---|
| _ALAPANI_ | Identity, security, role dashboards, vehicles, agent access control |
| _NGALOCK_ | Car parks, spaces, pricing, manager dashboard |
| _KANA_ | Search, availability, reservations, expiry |
| _SOB_ | Payments, notifications, reports, shared UI components, test infrastructure, documentation |

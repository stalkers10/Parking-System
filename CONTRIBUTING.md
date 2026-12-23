# Contributing: team workflow

This document explains **who builds what, in which order, and how we work together** so that the four of us deliver a fully working web application in 3 weeks without blocking or overwriting each other. Read it fully before writing code. Setup instructions are in [README.md](README.md); requirements (FR-xx) and business rules (BR-xx) are in the SRS.

## Contents

1. [Team and ownership](#1-team-and-ownership)
2. [Working agreement (Git)](#2-working-agreement-git)
3. [Architecture and code rules](#3-architecture-and-code-rules)
4. [Database and migration rules](#4-database-and-migration-rules)
5. [Phase 0: shared foundation (days 1 to 2)](#5-phase-0-shared-foundation-days-1-to-2)
6. [Service contracts between members](#6-service-contracts-between-members)
7. [Member 1 workflow](#7-member-1-identity-security-dashboards-vehicles-agent-access)
8. [Member 2 workflow](#8-member-2-car-parks-spaces-pricing-manager-dashboard)
9. [Member 3 workflow](#9-member-3-search-availability-reservations-expiry)
10. [Member 4 workflow](#10-member-4-shared-ui-payments-notifications-reports-docs)
11. [Integration calendar](#11-integration-calendar)
12. [Definition of Done and PR checklist](#12-definition-of-done-and-pr-checklist)
13. [Testing plan](#13-testing-plan)
14. [Defence preparation](#14-defence-preparation)

---

## 1. Team and ownership

Replace the names. Each member **owns** a module: they design it, build it, test it, and explain it at the oral defence. Owning does not mean working alone: ask for help early.

| Member | Name | Module | Requirements |
|---|---|---|---|
| 1 | _Alapani_ | Identity, security, role dashboards, vehicles, agent access control | FR-01 to FR-05, FR-18 to FR-20, BR-11 |
| 2 | _Ngalock_ | Car parks, spaces, pricing, manager dashboard, demo data | FR-06 to FR-08, FR-24, FR-26, BR-07, BR-08 |
| 3 | _Kana_ | Search, availability, reservations, expiry | FR-09 to FR-14, BR-01 to BR-06, BR-09, BR-10 |
| 4 | _SOB_ | Shared UI components, payments, notifications, reports, test infrastructure, documentation | FR-15, FR-16, FR-17 (payment part), FR-21, FR-22, FR-25 |

Review pairs (a cycle, so everybody reviews and is reviewed): **1 reviews 3, 3 reviews 4, 4 reviews 2, 2 reviews 1.**

Files that several people touch have **one owner**; others change them only through a small PR approved by the owner:

| File | Owner |
|---|---|
| `Program.cs`, `Parking.Web/Extensions/*` registration files | Member 1 |
| `Components/Layout/NavMenu.razor`, `MainLayout.razor` | Member 1 |
| `ApplicationDbContext.cs`, `Entities/*`, `Configurations/*` | The entity's module owner; the DbContext itself: Member 2 |
| `Components/Shared/*` | Member 4 |
| `README.md`, `CONTRIBUTING.md`, report | Member 4 |

## 2. Working agreement (Git)

**Branches**
- `main` always compiles, passes `dotnet test` and runs after a fresh clone. **Nobody pushes directly to `main`.** Enable branch protection (require a pull request and one approval).
- Work on short-lived branches: `feature/<module>-<what>` (for example `feature/vehicles-crud`) or `fix/<what>`. One branch per task in the lists below, living at most 2 to 3 days.

**Commits** (the Git history is graded: commit often, every member, from day 1)
- Small commits, present tense, starting with the requirement ID:
  `FR-11: auto-assign a free space on reservation`, `BR-01: reject overlapping reservations`, `chore: pin EF Core packages to 10.0.*`.
- Never commit secrets, `bin/`, `obj/`, `.db` files or connection strings.

**Daily routine**
```bash
git checkout main && git pull --rebase origin main     # every morning
git checkout -b feature/<module>-<what>
# ... work, commit often ...
git pull --rebase origin main                          # before opening the PR
dotnet build && dotnet test                            # must pass
git push -u origin feature/<module>-<what>
```
Then open a pull request.

**Pull requests**
- Small: ideally under 400 changed lines, one task per PR. Large PRs are not reviewed properly.
- The PR description lists the requirement IDs, what to click to test it, and any schema change.
- The reviewer (see the pairs above) answers **within one working day**: run the branch, read the code, approve or comment.
- Merge with **merge commit or rebase, not squash**, so each member's individual commits stay visible in the history.
- Delete the branch after the merge.

**Tracking**
- Create a GitHub Project board (columns: To do, In progress, In review, Done) with **one issue per requirement ID** (FR-01 ... FR-26). Assign each issue to its owner.
- Five-minute stand-up each day (or a chat message): what I did, what I do today, what blocks me.

## 3. Architecture and code rules

These rules keep four people's code consistent and make the code explainable at the defence.

**Layering**
- Blazor pages and components: UI only. They inject **services**, never `ApplicationDbContext`.
- `Parking.Services`: all business rules (BR-xx) live here, in services behind interfaces (`IReservationService`). Components contain no business logic.
- `Parking.Data`: entities, configurations, migrations, seeders.
- Services are registered in each member's own extension method (`AddIdentityModule`, `AddCarParkModule`, `AddReservationModule`, `AddBillingModule`) in `Parking.Web/Extensions/`. `Program.cs` calls the four methods once, so nobody edits the same lines.

**Conventions**
- `async`/`await` everywhere for I/O; method names end with `Async`.
- Roles: use the constants in `AppRoles` (`AppRoles.Manager`), never string literals. Protect each page with `@attribute [Authorize(Roles = AppRoles.Manager)]`.
- Time: store UTC. Inject `TimeProvider` instead of calling `DateTime.UtcNow`, so tests can control the clock. Display local time in the UI.
- Business rule violations: services throw `BusinessRuleException` with a clear message; the page catches it and shows the message. Unexpected exceptions are logged with `ILogger<T>` and shown as a friendly error.
- Validation: data annotations on the form models (`[Required]`, `[StringLength]`, `[Range]`) with `EditForm` and `DataAnnotationsValidator`, plus rule checks in the service. Never trust the UI alone.
- Lists (FR-26): every main list supports search, filter, sort and pagination, using `PagedResult<T>` and the shared `Pager` component from Member 4.
- Queries: LINQ with `AsNoTracking()` for read-only lists, `Include` only what is needed, filtering and paging **in the database**, never `ToList()` first.
- Security: never expose another user's data (check ownership in the service), never store a full card number, never put secrets in the repository.
- Naming: entities singular (`Reservation`), services `XxxService`, pages in `Components/Pages/<Module>/`, one component per file.
- UI: Bootstrap classes only, same button and form style on all pages, success and error messages through the shared alert/toast component.

## 4. Database and migration rules

Four people changing one schema is the most common source of broken builds. These rules are mandatory.

1. The **domain model is created once in Phase 0** (section 5), in a single migration, reviewed by everyone. After that, schema changes are small and announced in the team chat before you start.
2. A schema change is its own PR, labelled `schema`, approved by the owner of the entity and by Member 2 (owner of the DbContext).
3. Before adding a migration: `git pull --rebase origin main`, then `dotnet ef database update -p Parking.Data -s Parking.Web`, then add it:
   ```bash
   dotnet ef migrations add AddReservationCode -p Parking.Data -s Parking.Web -o Migrations
   ```
   One migration per PR, descriptive name.
4. **Never edit or delete a migration that is already on `main`.** If it is wrong, fix forward with a new migration.
5. Two open PRs that both add a migration will conflict, especially in `ApplicationDbContextModelSnapshot.cs`. **Never resolve the snapshot by hand.** The member who merges second does this:
   ```bash
   dotnet ef migrations remove -p Parking.Data -s Parking.Web   # removes your migration, restores the snapshot
   git pull --rebase origin main
   dotnet ef database update -p Parking.Data -s Parking.Web
   dotnet ef migrations add <SameName> -p Parking.Data -s Parking.Web -o Migrations
   ```
6. After each pull that contains migrations, run `dotnet ef database update`. If the app fails with "pending model changes" or a missing table, this is the first thing to try.
7. Seed data lives in seeders (`Parking.Data/Seed`), **not** in migrations. Seeders are idempotent: running them twice creates nothing twice.
8. Local database in a bad state? `dotnet ef database drop`, then `database update` (see README, destroys local data only).

## 5. Phase 0: shared foundation (days 1 to 2)

Everybody needs the same base before the modules can start. The tasks below run **in parallel**; the goal is a `main` branch with the full domain model, the contracts and the shared tools by the end of day 2.

| # | Task | Who | Output |
|---|---|---|---|
| 0.1 | Team session (2 hours): review the SRS, agree the ERD and the entity list, create the GitHub board and issues, set branch protection | All; Member 4 draws the final ERD | ERD image/diagram in `docs/` |
| 0.2 | Entities, enums, Fluent API configurations, DbSets, **one migration `DomainModel`**, plus the empty `DemoDataSeeder` | Member 2, with Member 3 as pair; reviewed by all | Domain model on `main` |
| 0.3 | `AppRoles` constants, extension-method files for the four modules, `Program.cs` wiring, remove the template pages (Counter, Weather) | Member 1 | Clean app skeleton |
| 0.4 | `BusinessRuleException`, `TimeProvider` registration | Member 3 | Shared exception and clock |
| 0.5 | `PagedResult<T>` and an `IQueryable` paging extension, then the shared components `Pager`, `SearchBox`, `SortHeader`, `ConfirmDialog`, alert/toast service | Member 4 | Reusable list tools (the **first PR to merge**, everybody needs it) |
| 0.6 | Test infrastructure: a helper that builds an `ApplicationDbContext` on SQLite in memory and seeds minimal data; PR template in `.github/` | Member 4 | Tests can be written from day 3 |
| 0.7 | Service **interfaces** and **stub implementations** (see section 6), merged early so other members can code against them | Each owner for their services | Contracts on `main` |

**Entities to model** (at least 8 required; the SRS lists 13): `Vehicle`, `ParkingLot`, `Level`, `ParkingSpace`, `SpaceType` (enum or table), `PricingRule`, `Reservation`, `Payment`, `Receipt`, `AccessLog`, `Notification`, `Subscription` (bonus), plus `ApplicationUser` which already exists.

Key constraints to include from the start: unique `Reservation.Code`, unique `Vehicle.Plate`, unique space number per level, required foreign keys, a check that `End > Start`, and an index on `Reservation (SpaceId, Start, End)` for the overlap query.

**Exit criteria for Phase 0:** `main` builds, a fresh clone runs following the README, the migration applies, all four roles can log in, and each member has a first branch started.

## 6. Service contracts between members

Modules depend on each other. To avoid waiting, the owner publishes the **interface plus a stub** (returns fixed values) in Phase 0 and replaces the stub with the real code in their own module. The signatures are indicative: the owner finalizes them in the interfaces PR, then they only change after warning the consumers.

| Interface | Owner | Key methods | Used by |
|---|---|---|---|
| `IVehicleService` | 1 | list my vehicles, add, update, delete, get by plate | 3 (booking), 1 (agent) |
| `IAccessService` | 1 | validate entry, validate exit, expected arrivals, vehicles inside | Agent pages |
| `IParkingLotService`, `ISpaceService` | 2 | paged lists, CRUD, generate spaces for a level | 3 (search), 2 (pages) |
| `IPricingService` | 2 | `CalculatePrice(spaceType, lot, start, end)` (BR-07), `CalculateOverstayFee(...)` (BR-08) | 3, 1 (exit), 4 |
| `IDashboardService` | 2 | occupancy per lot and hour, reservation count, revenue, no-show and cancellation rates | Manager dashboard |
| `IAvailabilityService` | 3 | count free spaces, find free spaces for a slot and vehicle type | Search, booking |
| `IReservationService` | 3 | create, extend, cancel, get mine, get by code, mark expired | Pages, 1 (agent), 4 |
| `IPaymentService` | 4 | start payment, check status, payment history, get receipt | 3 (booking), 1 (exit) |
| `IRefundService` | 4 | request refund, admin approval or rejection, check withdrawal status | 3 (cancellation), admin dashboard |
| `INotificationService` | 4 | notify a user, list, unread count, mark read | Everybody who triggers events |
| `IReportService` | 4 | revenue and reservation reports, CSV export | Manager |

**Typical call chain (reservation):** page → `IReservationService.CreateAsync` → checks rules with `IAvailabilityService` → price from `IPricingService` → payment through `IPaymentService` → `INotificationService` → saved in one transaction.

---

## 7. Member 1 ALAPANI: Identity, security, dashboards, vehicles, agent access

**Goal:** every page is protected, every role lands on its own dashboard and menu, drivers manage vehicles, agents control entries and exits.

**Week 1**

| Order | Branch | Work | Req. |
|---|---|---|---|
| 1 | `feature/app-skeleton` (Phase 0.3) | `AppRoles`, module extension methods, `Program.cs` wiring, remove template pages | |
| 2 | `feature/staff-admin` | Administrator pages: list users with search and paging, create a staff account with a role, change role, lock or unlock an account | FR-02, FR-26 |
| 3 | `feature/role-navigation` | `AuthorizeView` menu per role in `NavMenu`, `[Authorize(Roles = ...)]` on every page, access-denied page, `Home` redirects to the dashboard of the user's role, four dashboard shells (cards with links; statistics are added later) | FR-03 |
| 4 | `feature/profile` | Profile page with full name, phone, password change (extend the template's Manage pages), full name required at registration | FR-04, FR-01 |
| 5 | `feature/vehicles` | `IVehicleService` and pages: driver CRUD on own vehicles (plate, type), plate unique and validated, a driver never sees another driver's vehicles | FR-05 |

**Week 2**

| Order | Branch | Work | Req. |
|---|---|---|---|
| 6 | `feature/agent-entry` | `IAccessService.ValidateEntryAsync`: find the reservation by code or plate, accept only a Confirmed reservation inside its time window (BR-11), set InProgress, create the `AccessLog`, mark the space Occupied. Agent page with a code or plate input and a clear accepted or refused message | FR-18, BR-11 |
| 7 | `feature/agent-exit` | `ValidateExitAsync`: set exit time, compute overstay with `IPricingService.CalculateOverstayFee`, charge it through `IPaymentService`, set Completed, free the space | FR-19, FR-17 |
| 8 | `feature/agent-lists` | Expected arrivals today and vehicles currently inside, with search and paging | FR-20 |
| 9 | `feature/admin-dashboard` | Counts: users per role, car parks, reservations today | FR-03 |

**Week 3:** security review of the whole application (checklist below), then fixes and help others.

**Depends on:** Phase 0 domain model; `IReservationService` and the code format (Member 3); `IPricingService` (Member 2); `IPaymentService` (Member 4) for the exit fee. Until they are ready, work against the stubs.
**Provides to others:** `AppRoles`, the navigation, vehicle selection used by the booking flow, access logs used by the manager dashboard.

**Tests (minimum 4):** entry refused for an unconfirmed reservation, entry refused outside the time window, entry accepted and status set to InProgress, exit with and without overstay, plate uniqueness.

**Security checklist (week 3):** every page has an authorize attribute and no page is reachable by a wrong role (try each URL while logged in as another role); users can only read and change their own data; forms keep anti-forgery protection (default in Blazor forms); errors never show stack traces to the user; password policy and lockout verified; no secret in Git.

**Definition of done for the module:** all four roles log in and see only their menu; the agent can run a full entry and exit with a real reservation.

## 8. Member 2 NGALOCK: Car parks, spaces, pricing, manager dashboard

**Goal:** the manager configures car parks, spaces and prices; prices are computed correctly; the demo data makes the application demonstrable from the first start.

**Week 1**

| Order | Branch | Work | Req. |
|---|---|---|---|
| 1 | `feature/domain-model` (Phase 0.2) | Entities, configurations, DbSets, migration `DomainModel` | |
| 2 | `feature/car-parks` | `IParkingLotService` and pages (manager): CRUD for car parks (name, address, GPS coordinates, opening hours, number of levels) with search, filter by city, sort and pagination; validation (closing after opening, coordinates in range); levels managed inside a car park | FR-06, FR-26 |
| 3 | `feature/spaces` | `ISpaceService` and pages: CRUD for spaces (number, level, type, status), filters by level, type and status, and a "generate N spaces for this level" action with a numbering prefix; unique number per level | FR-07 |
| 4 | `feature/pricing-rules` | Pricing rule CRUD per car park and space type (hourly, daily, night rate, maximum daily price); only one rule per lot and type | FR-08 |
| 5 | `feature/pricing-service` | `IPricingService`: `CalculatePrice` (hourly, night rate, capped by the maximum daily price, BR-07) and `CalculateOverstayFee` (BR-08, per started hour). Write them as **pure, easily testable methods** and publish the real implementation by the end of week 1 | BR-07, BR-08 |
| 6 | `feature/demo-data` | Idempotent `DemoDataSeeder`: 2 or 3 car parks, several levels, spaces of every type, pricing rules, a few sample reservations (past, current, future) for the dashboard | |

**Week 2**

| Order | Branch | Work | Req. |
|---|---|---|---|
| 7 | `feature/manager-dashboard` | `IDashboardService` and page: occupancy per car park and per hour, number of reservations, revenue per period, no-show and cancellation rates, with a period filter. Simple visuals (tables, Bootstrap progress bars or inline SVG) are enough | FR-24 |
| 8 | `feature/manager-polish` | Manager navigation, links from the dashboard to the lists, empty states and error messages | |

**Week 3:** demo data review for the defence (realistic, clean), UI polish of the manager screens, help on the report (pricing and data model sections).

**Depends on:** Member 3's reservations and Member 4's payments for the dashboard statistics (use the seeded sample data first). **Provides:** car park and space data for search, and `IPricingService` for booking, exit and receipts.

**Tests (minimum 4):** hourly price, night rate, maximum daily cap across several days, overstay fee rounded up per started hour.

**Definition of done for the module:** a manager can create a car park with levels and spaces and a pricing rule, and the dashboard shows correct figures for the demo data.

## 9. Member 3 KANA: Search, availability, reservations, expiry

**Goal:** the core of the application. A driver finds a free space and reserves it, and **the system never allows a double booking**.

**Week 1**

| Order | Branch | Work | Req. |
|---|---|---|---|
| 1 | `feature/business-rule-exception` (Phase 0.4) | `BusinessRuleException`, `TimeProvider` registration | |
| 2 | `feature/availability-service` | `IAvailabilityService`: free spaces for a lot, slot and vehicle type. Overlap rule: two slots overlap when `existing.Start < requested.End && existing.End > requested.Start`, counting only Confirmed and InProgress reservations. Also checks opening hours (BR-02) and vehicle and space type compatibility (BR-03). **Write the unit tests first** | FR-10, BR-01 to BR-03 |
| 3 | `feature/search-page` | Driver search page: city, date, start and end time, vehicle type; result cards with free space count and price estimate from `IPricingService`; sort and filters | FR-09, FR-10 |

**Week 2**

| Order | Branch | Work | Req. |
|---|---|---|---|
| 4 | `feature/reservation-create` | `IReservationService.CreateAsync`: rules BR-01 to BR-05 inside a **transaction that re-checks the overlap just before saving** (two drivers booking at the same moment must not both succeed), automatic space assignment or manual choice, unique code generation, payment through `IPaymentService`, notification. Booking flow page: pick vehicle, slot, space (automatic, or a simple grid map by level showing free and taken spaces), summary with price, confirm and pay | FR-11, FR-13, BR-01 to BR-05 |
| 5 | `feature/my-reservations` | List of the driver's reservations (filter by status, sort, paging); detail page showing the code large (QR-style) and status | FR-13, FR-26 |
| 6 | `feature/reservation-change` | Extend (only if the space is free for the added period, BR-10) and cancel with the refund policy (BR-09) through `IRefundService.RequestAsync`; confirmation dialog | FR-12, BR-09, BR-10 |
| 7 | `feature/reservation-expiry` | `BackgroundService` that runs every minute and marks Confirmed reservations as Expired once `Start + tolerance` has passed (BR-06); tolerance configurable in `appsettings.json` (`Parking:ToleranceMinutes`, default 30); notification to the driver | FR-14, BR-06 |

**Refund handoff with Member 4:** In the reservation cancellation flow, use the
original successful payment ID and the reservation's UTC start when calling
`IRefundService.RequestAsync(userId, paymentId, reservationStartUtc)`. Call it
only for an accepted cancellation. The refund service calculates the amount and
queues it for administrator approval. It does not send money until an
administrator approves the request. Show the driver the policy and explain that
an approved refund may take time to arrive. Coordinate cancellation and refund
request persistence so a failed request can be retried without duplicate refunds.

**Week 3:** concurrency test (two parallel bookings of the last free space), performance check of the search query with the demo data, UI polish, help on the report (sequence diagrams and business rules).

**Depends on:** Phase 0 entities; `IPricingService` (Member 2); `IPaymentService` and `INotificationService` (Member 4); vehicles (Member 1). **Provides:** reservations and codes used by the agent (Member 1) and statistics (Member 2).

**Tests (minimum 8, this module carries the most business logic):** overlapping reservation rejected; adjacent slots accepted; outside opening hours rejected; incompatible vehicle and space type rejected; second active reservation for the same vehicle rejected; reservation in the past rejected; expiry after the tolerance delay; extension refused when the space is taken; refund amount by cancellation time.

**Definition of done for the module:** a driver searches, books, sees the code, extends and cancels; two simultaneous bookings never produce an overlap; unused reservations expire by themselves.

## 10. Member 4 SOB: Shared UI, payments, notifications, reports, docs

**Goal:** the tools everyone reuses, the money and message flows, the exports, and all documentation including the technical report.

**Week 1**

| Order | Branch | Work | Req. |
|---|---|---|---|
| 1 | `feature/shared-components` (Phase 0.5) | `PagedResult<T>`, paging extension, `Pager`, `SearchBox`, `SortHeader`, `ConfirmDialog`, alert/toast service. **Merge on day 1**, with a short usage example in the PR | FR-26 |
| 2 | `feature/test-infrastructure` (Phase 0.6) | SQLite in-memory `DbContext` factory for tests, PR template, a sample test others can copy | |
| 3 | `feature/notifications` | `INotificationService` and the `Notification` entity usage: create, list, unread count, mark as read; bell icon with the unread count in the layout (coordinate the layout change with Member 1) and a notifications page; messages for confirmation, upcoming end of reservation, overstay. Optional e-mail behind an `IEmailSender` interface (a console-logging implementation is enough) | FR-21, FR-22 |
| 4 | `feature/payments` | `IPaymentService` and pages: simulated card form with validation (Luhn check, valid expiry, CVV), **store only the last four digits**, payment history page, `Payment` and `Receipt` records; refund and extra-fee methods used by Members 3 and 1 | FR-15, FR-17 |

**Week 2**

| Order | Branch | Work | Req. |
|---|---|---|---|
| 5 | `feature/receipts` | Receipt page for each payment, printable (print stylesheet) and downloadable. For a PDF you may use a library; cite it in the report and check its licence | FR-16 |
| 6 | `feature/reports` | `IReportService` and a manager page: reservations and revenue per period and per car park, export to CSV (PDF if time allows) | FR-25 |
| 7 | `feature/integration-fixes` | Run the whole flow daily (register, search, book, pay, enter, exit), report and fix integration bugs | |

**Week 3:** technical report (maximum 15 pages, PDF): context, requirements analysis (use case diagram, user stories), architecture, ERD, implementation choices, test strategy, difficulties, contribution of each member. Update the README and SRS to the delivered state, check that **a fresh clone runs following the README**, prepare the demo script and the rehearsal schedule.

**Depends on:** reservation ids from Member 3 for payments. **Provides:** shared UI tools (everybody), payments and notifications (Members 1 and 3), exports (manager).

**Tests (minimum 3):** card validation (Luhn, expiry), refund amount, notification created for the right user. Member 4 also tracks the total test count and the traceability from requirement IDs to tests.

**Definition of done for the module:** every payment produces a receipt and a notification, exports open correctly, and the README works on a clean machine.

---

## 11. Integration calendar

| When | Goal | Integration point |
|---|---|---|
| **Days 1 to 2** | Phase 0 finished | Everything in section 5 merged on `main` |
| **Days 3 to 5** | Core CRUD per member: staff admin and navigation (1), car parks, spaces, pricing (2), availability and search (3), notifications and payments (4) | **Friday demo:** everybody pulls `main`, the README works, every role logs in, a manager creates a car park |
| **Week 2, Mon to Tue** | Reservation flow integrated: booking (3) with real pricing (2) and payment (4) | First complete booking from the UI |
| **Week 2, Wed** | Agent entry and exit (1) with real reservations and overstay fee | End-to-end: book, enter, exit, pay extra |
| **Week 2, Thu** | Dashboards, reports, receipts, expiry | Manager dashboard shows real data |
| **Week 2, Fri** | **Feature freeze**: all mandatory requirements (marked M in the SRS) work | Full run-through with all four test accounts |
| **Week 3, Mon** | Bonus features only if every mandatory feature works (REST API, SignalR, MAUI), otherwise bug fixing | |
| **Week 3, Tue to Thu** | Bug fixing, UI polish, report, README, rehearsal of the 15-minute demo, individual question practice | |
| **Week 3, Fri** | Final defence | Submission: repository link, ZIP, report PDF |

If a member is blocked or behind, say it **the same day** in the stand-up. Another member picks up a task, and the contribution is recorded in the report.

## 12. Definition of Done and PR checklist

A task is done only when all of the following are true. Copy this list into `.github/pull_request_template.md`.

```markdown
## What and why
Requirement IDs: FR-__ / BR-__

## How to test
1. ...

## Checklist
- [ ] Branch is up to date with main (git pull --rebase origin main) and builds without warnings I introduced
- [ ] dotnet test passes
- [ ] Business rules are in a service, not in the component
- [ ] Page has [Authorize(Roles = AppRoles.X)] and users only see their own data
- [ ] Form validation with clear messages; errors handled and logged
- [ ] List has search, filter, sort and pagination where relevant
- [ ] Unit tests added for the new business rules
- [ ] Schema change? migration added following CONTRIBUTING section 4, label "schema"
- [ ] No secrets, bin/obj or local files committed
- [ ] README or docs updated if setup or accounts changed
```

## 13. Testing plan

At least 10 unit tests are required. The plan below gives 25 or more, spread so that **every member writes tests for their own module** (graded individually in the Git history and defence).

| Owner | Tests |
|---|---|
| Member 3 | Overlap rejected, adjacent slots accepted, outside opening hours, incompatible vehicle and space type, second active reservation for the same vehicle, reservation in the past, expiry after tolerance, extension refused, refund by time, available count |
| Member 2 | Hourly price, night rate, maximum daily cap, overstay fee, pricing rule uniqueness |
| Member 1 | Entry refused (unconfirmed, outside window), entry accepted, exit with and without overstay, plate uniqueness |
| Member 4 | Card validation, refund amount, notification created, paging extension returns the right page and total |

Rules: tests are named `Method_Condition_ExpectedResult`, use the SQLite in-memory factory for database-dependent tests, and use a fake `TimeProvider` for anything that depends on time. A PR that adds a business rule without a test is not approved.

## 14. Defence preparation

At the oral defence (15 minutes of presentation, 10 minutes of questions) **every member presents a part and answers individual questions**; grades can differ between members according to the Git history and the answers.

- Each member must be able to explain, without notes, their module from the page to the database: which service handles the request, which business rules apply, which tables are involved.
- Everybody must understand the whole architecture (layers, dependency injection, Identity and roles, migrations) and be able to run the application and the tests.
- Swap explanations in rehearsal: each member explains a module of another member, so nobody depends on a single person.
- Prepare a demo script with the seeded accounts: driver books, agent validates entry and exit with an overstay, manager checks the dashboard, administrator creates a staff account.
- Any library, tutorial or generated code used must be cited in the report, and you must be able to explain it line by line. The code must be our own work.

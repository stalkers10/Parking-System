# Shared components

## Paging

Import `Parking.Services.Extensions` and `Parking.Services.Models` in the service.
Apply filters and a deterministic ordering before paging. Add a unique key as a
tie-breaker where needed.

```csharp
var page = await query.OrderBy(x => x.Name).ThenBy(x => x.Id)
    .ToPagedResultAsync(pageNumber, pageSize, cancellationToken);
```

Page numbers start at 1. An out-of-range page is clamped to the last page.
An empty result has page number 1 and zero total pages. Nonpositive page numbers
and sizes throw `ArgumentOutOfRangeException`.

In a Razor page, pass the result to the pager and reload when the page changes.

```razor
<Pager PageNumber="@page.PageNumber" TotalPages="@page.TotalPages"
       PageChanged="LoadPageAsync" />
```

## Other controls

- `SearchBox` raises `SearchRequested` with the trimmed search text or an empty
  string when cleared. Reset the page number when the search changes.
- `SortHeader` accepts a `Key`, `IsActive`, `Descending`, and
  `SortRequested`. Its child content is the column label.
- `ConfirmDialog` accepts `Visible`, `Title`, `Message`, `ConfirmText`, and
  `Responded`. The parent controls visibility and handles the response.
- Inject `Parking.Web.Services.AlertService` and call
  `Show(AlertKind.Success, "Saved.")` to display a dismissible alert in the
  layout. Alerts remain visible until dismissed.

## Database tests

Use `await using var factory = await TestDbContextFactory.CreateAsync();` and
`await using var context = factory.CreateContext();` in a test. Each factory
keeps an isolated SQLite in-memory database alive until disposal. The factory
uses `EnsureCreated` and does not apply SQL Server migrations.

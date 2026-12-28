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

- `LoadState` stands in for content that is not there yet. Give it a `Text` such
  as "vehicles". It shows grey lines while loading. With `Failed="true"` it shows
  the problem and a **Try again** button. `Hint` replaces the second sentence.
- `StatCard` shows a grey block while its `Value` is null. Pass "—" when loading failed.
- `Breadcrumbs` accepts `Parent`, `ParentHref` and `Current`. Use it on pages that
  are not in the menu, above the page header.
- `SearchBox` raises `SearchRequested` with the trimmed search text or an empty
  string when cleared. Reset the page number when the search changes.
- `SortHeader` accepts a `Key`, `IsActive`, `Descending`, and
  `SortRequested`. Its child content is the column label.
- `ConfirmDialog` accepts `Visible`, `Title`, `Message`, `ConfirmText`,
  `Danger`, and `Responded`. The parent controls visibility and handles the
  response. Set `Danger="true"` when the action deletes or blocks something.
- Inject `Parking.Web.Services.AlertService` and call
  `Show(AlertKind.Success, "Saved.")` to display a dismissible alert in the
  layout. An alert stays until it is dismissed or the next one replaces it.
- Put a table in `<div class="pk-table-box"><table class="table pk-table">` and give
  each cell a `data-label`. On narrow screens each row becomes a labelled block.
  Wrap the content of a cell in one element. Use `pk-num` for amounts. Copy the `role` attributes from `Vehicles.razor`.
- Show saved UTC times with `ToCameroonTime()` from `Parking.Services.Extensions`.

## Database tests

Use `await using var factory = await TestDbContextFactory.CreateAsync();` and
`await using var context = factory.CreateContext();` in a test. Each factory
keeps an isolated SQLite in-memory database alive until disposal. The factory
uses `EnsureCreated` and does not apply SQL Server migrations.

#!/usr/bin/env bash
# Creates the base UI of the Parking System: theme, layout, role-based navigation,
# shared placeholder components and one placeholder page per planned screen.
# Run from the solution root (the folder that contains ParkingSystem.sln or ParkingSystem.slnx), on a branch:
#   git checkout -b feature/base-ui && bash apply-base-ui.sh
set -euo pipefail

[ -f ParkingSystem.sln ] || [ -f ParkingSystem.slnx ] || { echo "Run this script from the solution root (ParkingSystem.sln or ParkingSystem.slnx not found)."; exit 1; }
WEB=Parking.Web
C="$WEB/Components"
mkdir -p "$WEB/wwwroot/css" "$C/Layout" "$C/Shared" "$C/Pages" Parking.Data

# ---------------------------------------------------------------- roles
cat > Parking.Data/AppRoles.cs <<'EOF'
namespace Parking.Data;

/// <summary>Role names used everywhere: [Authorize(Roles = AppRoles.Manager)], never string literals.</summary>
public static class AppRoles
{
    public const string Administrator = "Administrator";
    public const string Manager = "Manager";
    public const string Agent = "Agent";
    public const string Driver = "Driver";
}
EOF

# ---------------------------------------------------------------- theme
cat > "$WEB/wwwroot/css/parking-theme.css" <<'EOF'
/* Parking System theme. Palette sampled from the reference sneaker (cream, sand, beige, tan).
   Rule: use the --pk-* variables and the pk-* classes below, never hard-coded colors. */
:root{
  --pk-cream:#F7F3E8;      /* page background */
  --pk-ivory:#FCFAF4;      /* cards, top bar, form fields */
  --pk-sand:#EADFCF;       /* sidebar, table headers, soft panels */
  --pk-beige:#D9C9AE;      /* brand color: borders, brand mark, hover fills */
  --pk-tan:#C2A87D;        /* accent: highlights, placeholders, disabled buttons */
  --pk-brown:#7A5C34;      /* primary actions (white text, contrast 6.2) */
  --pk-brown-dark:#5F4527; /* hover and pressed state */
  --pk-ink:#3B3128;        /* text */
  --pk-muted:#6B5E50;      /* secondary text */
  --pk-greige:#CFC6B8;     /* neutral borders, inactive items */
  --pk-success:#5E7A5A;    /* free, paid, completed */
  --pk-warning:#E8C36A;    /* in progress, pending, reserved */
  --pk-danger:#A34F3A;     /* errors, occupied, overdue, cancel and delete */
  --pk-info:#4A6C7A;       /* confirmed, information */
  --pk-radius:14px;
  --pk-shadow:0 1px 2px rgba(59,49,40,.06),0 8px 24px rgba(59,49,40,.07);
  --bs-body-bg:var(--pk-cream);--bs-body-color:var(--pk-ink);--bs-border-color:var(--pk-greige);
  --bs-link-color:var(--pk-brown);--bs-link-hover-color:var(--pk-brown-dark);
  --bs-primary:var(--pk-brown);--bs-primary-rgb:122,92,52;
}
html,body{background:var(--pk-cream);color:var(--pk-ink);font-family:"Inter","Segoe UI",system-ui,-apple-system,Roboto,sans-serif}
h1{font-size:1.65rem;font-weight:650;letter-spacing:-.01em}
h2{font-size:1.25rem;font-weight:600}
a,.btn-link{color:var(--pk-brown)}
a:hover,.btn-link:hover{color:var(--pk-brown-dark)}
.text-muted,.muted{color:var(--pk-muted)!important}
code{color:var(--pk-brown-dark);background:var(--pk-sand);border-radius:6px;padding:1px 6px}

/* ---- buttons */
.btn{border-radius:10px;font-weight:550}
.btn-primary{background-color:var(--pk-brown);border-color:var(--pk-brown);color:#fff}
.btn-primary:hover,.btn-primary:focus,.btn-primary:active{background-color:var(--pk-brown-dark)!important;border-color:var(--pk-brown-dark)!important;color:#fff}
.btn-primary:disabled{background-color:var(--pk-tan);border-color:var(--pk-tan)}
.btn-outline-primary{color:var(--pk-brown);border-color:var(--pk-brown)}
.btn-outline-primary:hover{background-color:var(--pk-brown);border-color:var(--pk-brown);color:#fff}
.btn-secondary{background-color:var(--pk-sand);border-color:var(--pk-beige);color:var(--pk-ink)}
.btn-secondary:hover{background-color:var(--pk-beige);border-color:var(--pk-beige);color:var(--pk-ink)}
.btn-danger{background-color:var(--pk-danger);border-color:var(--pk-danger);color:#fff}
.btn:focus,.form-control:focus,.form-select:focus,.form-check-input:focus{box-shadow:0 0 0 .2rem rgba(194,168,125,.45);border-color:var(--pk-tan)}

/* ---- forms and validation */
.form-control,.form-select{background-color:var(--pk-ivory);border-color:var(--pk-greige);border-radius:10px}
.form-check-input:checked{background-color:var(--pk-brown);border-color:var(--pk-brown)}
.valid.modified:not([type=checkbox]){outline:1px solid var(--pk-success)}
.invalid{outline:1px solid var(--pk-danger)}
.validation-message{color:var(--pk-danger)}
.alert-success{background:#E6EEE3;border-color:#C5D6C0;color:#34502F}
.alert-warning{background:#FAF0D2;border-color:#EBD9A0;color:#5C4A12}
.alert-danger{background:#F4DED8;border-color:#E3B9AE;color:#6F3223}
.alert-info{background:#DEE8EC;border-color:#B9CCD4;color:#2F4A55}

/* ---- tables */
.table{--bs-table-bg:transparent;--bs-table-hover-bg:rgba(217,201,174,.25);border-color:var(--pk-sand)}
.table thead th{background:var(--pk-sand);color:var(--pk-muted);font-size:.8rem;letter-spacing:.04em;text-transform:uppercase;border-bottom:0}
.pagination .page-link{color:var(--pk-brown);border-color:var(--pk-greige);background:var(--pk-ivory)}
.pagination .active>.page-link{background:var(--pk-brown);border-color:var(--pk-brown);color:#fff}

/* ---- app shell */
.app-shell{display:flex;min-height:100vh}
.app-sidebar{width:264px;flex:0 0 264px;background:var(--pk-sand);border-right:1px solid var(--pk-beige);position:sticky;top:0;height:100vh;overflow-y:auto;padding:18px 14px;z-index:20}
.app-main{flex:1;min-width:0;display:flex;flex-direction:column}
.app-topbar{display:flex;align-items:center;gap:14px;height:60px;padding:0 24px;background:var(--pk-ivory);border-bottom:1px solid var(--pk-sand);position:sticky;top:0;z-index:10}
.topbar-title{flex:1;font-weight:600;color:var(--pk-muted)}
.topbar-user{font-size:.9rem;color:var(--pk-muted)}
.app-content{padding:28px 28px 64px;max-width:1280px;width:100%;margin:0 auto}
.menu-toggle{display:none;background:none;border:1px solid var(--pk-beige);border-radius:10px;padding:4px 10px;font-size:1.2rem;color:var(--pk-ink)}
.pk-bell{position:relative;display:inline-flex;color:var(--pk-ink)}
.pk-bell-count{position:absolute;top:-6px;right:-8px;background:var(--pk-danger);color:#fff;border-radius:999px;font-size:.65rem;padding:1px 5px}

.app-brand{display:flex;align-items:center;gap:12px;padding:4px 8px 14px}
.app-brand-mark{display:grid;place-items:center;width:40px;height:40px;border-radius:12px;background:var(--pk-beige);color:var(--pk-brown);font-weight:800;font-size:1.3rem;box-shadow:inset 0 0 0 2px var(--pk-tan)}
.app-brand-name{font-weight:700;line-height:1.05}
.app-brand-name small{display:block;font-weight:500;color:var(--pk-muted);font-size:.75rem}
.pk-nav-title{font-size:.7rem;letter-spacing:.09em;text-transform:uppercase;color:var(--pk-muted);margin:18px 10px 6px}
.pk-link{display:flex;align-items:center;gap:10px;width:100%;padding:9px 12px;border:0;border-radius:10px;background:none;color:var(--pk-ink);text-decoration:none;text-align:left;font:inherit}
.pk-link:hover{background:rgba(252,250,244,.65);color:var(--pk-ink)}
.pk-link.active{background:var(--pk-ivory);box-shadow:inset 3px 0 0 var(--pk-brown);font-weight:600}
.pk-link-user{color:var(--pk-muted);font-size:.85rem;word-break:break-all}
.pk-nav-bottom{margin-top:auto;padding-top:12px;border-top:1px solid var(--pk-beige)}
.app-sidebar{display:flex;flex-direction:column}

/* ---- building blocks */
.pk-page-header{display:flex;align-items:center;justify-content:space-between;gap:12px;margin-bottom:20px;flex-wrap:wrap}
.pk-page-header h1{margin:0}
.pk-card{background:var(--pk-ivory);border:1px solid var(--pk-sand);border-radius:var(--pk-radius);box-shadow:var(--pk-shadow);padding:20px}
.pk-grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(210px,1fr));gap:16px}
.pk-stat{background:var(--pk-ivory);border:1px solid var(--pk-sand);border-radius:var(--pk-radius);box-shadow:var(--pk-shadow);padding:16px 18px;border-top:4px solid var(--pk-tan)}
.pk-stat-title{color:var(--pk-muted);font-size:.8rem;text-transform:uppercase;letter-spacing:.05em}
.pk-stat-value{font-size:1.9rem;font-weight:700;line-height:1.2}
.pk-stat-hint{color:var(--pk-muted);font-size:.8rem}
.pk-placeholder{border:2px dashed var(--pk-tan);border-radius:var(--pk-radius);background:repeating-linear-gradient(135deg,var(--pk-ivory),var(--pk-ivory) 14px,var(--pk-cream) 14px,var(--pk-cream) 28px);padding:22px}
.pk-placeholder .pk-tag{display:inline-block;background:var(--pk-warning);color:var(--pk-ink);border-radius:999px;padding:2px 10px;font-size:.7rem;font-weight:700;letter-spacing:.06em}
.pk-placeholder dl{display:grid;grid-template-columns:max-content 1fr;gap:4px 14px;margin:12px 0 0;font-size:.9rem}
.pk-placeholder dt{color:var(--pk-muted);font-weight:500}
.pk-placeholder dd{margin:0}

/* ---- status badges: always use these for statuses (see CONTRIBUTING) */
.pk-badge{display:inline-block;border-radius:999px;padding:2px 10px;font-size:.78rem;font-weight:600;border:1px solid transparent}
.pk-badge--success{background:#E1EBDE;color:#34502F;border-color:#C5D6C0}
.pk-badge--warning{background:#FAF0D2;color:#5C4A12;border-color:#EBD9A0}
.pk-badge--danger{background:#F4DED8;color:#6F3223;border-color:#E3B9AE}
.pk-badge--info{background:#DEE8EC;color:#2F4A55;border-color:#B9CCD4}
.pk-badge--neutral{background:var(--pk-sand);color:var(--pk-muted);border-color:var(--pk-greige)}

/* ---- error banner */
#blazor-error-ui{background:#FAF0D2;color:var(--pk-ink);border-top:2px solid var(--pk-warning);bottom:0;box-shadow:0 -1px 2px rgba(0,0,0,.2);display:none;left:0;padding:.6rem 1.25rem .7rem;position:fixed;width:100%;z-index:1000}
#blazor-error-ui .dismiss{cursor:pointer;position:absolute;right:.75rem;top:.5rem}

/* ---- small screens */
@media (max-width:991.98px){
  .menu-toggle{display:inline-block}
  .app-sidebar{position:fixed;left:0;top:0;transform:translateX(-100%);transition:transform .2s ease;box-shadow:var(--pk-shadow)}
  .menu-open .app-sidebar{transform:none}
  .app-topbar{padding:0 14px}
  .app-content{padding:20px 14px 56px}
}
EOF

# ---------------------------------------------------------------- layout
cat > "$C/Layout/MainLayout.razor" <<'EOF'
@inherits LayoutComponentBase

<div class="app-shell @(menuOpen ? "menu-open" : "")">
    <aside class="app-sidebar">
        <NavMenu OnNavigate="CloseMenu" />
    </aside>

    <div class="app-main">
        <header class="app-topbar">
            <button class="menu-toggle" type="button" aria-label="Toggle menu" @onclick="ToggleMenu">&#9776;</button>
            <span class="topbar-title">Online Parking Reservation</span>
            <AuthorizeView>
                <Authorized>
                    <NotificationBell />
                    <span class="topbar-user">@context.User.Identity?.Name</span>
                </Authorized>
            </AuthorizeView>
        </header>

        <main class="app-content">
            @Body
        </main>
    </div>
</div>

<div id="blazor-error-ui" data-nosnippet>
    An unhandled error has occurred.
    <a href="." class="reload">Reload</a>
    <span class="dismiss">&#10005;</span>
</div>

@code {
    private bool menuOpen;
    private void ToggleMenu() => menuOpen = !menuOpen;
    private void CloseMenu() => menuOpen = false;
}
EOF

cat > "$C/Layout/NavMenu.razor" <<'EOF'
@implements IDisposable
@inject NavigationManager NavigationManager

<div class="app-brand">
    <span class="app-brand-mark">P</span>
    <span class="app-brand-name">Parking<small>Reservation System</small></span>
</div>

<nav @onclick="() => OnNavigate.InvokeAsync()">
    <NavLink class="pk-link" href="" Match="NavLinkMatch.All">Home</NavLink>

    <AuthorizeView Roles="@AppRoles.Driver">
        <div class="pk-nav-title">Driver</div>
        <NavLink class="pk-link" href="driver" Match="NavLinkMatch.All">Dashboard</NavLink>
        <NavLink class="pk-link" href="driver/search">Find a space</NavLink>
        <NavLink class="pk-link" href="driver/reservations">My reservations</NavLink>
        <NavLink class="pk-link" href="driver/vehicles">My vehicles</NavLink>
        <NavLink class="pk-link" href="driver/payments">Payments and receipts</NavLink>
    </AuthorizeView>

    <AuthorizeView Roles="@AppRoles.Agent">
        <div class="pk-nav-title">Agent</div>
        <NavLink class="pk-link" href="agent" Match="NavLinkMatch.All">Dashboard</NavLink>
        <NavLink class="pk-link" href="agent/entry">Entry validation</NavLink>
        <NavLink class="pk-link" href="agent/exit">Exit validation</NavLink>
        <NavLink class="pk-link" href="agent/arrivals">Expected arrivals</NavLink>
        <NavLink class="pk-link" href="agent/inside">Vehicles inside</NavLink>
    </AuthorizeView>

    <AuthorizeView Roles="@AppRoles.Manager">
        <div class="pk-nav-title">Manager</div>
        <NavLink class="pk-link" href="manager" Match="NavLinkMatch.All">Dashboard</NavLink>
        <NavLink class="pk-link" href="manager/car-parks">Car parks</NavLink>
        <NavLink class="pk-link" href="manager/spaces">Spaces</NavLink>
        <NavLink class="pk-link" href="manager/pricing">Pricing rules</NavLink>
        <NavLink class="pk-link" href="manager/reports">Reports</NavLink>
    </AuthorizeView>

    <AuthorizeView Roles="@AppRoles.Administrator">
        <div class="pk-nav-title">Administration</div>
        <NavLink class="pk-link" href="admin" Match="NavLinkMatch.All">Dashboard</NavLink>
        <NavLink class="pk-link" href="admin/users">Users and staff</NavLink>
    </AuthorizeView>

    <AuthorizeView>
        <Authorized>
            <NavLink class="pk-link" href="notifications">Notifications</NavLink>
        </Authorized>
    </AuthorizeView>
</nav>

<div class="pk-nav-bottom">
    <AuthorizeView>
        <Authorized>
            <NavLink class="pk-link" href="Account/Manage">Profile</NavLink>
            <div class="pk-link pk-link-user">@context.User.Identity?.Name</div>
            <form action="Account/Logout" method="post">
                <AntiforgeryToken />
                <input type="hidden" name="ReturnUrl" value="@currentUrl" />
                <button type="submit" class="pk-link">Logout</button>
            </form>
        </Authorized>
        <NotAuthorized>
            <NavLink class="pk-link" href="Account/Login">Login</NavLink>
            <NavLink class="pk-link" href="Account/Register">Register</NavLink>
        </NotAuthorized>
    </AuthorizeView>
</div>

@code {
    [Parameter] public EventCallback OnNavigate { get; set; }

    private string? currentUrl;

    protected override void OnInitialized()
    {
        currentUrl = NavigationManager.ToBaseRelativePath(NavigationManager.Uri);
        NavigationManager.LocationChanged += OnLocationChanged;
    }

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e)
    {
        currentUrl = NavigationManager.ToBaseRelativePath(e.Location);
        StateHasChanged();
    }

    public void Dispose() => NavigationManager.LocationChanged -= OnLocationChanged;
}
EOF

# ---------------------------------------------------------------- shared components
cat > "$C/Shared/PagePlaceholder.razor" <<'EOF'
<div class="pk-placeholder">
    <span class="pk-tag">PLACEHOLDER</span>
    <h2 class="mt-2 mb-1">@Title</h2>
    @if (!string.IsNullOrWhiteSpace(Description))
    {
        <p class="muted mb-0">@Description</p>
    }
    <dl>
        <dt>Owner</dt><dd>@Owner</dd>
        <dt>Requirements</dt><dd>@Requirements</dd>
        <dt>Branch</dt><dd><code>@Branch</code></dd>
        <dt>To do</dt><dd>Delete this component from the page file and build the real screen there.</dd>
    </dl>
    @ChildContent
</div>

@code {
    [Parameter] public string Title { get; set; } = "";
    [Parameter] public string Owner { get; set; } = "";
    [Parameter] public string Requirements { get; set; } = "";
    [Parameter] public string Branch { get; set; } = "";
    [Parameter] public string? Description { get; set; }
    [Parameter] public RenderFragment? ChildContent { get; set; }
}
EOF

cat > "$C/Shared/StatCard.razor" <<'EOF'
<div class="pk-stat">
    <div class="pk-stat-title">@Title</div>
    <div class="pk-stat-value">@Value</div>
    @if (!string.IsNullOrWhiteSpace(Hint))
    {
        <div class="pk-stat-hint">@Hint</div>
    }
</div>

@code {
    [Parameter] public string Title { get; set; } = "";
    [Parameter] public string Value { get; set; } = "";
    [Parameter] public string? Hint { get; set; }
}
EOF

cat > "$C/Shared/NotificationBell.razor" <<'EOF'
@* PLACEHOLDER owned by Member 4 (feature/notifications, FR-21): replace with the unread counter. *@
<a href="notifications" class="pk-bell" title="Notifications" aria-label="Notifications">
    <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
        <path d="M6 8a6 6 0 1 1 12 0c0 7 3 8 3 8H3s3-1 3-8" />
        <path d="M10.3 20a1.9 1.9 0 0 0 3.4 0" />
    </svg>
</a>
EOF

# ---------------------------------------------------------------- imports and stylesheet link
IMPORTS="$C/_Imports.razor"
add_using() { grep -qF "$1" "$IMPORTS" || printf '\n%s\n' "$1" >> "$IMPORTS"; }
add_using "@using Microsoft.AspNetCore.Authorization"
add_using "@using Parking.Data"
add_using "@using Parking.Web.Components.Shared"

APP="$C/App.razor"
if ! grep -q "parking-theme.css" "$APP"; then
  if grep -q 'styles\.css' "$APP"; then
    sed -i '/styles\.css/a\    <link rel="stylesheet" href="css/parking-theme.css" />' "$APP"
  else
    echo "WARNING: add <link rel=\"stylesheet\" href=\"css/parking-theme.css\" /> to the <head> of $APP"
  fi
fi

# ---------------------------------------------------------------- remove template demo files and scoped styles
rm -f "$C/Pages/Counter.razor" "$C/Pages/Weather.razor" "$C/Pages/Auth.razor" \
      "$C/Layout/MainLayout.razor.css" "$C/Layout/NavMenu.razor.css"

# ---------------------------------------------------------------- helpers to write placeholder pages
page() { # file route role title owner requirements branch description  (role "" = any signed-in user)
  local attr="[Authorize]"; [ -n "$3" ] && attr="[Authorize(Roles = AppRoles.$3)]"
  mkdir -p "$(dirname "$1")"
  cat > "$1" <<EOP
@page "$2"
@attribute $attr

<PageTitle>$4</PageTitle>

<div class="pk-page-header"><h1>$4</h1></div>

<PagePlaceholder Title="$4" Owner="$5" Requirements="$6" Branch="$7" Description="$8" />
EOP
}

dash() { # file route role title owner requirements branch "Title|Hint;Title|Hint"
  local cards="" s; local -a S
  IFS=';' read -ra S <<< "$8"
  for s in "${S[@]}"; do cards+="    <StatCard Title=\"${s%%|*}\" Value=\"—\" Hint=\"${s#*|}\" />"$'\n'; done
  mkdir -p "$(dirname "$1")"
  cat > "$1" <<EOP
@page "$2"
@attribute [Authorize(Roles = AppRoles.$3)]

<PageTitle>$4</PageTitle>

<div class="pk-page-header"><h1>$4</h1></div>

<div class="pk-grid mb-4">
$cards</div>

<PagePlaceholder Title="Dashboard content" Owner="$5" Requirements="$6" Branch="$7" Description="Shortcuts and statistics for this role. Replace the placeholder cards with real data." />
EOP
}

P="$C/Pages"

# Home: landing for visitors, redirect to the role dashboard for signed-in users
cat > "$P/Home.razor" <<'EOF'
@page "/"
@inject AuthenticationStateProvider AuthProvider
@inject NavigationManager Navigation

<PageTitle>Parking System</PageTitle>

<AuthorizeView>
    <Authorized>
        <p class="muted">Opening your dashboard...</p>
    </Authorized>
    <NotAuthorized>
        <div class="pk-card" style="max-width:720px">
            <h1>Find and reserve a parking space</h1>
            <p class="muted">Search car parks, reserve a space for your time slot, pay online and enter with your reservation code.</p>
            <a class="btn btn-primary me-2" href="Account/Login">Login</a>
            <a class="btn btn-secondary" href="Account/Register">Create an account</a>
        </div>
    </NotAuthorized>
</AuthorizeView>

@code {
    protected override async Task OnInitializedAsync()
    {
        var user = (await AuthProvider.GetAuthenticationStateAsync()).User;
        if (user.Identity?.IsAuthenticated != true) return;

        var target =
            user.IsInRole(AppRoles.Administrator) ? "admin" :
            user.IsInRole(AppRoles.Manager) ? "manager" :
            user.IsInRole(AppRoles.Agent) ? "agent" :
            "driver";
        Navigation.NavigateTo(target, replace: true);
    }
}
EOF

# ---------------------------------------------------------------- administrator (Member 1)
dash "$P/Admin/AdminDashboard.razor" "/admin" Administrator "Administrator dashboard" "Member 1" "FR-03" "feature/admin-dashboard" "Users|Count per role;Car parks|Registered car parks;Reservations today|All car parks"
page "$P/Admin/Users.razor" "/admin/users" Administrator "Users and staff" "Member 1" "FR-02, FR-26" "feature/staff-admin" "List users, create staff accounts with a role, change roles, lock or unlock accounts."

# ---------------------------------------------------------------- manager (Members 2 and 4)
dash "$P/Manager/ManagerDashboard.razor" "/manager" Manager "Manager dashboard" "Member 2" "FR-24" "feature/manager-dashboard" "Occupancy|Per car park and hour;Reservations|Selected period;Revenue|Selected period;Cancellations|No-show and cancellation rates"
page "$P/Manager/CarParks.razor" "/manager/car-parks" Manager "Car parks" "Member 2" "FR-06, FR-26" "feature/car-parks" "CRUD on car parks and levels with search, city filter, sorting and pagination."
page "$P/Manager/Spaces.razor" "/manager/spaces" Manager "Spaces" "Member 2" "FR-07" "feature/spaces" "CRUD on spaces (number, level, type, status) and generation of spaces for a level."
page "$P/Manager/PricingRules.razor" "/manager/pricing" Manager "Pricing rules" "Member 2" "FR-08" "feature/pricing-rules" "Hourly, daily, night rate and maximum daily price per car park and space type."
page "$P/Manager/Reports.razor" "/manager/reports" Manager "Reports" "Member 4" "FR-25" "feature/reports" "Reservations and revenue per period and car park, with CSV export."

# ---------------------------------------------------------------- driver (Members 1, 3, 4)
dash "$P/Driver/DriverDashboard.razor" "/driver" Driver "My dashboard" "Member 1" "FR-03" "feature/role-navigation" "Active reservations|Upcoming and in progress;My vehicles|Registered vehicles;Notifications|Unread"
page "$P/Driver/Search.razor" "/driver/search" Driver "Find a space" "Member 3" "FR-09, FR-10" "feature/search-page" "Search by city, date, start and end time and vehicle type; show free spaces and a price estimate."
page "$P/Driver/Book.razor" "/driver/book" Driver "Reserve a space" "Member 3" "FR-11, FR-13" "feature/reservation-create" "Choose vehicle and slot, automatic or manual space (grid map), confirm and pay."
page "$P/Driver/Reservations.razor" "/driver/reservations" Driver "My reservations" "Member 3" "FR-12, FR-13" "feature/my-reservations" "List with status filter, reservation code, extend and cancel."
page "$P/Driver/Vehicles.razor" "/driver/vehicles" Driver "My vehicles" "Member 1" "FR-05" "feature/vehicles" "Manage your vehicles: licence plate and type."
page "$P/Driver/Payments.razor" "/driver/payments" Driver "Payments and receipts" "Member 4" "FR-15, FR-16" "feature/payments" "Simulated payment, payment history and printable receipts."

# ---------------------------------------------------------------- agent (Member 1)
dash "$P/Agent/AgentDashboard.razor" "/agent" Agent "Agent dashboard" "Member 1" "FR-20" "feature/agent-lists" "Expected arrivals|Today;Vehicles inside|Right now"
page "$P/Agent/Entry.razor" "/agent/entry" Agent "Entry validation" "Member 1" "FR-18, BR-11" "feature/agent-entry" "Enter a reservation code or licence plate; accept or refuse the entry."
page "$P/Agent/Exit.razor" "/agent/exit" Agent "Exit validation" "Member 1" "FR-19, FR-17" "feature/agent-exit" "Register the exit, compute the overstay fee and release the space."
page "$P/Agent/Arrivals.razor" "/agent/arrivals" Agent "Expected arrivals" "Member 1" "FR-20" "feature/agent-lists" "Reservations expected today, with search and pagination."
page "$P/Agent/Inside.razor" "/agent/inside" Agent "Vehicles inside" "Member 1" "FR-20" "feature/agent-lists" "Vehicles currently inside the car park."

# ---------------------------------------------------------------- any signed-in user (Member 4)
page "$P/Notifications.razor" "/notifications" "" "Notifications" "Member 4" "FR-21" "feature/notifications" "In-app notifications with read and unread state."

echo "Base UI created. Next: dotnet build, then dotnet run --project Parking.Web"

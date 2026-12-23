using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Parking.Web.Components;
using Parking.Web.Components.Account;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Data.Seed;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddScoped<Parking.Web.Services.AlertService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<Parking.Services.Interfaces.INotificationService, Parking.Services.Implementations.NotificationService>();
var camPayOptions = builder.Configuration.GetSection("CamPay").Get<Parking.Services.Payments.CamPayOptions>() ?? new();
builder.Services.AddSingleton(camPayOptions);
builder.Services.AddHttpClient<Parking.Services.Payments.ICamPayClient, Parking.Services.Payments.CamPayClient>(client =>
{
    client.BaseAddress = new Uri(camPayOptions.Live ? "https://www.campay.net/" : "https://demo.campay.net/");
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddScoped<Parking.Services.Interfaces.IPaymentService, Parking.Services.Implementations.PaymentService>();
builder.Services.AddHostedService<Parking.Web.Services.PaymentReconciliationWorker>();
builder.Services.AddScoped<Parking.Services.Interfaces.IReportService, Parking.Services.Implementations.ReportService>();
builder.Services.AddSingleton(builder.Configuration.GetSection("RefundPolicy").Get<Parking.Services.Implementations.RefundPolicy>() ?? new());
builder.Services.AddScoped<Parking.Services.Interfaces.IRefundService, Parking.Services.Implementations.RefundService>();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<IdentityRedirectManager>();
builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();

builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    })
    .AddIdentityCookies();

    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
    
    builder.Services.AddDbContextFactory<ApplicationDbContext>(options =>
        options.UseSqlServer(connectionString, b => b.MigrationsAssembly("Parking.Data")));
builder.Services.AddDatabaseDeveloperPageExceptionFilter();

builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;
        options.User.RequireUniqueEmail = true;
        
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

builder.Services.AddSingleton<IEmailSender<ApplicationUser>, IdentityNoOpEmailSender>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    await IdentitySeeder.SeedAsync(scope.ServiceProvider);
}
// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapGet("/driver/receipts/{paymentId:guid}/download", async (
    Guid paymentId, System.Security.Claims.ClaimsPrincipal user,
    Parking.Services.Interfaces.IPaymentService payments, CancellationToken cancellationToken) =>
{
    var userId = user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
    if (userId is null) return Results.NotFound();
    var payment = await payments.GetAsync(userId, paymentId, cancellationToken);
    if (payment?.ReceiptId is null || payment.Status != Parking.Data.Entities.PaymentStatus.Succeeded)
        return Results.NotFound();
    var pdf = Parking.Services.Implementations.ReceiptPdf.Create(payment);
    return Results.File(pdf, "application/pdf", $"receipt-{payment.ReceiptId}.pdf");
}).RequireAuthorization(policy => policy.RequireRole(AppRoles.Driver));

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// Add additional endpoints required by the Identity /Account Razor components.
app.MapAdditionalIdentityEndpoints();

app.Run();

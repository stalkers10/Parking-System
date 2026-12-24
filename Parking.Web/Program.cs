using Microsoft.EntityFrameworkCore;
using Parking.Web.Components;
using Parking.Web.Extensions;
using Parking.Data;
using Parking.Data.Seed;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddScoped<Parking.Web.Services.AlertService>();
builder.Services.AddSingleton(TimeProvider.System);

    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
    
    builder.Services.AddDbContextFactory<ApplicationDbContext>(options =>
        options.UseSqlServer(connectionString, b => b.MigrationsAssembly("Parking.Data")));
builder.Services.AddDatabaseDeveloperPageExceptionFilter();

builder.Services.AddIdentityModule();
builder.Services.AddCarParkModule();
builder.Services.AddReservationModule();
builder.Services.AddBillingModule(builder.Configuration, builder.Environment.IsDevelopment());

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    await IdentitySeeder.SeedAsync(scope.ServiceProvider, includeTestAccounts: app.Environment.IsDevelopment());
}
// Configure the HTTP request pipeline.
// Also in Development: users never see exception details, which include login cookies. The console logs them.
app.UseExceptionHandler("/Error", createScopeForErrors: true);
if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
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
    return Results.File(pdf, "application/pdf", $"receipt-{payment.ReceiptNumber}.pdf");
}).RequireAuthorization(policy => policy.RequireRole(AppRoles.Driver));

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// Add additional endpoints required by the Identity /Account Razor components.
app.MapAdditionalIdentityEndpoints();

app.Run();

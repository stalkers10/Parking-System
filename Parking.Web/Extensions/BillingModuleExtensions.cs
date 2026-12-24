using Parking.Services.Implementations;
using Parking.Services.Interfaces;
using Parking.Services.Payments;
using Parking.Web.Services;

namespace Parking.Web.Extensions;

public static class BillingModuleExtensions
{
    public static IServiceCollection AddBillingModule(this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        services.AddScoped<INotificationService, NotificationService>();
        var camPayOptions = configuration.GetSection("CamPay").Get<CamPayOptions>() ?? new();
        services.AddSingleton(camPayOptions);
        if (isDevelopment && !camPayOptions.Live && string.IsNullOrWhiteSpace(camPayOptions.AppUsername))
        {
            services.AddSingleton<ICamPayClient, SimulatedCamPayClient>();
        }
        else
        {
            services.AddHttpClient<ICamPayClient, CamPayClient>(client =>
            {
                client.BaseAddress = new Uri(camPayOptions.Live ? "https://www.campay.net/" : "https://demo.campay.net/");
                client.Timeout = TimeSpan.FromSeconds(30);
            });
        }
        services.AddScoped<IPaymentService, PaymentService>();
        services.AddHostedService<PaymentReconciliationWorker>();
        services.AddScoped<IReportService, ReportService>();
        services.AddSingleton(configuration.GetSection("RefundPolicy").Get<RefundPolicy>() ?? new());
        services.AddScoped<IRefundService, RefundService>();

        return services;
    }
}

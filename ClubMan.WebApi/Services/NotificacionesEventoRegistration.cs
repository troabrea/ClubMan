using Hangfire;

namespace ClubMan.WebApi.Services;

public static class NotificacionesEventoRegistration
{
    public const string JobId = "notificar-solicitudes-evento";

    public static IServiceCollection AddNotificacionesEvento(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<EmailSettings>(configuration.GetSection("EmailSettings"));
        services.AddScoped<IMyEmailService, MyEmailService>();
        services.AddScoped<EmailSenderService>();
        services.AddScoped<SolicitudEventoService>();
        services.AddScoped<ProcesadorNotificacionesEvento>();
        return services;
    }

    public static void RegisterNotificacionesEventoJob(this WebApplication app)
    {
        app.Services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<ProcesadorNotificacionesEvento>(JobId,
            service => service.ProcesarPendientesAsync(CancellationToken.None), "* * * * *",
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
    }
}

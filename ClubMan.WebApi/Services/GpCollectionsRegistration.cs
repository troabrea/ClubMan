using Hangfire;
using Microsoft.Extensions.Options;

namespace ClubMan.WebApi.Services;

public static class GpCollectionsRegistration
{
    public const string JobId = "gp-integrar-cobros";

    public static IServiceCollection AddGpCollections(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<GpCollectionsOptions>()
            .Bind(configuration.GetSection(GpCollectionsOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(options => !options.Enabled ||
                (Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri) &&
                 (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
                 string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)),
                "GpCollections:BaseUrl must be an absolute HTTP(S) URL without a query or fragment when enabled.")
            .Validate(options => !options.Enabled || !string.IsNullOrWhiteSpace(options.Cron),
                "GpCollections:Cron is required when enabled.")
            .ValidateOnStart();

        services.AddHttpClient<GpCollectionsClient>((provider, client) =>
        {
            var options = provider.GetRequiredService<IOptions<GpCollectionsOptions>>().Value;
            if (options.Enabled)
            {
                client.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
                client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
            }
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddScoped<CobrosGpIntegrationService>();
        return services;
    }

    public static void RegisterGpCollectionsJob(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<IOptions<GpCollectionsOptions>>().Value;
        var jobs = app.Services.GetRequiredService<IRecurringJobManager>();
        if (!options.Enabled)
        {
            jobs.RemoveIfExists(JobId);
            return;
        }

        // Registration happens on every startup because Hangfire storage is in memory.
        jobs.AddOrUpdate<CobrosGpIntegrationService>(JobId,
            service => service.IntegratePendingAsync(CancellationToken.None), options.Cron,
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
    }
}

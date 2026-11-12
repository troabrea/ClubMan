using ClubMan.WebApi.Model;
using ClubMan.WebApi.Services;
using Hangfire;
using Hangfire.MemoryStorage;
using Hangfire.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ClubMan.Access.Tests;

public class EventNotificationRegistrationTests
{
    [Fact]
    public async Task Startup_registers_one_recoverable_job_and_resolves_mail_services()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        ((IConfigurationBuilder)builder.Configuration).Sources.Clear();
        builder.Services.AddDbContext<ClubManContext>(options => options.UseSqlite("Data Source=:memory:"));
        builder.Services.AddHangfire(config => config.UseMemoryStorage());
        builder.Services.AddNotificacionesEvento(builder.Configuration);
        await using var app = builder.Build();
        app.RegisterNotificacionesEventoJob();
        app.RegisterNotificacionesEventoJob();
        using var connection = app.Services.GetRequiredService<JobStorage>().GetConnection();
        var job = Assert.Single(connection.GetRecurringJobs().Where(x => x.Id == NotificacionesEventoRegistration.JobId));
        Assert.Equal("* * * * *", job.Cron);
        Assert.Equal(TimeZoneInfo.Utc.Id, job.TimeZoneId);
        Assert.Equal(typeof(ProcesadorNotificacionesEvento), job.Job.Type);
        using var scope = app.Services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<EmailSenderService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<SolicitudEventoService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ProcesadorNotificacionesEvento>());
        Assert.Equal("coordinadoradeeventos@clubnautico.com.do",
            scope.ServiceProvider.GetRequiredService<IMyEmailService>().EmailSettings.EventsRecipient);
        app.Services.GetRequiredService<IRecurringJobManager>().RemoveIfExists(NotificacionesEventoRegistration.JobId);
    }
}

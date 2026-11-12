using System.Net;
using System.Text;
using System.Text.Json;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using ClubMan.WebApi.Services;
using Hangfire;
using Hangfire.MemoryStorage;
using Hangfire.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace ClubMan.WebApi.Tests;

public class CobrosGpIntegrationTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly SaveFailureContext _db;
    private readonly RecordingHandler _handler = new();
    private readonly RecordingLogger _logger = new();
    private readonly HttpClient _httpClient;
    private readonly GpCollectionsOptions _options = new() { Enabled = true };

    public CobrosGpIntegrationTests()
    {
        _connection.Open();
        _db = new SaveFailureContext(ContextOptions());
        // External tables exist independently of EF migrations, just as in production.
        _db.Database.ExecuteSqlRaw(@"
            CREATE TABLE CobroParaERP (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                CustomerNumber TEXT, DocumentNumber TEXT, CollectionDate TEXT NOT NULL,
                Amount TEXT NOT NULL, BatchId TEXT, CheckbookId TEXT,
                ReceiptType INTEGER NOT NULL, CheckNumber TEXT, Description TEXT,
                ErpStatus INTEGER NOT NULL DEFAULT 0, DocXML TEXT, ErrorText TEXT);
            CREATE TABLE CobroAplicacionParaERP (
                Id INTEGER PRIMARY KEY AUTOINCREMENT, CobroParaERPId INTEGER NOT NULL,
                InvoiceNumber TEXT, Amount TEXT NOT NULL,
                FOREIGN KEY (CobroParaERPId) REFERENCES CobroParaERP (Id));");
        _httpClient = new HttpClient(_handler) { BaseAddress = new Uri("http://localhost:5001/") };
    }

    [Fact]
    public async Task SendsExactContractWithDetailsAndPersistsSuccess()
    {
        Seed(Collection(1));

        await Service().IntegratePendingAsync(CancellationToken.None);

        Assert.Equal(1, Status(1));
        var sent = Assert.Single(_handler.Requests);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("http://localhost:5001/api/collections", sent.Url);
        var json = sent.Json;
        Assert.Equal(10, json.EnumerateObject().Count());
        Assert.Equal("CLIENTE001", json.GetProperty("CustomerNumber").GetString());
        Assert.Equal("COBRO-1", json.GetProperty("DocumentNumber").GetString());
        Assert.Equal("2026-10-06", json.GetProperty("CollectionDate").GetString());
        Assert.Equal(3500m, json.GetProperty("Amount").GetDecimal());
        Assert.Equal("COBROS1006", json.GetProperty("BatchId").GetString());
        Assert.Equal("BHD001", json.GetProperty("CheckbookId").GetString());
        Assert.Equal(0, json.GetProperty("ReceiptType").GetInt32());
        Assert.Equal("000015842", json.GetProperty("CheckNumber").GetString());
        Assert.Equal("Pago de varias facturas", json.GetProperty("Description").GetString());
        var applications = json.GetProperty("Applications").EnumerateArray().ToArray();
        Assert.Equal(3, applications.Length);
        Assert.Equal(new[] { "FAC-10001", "FAC-10002", "FAC-10003" },
            applications.Select(x => x.GetProperty("InvoiceNumber").GetString()));
        Assert.Equal(new[] { 1000m, 1750m, 750m }, applications.Select(x => x.GetProperty("Amount").GetDecimal()));
        Assert.All(applications, x => Assert.Equal(2, x.EnumerateObject().Count()));
        Assert.False(json.TryGetProperty("ErpStatus", out _));
    }

    [Fact]
    public async Task FailureBudgetSurvivesScopesAndStopsAfterInitialAttemptAndThreeRetries()
    {
        Seed(Collection(1));
        _handler.Response = (_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK,
            "{\"Success\":false,\"Error\":\"eConnect validation failed\",\"DocXML\":\"<eConnect />\"}"));

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            using var context = new SaveFailureContext(ContextOptions());
            await Service(context).IntegratePendingAsync(CancellationToken.None);
            Assert.Equal(-Math.Min(attempt, 4), Status(1));
        }

        Assert.Equal(4, _handler.Requests.Count);
        Assert.All(_handler.Requests, x => Assert.Equal("COBRO-1", x.Json.GetProperty("DocumentNumber").GetString()));
        Assert.Contains(_logger.Messages, x => x.Contains("eConnect validation failed"));
        Assert.Contains(_logger.Messages, x => x.Contains("<eConnect />"));
    }

    [Fact]
    public async Task SuccessfulRetryBecomesIntegratedAndIsNotSentAgain()
    {
        Seed(Collection(1, -2), Collection(2, 1), Collection(3, -4));
        await Service().IntegratePendingAsync(CancellationToken.None);
        await Service().IntegratePendingAsync(CancellationToken.None);

        Assert.Equal(1, Status(1));
        Assert.Equal(1, Status(2));
        Assert.Equal(-4, Status(3));
        Assert.Single(_handler.Requests);
    }

    [Theory]
    [InlineData(200, "{\"Success\":false,\"Error\":\"Rejected\"}")]
    [InlineData(500, "{\"Success\":true,\"Error\":\"HTTP failure\"}")]
    [InlineData(400, "{\"Success\":false,\"Error\":\"eConnect error\",\"DocXML\":\"<eConnect />\"}")]
    [InlineData(200, "null")]
    [InlineData(200, "not JSON")]
    [InlineData(204, "")]
    public async Task UnconfirmedResponsesConsumeOneAttemptAndDoNotStopTheBatch(int status, string body)
    {
        Seed(Collection(1), Collection(2));
        _handler.Response = (request, _) => Task.FromResult(
            request.Json.GetProperty("DocumentNumber").GetString() == "COBRO-1"
                ? JsonResponse((HttpStatusCode)status, body)
                : JsonResponse(HttpStatusCode.OK, "{\"success\":true,\"documentNumber\":\"COBRO-2\"}"));

        await Service().IntegratePendingAsync(CancellationToken.None);

        Assert.Equal(-1, Status(1));
        Assert.Equal(1, Status(2));
        Assert.Equal(2, _handler.Requests.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConnectionFailuresAndTimeoutsConsumeAnAttempt(bool timeout)
    {
        Seed(Collection(1));
        _handler.Response = (_, _) =>
        {
            if (timeout) throw new TaskCanceledException("Request timeout");
            throw new HttpRequestException("Connection refused");
        };

        await Service().IntegratePendingAsync(CancellationToken.None);

        Assert.Equal(-1, Status(1));
    }

    [Fact]
    public async Task ShutdownCancellationDoesNotConsumeAnAttemptAndReleasesTheLock()
    {
        Seed(Collection(1));
        using var cancellation = new CancellationTokenSource();
        _handler.Response = (_, _) =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().IntegratePendingAsync(cancellation.Token));
        Assert.Equal(0, Status(1));
        _handler.Response = (_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, "{\"Success\":true}"));
        await Service().IntegratePendingAsync(CancellationToken.None);
        Assert.Equal(1, Status(1));
    }

    [Fact]
    public async Task SqlSaveFailureStopsTheRunWithoutSendingTheNextCollection()
    {
        Seed(Collection(1), Collection(2));
        _db.FailSave = true;

        await Assert.ThrowsAsync<DbUpdateException>(() => Service().IntegratePendingAsync(CancellationToken.None));

        Assert.Single(_handler.Requests);
        Assert.Equal(0, Status(1));
        Assert.Equal(0, Status(2));
    }

    [Fact]
    public async Task OverlappingExecutionIsSkipped()
    {
        Seed(Collection(1));
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _handler.Response = async (_, _) =>
        {
            started.SetResult(true);
            await release.Task;
            return JsonResponse(HttpStatusCode.OK, "{\"Success\":true}");
        };

        var first = Service().IntegratePendingAsync(CancellationToken.None);
        await started.Task;
        try
        {
            using var otherContext = new SaveFailureContext(ContextOptions());
            await Service(otherContext).IntegratePendingAsync(CancellationToken.None);
            Assert.Single(_handler.Requests);
        }
        finally
        {
            release.SetResult(true);
            await first;
        }
    }

    [Fact]
    public async Task RespectsBatchSizeAndDisabledSetting()
    {
        Seed(Collection(1), Collection(2));
        _options.Enabled = false;
        await Service().IntegratePendingAsync(CancellationToken.None);
        Assert.Empty(_handler.Requests);
        _options.Enabled = true;
        _options.BatchSize = 1;
        await Service().IntegratePendingAsync(CancellationToken.None);
        Assert.Single(_handler.Requests);
        Assert.Equal(1, Status(1));
        Assert.Equal(0, Status(2));
    }

    [Fact]
    public async Task ZeroRetriesOnlyProcessesPendingRecords()
    {
        Seed(Collection(1), Collection(2, -1));
        _options.MaxRetries = 0;
        _handler.Response = (_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, "{\"Success\":false}"));
        await Service().IntegratePendingAsync(CancellationToken.None);
        await Service().IntegratePendingAsync(CancellationToken.None);
        Assert.Single(_handler.Requests);
        Assert.Equal(-1, Status(1));
        Assert.Equal(-1, Status(2));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("file:///tmp/service", false)]
    [InlineData("http://localhost:5001/?token=x", false)]
    [InlineData("http://localhost:5001/gp", true)]
    public void ValidatesEnabledServiceUrlAndNormalizesBasePath(string baseUrl, bool valid)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            ["GpCollections:Enabled"] = "true", ["GpCollections:BaseUrl"] = baseUrl
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGpCollections(configuration);
        using var provider = services.BuildServiceProvider();
        if (!valid)
        {
            Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<GpCollectionsOptions>>().Value);
            return;
        }
        var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(typeof(GpCollectionsClient).Name);
        Assert.Equal("http://localhost:5001/gp/api/collections", new Uri(client.BaseAddress, "api/collections").AbsoluteUri);
        Assert.Equal(TimeSpan.FromSeconds(60), client.Timeout);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RegistersConfiguredCronOnceOrRemovesDisabledJob(bool enabled)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = Path.GetTempPath(), EnvironmentName = "Testing"
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string>
        {
            ["GpCollections:Enabled"] = enabled.ToString(),
            ["GpCollections:BaseUrl"] = "http://localhost:5001/",
            ["GpCollections:Cron"] = "*/7 * * * *"
        });
        builder.Services.AddHangfire(config => config.UseMemoryStorage());
        builder.Services.AddGpCollections(builder.Configuration);
        await using var app = builder.Build();
        var manager = app.Services.GetRequiredService<IRecurringJobManager>();
        manager.AddOrUpdate<CobrosGpIntegrationService>(GpCollectionsRegistration.JobId,
            service => service.IntegratePendingAsync(CancellationToken.None), "*/5 * * * *");

        app.RegisterGpCollectionsJob();
        app.RegisterGpCollectionsJob();
        using var connection = app.Services.GetRequiredService<JobStorage>().GetConnection();
        var jobs = connection.GetRecurringJobs().Where(x => x.Id == GpCollectionsRegistration.JobId).ToList();
        if (enabled)
        {
            var job = Assert.Single(jobs);
            Assert.Equal("*/7 * * * *", job.Cron);
            Assert.Equal(TimeZoneInfo.Utc.Id, job.TimeZoneId);
            Assert.Equal(typeof(CobrosGpIntegrationService), job.Job.Type);
        }
        else
        {
            Assert.Empty(jobs);
        }
        manager.RemoveIfExists(GpCollectionsRegistration.JobId);
    }

    private DbContextOptions<ClubManContext> ContextOptions() => new DbContextOptionsBuilder<ClubManContext>()
        .UseSqlite(_connection).Options;

    private CobrosGpIntegrationService Service(ClubManContext context = null) => new(context ?? _db,
        new GpCollectionsClient(_httpClient), Options.Create(_options), _logger);

    private void Seed(params CobroParaERP[] collections)
    {
        _db.AddRange(collections);
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
    }

    private int Status(long id) => _db.CobrosParaERP.AsNoTracking().Single(x => x.Id == id).ErpStatus;

    private static CobroParaERP Collection(long id, int status = 0) => new()
    {
        Id = id, CustomerNumber = "CLIENTE001", DocumentNumber = $"COBRO-{id}",
        CollectionDate = new DateTime(2026, 10, 6, 15, 30, 0), Amount = 3500m,
        BatchId = "COBROS1006", CheckbookId = "BHD001", ReceiptType = 0,
        CheckNumber = "000015842", Description = "Pago de varias facturas", ErpStatus = status,
        Applications = new()
        {
            new() { InvoiceNumber = "FAC-10001", Amount = 1000m },
            new() { InvoiceNumber = "FAC-10002", Amount = 1750m },
            new() { InvoiceNumber = "FAC-10003", Amount = 750m }
        }
    };

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    public void Dispose()
    {
        _httpClient.Dispose();
        _db.Dispose();
        _connection.Dispose();
    }

    private sealed class SaveFailureContext : ClubManContext
    {
        public bool FailSave { get; set; }
        public SaveFailureContext(DbContextOptions options) : base(options) { }
        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (FailSave) throw new DbUpdateException("Simulated SQL save failure");
            return base.SaveChangesAsync(cancellationToken);
        }
    }

    private record SentRequest(HttpMethod Method, string Url, JsonElement Json);

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<SentRequest> Requests { get; } = new();
        public Func<SentRequest, CancellationToken, Task<HttpResponseMessage>> Response { get; set; }
            = (_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, "{\"Success\":true}"));
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var json = JsonDocument.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
            var sent = new SentRequest(request.Method, request.RequestUri.AbsoluteUri, json.RootElement.Clone());
            Requests.Add(sent);
            return await Response(sent, cancellationToken);
        }
    }

    private sealed class RecordingLogger : ILogger<CobrosGpIntegrationService>
    {
        public List<string> Messages { get; } = new();
        public IDisposable BeginScope<TState>(TState state) => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception,
            Func<TState, Exception, string> formatter) => Messages.Add(formatter(state, exception));
    }
}

using System.Globalization;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClubMan.WebApi.Services;

public class CobrosGpIntegrationService
{
    // Shared by all DI scopes; this job runs on a single API instance.
    private static readonly SemaphoreSlim ExecutionLock = new(1, 1);
    private readonly ClubManContext _db;
    private readonly GpCollectionsClient _client;
    private readonly GpCollectionsOptions _options;
    private readonly ILogger<CobrosGpIntegrationService> _logger;

    public CobrosGpIntegrationService(ClubManContext db, GpCollectionsClient client,
        IOptions<GpCollectionsOptions> options, ILogger<CobrosGpIntegrationService> logger)
    {
        _db = db;
        _client = client;
        _options = options.Value;
        _logger = logger;
    }

    [AutomaticRetry(Attempts = 0)]
    public async Task IntegratePendingAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled) return;
        if (!await ExecutionLock.WaitAsync(0, cancellationToken))
        {
            _logger.LogInformation("Skipping GP integration because the previous run is still active");
            return;
        }

        try
        {
            var cobros = await _db.CobrosParaERP
                .Where(x => x.ErpStatus <= 0 && x.ErpStatus >= -_options.MaxRetries)
                .Include(x => x.Applications)
                .OrderBy(x => x.Id)
                .Take(_options.BatchSize)
                .ToListAsync(cancellationToken);

            foreach (var cobro in cobros)
            {
                cancellationToken.ThrowIfCancellationRequested();
                CollectionResponse result;
                try
                {
                    result = await _client.CreateAsync(CreateRequest(cobro), cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException)
                {
                    _logger.LogError(ex, "GP request failed for collection {CobroId}, document {DocumentNumber}",
                        cobro.Id, cobro.DocumentNumber);
                    result = new CollectionResponse { Error = ex.Message };
                }

                cobro.ErpStatus = result.Success ? 1 : cobro.ErpStatus - 1;
                cobro.DocXML = result.Success ? string.Empty : result.DocXML;
                cobro.ErrorText = result.Success ? string.Empty : result.Error;
                try
                {
                    await _db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException ex)
                {
                    _logger.LogError(ex,
                        "Could not persist GP result for collection {CobroId}, document {DocumentNumber}. Remote success: {Success}",
                        cobro.Id, cobro.DocumentNumber, result.Success);
                    throw;
                }

                if (result.Success)
                {
                    _logger.LogInformation("Integrated collection {CobroId}, document {DocumentNumber} into GP",
                        cobro.Id, cobro.DocumentNumber);
                }
                else
                {
                    _logger.LogError("GP rejected collection {CobroId}, document {DocumentNumber}. ErpStatus: {ErpStatus}. Error: {Error}",
                        cobro.Id, cobro.DocumentNumber, cobro.ErpStatus, result.Error);
                }
                _logger.LogDebug("eConnect XML for collection {CobroId}: {DocXML}", cobro.Id, result.DocXML);
            }

            _logger.LogInformation("GP integration run processed {Count} collections", cobros.Count);
        }
        finally
        {
            ExecutionLock.Release();
        }
    }

    private static CollectionRequest CreateRequest(CobroParaERP cobro)
    {
        return new CollectionRequest
        {
            CustomerNumber = cobro.CustomerNumber,
            DocumentNumber = cobro.DocumentNumber,
            CollectionDate = cobro.CollectionDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Amount = cobro.Amount,
            BatchId = cobro.BatchId,
            CheckbookId = cobro.CheckbookId,
            ReceiptType = cobro.ReceiptType,
            CheckNumber = cobro.CheckNumber,
            Description = cobro.Description,
            Applications = cobro.Applications.OrderBy(x => x.Id).Select(x => new CollectionApplicationRequest
            {
                InvoiceNumber = x.InvoiceNumber,
                Amount = x.Amount
            }).ToList()
        };
    }
}

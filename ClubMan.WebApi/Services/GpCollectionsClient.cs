using System.Net.Http.Json;
using System.Text.Json;

namespace ClubMan.WebApi.Services;

public class GpCollectionsClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = null,
        PropertyNameCaseInsensitive = true
    };
    private readonly HttpClient _httpClient;

    public GpCollectionsClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<CollectionResponse> CreateAsync(CollectionRequest request, CancellationToken cancellationToken)
    {
        using var response = await _httpClient.PostAsJsonAsync("api/collections", request, JsonOptions, cancellationToken);
        CollectionResponse result;
        try
        {
            result = await response.Content.ReadFromJsonAsync<CollectionResponse>(JsonOptions, cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new HttpRequestException($"HTTP {(int)response.StatusCode}: invalid collection response JSON.", ex, response.StatusCode);
        }

        result ??= new CollectionResponse { Error = "The collection service returned a null response." };
        if (!response.IsSuccessStatusCode)
        {
            result.Success = false;
            result.Error = $"HTTP {(int)response.StatusCode}: {result.Error ?? response.ReasonPhrase}";
        }

        return result;
    }
}

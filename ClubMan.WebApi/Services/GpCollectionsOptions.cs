using System.ComponentModel.DataAnnotations;

namespace ClubMan.WebApi.Services;

public class GpCollectionsOptions
{
    public const string SectionName = "GpCollections";

    public bool Enabled { get; set; }
    public string Cron { get; set; } = "*/5 * * * *";
    public string BaseUrl { get; set; } = "";
    [Range(1, int.MaxValue)]
    public int BatchSize { get; set; } = 50;
    [Range(1, int.MaxValue)]
    public int TimeoutSeconds { get; set; } = 60;
    [Range(0, int.MaxValue - 1)]
    public int MaxRetries { get; set; } = 3;
}

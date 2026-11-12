namespace ClubMan.WebApi.Services;

public class EmailSettings
{
    public string From { get; set; }
    public string Host { get; set; }
    public int Port { get; set; }
    public string User { get; set; }
    public string Password { get; set; }
    public string Recipient { get; set; }
    public string EventsRecipient { get; set; } = "coordinadoradeeventos@clubnautico.com.do";
}

public interface IMyEmailService
{
    EmailSettings EmailSettings { get; }
    Task SendEmailAsync(string subject, string body, string recipient = null, CancellationToken cancellationToken = default);
}


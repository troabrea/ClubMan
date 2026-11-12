using System.Net;
using System.Net.Mail;
using ClubMan.WebApi.Services;
using Microsoft.Extensions.Options;

public class MyEmailService : IMyEmailService
{
    public MyEmailService(IOptions<EmailSettings> options) => EmailSettings = options.Value;
    public EmailSettings EmailSettings { get; }

    public async Task SendEmailAsync(string subject, string body, string recipient = null, CancellationToken cancellationToken = default)
    {
        var recipients = (string.IsNullOrEmpty(recipient) ? EmailSettings.Recipient : recipient)?.Split(';',
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
        if (recipients.Length == 0) throw new InvalidOperationException("No hay destinatario configurado.");
        using var client = new SmtpClient(EmailSettings.Host, EmailSettings.Port) { EnableSsl = true };
        if (!string.IsNullOrEmpty(EmailSettings.User))
            client.Credentials = new NetworkCredential(EmailSettings.User, EmailSettings.Password);
        using var message = new MailMessage(EmailSettings.From, recipients[0], subject, body);
        foreach (var cc in recipients.Skip(1)) message.CC.Add(cc);
        await client.SendMailAsync(message).WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
    }
}

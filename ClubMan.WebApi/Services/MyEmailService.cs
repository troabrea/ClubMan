using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using ClubMan.WebApi.Services;

public class MyEmailService : IMyEmailService
{

    private EmailSettings _emailSettings;
    
    public MyEmailService(IConfiguration configuration)
    {
        _emailSettings = new EmailSettings();
        configuration.GetSection("EmailSettings").Bind(_emailSettings);
    }
    
    public EmailSettings EmailSettings => _emailSettings;
    
    public async Task SendEmailAsync(string subject, string body, string recipient = null)
    {
        var smtpClient = new SmtpClient(_emailSettings.Host, _emailSettings.Port)
        {
            EnableSsl = true
        };
        
        if(!String.IsNullOrEmpty(_emailSettings.User))
        {
            smtpClient.Credentials = new NetworkCredential(_emailSettings.User, _emailSettings.Password);
        };

        var recipients = String.IsNullOrEmpty(recipient)
            ? _emailSettings.Recipient.Split(";", StringSplitOptions.RemoveEmptyEntries)
            : recipient.Split(";", StringSplitOptions.RemoveEmptyEntries);
        
        var firstRecipient = recipients.First();
        var ccRecipients = recipients.Length > 1 ? recipients.Skip(1).ToArray() : new string[]{};
        
        var message = new MailMessage(_emailSettings.From, firstRecipient, subject, body);

        if (ccRecipients.Any())
        {
            foreach (var ccRecipient in ccRecipients)
            {
                message.CC.Add(ccRecipient);    
            }
        }
        
        await smtpClient.SendMailAsync(message);
    }
}
using System.Text;
using ClubMan.WebApi.Model;
using Microsoft.EntityFrameworkCore;

namespace ClubMan.WebApi.Services;

public class EmailSenderService
{
    private readonly ClubManContext _db;

    private readonly IMyEmailService _emailService;
    
    public EmailSenderService(ClubManContext db, IMyEmailService emailService)
    {
        //
        _db = db;
        _emailService = emailService;
    }
    public async Task SendCobroNotification(long cobroId)
    {
        if(String.IsNullOrEmpty(_emailService.EmailSettings.Host)) return;
        
        var cobro = await _db.Cobros.FindAsync(cobroId);
        
        if (cobro == null) return;
        
        var socio = await _db.Socios.FindAsync(cobro.SocioId);
        
        if (socio == null) return;
        
        if(String.IsNullOrEmpty(socio.Email)) return;

        var sb = new StringBuilder();

        sb.AppendLine("Pago Recibido - Club Náutico de Santo Domingo");
        sb.AppendLine("");
        sb.AppendLine($"Fecha: {cobro.Fecha.ToString("dd-MMM-yyyy")}");
        sb.AppendLine($"Monto: {cobro.TotalPagoStr}");
        sb.AppendLine($"Confirmación: {cobro.NumeroConfirmacion}");
        sb.AppendLine("");

        try
        {
            await _emailService.SendEmailAsync($"Recibido de Pago - Club Náutico de Santo Domingo", sb.ToString(), socio.Email);
            //
            cobro.NotificadoEmail = true;
            await _db.SaveChangesAsync();
        }
        catch (Exception e)
        {
            Console.WriteLine(e.Message);
            throw;
        }
    }
}
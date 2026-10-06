using System.Text;
using ClubMan.Shared.ViewModel;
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
    public async Task SendEventNotification(long eventoId)
    {
        
        if(String.IsNullOrEmpty(_emailService.EmailSettings.Host)) return;
        
        var eventInfo = await _db.EventosDeSocio.Where(x => x.Id == eventoId)
            .Join(_db.Socios, e => e.SocioId, s => s.Id, (e, s) => new {Evento = e, Socio = s})
            .Join(_db.Instalaciones, x => x.Evento.InstalacionId, i => i.Id,
                (x, i) => new {Evento = x.Evento, Socio = x.Socio, Instalacion = i})
            .Join(_db.Localidades, x => x.Instalacion.LocalidadId, l => l.Id, (x, l) => new EventoViewModel()
            {
                Id=x.Evento.Id,
                Evento = x.Evento,
                Instalacion = x.Instalacion,
                Localidad = l,
                Socio = x.Socio
            }).FirstOrDefaultAsync();
        
        var evento = await _db.EventosDeSocio.FindAsync(eventInfo.Id);
        var emails = new List<string>();
        if (!String.IsNullOrEmpty(eventInfo.Socio.Email))
        {
            emails.Add(eventInfo.Socio.Email);
        }
        if (!String.IsNullOrEmpty(_emailService.EmailSettings.Recipient))
        {
            emails.Add(_emailService.EmailSettings.Recipient);
        }
        
        var recipient = emails.Any() ? String.Join(";", emails) : null;
        
        if (evento == null) return;

        var sb = new StringBuilder();

        sb.AppendLine("Aviso de Evento:");
        sb.AppendLine("");
        sb.AppendLine($"Socio: {eventInfo.Socio.Nombre} {eventInfo.Socio.Nombre}");
        sb.AppendLine($"Carnet: {eventInfo.Socio.Nombre} {eventInfo.Socio.NumeroCarnet}");
        sb.AppendLine($"Descripcion: {eventInfo.Evento.Descripcion}");
        sb.AppendLine($"Fecha Requerida: {eventInfo.Evento.FechaHora}");
        sb.AppendLine($"Lugar: {eventInfo.Instalacion.Descripcion}");
        sb.AppendLine("");
        sb.AppendLine("Invitados:");
        sb.AppendLine("");
        foreach (var linea in eventInfo.Evento.Invitados)
        {
            sb.AppendLine($"{linea.Nombre} - {linea.NumeroIdentidad}");
        }

        try
        {
            await _emailService.SendEmailAsync($"Aviso de Evento - {eventInfo.Socio.NumeroCarnet}", sb.ToString(), recipient);
            //
            evento.NotificadoEmail = true;
            await _db.SaveChangesAsync();
        }
        catch (Exception e)
        {
            Console.WriteLine(e.Message);
            throw;
        }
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
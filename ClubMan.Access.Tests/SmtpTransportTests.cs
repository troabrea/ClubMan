using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using ClubMan.WebApi.Services;
using Microsoft.Extensions.Options;
using Xunit;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace ClubMan.Access.Tests;

[CollectionDefinition("SMTP local", DisableParallelization = true)]
public sealed class SmtpLocalCollection { }

[Collection("SMTP local")]
public sealed class SmtpTransportTests
{
    [Fact]
    public async Task Reservation_notifications_reach_two_local_starttls_mailboxes()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=127.0.0.1", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder(); names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = new List<(List<string> Recipients, string Data)>();
        var originalCallback = ServicePointManager.ServerCertificateValidationCallback;
        // Pin only this in-memory test certificate. The production transport retains normal TLS validation.
        ServicePointManager.ServerCertificateValidationCallback = (_, cert, _, errors) => cert != null &&
            cert.GetCertHashString() == certificate.GetCertHashString();
        var server = ReceiveAsync();
        try
        {
            var settings = new EmailSettings { Host = "127.0.0.1", Port = port, From = "club@example.test", EventsRecipient = "events@example.test" };
            using var connection = new SqliteConnection("Data Source=:memory:"); connection.Open();
            using var db = new ClubManContext(new DbContextOptionsBuilder<ClubManContext>().UseSqlite(connection).Options);
            await db.Database.EnsureCreatedAsync(stop.Token);
            var location = new Localidad { Nombre = "Test" };
            var facility = new Instalacion { Id = Guid.NewGuid(), LocalidadId = location.Id, Descripcion = "Test" };
            db.Add(location); db.Add(facility);
            db.Add(new Socio { Id = 1, SocioId = "test-member", Email = "member@example.test", Nombre = "Test member" });
            await db.SaveChangesAsync(stop.Token);
            var created = await new SolicitudEventoService(db, Options.Create(settings)).CrearAsync(new EventoDeSocio
                { SocioId = 1, InstalacionId = facility.Id, Descripcion = "SMTP reservation test" }, stop.Token);
            Assert.Null(created.CodigoError);
            var transport = new MyEmailService(Options.Create(settings));
            await new ProcesadorNotificacionesEvento(db, transport, NullLogger<ProcesadorNotificacionesEvento>.Instance)
                .ProcesarPendientesAsync(stop.Token);
            await server.WaitAsync(stop.Token);
            Assert.Equal(2, received.Count);
            Assert.All(received, message => Assert.Single(message.Recipients));
            Assert.Equal(new[] { "events@example.test", "member@example.test" }, received.SelectMany(x => x.Recipients).OrderBy(x => x));
            Assert.All(await db.NotificacionesEvento.ToListAsync(stop.Token), row => Assert.Equal(EstadoNotificacionEvento.Enviada, row.Estado));
            Assert.True((await db.EventosDeSocio.SingleAsync(stop.Token)).NotificadoEmail);
            Assert.All(received, message => Assert.DoesNotContain("Cc:", message.Data));
        }
        finally
        {
            ServicePointManager.ServerCertificateValidationCallback = originalCallback;
            stop.Cancel(); listener.Stop();
            try { await server; } catch (Exception) when (stop.IsCancellationRequested) { }
        }

        async Task ReceiveAsync()
        {
            while (received.Count < 2)
            {
                using var client = await listener.AcceptTcpClientAsync().WaitAsync(stop.Token);
                Stream stream = client.GetStream();
                var reader = Reader(stream); var writer = Writer(stream);
                var recipients = new List<string>();
                SslStream tls = null;
                try
                {
                    await writer.WriteLineAsync("220 localhost ESMTP");
                    while (true)
                    {
                        var command = await reader.ReadLineAsync().WaitAsync(stop.Token);
                        if (command == null) break;
                        if (command.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase))
                            await writer.WriteAsync(tls == null ? "250-localhost\r\n250 STARTTLS\r\n" : "250 localhost\r\n");
                        else if (command.Equals("STARTTLS", StringComparison.OrdinalIgnoreCase))
                        {
                            await writer.WriteLineAsync("220 Ready");
                            reader.Dispose(); writer.Dispose();
                            tls = new SslStream(stream, leaveInnerStreamOpen: true);
                            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                            { ServerCertificate = certificate, EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 }, stop.Token);
                            stream = tls; reader = Reader(stream); writer = Writer(stream);
                        }
                        else if (command.StartsWith("MAIL FROM:", StringComparison.OrdinalIgnoreCase))
                        { recipients.Clear(); await writer.WriteLineAsync("250 OK"); }
                        else if (command.StartsWith("RCPT TO:", StringComparison.OrdinalIgnoreCase))
                        { recipients.Add(Regex.Match(command, "<([^>]+)>").Groups[1].Value); await writer.WriteLineAsync("250 OK"); }
                        else if (command.Equals("DATA", StringComparison.OrdinalIgnoreCase))
                        {
                            await writer.WriteLineAsync("354 Send data");
                            var data = new StringBuilder(); string line;
                            while ((line = await reader.ReadLineAsync().WaitAsync(stop.Token)) != ".")
                            { if (line == null) throw new IOException("SMTP connection closed during message."); data.AppendLine(line); }
                            received.Add((recipients.ToList(), data.ToString()));
                            await writer.WriteLineAsync("250 Accepted");
                        }
                        else if (command.Equals("QUIT", StringComparison.OrdinalIgnoreCase))
                        { await writer.WriteLineAsync("221 Bye"); break; }
                        else throw new InvalidOperationException("Unexpected command in local SMTP test.");
                    }
                }
                finally { reader.Dispose(); writer.Dispose(); tls?.Dispose(); }
            }
        }
    }

    [Fact]
    public async Task Explicit_blank_recipient_does_not_fall_back_to_the_default_inbox()
    {
        var transport = new MyEmailService(Options.Create(new EmailSettings
        { Host = "127.0.0.1", Port = 1, From = "club@example.test", Recipient = "default@example.test" }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => transport.SendEmailAsync("Test", "Test", " "));
    }

    private static StreamReader Reader(Stream stream) => new(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
    private static StreamWriter Writer(Stream stream) => new(stream, new UTF8Encoding(false), 1024, leaveOpen: true)
    { NewLine = "\r\n", AutoFlush = true };
}

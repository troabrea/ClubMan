using System.Net;
using System.Text.Json;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using ClubMan.WebApi.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using AppErp = ClubMan.AppApi.Controllers.ErpController;
using WebErp = ClubMan.WebApi.Controllers.ErpController;

namespace ClubMan.Access.Tests;

public sealed partial class AccessTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(999, 0)]
    public async Task Cxc_returns_emission_and_due_date_from_the_existing_invoice_date_through_both_apis(long socioId, int expectedInvoices)
    {
        var invoiceDate = new DateTime(2026, 5, 10, 14, 35, 0);
        await UpdateMember(EstatusMembresia.Activa);
        await BalanceTestData.AddAsync(_db, "invoice-date", 25m, type: "Factura", date: invoiceDate);
        await BalanceTestData.AddAsync(_db, "another-member", client: "TEST-OTHER", date: invoiceDate.AddDays(1));
        using var web = new TestServer(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddHttpContextAccessor();
            services.AddDbContext<ClubManContext>(options => options.UseSqlite(_connection));
            services.AddScoped<IErpService, ErpService>();
            services.AddControllers().ConfigureApplicationPartManager(parts => parts.ApplicationParts.Clear())
                .AddApplicationPart(typeof(WebErp).Assembly);
        }).Configure(app => app.UseRouting().UseEndpoints(endpoints => endpoints.MapControllers())));
        using var upstream = web.CreateClient();
        using var mobile = new TestServer(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddHttpContextAccessor();
            services.AddSingleton<IHttpClientFactory>(new ClientFactory(upstream));
            services.AddControllers().ConfigureApplicationPartManager(parts => parts.ApplicationParts.Clear())
                .AddApplicationPart(typeof(AppErp).Assembly);
        }).Configure(app => app.UseRouting().UseEndpoints(endpoints => endpoints.MapControllers())));
        using var client = mobile.CreateClient();

        foreach (var api in new[] { upstream, client })
        {
            using var response = await api.GetAsync($"/api/Erp/EstadoDeCuenta/{socioId}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType.MediaType);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(expectedInvoices, body.RootElement.GetArrayLength());
            if (expectedInvoices == 0) continue;

            var invoice = body.RootElement[0];
            Assert.Equal(invoiceDate, invoice.GetProperty("fechaFactura").GetDateTime());
            Assert.Equal(invoiceDate, invoice.GetProperty("fechaGeneracion").GetDateTime());
            Assert.Equal(invoiceDate, invoice.GetProperty("fechaVencimiento").GetDateTime());
            Assert.Equal("invoice-date", invoice.GetProperty("erpId").GetString());
            Assert.Equal("invoice-date", invoice.GetProperty("numeroFactura").GetString());
            Assert.Equal(1, invoice.GetProperty("socioId").GetInt64());
            Assert.Equal("Factura", invoice.GetProperty("concepto").GetString());
            Assert.Equal(100m, invoice.GetProperty("total").GetDecimal());
            Assert.Equal(75m, invoice.GetProperty("pagado").GetDecimal());
            Assert.Equal(25m, invoice.GetProperty("balance").GetDecimal());
        }
    }
}

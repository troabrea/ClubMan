using System.Net;
using System.Text.Json;
using ClubMan.Shared.Model;
using ClubMan.WebApi.Model;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using AppCarnet = ClubMan.AppApi.Controllers.CarnetController;
using WebCarnet = ClubMan.WebApi.Controllers.CarnetController;

namespace ClubMan.Access.Tests;

public sealed class CarnetHttpTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("https://example.test/fotos/carnet%201.jpg?v=2&size=large", "https://example.test/fotos/carnet%201.jpg?v=2&size=large")]
    public async Task Get_carnet_returns_photo_as_a_string_and_preserves_the_rest_of_the_response(
        string storedPhoto, string expectedPhoto)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ClubManContext>().UseSqlite(connection).Options;
        var carnet = new Carnet
        {
            CarnetId = "TEST-1", SocioId = 1, Tipo = TipoCarnet.Principal, Estatus = EstatusCarnet.Activo,
            NumeroIdentidad = "DOC-TEST-1", Nombre = "Socio de prueba", FotoUrl = storedPhoto,
            ReferenciaId = 2, Desde = new DateTime(2020, 1, 1), DiasValidez = 365
        };
        await using (var db = new ClubManContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Add(new Socio { Id = 1, SocioId = "TEST-1", NumeroCarnet = carnet.CarnetId });
            db.Add(carnet);
            await db.SaveChangesAsync();
        }

        using var web = new TestServer(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddHttpContextAccessor();
            services.AddDbContext<ClubManContext>(builder => builder.UseSqlite(connection));
            services.AddControllersWithViews().AddApplicationPart(typeof(WebCarnet).Assembly);
        }).Configure(app => app.UseRouting().UseEndpoints(endpoints => endpoints.MapControllers())));
        using var mobile = new TestServer(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddHttpContextAccessor();
            services.AddHttpClient("WebApi", client => client.BaseAddress = new Uri("http://localhost/api"))
                .ConfigurePrimaryHttpMessageHandler(web.CreateHandler);
            services.AddControllersWithViews().AddApplicationPart(typeof(AppCarnet).Assembly);
        }).Configure(app => app.UseRouting().UseEndpoints(endpoints => endpoints.MapControllers())));

        using var webClient = web.CreateClient();
        using var mobileClient = mobile.CreateClient();
        carnet.FotoUrl = expectedPhoto;
        var expectedJson = JsonSerializer.SerializeToElement(carnet, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        foreach (var client in new[] { webClient, mobileClient })
        {
            using var response = await client.GetAsync($"/api/carnet/{carnet.CarnetId}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType.MediaType);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(expectedJson.EnumerateObject().Count(), json.RootElement.EnumerateObject().Count());
            foreach (var field in expectedJson.EnumerateObject())
            {
                var actual = json.RootElement.GetProperty(field.Name);
                Assert.Equal(field.Value.ValueKind, actual.ValueKind);
                Assert.Equal(field.Value.ToString(), actual.ToString());
            }

            using var missing = await client.GetAsync("/api/carnet/inexistente");
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
    }
}

using ClubMan.WebApi.Model;
using ClubMan.WebApi.Services;
using Hangfire;
using Hangfire.MemoryStorage;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddDbContext<ClubManContext>(options => options.UseSqlServer(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IErpService, ErpService>();
builder.Services.AddScoped<ICarnetService, CarnetService>();
builder.Services.AddScoped<AccesoService>();
builder.Services.AddScoped<RegistroAccesoService>();
builder.Services.Configure<PresenciaOptions>(builder.Configuration.GetSection("Presencia"));
builder.Services.AddScoped<PresenciaService>();
builder.Services.AddNotificacionesEvento(builder.Configuration);
// builder.Services.AddControllers();
builder.Services.AddControllersWithViews();
builder.Services.AddHttpClient();
builder.Services.AddGpCollections(builder.Configuration);
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddHangfire(config => config.UseMemoryStorage());
builder.Services.AddHangfireServer();
builder.Services.AddSwaggerGen();

var app = builder.Build();
app.RegisterNotificacionesEventoJob();
app.RegisterGpCollectionsJob();

// Configure the HTTP request pipeline.
// if (app.Environment.IsDevelopment())
// {
    app.UseSwagger();
    app.UseSwaggerUI();
// }

if(!app.Environment.IsDevelopment()) {
    app.UseHttpsRedirection();
}


app.UseAuthorization();

app.MapControllers();

app.UseRouting();

app.UseHangfireDashboard(options:new DashboardOptions()
{
    DashboardTitle = "ClubMan Api",
    Authorization = new [] { new HfAuthorizationFilter() }
});

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");


app.Run();

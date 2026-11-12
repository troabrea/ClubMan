using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClubMan.WebApi.Migrations;

public partial class NotificacionesEventoPersistidas : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "NotificacionEvento",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EventoId = table.Column<long>(type: "bigint", nullable: false),
                SocioId = table.Column<long>(type: "bigint", nullable: false),
                ReferenciaSolicitud = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                HuellaSolicitud = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                Destino = table.Column<int>(type: "int", nullable: false),
                Destinatario = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: true),
                Asunto = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                Cuerpo = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Estado = table.Column<int>(type: "int", nullable: false),
                CreadaUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                ProximoIntentoUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                ReservaHastaUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                EnviadaUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                Intentos = table.Column<int>(type: "int", nullable: false),
                Version = table.Column<int>(type: "int", nullable: false),
                UltimoError = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_NotificacionEvento", x => x.Id));
        migrationBuilder.CreateIndex("IX_NotificacionEvento_SocioId_ReferenciaSolicitud_Destino", "NotificacionEvento",
            new[] { "SocioId", "ReferenciaSolicitud", "Destino" }, unique: true);
        migrationBuilder.CreateIndex("IX_NotificacionEvento_Estado_ProximoIntentoUtc", "NotificacionEvento", new[] { "Estado", "ProximoIntentoUtc" });
        migrationBuilder.CreateIndex("IX_NotificacionEvento_EventoId", "NotificacionEvento", "EventoId");
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("NotificacionEvento");
}

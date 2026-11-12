using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClubMan.WebApi.Migrations;

public partial class RegistroIndividualAccesos : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "RegistroAcceso",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FechaHoraUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                Periodo = table.Column<string>(type: "nvarchar(7)", maxLength: 7, nullable: false),
                SocioId = table.Column<long>(type: "bigint", nullable: true),
                CarnetId = table.Column<string>(type: "nvarchar(max)", nullable: true),
                TipoPersona = table.Column<int>(type: "int", nullable: false),
                ReferenciaPersonaId = table.Column<long>(type: "bigint", nullable: true),
                NumeroIdentidad = table.Column<string>(type: "nvarchar(max)", nullable: true),
                Nombre = table.Column<string>(type: "nvarchar(max)", nullable: true),
                PorteroId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                InvitacionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                VisitaManualId = table.Column<string>(type: "nvarchar(max)", nullable: true),
                ClaveOperacion = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                HuellaOperacion = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RegistroAcceso", x => x.Id);
                table.ForeignKey("FK_RegistroAcceso_Socio_SocioId", x => x.SocioId, "Socio", "Id", onDelete: ReferentialAction.Restrict);
            });
        migrationBuilder.CreateIndex("IX_RegistroAcceso_ClaveOperacion", "RegistroAcceso", "ClaveOperacion",
            unique: true, filter: "[ClaveOperacion] IS NOT NULL");
        migrationBuilder.CreateIndex("IX_RegistroAcceso_FechaHoraUtc_Id", "RegistroAcceso", new[] { "FechaHoraUtc", "Id" });
        migrationBuilder.CreateIndex("IX_RegistroAcceso_SocioId_FechaHoraUtc", "RegistroAcceso", new[] { "SocioId", "FechaHoraUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("RegistroAcceso");
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
namespace ClubMan.WebApi.Migrations;

public partial class SalidasYPresencia : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(name: "Movimiento", table: "RegistroAcceso", type: "int", nullable: false, defaultValue: 0);
        migrationBuilder.AddColumn<Guid>(name: "EntradaId", table: "RegistroAcceso", type: "uniqueidentifier", nullable: true);
        migrationBuilder.AddColumn<string>(name: "Motivo", table: "RegistroAcceso", type: "nvarchar(500)", maxLength: 500, nullable: true);
        migrationBuilder.CreateIndex(name: "IX_RegistroAcceso_EntradaId", table: "RegistroAcceso", column: "EntradaId",
            unique: true, filter: "[EntradaId] IS NOT NULL AND [Movimiento] = 1");
        migrationBuilder.AddForeignKey(name: "FK_RegistroAcceso_RegistroAcceso_EntradaId", table: "RegistroAcceso",
            column: "EntradaId", principalTable: "RegistroAcceso", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(name: "FK_RegistroAcceso_RegistroAcceso_EntradaId", table: "RegistroAcceso");
        migrationBuilder.DropIndex(name: "IX_RegistroAcceso_EntradaId", table: "RegistroAcceso");
        migrationBuilder.DropColumn(name: "Motivo", table: "RegistroAcceso");
        migrationBuilder.DropColumn(name: "EntradaId", table: "RegistroAcceso");
        migrationBuilder.DropColumn(name: "Movimiento", table: "RegistroAcceso");
    }
}

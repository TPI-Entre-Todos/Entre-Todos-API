using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AgregoLiquidaciones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "LiquidacionId",
                table: "Pagos",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Liquidaciones",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    ViajeId = table.Column<int>(type: "int", nullable: false),
                    RemitenteId = table.Column<int>(type: "int", nullable: false),
                    DestinatarioId = table.Column<int>(type: "int", nullable: false),
                    Monto = table.Column<decimal>(type: "decimal(65,30)", nullable: false),
                    Metodo = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Fecha = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Liquidaciones", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Liquidaciones_ParticipantesViaje_DestinatarioId",
                        column: x => x.DestinatarioId,
                        principalTable: "ParticipantesViaje",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Liquidaciones_ParticipantesViaje_RemitenteId",
                        column: x => x.RemitenteId,
                        principalTable: "ParticipantesViaje",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Liquidaciones_Viajes_ViajeId",
                        column: x => x.ViajeId,
                        principalTable: "Viajes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_Pagos_LiquidacionId",
                table: "Pagos",
                column: "LiquidacionId");

            migrationBuilder.CreateIndex(
                name: "IX_Liquidaciones_DestinatarioId",
                table: "Liquidaciones",
                column: "DestinatarioId");

            migrationBuilder.CreateIndex(
                name: "IX_Liquidaciones_RemitenteId",
                table: "Liquidaciones",
                column: "RemitenteId");

            migrationBuilder.CreateIndex(
                name: "IX_Liquidaciones_ViajeId",
                table: "Liquidaciones",
                column: "ViajeId");

            migrationBuilder.AddForeignKey(
                name: "FK_Pagos_Liquidaciones_LiquidacionId",
                table: "Pagos",
                column: "LiquidacionId",
                principalTable: "Liquidaciones",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Pagos_Liquidaciones_LiquidacionId",
                table: "Pagos");

            migrationBuilder.DropTable(
                name: "Liquidaciones");

            migrationBuilder.DropIndex(
                name: "IX_Pagos_LiquidacionId",
                table: "Pagos");

            migrationBuilder.DropColumn(
                name: "LiquidacionId",
                table: "Pagos");
        }
    }
}

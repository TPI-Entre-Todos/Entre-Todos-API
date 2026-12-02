using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class UniqueParticipantePorViaje : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Primero el índice nuevo y después se borra el viejo: MySQL no deja borrar el índice
            // que sostiene la FK de UsuarioId hasta que exista otro que empiece por esa columna.
            migrationBuilder.CreateIndex(
                name: "IX_ParticipantesViaje_UsuarioId_ViajeId",
                table: "ParticipantesViaje",
                columns: new[] { "UsuarioId", "ViajeId" },
                unique: true);

            migrationBuilder.DropIndex(
                name: "IX_ParticipantesViaje_UsuarioId",
                table: "ParticipantesViaje");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Al revés por el mismo motivo: se recrea el índice simple antes de borrar el compuesto.
            migrationBuilder.CreateIndex(
                name: "IX_ParticipantesViaje_UsuarioId",
                table: "ParticipantesViaje",
                column: "UsuarioId");

            migrationBuilder.DropIndex(
                name: "IX_ParticipantesViaje_UsuarioId_ViajeId",
                table: "ParticipantesViaje");
        }
    }
}

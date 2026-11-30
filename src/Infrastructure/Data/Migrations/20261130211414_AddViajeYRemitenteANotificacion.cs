using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddViajeYRemitenteANotificacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "EnviadaPorId",
                table: "Notificaciones",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ViajeId",
                table: "Notificaciones",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Notificaciones_EnviadaPorId",
                table: "Notificaciones",
                column: "EnviadaPorId");

            migrationBuilder.CreateIndex(
                name: "IX_Notificaciones_UsuarioId_Fecha",
                table: "Notificaciones",
                columns: new[] { "UsuarioId", "Fecha" });

            // Recién ahora: MySQL no deja borrar el índice que sostiene la FK de UsuarioId hasta
            // que exista otro que empiece por esa columna (el compuesto de arriba).
            migrationBuilder.DropIndex(
                name: "IX_Notificaciones_UsuarioId",
                table: "Notificaciones");

            migrationBuilder.CreateIndex(
                name: "IX_Notificaciones_ViajeId",
                table: "Notificaciones",
                column: "ViajeId");

            migrationBuilder.AddForeignKey(
                name: "FK_Notificaciones_Usuarios_EnviadaPorId",
                table: "Notificaciones",
                column: "EnviadaPorId",
                principalTable: "Usuarios",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Notificaciones_Viajes_ViajeId",
                table: "Notificaciones",
                column: "ViajeId",
                principalTable: "Viajes",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Notificaciones_Usuarios_EnviadaPorId",
                table: "Notificaciones");

            migrationBuilder.DropForeignKey(
                name: "FK_Notificaciones_Viajes_ViajeId",
                table: "Notificaciones");

            migrationBuilder.DropIndex(
                name: "IX_Notificaciones_EnviadaPorId",
                table: "Notificaciones");

            migrationBuilder.CreateIndex(
                name: "IX_Notificaciones_UsuarioId",
                table: "Notificaciones",
                column: "UsuarioId");

            migrationBuilder.DropIndex(
                name: "IX_Notificaciones_UsuarioId_Fecha",
                table: "Notificaciones");

            migrationBuilder.DropIndex(
                name: "IX_Notificaciones_ViajeId",
                table: "Notificaciones");

            migrationBuilder.DropColumn(
                name: "EnviadaPorId",
                table: "Notificaciones");

            migrationBuilder.DropColumn(
                name: "ViajeId",
                table: "Notificaciones");
        }
    }
}

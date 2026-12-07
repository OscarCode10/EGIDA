using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Egida.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class PerfilEscaneo : Migration
    {
        /// <inheritdoc />
        // Columna perfil (texto, NOT NULL, DEFAULT 'Rapido'): los escaneos anteriores quedan como Rápido.
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "perfil",
                table: "escaneos",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Rapido"); // filas existentes y DEFAULT de la columna
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "perfil",
                table: "escaneos");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Egida.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class UsuariosActivoPreferencias : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // DEFAULT true: los usuarios existentes quedan activos y reciben alertas por correo. El modelo no
            // declara el default a propósito (ver EgidaDbContext): EF siempre envía el valor al insertar.
            migrationBuilder.AddColumn<bool>(
                name: "activo",
                table: "usuarios",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "recibir_alertas_correo",
                table: "usuarios",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "activo",
                table: "usuarios");

            migrationBuilder.DropColumn(
                name: "recibir_alertas_correo",
                table: "usuarios");
        }
    }
}

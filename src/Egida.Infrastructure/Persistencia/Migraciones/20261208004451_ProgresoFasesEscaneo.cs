using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Egida.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class ProgresoFasesEscaneo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Progreso por fases: solo progreso_global es NOT NULL (DEFAULT 0 para las filas existentes).
            migrationBuilder.AddColumn<string>(
                name: "fase_actual",
                table: "escaneos",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "fase_fallo",
                table: "escaneos",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "fase_iniciada_en",
                table: "escaneos",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "fases_omitidas",
                table: "escaneos",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "progreso_fase",
                table: "escaneos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "progreso_global",
                table: "escaneos",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "urls_descubiertas",
                table: "escaneos",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "fase_actual",
                table: "escaneos");

            migrationBuilder.DropColumn(
                name: "fase_fallo",
                table: "escaneos");

            migrationBuilder.DropColumn(
                name: "fase_iniciada_en",
                table: "escaneos");

            migrationBuilder.DropColumn(
                name: "fases_omitidas",
                table: "escaneos");

            migrationBuilder.DropColumn(
                name: "progreso_fase",
                table: "escaneos");

            migrationBuilder.DropColumn(
                name: "progreso_global",
                table: "escaneos");

            migrationBuilder.DropColumn(
                name: "urls_descubiertas",
                table: "escaneos");
        }
    }
}

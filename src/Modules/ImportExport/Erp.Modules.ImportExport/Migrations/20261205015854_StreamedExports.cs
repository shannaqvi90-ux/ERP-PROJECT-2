using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.ImportExport.Migrations
{
    /// <inheritdoc />
    public partial class StreamedExports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_export_files_size",
                schema: "importexport",
                table: "export_files");

            migrationBuilder.AlterColumn<byte[]>(
                name: "content",
                schema: "importexport",
                table: "export_files",
                type: "bytea",
                nullable: true,
                oldClrType: typeof(byte[]),
                oldType: "bytea");

            migrationBuilder.AddColumn<string>(
                name: "sha256",
                schema: "importexport",
                table: "export_files",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "storage_key",
                schema: "importexport",
                table: "export_files",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_export_files_size",
                schema: "importexport",
                table: "export_files",
                sql: "size_bytes >= 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_export_files_where",
                schema: "importexport",
                table: "export_files",
                sql: "(content IS NULL) <> (storage_key IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_export_files_size",
                schema: "importexport",
                table: "export_files");

            migrationBuilder.DropCheckConstraint(
                name: "ck_export_files_where",
                schema: "importexport",
                table: "export_files");

            migrationBuilder.DropColumn(
                name: "sha256",
                schema: "importexport",
                table: "export_files");

            migrationBuilder.DropColumn(
                name: "storage_key",
                schema: "importexport",
                table: "export_files");

            migrationBuilder.AlterColumn<byte[]>(
                name: "content",
                schema: "importexport",
                table: "export_files",
                type: "bytea",
                nullable: false,
                defaultValue: new byte[0],
                oldClrType: typeof(byte[]),
                oldType: "bytea",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_export_files_size",
                schema: "importexport",
                table: "export_files",
                sql: "size_bytes BETWEEN 1 AND 536870912");
        }
    }
}

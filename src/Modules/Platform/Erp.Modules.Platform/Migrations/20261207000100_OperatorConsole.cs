using Erp.Modules.Platform;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Platform.Migrations
{
    /// <summary>The platform operator console (p17): operator accounts, their sessions, the operator log and the record of each
    /// workspace deletion (which holds no workspace data). Platform tables, no tenant_id; the application role has no privilege on them.</summary>
    [DbContext(typeof(PlatformDbContext))]
    [Migration("20261207000100_OperatorConsole")]
    public partial class OperatorConsole : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(PlatformSql.OperatorTablesUp);

        protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(PlatformSql.OperatorTablesDown);
    }
}

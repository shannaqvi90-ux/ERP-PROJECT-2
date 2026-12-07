using Erp.Modules.Tenancy;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Tenancy.Migrations
{
    /// <summary>The platform operator console's directory (p17): its own login role erp_operator reads five columns of
    /// tenancy.tenants (id, code, both names, status), SELECT only, so the console lists workspaces without the
    /// administrator connection. Every change to a workspace is still made as the application role bound to it.</summary>
    [DbContext(typeof(TenancyDbContext))]
    [Migration("20261207000000_OperatorDirectoryRole")]
    public partial class OperatorDirectoryRole : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(TenancySql.OperatorDirectoryUp);

        protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(TenancySql.OperatorDirectoryDown);
    }
}

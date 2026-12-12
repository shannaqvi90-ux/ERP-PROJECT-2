using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Tenancy.Migrations
{
    /// <summary>tenancy.bound_workspace_code(): the bound workspace's own code, for the sign-in
    /// function's resolver role (<see cref="TenancySql.BoundWorkspaceCode"/>, critic p03 round 16).
    /// No change to the EF model.</summary>
    public partial class BoundWorkspaceCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(TenancySql.BoundWorkspaceCode);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(TenancySql.BoundWorkspaceCodeDown);
        }
    }
}

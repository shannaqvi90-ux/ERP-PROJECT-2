using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Identity.Migrations
{
    /// <summary>Whose sign-in attempt it was is decided from the attempt alone (a password it
    /// carried, the workspace it named, a browser known on the account), never from how many
    /// workspaces have the address (critic p03 round 16, <see cref="IdentitySql.SignInEvidenceUp"/>).
    /// No change to the EF model.</summary>
    public partial class SignInEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(IdentitySql.SignInEvidenceUp);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(IdentitySql.SignInEvidenceDown);
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Identity.Migrations
{
    /// <summary>A sign-in attempt is recorded only in the sign-in history of the account it was,
    /// never in another workspace's account with the same e-mail (critic p03 round 15,
    /// <see cref="IdentitySql.SignInAttributionUp"/>). No change to the EF model.</summary>
    public partial class SignInAttribution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(IdentitySql.SignInAttributionUp);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(IdentitySql.SignInAttributionDown);
        }
    }
}

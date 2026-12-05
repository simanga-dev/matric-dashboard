using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatricDasbhoard.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Deletes the role claims for the removed <c>past_papers.ask</c> permission, which startup seeding granted to
    /// the User and Admin roles (and which may also have been granted to custom roles).
    /// </summary>
    public partial class RemovePastPapersAskPermission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM auth."RoleClaims"
                WHERE "ClaimType" = 'permission' AND "ClaimValue" = 'past_papers.ask';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty: the permission no longer exists, so the deleted claims are not restored.
        }
    }
}

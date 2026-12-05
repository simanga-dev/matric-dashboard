using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatricDasbhoard.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPastPaperIndexPendingStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "Status",
                table: "PastPaperIndexStates",
                type: "integer",
                nullable: false,
                comment: "Indexing outcome: 0 = Indexed (chunks searchable), 1 = Failed (permanent, retried only when the stored object changes), 2 = Pending (never indexed, last attempt failed transiently, retried)",
                oldClrType: typeof(int),
                oldType: "integer",
                oldComment: "Indexing outcome: 0 = Indexed (chunks searchable), 1 = Failed (permanent, retried only when the stored object changes)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "Status",
                table: "PastPaperIndexStates",
                type: "integer",
                nullable: false,
                comment: "Indexing outcome: 0 = Indexed (chunks searchable), 1 = Failed (permanent, retried only when the stored object changes)",
                oldClrType: typeof(int),
                oldType: "integer",
                oldComment: "Indexing outcome: 0 = Indexed (chunks searchable), 1 = Failed (permanent, retried only when the stored object changes), 2 = Pending (never indexed, last attempt failed transiently, retried)");
        }
    }
}

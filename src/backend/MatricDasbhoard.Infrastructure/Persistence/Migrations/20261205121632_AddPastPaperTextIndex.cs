using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatricDasbhoard.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPastPaperTextIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PastPaperChunks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PaperId = table.Column<string>(type: "character(32)", fixedLength: true, maxLength: 32, nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    PageNumber = table.Column<int>(type: "integer", nullable: false),
                    ChunkIndex = table.Column<int>(type: "integer", nullable: false),
                    Content = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DeletedBy = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PastPaperChunks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PastPaperIndexStates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PaperId = table.Column<string>(type: "character(32)", fixedLength: true, maxLength: 32, nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    SourceLastModified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false, comment: "Indexing outcome: 0 = Indexed (chunks searchable), 1 = Failed (permanent, retried only when the stored object changes)"),
                    IndexedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PageCount = table.Column<int>(type: "integer", nullable: false),
                    ChunkCount = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DeletedBy = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PastPaperIndexStates", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PastPaperChunks_IsDeleted",
                table: "PastPaperChunks",
                column: "IsDeleted");

            migrationBuilder.CreateIndex(
                name: "IX_PastPaperChunks_PaperId_ChunkIndex",
                table: "PastPaperChunks",
                columns: new[] { "PaperId", "ChunkIndex" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PastPaperIndexStates_IsDeleted",
                table: "PastPaperIndexStates",
                column: "IsDeleted");

            migrationBuilder.CreateIndex(
                name: "IX_PastPaperIndexStates_PaperId",
                table: "PastPaperIndexStates",
                column: "PaperId",
                unique: true);

            // Full-text search column and index. Not mapped in the EF model (see PastPaperChunkConfiguration):
            // the database computes the tsvector from Content on every insert.
            migrationBuilder.Sql("""
                ALTER TABLE public."PastPaperChunks"
                    ADD COLUMN "SearchVector" tsvector
                    GENERATED ALWAYS AS (to_tsvector('english', "Content")) STORED;
                """);
            migrationBuilder.Sql("""
                CREATE INDEX "IX_PastPaperChunks_SearchVector"
                    ON public."PastPaperChunks" USING GIN ("SearchVector");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PastPaperChunks");

            migrationBuilder.DropTable(
                name: "PastPaperIndexStates");
        }
    }
}

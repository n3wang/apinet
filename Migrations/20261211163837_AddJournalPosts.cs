using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TodoApi.Migrations
{
    /// <inheritdoc />
    public partial class AddJournalPosts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ShareJournal",
                table: "Friendships",
                type: "boolean",
                nullable: false,
                defaultValue: true); // existing friendships keep the default-ON sharing

            migrationBuilder.CreateTable(
                name: "JournalPosts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    ClientId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Text = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: true),
                    DurationMs = table.Column<int>(type: "integer", nullable: true),
                    MediaContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UploadedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JournalPosts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "JournalPostMedia",
                columns: table => new
                {
                    PostId = table.Column<Guid>(type: "uuid", nullable: false),
                    Bytes = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JournalPostMedia", x => x.PostId);
                    table.ForeignKey(
                        name: "FK_JournalPostMedia_JournalPosts_PostId",
                        column: x => x.PostId,
                        principalTable: "JournalPosts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_JournalPosts_UserId_ClientId",
                table: "JournalPosts",
                columns: new[] { "UserId", "ClientId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JournalPosts_UserId_CreatedAt",
                table: "JournalPosts",
                columns: new[] { "UserId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JournalPostMedia");

            migrationBuilder.DropTable(
                name: "JournalPosts");

            migrationBuilder.DropColumn(
                name: "ShareJournal",
                table: "Friendships");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Santa.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddProfilesAndAnonymousChat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AvatarUrl",
                table: "UserAccounts",
                type: "varchar(2048)",
                maxLength: 2048,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AnonymousChatMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    DrawAssignmentId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    SenderMemberId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    Text = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnonymousChatMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AnonymousChatMessages_DrawAssignments_DrawAssignmentId",
                        column: x => x.DrawAssignmentId,
                        principalTable: "DrawAssignments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AnonymousChatMessages_GroupMembers_SenderMemberId",
                        column: x => x.SenderMemberId,
                        principalTable: "GroupMembers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_AnonymousChatMessages_DrawAssignmentId_CreatedAtUtc",
                table: "AnonymousChatMessages",
                columns: new[] { "DrawAssignmentId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AnonymousChatMessages_SenderMemberId",
                table: "AnonymousChatMessages",
                column: "SenderMemberId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AnonymousChatMessages");

            migrationBuilder.DropColumn(
                name: "AvatarUrl",
                table: "UserAccounts");
        }
    }
}

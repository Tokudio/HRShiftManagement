using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HRShiftManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMessageAttachments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Messages_Content_NotEmpty",
                table: "Messages");

            migrationBuilder.AddColumn<string>(
                name: "ContentType",
                table: "Messages",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "FileSizeBytes",
                table: "Messages",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsImage",
                table: "Messages",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalFileName",
                table: "Messages",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StoredFileName",
                table: "Messages",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Messages_Attachment_Integrity",
                table: "Messages",
                sql: "([StoredFileName] IS NULL AND [OriginalFileName] IS NULL AND [ContentType] IS NULL AND [FileSizeBytes] IS NULL AND [IsImage] IS NULL) OR ([StoredFileName] IS NOT NULL AND [OriginalFileName] IS NOT NULL AND [ContentType] IS NOT NULL AND [FileSizeBytes] > 0 AND [FileSizeBytes] <= 10485760 AND [IsImage] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Messages_Content_NotEmpty",
                table: "Messages",
                sql: "(LEN(LTRIM(RTRIM([Content]))) > 0 OR [StoredFileName] IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Messages_Attachment_Integrity",
                table: "Messages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Messages_Content_NotEmpty",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "ContentType",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "FileSizeBytes",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "IsImage",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "OriginalFileName",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "StoredFileName",
                table: "Messages");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Messages_Content_NotEmpty",
                table: "Messages",
                sql: "LEN(LTRIM(RTRIM([Content]))) > 0");
        }
    }
}

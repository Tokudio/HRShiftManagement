using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HRShiftManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLeaveRequestReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RejectionReason",
                schema: "dbo",
                table: "LeaveRequests",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedAtUtc",
                schema: "dbo",
                table: "LeaveRequests",
                type: "datetime2(7)",
                precision: 7,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReviewedByUserId",
                schema: "dbo",
                table: "LeaveRequests",
                type: "uniqueidentifier",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RejectionReason",
                schema: "dbo",
                table: "LeaveRequests");

            migrationBuilder.DropColumn(
                name: "ReviewedAtUtc",
                schema: "dbo",
                table: "LeaveRequests");

            migrationBuilder.DropColumn(
                name: "ReviewedByUserId",
                schema: "dbo",
                table: "LeaveRequests");
        }
    }
}

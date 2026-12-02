using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HRShiftManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAttendance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Attendances",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OriginalShiftAssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ShiftAssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    WorkDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ShiftName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ScheduledStartUtc = table.Column<DateTime>(type: "datetime2(7)", precision: 7, nullable: false),
                    ScheduledEndUtc = table.Column<DateTime>(type: "datetime2(7)", precision: 7, nullable: false),
                    CheckedInAtUtc = table.Column<DateTime>(type: "datetime2(7)", precision: 7, nullable: false),
                    CheckedOutAtUtc = table.Column<DateTime>(type: "datetime2(7)", precision: 7, nullable: true),
                    ActualWorkingMinutes = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(36)", maxLength: 36, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(36)", maxLength: 36, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Attendances", x => x.Id);
                    table.CheckConstraint("CK_Attendances_ActualWorkingMinutes", "[ActualWorkingMinutes] IS NULL OR [ActualWorkingMinutes] >= 0");
                    table.CheckConstraint("CK_Attendances_CheckedOutAt", "[CheckedOutAtUtc] IS NULL OR [CheckedOutAtUtc] >= [CheckedInAtUtc]");
                    table.CheckConstraint("CK_Attendances_CheckOutState", "([CheckedOutAtUtc] IS NULL AND [ActualWorkingMinutes] IS NULL) OR ([CheckedOutAtUtc] IS NOT NULL AND [ActualWorkingMinutes] IS NOT NULL)");
                    table.CheckConstraint("CK_Attendances_ScheduledTime", "[ScheduledEndUtc] > [ScheduledStartUtc]");
                    table.CheckConstraint("CK_Attendances_ShiftAssignment", "[ShiftAssignmentId] IS NULL OR [ShiftAssignmentId] = [OriginalShiftAssignmentId]");
                    table.ForeignKey(
                        name: "FK_Attendances_ShiftAssignments_ShiftAssignmentId",
                        column: x => x.ShiftAssignmentId,
                        principalTable: "ShiftAssignments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Attendances_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Attendances_OriginalShiftAssignmentId",
                table: "Attendances",
                column: "OriginalShiftAssignmentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Attendances_ShiftAssignmentId",
                table: "Attendances",
                column: "ShiftAssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_Attendances_UserId_CheckedInAtUtc_Id",
                table: "Attendances",
                columns: new[] { "UserId", "CheckedInAtUtc", "Id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_Attendances_UserId_Open",
                table: "Attendances",
                column: "UserId",
                unique: true,
                filter: "[CheckedOutAtUtc] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Attendances");
        }
    }
}

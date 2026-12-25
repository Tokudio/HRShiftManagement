using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HRShiftManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UpdateAttendanceAndPayrollWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Payrolls_Year_Month",
                table: "Payrolls");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Payrolls_Period",
                table: "Payrolls");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PayrollItems_Rate",
                table: "PayrollItems");

            migrationBuilder.DropIndex(
                name: "IX_Attendances_UserId_Open",
                table: "Attendances");

            migrationBuilder.DropIndex(
                name: "IX_Attendances_UserId_CheckedInAtUtc_Id",
                table: "Attendances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Attendances_CheckedOutAt",
                table: "Attendances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Attendances_CheckOutState",
                table: "Attendances");

            migrationBuilder.AddColumn<DateOnly>(
                name: "FromDate",
                table: "Payrolls",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<DateOnly>(
                name: "ToDate",
                table: "Payrolls",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.Sql(
                "UPDATE [Payrolls] SET [FromDate] = [PeriodStart], [ToDate] = DATEADD(day, -1, [PeriodEndExclusive]) WHERE [FromDate] = '0001-01-01';");

            migrationBuilder.AlterColumn<DateTime>(
                name: "CheckedInAtUtc",
                table: "Attendances",
                type: "datetime2(7)",
                precision: 7,
                nullable: true,
                oldClrType: typeof(DateTime),
                oldType: "datetime2(7)",
                oldPrecision: 7);

            migrationBuilder.CreateIndex(
                name: "IX_Attendances_UserId_CheckedInAtUtc_Id",
                table: "Attendances",
                columns: new[] { "UserId", "CheckedInAtUtc", "Id" },
                descending: new[] { false, true, true });

            migrationBuilder.AddColumn<DateTime>(
                name: "AdjustedAtUtc",
                table: "Attendances",
                type: "datetime2(7)",
                precision: 7,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AdjustedByUserId",
                table: "Attendances",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AdjustmentReason",
                table: "Attendances",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AdjustmentStatus",
                table: "Attendances",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "None");

            migrationBuilder.AddColumn<bool>(
                name: "IsPaidLeave",
                table: "Attendances",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "PayrollShiftEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PayrollId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PayrollItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OriginalShiftAssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AttendanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    WorkDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidWorkingMinutes = table.Column<int>(type: "int", nullable: false),
                    RoundedHours = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    HourlyRate = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    AttendanceStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollShiftEntries", x => x.Id);
                    table.CheckConstraint("CK_PayrollShiftEntries_Values", "[ValidWorkingMinutes] >= 0 AND CAST([RoundedHours] AS decimal(10,2)) >= 0 AND CAST([HourlyRate] AS decimal(18,2)) >= 0 AND CAST([Amount] AS decimal(18,0)) >= 0");
                    table.ForeignKey(
                        name: "FK_PayrollShiftEntries_PayrollItems_PayrollItemId",
                        column: x => x.PayrollItemId,
                        principalTable: "PayrollItems",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PayrollShiftEntries_Payrolls_PayrollId",
                        column: x => x.PayrollId,
                        principalTable: "Payrolls",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PayrollShiftEntries_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Payrolls_FromDate_ToDate_ConfirmedAtUtc",
                table: "Payrolls",
                columns: new[] { "FromDate", "ToDate", "ConfirmedAtUtc" },
                descending: new bool[0]);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Payrolls_Period",
                table: "Payrolls",
                sql: "[Year] BETWEEN 2000 AND 2100 AND [Month] BETWEEN 1 AND 12 AND [FromDate] <= [ToDate] AND [PeriodEndExclusive] > [PeriodStart]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PayrollItems_Rate",
                table: "PayrollItems",
                sql: "([SalaryRateId] IS NULL AND [HourlyRateSnapshot] IS NULL AND [EffectiveYearSnapshot] IS NULL AND [EffectiveMonthSnapshot] IS NULL AND [TotalWorkingMinutes] = 0 AND CAST([TotalSalary] AS decimal(18,0)) = 0) OR ([SalaryRateId] IS NOT NULL AND [HourlyRateSnapshot] IS NOT NULL AND CAST([HourlyRateSnapshot] AS decimal(18,2)) > 0 AND [EffectiveYearSnapshot] IS NOT NULL AND [EffectiveYearSnapshot] BETWEEN 2000 AND 2100 AND [EffectiveMonthSnapshot] IS NOT NULL AND [EffectiveMonthSnapshot] BETWEEN 1 AND 12)");

            migrationBuilder.CreateIndex(
                name: "IX_Attendances_UserId_Open",
                table: "Attendances",
                column: "UserId",
                unique: true,
                filter: "[CheckedInAtUtc] IS NOT NULL AND [CheckedOutAtUtc] IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Attendances_AdjustmentStatus",
                table: "Attendances",
                sql: "[AdjustmentStatus] IN ('None', 'ManualAdjusted', 'ExcusedAbsence', 'UnexcusedAbsence', 'Cancelled')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Attendances_CheckedOutAt",
                table: "Attendances",
                sql: "[CheckedOutAtUtc] IS NULL OR ([CheckedInAtUtc] IS NOT NULL AND [CheckedOutAtUtc] >= [CheckedInAtUtc])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Attendances_CheckOutState",
                table: "Attendances",
                sql: "([CheckedOutAtUtc] IS NULL AND [ActualWorkingMinutes] IS NULL) OR ([CheckedOutAtUtc] IS NOT NULL AND [CheckedInAtUtc] IS NOT NULL AND [ActualWorkingMinutes] IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollShiftEntries_OriginalShiftAssignmentId",
                table: "PayrollShiftEntries",
                column: "OriginalShiftAssignmentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PayrollShiftEntries_PayrollId_UserId",
                table: "PayrollShiftEntries",
                columns: new[] { "PayrollId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_PayrollShiftEntries_PayrollItemId",
                table: "PayrollShiftEntries",
                column: "PayrollItemId");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollShiftEntries_UserId",
                table: "PayrollShiftEntries",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PayrollShiftEntries");

            migrationBuilder.DropIndex(
                name: "IX_Payrolls_FromDate_ToDate_ConfirmedAtUtc",
                table: "Payrolls");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Payrolls_Period",
                table: "Payrolls");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PayrollItems_Rate",
                table: "PayrollItems");

            migrationBuilder.DropIndex(
                name: "IX_Attendances_UserId_Open",
                table: "Attendances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Attendances_AdjustmentStatus",
                table: "Attendances");

            migrationBuilder.DropIndex(
                name: "IX_Attendances_UserId_CheckedInAtUtc_Id",
                table: "Attendances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Attendances_CheckedOutAt",
                table: "Attendances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Attendances_CheckOutState",
                table: "Attendances");

            migrationBuilder.DropColumn(
                name: "FromDate",
                table: "Payrolls");

            migrationBuilder.DropColumn(
                name: "ToDate",
                table: "Payrolls");

            migrationBuilder.DropColumn(
                name: "AdjustedAtUtc",
                table: "Attendances");

            migrationBuilder.DropColumn(
                name: "AdjustedByUserId",
                table: "Attendances");

            migrationBuilder.DropColumn(
                name: "AdjustmentReason",
                table: "Attendances");

            migrationBuilder.DropColumn(
                name: "AdjustmentStatus",
                table: "Attendances");

            migrationBuilder.DropColumn(
                name: "IsPaidLeave",
                table: "Attendances");

            migrationBuilder.AlterColumn<DateTime>(
                name: "CheckedInAtUtc",
                table: "Attendances",
                type: "datetime2(7)",
                precision: 7,
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified),
                oldClrType: typeof(DateTime),
                oldType: "datetime2(7)",
                oldPrecision: 7,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Attendances_UserId_CheckedInAtUtc_Id",
                table: "Attendances",
                columns: new[] { "UserId", "CheckedInAtUtc", "Id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_Payrolls_Year_Month",
                table: "Payrolls",
                columns: new[] { "Year", "Month" },
                unique: true,
                descending: new bool[0]);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Payrolls_Period",
                table: "Payrolls",
                sql: "[Year] BETWEEN 2000 AND 2100 AND [Month] BETWEEN 1 AND 12 AND [PeriodEndExclusive] > [PeriodStart]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PayrollItems_Rate",
                table: "PayrollItems",
                sql: "([SalaryRateId] IS NULL AND [HourlyRateSnapshot] IS NULL AND [EffectiveYearSnapshot] IS NULL\n    AND [EffectiveMonthSnapshot] IS NULL AND [TotalWorkingMinutes] = 0 AND CAST([TotalSalary] AS decimal(18,0)) = 0)\nOR\n([SalaryRateId] IS NOT NULL AND [HourlyRateSnapshot] IS NOT NULL AND CAST([HourlyRateSnapshot] AS decimal(18,2)) > 0\n    AND [EffectiveYearSnapshot] IS NOT NULL AND [EffectiveYearSnapshot] BETWEEN 2000 AND 2100\n    AND [EffectiveMonthSnapshot] IS NOT NULL AND [EffectiveMonthSnapshot] BETWEEN 1 AND 12)");

            migrationBuilder.CreateIndex(
                name: "IX_Attendances_UserId_Open",
                table: "Attendances",
                column: "UserId",
                unique: true,
                filter: "[CheckedOutAtUtc] IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Attendances_CheckedOutAt",
                table: "Attendances",
                sql: "[CheckedOutAtUtc] IS NULL OR [CheckedOutAtUtc] >= [CheckedInAtUtc]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Attendances_CheckOutState",
                table: "Attendances",
                sql: "([CheckedOutAtUtc] IS NULL AND [ActualWorkingMinutes] IS NULL) OR ([CheckedOutAtUtc] IS NOT NULL AND [ActualWorkingMinutes] IS NOT NULL)");
        }
    }
}

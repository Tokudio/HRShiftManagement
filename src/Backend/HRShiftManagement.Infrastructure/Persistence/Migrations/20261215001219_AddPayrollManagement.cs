using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HRShiftManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPayrollManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Payrolls",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false),
                    Month = table.Column<int>(type: "int", nullable: false),
                    PeriodStart = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodEndExclusive = table.Column<DateOnly>(type: "date", nullable: false),
                    TotalEmployees = table.Column<int>(type: "int", nullable: false),
                    TotalWorkingMinutes = table.Column<long>(type: "bigint", nullable: false),
                    TotalAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false),
                    PreviewHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    CalculationVersion = table.Column<int>(type: "int", nullable: false),
                    ConfirmedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ConfirmedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Payrolls", x => x.Id);
                    table.CheckConstraint("CK_Payrolls_Currency", "[Currency] = 'VND'");
                    table.CheckConstraint("CK_Payrolls_Period", "[Year] BETWEEN 2000 AND 2100 AND [Month] BETWEEN 1 AND 12 AND [PeriodEndExclusive] > [PeriodStart]");
                    table.CheckConstraint("CK_Payrolls_Totals", "[TotalEmployees] > 0 AND [TotalWorkingMinutes] >= 0 AND CAST([TotalAmount] AS decimal(18,0)) >= 0");
                    table.ForeignKey(
                        name: "FK_Payrolls_Users_ConfirmedByUserId",
                        column: x => x.ConfirmedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PayrollItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PayrollId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeCodeSnapshot = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    FullNameSnapshot = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    SalaryRateId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    HourlyRateSnapshot = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    EffectiveYearSnapshot = table.Column<int>(type: "int", nullable: true),
                    EffectiveMonthSnapshot = table.Column<int>(type: "int", nullable: true),
                    TotalWorkingMinutes = table.Column<long>(type: "bigint", nullable: false),
                    TotalSalary = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    AttendanceCount = table.Column<int>(type: "int", nullable: false),
                    EvidenceJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollItems", x => x.Id);
                    table.CheckConstraint("CK_PayrollItems_Rate", "([SalaryRateId] IS NULL AND [HourlyRateSnapshot] IS NULL AND [EffectiveYearSnapshot] IS NULL\n    AND [EffectiveMonthSnapshot] IS NULL AND [TotalWorkingMinutes] = 0 AND CAST([TotalSalary] AS decimal(18,0)) = 0)\nOR\n([SalaryRateId] IS NOT NULL AND [HourlyRateSnapshot] IS NOT NULL AND CAST([HourlyRateSnapshot] AS decimal(18,2)) > 0\n    AND [EffectiveYearSnapshot] IS NOT NULL AND [EffectiveYearSnapshot] BETWEEN 2000 AND 2100\n    AND [EffectiveMonthSnapshot] IS NOT NULL AND [EffectiveMonthSnapshot] BETWEEN 1 AND 12)");
                    table.CheckConstraint("CK_PayrollItems_Totals", "[TotalWorkingMinutes] >= 0 AND CAST([TotalSalary] AS decimal(18,0)) >= 0 AND [AttendanceCount] >= 0");
                    table.ForeignKey(
                        name: "FK_PayrollItems_EmployeeSalaryRates_SalaryRateId",
                        column: x => x.SalaryRateId,
                        principalTable: "EmployeeSalaryRates",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PayrollItems_Payrolls_PayrollId",
                        column: x => x.PayrollId,
                        principalTable: "Payrolls",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PayrollItems_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_PayrollItems_PayrollId_UserId",
                table: "PayrollItems",
                columns: new[] { "PayrollId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PayrollItems_SalaryRateId",
                table: "PayrollItems",
                column: "SalaryRateId");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollItems_UserId",
                table: "PayrollItems",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Payrolls_ConfirmedByUserId",
                table: "Payrolls",
                column: "ConfirmedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Payrolls_Year_Month",
                table: "Payrolls",
                columns: new[] { "Year", "Month" },
                unique: true,
                descending: new bool[0]);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PayrollItems");

            migrationBuilder.DropTable(
                name: "Payrolls");
        }
    }
}

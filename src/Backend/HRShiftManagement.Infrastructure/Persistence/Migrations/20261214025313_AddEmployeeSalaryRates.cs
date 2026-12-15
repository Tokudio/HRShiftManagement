using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HRShiftManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployeeSalaryRates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EmployeeSalaryRates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HourlyRate = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    EffectiveYear = table.Column<int>(type: "int", nullable: false),
                    EffectiveMonth = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(36)", maxLength: 36, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(36)", maxLength: 36, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeSalaryRates", x => x.Id);
                    table.CheckConstraint("CK_EmployeeSalaryRates_EffectiveMonth", "[EffectiveMonth] >= 1 AND [EffectiveMonth] <= 12");
                    table.CheckConstraint("CK_EmployeeSalaryRates_EffectiveYear", "[EffectiveYear] >= 2000 AND [EffectiveYear] <= 2100");
                    table.CheckConstraint("CK_EmployeeSalaryRates_HourlyRate", "[HourlyRate] > 0");
                    table.ForeignKey(
                        name: "FK_EmployeeSalaryRates_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeSalaryRates_UserId_EffectiveYear_EffectiveMonth",
                table: "EmployeeSalaryRates",
                columns: new[] { "UserId", "EffectiveYear", "EffectiveMonth" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EmployeeSalaryRates");
        }
    }
}

using System;
using Help_Desk.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Help_Desk.Migrations;

[DbContext(typeof(HelpDeskDbContext))]
[Migration("20261121100000_AddEodReportSettings")]
public partial class AddEodReportSettings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "EodReportSettings",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Enabled = table.Column<bool>(type: "bit", nullable: false),
                RecipientEmails = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                SendTime = table.Column<TimeOnly>(type: "time", nullable: false),
                LastSentOn = table.Column<DateOnly>(type: "date", nullable: true),
                LastSentAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EodReportSettings", x => x.Id);
                table.CheckConstraint("CK_EodReportSettings_Singleton", "Id = 1");
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "EodReportSettings");
    }
}

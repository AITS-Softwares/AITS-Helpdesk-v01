using Help_Desk.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Help_Desk.Migrations;

[DbContext(typeof(HelpDeskDbContext))]
[Migration("20261120120000_AllowReopenedTicketStatus")]
public partial class AllowReopenedTicketStatus : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_Ticket_Status",
            table: "Tickets");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Ticket_Status",
            table: "Tickets",
            sql: "Status BETWEEN 0 AND 4");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_Ticket_Status",
            table: "Tickets");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Ticket_Status",
            table: "Tickets",
            sql: "Status BETWEEN 0 AND 3");
    }
}

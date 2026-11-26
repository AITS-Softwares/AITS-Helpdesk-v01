using Help_Desk.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Help_Desk.Migrations;

[DbContext(typeof(HelpDeskDbContext))]
[Migration("20261121110000_RemoveProjects")]
public partial class RemoveProjects : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(name: "SupportLevel", table: "CustomerAgents", type: "int", nullable: false, defaultValue: 1);
        migrationBuilder.AddCheckConstraint(name: "CK_CustomerAgent_Level", table: "CustomerAgents", sql: "SupportLevel BETWEEN 1 AND 3");

        // Preserve each existing staff/customer relationship. A staff member assigned
        // at several levels keeps their closest (lowest-numbered) support level.
        migrationBuilder.Sql("""
            MERGE [CustomerAgents] AS target
            USING (
                SELECT [p].[ClientId], [sp].[StaffId], MIN([sp].[SupportLevel]) AS [SupportLevel]
                FROM [StaffProjects] AS [sp]
                INNER JOIN [Projects] AS [p] ON [p].[Id] = [sp].[ProjectId]
                GROUP BY [p].[ClientId], [sp].[StaffId]
            ) AS source
            ON target.[ClientId] = source.[ClientId] AND target.[StaffId] = source.[StaffId]
            WHEN MATCHED AND target.[SupportLevel] > source.[SupportLevel] THEN
                UPDATE SET [SupportLevel] = source.[SupportLevel]
            WHEN NOT MATCHED THEN
                INSERT ([ClientId], [StaffId], [SupportLevel]) VALUES (source.[ClientId], source.[StaffId], source.[SupportLevel]);
            """);

        migrationBuilder.DropForeignKey(name: "FK_Tickets_Projects_ClientId_ProjectId", table: "Tickets");
        migrationBuilder.DropIndex(name: "IX_Tickets_ClientId_ProjectId", table: "Tickets");
        migrationBuilder.DropColumn(name: "ProjectId", table: "Tickets");
        migrationBuilder.DropColumn(name: "ProjectId", table: "TicketEmailNotifications");
        migrationBuilder.DropTable(name: "StaffProjects");
        migrationBuilder.DropTable(name: "Projects");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException("Restoring project-based routing after it has been removed is not supported.");
    }
}

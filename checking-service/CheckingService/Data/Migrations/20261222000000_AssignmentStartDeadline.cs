using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CheckingService.Data.Migrations;

[DbContext(typeof(CheckingService.Data.AppDbContext))]
[Migration("20261222000000_AssignmentStartDeadline")]
public class AssignmentStartDeadline : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.AddColumn<DateTime>("StartDeadlineAt", "CheckRequests",
            type: "timestamp with time zone", nullable: true);
        // Совместимость с существующими назначениями: срок для ещё не начатых проверок
        // выводится из исходного AssignedAt + 10 минут, а не начинается заново с миграции.
        m.Sql("""
            UPDATE "CheckRequests"
            SET "StartDeadlineAt" = "AssignedAt" + INTERVAL '10 minutes'
            WHERE "StartDeadlineAt" IS NULL AND "AssignedAt" IS NOT NULL
              AND "JudgeId" IS NOT NULL AND "Status" IN ('Assigned', 'Escalated')
            """);
        m.CreateIndex("IX_CheckRequests_StartDeadlineAt", "CheckRequests", "StartDeadlineAt",
            filter: "\"StartDeadlineAt\" IS NOT NULL AND \"JudgeId\" IS NOT NULL AND \"Status\" IN ('Assigned', 'Escalated')");
    }

    protected override void Down(MigrationBuilder m)
    {
        m.DropIndex("IX_CheckRequests_StartDeadlineAt", "CheckRequests");
        m.DropColumn("StartDeadlineAt", "CheckRequests");
    }
}

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CheckingService.Data.Migrations;

[DbContext(typeof(CheckingService.Data.AppDbContext))]
[Migration("20261223000000_AcceptedStageDeadlineAndExpiredJudge")]
public class AcceptedStageDeadlineAndExpiredJudge : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.AddColumn<DateTime>("AcceptedAt", "CheckRequests",
            type: "timestamp with time zone", nullable: true);
        m.AddColumn<int>("LastExpiredJudgeId", "CheckRequests",
            type: "integer", nullable: true);
        // Уже принятые к моменту миграции работы получают момент принятия «сейчас»,
        // чтобы у них начался полный срок стадии завершения, а не мгновенное освобождение
        // по отсутствующей дате. Дальше дедлайн стадии выводится из AcceptedAt + таймаут.
        m.Sql("""
            UPDATE "CheckRequests" SET "AcceptedAt" = now()
            WHERE "Status" = 'Accepted' AND "AcceptedAt" IS NULL
            """);
        // Частичный индекс дедлайнов теперь включает и стадию ожидания завершения (Accepted).
        m.DropIndex("IX_CheckRequests_StartDeadlineAt", "CheckRequests");
        m.CreateIndex("IX_CheckRequests_StartDeadlineAt", "CheckRequests", "StartDeadlineAt",
            filter: "\"StartDeadlineAt\" IS NOT NULL AND \"JudgeId\" IS NOT NULL AND \"Status\" IN ('Assigned', 'Accepted', 'Escalated')");
    }

    protected override void Down(MigrationBuilder m)
    {
        m.DropIndex("IX_CheckRequests_StartDeadlineAt", "CheckRequests");
        m.CreateIndex("IX_CheckRequests_StartDeadlineAt", "CheckRequests", "StartDeadlineAt",
            filter: "\"StartDeadlineAt\" IS NOT NULL AND \"JudgeId\" IS NOT NULL AND \"Status\" IN ('Assigned', 'Escalated')");
        m.DropColumn("LastExpiredJudgeId", "CheckRequests");
        m.DropColumn("AcceptedAt", "CheckRequests");
    }
}

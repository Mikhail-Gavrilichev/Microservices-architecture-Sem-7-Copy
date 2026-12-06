using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CheckingService.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261119030000_TaskPointsSnapshot")]
public class TaskPointsSnapshot : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "TaskPoints",
            table: "Submissions",
            type: "integer",
            nullable: false,
            defaultValue: 1);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "TaskPoints", table: "Submissions");
    }
}

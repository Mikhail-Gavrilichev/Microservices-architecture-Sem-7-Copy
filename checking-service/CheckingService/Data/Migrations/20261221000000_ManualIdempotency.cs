using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CheckingService.Data.Migrations;

[DbContext(typeof(CheckingService.Data.AppDbContext))]
[Migration("20261221000000_ManualIdempotency")]
public class ManualIdempotency : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.AddColumn<string>("ManualIdempotencyKey", "Submissions",
            type: "character varying(100)", maxLength: 100, nullable: true);
        m.AddColumn<string>("ManualPhotoHash", "Submissions",
            type: "character varying(64)", maxLength: 64, nullable: true);
        m.CreateIndex("IX_Submissions_ManualIdempotencyKey", "Submissions", "ManualIdempotencyKey",
            unique: true, filter: "\"ManualIdempotencyKey\" IS NOT NULL");
    }

    protected override void Down(MigrationBuilder m)
    {
        m.DropIndex("IX_Submissions_ManualIdempotencyKey", "Submissions");
        m.DropColumn("ManualPhotoHash", "Submissions");
        m.DropColumn("ManualIdempotencyKey", "Submissions");
    }
}
